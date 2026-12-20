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
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.ValueProps;

namespace Chronoskimmer.ChronoskimmerCode.Powers;

public sealed record DelayedMultiplier(string Name, decimal Factor, Texture2D? Icon, int Additive = 0);
public sealed record DelayedAttack(CardModel? Source, int DamagePerHit, int Hits, CardPlay? Play,
    bool IsAttack, decimal Slow = 1m, Texture2D? SlowIcon = null, bool IsArea = false,
    decimal VigorousBonus = 0, bool FixedAmount = false, PotionModel? Potion = null, int ReadyRound = 0, Player? DebugOwner = null, decimal PenNibFactor = 1m, object? AreaGroup = null, decimal GigantificationFactor = 1m, decimal VigorBonus = 0, long Order = 0)
{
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
    private sealed class AreaTrigger;
    private static readonly ConditionalWeakTable<object, AreaTrigger> TriggeredAreaGroups = new();
    private sealed record Evaluation(Creature Target, DelayedAttack Entry, bool SkipFlutter = false,
        decimal FutureMultiplier = 1m, bool ForecastingQueue = false, bool ResolvingEntry = false);
    private sealed class EvaluationSet
    {
        internal readonly List<Evaluation> Items = [];
        internal Evaluation? For(Creature? target) => Items.FirstOrDefault(item => item.Target == target);
        internal bool HasQueued(CardModel? source, CardPlay? play)
            => Items.Any(item => (item.ForecastingQueue || item.ResolvingEntry)
                && item.Entry.Source == source && item.Entry.Play == play);
    }
    private static readonly AsyncLocal<EvaluationSet?> Active = new();
    private static long _nextOrder;
    internal static long NextOrder() => Interlocked.Increment(ref _nextOrder);
    public static bool IsResolving => Active.Value is { Items.Count: > 0 };
    private static EvaluationSet Single(Evaluation evaluation)
    {
        var set = new EvaluationSet();
        set.Items.Add(evaluation);
        return set;
    }

    public override PowerType Type => PowerType.None;
    public override PowerStackType StackType => PowerStackType.Counter;

    public static IReadOnlyList<DelayedAttack> Entries(Creature target)
        => target.IsAlive && Pending.TryGetValue(target, out var queue) ? queue.ToArray() : [];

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
        => Active.Value?.For(target) is { } active && active.Entry.Source == source
            && active.Entry.Play == play;

    internal static bool IsQueuedSource(CardModel? source, CardPlay? play)
        => Active.Value?.HasQueued(source, play) == true;

    internal static bool SuppressSlow(Creature? target, CardModel? source)
        => Active.Value?.For(target) is { } active && active.Entry.Source == source;

    internal static bool SkipFlutter(Creature? target, CardModel? source)
        => Active.Value?.For(target) is { SkipFlutter: true } active && active.Entry.Source == source;


    internal static decimal ResolveMultiplierFor(Creature? target) => Active.Value?.For(target) is { } active
        ? active.Entry.Slow * active.Entry.GigantificationFactor * active.FutureMultiplier : 1m;
    internal static bool ForecastAfterIntangible(Creature? target, CardModel? source, CardPlay? play)
        => Active.Value?.For(target) is { } state && (state.ForecastingQueue || (state.Entry.IsAttack && state.Entry.Dealer.GetPowerAmount<InstantGratificationPower>() == 0))
            && !state.ResolvingEntry && MatchingDamage(target, source, play);

    internal static decimal? QueuePenNibFactor(Creature? target, CardModel? source, CardPlay? play)
        => Active.Value?.For(target) is { } evaluation && (evaluation.ForecastingQueue || evaluation.ResolvingEntry) && MatchingDamage(target, source, play)
            ? evaluation.Entry.PenNibFactor : null;

    internal static bool IsFixedFor(Creature? target) => Active.Value?.For(target)?.Entry.FixedAmount == true;

    internal sealed record ProjectedHit(int Damage, int DamageBeforeMultipliers, IReadOnlyList<DelayedMultiplier> Modifiers);
    internal sealed record ProjectedEntry(DelayedAttack Attack, IReadOnlyList<ProjectedHit> Hits);
    internal sealed record Projection(DelayedForecast Total, IReadOnlyList<ProjectedEntry> Entries);

    internal static Projection Project(Creature target, IReadOnlyList<DelayedAttack> entries)
    {
        if (target.CombatState is not { } combat) return new(default, []);
        int flutter = target.GetPowerAmount<FlutterPower>();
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
        var intentForecasts = new Dictionary<Creature, EnemyDebuffForecast>();
        foreach (var entry in entries)
        {
            EnemyDebuffForecast expected = default;
            if (entry.IsAttack && !entry.FixedAmount && !intentForecasts.TryGetValue(entry.Dealer, out expected))
            {
                expected = EnemyDebuffForecast.For(entry.Dealer);
                intentForecasts.Add(entry.Dealer, expected);
            }
            decimal weak = entry.Source is { } sourceCard ? expected.WeakMultiplier(entry.Dealer, sourceCard) : 1m;
            decimal shrink = expected.ShrinkMultiplier;
            var hits = new List<ProjectedHit>();
            for (int i = 0; i < entry.Hits; i++)
            {
                var previous = Active.Value;
                Active.Value = Single(new Evaluation(target, entry, SkipFlutter: flutter <= 0, FutureMultiplier: weak * shrink, ForecastingQueue: true));
                try
                {
                    decimal raw = entry.DamagePerHit + entry.VigorousBonus + entry.VigorBonus + expected.TenderRecovery - expected.StrengthLoss;
                    var damage = Hook.ModifyDamage(entry.Owner.RunState, combat, target,
                        entry.Dealer, raw, entry.Props, entry.Source, entry.Play,
                        ModifyDamageHookType.All, CardPreviewMode.None, out var sources);
                    var damageBeforeMultipliers = Hook.ModifyDamage(entry.Owner.RunState, combat, target,
                        entry.Dealer, raw, entry.Props, entry.Source, entry.Play,
                        ModifyDamageHookType.Additive, CardPreviewMode.None, out _);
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
                    if (entry.GigantificationFactor != 1m)
                    {
                        var power = ModelDb.Power<GigantificationPower>();
                        mods.Add(new(power.Title.GetFormattedText(), entry.GigantificationFactor, power.Icon));
                    }
                    if (weak != 1m) mods.Add(new("Incoming Weak", weak, ModelDb.Power<WeakPower>().Icon));
                    if (shrink != 1m) mods.Add(new("Incoming Shrink", shrink, ModelDb.Power<ShrinkPower>().Icon));
                    if (entry.Slow != 1m) mods.Add(new("Slowed", entry.Slow, entry.SlowIcon));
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
                    hits.Add(new(adjusted, (int)damageBeforeMultipliers, mods));
                    if (flutter > 0 && hpLoss > 0 && sources.OfType<FlutterPower>().Any())
                        flutter--;
                }
                finally { Active.Value = previous; }
            }
            rows.Add(new(entry, hits));
        }

        return new(new DelayedForecast(totalDamage, blockedDamage, cappedDamage), rows);
    }

    internal static decimal PreviewHit(CardModel card, Creature target, ICombatState combat, int damage)
    {
        var entry = ForTarget(MakeEntry(card, damage, 1, null, alreadyModified: false, nonAttack: false), target);
        var expected = entry.IsAttack && entry.Dealer.GetPowerAmount<InstantGratificationPower>() == 0
            ? EnemyDebuffForecast.For(entry.Dealer) : default;
        var previous = Active.Value;
        Active.Value = Single(new Evaluation(target, entry, SkipFlutter: target.GetPowerAmount<FlutterPower>() <= 0,
            FutureMultiplier: expected.WeakMultiplier(entry.Dealer, card) * expected.ShrinkMultiplier));
        try
        {
            return Hook.ModifyDamage(card.Owner.RunState, combat, target, entry.Dealer, damage + expected.TenderRecovery - expected.StrengthLoss,
                entry.Props, card, null, ModifyDamageHookType.All, CardPreviewMode.None, out _);
        }
        finally { Active.Value = previous; }
    }

    public override IEnumerable<HealthBarForecastSegment> GetHealthBarForecastSegments(HealthBarForecastContext context)
        => HealthBarForecasts.Single(Project(context.Creature, Entries(context.Creature).Where(entry => !IsDeferred(entry)).ToArray()).Total.HpLoss,
            new Color("00ffc6"), HealthBarForecastDirection.FromRight,
            HealthBarForecastOrder.ForSideTurnEnd(context.Creature, context.Creature.Side));

    private static DelayedAttack MakeEntry(CardModel source, int damage, int hits, CardPlay? play,
        bool alreadyModified, bool nonAttack, bool isArea = false)
    {
        bool isAttack = !nonAttack && source.Type == CardType.Attack;
        bool instant = source.Owner.Creature.GetPowerAmount<InstantGratificationPower>() > 0;
        decimal vigor = !instant && !alreadyModified && isAttack && play is not null && source.Enchantment?.GetType().Name == "Vigorous"
            ? source.Enchantment.EnchantDamageAdditive(damage, ValueProp.Move) : 0m;
        decimal nib = !alreadyModified && isAttack && play is not null && source.Pile?.Type == PileType.Play
            && source.Owner.Relics.OfType<MegaCrit.Sts2.Core.Models.Relics.PenNib>().FirstOrDefault() is { } penNib
                ? penNib.ModifyDamageMultiplicative(null, damage, ValueProp.Move, source.Owner.Creature, source, play) : 1m;
        return new(source, damage, hits, play, isAttack, IsArea: isArea, VigorousBonus: vigor,
            FixedAmount: alreadyModified, PenNibFactor: nib);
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

    public static async Task Enqueue(PlayerChoiceContext context, Creature target, CardModel source, int damage, int hits,
        CardPlay? play = null, bool alreadyModified = false, bool nonAttack = false)
    {
        if (!target.IsAlive || damage <= 0 || hits <= 0) return;
        if (!alreadyModified && !nonAttack && source.Type == CardType.Attack)
            source.Owner.Relics.OfType<MercuryKnuckles>().FirstOrDefault()?.ModifyNextAttack(ref damage);
        var entry = ForTarget(MakeEntry(source, damage, hits, play, alreadyModified, nonAttack), target);
        entry = await DelayedVigor.Capture(context, entry);
        await AddSnapshot(context, target, await DelayedGigantification.Capture(entry));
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
        var entry = MakeEntry(source, damage, hits, play, alreadyModified: false, nonAttack: false, isArea: true);
        entry = await DelayedVigor.Capture(context, entry);
        await AddAreaSnapshots(context, combat, enemies, await DelayedGigantification.Capture(entry));
    }

    private static async Task AddAreaSnapshots(PlayerChoiceContext context, ICombatState combat,
        Creature[] enemies, DelayedAttack entry)
    {
        if (enemies.Length == 0) return;
        entry = entry with { AreaGroup = new object(), Order = NextOrder() };
        if (IsResolving) entry = entry with { ReadyRound = combat.RoundNumber + 1 };
        if (entry.Dealer.GetPowerAmount<InstantGratificationPower>() <= 0)
        {
            Area.GetOrCreateValue(combat).Add(entry);
            UI.DelayedOrbFx.Queued(null, entry);
        }
        foreach (var enemy in enemies)
            await AddSnapshot(context, enemy, ForTarget(entry, enemy));
    }

    internal static async Task AddAreaToSummon(Creature creature)
    {
        if (creature.Side != CombatSide.Enemy || creature.CombatState is not { } combat) return;
        if (Entries(creature).Any(entry => entry.IsArea)) return;
        var context = new ThrowingPlayerChoiceContext();
        foreach (var entry in AreaEntries(combat))
        {
            if (entry.AreaGroup is { } group && TriggeredAreaGroups.TryGetValue(group, out _)) continue;
            await AddSnapshot(context, creature, ForTarget(entry, creature));
        }
    }

    public static async Task AddSnapshot(PlayerChoiceContext context, Creature target, DelayedAttack entry, DelayedAttack? reboundFrom = null)
    {
        if (!target.IsAlive || entry.DamagePerHit <= 0 || entry.Hits <= 0) return;
        if (entry.Order == 0) entry = entry with { Order = NextOrder() };
        if (entry.Dealer.GetPowerAmount<InstantGratificationPower>() > 0)
        {
            await DealImmediately(context, target, entry);
            return;
        }

        if (IsResolving && target.CombatState is { } combat)
            entry = entry with { ReadyRound = Math.Max(entry.ReadyRound, combat.RoundNumber + 1) };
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
        var replacement = attack with
        {
            DamagePerHit = Math.Max(1, attack.DamagePerHit + (adjustHits ? 0 : change)),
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
        int nextRound = (target.CombatState?.RoundNumber ?? 0) + 1;
        foreach (var entry in entries.Where(entry => (owner is null || entry.Owner == owner) && !IsDeferred(entry)))
        {
            if (!target.IsAlive || !target.IsHittable) break;
            if (consume && entry.IsArea && entry.AreaGroup is { } group)
                TriggeredAreaGroups.GetOrCreateValue(group);
            var beforeHit = animate ? UI.DelayedOrbFx.BeginStrike(target, entry, areaTargetOnly: !consume && restoreArea) : null;
            if (consume && Pending.TryGetValue(target, out var queue)) queue.Remove(entry);
            bool instant = entry.Dealer.GetPowerAmount<InstantGratificationPower>() > 0;
            bool tookDamage = instant && consume
                ? await DealImmediately(context, target, entry, beforeHit)
                : await DealAndNotify(context, target, entry, beforeHit);
            if (!consume)
            {
                if (animate && !entry.IsArea && target.IsHittable && beforeHit is not null)
                    UI.DelayedOrbFx.Rebound(target, entry, entry);
                continue;
            }
            if (!target.IsHittable) continue;
            if (!instant && tookDamage && target.GetPower<DejaVuStrikePower>() is not null)
                await AddSnapshot(context, target, entry with { IsArea = false, ReadyRound = nextRound, Order = 0 });
            if (!instant && LoopEntry(entry) is { } repeat)
                await AddSnapshot(context, target, repeat with { ReadyRound = nextRound, Order = 0 }, reboundFrom: animate ? entry : null);
        }
        if (consume) await SyncAmount(context, target);
        else if (animate && restoreArea && target.CombatState is { } combat)
            UI.DelayedOrbFx.RestoreArea(AreaEntries(combat).Where(area => entries.Any(entry => entry.AreaGroup == area.AreaGroup)));
    }

    private const float AreaLaunchStagger = 0.2f;

    private sealed record PendingEvent(long Order, bool Area, List<(Creature Target, DelayedAttack Entry)> Entries);

    internal static async Task ResolveCombat(PlayerChoiceContext context, ICombatState combat, IEnumerable<Creature> creatures,
        bool consume, Player? owner = null, bool animate = true, bool restoreArea = true)
    {
        var targets = creatures.Where(creature => creature.IsAlive).Distinct().ToArray();
        // Multiplayer uses the same ordered resolution, so its orbs strike one after another
        // instead of all damage landing at once. The order comes from synced game state.
        if (!consume)
        {
            foreach (var target in targets.Where(creature => creature.IsAlive))
                await Resolve(context, target, consume, owner, animate, restoreArea);
            return;
        }
        var rows = new List<(Creature Target, DelayedAttack Entry)>();
        foreach (var target in targets)
            foreach (var entry in Entries(target))
                if ((owner is null || entry.Owner == owner) && !IsDeferred(entry)) rows.Add((target, entry));
        if (rows.Count == 0) return;
        var events = new List<PendingEvent>();
        foreach (var group in rows.GroupBy(row => row.Entry.Order).OrderBy(group => group.Key))
        {
            var entries = group.ToList();
            bool area = entries[0].Entry.IsArea && entries[0].Entry.AreaGroup is { } areaGroup
                && entries.All(row => row.Entry.IsArea && ReferenceEquals(row.Entry.AreaGroup, areaGroup));
            events.Add(new(group.Key, area, entries));
        }
        var touched = new HashSet<Creature>();
        for (int index = 0; index < events.Count;)
        {
            if (events[index].Area)
            {
                int end = index;
                while (end < events.Count && events[end].Area) end++;
                var run = events.GetRange(index, end - index);
                foreach (var pending in run)
                    foreach (var row in pending.Entries) touched.Add(row.Target);
                await ResolveAreaRun(context, combat, run, animate);
                index = end;
            }
            else
            {
                foreach (var (target, entry) in events[index].Entries)
                {
                    touched.Add(target);
                    await ResolveSingle(context, target, entry, animate);
                }
                index++;
            }
        }
        foreach (var target in touched)
            if (target.GetPower<DelayedDamagePower>() is not null)
                await SyncAmount(context, target);
    }

    private static async Task ResolveSingle(PlayerChoiceContext context, Creature target, DelayedAttack entry, bool animate)
    {
        if (!target.IsAlive || !target.IsHittable) return;
        int nextRound = (target.CombatState?.RoundNumber ?? 0) + 1;
        if (entry.IsArea && entry.AreaGroup is { } group) TriggeredAreaGroups.GetOrCreateValue(group);
        var beforeHit = animate ? UI.DelayedOrbFx.BeginStrike(target, entry, areaTargetOnly: false) : null;
        if (Pending.TryGetValue(target, out var queue)) queue.Remove(entry);
        bool instant = entry.Dealer.GetPowerAmount<InstantGratificationPower>() > 0;
        bool tookDamage = instant ? await DealImmediately(context, target, entry, beforeHit)
            : await DealAndNotify(context, target, entry, beforeHit);
        if (!target.IsHittable) return;
        if (!instant && tookDamage && target.GetPower<DejaVuStrikePower>() is not null)
            await AddSnapshot(context, target, entry with { IsArea = false, ReadyRound = nextRound, Order = 0 });
        if (!instant && LoopEntry(entry) is { } repeat)
            await AddSnapshot(context, target, repeat with { ReadyRound = nextRound, Order = 0 }, reboundFrom: animate ? entry : null);
    }

    // A run of consecutive area instances launches and bursts one after another. Each
    // instance's children then hit every enemy at once, in queue order, and that instance's
    // damage lands on all enemies together before the next instance's children leave.
    private static async Task ResolveAreaRun(PlayerChoiceContext context, ICombatState combat,
        List<PendingEvent> run, bool animate)
    {
        int nextRound = combat.RoundNumber + 1;
        float bursts = 0;
        for (int i = 0; i < run.Count; i++)
        {
            var entries = run[i].Entries;
            if (entries.Count == 0) continue;
            if (entries[0].Entry.AreaGroup is { } group) TriggeredAreaGroups.GetOrCreateValue(group);
            // The held children are found from the queue, so prepare before removing the entries.
            if (animate)
                bursts = Math.Max(bursts, UI.DelayedOrbFx.PrepareAreaStrike(entries[0].Entry, i * AreaLaunchStagger));
            foreach (var (target, entry) in entries)
                if (Pending.TryGetValue(target, out var queue)) queue.Remove(entry);
        }
        if (animate) await UI.DelayedOrbFx.Delay(bursts);
        foreach (var pending in run)
        {
            if (pending.Entries.Count == 0) continue;
            if (animate) await UI.DelayedOrbFx.ReleaseAreaStrike(pending.Entries[0].Entry.AreaGroup);
            var live = pending.Entries.Where(row => row.Target.IsAlive && row.Target.IsHittable).ToArray();
            if (live.Length == 0 || CombatManager.Instance.IsOverOrEnding) continue;
            bool instant = live[0].Entry.Dealer.GetPowerAmount<InstantGratificationPower>() > 0;
            var took = await DealArea(context, combat, live);
            foreach (var (target, entry) in live)
            {
                if (!target.IsHittable) continue;
                bool damaged = took.GetValueOrDefault(target);
                if (!instant && damaged && target.GetPower<DejaVuStrikePower>() is not null)
                    await AddSnapshot(context, target, entry with { IsArea = false, ReadyRound = nextRound, Order = 0 });
                if (!instant && LoopEntry(entry) is { } repeat)
                    await AddSnapshot(context, target, repeat with { ReadyRound = nextRound, Order = 0 }, reboundFrom: animate ? entry : null);
            }
        }
    }

    private static async Task<Dictionary<Creature, bool>> DealArea(PlayerChoiceContext context, ICombatState combat,
        IReadOnlyList<(Creature Target, DelayedAttack Entry)> rows)
    {
        var took = new Dictionary<Creature, bool>();
        var previous = Active.Value;
        var set = new EvaluationSet();
        foreach (var (target, entry) in rows) set.Items.Add(new Evaluation(target, entry, ResolvingEntry: true));
        Active.Value = set;
        try
        {
            var representative = rows[0].Entry;
            decimal amount = representative.DamagePerHit + representative.VigorousBonus + representative.VigorBonus;
            if (representative.IsAttack && representative.Source is { } source)
            {
                var attack = DamageCmd.Attack(amount).FromCardCompatibility(source, representative.Play)
                    .TargetingAllOpponents(combat).WithHitCount(representative.Hits)
                    .WithNoAttackerAnim().WithWaitBeforeHit(0, 0);
                await attack.Execute(context);
                var results = attack.Results.SelectMany(hits => hits).ToList();
                foreach (var (target, _) in rows)
                    took[target] = results.Any(hit => hit.Receiver == target && hit.UnblockedDamage > 0);
            }
            else
            {
                foreach (var (target, entry) in rows)
                {
                    if (!target.IsAlive || !target.IsHittable) continue;
                    decimal entryAmount = entry.DamagePerHit + entry.VigorousBonus + entry.VigorBonus;
                    for (int hit = 0; hit < entry.Hits && target.IsHittable; hit++)
                    {
                        var results = await CreatureCmd.Damage(context, target, entryAmount, entry.Props,
                            entry.Dealer, entry.Source, entry.Play);
                        if (results.Any(result => result.UnblockedDamage > 0)) took[target] = true;
                    }
                }
            }
        }
        finally { Active.Value = previous; }
        return took;
    }

    private static DelayedAttack? LoopEntry(DelayedAttack entry, bool immediate = false)
    {
        int percent = Math.Min(99, entry.Dealer.GetPowerAmount<TimeLoopPower>());
        // Multiple Time Loop stacks can reach 100%. Keep an immediate chain finite.
        int damage = DelayedForecast.ReplayDamage(entry.DamagePerHit, percent, immediate);
        if (damage <= 0) return null;
        return entry with
        {
            DamagePerHit = damage, IsAttack = false, Slow = 1m, SlowIcon = null,
            VigorousBonus = 0, VigorBonus = 0, PenNibFactor = 1m, GigantificationFactor = 1m, IsArea = false, AreaGroup = null
        };
    }

    private static async Task<bool> DealImmediately(PlayerChoiceContext context, Creature target, DelayedAttack entry,
        Func<Task>? beforeHit = null)
    {
        bool tookDamage = false;
        DelayedAttack? strike = entry;
        while (strike is not null && target.IsHittable)
        {
            tookDamage |= await DealAndNotify(context, target, strike, beforeHit);
            beforeHit = null;
            strike = LoopEntry(strike, immediate: true);
        }
        return tookDamage;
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

    private static async Task<bool> DealAndNotify(PlayerChoiceContext context, Creature target, DelayedAttack entry,
        Func<Task>? beforeHit = null)
    {
        var previous = Active.Value;
        Active.Value = Single(new Evaluation(target, entry, ResolvingEntry: true));
        var results = new List<DamageResult>();
        try
        {
            if (!target.IsAlive || !target.IsHittable || CombatManager.Instance.IsOverOrEnding) return false;
            decimal amount = entry.DamagePerHit + entry.VigorousBonus + entry.VigorBonus;
            if (entry.IsAttack && entry.Source is { } source)
            {
                var attack = DamageCmd.Attack(amount).FromCardCompatibility(source, entry.Play)
                    .Targeting(target).WithHitCount(entry.Hits).WithNoAttackerAnim().WithWaitBeforeHit(0, 0);
                if (beforeHit is not null) attack.BeforeDamage(beforeHit);
                bool canTriggerFatal = entry.Source is Chronology && Chronology.CanTriggerFatal(target);
                await attack.Execute(context);
                results.AddRange(attack.Results.SelectMany(hits => hits));
                if (canTriggerFatal && entry.Source is Chronology research && results.Any(hit => hit.WasTargetKilled))
                    research.Improve();
            }
            else
            {
                for (int i = 0; i < entry.Hits && target.IsHittable; i++)
                {
                    if (beforeHit is not null) await beforeHit();
                    if (!target.IsHittable) break;
                    results.AddRange(await CreatureCmd.Damage(context, target, amount, entry.Props,
                        entry.Dealer, entry.Source, entry.Play));
                }
            }
        }
        finally { Active.Value = previous; }
        return results.Any(hit => hit.UnblockedDamage > 0);
    }

    public override async Task BeforeSideTurnEnd(PlayerChoiceContext context, CombatSide side, IEnumerable<Creature> participants)
    {
        if (side != CombatSide.Enemy || Owner.CombatState is not { } combat
            || !CombatManager.Instance.IsInProgress) return;
        var creatures = combat.HittableEnemies.Where(creature => Entries(creature).Any(entry => !IsDeferred(entry))).ToArray();
        if (creatures.Length == 0) return;
        await DelayedIntangible.TickEnemies(context, combat);
        await ResolveCombat(context, combat, creatures, consume: true, animate: true);
    }

    public override Task AfterDeath(PlayerChoiceContext context, Creature creature, CardModel? source,
        bool wasRemovalPrevented, float deathAnimLength)
    {
        if (creature == Owner && !wasRemovalPrevented) Pending.Remove(creature);
        return Task.CompletedTask;
    }
}

// Apply snapshotted multipliers before the native damage caps.
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyDamage))]
internal static class DelayedDamageModifiers
{
    private static void Prefix(Creature? target, CardModel? cardSource, CardPlay? cardPlay,
        ref ModifyDamageHookType modifyDamageHookType, out bool __state)
    {
        __state = false;
        if (!DelayedDamagePower.MatchingDamage(target, cardSource, cardPlay)) return;
        if (DelayedDamagePower.IsFixedFor(target))
            modifyDamageHookType &= ModifyDamageHookType.Cap;
        else if (DelayedDamagePower.ResolveMultiplierFor(target) != 1m &&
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
        __result *= DelayedDamagePower.ResolveMultiplierFor(target);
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

[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Models.Relics.PenNib), nameof(MegaCrit.Sts2.Core.Models.Relics.PenNib.ModifyDamageMultiplicative))]
internal static class PreviewQueuedPenNib
{
    private static void Postfix(MegaCrit.Sts2.Core.Models.Relics.PenNib __instance, Creature? target,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay, ref decimal __result)
    {
        if (dealer is not null && dealer == __instance.Owner.Creature
            && DelayedDamagePower.QueuePenNibFactor(target, cardSource, cardPlay) is decimal factor)
            __result = factor;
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
        DelayedDamagePower.ClearResolvedArea(combat);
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
