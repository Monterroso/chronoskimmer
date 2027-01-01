using MegaCrit.Sts2.Core.Hooks;
using System.Runtime.CompilerServices;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Nodes.Combat;
using HarmonyLib;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using Chronoskimmer.ChronoskimmerCode.Cards;
using BaseLib.Utils.Attributes;
using BaseLib.Hooks;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;

namespace Chronoskimmer.ChronoskimmerCode.Powers;

[CustomID("CHRONOSKIMMER-FORESEE_CALAMITY_POWER")]
public sealed class ForeseeCalamityPower : ChronoskimmerBuff, IAfterScryed
{
    internal CardModel? Source { get; set; }

    public async Task AfterScryed(PlayerChoiceContext context, Player player, int scryAmount, int discardAmount,
        List<CardModel> seen, List<CardModel> discarded)
    {
        if (player.Creature != Owner || Source is not { } source) return;
        await DelayedDamagePower.EnqueueArea(context, source, Amount, 1);
    }
}

[CustomID("CHRONOSKIMMER-CARD_REPLAY_POWER")]
// Plays specific cards one extra time through the game's own play-count hook (used by Omniscience).
// The game replays the card inside one play series, so Powers come into play twice and
// Exhaust cards are exhausted only after the last play.
public sealed class CardReplayPower : ChronoskimmerBuff
{
    private readonly List<CardModel> _targets = [];

    // Playtest 26: the buff is applied before Omniscience's selection screen opens. Its icon is the former
    // Lessons of the Past buff icon (card_replay_power.png).
    internal static Task<CardReplayPower?> Begin(PlayerChoiceContext context, CardModel source)
    {
        var owner = source.Owner.Creature;
        return PowerCmd.Apply<CardReplayPower>(context, owner, 1, owner, source, silent: true);
    }

    internal static async Task PlayTwice(PlayerChoiceContext context, CardReplayPower? power, CardModel card)
    {
        if (power is null)
        {
            await CardCmd.AutoPlay(context, card, null);
            return;
        }
        power._targets.Add(card);
        try { await CardCmd.AutoPlay(context, card, null); }
        finally
        {
            // The card wasn't played (for example, it was unplayable), so drop the pending replay.
            if (power._targets.Remove(card)) await power.Consume();
        }
    }

    // Nothing was chosen, so the buff applied by Begin goes away again.
    internal Task Cancel() => _targets.Count == 0 ? Consume() : Task.CompletedTask;

    public override int ModifyCardPlayCount(CardModel card, Creature? target, int playCount)
        => _targets.Contains(card) ? playCount + 1 : playCount;

    private static readonly AccessTools.FieldRef<CardPlay, Creature?> PlayTarget =
        AccessTools.FieldRefAccess<CardPlay, Creature?>("<Target>k__BackingField");

    // Playtest 31: an attack that targets one enemy picks a random enemy on each of its two plays, instead of hitting
    // the same enemy twice. The pick uses the run's combat-target RNG, so every peer picks the same enemy.
    public override Task BeforeCardPlayed(CardPlay cardPlay)
    {
        var card = cardPlay.Card;
        if (!_targets.Contains(card) || card.Type != CardType.Attack || card.TargetType != TargetType.AnyEnemy
            || card.CombatState is not { } combat) return Task.CompletedTask;
        try
        {
            var enemies = combat.HittableEnemies;
            if (enemies.Count == 0) return Task.CompletedTask;
            var target = card.Owner.RunState.Rng.CombatTargets.NextItem(enemies);
            PlayTarget(cardPlay) = target;
            card.CurrentTarget = target;
        }
        catch (Exception error)
        {
            MainFile.Logger.Warn($"Could not pick Omniscience's random target: {error.Message}");
        }
        return Task.CompletedTask;
    }

    public override async Task AfterCardPlayed(PlayerChoiceContext context, CardPlay play)
    {
        if (play.IsLastInSeries && _targets.Remove(play.Card)) await Consume();
    }

    private Task Consume()
        => Amount <= 1 ? PowerCmd.Remove(this)
            : PowerCmd.Apply<CardReplayPower>(new ThrowingPlayerChoiceContext(), Owner, -1, Owner, null, silent: true);
}

