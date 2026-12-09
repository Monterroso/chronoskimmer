using BaseLib.Extensions;
using BaseLib.Utils;
using MegaCrit.Sts2.Core.Models.CardPools;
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

[Pool(typeof(TokenCardPool))]
[CustomID("CHRONOSKIMMER-EXPUNGER")]
public sealed class Expunger() : ChronoskimmerCard(0, CardType.Attack, CardRarity.Token, TargetType.AnyEnemy)
{
    protected override (int Basic, int Upgraded)[] DisplayValues => [(9, 15)];
    internal int Hits { get; set; }

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        if (Hits > 0) await Attack(context, play, Scale(9, 15), Hits);
    }
}

[Pool(typeof(TokenCardPool))]
[CustomID("CHRONOSKIMMER-PATIENCE")]
public sealed class Patience() : ChronoskimmerCard(0, CardType.Attack, CardRarity.Token, TargetType.AnyEnemy)
{
    protected override (int Basic, int Upgraded)[] DisplayValues => [(30, 40)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.Buried, CardKeyword.Exhaust, ChronoskimmerKeywords.Delayed];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        if (play.Target is null) return;
        await Delay(context, play, play.Target!, Scale(30, 40));
    }
}
