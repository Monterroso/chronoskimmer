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
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.ValueProps;

namespace Chronoskimmer.ChronoskimmerCode.Powers;

public sealed record DelayedMultiplier(string Name, decimal Factor, Texture2D? Icon, int Additive = 0);
// DamagePerHit is final: every damage modifier is applied when the Delayed damage is applied.
// Only damage caps and Block are evaluated when it resolves.
public sealed record DelayedAttack(CardModel? Source, int DamagePerHit, int Hits, CardPlay? Play,
    bool IsAttack, bool IsArea = false, PotionModel? Potion = null, int ReadyRound = 0, Player? DebugOwner = null,
    object? AreaGroup = null)
{
    internal long QueueOrder { get; init; }
    internal bool ReplayArea { get; init; }
    internal int? SnapshotBase { get; init; }
    internal IReadOnlyList<DelayedMultiplier> Modifiers { get; init; } = [];
    public int BaseDamage => SnapshotBase ?? DamagePerHit;
    public int Total => DamagePerHit * Hits;
    public ValueProp Props => IsAttack ? ValueProp.Move : ValueProp.Unpowered;
    public Player Owner => Source?.Owner ?? Potion?.Owner ?? DebugOwner!;
    public Creature Dealer => Owner.Creature;
}

[CustomID("CHRONOSKIMMER-DELAYED_DAMAGE_POWER")]
public sealed class DelayedDamagePower : ChronoskimmerPower
{
    private static readonly ConditionalWeakTable<Creature, List<DelayedAttack>> Pending = new();
    private static readonly ConditionalWeakTable<ICombatState, List<DelayedAttack>> Area = new();
    private sealed class CombatQueue
    {
        internal long Order;
        internal bool ResolvingTurnEnd;
    }
    private static readonly ConditionalWeakTable<ICombatState, CombatQueue> Orders = new();
    private static readonly ConditionalWeakTable<AttackCommand, AreaTargets> TargetedAttacks = new();
    private sealed class AreaTargets(IReadOnlyDictionary<Creature, DelayedAttack> entries)
    {
        internal IReadOnlyDictionary<Creature, DelayedAttack> Entries { get; } = entries;
        internal int HitIndex { get; set; }
        internal int MaxHits { get; } = entries.Values.Max(entry => entry.Hits);
    }
    private sealed class AreaTrigger;
    private static readonly ConditionalWeakTable<object, AreaTrigger> TriggeredAreaGroups = new();
    private sealed record Evaluation(Creature? Target, DelayedAttack Entry, bool ForecastingQueue = false,
        bool ResolvingEntry = false, bool Snapshotting = false, bool ChargesCaptured = false);
    private static readonly AsyncLocal<Evaluation?> Active = new();
    private static readonly AsyncLocal<IReadOnlyDictionary<Creature, DelayedAttack>?> ActiveArea = new();
    public static bool IsResolving => Active.Value is not null || ActiveArea.Value is not null;

    private static Evaluation? EvaluationFor(Creature? target)
    {
        if (Active.Value is { } active) return active.Target == target ? active : null;
        return target is not null && ActiveArea.Value?.TryGetValue(target, out var entry) == true
            ? new(target, entry, ResolvingEntry: true) : null;
    }

    internal static decimal? AreaDamage(Creature? target, CardModel? source, CardPlay? play)
        => Active.Value is null && ActiveArea.Value is not null && MatchingDamage(target, source, play)
            && EvaluationFor(target) is { } current
            ? current.Entry.DamagePerHit : null;

    public override PowerType Type => PowerType.None;
    public override PowerStackType StackType => PowerStackType.Counter;

    public static IReadOnlyList<DelayedAttack> Entries(Creature target)
        => target.IsAlive && Pending.TryGetValue(target, out var queue) ? queue.OrderBy(entry => entry.QueueOrder).ToArray() : [];

    internal static IReadOnlyList<DelayedAttack> AreaEntries(ICombatState combat)
        => Area.TryGetValue(combat, out var queue) ? queue.ToArray() : [];

    internal static void ClearArea(ICombatState? combat, Player? owner = null)
    {
        if (combat is null) return;
        if (owner is null) Area.Remove(combat);
        else if (Area.TryGetValue(combat, out var entries)) entries.RemoveAll(entry => entry.Owner == owner);
    }

    internal static void ClearResolvedArea(ICombatState combat)
    {
        if (Area.TryGetValue(combat, out var entries)) entries.RemoveAll(entry => !IsDeferred(entry));
    }

    internal static bool IsDeferred(DelayedAttack attack) =>
        attack.ReadyRound > (attack.Dealer.CombatState?.RoundNumber ?? 0);

    internal static bool MatchingDamage(Creature? target, CardModel? source, CardPlay? play)
        => EvaluationFor(target) is { } active && active.Entry.Source == source && active.Entry.Play == play;

    internal static bool IsQueuedSource(CardModel? source, CardPlay? play)
        => Active.Value is { } active && (active.ForecastingQueue || active.ResolvingEntry)
            && active.Entry.Source == source && active.Entry.Play == play
            || ActiveArea.Value?.Values.Any(entry => entry.Source == source && entry.Play == play) == true;

    // Snapshot evaluations apply the live modifiers. Queued and resolving damage only applies caps.
    internal static bool IsSnapshotting(Creature? target) => Active.Value is { Snapshotting: true } active && active.Target == target;

