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
        foreach (var enemy in Owner.CombatState?.HittableEnemies.ToArray() ?? [])
            await DelayedDamagePower.Enqueue(context, enemy, source, Amount, 1);
    }
}

[CustomID("CHRONOSKIMMER-CARD_REPLAY_POWER")]
public sealed class CardReplayPower : ChronoskimmerBuff
{
    internal CardModel? Source { get; set; }

    public override int ModifyCardPlayCount(CardModel card, Creature? target, int playCount)
        => card.Owner.Creature == Owner && card != Source ? playCount + Amount : playCount;

    public override Task AfterCardPlayed(PlayerChoiceContext context, CardPlay play)
        => play.Card.Owner.Creature == Owner && play.Card != Source && play.IsLastInSeries
            ? PowerCmd.Remove(this)
            : Task.CompletedTask;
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

[CustomID("CHRONOSKIMMER-TREACHEROUS_STANCE_POWER")]
public sealed class TreacherousStancePower : ChronoskimmerStance
{
    private bool _spent;

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
        => !_spent && dealer == Owner && cardSource?.Type == CardType.Attack ? 2m : 1m;

    public override Task AfterCardPlayed(PlayerChoiceContext context, CardPlay play)
    {
        if (play.Card.Owner.Creature == Owner && play.Card.Type == CardType.Attack)
            _spent = true;
        return Task.CompletedTask;
    }

    public override Task AfterPlayerTurnStart(PlayerChoiceContext context, Player player)
        => player.Creature == Owner ? CreatureCmd.Kill(Owner, force: true) : Task.CompletedTask;
}

[CustomID("CHRONOSKIMMER-ECHOING_DAMAGE_POWER")]
public sealed class EchoingDamagePower : ChronoskimmerPower
{
    internal CardModel? Source { get; set; }
    public override MegaCrit.Sts2.Core.Entities.Powers.PowerType Type => MegaCrit.Sts2.Core.Entities.Powers.PowerType.Debuff;
    public override MegaCrit.Sts2.Core.Entities.Powers.PowerStackType StackType => MegaCrit.Sts2.Core.Entities.Powers.PowerStackType.Counter;

    public override Task AfterPlayerTurnStart(PlayerChoiceContext context, Player player)
        => Source is { } source && player == source.Owner
            ? DelayedDamagePower.Enqueue(context, Owner, source, Amount, 1)
            : Task.CompletedTask;
}

[CustomID("CHRONOSKIMMER-CHAOS_FORM_POWER")]
public sealed class ChaosFormPower : ChronoskimmerBuff
{
    public override async Task AfterPlayerTurnStart(PlayerChoiceContext context, Player player)
    {
        if (player.Creature != Owner) return;
        await PlayerCmd.GainStars(Amount, player);
        await OstyCmd.Summon(context, player, Amount, this);
        await Mechanics.DiscoverySelection.Run(context, player, _ => true, 0, randomOnly: true, count: Amount, anyColor: true);
    }
}

[CustomID("CHRONOSKIMMER-CONTINGENCY_PLAN_POWER")]
public sealed class ContingencyPlanPower : ChronoskimmerBuff
{
    internal int StartingHp { get; set; }

    public override Task AfterCombatVictory(MegaCrit.Sts2.Core.Rooms.CombatRoom room)
        => CreatureCmd.Heal(Owner, Math.Clamp(StartingHp - Owner.CurrentHp, 0, Amount));
}

[CustomID("CHRONOSKIMMER-DEJAVU_POWER")]
public sealed class DejavuPower : ChronoskimmerPower
{
    private readonly List<DelayedAttack> _remembered = [];
    public override MegaCrit.Sts2.Core.Entities.Powers.PowerType Type => MegaCrit.Sts2.Core.Entities.Powers.PowerType.Debuff;
    public override MegaCrit.Sts2.Core.Entities.Powers.PowerStackType StackType => MegaCrit.Sts2.Core.Entities.Powers.PowerStackType.Single;

    internal void Remember(IEnumerable<DelayedAttack> attacks) => _remembered.AddRange(attacks);

    public override async Task AfterSideTurnEnd(PlayerChoiceContext context, CombatSide side, IEnumerable<Creature> participants)
    {
        // Requeue on the player's turn end so the stored entries join the next enemy turn's queue.
        if (side == Owner.Side) return;
        foreach (var entry in _remembered)
            if (!DelayedDamagePower.Entries(Owner).Contains(entry))
                await DelayedDamagePower.AddSnapshot(context, Owner, entry);
    }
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

    public override async Task AfterPlayerTurnStartEarly(PlayerChoiceContext context, Player player)
    {
        if (player.Creature != Owner || Source is not { } source) return;
        int amount = Amount;
        await PowerCmd.Remove(this);
        if (_tookDamage)
            await CreatureCmd.GainBlock(Owner, amount, ValueProp.Unpowered, null);
        else
            foreach (var enemy in Owner.CombatState?.HittableEnemies.ToArray() ?? [])
                await DelayedDamagePower.Enqueue(context, enemy, source, amount, 1);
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
        int damage = (result.BlockedDamage + result.UnblockedDamage) * Amount / 100;
        await DelayedDamagePower.Enqueue(context, target, cardSource, damage, 1, alreadyModified: true);
    }
}

[CustomID("CHRONOSKIMMER-CHEAT_DEATH_POWER")]
public sealed class CheatDeathPower : ChronoskimmerBuff
{
    private bool _triggered;
    private bool _expired;
    private int _turnEndsRemaining;

    public override bool ShouldDie(Creature creature) => creature != Owner || _expired;

    public override Task AfterPreventingDeath(Creature creature)
    {
        if (creature != Owner || _triggered) return Task.CompletedTask;
        _triggered = true;
        _turnEndsRemaining = Owner.CombatState?.CurrentSide == Owner.Side ? 2 : 1;
        return CreatureCmd.SetCurrentHp(Owner, 1);
    }

    public override decimal ModifyHpLostAfterOstyLate(Creature target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource)
        => target == Owner && _triggered && !_expired ? 0 : amount;

    public override async Task AfterSideTurnEnd(PlayerChoiceContext context, CombatSide side, IEnumerable<Creature> participants)
    {
        if (!_triggered || _expired || side != Owner.Side || --_turnEndsRemaining > 0) return;
        _expired = true;
        await CreatureCmd.Kill(Owner, force: true);
    }
}

[CustomID("CHRONOSKIMMER-REALITY_ENERGY_POWER")]
public sealed class RealityEnergyPower : ChronoskimmerBuff
{
    public override decimal ModifyMaxEnergy(Player player, decimal amount)
        => player.Creature == Owner ? Math.Max(0, amount + Amount) : amount;
}
