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
    protected override (int Basic, int Upgraded)[] DisplayValues => [(15, 20)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.Delayed];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        if (play.Target is null) return;
        await Delay(context, play, play.Target!, Scale(15, 20));
    }
}

[CustomID("CHRONOSKIMMER-THIRD_EYE")]
public sealed class ThirdEye() : ChronoskimmerCard(1, CardType.Skill, CardRarity.Basic, TargetType.Self, gainsBlock: true)
{
    protected override (int Basic, int Upgraded)[] DisplayValues => [(7, 9), (1, 2)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.Scry];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Block(play, Scale(7, 9));
        await Scry(context, Scale(1, 2));
    }
}