    // Vigor and Gigantification were already spent and recorded for this play.
    internal static bool ExcludeLiveCharges(Creature? target, CardModel? source, CardPlay? play)
        => Active.Value is { Snapshotting: true, ChargesCaptured: true } active && active.Target == target
            && active.Entry.Source == source && active.Entry.Play == play;

    internal static bool ForecastAfterIntangible(Creature? target, CardModel? source, CardPlay? play)
        => Active.Value is { ForecastingQueue: true } && MatchingDamage(target, source, play);

    internal sealed record ProjectedHit(int Damage, int DamageBeforeMultipliers, IReadOnlyList<DelayedMultiplier> Modifiers);
    internal sealed record ProjectedEntry(DelayedAttack Attack, IReadOnlyList<ProjectedHit> Hits);
    internal sealed record Projection(DelayedForecast Total, IReadOnlyList<ProjectedEntry> Entries);

    internal static Projection Project(Creature target, IReadOnlyList<DelayedAttack> entries)
    {
        if (target.CombatState is not { } combat) return new(default, []);
        int slippery = target.GetPowerAmount<SlipperyPower>();
        var shell = target.GetPower<HardenedShellPower>();
        int? shellRemaining = shell is null ? null
            : combat.CurrentSide == CombatSide.Enemy ? shell.DisplayAmount : shell.Amount;
        int perHitCap = target.GetPowerAmount<HardToKillPower>();
        int totalDamage = 0, blockedDamage = 0, cappedDamage = 0;
        int block = target.Block;
        if (ForecastBlockReset.IsPending(target, combat) && Hook.ShouldClearBlock(combat, target, out _))
            block = 0;

        int remainingBlock = block;
        var rows = new List<ProjectedEntry>();
        var areas = AreaEntries(combat);
        foreach (var entry in entries)
        {
            var (shownBase, shown) = DisplayedCalculation(entry, areas);
            var hits = new List<ProjectedHit>();
            for (int i = 0; i < entry.Hits; i++)
            {
                var previous = Active.Value;
                Active.Value = new Evaluation(target, entry, ForecastingQueue: true);
                try
                {
                    var damage = Hook.ModifyDamage(entry.Owner.RunState, combat, target,
                        entry.Dealer, entry.DamagePerHit, entry.Props, entry.Source, entry.Play,
                        ModifyDamageHookType.All, CardPreviewMode.None, out _);
                    var mods = shown.ToList();
                    int adjusted = Math.Max(0, (int)damage);
                    int unblocked = DelayedForecast.ApplyBlock(ref remainingBlock, adjusted);
                    int previousSlippery = slippery;
                    int? previousShell = shellRemaining;
                    int hpLoss = DelayedForecast.LimitHpLoss(unblocked, perHitCap, ref slippery, ref shellRemaining);
                    totalDamage += adjusted;
                    blockedDamage += adjusted - unblocked;
                    cappedDamage += unblocked - hpLoss;
                    if (previousShell is int shellCap && unblocked > shellCap)
                        mods.Add(new("Hardened Shell", 1m, shell!.Icon, shellCap - unblocked));
                    if (previousSlippery != slippery)
                        mods.Add(new("Slippery", 1m, ModelDb.Power<SlipperyPower>().Icon,
                            1 - Math.Min(unblocked, previousShell ?? unblocked)));
                    hits.Add(new(adjusted, shownBase, mods));
                }
                finally { Active.Value = previous; }
            }
            rows.Add(new(entry, hits));
        }

        return new(new DelayedForecast(totalDamage, blockedDamage, cappedDamage), rows);
    }

    // An area branch starts from the area queue's value and shows only the modifiers that belong to this target.
    // The area queue shows the calculation the targets share.
    private static (int Base, IReadOnlyList<DelayedMultiplier> Modifiers) DisplayedCalculation(DelayedAttack entry,
        IReadOnlyList<DelayedAttack> areas)
    {
        if (!entry.IsArea) return (entry.BaseDamage, entry.Modifiers);
        if (areas.FirstOrDefault(area => ReferenceEquals(area.AreaGroup, entry.AreaGroup)) is not { } shared)
            return (entry.DamagePerHit, []);
        var remaining = shared.Modifiers.ToList();
        var own = new List<DelayedMultiplier>();
        foreach (var modifier in entry.Modifiers)
        {
            int index = remaining.FindIndex(candidate => candidate.Name == modifier.Name
                && candidate.Factor == modifier.Factor && candidate.Additive == modifier.Additive);
            if (index >= 0) remaining.RemoveAt(index);
            else own.Add(modifier);
        }
        return (shared.DamagePerHit, own);
    }

