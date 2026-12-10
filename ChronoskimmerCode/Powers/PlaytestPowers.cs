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
        => props.HasFlag(ValueProp.Move) && (target == Owner || dealer == Owner) ? 1.5m : 1m;

    public override Task AfterSideTurnEnd(PlayerChoiceContext context, CombatSide side, IEnumerable<Creature> participants)
        => side == Owner.Side ? PowerCmd.Remove(this) : Task.CompletedTask;
}

[CustomID("CHRONOSKIMMER-DIVINITY_POWER")]
public sealed class ChronoskimmerDivinityPower : ChronoskimmerBuff
{
    public override PowerStackType StackType => PowerStackType.Single;
    private bool _spent;

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
        => !_spent && props.HasFlag(ValueProp.Move) && dealer == Owner && cardSource?.Type == CardType.Attack ? 3m : 1m;

    public override Task AfterCardPlayed(PlayerChoiceContext context, CardPlay play)
    {
        if (play.Card.Owner.Creature == Owner && play.Card.Type == CardType.Attack) _spent = true;
        return Task.CompletedTask;
    }

    public override Task AfterPlayerTurnStartEarly(PlayerChoiceContext context, Player player)
        => player.Creature == Owner ? CreatureCmd.Kill(Owner, force: true) : Task.CompletedTask;
}
