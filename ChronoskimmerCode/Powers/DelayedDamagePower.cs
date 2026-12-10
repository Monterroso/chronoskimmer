using System.Runtime.CompilerServices;
using BaseLib.Hooks;
using BaseLib.Utils;
using BaseLib.Utils.Attributes;
using Chronoskimmer.ChronoskimmerCode.Cards;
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
using MegaCrit.Sts2.Core.Runs;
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

        int remainingBlock = block;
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
                    int unblocked = DelayedForecast.ApplyBlock(ref remainingBlock, adjusted);
                    if (flutter > 0 && unblocked > 0 && sources.OfType<FlutterPower>().Any())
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
            bool tookDamage = await DealAndNotify(context, target, entry);
            if (!consume || !target.IsHittable) continue;
            if (tookDamage && target.GetPower<DejaVuStrikePower>() is not null)
                await AddSnapshot(context, target, entry with { IsArea = false });
            if (entry.Dealer == entry.Source.Owner.Creature)
            {
                int percent = entry.Dealer.GetPowerAmount<TimeLoopPower>();
                if (percent > 0)
                    await AddSnapshot(context, target, entry with
                    {
                        DamagePerHit = entry.DamagePerHit * percent / 100,
                        VigorousBonus = entry.VigorousBonus * percent / 100,
                        IsArea = false
                    });
            }
        }
        if (consume) await SyncAmount(context, target);
    }

    internal static async Task PreventIncomingDamage(PlayerChoiceContext context, Creature target, int amount)
    {
        if (amount <= 0 || !Pending.TryGetValue(target, out var queue)) return;
        for (int i = 0; i < queue.Count && amount > 0; i++)
        {
            var entry = queue[i];
            if (!entry.FixedAmount || entry.IsAttack) continue;
            int prevented = Math.Min(amount, entry.Total);
            amount -= prevented;
            int remaining = entry.Total - prevented;
            queue.RemoveAt(i);
            if (remaining == 0)
            {
                i--;
                continue;
            }
            int hits = remaining / entry.DamagePerHit;
            int partial = remaining % entry.DamagePerHit;
            if (partial > 0) queue.Insert(i++, entry with { DamagePerHit = partial, Hits = 1 });
            if (hits > 0) queue.Insert(i, entry with { Hits = hits });
            else i--;
        }
        await SyncAmount(context, target);
    }

    private static async Task SyncAmount(PlayerChoiceContext context, Creature target)
    {
        if (target.GetPower<DelayedDamagePower>() is not { } power) return;
        var remaining = Entries(target);
        if (remaining.Count == 0)
        {
            Pending.Remove(target);
            await PowerCmd.Remove(power);
            return;
        }
        int change = remaining.Sum(entry => entry.Total) - power.Amount;
        if (change != 0)
            await PowerCmd.ModifyAmount(context, power, change, remaining[0].Dealer, remaining[0].Source);
    }

    private static async Task<bool> DealAndNotify(PlayerChoiceContext context, Creature target, DelayedAttack entry)
    {
        var previous = Active.Value;
        Active.Value = new Evaluation(target, entry);
        var results = new List<DamageResult>();
        try
        {
            decimal amount = entry.DamagePerHit + entry.VigorousBonus;
            if (entry.IsAttack)
            {
                // Uses the vanilla attack animation until Chronoskimmer has a dedicated Delayed attack animation.
                var attack = DamageCmd.Attack(amount).FromCardCompatibility(entry.Source, entry.Play)
                    .Targeting(target).WithHitCount(entry.Hits);
                bool canTriggerFatal = entry.Source is TemporalResearch && TemporalResearch.CanTriggerFatal(target);
                await attack.Execute(context);
                results.AddRange(attack.Results.SelectMany(hits => hits));
                if (canTriggerFatal && entry.Source is TemporalResearch research && results.Any(hit => hit.WasTargetKilled))
                    research.Improve();
            }
            else
                for (int i = 0; i < entry.Hits && target.IsHittable; i++)
                    results.AddRange(await CreatureCmd.Damage(context, target, amount, entry.Props,
                        entry.Dealer, entry.Source, entry.Play));
        }
        finally { Active.Value = previous; }
        if (entry.Dealer == entry.Source.Owner.Creature)
            foreach (var flow in entry.Dealer.Powers.OfType<FlowOfTimePower>().ToArray())
                await flow.AfterDelayedDamage(context);
        return results.Any(hit => hit.UnblockedDamage > 0);
    }

    internal static Task? DeferThorns(PlayerChoiceContext context, Creature thornOwner, Creature? dealer,
        CardModel? source, int amount)
    {
        if (Active.Value is not { } active || !active.Entry.IsAttack || active.Target != thornOwner
            || source != active.Entry.Source || dealer != active.Entry.Dealer || !dealer.IsPlayer || amount <= 0) return null;
        return AddSnapshot(context, dealer, new DelayedAttack(active.Entry.Source, amount, 1, null,
            IsAttack: false, FixedAmount: true, DamageDealer: thornOwner));
    }

    public override Task BeforeSideTurnEnd(PlayerChoiceContext context, CombatSide side, IEnumerable<Creature> participants)
        => side == CombatSide.Enemy && Owner.IsEnemy ? Resolve(context, Owner, consume: true) : Task.CompletedTask;

    public override Task AfterSideTurnEnd(PlayerChoiceContext context, CombatSide side, IEnumerable<Creature> participants)
        => side == CombatSide.Enemy && Owner.IsPlayer ? Resolve(context, Owner, consume: true) : Task.CompletedTask;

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
        ref ModifyDamageHookType modifyDamageHookType, out bool __state)
    {
        __state = false;
        if (!DelayedDamagePower.MatchingDamage(target, cardSource, cardPlay)) return;
        if (DelayedDamagePower.IsFixed)
            modifyDamageHookType &= ModifyDamageHookType.Cap;
        else if (DelayedDamagePower.FrozenSlow != 1m &&
            modifyDamageHookType.HasFlag(ModifyDamageHookType.Multiplicative | ModifyDamageHookType.Cap))
        {
            // The frozen multiplier must run before native damage caps.
            modifyDamageHookType &= ~ModifyDamageHookType.Cap;
            __state = true;
        }
    }

    private static void Postfix(IRunState runState, ICombatState? combatState, Creature? target, Creature? dealer,
        ValueProp props, CardModel? cardSource, CardPlay? cardPlay, ModifyDamageHookType modifyDamageHookType,
        CardPreviewMode previewMode, ref IEnumerable<AbstractModel> modifiers, bool __state, ref decimal __result)
    {
        if (!modifyDamageHookType.HasFlag(ModifyDamageHookType.Multiplicative)
            || !DelayedDamagePower.MatchingDamage(target, cardSource, cardPlay)) return;
        __result *= DelayedDamagePower.FrozenSlow;
        if (!__state) return;
        __result = Hook.ModifyDamage(runState, combatState, target, dealer, __result, props, cardSource, cardPlay,
            ModifyDamageHookType.Cap, previewMode, out var caps);
        modifiers = modifiers.Concat(caps).ToArray();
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
    private static readonly Action<PowerModel> Flash =
        AccessTools.MethodDelegate<Action<PowerModel>>(AccessTools.Method(typeof(PowerModel), "Flash"));

    private static bool Prefix(ThornsPower __instance, PlayerChoiceContext choiceContext, Creature target,
        Creature? dealer, ValueProp props, CardModel? cardSource, ref Task __result)
    {
        if (target != __instance.Owner || !props.IsPoweredAttack()
            || DelayedDamagePower.DeferThorns(choiceContext, target, dealer, cardSource, __instance.Amount) is not { } pending)
            return true;
        Flash(__instance);
        __result = pending;
        return false;
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCreatureAddedToCombat))]
internal static class DelayedAreaSummon
{
    private static void Postfix(Creature creature, ref Task __result) => __result = Add(__result, creature);

    private static async Task Add(Task added, Creature creature)
    {
        await added;
        await DelayedDamagePower.AddAreaToSummon(creature);
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterSideTurnEnd))]
internal static class DelayedAreaTurnEnd
{
    private static void Postfix(ICombatState combatState, CombatSide side, ref Task __result)
    {
        if (side == CombatSide.Enemy) __result = Clear(__result, combatState);
    }

    private static async Task Clear(Task turnEnd, ICombatState combat)
    {
        await turnEnd;
        DelayedDamagePower.ClearArea(combat);
    }
}