    // Applies every live damage modifier, except caps, as the Delayed damage is applied.
    // A null target gives the dealer-side calculation used by the area queue and late summons.
    private static DelayedAttack Snapshot(DelayedAttack entry, Creature? target, decimal bonus = 0, decimal gigantification = 1m,
        bool chargesCaptured = true)
    {
        if (entry.Dealer.CombatState is not { } combat) return entry;
        decimal raw = entry.DamagePerHit + bonus;
        var previous = Active.Value;
        Active.Value = new Evaluation(target, entry, Snapshotting: true, ChargesCaptured: chargesCaptured);
        try
        {
            var additive = Hook.ModifyDamage(entry.Owner.RunState, combat, target, entry.Dealer, raw, entry.Props,
                entry.Source, entry.Play, ModifyDamageHookType.Additive, CardPreviewMode.None, out _);
            var damage = Hook.ModifyDamage(entry.Owner.RunState, combat, target, entry.Dealer, raw, entry.Props,
                entry.Source, entry.Play, ModifyDamageHookType.Additive | ModifyDamageHookType.Multiplicative,
                CardPreviewMode.None, out var sources);
            var mods = new List<DelayedMultiplier>();
            foreach (var source in sources.Distinct())
            {
                var multiplier = source.ModifyDamageMultiplicative(target, additive, entry.Props,
                        entry.Dealer, entry.Source, entry.Play)
                    * source.ModifyDamageMultiplicativeLate(target, additive, entry.Props,
                        entry.Dealer, entry.Source, entry.Play);
                if (multiplier <= 0 || multiplier == 1m) continue;
                switch (source)
                {
                    case PowerModel power: mods.Add(new(power.Title.GetFormattedText(), multiplier, power.Icon)); break;
                    case RelicModel relic: mods.Add(new(relic.Title.GetFormattedText(), multiplier, relic.Icon)); break;
                    case CardModel card: mods.Add(new(card.Title, multiplier, card.Portrait)); break;
                }
            }
            if (gigantification != 1m)
            {
                var power = ModelDb.Power<GigantificationPower>();
                mods.Add(new(power.Title.GetFormattedText(), gigantification, power.Icon));
                damage *= gigantification;
            }
            return entry with
            {
                DamagePerHit = Math.Max(0, (int)damage), SnapshotBase = Math.Max(0, (int)additive), Modifiers = mods
            };
        }
        finally { Active.Value = previous; }
    }

    internal static decimal PreviewHit(CardModel card, Creature target, ICombatState combat, int damage)
    {
        var entry = MakeEntry(card, damage, 1, null, nonAttack: false);
        return Snapshot(entry, target, chargesCaptured: false).DamagePerHit;
    }

    public override IEnumerable<HealthBarForecastSegment> GetHealthBarForecastSegments(HealthBarForecastContext context)
        => HealthBarForecasts.Single(Project(context.Creature, Entries(context.Creature).Where(entry => !IsDeferred(entry)).ToArray()).Total.HpLoss,
            new Color("00ffc6"), HealthBarForecastDirection.FromRight,
            HealthBarForecastOrder.ForSideTurnEnd(context.Creature, context.Creature.Side));

    private static DelayedAttack MakeEntry(CardModel source, int damage, int hits, CardPlay? play,
        bool nonAttack, bool isArea = false)
    {
        bool isAttack = !nonAttack && source.Type == CardType.Attack;
        return new(source, damage, hits, play, isAttack, IsArea: isArea);
    }

    private static decimal VigorousBonus(DelayedAttack entry)
    {
        if (!entry.IsAttack || entry.Play is null || entry.Source is not { } source) return 0m;
        bool instant = entry.Dealer.GetPowerAmount<InstantGratificationPower>() > 0;
        return !instant && source.Enchantment?.GetType().Name == "Vigorous"
            ? source.Enchantment.EnchantDamageAdditive(entry.DamagePerHit, ValueProp.Move) : 0m;
    }

    // Spends single-attack charges once per play, then freezes every modifier into the entry.
    private static async Task<(decimal Bonus, decimal Gigantification)> CaptureCharges(PlayerChoiceContext context, DelayedAttack entry)
    {
        decimal bonus = VigorousBonus(entry) + await DelayedVigor.Capture(context, entry);
        return (bonus, await DelayedGigantification.Capture(entry));
    }

    public static async Task Enqueue(PlayerChoiceContext context, Creature target, CardModel source, int damage, int hits,
        CardPlay? play = null, bool alreadyModified = false, bool nonAttack = false)
    {
        if (!target.IsAlive || damage <= 0 || hits <= 0) return;
        if (!alreadyModified && !nonAttack && source.Type == CardType.Attack)
            source.Owner.Relics.OfType<MercuryKnuckles>().FirstOrDefault()?.ModifyNextAttack(ref damage);
        var entry = MakeEntry(source, damage, hits, play, nonAttack);
        if (!alreadyModified)
        {
            var (bonus, gigantification) = await CaptureCharges(context, entry);
            entry = Snapshot(entry, target, bonus, gigantification);
        }
        await AddSnapshot(context, target, entry);
    }

    internal static Task EnqueueAreaPotion(PlayerChoiceContext context, PotionModel potion, int damage)
        => potion.Owner.Creature.CombatState is { } combat && damage > 0
            ? AddAreaSnapshots(context, combat, combat.HittableEnemies.ToArray(),
                new(null, damage, 1, null, IsAttack: false, IsArea: true, Potion: potion))
            : Task.CompletedTask;

    internal static async Task EnqueueArea(PlayerChoiceContext context, CardModel source, int damage, int hits, CardPlay? play = null)
    {
        if (source.Owner.Creature.CombatState is not { } combat || damage <= 0 || hits <= 0) return;
        var enemies = combat.HittableEnemies.ToArray();
        if (enemies.Length == 0) return;
        source.Owner.Relics.OfType<MercuryKnuckles>().FirstOrDefault()?.ModifyNextAttack(ref damage);
        var entry = MakeEntry(source, damage, hits, play, nonAttack: false, isArea: true);
        await AddAreaSnapshots(context, combat, enemies, entry, await CaptureCharges(context, entry));
    }

