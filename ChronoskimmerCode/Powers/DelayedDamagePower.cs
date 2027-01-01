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
public sealed record DelayedAttack(CardModel? Source, int DamagePerHit, int Hits, CardPlay? Play,
    bool IsAttack, decimal Slow = 1m, Texture2D? SlowIcon = null, bool IsArea = false,
    decimal VigorousBonus = 0, bool FixedAmount = false, PotionModel? Potion = null, int ReadyRound = 0, Player? DebugOwner = null, decimal PenNibFactor = 1m, object? AreaGroup = null, decimal GigantificationFactor = 1m, decimal VigorBonus = 0)
{
    internal long QueueOrder { get; init; }
    internal bool ReplayArea { get; init; }
    // Playtest 27: Reverberations' share of the hit it echoes (1/3 = 0.333...). Its hits replay the origin's hit
    // sound at this share of the volume, capped at full volume.
    internal float? EchoVolume { get; init; }
    // The damage and single-attack multipliers frozen when the Delayed damage was applied.
    // Every other modifier is applied when the damage resolves.
    public int BaseDamage => DamagePerHit + (int)(VigorousBonus + VigorBonus);
    public IReadOnlyList<DelayedMultiplier> Modifiers => FixedAmount ? [] : FrozenModifiers();
    private DelayedMultiplier[] FrozenModifiers()
    {
        var mods = new List<DelayedMultiplier>();
        if (PenNibFactor != 1m)
        {
            var relic = ModelDb.Relic<MegaCrit.Sts2.Core.Models.Relics.PenNib>();
            mods.Add(new(relic.Title.GetFormattedText(), PenNibFactor, relic.Icon));
        }
        if (GigantificationFactor != 1m)
        {
            var power = ModelDb.Power<GigantificationPower>();
            mods.Add(new(power.Title.GetFormattedText(), GigantificationFactor, power.Icon));
        }
        if (Slow != 1m) mods.Add(new("Slowed", Slow, SlowIcon));
        return mods.ToArray();
    }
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
    private sealed record Evaluation(Creature Target, DelayedAttack Entry, bool SkipFlutter = false,
        decimal FutureMultiplier = 1m, bool ForecastingQueue = false, bool ResolvingEntry = false);
    private static readonly AsyncLocal<Evaluation?> Active = new();
    private static readonly AsyncLocal<IReadOnlyDictionary<Creature, DelayedAttack>?> ActiveArea = new();
    public static bool IsResolving => Active.Value is not null || ActiveArea.Value is not null;

    // Playtest 28: Delayed damage is resolving (its hits are being dealt) in this flow.
    internal static bool IsDealingHits => Active.Value?.ResolvingEntry == true || ActiveArea.Value is not null;
    // Playtest 31: the hits being dealt are area Delayed damage, which plays only its firework sounds.
    internal static bool IsDealingAreaHits => ActiveArea.Value is not null
        || Active.Value is { ResolvingEntry: true, Entry.IsArea: true };

    private static Evaluation? EvaluationFor(Creature? target)
    {
        if (Active.Value is { } active) return active.Target == target ? active : null;
        return target is not null && ActiveArea.Value?.TryGetValue(target, out var entry) == true
            ? new(target, entry, ResolvingEntry: true) : null;
    }

    internal static decimal? AreaDamage(Creature? target, CardModel? source, CardPlay? play)
        => Active.Value is null && ActiveArea.Value is not null && MatchingDamage(target, source, play)
            && EvaluationFor(target) is { } current
            ? current.Entry.DamagePerHit + current.Entry.VigorousBonus + current.Entry.VigorBonus : null;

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

    internal static bool SuppressSlow(Creature? target, CardModel? source)
        => EvaluationFor(target) is { } active && active.Entry.Source == source;

    internal static bool SkipFlutter(Creature? target, CardModel? source)
        => Active.Value is { SkipFlutter: true } active && active.Target == target && active.Entry.Source == source;


    internal static decimal ResolveMultiplier(Creature? target) => EvaluationFor(target) is { } active
        ? active.Entry.Slow * active.Entry.GigantificationFactor * active.FutureMultiplier : 1m;
    internal static bool ForecastAfterIntangible(Creature? target, CardModel? source, CardPlay? play)
        => Active.Value is { } state && (state.ForecastingQueue || (state.Entry.IsAttack && state.Entry.Dealer.GetPowerAmount<InstantGratificationPower>() == 0))
            && !state.ResolvingEntry && MatchingDamage(target, source, play);

    internal static decimal? QueuePenNibFactor(Creature? target, CardModel? source, CardPlay? play)
        => EvaluationFor(target) is { } evaluation && (evaluation.ForecastingQueue || evaluation.ResolvingEntry) && MatchingDamage(target, source, play)
            ? evaluation.Entry.PenNibFactor : null;

    internal static bool IsFixed(Creature? target) => EvaluationFor(target)?.Entry.FixedAmount == true;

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
                Active.Value = new Evaluation(target, entry, SkipFlutter: flutter <= 0, FutureMultiplier: weak * shrink, ForecastingQueue: true);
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
        Active.Value = new Evaluation(target, entry, SkipFlutter: target.GetPowerAmount<FlutterPower>() <= 0,
            FutureMultiplier: expected.WeakMultiplier(entry.Dealer, card) * expected.ShrinkMultiplier);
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
        CardPlay? play = null, bool alreadyModified = false, bool nonAttack = false, float? echoVolume = null)
    {
        if (!target.IsAlive || damage <= 0 || hits <= 0) return;
        if (!alreadyModified && !nonAttack && source.Type == CardType.Attack)
            source.Owner.Relics.OfType<MercuryKnuckles>().FirstOrDefault()?.ModifyNextAttack(ref damage);
        var entry = ForTarget(MakeEntry(source, damage, hits, play, alreadyModified, nonAttack), target);
        if (echoVolume is not null) entry = entry with { EchoVolume = echoVolume };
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
        entry = entry with { AreaGroup = new object(), QueueOrder = ++Orders.GetOrCreateValue(combat).Order };
        if (IsResolving) entry = entry with { ReadyRound = combat.RoundNumber + 1 };
        var entries = enemies.ToDictionary(enemy => enemy, enemy => ForTarget(entry, enemy));
        if (entry.Dealer.GetPowerAmount<InstantGratificationPower>() > 0)
        {
            await DealAreaImmediately(context, combat, entries);
            return;
        }
        Area.GetOrCreateValue(combat).Add(entry);
        UI.DelayedOrbFx.Queued(null, entry);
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
            await AddSnapshot(context, creature, ForTarget(entry, creature), keepReadyRound: true);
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
        if (consume && entry.IsArea && entry.AreaGroup is { } group)
            TriggeredAreaGroups.GetOrCreateValue(group);
        var beforeHit = animate ? UI.DelayedOrbFx.BeginStrike(target, entry, areaTargetOnly: targetOnly,
            reuse: ReusesOrb(entry, consume)) : null;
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

    // Instant Gratification, Time Loop and non-consuming triggers keep the orb that hit.
    private static bool ReusesOrb(DelayedAttack entry, bool consume) => !entry.IsArea && (!consume || Loops(entry)
        || entry.Dealer.GetPowerAmount<InstantGratificationPower>() > 0 && LoopEntry(entry) is not null);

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
            await AddSnapshot(context, target, seed with { DamagePerHit = entry.DamagePerHit });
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
                // Playtest 23: like area entries, the following single-target orbs launch in queue
                // before the current one finishes resolving.
                float singleDelay = Math.Max(0, ChronoskimmerConfig.SingleTargetLaunchDelay) / 1000f;
                for (int next = index + 1; next < pending.Length && !pending[next][0].Entry.IsArea; next++)
                {
                    var (nextTarget, nextEntry) = pending[next][0];
                    UI.DelayedOrbFx.PrepareSingle(nextTarget, nextEntry, (next - index) * singleDelay,
                        DelayedPlayback.SpeedFor(next), ReusesOrb(nextEntry, consume));
                }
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
                    UI.DelayedOrbFx.PrepareArea(branch.Target, branch.Entry,
                        (end - index) * Math.Max(0, ChronoskimmerConfig.AreaLaunchDelay) / 1000f,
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
        && DelayedForecast.ReplayDamage(entry.BaseDamage, entry.Dealer.GetPowerAmount<TimeLoopPower>()) > 0;

    private static async Task<List<List<DamageResult>>> DealArea(PlayerChoiceContext context, ICombatState combat,
        Dictionary<Creature, DelayedAttack> entries, Func<Task>[] waits)
    {
        var first = entries.Values.First();
        Task Impact() => Task.WhenAll(waits.Select(wait => wait()));
        UI.TemporalByrdFx.Play(first);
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

    // Time Loop repeats a percentage of each resolved hit's original Delayed damage, as effect damage.
    private static DelayedAttack? LoopEntry(DelayedAttack entry)
    {
        int percent = entry.Dealer.GetPowerAmount<TimeLoopPower>();
        int damage = DelayedForecast.ReplayDamage(entry.BaseDamage, percent);
        if (damage <= 0) return null;
        return entry with
        {
            DamagePerHit = damage, Hits = 1, IsAttack = false, FixedAmount = true, Slow = 1m, SlowIcon = null,
            VigorousBonus = 0, VigorBonus = 0, PenNibFactor = 1m, GigantificationFactor = 1m, AreaGroup = null, QueueOrder = 0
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
        if (entries.Count > 0) UI.TemporalByrdFx.Play(entries.Values.First());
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
            decimal amount = entry.DamagePerHit + entry.VigorousBonus + entry.VigorBonus;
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
                    if (entry.EchoVolume is { } share && !entry.IsArea && !UI.ReversedHitSounds.WasScheduled(entry.Source))
                        UI.HitSounds.Replay(entry.Source, share);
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

    // Delayed damage resolves before the enemy turn's native end-of-turn effects, so debuffs such as
    // Vulnerable still apply. Intangible the enemy held since its turn started is ticked first,
    // then Nemesis applies its Intangible.
    public override async Task BeforeSideTurnEnd(PlayerChoiceContext context, CombatSide side, IEnumerable<Creature> participants)
    {
        if (side != CombatSide.Enemy || Owner.CombatState is not { } combat
            || !Entries(Owner).Any(entry => !IsDeferred(entry))) return;
        var queue = Orders.GetOrCreateValue(combat);
        if (queue.ResolvingTurnEnd) return;
        queue.ResolvingTurnEnd = true;
        try
        {
            await JoinPendingAreas(combat);
            await DelayedIntangible.TickEnemies(context, combat, participants);
            await ResolveCombat(context, combat, combat.HittableEnemies.ToArray(), consume: true);
        }
        finally { queue.ResolvingTurnEnd = false; }
    }

    // Playtest 32-1: each hit of resolving Delayed damage lets the reversed sound of its next hit play.
    public override Task AfterDamageReceived(PlayerChoiceContext context, Creature target, DamageResult result,
        ValueProp props, Creature? dealer, CardModel? cardSource)
    {
        if (target == Owner && Active.Value is { ResolvingEntry: true } active && active.Target == target)
            UI.ReversedHitSounds.HitDealt(active.Entry);
        return Task.CompletedTask;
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
        ref decimal damage, ref ModifyDamageHookType modifyDamageHookType, out bool __state)
    {
        __state = false;
        if (ChronoskimmerBorrowedTimePower.IsSettling(target))
        {
            // Settled Future Me's Problem debt already contains every modifier.
            modifyDamageHookType = 0;
            return;
        }
        if (!DelayedDamagePower.MatchingDamage(target, cardSource, cardPlay)) return;
        if (modifyDamageHookType != ModifyDamageHookType.Cap && DelayedDamagePower.AreaDamage(target, cardSource, cardPlay) is decimal amount)
            damage = amount;
        if (DelayedDamagePower.IsFixed(target))
            modifyDamageHookType &= ModifyDamageHookType.Cap;
        else if (DelayedDamagePower.ResolveMultiplier(target) != 1m &&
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
        __result *= DelayedDamagePower.ResolveMultiplier(target);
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
