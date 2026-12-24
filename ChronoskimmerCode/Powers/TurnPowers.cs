using BaseLib.Utils.Attributes;
using Chronoskimmer.ChronoskimmerCode.Mechanics;
using BaseLib.Extensions;
using BaseLib.Hooks;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;
using BaseLib.Commands;

namespace Chronoskimmer.ChronoskimmerCode.Powers;

public abstract class ChronoskimmerBuff : ChronoskimmerPower
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
}

[CustomID("CHRONOSKIMMER-CURIOSITY_POWER")]
public sealed class CuriosityPower : ChronoskimmerBuff;
[CustomID("CHRONOSKIMMER-TIMELINE_CROSSOVER_POWER")]
public sealed class TimelineCrossoverPower : ChronoskimmerBuff;
[CustomID("CHRONOSKIMMER-INSTANT_GRATIFICATION_POWER")]
public sealed class InstantGratificationPower : ChronoskimmerBuff
{
    public override Task AfterPowerAmountChanged(PlayerChoiceContext context, PowerModel power, decimal amount,
        Creature? applier, CardModel? cardSource)
        => amount > 0 && power is BlockNextTurnPower nextTurn && nextTurn.Owner == Owner
            && Owner.GetPowerAmount<ChronoskimmerBorrowedTimePower>() == 0
            ? DelayedBlock.SettleApplied(nextTurn, (int)amount)
            : Task.CompletedTask;
}
[CustomID("CHRONOSKIMMER-TIME_LOOP_POWER")]
public sealed class TimeLoopPower : ChronoskimmerBuff
{
    public override int DisplayAmount => Math.Min(Amount, 99);
}

[CustomID("CHRONOSKIMMER-MOMENTARY_INSIGHT_POWER")]
public sealed class MomentaryInsightPower : ChronoskimmerBuff, IAfterScryed
{
    private int _scries;
    private int _secondScryDraws;

    internal void AddSecondScryDraw() => _secondScryDraws = Math.Min(Amount, _secondScryDraws + 1);

    public override Task AfterPlayerTurnStartEarly(PlayerChoiceContext context, Player player)
    {
        if (player.Creature == Owner) _scries = 0;
        return Task.CompletedTask;
    }

    public override Task AfterPowerAmountChanged(PlayerChoiceContext context, PowerModel power, decimal amount,
        Creature? applier, CardModel? cardSource)
    {
        if (power == this && amount < 0) _secondScryDraws = Math.Min(Amount, _secondScryDraws);
        return Task.CompletedTask;
    }

    public async Task AfterScryed(PlayerChoiceContext context, Player player, int scryAmount, int discardAmount,
        List<CardModel> seen, List<CardModel> discarded)
    {
        if (player.Creature != Owner || _scries >= 2) return;
        int cards = ++_scries == 1 ? Amount : _secondScryDraws;
        if (cards > 0) await CardPileCmd.Draw(context, cards, player);
    }
}

[CustomID("CHRONOSKIMMER-NIRVANA_POWER")]
public sealed class NirvanaPower : ChronoskimmerBuff, IAfterScryed
{
    public Task AfterScryed(PlayerChoiceContext context, Player player, int scryAmount, int discardAmount,
        List<CardModel> seen, List<CardModel> discarded)
        => player.Creature == Owner
            ? CreatureCmd.GainBlock(Owner, Amount, ValueProp.Unpowered, null)
            : Task.CompletedTask;
}

[CustomID("CHRONOSKIMMER-FORESIGHT_POWER")]
public sealed class ForesightPower : ChronoskimmerBuff
{
    public override Task AfterPlayerTurnStart(PlayerChoiceContext context, Player player)
        => player.Creature == Owner ? OrderedScry.Execute(context, player, Amount) : Task.CompletedTask;
}

[CustomID("CHRONOSKIMMER-SELF_IMPROVEMENT_POWER")]
public sealed class SelfImprovementPower : ChronoskimmerBuff, IAfterScryed
{
    public Task AfterScryed(PlayerChoiceContext context, Player player, int scryAmount, int discardAmount,
        List<CardModel> seen, List<CardModel> discarded)
    {
        if (player.Creature == Owner)
            foreach (var card in discarded.Where(card => card.IsUpgradable))
                CardCmd.Upgrade(card);
        return Task.CompletedTask;
    }
}

[CustomID("CHRONOSKIMMER-NEXT_TURN_DRAW_POWER")]
public sealed class NextTurnDrawPower : ChronoskimmerBuff
{
    public override async Task AfterPlayerTurnStart(PlayerChoiceContext context, Player player)
    {
        if (player.Creature != Owner) return;
        var amount = Amount;
        await PowerCmd.Remove(this);
        await CardPileCmd.Draw(context, amount, player);
    }
}