    private static async Task AddAreaSnapshots(PlayerChoiceContext context, ICombatState combat,
        Creature[] enemies, DelayedAttack entry, (decimal Bonus, decimal Gigantification) charges = default)
    {
        if (enemies.Length == 0) return;
        if (charges.Gigantification == 0) charges.Gigantification = 1m;
        entry = entry with { AreaGroup = new object(), QueueOrder = ++Orders.GetOrCreateValue(combat).Order };
        if (IsResolving) entry = entry with { ReadyRound = combat.RoundNumber + 1 };
        var entries = enemies.ToDictionary(enemy => enemy,
            enemy => Snapshot(entry, enemy, charges.Bonus, charges.Gigantification));
        if (entry.Dealer.GetPowerAmount<InstantGratificationPower>() > 0)
        {
            await DealAreaImmediately(context, combat, entries);
            return;
        }
        var area = Snapshot(entry, null, charges.Bonus, charges.Gigantification);
        Area.GetOrCreateValue(combat).Add(area);
        UI.DelayedOrbFx.Queued(null, area);
        foreach (var (enemy, snapshot) in entries)
            await AddSnapshot(context, enemy, snapshot);
    }

    internal static async Task AddAreaToSummon(Creature creature)
    {
        if (creature.Side != CombatSide.Enemy || creature.CombatState is not { } combat) return;
        var existing = Entries(creature).Select(entry => entry.AreaGroup).ToHashSet();
        var context = new ThrowingPlayerChoiceContext();
        foreach (var entry in AreaEntries(combat))
        {
            if (entry.ReplayArea || existing.Contains(entry.AreaGroup)
                || entry.AreaGroup is { } group && TriggeredAreaGroups.TryGetValue(group, out _)) continue;
            // The summon joins the pending area hit, even when it appears while Delayed damage is resolving.
            await AddSnapshot(context, creature, entry, keepReadyRound: true);
        }
    }

    // Enemies summoned or revived after an area attack was applied join its pending hit.
    internal static async Task JoinPendingAreas(ICombatState combat)
    {
        foreach (var enemy in combat.HittableEnemies.ToArray())
            await AddAreaToSummon(enemy);
    }

    public static async Task AddSnapshot(PlayerChoiceContext context, Creature target, DelayedAttack entry, DelayedAttack? reboundFrom = null,
        bool keepReadyRound = false)
    {
        if (!target.IsAlive || entry.DamagePerHit <= 0 || entry.Hits <= 0) return;
        if (entry.Dealer.GetPowerAmount<InstantGratificationPower>() > 0)
        {
            await DealImmediately(context, target, entry);
            return;
        }

        if (target.CombatState is { } combat)
        {
            if (entry.QueueOrder == 0)
                entry = entry with { QueueOrder = ++Orders.GetOrCreateValue(combat).Order };
            if (IsResolving && !keepReadyRound)
                entry = entry with { ReadyRound = Math.Max(entry.ReadyRound, combat.RoundNumber + 1) };
        }
        var queue = Pending.GetOrCreateValue(target);
        queue.Add(entry);
        var applied = await PowerCmd.Apply<DelayedDamagePower>(context, target, entry.Total, entry.Dealer, entry.Source);
        if (applied is null) queue.Remove(entry);
        else if (!entry.IsArea)
        {
            if (reboundFrom is null) UI.DelayedOrbFx.Queued(target, entry);
            else UI.DelayedOrbFx.Rebound(target, entry, reboundFrom);
        }
    }

    public static async Task ChangeDamage(PlayerChoiceContext context, Creature target, DelayedAttack attack,
        int change, bool adjustHits = false)
    {
        if (!Pending.TryGetValue(target, out var queue)) return;
        int index = queue.IndexOf(attack);
        if (index < 0 || target.GetPower<DelayedDamagePower>() is not { } power) return;
        int shownBase = attack.IsArea ? attack.DamagePerHit : attack.BaseDamage;
        int newBase = Math.Max(1, shownBase + (adjustHits ? 0 : change));
        decimal factor = attack.IsArea ? 1m : attack.Modifiers.Where(m => m.Additive == 0)
            .Aggregate(1m, (product, m) => product * m.Factor);
        var replacement = attack with
        {
            DamagePerHit = adjustHits ? attack.DamagePerHit : Math.Max(1, (int)(newBase * factor)),
            SnapshotBase = attack.IsArea || adjustHits ? attack.SnapshotBase : newBase,
            Hits = Math.Max(1, attack.Hits + (adjustHits ? change : 0))
        };
        queue[index] = replacement;
        UI.DelayedOrbFx.Replace(attack, replacement);
        await PowerCmd.ModifyAmount(context, power, replacement.Total - attack.Total, attack.Dealer, attack.Source);
    }

