using MegaCrit.Sts2.Core.Models;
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
    protected override bool BlockIsDelayed => true;
    // Playtest 23: Temporal Wave has no first-card condition, so it does not glow.
    protected override int BlockDisplayValue => 2;
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.DelayedBlock];
    protected override int DamageDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(6, 8), (6, 8)];
    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Attack(context, play, Scale(6, 8));
        await DelayBlock(context, play, Scale(6, 8));
    }
}

[CustomID("CHRONOSKIMMER-COURAGE")]
public sealed class Courage() : ChronoskimmerCard(1, CardType.Attack, CardRarity.Common, TargetType.AnyEnemy)
{
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.DelayedBlock];
    protected override int DamageDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(9, 12)];
    protected override bool ShouldGlowGoldInternal => Owner.Creature.GetPowerAmount<BlockNextTurnPower>() > 0;
    protected override Task OnPlay(PlayerChoiceContext context, CardPlay play)
        => Attack(context, play, Scale(9, 12) * (ShouldGlowGoldInternal ? 2 : 1));
}

[CustomID("CHRONOSKIMMER-ACCELERATE")]
public sealed class Accelerate() : ChronoskimmerCard(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self)
{
    // Playtest 27 card list: Accelerate also draws 2 cards.
    // Playtest 30-1: its power lasts until you gain Delayed block (no longer ends with the turn).
    // Card list 31: draws 2 (3) cards, the upgrade no longer adds Retain, and gaining Weak also ends the power.
    protected override int[] RealityValueIndices => [1];
    protected override (int Basic, int Upgraded)[] DisplayValues => [(2, 3)];
    protected override IEnumerable<IHoverTip> ExtraHoverTips => [HoverTipFactory.FromPower<WeakPower>()];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Draw(context, Value(1));
        await Apply<ChronoskimmerWrathPower>(context, Owner.Creature, 1);
    }
}

[CustomID("CHRONOSKIMMER-BETTER_TOMORROW")]
public sealed class BetterTomorrow() : ChronoskimmerCard(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self, gainsBlock: true)
{
    protected override bool BlockIsDelayed => true;
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.DelayedBlock];
    protected override int BlockDisplayValue => 1;
    // Playtest 32 card list: 8 (12) Delayed Block (was 8 (11)).
    protected override (int Basic, int Upgraded)[] DisplayValues => [(8, 12)];
    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await DelayBlock(context, play, Scale(8, 12));
        await Apply<EnergyNextTurnPower>(context, Owner.Creature, 2);
    }
}

[CustomID("CHRONOSKIMMER-CONTEMPLATE")]
public sealed class Contemplate() : ChronoskimmerCard(0, CardType.Skill, CardRarity.Uncommon, TargetType.Self)
{
    protected override int[] RealityValueIndices => [1];
    // Playtest 27 card list: Scry 2 (4) and draw 1, both from the bottom of the Draw Pile.
    protected override (int Basic, int Upgraded)[] DisplayValues => [(2, 4)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [CardKeyword.Exhaust, ChronoskimmerKeywords.Scry];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        var scry = await OrderedScry.Run(context, Owner, Value(1), fromBottom: true);
        // Playtest 28: like Scry, the leftmost card of the selection is drawn. Playtest 32-1: that is the lowest kept card.
        // With nothing kept it draws the bottom card, and an empty Draw Pile is reshuffled first, as a draw is.
        var draw = PileType.Draw.GetPile(Owner);
        // Playtest 32-1: an empty Draw Pile is reshuffled, then the bottom card of the new Draw Pile is drawn (a
        // Buried card, if there is one). It used to draw the top card, as a normal draw does.
        if (draw.Cards.Count == 0) await CardPileCmd.ShuffleIfNecessary(context, Owner);
        if (draw.Cards.Count == 0) return;
        var pick = scry.Kept.FirstOrDefault(card => card.Pile == draw) ?? draw.Cards[^1];
        if (draw.Cards[0] != pick)
        {
            draw.RemoveInternal(pick, silent: true);
            draw.AddInternal(pick, 0, silent: true);
            draw.InvokeContentsChanged();
        }
        await Draw(context, 1);
    }
}

[CustomID("CHRONOSKIMMER-SLOW_DOWN")]
public sealed class SlowDown() : ChronoskimmerCard(2, CardType.Skill, CardRarity.Uncommon, TargetType.AnyEnemy)
{
    protected override IEnumerable<IHoverTip> ExtraHoverTips => base.ExtraHoverTips.Concat([HoverTipFactory.FromPower<WeakPower>(), HoverTipFactory.FromPower<SlowPower>()]);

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
    protected override int[] RealityValueIndices => [1];
    // Playtest 26 card list (#88): return 2 (3) cards.
    protected override (int Basic, int Upgraded)[] DisplayValues => [(3, 4), (2, 3)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [CardKeyword.Exhaust, ChronoskimmerKeywords.Scry];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Scry(context, Value(1));
        // Playtest 30-1: the prompt reads "Choose 2 cards to return to your hand."
        foreach (var card in await Select(context, PileType.Discard, Value(2), Value(2), "CHRONOSKIMMER-RETURN_TO_HAND"))
        {
            if (!card.Keywords.Contains(CardKeyword.Retain)) CardCmd.ApplyKeyword(card, CardKeyword.Retain);
            await CardPileCmd.Add(card, PileType.Hand);
        }
    }
}

[CustomID("CHRONOSKIMMER-NOW_OR_NEVER")]
public sealed class NowOrNever() : ChronoskimmerCard(1, CardType.Skill, CardRarity.Rare, TargetType.Self)
{
    public override IEnumerable<CardKeyword> CanonicalKeywords => [CardKeyword.Exhaust];
    protected override CardKeyword[] AddOnUpgrade => [CardKeyword.Retain];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        // Playtest 27: the supplied tense bell plays when the card is played.
        UI.ModSounds.Play(UI.ModSounds.BellTense);
        await PlayerCmd.GainEnergy(3, Owner);
        await Apply<EndOfTimePower>(context, Owner.Creature, 1);
    }
}