[CustomID("CHRONOSKIMMER-LOSE_ENERGY_NEXT_TURN_POWER")]
public sealed class LoseEnergyNextTurnPower : ChronoskimmerBuff
{
    public override async Task AfterPlayerTurnStart(PlayerChoiceContext context, Player player)
    {
        if (player.Creature != Owner) return;
        var energy = Amount;
        await PowerCmd.Remove(this);
        await PlayerCmd.LoseEnergy(energy, player);
    }
}

[CustomID("CHRONOSKIMMER-ECHOING_DAMAGE_POWER")]
public sealed class EchoingDamagePower : ChronoskimmerPower
{
    private List<(CardModel Card, int Damage)> _sources = [];
    private Dictionary<Player, int> _lastTurn = [];

    protected override void DeepCloneFields()
    {
        base.DeepCloneFields();
        _sources = [];
        _lastTurn = [];
    }
    public override MegaCrit.Sts2.Core.Entities.Powers.PowerType Type => MegaCrit.Sts2.Core.Entities.Powers.PowerType.Debuff;
    public override MegaCrit.Sts2.Core.Entities.Powers.PowerStackType StackType => MegaCrit.Sts2.Core.Entities.Powers.PowerStackType.Counter;

    internal void Record(CardModel card, int damage) => _sources.Add((card, damage));

    public override async Task AfterPlayerTurnStart(PlayerChoiceContext context, Player player)
    {
        if (player.PlayerCombatState is not { } combat || _lastTurn.GetValueOrDefault(player, -1) == combat.TurnNumber)
            return;
        _lastTurn[player] = combat.TurnNumber;
        foreach (var (card, damage) in _sources.Where(item => item.Card.Owner == player).ToArray())
            await DelayedDamagePower.Enqueue(context, Owner, card, damage, 1, alreadyModified: true, nonAttack: true);
    }

    public override async Task AfterDeath(PlayerChoiceContext context, Creature creature, CardModel? source,
        bool wasRemovalPrevented, float deathAnimLength)
    {
        if (wasRemovalPrevented) return;
        int removed = _sources.Where(item => item.Card.Owner.Creature == creature).Sum(item => item.Damage);
        if (removed == 0) return;
        _sources.RemoveAll(item => item.Card.Owner.Creature == creature);
        if (_sources.Count == 0) await PowerCmd.Remove(this);
        else await PowerCmd.ModifyAmount(context, this, -removed, null, source);
    }
}

[CustomID("CHRONOSKIMMER-CHAOS_FORM_POWER")]
public sealed class ChaosFormPower : ChronoskimmerBuff
{
    private int _discoveryStacks;
    internal void AddDiscoveryStack() => _discoveryStacks++;

    public override async Task AfterPlayerTurnStart(PlayerChoiceContext context, Player player)
    {
        if (player.Creature != Owner) return;
        await PlayerCmd.GainStars(Amount, player);
        await OstyCmd.Summon(context, player, Amount, this);
        for (int i = 0; i < Amount; i++)
        {
            await OrbCmd.Channel(context, OrbModel.GetRandomOrb(player.RunState.Rng.CombatOrbGeneration).ToMutable(), player);
            await Mechanics.DiscoverySelection.Run(context, player, card => card is not ChaosForm, 0,
                randomOnly: i >= _discoveryStacks, anyColor: true);
        }
    }
}

[CustomID("CHRONOSKIMMER-CONTINGENCY_PLAN_POWER")]
public sealed class ContingencyPlanPower : ChronoskimmerBuff
{
    private static readonly ConditionalWeakTable<ICombatState, Dictionary<Creature, int>> StartingHealth = new();

    internal static int StartingHpOf(Creature creature)
        => creature.CombatState is { } combat && StartingHealth.TryGetValue(combat, out var health)
            ? health.GetValueOrDefault(creature, creature.CurrentHp) : creature.CurrentHp;

    [HarmonyPatch(typeof(Hook), nameof(Hook.BeforeCombatStart))]
    private static class CaptureStartingHealth
    {
        private static void Prefix(ICombatState? combatState)
        {
            if (combatState is not null)
                StartingHealth.AddOrUpdate(combatState, combatState.Players.ToDictionary(
                    player => player.Creature, player => player.Creature.CurrentHp));
        }
    }

    private int _startingHp;
    private int CurrentRecovery => Math.Clamp(_startingHp - Owner.CurrentHp, 0, Amount);
    protected override IEnumerable<DynamicVar> CanonicalVars => [new IntVar("Recovery", 0)];

