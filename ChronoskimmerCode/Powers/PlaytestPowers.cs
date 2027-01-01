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
        => power is MegaCrit.Sts2.Core.Models.Powers.BlockNextTurnPower or MegaCrit.Sts2.Core.Models.Powers.WeakPower
            && power.Owner == Owner && amount > 0
            ? PowerCmd.Remove(this) : Task.CompletedTask;
    // Playtest 30-1: the power lasts until Delayed block is gained, across turns, instead of ending with the turn.
    // Card list 31: gaining Weak ends it too.
}

[CustomID("CHRONOSKIMMER-END_OF_TIME_POWER")]
public sealed class EndOfTimePower : ChronoskimmerBuff
{
    // Playtest 26 card list (#88): the next three attacks deal triple damage.
    internal const int TripledAttacks = 3;
    // The damage dealt next turn instead of ending the run.
    internal const int Damage = 99999;
    private int _attacksPlayed;

    // Playtest 32-1: the icon shows how many attacks will still deal triple damage, and each attack played uses one.
    // The power's amount counts the Now or Nevers played (each adds three attacks), so it never runs out by itself
    // and still deals its damage next turn after the attacks are used.
    private int Remaining => Math.Max(0, TripledAttacks * Amount - _attacksPlayed);
    public override int DisplayAmount => Remaining;

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
        => Remaining > 0 && props.HasFlag(ValueProp.Move) && dealer == Owner
            && cardSource?.Type == CardType.Attack ? 3m : 1m;

    public override Task AfterCardPlayed(PlayerChoiceContext context, CardPlay play)
    {
        if (play.Card.Owner.Creature == Owner && play.Card.Type == CardType.Attack && Remaining > 0)
        {
            _attacksPlayed++;
            InvokeDisplayAmountChanged();
        }
        return Task.CompletedTask;
    }

    public override async Task AfterPlayerTurnStartEarly(PlayerChoiceContext context, Player player)
    {
        if (player.Creature != Owner) return;
        var target = Owner;
        await PowerCmd.Remove(this);
        await CreatureCmd.Damage(context, target, Damage, ValueProp.Unblockable | ValueProp.Unpowered,
            dealer: null, cardSource: null, cardPlay: null);
    }
}
