using BaseLib.Utils.Attributes;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;

namespace Chronoskimmer.ChronoskimmerCode.Powers;

public abstract class ChronoskimmerStance : ChronoskimmerBuff
{
    public override PowerStackType StackType => PowerStackType.Single;

    public static async Task Enter<T>(PlayerChoiceContext context, CardModel source, int amount)
        where T : ChronoskimmerStance
    {
        var owner = source.Owner.Creature;
        if (owner.Powers.OfType<T>().Any()) return;
        foreach (var previous in owner.Powers.OfType<ChronoskimmerStance>().ToArray())
        {
            await PowerCmd.Remove(previous);
            await previous.OnExit(context, source);
        }
        await PowerCmd.Apply<T>(context, owner, amount, owner, source);
        if (owner.GetPowerAmount<MentalFortressPower>() is > 0 and var block)
            await CreatureCmd.GainBlock(owner, block, ValueProp.Unpowered, null);
    }

    protected virtual Task OnExit(PlayerChoiceContext context, CardModel source) => Task.CompletedTask;
}

[CustomID("CHRONOSKIMMER-HOLLOW_STANCE_POWER")]
public sealed class HollowStancePower : ChronoskimmerStance
{
    protected override Task OnExit(PlayerChoiceContext context, CardModel source)
        => CreatureCmd.GainBlock(Owner, Amount, ValueProp.Unpowered, null);
}

[CustomID("CHRONOSKIMMER-CALM_STANCE_POWER")]
public sealed class CalmStancePower : ChronoskimmerStance
{
    protected override Task OnExit(PlayerChoiceContext context, CardModel source)
        => PlayerCmd.GainEnergy(Amount, source.Owner);
}

[CustomID("CHRONOSKIMMER-PENSIVE_STANCE_POWER")]
public sealed class PensiveStancePower : ChronoskimmerStance
{
    protected override Task OnExit(PlayerChoiceContext context, CardModel source)
        => CardPileCmd.Draw(context, Amount, source.Owner);
}

[CustomID("CHRONOSKIMMER-WRATH_STANCE_POWER")]
public sealed class WrathStancePower : ChronoskimmerStance
{
    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, MegaCrit.Sts2.Core.Entities.Cards.CardPlay? cardPlay) => target == Owner || dealer == Owner ? 1.5m : 1m;
}

[CustomID("CHRONOSKIMMER-MENTAL_FORTRESS_POWER")]
public sealed class MentalFortressPower : ChronoskimmerBuff;

[CustomID("CHRONOSKIMMER-WILD_STANCE_POWER")]
public sealed class WildStancePower : ChronoskimmerStance
{
    public override Task AfterCardDrawn(PlayerChoiceContext context, MegaCrit.Sts2.Core.Models.CardModel card, bool fromHandDraw)
    {
        if (card.Owner.Creature == Owner && !card.EnergyCost.CostsX)
            card.EnergyCost.SetThisTurn(card.Owner.RunState.Rng.CombatCardGeneration.NextInt(4));
        return Task.CompletedTask;
    }
}
