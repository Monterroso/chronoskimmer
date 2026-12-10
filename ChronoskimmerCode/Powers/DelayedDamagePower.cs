using System.Runtime.CompilerServices;
using BaseLib.Hooks;
using BaseLib.Utils;
using BaseLib.Utils.Attributes;
using Chronoskimmer.ChronoskimmerCode.Mechanics;
using Chronoskimmer.ChronoskimmerCode.Relics;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;

namespace Chronoskimmer.ChronoskimmerCode.Powers;

public sealed record DelayedMultiplier(string Name, decimal Factor, Texture2D? Icon);
public sealed record DelayedAttack(CardModel Source, int DamagePerHit, int Hits, CardPlay? Play,
    bool IsAttack, decimal Slow = 1m, Texture2D? SlowIcon = null, bool IsArea = false,
    decimal VigorousBonus = 0, bool FixedAmount = false, Creature? DamageDealer = null)
{
    public int Total => DamagePerHit * Hits;
    public ValueProp Props => IsAttack ? ValueProp.Move : ValueProp.Unpowered;
    public Creature Dealer => DamageDealer ?? Source.Owner.Creature;
}

[CustomID("CHRONOSKIMMER-DELAYED_DAMAGE_POWER")]
public sealed class DelayedDamagePower : ChronoskimmerPower
{
    private static readonly ConditionalWeakTable<Creature, List<DelayedAttack>> Pending = new();
    private static readonly ConditionalWeakTable<ICombatState, List<DelayedAttack>> Area = new();
    private sealed record Evaluation(Creature Target, DelayedAttack Entry, bool SkipFlutter = false);
    private static readonly AsyncLocal<Evaluation?> Active = new();
    public static bool IsResolving => Active.Value is not null;

    public override PowerType Type => PowerType.None;
    public override PowerStackType StackType => PowerStackType.Counter;

    public static IReadOnlyList<DelayedAttack> Entries(Creature target)
        => target.IsAlive && Pending.TryGetValue(target, out var queue) ? queue.ToArray() : [];

    internal static IReadOnlyList<DelayedAttack> AreaEntries(ICombatState combat)
        => Area.TryGetValue(combat, out var queue) ? queue.ToArray() : [];

    internal static void ClearArea(ICombatState? combat)
    {
        if (combat is not null) Area.Remove(combat);
    }

    internal static bool MatchingDamage(Creature? target, CardModel? source, CardPlay? play)
        => Active.Value is { } active && active.Target == target && active.Entry.Source == source
            && active.Entry.Play == play;

    internal static bool SuppressSlow(Creature? target, CardModel? source)
        => Active.Value is { } active && active.Target == target && active.Entry.Source == source;

    internal static bool SkipFlutter(Creature? target, CardModel? source)
        => Active.Value is { SkipFlutter: true } active && active.Target == target && active.Entry.Source == source;


    internal static decimal FrozenSlow => Active.Value?.Entry.Slow ?? 1m;
    internal static bool IsFixed => Active.Value?.Entry.FixedAmount == true;

    internal sealed record ProjectedHit(int Damage, IReadOnlyList<DelayedMultiplier> Modifiers);
    internal sealed record ProjectedEntry(DelayedAttack Attack, IReadOnlyList<ProjectedHit> Hits);
    internal sealed record Projection(DelayedForecast Total, IReadOnlyList<ProjectedEntry> Entries);

    internal static Projection Project(Creature target, IReadOnlyList<DelayedAttack> entries)
    {
        if (target.CombatState is not { } combat) return new(default, []);
        int flutter = target.GetPowerAmount<FlutterPower>();
        int block = target.Block;
        if (combat.CurrentSide != target.Side && Hook.ShouldClearBlock(combat, target, out _))
            block = 0;

        var rows = new List<ProjectedEntry>();
        foreach (var entry in entries)
        {
            var hits = new List<ProjectedHit>();
            for (int i = 0; i < entry.Hits; i++)
            {
                var previous = Active.Value;
                Active.Value = new Evaluation(target, entry, SkipFlutter: flutter <= 0);
                try
                {
                    decimal raw = entry.DamagePerHit + entry.VigorousBonus;
                    var damage = Hook.ModifyDamage(entry.Source.Owner.RunState, combat, target,
                        entry.Dealer, raw, entry.Props, entry.Source, entry.Play,
                        ModifyDamageHookType.All, CardPreviewMode.None, out var sources);
                    var mods = new List<DelayedMultiplier>();
                    foreach (var source in sources.Distinct())
                    {
                        var multiplier = source.ModifyDamageMultiplicative(target, raw, entry.Props,
                            entry.Dealer, entry.Source, entry.Play)
                            * source.ModifyDamageMultiplicativeLate(target, raw, entry.Props,
                                entry.Dealer, entry.Source, entry.Play);
                        if (multiplier <= 0 || multiplier == 1m) continue;
                        switch (source)
                        {
                            case PowerModel power: mods.Add(new(power.Title.GetFormattedText(), multiplier, power.Icon)); break;
                            case RelicModel relic: mods.Add(new(relic.Title.GetFormattedText(), multiplier, relic.Icon)); break;
                            case CardModel card: mods.Add(new(card.Title, multiplier, card.Portrait)); break;
                        }
                    }
                    if (entry.Slow != 1m) mods.Add(new("Slowed", entry.Slow, entry.SlowIcon));
                    int adjusted = Math.Max(0, (int)damage);
                    hits.Add(new(adjusted, mods));
                    if (flutter > 0 && adjusted > 0 && sources.OfType<FlutterPower>().Any())
                        flutter--;
                }
                finally { Active.Value = previous; }
            }
            rows.Add(new(entry, hits));
        }

        var totals = DelayedForecast.Calculate(block, target.GetPowerAmount<HardToKillPower>(),
            rows.SelectMany(row => row.Hits).Select(hit => (hit.Damage, 1)));
        return new(totals, rows);
    }