    internal void SetStartingHp(int value)
    {
        _startingHp = value;
        UpdateRecovery();
    }

    private void UpdateRecovery()
    {
        DynamicVars["Recovery"].BaseValue = CurrentRecovery;
        InvokeDisplayAmountChanged();
    }

    public override Task AfterCurrentHpChanged(Creature creature, decimal delta)
    {
        if (creature == Owner) UpdateRecovery();
        return Task.CompletedTask;
    }

    public override Task AfterPowerAmountChanged(PlayerChoiceContext context, PowerModel power, decimal amount,
        Creature? applier, CardModel? cardSource)
    {
        if (power == this) UpdateRecovery();
        return Task.CompletedTask;
    }

    [HarmonyPatch(typeof(NPower), "RefreshAmount")]
    private static class ShowRecovery
    {
        private const string RecoveryName = "ChronoskimmerRecoveryLabel";

        // Playtest 28: the two numbers are stacked instead of written as "a/b", so the counter stays as narrow as
        // other powers' counters. The expected healing sits on top, in a copy of the native amount label, and the
        // maximum healing stays in the native label below it.
        private static void Postfix(NPower __instance)
        {
            if (__instance.GetNodeOrNull<MegaLabel>("%AmountLabel") is not { } label) return;
            var recovery = label.GetParent()?.GetNodeOrNull<MegaLabel>(RecoveryName);
            if (__instance.Model is not ContingencyPlanPower plan)
            {
                recovery?.QueueFree();
                return;
            }
            try
            {
                label.SetTextAutoSize(plan.Amount.ToString());
                if (recovery is null && label.GetParent() is { } parent)
                {
                    recovery = (MegaLabel)label.Duplicate();
                    recovery.Name = RecoveryName;
                    recovery.UniqueNameInOwner = false;
                    parent.AddChild(recovery);
                }
                if (recovery is null) return;
                recovery.Visible = label.Visible;
                recovery.Position = label.Position - new Godot.Vector2(0, Math.Max(14, label.Size.Y * 0.8f));
                recovery.SetTextAutoSize(plan.CurrentRecovery.ToString());
            }
            catch (Exception error)
            {
                MainFile.Logger.Warn($"Could not stack Contingency Plan's counter: {error.Message}");
                label.SetTextAutoSize($"{plan.CurrentRecovery}/{plan.Amount}");
            }
        }
    }

    // Powers are cleared before AfterCombatVictory by the native turn loop.
    public override Task AfterCombatEnd(MegaCrit.Sts2.Core.Rooms.CombatRoom room)
        => Owner.IsAlive && CurrentRecovery > 0 ? CreatureCmd.Heal(Owner, CurrentRecovery) : Task.CompletedTask;
}

[CustomID("CHRONOSKIMMER-DEJAVU_POWER")]
public sealed class DejaVuStrikePower : ChronoskimmerPower
{
    public override MegaCrit.Sts2.Core.Entities.Powers.PowerType Type => MegaCrit.Sts2.Core.Entities.Powers.PowerType.Debuff;
    public override MegaCrit.Sts2.Core.Entities.Powers.PowerStackType StackType => MegaCrit.Sts2.Core.Entities.Powers.PowerStackType.Single;
}

[CustomID("CHRONOSKIMMER-ADAPTIVE_RIPOSTE_POWER")]
public sealed class AdaptiveRipostePower : ChronoskimmerBuff
{
    internal CardModel? Source { get; set; }
    private bool _tookDamage;

    public override Task AfterDamageReceived(PlayerChoiceContext context, Creature target, DamageResult result,
        ValueProp props, Creature? dealer, CardModel? cardSource)
    {
        if (target == Owner && result.UnblockedDamage > 0) _tookDamage = true;
        return Task.CompletedTask;
    }

    public override async Task AfterSideTurnEnd(PlayerChoiceContext context, CombatSide side, IEnumerable<Creature> participants)
    {
        if (side == Owner.Side || !_tookDamage || Source is not { } source || Owner.CombatState is not { } combat) return;
        int amount = Amount;
        await PowerCmd.Remove(this);
        int block = DelayedBlock.Calculate(combat, Owner, amount, source, play: null);
        await DelayedBlock.Enqueue(context, Owner, block, source);
    }

