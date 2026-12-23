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
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;

namespace Chronoskimmer.ChronoskimmerCode.Cards;

[Pool(typeof(TokenCardPool))]
[CustomID("CHRONOSKIMMER-NOW_TOKEN")]
public sealed class NowToken() : ChronoskimmerCard(1, CardType.Attack, CardRarity.Token, TargetType.AnyEnemy)
{
    protected override int[] RealityValueIndices => [2];
    protected override int DelayedDamageDisplayValue => 3;
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.DelayedDamage];
    protected override int DamageDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(7, 10), (-1, -1), (7, 10)];
    internal int Hits
    {
        get => DynamicVars["Value2"].IntValue;
        set => DynamicVars["Value2"].BaseValue = value;
    }

    protected override void AddExtraArgsToDescription(LocString description)
        => description.Add("Hits", Hits < 0 ? "X" : Chronoskimmer.ChronoskimmerCode.UI.RealityCardNumbers.Mark(this, "Value2", Hits.ToString(System.Globalization.CultureInfo.InvariantCulture)));

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        if (Hits <= 0 || play.Target is not { } target) return;
        await Attack(context, play, Value(1), Hits);
        if (target.IsHittable) await Delay(context, play, target, Value(3), Hits);
    }
}

[Pool(typeof(TokenCardPool))]
[CustomID("CHRONOSKIMMER-PATIENCE")]
public sealed class Patience() : ChronoskimmerCard(0, CardType.Attack, CardRarity.Token, TargetType.AllEnemies, gainsBlock: true)
{
    protected override bool BlockIsDelayed => true;
    protected override int BlockDisplayValue => 2;
    protected override int DelayedDamageDisplayValue => 1;
    // Playtest 21 gives the token no upgrade values.
    protected override (int Basic, int Upgraded)[] DisplayValues => [(15, 15), (10, 10)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.DelayedBlock, ChronoskimmerKeywords.Buried, ChronoskimmerKeywords.DelayedDamage];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await DelayAll(context, play, Value(1));
        if (!CombatManager.Instance.IsOverOrEnding) await DelayBlock(context, play, Value(2));
    }
}