    public static async Task Resolve(PlayerChoiceContext context, Creature target, bool consume, Player? owner = null,
        bool animate = true, bool restoreArea = true)
    {
        var entries = Entries(target);
        foreach (var entry in entries.Where(entry => (owner is null || entry.Owner == owner) && !IsDeferred(entry)))
        {
            if (!target.IsHittable) break;
            await ResolveSingle(context, target, entry, consume, animate, targetOnly: restoreArea);
        }
        if (consume) await SyncAmount(context, target);
        if (animate && restoreArea && target.CombatState is { } combat)
        {
            var touched = entries.Where(entry => entry.IsArea).Select(entry => entry.AreaGroup).ToHashSet();
            var area = AreaEntries(combat).Where(entry => touched.Contains(entry.AreaGroup)).ToArray();
            if (consume && Area.TryGetValue(combat, out var queued))
                queued.RemoveAll(entry => touched.Contains(entry.AreaGroup) && !combat.HittableEnemies.Any(enemy =>
                    Entries(enemy).Any(branch => branch.AreaGroup == entry.AreaGroup)));
            UI.DelayedOrbFx.RestoreArea(area.Where(entry => AreaEntries(combat).Contains(entry)));
        }
    }

    private static async Task ResolveSingle(PlayerChoiceContext context, Creature target, DelayedAttack entry,
        bool consume, bool animate, bool targetOnly)
    {
        if (!target.IsHittable || !Pending.TryGetValue(target, out var queue) || !queue.Contains(entry)) return;
        static bool instantLoop(DelayedAttack attack) => attack.Dealer.GetPowerAmount<InstantGratificationPower>() > 0
            && LoopEntry(attack) is not null;
        if (consume && entry.IsArea && entry.AreaGroup is { } group)
            TriggeredAreaGroups.GetOrCreateValue(group);
        var beforeHit = animate ? UI.DelayedOrbFx.BeginStrike(target, entry, areaTargetOnly: targetOnly,
            reuse: !entry.IsArea && (!consume || Loops(entry) || instantLoop(entry))) : null;
        if (consume) queue.Remove(entry);
        bool instant = entry.Dealer.GetPowerAmount<InstantGratificationPower>() > 0;
        if (instant && consume)
        {
            await DealImmediately(context, target, entry, beforeHit);
            return;
        }
        var results = await DealAndNotify(context, target, entry, beforeHit);
        await DelayedAttackReactions.Apply(context, entry, results);
        if (consume && target.CombatState is { } combat)
        {
            await ReapplyDejaVu(context, target, entry, combat.RoundNumber + 1, EffectiveDamage(results, target) > 0);
            foreach (var result in results.Where(result => result.Receiver == target))
            {
                if (!target.IsHittable || LoopEntry(entry) is not { } repeat) continue;
                if (repeat.IsArea)
                    await QueueAreaReplay(context, combat, entry, [(target, repeat)], animate);
                else
                    await AddSnapshot(context, target, repeat with { ReadyRound = combat.RoundNumber + 1 },
                        reboundFrom: animate ? entry : null);
            }
        }
        else if (animate && !entry.IsArea && target.IsHittable && beforeHit is not null)
            UI.DelayedOrbFx.Rebound(target, entry, entry);
    }

    private static async Task ReapplyDejaVu(PlayerChoiceContext context, Creature target, DelayedAttack entry,
        int nextRound, bool tookDamage)
    {
        if (tookDamage && target.IsHittable && target.GetPower<DejaVuStrikePower>() is not null)
            await AddSnapshot(context, target, entry with { IsArea = false, AreaGroup = null, ReadyRound = nextRound, QueueOrder = 0 });
    }

    private static int EffectiveDamage(IEnumerable<DamageResult> damage, Creature target)
        => damage.Where(result => result.Receiver == target).Sum(result => result.UnblockedDamage);

    private static async Task QueueAreaReplay(PlayerChoiceContext context, ICombatState combat, DelayedAttack original,
        IReadOnlyList<(Creature Target, DelayedAttack Entry)> branches, bool animate)
    {
        if (branches.Count == 0) return;
        var seed = branches[0].Entry with
        {
            AreaGroup = new object(), QueueOrder = ++Orders.GetOrCreateValue(combat).Order,
            ReadyRound = combat.RoundNumber + 1, ReplayArea = true
        };
        Area.GetOrCreateValue(combat).Add(seed);
        if (animate) UI.DelayedOrbFx.ReboundArea(seed, original);
        else UI.DelayedOrbFx.Queued(null, seed);
        foreach (var (target, entry) in branches)
            await AddSnapshot(context, target, seed with { DamagePerHit = entry.DamagePerHit, SnapshotBase = null });
    }

    internal static async Task ResolveCombat(PlayerChoiceContext context, ICombatState combat,
        IReadOnlyList<Creature> targets, bool consume, Player? owner = null)
    {
        var pending = targets.SelectMany(target => Entries(target)
                .Where(entry => !IsDeferred(entry) && (owner is null || entry.Owner == owner))
                .Select(entry => (Target: target, Entry: entry)))
            .OrderBy(item => item.Entry.QueueOrder)
            .GroupBy(item => item.Entry.AreaGroup ?? item.Entry, ReferenceEqualityComparer.Instance)
            .Select(group => group.ToArray()).ToArray();

        for (int index = 0; index < pending.Length; index++)
        {
            if (CombatManager.Instance.IsOverOrEnding) break;
            var group = pending[index];
            if (!group[0].Entry.IsArea)
            {
                await DelayedPlayback.Run(index, () =>
                    ResolveSingle(context, group[0].Target, group[0].Entry, consume, animate: true, targetOnly: false));
                continue;
            }

            int end = index;
            while (end < pending.Length && pending[end][0].Entry.IsArea)
            {
                var branch = pending[end].FirstOrDefault(item => item.Target.IsHittable
                    && Pending.TryGetValue(item.Target, out var queue) && queue.Contains(item.Entry));
                if (branch.Entry is not null)
                    UI.DelayedOrbFx.PrepareArea(branch.Target, branch.Entry, (end - index) * 0.15f,
                        DelayedPlayback.SpeedFor(end), replay: consume && Loops(branch.Entry));
                end++;
            }
            for (; index < end && !CombatManager.Instance.IsOverOrEnding; index++)
                await DelayedPlayback.Run(index, () => ResolveArea(context, combat, pending[index], consume));
            index = end - 1;
        }

        if (consume)
            foreach (var target in targets) await SyncAmount(context, target);
        else UI.DelayedOrbFx.RestoreArea(AreaEntries(combat).Where(entry => owner is null || entry.Owner == owner));
    }

