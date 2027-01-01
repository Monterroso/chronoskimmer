using MegaCrit.Sts2.Core.HoverTips;
using BaseLib.Extensions;
using BaseLib.Hooks;
using Chronoskimmer.ChronoskimmerCode.Relics;
using MegaCrit.Sts2.Core.Entities.Creatures;
using Chronoskimmer.ChronoskimmerCode.Mechanics;
using Chronoskimmer.ChronoskimmerCode.Powers;
using BaseLib.Utils.Attributes;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;

namespace Chronoskimmer.ChronoskimmerCode.Cards;

[CustomID("CHRONOSKIMMER-JUST_LUCKY")]
public sealed class JustLucky() : ChronoskimmerCard(0, CardType.Attack, CardRarity.Common, TargetType.AnyEnemy, gainsBlock: true)
{
    protected override int[] RealityValueIndices => [1];
    protected override int BlockDisplayValue => 2;
    protected override int DamageDisplayValue => 3;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(1, 2), (2, 3), (3, 4)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.Scry];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Scry(context, Value(1));
        await Block(play, Scale(2, 3));
        await Attack(context, play, Scale(3, 4));
    }
}

[CustomID("CHRONOSKIMMER-CUT_THROUGH_FATE")]
public sealed class CutThroughFate() : ChronoskimmerCard(1, CardType.Attack, CardRarity.Common, TargetType.AnyEnemy)
{
    protected override int[] RealityValueIndices => [2];
    protected override int DamageDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(7, 9), (2, 3)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.Scry];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Attack(context, play, Scale(7, 9));
        await Scry(context, Value(2));
        await Draw(context, 1);
    }
}

[CustomID("CHRONOSKIMMER-FUTURE_PUMMEL")]
public sealed class FuturePummel() : ChronoskimmerCard(1, CardType.Attack, CardRarity.Common, TargetType.AnyEnemy)
{
    protected override int DelayedDamageDisplayValue => 2;
    // Playtest 32 card list: 4 Delayed damage 4 (5) times (was 5 damage 3 (4) times).
    protected override (int Basic, int Upgraded)[] DisplayValues => [(4, 5), (4, 4)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.DelayedDamage];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        if (play.Target is null) return;
        await Delay(context, play, play.Target!, 4, Scale(4, 5));
    }
}

[CustomID("CHRONOSKIMMER-RIPPLE_IN_TIME")]
public sealed class RippleInTime() : ChronoskimmerCard(1, CardType.Attack, CardRarity.Common, TargetType.AllEnemies, gainsBlock: true)
{
    protected override int BlockDisplayValue => 1;
    protected override int DelayedDamageDisplayValue => 2;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(4, 6), (7, 11)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.DelayedDamage];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await DelayAll(context, play, Value(2));
        if (!CombatManager.Instance.IsOverOrEnding) await Block(play, Value(1));
    }
}

[CustomID("CHRONOSKIMMER-REPEAT_DEFEND")]
public sealed class RepeatDefend() : ChronoskimmerCard(2, CardType.Skill, CardRarity.Common, TargetType.Self, gainsBlock: true)
{
    protected override int[] RealityValueIndices => [3];
    protected override int BlockDisplayValue => 1;
    protected override int DelayedBlockDisplayValue => 2;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(8, 10), (8, 10), (2, 3)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.DelayedBlock, ChronoskimmerKeywords.Scry];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Block(play, Scale(8, 10));
        await DelayBlock(context, play, Scale(8, 10));
        await Scry(context, Value(3));
    }
}

[CustomID("CHRONOSKIMMER-REPEAT_STRIKE")]
public sealed class RepeatStrike() : ChronoskimmerCard(2, CardType.Attack, CardRarity.Common, TargetType.AnyEnemy)
{
    protected override int[] RealityValueIndices => [3];
    protected override int DamageDisplayValue => 1;
    protected override int DelayedDamageDisplayValue => 2;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(11, 13), (11, 13), (3, 5)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.Scry, ChronoskimmerKeywords.DelayedDamage];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        if (play.Target is null) return;
        await Attack(context, play, Scale(11, 13));
        await Delay(context, play, play.Target!, Scale(11, 13));
        await Scry(context, Value(3));
    }
}

