using BaseLib.Extensions;
using BaseLib.Hooks;
using Chronoskimmer.ChronoskimmerCode.Relics;
using MegaCrit.Sts2.Core.Entities.Creatures;
using Chronoskimmer.ChronoskimmerCode.Mechanics;
using Chronoskimmer.ChronoskimmerCode.Powers;
using BaseLib.Utils.Attributes;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;

namespace Chronoskimmer.ChronoskimmerCode.Cards;

[CustomID("CHRONOSKIMMER-FUTURE_STRIKE")]
public sealed class FutureStrike() : ChronoskimmerCard(1, CardType.Attack, CardRarity.Basic, TargetType.AnyEnemy)
{
    public override string CustomPortraitPath => "res://Chronoskimmer/images/card_portraits/big/future-strike.png";
    public override string PortraitPath => "res://Chronoskimmer/images/card_portraits/future-strike.png";
    public override string BetaPortraitPath => PortraitPath;
    protected override int DelayedDamageDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(15, 20)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.DelayedDamage];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        if (play.Target is null) return;
        await Delay(context, play, play.Target!, Scale(15, 20));
    }
}

[CustomID("CHRONOSKIMMER-THIRD_EYE")]
public sealed class ThirdEye() : ChronoskimmerCard(1, CardType.Skill, CardRarity.Basic, TargetType.Self, gainsBlock: true)
{
    public override string CustomPortraitPath => "res://Chronoskimmer/images/card_portraits/big/third-eye.png";
    public override string PortraitPath => "res://Chronoskimmer/images/card_portraits/third-eye.png";
    public override string BetaPortraitPath => PortraitPath;
    protected override int[] RealityValueIndices => [2];
    protected override int BlockDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(7, 10), (2, 3)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.Scry];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Block(play, Scale(7, 10));
        await Scry(context, Value(2));
    }
}

[CustomID("CHRONOSKIMMER-STRIKE")]
public sealed class ChronoskimmerStrike() : ChronoskimmerCard(1, CardType.Attack, CardRarity.Basic, TargetType.AnyEnemy)
{
    public override string CustomPortraitPath => "res://Chronoskimmer/images/card_portraits/big/strike.png";
    public override string PortraitPath => "res://Chronoskimmer/images/card_portraits/strike.png";
    public override string BetaPortraitPath => PortraitPath;
    protected override HashSet<CardTag> CanonicalTags => [CardTag.Strike];
    protected override int DamageDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(6, 9)];
    protected override Task OnPlay(PlayerChoiceContext context, CardPlay play) => Attack(context, play, Scale(6, 9));
}

[CustomID("CHRONOSKIMMER-DEFEND")]
public sealed class ChronoskimmerDefend() : ChronoskimmerCard(1, CardType.Skill, CardRarity.Basic, TargetType.Self, gainsBlock: true)
{
    public override string CustomPortraitPath => "res://Chronoskimmer/images/card_portraits/big/defend.png";
    public override string PortraitPath => "res://Chronoskimmer/images/card_portraits/defend.png";
    public override string BetaPortraitPath => PortraitPath;
    protected override int BlockDisplayValue => 1;
    protected override HashSet<CardTag> CanonicalTags => [CardTag.Defend];
    protected override (int Basic, int Upgraded)[] DisplayValues => [(5, 8)];
    protected override Task OnPlay(PlayerChoiceContext context, CardPlay play) => Block(play, Scale(5, 8));
}