    private static async Task ResolveArea(PlayerChoiceContext context, ICombatState combat,
        (Creature Target, DelayedAttack Entry)[] group, bool consume)
    {
        var areaGroup = group[0].Entry.AreaGroup;
        var entries = group.Where(item => item.Target.IsHittable && Pending.TryGetValue(item.Target, out var queue)
            && queue.Contains(item.Entry)).ToDictionary(item => item.Target, item => item.Entry);
        // A previous burst can summon creatures after this group was snapshotted.
        foreach (var enemy in combat.HittableEnemies)
            if (!entries.ContainsKey(enemy) && Entries(enemy).FirstOrDefault(entry =>
                entry.AreaGroup == areaGroup && !IsDeferred(entry)) is { } branch)
                entries.Add(enemy, branch);
        if (entries.Count == 0) return;
        var first = entries.Values.First();
        if (consume)
        {
            if (first.AreaGroup is { } area) TriggeredAreaGroups.GetOrCreateValue(area);
            foreach (var (target, entry) in entries)
                Pending.GetOrCreateValue(target).Remove(entry);
        }

        var waits = entries.Select(pair => UI.DelayedOrbFx.BeginStrike(pair.Key, pair.Value,
            replay: consume && Loops(pair.Value))).OfType<Func<Task>>().ToArray();
        if (consume && first.Dealer.GetPowerAmount<InstantGratificationPower>() > 0)
        {
            await DealAreaImmediately(context, combat, entries, waits.Length == 0 ? null : waits);
            return;
        }
        var results = await DealArea(context, combat, entries, waits);
        foreach (var (target, entry) in entries)
            await DelayedAttackReactions.Apply(context, entry,
                results.SelectMany(hit => hit).Where(result => result.Receiver == target).ToArray());
        if (!consume) return;
        foreach (var (target, entry) in entries)
            await ReapplyDejaVu(context, target, entry, combat.RoundNumber + 1,
                results.Any(hit => EffectiveDamage(hit, target) > 0));
        foreach (var hit in results)
            await QueueAreaReplay(context, combat, first, ReplayBranches(entries, hit), animate: true);
        UI.DelayedOrbFx.DropReplay(first.AreaGroup);
    }

    // Time Loop re-queues the entry when it resolves without Instant Gratification.
    private static bool Loops(DelayedAttack entry) => entry.Dealer.GetPowerAmount<TimeLoopPower>() > 0
        && entry.Dealer.GetPowerAmount<InstantGratificationPower>() == 0
        && DelayedForecast.ReplayDamage(entry.DamagePerHit, entry.Dealer.GetPowerAmount<TimeLoopPower>()) > 0;

    private static async Task<List<List<DamageResult>>> DealArea(PlayerChoiceContext context, ICombatState combat,
        Dictionary<Creature, DelayedAttack> entries, Func<Task>[] waits)
    {
        var first = entries.Values.First();
        Task Impact() => Task.WhenAll(waits.Select(wait => wait()));
        var areaTargets = new AreaTargets(entries);
        int count = entries.Values.Max(entry => entry.Hits);
        var results = new List<List<DamageResult>>();
        var previous = ActiveArea.Value;
        ActiveArea.Value = entries;
        try
        {
            bool useDirectAttackDamage = first.IsAttack && DelayedAttackCompatibility.UseDirectDamage(first.Owner.RunState.Players.Count > 1);
            if (first.IsAttack && first.Source is { } source && !useDirectAttackDamage)
            {
                var attack = DamageCmd.Attack(first.DamagePerHit).FromCardCompatibility(source, first.Play)
                    .TargetingAllOpponents(combat).WithHitCount(count).WithNoAttackerAnim().WithWaitBeforeHit(0, 0)
                    .BeforeDamage(async () =>
                    {
                        await Impact();
                        areaTargets.HitIndex++;
                    });
                TargetedAttacks.Add(attack, areaTargets);
                try { await attack.Execute(context); }
                finally { TargetedAttacks.Remove(attack); }
                results.AddRange(attack.Results);
            }
            else
            {
                for (int hit = 0; hit < count; hit++)
                {
                    if (first.Dealer.IsDead) break;
                    var targets = entries.Where(pair => pair.Key.IsHittable && pair.Value.Hits > hit)
                        .Select(pair => pair.Key).ToArray();
                    if (targets.Length == 0) break;
                    await Impact();
                    results.Add((await CreatureCmd.Damage(context, targets, first.DamagePerHit, first.Props,
                        first.Dealer, first.Source, first.Play)).ToList());
                }
                if (useDirectAttackDamage && results.Count > 0)
                    CombatManager.Instance.History.CreatureAttacked(combat, first.Dealer, results.SelectMany(hit => hit).ToArray());
            }
        }
        finally { ActiveArea.Value = previous; }

        return results;
    }

