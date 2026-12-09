using BaseLib.Utils.Attributes;
using System.Runtime.CompilerServices;
using BaseLib.Hooks;
using BaseLib.Utils;
using Godot;
using Chronoskimmer.ChronoskimmerCode.Relics;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;

namespace Chronoskimmer.ChronoskimmerCode.Powers;

public sealed class DelayedAttack(CardModel source, int damagePerHit, int hits, CardPlay? play)
{
    public CardModel Source { get; } = source;
    public int DamagePerHit { get; } = damagePerHit;
    public int Hits { get; } = hits;
    public CardPlay? Play { get; } = play;
    public int Total => DamagePerHit * Hits;
}

[CustomID("CHRONOSKIMMER-DELAYED_DAMAGE_POWER")]
public sealed class DelayedDamagePower : ChronoskimmerPower
{
    private static readonly ConditionalWeakTable<Creature, List<DelayedAttack>> Pending = new();

    private static readonly AsyncLocal<int> ResolutionDepth = new();
    public static bool IsResolving => ResolutionDepth.Value > 0;

    public override PowerType Type => PowerType.Debuff;
    public override PowerStackType StackType => PowerStackType.Counter;

    public static IReadOnlyList<DelayedAttack> Entries(Creature target)
        => Pending.TryGetValue(target, out var queue) ? queue.ToArray() : [];

    public override IEnumerable<HealthBarForecastSegment> GetHealthBarForecastSegments(HealthBarForecastContext context)
    {
        int amount = Math.Max(0, (Pending.TryGetValue(context.Creature, out var queue) ? queue.Sum(hit => hit.Total) : Amount)
            - context.Creature.Block);
        return HealthBarForecasts.Single(amount, new Color("b559df"), HealthBarForecastDirection.FromRight,
            HealthBarForecastOrder.ForSideTurnEnd(context.Creature, context.Creature.Side));
    }

    public static async Task Enqueue(PlayerChoiceContext context, Creature target, CardModel source, int damage, int hits, CardPlay? play = null)
    {
        if (!target.IsHittable || damage <= 0 || hits <= 0) return;
        source.Owner.Relics.OfType<MercuryKnuckles>().FirstOrDefault()?.ModifyNextAttack(ref damage);
        var entry = new DelayedAttack(source, damage, hits, play);
        if (source.Owner.Creature.GetPowerAmount<InstantGratificationPower>() > 0)
        {
            await DealAndNotify(context, target, entry);
            return;
        }

        var queue = Pending.GetOrCreateValue(target);
        queue.Add(entry);
        var applied = await PowerCmd.Apply<DelayedDamagePower>(context, target, entry.Total, source.Owner.Creature, source);
        if (applied is null) queue.Remove(entry);
    }

    public static async Task ChangeDamage(PlayerChoiceContext context, Creature target, DelayedAttack attack,
        int change, bool adjustHits = false)
    {
        if (!Pending.TryGetValue(target, out var queue)) return;
        int index = queue.IndexOf(attack);
        if (index < 0 || target.GetPower<DelayedDamagePower>() is not { } power) return;
        var replacement = new DelayedAttack(attack.Source,
            Math.Max(1, attack.DamagePerHit + (adjustHits ? 0 : change)),
            Math.Max(1, attack.Hits + (adjustHits ? change : 0)), attack.Play);
        queue[index] = replacement;
        await PowerCmd.ModifyAmount(context, power, replacement.Total - attack.Total, attack.Source.Owner.Creature, attack.Source);
    }

    public static async Task Resolve(PlayerChoiceContext context, Creature target, bool consume)
    {
        var entries = Entries(target);
        if (entries.Count == 0) return;

        // Remove the resolved batch before executing callbacks so newly queued attacks survive the flush.
        if (consume)
        {
            Pending.Remove(target);
            if (target.Powers.OfType<DelayedDamagePower>().FirstOrDefault() is { } power)
                await PowerCmd.Remove(power);
        }

        foreach (var entry in entries)
        {
            if (!target.IsHittable) break;
            await DealAndNotify(context, target, entry);
            int percent = entry.Source.Owner.Creature.GetPowerAmount<TimeLoopPower>();
            if (consume && percent > 0 && target.IsHittable)
                await Enqueue(context, target, entry.Source, entry.DamagePerHit * percent / 100, entry.Hits, entry.Play);
        }
    }

    private static async Task DealAndNotify(PlayerChoiceContext context, Creature target, DelayedAttack entry)
    {
        ResolutionDepth.Value++;
        try
        {
            await DamageCmd.Attack(entry.DamagePerHit).FromCardCompatibility(entry.Source, entry.Play)
                .Targeting(target).WithHitCount(entry.Hits).Execute(context);
        }
        finally
        {
            ResolutionDepth.Value--;
        }
        foreach (var flow in entry.Source.Owner.Creature.Powers.OfType<FlowOfTimePower>().ToArray())
            await flow.AfterDelayedDamage(context);
    }

    public override Task AfterSideTurnEnd(PlayerChoiceContext context, CombatSide side, IEnumerable<Creature> participants)
        => side == Owner.Side ? Resolve(context, Owner, consume: true) : Task.CompletedTask;
}
