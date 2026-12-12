using BaseLib.Extensions;
using BaseLib.Utils;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Localization;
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
[CustomID("CHRONOSKIMMER-PHASER")]
public sealed class Phaser() : ChronoskimmerCard(1, CardType.Attack, CardRarity.Token, TargetType.AnyEnemy)
{
    protected override int[] RealityValueIndices => [2];
    protected override int DamageDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(9, 15), (-1, -1)];
    internal int Hits
    {
        get => DynamicVars["Value2"].IntValue;
        set => DynamicVars["Value2"].BaseValue = value;
    }

    protected override void AddExtraArgsToDescription(LocString description)
        => description.Add("Hits", Hits < 0 ? "X" : Chronoskimmer.ChronoskimmerCode.UI.RealityCardNumbers.Mark(this, "Value2", Hits.ToString(System.Globalization.CultureInfo.InvariantCulture)));

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        if (Hits > 0) await Attack(context, play, Scale(9, 15), Hits);
    }
}

[Pool(typeof(TokenCardPool))]
[CustomID("CHRONOSKIMMER-PATIENCE")]
public sealed class Patience() : ChronoskimmerCard(0, CardType.Attack, CardRarity.Token, TargetType.AnyEnemy, gainsBlock: true)
{
    protected override int BlockDisplayValue => 2;
    protected override int DelayedDamageDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(20, 30), (10, 15)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.DelayedBlock, ChronoskimmerKeywords.Buried, CardKeyword.Exhaust, ChronoskimmerKeywords.DelayedDamage];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        if (play.Target is null) return;
        await Delay(context, play, play.Target!, Scale(20, 30));
        await DelayBlock(context, play, Scale(10, 15));
    }
}