    [HarmonyPatch(typeof(AttackCommand), "GetPossibleTargets")]
    private static class FilterAreaTargets
    {
        private static void Postfix(AttackCommand __instance, ref IReadOnlyList<Creature> __result)
        {
            if (TargetedAttacks.TryGetValue(__instance, out var area))
                __result = __result.Where(target => area.Entries.TryGetValue(target, out var entry)
                    && (entry.Hits > area.HitIndex || entry.Hits == area.MaxHits)).ToArray();
        }
    }

    // Time Loop repeats a percentage of each resolved hit's original Delayed damage.
    private static DelayedAttack? LoopEntry(DelayedAttack entry)
    {
        int percent = entry.Dealer.GetPowerAmount<TimeLoopPower>();
        int damage = DelayedForecast.ReplayDamage(entry.DamagePerHit, percent);
        if (damage <= 0) return null;
        return entry with
        {
            DamagePerHit = damage, Hits = 1, IsAttack = false, SnapshotBase = null, Modifiers = [],
            AreaGroup = null, QueueOrder = 0
        };
    }

    private static (Creature Target, DelayedAttack Entry)[] ReplayBranches(
        Dictionary<Creature, DelayedAttack> entries, List<DamageResult> hit)
        => entries.Select(pair => (Target: pair.Key, Entry: pair.Value))
            .Where(pair => pair.Target.IsHittable)
            .Where(pair => hit.Any(result => result.Receiver == pair.Target))
            .Select(pair => (pair.Target, Repeat: LoopEntry(pair.Entry)))
            .Where(pair => pair.Repeat is not null)
            .Select(pair => (pair.Target, pair.Repeat!)).ToArray();

    private static async Task DealAreaImmediately(PlayerChoiceContext context, ICombatState combat,
        Dictionary<Creature, DelayedAttack> entries, Func<Task>[]? firstWaits = null)
    {
        var strikes = new Queue<Dictionary<Creature, DelayedAttack>>();
        strikes.Enqueue(entries);
        while (strikes.TryDequeue(out var wave) && !CombatManager.Instance.IsOverOrEnding)
        {
            foreach (var enemy in wave.Keys.Where(enemy => !enemy.IsHittable).ToArray()) wave.Remove(enemy);
            if (wave.Count == 0) continue;
            if (firstWaits is null && wave.Values.Any(entry => entry.ReplayArea)) DelayedPlayback.Accelerate();
            var waits = firstWaits ?? wave.Select(pair =>
                UI.DelayedOrbFx.ImmediateStrike(pair.Key, pair.Value, pair.Value.ReplayArea,
                    LoopEntry(pair.Value) is not null)).OfType<Func<Task>>().ToArray();
            firstWaits = null;
            var results = await DealArea(context, combat, wave, waits);
            foreach (var (target, entry) in wave)
                await DelayedAttackReactions.Apply(context, entry,
                    results.SelectMany(hit => hit).Where(result => result.Receiver == target).ToArray());
            foreach (var hit in results)
            {
                var branches = ReplayBranches(wave, hit);
                if (branches.Length > 0)
                    strikes.Enqueue(branches.ToDictionary(pair => pair.Target, pair => pair.Entry with { ReplayArea = true }));
            }
        }
    }