[CustomID("CHRONOSKIMMER-RECURRING_DISASTER")]
public sealed class RecurringDisaster() : ChronoskimmerCard(1, CardType.Attack, CardRarity.Common, TargetType.AllEnemies)
{
    protected override int DamageDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(9, 12)];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await AttackAll(context, play, Scale(9, 12));
    }

    public override async Task AfterCardPlayed(PlayerChoiceContext context, CardPlay play)
    {
        if (play.Card == this && Pile?.Type != PileType.Draw)
            await CardPileCmd.Add(this, PileType.Draw, CardPilePosition.Random, this);
    }
}

[CustomID("CHRONOSKIMMER-VIVID_VISIONS")]
public sealed class VividVisions() : ChronoskimmerCard(0, CardType.Skill, CardRarity.Common, TargetType.Self)
{
    protected override int[] RealityValueIndices => [1];
    protected override (int Basic, int Upgraded)[] DisplayValues => [(3, 5)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [CardKeyword.Exhaust, ChronoskimmerKeywords.Scry];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Scry(context, Value(1));
        foreach (var card in await Select(context, PileType.Discard, minimum: 0))
            await CardPileCmd.Add(card, PileType.Draw, CardPilePosition.Top);
    }
}

[CustomID("CHRONOSKIMMER-BRANCHING_PATHS")]
public sealed class BranchingPaths() : ChronoskimmerCard(1, CardType.Skill, CardRarity.Common, TargetType.Self)
{
    public override IEnumerable<CardKeyword> CanonicalKeywords => [CardKeyword.Exhaust, ChronoskimmerKeywords.Discover];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await DiscoverySelection.BranchingPaths(context, this, IsUpgraded);
    }
}

[CustomID("CHRONOSKIMMER-CARVE_FUTURE")]
public sealed class CarveFuture() : ChronoskimmerCard(1, CardType.Attack, CardRarity.Common, TargetType.AnyEnemy)
{
    protected override int DamageDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(7, 10)];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Attack(context, play, Scale(7, 10));
        var power = await PowerCmd.Apply<NextCardDiscountPower>(context, Owner.Creature, 1, Owner.Creature, this);
        if (power is not null) power.Source = this;
    }
}

// Playtest 26: Deja Vu replaces Protect as a common card. It uses the vanilla Rebound buff: the next card played
// this turn goes on top of the Draw Pile.
[CustomID("CHRONOSKIMMER-DEJA_VU")]
public sealed class DejaVu() : ChronoskimmerCard(1, CardType.Skill, CardRarity.Common, TargetType.Self, gainsBlock: true)
{
    protected override int BlockDisplayValue => 1;
    // Playtest 26 card list (#88): 7 (10) Block.
    protected override (int Basic, int Upgraded)[] DisplayValues => [(7, 10)];
    protected override IEnumerable<IHoverTip> ExtraHoverTips => base.ExtraHoverTips.Concat([HoverTipFactory.FromPower<ReboundPower>()]);

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Block(play, Value(1));
        await Apply<ReboundPower>(context, Owner.Creature, 1);
    }
}

// Playtest 26: Protect is now a multiplayer-only card. Playtest 26 card list (#88): Uncommon, and the Block goes to
// the target player (the game's AnyPlayer targeting, so the player can also pick themselves).
// Playtest 29-1: Protect only targets allies, like Improvise and The Other You (AnyAlly, never its owner; see
// PlayerTargeting).
[CustomID("CHRONOSKIMMER-PROTECT")]
public sealed class Protect() : ChronoskimmerMultiplayerCard(2, CardType.Skill, CardRarity.Uncommon, TargetType.AnyAlly, gainsBlock: true)
{
    protected override int BlockDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(13, 16)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [CardKeyword.Retain];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        if (play.Target is not { IsAlive: true } ally || ally == Owner.Creature) return;
        await CreatureCmd.GainBlock(ally, Value(1), ValueProp.Move, play);
    }
}

[CustomID("CHRONOSKIMMER-REALIZATION")]
public sealed class Realization() : ChronoskimmerCard(1, CardType.Skill, CardRarity.Common, TargetType.Self)
{
    protected override int[] RealityValueIndices => [1];
    protected override (int Basic, int Upgraded)[] DisplayValues => [(3, 4)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.Buried];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Draw(context, Value(1));
    }
}

