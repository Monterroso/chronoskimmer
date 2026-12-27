using BaseLib.Utils.Attributes;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;

namespace Chronoskimmer.ChronoskimmerCode.Powers;

[CustomID("CHRONOSKIMMER-WRATH_POWER")]
public sealed class ChronoskimmerWrathPower : ChronoskimmerBuff
{
    public override PowerStackType StackType => PowerStackType.Single;

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
        => (target == Owner || dealer == Owner)
            && (props.HasFlag(ValueProp.Move) || DelayedDamagePower.MatchingDamage(target, cardSource, cardPlay))
            ? 1.5m : 1m;

    public override Task AfterPowerAmountChanged(PlayerChoiceContext context, PowerModel power, decimal amount,
        Creature? applier, CardModel? cardSource)
        => power is MegaCrit.Sts2.Core.Models.Powers.BlockNextTurnPower && power.Owner == Owner && amount > 0
            ? PowerCmd.Remove(this) : Task.CompletedTask;

    public override Task AfterSideTurnEnd(PlayerChoiceContext context, CombatSide side, IEnumerable<Creature> participants)
        => side == CombatSide.Enemy ? PowerCmd.Remove(this) : Task.CompletedTask;

    public override Task AfterPlayerTurnStartEarly(PlayerChoiceContext context, Player player)
        => player.Creature == Owner ? PowerCmd.Remove(this) : Task.CompletedTask;
}

[CustomID("CHRONOSKIMMER-END_OF_TIME_POWER")]
public sealed class EndOfTimePower : ChronoskimmerBuff
{
    public override PowerStackType StackType => PowerStackType.Single;
    // Playtest 26 card list (#88): the next three attacks deal triple damage.
    internal const int TripledAttacks = 3;
    private int _attacksPlayed;

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
        => _attacksPlayed < TripledAttacks && props.HasFlag(ValueProp.Move) && dealer == Owner
            && cardSource?.Type == CardType.Attack ? 3m : 1m;

    public override Task AfterCardPlayed(PlayerChoiceContext context, CardPlay play)
    {
        if (play.Card.Owner.Creature == Owner && play.Card.Type == CardType.Attack) _attacksPlayed++;
        return Task.CompletedTask;
    }

    public override async Task AfterPlayerTurnStartEarly(PlayerChoiceContext context, Player player)
    {
        if (player.Creature != Owner) return;
        var target = Owner;
        await PowerCmd.Remove(this);
        await CreatureCmd.Damage(context, target, 99999, ValueProp.Unblockable | ValueProp.Unpowered,
            dealer: null, cardSource: null, cardPlay: null);
    }
}