    private static async Task DealImmediately(PlayerChoiceContext context, Creature target, DelayedAttack entry,
        Func<Task>? beforeHit = null)
    {
        var strikes = new Queue<DelayedAttack>();
        strikes.Enqueue(entry);
        bool repeat = false;
        while (strikes.TryDequeue(out var strike) && target.IsHittable && !CombatManager.Instance.IsOverOrEnding)
        {
            var results = await DealAndNotify(context, target, strike,
                beforeHit ?? UI.DelayedOrbFx.ImmediateStrike(target, strike, repeat, LoopEntry(strike) is not null));
            await DelayedAttackReactions.Apply(context, strike, results);
            beforeHit = null;
            // Each repeat counts as another instance of Delayed damage for the playback speed.
            if (repeat) DelayedPlayback.Accelerate();
            repeat = true;
            foreach (var result in results.Where(result => result.Receiver == target))
                if (LoopEntry(strike) is { } reapply) strikes.Enqueue(reapply);
        }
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

    private static async Task<List<DamageResult>> DealAndNotify(PlayerChoiceContext context, Creature target, DelayedAttack entry,
        Func<Task>? beforeHit = null)
    {
        var previous = Active.Value;
        Active.Value = new Evaluation(target, entry, ResolvingEntry: true);
        var results = new List<DamageResult>();
        try
        {
            var combat = target.CombatState;
            decimal amount = entry.DamagePerHit;
            bool useDirectAttackDamage = entry.IsAttack && DelayedAttackCompatibility.UseDirectDamage(entry.Owner.RunState.Players.Count > 1);
            bool canTriggerFatal = entry.IsAttack && entry.Source is Chronology && Chronology.CanTriggerFatal(target);
            if (entry.IsAttack && entry.Source is { } source && !useDirectAttackDamage)
            {
                var attack = DamageCmd.Attack(amount).FromCardCompatibility(source, entry.Play)
                    .Targeting(target).WithHitCount(entry.Hits).WithNoAttackerAnim().WithWaitBeforeHit(0, 0);
                if (beforeHit is not null) attack.BeforeDamage(beforeHit);
                await attack.Execute(context);
                results.AddRange(attack.Results.SelectMany(hits => hits));
            }
            else
            {
                for (int i = 0; i < entry.Hits && target.IsHittable; i++)
                {
                    if (beforeHit is not null) await beforeHit();
                    if (!target.IsHittable || entry.Dealer.IsDead) break;
                    results.AddRange(await CreatureCmd.Damage(context, target, amount, entry.Props,
                        entry.Dealer, entry.Source, entry.Play));
                }
                if (useDirectAttackDamage && results.Count > 0 && combat is not null)
                    CombatManager.Instance.History.CreatureAttacked(combat, entry.Dealer, results);
            }

            if (canTriggerFatal && entry.Source is Chronology research && results.Any(hit => hit.WasTargetKilled))
                research.Improve();
        }
        finally { Active.Value = previous; }
        return results;
    }

    // Delayed damage resolves after every native end-of-turn effect, so Intangible gained at
    // the end of the enemy turn caps it and Intangible that expires has already been removed.
    internal static async Task ResolveTurnEnd(ICombatState combat)
    {
        if (CombatManager.Instance.IsOverOrEnding) return;
        var queue = Orders.GetOrCreateValue(combat);
        if (queue.ResolvingTurnEnd) return;
        queue.ResolvingTurnEnd = true;
        try
        {
            await JoinPendingAreas(combat);
            var targets = combat.HittableEnemies.ToArray();
            if (targets.Any(target => Entries(target).Any(entry => !IsDeferred(entry))))
                await ResolveCombat(new ThrowingPlayerChoiceContext(), combat, targets, consume: true);
        }
        finally { queue.ResolvingTurnEnd = false; }
    }

    public override Task AfterDeath(PlayerChoiceContext context, Creature creature, CardModel? source,
        bool wasRemovalPrevented, float deathAnimLength)
    {
        if (creature == Owner && !wasRemovalPrevented) Pending.Remove(creature);
        return Task.CompletedTask;
    }
}

// Queued Delayed damage already contains its modifiers. Resolution and forecasts only apply caps.
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyDamage))]
internal static class DelayedDamageModifiers
{
    private static void Prefix(Creature? target, CardModel? cardSource, CardPlay? cardPlay,
        ref decimal damage, ref ModifyDamageHookType modifyDamageHookType)
    {
        if (ChronoskimmerBorrowedTimePower.IsSettling(target))
        {
            // Settled Future Me's Problem debt already contains every modifier.
            modifyDamageHookType = 0;
            return;
        }
        if (DelayedDamagePower.IsSnapshotting(target) || !DelayedDamagePower.MatchingDamage(target, cardSource, cardPlay)) return;
        if (modifyDamageHookType != ModifyDamageHookType.Cap && DelayedDamagePower.AreaDamage(target, cardSource, cardPlay) is decimal amount)
            damage = amount;
        modifyDamageHookType &= ModifyDamageHookType.Cap;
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

    [HarmonyPatch(typeof(Hook), nameof(Hook.AfterCombatEnd))]
    private static class ClearAfterCombat
    {
        private static void Postfix(ICombatState? combatState) => DelayedDamagePower.ClearArea(combatState);
    }

    private static async Task Clear(Task turnEnd, ICombatState combat)
    {
        await turnEnd;
        await DelayedDamagePower.ResolveTurnEnd(combat);
        DelayedDamagePower.ClearResolvedArea(combat);
    }
}

// Revived enemies, such as reattached Decimillipede segments, join pending area hits.
[HarmonyPatch]
internal static class DelayedAreaRevive
{
    private static IEnumerable<System.Reflection.MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(CreatureCmd), nameof(CreatureCmd.Heal));
        yield return AccessTools.Method(typeof(CreatureCmd), nameof(CreatureCmd.SetCurrentHp));
    }

    private static void Prefix(Creature creature, out bool __state) => __state = creature.IsDead;

    private static void Postfix(Creature creature, bool __state, ref Task __result)
    {
        if (__state && creature.IsEnemy) __result = Join(__result, creature);
    }

    private static async Task Join(Task native, Creature creature)
    {
        await native;
        if (creature.IsAlive) await DelayedDamagePower.AddAreaToSummon(creature);
    }
}


[HarmonyPatch(typeof(Creature), nameof(Creature.AfterTurnStart))]
internal static class ForecastBlockReset
{
    private sealed class RoundMarker { internal int Round = -1; }
    private static readonly ConditionalWeakTable<Creature, RoundMarker> Started = new();

    internal static bool IsPending(Creature target, ICombatState combat)
    {
        if (combat.CurrentSide != target.Side) return true;
        return target.IsEnemy && target.Monster?.SpawnedThisTurn != true
            && (!Started.TryGetValue(target, out var marker) || marker.Round != combat.RoundNumber);
    }

    private static void Postfix(Creature __instance, CombatSide side, ref Task __result)
    {
        if (side == CombatSide.Enemy && __instance.IsEnemy && __instance.CombatState is { } combat)
            __result = MarkTurnStarted(__result, __instance, combat.RoundNumber);
    }

    private static async Task MarkTurnStarted(Task native, Creature target, int round)
    {
        await native;
        Started.GetOrCreateValue(target).Round = round;
    }
}
