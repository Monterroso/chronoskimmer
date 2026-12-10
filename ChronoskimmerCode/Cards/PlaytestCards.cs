using MegaCrit.Sts2.Core.HoverTips;
using BaseLib.Utils.Attributes;
using Chronoskimmer.ChronoskimmerCode.Mechanics;
using Chronoskimmer.ChronoskimmerCode.Powers;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models.Powers;

namespace Chronoskimmer.ChronoskimmerCode.Cards;

[CustomID("CHRONOSKIMMER-TEMPORAL_WAVE")]
public sealed class TemporalWave() : ChronoskimmerCard(1, CardType.Attack, CardRarity.Common, TargetType.AnyEnemy, gainsBlock: true)
{
    protected override int BlockDisplayValue => 2;
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.DelayedBlock];
    protected override int DamageDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(7, 9), (7, 9)];
    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Attack(context, play, Scale(7, 9));
        await DelayBlock(context, play, Scale(7, 9));
    }
}

[CustomID("CHRONOSKIMMER-COURAGE")]
public sealed class Courage() : ChronoskimmerCard(1, CardType.Attack, CardRarity.Common, TargetType.AnyEnemy)
{
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.DelayedBlock];
    protected override int DamageDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(9, 11)];
    protected override Task OnPlay(PlayerChoiceContext context, CardPlay play)
        => Attack(context, play, Scale(9, 11) * (Owner.Creature.GetPowerAmount<DelayedBlockPower>() > 0 ? 2 : 1));
}

[CustomID("CHRONOSKIMMER-WRATH")]
public sealed class Wrath() : ChronoskimmerCard(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self)
{
    protected override CardKeyword[] AddOnUpgrade => [CardKeyword.Retain];
    protected override Task OnPlay(PlayerChoiceContext context, CardPlay play)
        => Apply<ChronoskimmerWrathPower>(context, Owner.Creature, 1);
}

[CustomID("CHRONOSKIMMER-CALM")]
public sealed class Calm() : ChronoskimmerCard(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self, gainsBlock: true)
{
    protected override int BlockDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(7, 10)];
    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Block(play, Scale(7, 10));
        await Apply<NextTurnEnergyPower>(context, Owner.Creature, 2);
    }
}

[CustomID("CHRONOSKIMMER-CONTEMPLATE")]
public sealed class Contemplate() : ChronoskimmerCard(0, CardType.Skill, CardRarity.Uncommon, TargetType.Self)
{
    protected override (int Basic, int Upgraded)[] DisplayValues => [(4, 6)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [CardKeyword.Exhaust, ChronoskimmerKeywords.Scry];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Scry(context, Scale(4, 6));
        await Draw(context, 1);
    }
}

[CustomID("CHRONOSKIMMER-SLOW_DOWN")]
public sealed class SlowDown() : ChronoskimmerCard(2, CardType.Skill, CardRarity.Uncommon, TargetType.AnyEnemy)
{
    protected override IEnumerable<IHoverTip> ExtraHoverTips => base.ExtraHoverTips.Concat([HoverTipFactory.FromPower<WeakPower>()]);

    protected override (int Basic, int Upgraded)[] DisplayValues => [(2, 1)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [CardKeyword.Exhaust];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        if (play.Target is not { } target) return;
        await Apply<SlowPower>(context, target, 1);
        await Apply<WeakPower>(context, target, 2);
        await Apply<WeakPower>(context, Owner.Creature, Scale(2, 1));
    }
}

[CustomID("CHRONOSKIMMER-REMEMBER")]
public sealed class Remember() : ChronoskimmerCard(1, CardType.Skill, CardRarity.Rare, TargetType.Self)
{
    protected override (int Basic, int Upgraded)[] DisplayValues => [(3, 5), (1, 2)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [CardKeyword.Exhaust, ChronoskimmerKeywords.Scry];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Scry(context, Scale(3, 5));
        foreach (var card in await Select(context, PileType.Discard, Scale(1, 2), Scale(1, 2)))
        {
            if (!card.Keywords.Contains(CardKeyword.Retain)) CardCmd.ApplyKeyword(card, CardKeyword.Retain);
            await CardPileCmd.Add(card, PileType.Hand);
        }
    }
}

[CustomID("CHRONOSKIMMER-BLASPHEMOUS_DIVINITY")]
public sealed class BlasphemousDivinity() : ChronoskimmerCard(1, CardType.Skill, CardRarity.Rare, TargetType.Self)
{
    public override IEnumerable<CardKeyword> CanonicalKeywords => [CardKeyword.Exhaust];
    protected override CardKeyword[] AddOnUpgrade => [CardKeyword.Retain];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await PlayerCmd.GainEnergy(3, Owner);
        await Apply<ChronoskimmerDivinityPower>(context, Owner.Creature, 1);
    }
}