    public override IEnumerable<HealthBarForecastSegment> GetHealthBarForecastSegments(HealthBarForecastContext context)
        => HealthBarForecasts.Single(Project(context.Creature, Entries(context.Creature)).Total.HpLoss,
            new Color("b559df"), HealthBarForecastDirection.FromRight,
            HealthBarForecastOrder.ForSideTurnEnd(context.Creature, context.Creature.Side));

    private static DelayedAttack MakeEntry(CardModel source, int damage, int hits, CardPlay? play,
        bool alreadyModified, bool nonAttack, bool isArea = false)
    {
        bool isAttack = !nonAttack && source.Type == CardType.Attack;
        bool instant = source.Owner.Creature.GetPowerAmount<InstantGratificationPower>() > 0;
        decimal vigor = !instant && !alreadyModified && isAttack && play is not null && source.Enchantment?.GetType().Name == "Vigorous"
            ? source.Enchantment.EnchantDamageAdditive(damage, ValueProp.Move) : 0m;
        return new(source, damage, hits, play, isAttack, IsArea: isArea, VigorousBonus: vigor, FixedAmount: alreadyModified);
    }

    private static DelayedAttack ForTarget(DelayedAttack entry, Creature target)
    {
        if (!entry.IsAttack || entry.FixedAmount || target.GetPower<SlowPower>() is not { } slow) return entry;
        return entry with
        {
            Slow = slow.ModifyDamageMultiplicative(target, entry.DamagePerHit, entry.Props,
                entry.Dealer, entry.Source, entry.Play),
            SlowIcon = slow.Icon
        };
    }

    public static Task Enqueue(PlayerChoiceContext context, Creature target, CardModel source, int damage, int hits,
        CardPlay? play = null, bool alreadyModified = false, bool nonAttack = false)
    {
        source.Owner.Relics.OfType<MercuryKnuckles>().FirstOrDefault()?.ModifyNextAttack(ref damage);
        return AddSnapshot(context, target, ForTarget(MakeEntry(source, damage, hits, play, alreadyModified, nonAttack), target));
    }

    internal static async Task EnqueueArea(PlayerChoiceContext context, CardModel source, int damage, int hits, CardPlay? play = null)
    {
        if (source.Owner.Creature.CombatState is not { } combat || damage <= 0 || hits <= 0) return;
        source.Owner.Relics.OfType<MercuryKnuckles>().FirstOrDefault()?.ModifyNextAttack(ref damage);
        var entry = MakeEntry(source, damage, hits, play, alreadyModified: false, nonAttack: false, isArea: true);
        if (source.Owner.Creature.GetPowerAmount<InstantGratificationPower>() <= 0)
            Area.GetOrCreateValue(combat).Add(entry);
        foreach (var enemy in combat.HittableEnemies.ToArray())
            await AddSnapshot(context, enemy, ForTarget(entry, enemy));
    }

    internal static async Task AddAreaToSummon(Creature creature)
    {
        if (creature.Side != CombatSide.Enemy || creature.CombatState is not { } combat) return;
        if (Entries(creature).Any(entry => entry.IsArea)) return;
        var context = new ThrowingPlayerChoiceContext();
        foreach (var entry in AreaEntries(combat))
            await AddSnapshot(context, creature, entry);
    }

    public static async Task AddSnapshot(PlayerChoiceContext context, Creature target, DelayedAttack entry)
    {
        if (!target.IsAlive || entry.DamagePerHit <= 0 || entry.Hits <= 0) return;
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
        var replacement = attack with
        {
            DamagePerHit = Math.Max(1, attack.DamagePerHit + (adjustHits ? 0 : change)),
            Hits = Math.Max(1, attack.Hits + (adjustHits ? change : 0))
        };
        queue[index] = replacement;
        await PowerCmd.ModifyAmount(context, power, replacement.Total - attack.Total, attack.Source.Owner.Creature, attack.Source);
    }