[CustomID("CHRONOSKIMMER-CHAPTERS_END")]
public sealed class ChaptersEnd() : ChronoskimmerCard(1, CardType.Attack, CardRarity.Common, TargetType.AnyEnemy)
{
    protected override int DamageDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(15, 19)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.Buried];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Attack(context, play, Value(1));
    }
}

[CustomID("CHRONOSKIMMER-NOT_NOW")]
public sealed class NotNow() : ChronoskimmerCard(1, CardType.Skill, CardRarity.Common, TargetType.Self, gainsBlock: true)
{
    protected override int DelayedBlockDisplayValue => 2;
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.DelayedBlock];
    protected override int[] RealityValueIndices => [1];
    // Playtest 27 card list: 3 (4) Delayed block.
    protected override (int Basic, int Upgraded)[] DisplayValues => [(1, 2), (3, 4)];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await DelayBlock(context, play, Value(2));
        await Apply<EnergyNextTurnPower>(context, Owner.Creature, Value(1));
        await Apply<DrawCardsNextTurnPower>(context, Owner.Creature, 1);
    }
}

[CustomID("CHRONOSKIMMER-CONFIDENCE")]
public sealed class Confidence() : ChronoskimmerCard(1, CardType.Skill, CardRarity.Common, TargetType.Self, gainsBlock: true)
{
    protected override int BlockDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(6, 8)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.DelayedDamage];

    protected override bool ShouldGlowGoldInternal =>
        CombatState?.HittableEnemies.Any(enemy => DelayedDamagePower.Entries(enemy).Count > 0) == true;

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Block(play, Scale(6, 8) * (ShouldGlowGoldInternal ? 2 : 1));
    }
}

[CustomID("CHRONOSKIMMER-TEMPUS_FUGIT")]
public sealed class TempusFugit() : ChronoskimmerCard(1, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy)
{
    protected override int DamageDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(1, 1)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.DelayedDamage];
    protected override CardKeyword[] AddOnUpgrade => [CardKeyword.Retain];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        if (play.Target is null) return;
        await Attack(context, play, 1);
        await DelayedDamagePower.Resolve(context, play.Target!, consume: false);
    }
}

[CustomID("CHRONOSKIMMER-EXPECT_PAIN")]
public sealed class ExpectPain() : ChronoskimmerCard(1, CardType.Skill, CardRarity.Common, TargetType.Self, gainsBlock: true)
{
    protected override bool BlockIsDelayed => true;
    protected override int BlockDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(10, 13)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.DelayedBlock];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await DelayBlock(context, play, Scale(10, 13));
        await Draw(context, 1);
    }
}

[CustomID("CHRONOSKIMMER-SPEED_LIMIT")]
public sealed class SpeedLimit() : ChronoskimmerCard(1, CardType.Skill, CardRarity.Common, TargetType.AnyEnemy, gainsBlock: true)
{
    protected override int BlockDisplayValue => 1;
    protected override IEnumerable<IHoverTip> ExtraHoverTips => base.ExtraHoverTips.Concat([HoverTipFactory.FromPower<WeakPower>()]);

    protected override (int Basic, int Upgraded)[] DisplayValues => [(8, 10), (1, 2)];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        if (play.Target is null) return;
        await Block(play, Scale(8, 10));
        await Apply<WeakPower>(context, play.Target!, Scale(1, 2));
        await Apply<WeakPower>(context, Owner.Creature, 1);
    }
}

[CustomID("CHRONOSKIMMER-TEMPORAL_WEAPON")]
public sealed class TemporalWeapon() : ChronoskimmerCard(1, CardType.Attack, CardRarity.Common, TargetType.AnyEnemy)
{
    protected override int DamageDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(9, 11)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.Discover];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Attack(context, play, Value(1));
        await DiscoverySelection.Run(context, Owner, card => card.Type == CardType.Attack &&
            card.Rarity == (IsUpgraded ? CardRarity.Uncommon : CardRarity.Common), 0, exhaust: true, source: this);
    }
}
