using Chronoskimmer.ChronoskimmerCode.Mechanics;
using BaseLib.Utils.Attributes;
using System.Runtime.CompilerServices;
using BaseLib.Hooks;
using BaseLib.Utils;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands.Builders;
using Godot;
using Chronoskimmer.ChronoskimmerCode.Relics;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;

namespace Chronoskimmer.ChronoskimmerCode.Powers;

public sealed record DelayedMultiplier(string Name, decimal Factor, Texture2D? Icon);

public sealed class DelayedAttack(CardModel source, int damagePerHit, int hits, CardPlay? play,
    IReadOnlyList<DelayedMultiplier> multipliers)
{
    public CardModel Source { get; } = source;
    public int DamagePerHit { get; } = damagePerHit;
    public int Hits { get; } = hits;
    public CardPlay? Play { get; } = play;
    public IReadOnlyList<DelayedMultiplier> Multipliers { get; } = multipliers;
    public int Total => DamagePerHit * Hits;
}

[CustomID("CHRONOSKIMMER-DELAYED_DAMAGE_POWER")]
public sealed class DelayedDamagePower : ChronoskimmerPower
{
    private static readonly ConditionalWeakTable<Creature, List<DelayedAttack>> Pending = new();

    private sealed record ResolvingAttack(Creature Target, DelayedAttack Entry);
    private static readonly AsyncLocal<ResolvingAttack?> Resolution = new();
    public static bool IsResolving => Resolution.Value is not null;

    internal static bool IsSnapshotHit(Creature? target, Creature? dealer, decimal damage, CardModel? source, CardPlay? play)
        => Resolution.Value is { } active && active.Target == target && active.Entry.Source == source
            && active.Entry.Source.Owner.Creature == dealer && active.Entry.DamagePerHit == damage && active.Entry.Play == play;

    public override PowerType Type => PowerType.Debuff;
    public override PowerStackType StackType => PowerStackType.Counter;

    public static IReadOnlyList<DelayedAttack> Entries(Creature target)
        => Pending.TryGetValue(target, out var queue) ? queue.ToArray() : [];

    internal static DelayedForecast Predict(Creature target, IReadOnlyList<DelayedAttack> entries)
        => DelayedForecast.Calculate(target.Block, target.GetPowerAmount<HardToKillPower>(),
            entries.Select(entry => (entry.DamagePerHit, entry.Hits)));

    public override IEnumerable<HealthBarForecastSegment> GetHealthBarForecastSegments(HealthBarForecastContext context)
        => HealthBarForecasts.Single(Predict(context.Creature, Entries(context.Creature)).HpLoss,
            new Color("b559df"), HealthBarForecastDirection.FromRight,
            HealthBarForecastOrder.ForSideTurnEnd(context.Creature, context.Creature.Side));

    public static async Task Enqueue(PlayerChoiceContext context, Creature target, CardModel source, int damage, int hits,
        CardPlay? play = null, bool alreadyModified = false)
    {
        if (!target.IsHittable || damage <= 0 || hits <= 0 || target.CombatState is not { } combat) return;
        var dealer = source.Owner.Creature;
        var multipliers = new List<DelayedMultiplier>();
        var mercury = source.Owner.Relics.OfType<MercuryKnuckles>().FirstOrDefault();
        if (mercury?.ModifyNextAttack(ref damage) == true)
            multipliers.Add(new("Mercury Knuckles", 2m, mercury.Icon));

        if (!alreadyModified)
        {
            // The normal damage hook includes the active enchantment while the card is being played.
            var modified = Hook.ModifyDamage(source.Owner.RunState, combat, target, dealer, damage, ValueProp.Move,
                source, play, ModifyDamageHookType.Additive | ModifyDamageHookType.Multiplicative, CardPreviewMode.None,
                out var changedBy);
            var modifiers = changedBy.ToArray();
            foreach (var modifier in modifiers.Distinct())
            {
                var multiplier = modifier.ModifyDamageMultiplicative(target, damage, ValueProp.Move, dealer, source, play)
                    * modifier.ModifyDamageMultiplicativeLate(target, damage, ValueProp.Move, dealer, source, play);
                if (multiplier <= 0 || multiplier == 1m) continue;
                switch (modifier)
                {
                    case PowerModel power: multipliers.Add(new(power.Title.GetFormattedText(), multiplier, power.Icon)); break;
                    case RelicModel relic: multipliers.Add(new(relic.Title.GetFormattedText(), multiplier, relic.Icon)); break;
                    case CardModel card: multipliers.Add(new(card.Title, multiplier, card.Portrait)); break;
                    case EnchantmentModel enchantment: multipliers.Add(new(enchantment.GetType().Name, multiplier, enchantment.Icon)); break;
                }
            }
            damage = Math.Max(0, (int)modified);
            await Hook.AfterModifyingDamageAmount(source.Owner.RunState, combat, source, modifiers);
        }

        if (damage > 0)
            await AddSnapshot(context, target, new DelayedAttack(source, damage, hits, play, multipliers));
    }

    public static async Task AddSnapshot(PlayerChoiceContext context, Creature target, DelayedAttack entry)
    {
        if (!target.IsHittable || entry.DamagePerHit <= 0) return;
        if (entry.Source.Owner.Creature.GetPowerAmount<InstantGratificationPower>() > 0)
        {
            await DealAndNotify(context, target, entry);
            return;
        }

        var queue = Pending.GetOrCreateValue(target);
        queue.Add(entry);
        var applied = await PowerCmd.Apply<DelayedDamagePower>(context, target, entry.Total, entry.Source.Owner.Creature, entry.Source);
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
            Math.Max(1, attack.Hits + (adjustHits ? change : 0)), attack.Play, attack.Multipliers);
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
                await AddSnapshot(context, target, new DelayedAttack(entry.Source, entry.DamagePerHit * percent / 100,
                    entry.Hits, entry.Play, []));
        }
    }

    private static async Task DealAndNotify(PlayerChoiceContext context, Creature target, DelayedAttack entry)
    {
        var previous = Resolution.Value;
        Resolution.Value = new ResolvingAttack(target, entry);
        try
        {
            await DamageCmd.Attack(entry.DamagePerHit).FromCardCompatibility(entry.Source, entry.Play)
                .Targeting(target).WithHitCount(entry.Hits).WithNoAttackerAnim().Execute(context);
        }
        finally { Resolution.Value = previous; }
        foreach (var flow in entry.Source.Owner.Creature.Powers.OfType<FlowOfTimePower>().ToArray())
            await flow.AfterDelayedDamage(context);
    }

    public override Task BeforeSideTurnEnd(PlayerChoiceContext context, CombatSide side, IEnumerable<Creature> participants)
        => side == CombatSide.Enemy && side == Owner.Side ? Resolve(context, Owner, consume: true) : Task.CompletedTask;
}


// Keep attack, damage, Block and HP-loss callbacks. Suppress recalculation only for the queued attack's hit.
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyDamage))]
internal static class FrozenDelayedDamage
{
    private static void Prefix(Creature? target, Creature? dealer, decimal damage, CardModel? cardSource,
        CardPlay? cardPlay, ref ModifyDamageHookType modifyDamageHookType, CardPreviewMode previewMode)
    {
        if (previewMode == CardPreviewMode.None && DelayedDamagePower.IsSnapshotHit(target, dealer, damage, cardSource, cardPlay))
            modifyDamageHookType &= ModifyDamageHookType.Cap;
    }
}