    public static async Task Resolve(PlayerChoiceContext context, Creature target, bool consume)
    {
        var entries = Entries(target);
        foreach (var entry in entries)
        {
            if (!target.IsHittable) break;
            if (consume && Pending.TryGetValue(target, out var queue)) queue.Remove(entry);
            await DealAndNotify(context, target, entry);
            int percent = entry.Source.Owner.Creature.GetPowerAmount<TimeLoopPower>();
            if (consume && percent > 0 && target.IsHittable)
                await AddSnapshot(context, target, entry with { DamagePerHit = entry.DamagePerHit * percent / 100, IsArea = false });
        }

        if (consume && Entries(target).Count == 0 && target.GetPower<DelayedDamagePower>() is { } power)
        {
            Pending.Remove(target);
            await PowerCmd.Remove(power);
        }
    }

    private static async Task DealAndNotify(PlayerChoiceContext context, Creature target, DelayedAttack entry)
    {
        var previous = Active.Value;
        Active.Value = new Evaluation(target, entry);
        try
        {
            decimal amount = entry.DamagePerHit + entry.VigorousBonus;
            if (entry.IsAttack)
            {
                // Uses the vanilla attack animation until Chronoskimmer has a dedicated Delayed attack animation.
                await DamageCmd.Attack(amount).FromCardCompatibility(entry.Source, entry.Play)
                    .Targeting(target).WithHitCount(entry.Hits).Execute(context);
            }
            else
                for (int i = 0; i < entry.Hits && target.IsHittable; i++)
                    await CreatureCmd.Damage(context, target, amount, entry.Props,
                        entry.Dealer, entry.Source, entry.Play);
        }
        finally { Active.Value = previous; }
        foreach (var flow in entry.Source.Owner.Creature.Powers.OfType<FlowOfTimePower>().ToArray())
            await flow.AfterDelayedDamage(context);
    }

    internal static Task? DeferThorns(PlayerChoiceContext context, Creature thornOwner, Creature? dealer, int amount)
    {
        if (Active.Value is not { } active || !active.Entry.IsAttack || active.Target != thornOwner
            || dealer != active.Entry.Dealer || !dealer.IsPlayer || amount <= 0) return null;
        return AddSnapshot(context, dealer, new DelayedAttack(active.Entry.Source, amount, 1, null,
            IsAttack: false, FixedAmount: true, DamageDealer: thornOwner));
    }

    public override Task BeforeSideTurnEnd(PlayerChoiceContext context, CombatSide side, IEnumerable<Creature> participants)
        => side == CombatSide.Enemy && side == Owner.Side ? Resolve(context, Owner, consume: true) : Task.CompletedTask;

    public override Task AfterDeath(PlayerChoiceContext context, Creature creature, CardModel? source,
        bool wasRemovalPrevented, float deathAnimLength)
    {
        if (creature == Owner && !wasRemovalPrevented) Pending.Remove(creature);
        return Task.CompletedTask;
    }
}

// The live game hooks still calculate damage. Only Slow uses its application-time factor.
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyDamage))]
internal static class DelayedDamageModifiers
{
    private static void Prefix(Creature? target, CardModel? cardSource, CardPlay? cardPlay,
        ref ModifyDamageHookType modifyDamageHookType)
    {
        if (DelayedDamagePower.IsFixed && DelayedDamagePower.MatchingDamage(target, cardSource, cardPlay))
            modifyDamageHookType &= ModifyDamageHookType.Cap;
    }

    private static void Postfix(Creature? target, CardModel? cardSource, CardPlay? cardPlay,
        ModifyDamageHookType modifyDamageHookType, ref decimal __result)
    {
        if (modifyDamageHookType.HasFlag(ModifyDamageHookType.Multiplicative)
            && DelayedDamagePower.MatchingDamage(target, cardSource, cardPlay))
            __result *= DelayedDamagePower.FrozenSlow;
    }
}

[HarmonyPatch(typeof(SlowPower), nameof(SlowPower.ModifyDamageMultiplicative))]
internal static class DelayedSlow
{
    private static bool Prefix(Creature? target, CardModel? cardSource, ref decimal __result)
    {
        if (!DelayedDamagePower.SuppressSlow(target, cardSource)) return true;
        __result = 1m;
        return false;
    }
}

[HarmonyPatch(typeof(FlutterPower), nameof(FlutterPower.ModifyDamageMultiplicative))]
internal static class PreviewFlutter
{
    private static bool Prefix(Creature? target, CardModel? cardSource, ref decimal __result)
    {
        if (!DelayedDamagePower.SkipFlutter(target, cardSource)) return true;
        __result = 1m;
        return false;
    }
}

// Thorns uses a separate damage command. Defer its return hit only while resolving a matching delayed attack.
[HarmonyPatch(typeof(ThornsPower), nameof(ThornsPower.BeforeDamageReceived))]
internal static class DelayedThorns
{
    private static bool Prefix(ThornsPower __instance, PlayerChoiceContext choiceContext, Creature target,
        Creature? dealer, ref Task __result)
    {
        if (target != __instance.Owner || DelayedDamagePower.DeferThorns(choiceContext, target, dealer, __instance.Amount) is not { } pending)
            return true;
        __instance.Flash();
        __result = pending;
        return false;
    }
}