[CustomID("CHRONOSKIMMER-NEXT_TURN_ENERGY_POWER")]
public sealed class NextTurnEnergyPower : ChronoskimmerBuff
{
    public override async Task AfterPlayerTurnStart(PlayerChoiceContext context, Player player)
    {
        if (player.Creature != Owner) return;
        var amount = Amount;
        await PowerCmd.Remove(this);
        await PlayerCmd.GainEnergy(amount, player);
    }
}

[CustomID("CHRONOSKIMMER-FEWER_CARDS_NEXT_TURN_POWER")]
public sealed class FewerCardsNextTurnPower : ChronoskimmerBuff
{
    public override decimal ModifyHandDraw(Player player, decimal count)
        => player.Creature == Owner ? Math.Max(0, count - Amount) : count;

    public override Task AfterPlayerTurnStartLate(PlayerChoiceContext context, Player player)
        => player.Creature == Owner ? PowerCmd.Remove(this) : Task.CompletedTask;
}

[CustomID("CHRONOSKIMMER-MASTER_REALITY_POWER")]
public sealed class MasterRealityPower : ChronoskimmerBuff
{
    public override Task AfterCardGeneratedForCombat(CardModel card, Player? creator)
    {
        if (card.Owner.Creature == Owner && card.IsUpgradable) CardCmd.Upgrade(card);
        return Task.CompletedTask;
    }
}

[CustomID("CHRONOSKIMMER-INVESTMENT_POWER")]
public sealed class InvestmentPower : ChronoskimmerBuff
{
    public override Task AfterFlush(PlayerChoiceContext context, Player player, IReadOnlyCollection<CardModel> flushedCards, IReadOnlyCollection<CardModel> retainedCards)
    {
        if (player.Creature == Owner)
            foreach (var card in retainedCards.Where(c => !c.EnergyCost.CostsX))
                card.EnergyCost.SetUntilPlayed(Math.Max(0, card.EnergyCost.GetResolved() - Amount), reduceOnly: true);
        return Task.CompletedTask;
    }
}

[CustomID("CHRONOSKIMMER-WANDERLUST_POWER")]
public sealed class WanderlustPower : ChronoskimmerBuff
{
    private int _discountedStacks;

    internal void AddDiscountedStack() => _discountedStacks = Math.Min(Amount, _discountedStacks + 1);

    public override Task AfterPowerAmountChanged(PlayerChoiceContext context, PowerModel power, decimal amount,
        Creature? applier, CardModel? cardSource)
    {
        if (power == this && amount < 0) _discountedStacks = Math.Min(Amount, _discountedStacks);
        return Task.CompletedTask;
    }

    public override async Task AfterPlayerTurnStart(PlayerChoiceContext context, Player player)
    {
        if (player.Creature != Owner) return;
        int discountedStacks = _discountedStacks;
        int stacks = Amount;
        for (int i = 0; i < stacks; i++)
            await DiscoverySelection.Run(context, player, _ => true, i < discountedStacks ? 1 : 0);
    }
}

[CustomID("CHRONOSKIMMER-CHEAT_TIME_POWER")]
public sealed class CheatTimePower : ChronoskimmerBuff
{
    public override async Task AfterSideTurnEnd(PlayerChoiceContext context, CombatSide side, IEnumerable<Creature> participants)
    {
        if (side != Owner.Side || Owner.Player is not { } player) return;
        for (int i = 0; i < Amount; i++)
        {
            var top = PileType.Draw.GetPile(player).Cards.FirstOrDefault();
            if (top is null) break;
            await CardCmd.Exhaust(context, top);
        }
    }
}

[CustomID("CHRONOSKIMMER-EXTRA_TURN_POWER")]
public sealed class ChronoskimmerExtraTurnPower : ChronoskimmerBuff
{
    public override bool ShouldTakeExtraTurn(Player player) => player.Creature == Owner && Amount > 0;
    public override Task AfterTakingExtraTurn(Player player)
        => player.Creature == Owner ? PowerCmd.Decrement(this) : Task.CompletedTask;
}

[CustomID("CHRONOSKIMMER-NEXT_CARD_DISCOUNT_POWER")]
public sealed class NextCardDiscountPower : ChronoskimmerBuff
{
    public override bool TryModifyEnergyCostInCombat(CardModel card, decimal originalCost, out decimal modifiedCost)
    {
        modifiedCost = originalCost;
        if (card.Owner.Creature != Owner || card.EnergyCost.CostsX) return false;
        modifiedCost = Math.Max(0, originalCost - Amount);
        return modifiedCost != originalCost;
    }

    internal CardModel? Source { get; set; }

    public override Task AfterCardPlayed(PlayerChoiceContext context, CardPlay play)
        => play.Card.Owner.Creature == Owner && play.Card != Source ? PowerCmd.Remove(this) : Task.CompletedTask;
}