    public override async Task AfterPlayerTurnStartEarly(PlayerChoiceContext context, Player player)
    {
        if (player.Creature != Owner || Source is not { } source) return;
        int amount = Amount;
        await PowerCmd.Remove(this);
        if (_tookDamage && Owner.CombatState is { } combat)
        {
            // Extra turns can begin without an enemy turn to queue the Block.
            int block = DelayedBlock.Calculate(combat, Owner, amount, source, play: null);
            await DelayedBlock.Enqueue(context, Owner, block, source);
            if (Owner.GetPower<BlockNextTurnPower>() is { } pending)
                await DelayedBlock.Resolve(context, pending, consume: true);
        }
        else await DelayedDamagePower.EnqueueArea(context, source, amount, 1);
    }
}

[CustomID("CHRONOSKIMMER-ALL_IN_THEIR_HEADS_POWER")]
public sealed class AllInTheirHeadsPower : ChronoskimmerBuff
{
    public override async Task AfterDamageGiven(PlayerChoiceContext context, Creature? dealer, DamageResult result,
        ValueProp props, Creature target, CardModel? cardSource)
    {
        if (DelayedDamagePower.IsResolving || dealer != Owner || cardSource is null || target.Side == Owner.Side)
            return;
        // Playtest 32: Amount counts ninths (1/3 = 3; playtest 32-1: the upgrade gives 5/9 = 5). Integer division floors
        // once, so 9 damage with 1/3 adds exactly 3, and with 5/9 exactly 5.
        int damage = (result.BlockedDamage + result.UnblockedDamage) * Amount / Ninths;
        if (damage <= 0) return;
        // Playtest 32-1: the echoes of one card play's hits on the same target form one cluster, like the Delayed
        // damage of a multi-hit card. Sword Boomerang hitting one enemy once and another twice gives the first a
        // single orb and the second a 2-orb cluster. Hits of a different size start a new orb.
        if (_echoSource == cardSource && _echoes.TryGetValue(target, out var previous) && previous.Damage == damage
            && DelayedDamagePower.Entries(target).FirstOrDefault(entry => entry.QueueOrder == previous.Order) is { } echo)
        {
            await DelayedDamagePower.ChangeDamage(context, target, echo, 1, adjustHits: true);
            return;
        }
        long newest = LatestOrder(target);
        // Playtest 23: Reverberations is always ability damage.
        await DelayedDamagePower.Enqueue(context, target, cardSource, damage, 1, alreadyModified: true, nonAttack: true,
            echoVolume: Amount / (float)Ninths);
        if (_echoSource != cardSource) _echoes.Clear();
        _echoSource = cardSource;
        if (LatestOrder(target) is var added && added > newest) _echoes[target] = (added, damage);
        else _echoes.Remove(target);
    }

    private readonly Dictionary<Creature, (long Order, int Damage)> _echoes = [];
    private CardModel? _echoSource;

    private static long LatestOrder(Creature target)
        => DelayedDamagePower.Entries(target).Select(entry => entry.QueueOrder).DefaultIfEmpty(0).Max();

    // Each card play starts new echoes.
    public override Task BeforeCardPlayed(CardPlay cardPlay)
    {
        ForgetEchoes();
        return Task.CompletedTask;
    }

    public override Task AfterCardPlayed(PlayerChoiceContext context, CardPlay play)
    {
        ForgetEchoes();
        return Task.CompletedTask;
    }

    private void ForgetEchoes()
    {
        _echoes.Clear();
        _echoSource = null;
    }

    internal const int Ninths = 9;

    // The icon's fraction: thirds when the amount is a whole number of thirds (1/3, 2/3, 3/3), otherwise ninths (4/9).
    internal static string Fraction(int amount) => amount % 3 == 0 ? $"{amount / 3}/3" : $"{amount}/9";

    // How many ninths a change of 1 in the number shown stands for.
    internal static int DisplayStep(int amount) => amount % 3 == 0 ? 3 : 1;
}

[CustomID("CHRONOSKIMMER-REALITY_ENERGY_POWER")]
public sealed class RealityEnergyPower : ChronoskimmerBuff
{
    public override decimal ModifyMaxEnergy(Player player, decimal amount)
        => player.Creature == Owner ? Math.Max(0, amount + Amount) : amount;
}
