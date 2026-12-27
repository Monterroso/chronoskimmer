using BaseLib.Utils.Attributes;
using Chronoskimmer.ChronoskimmerCode.Mechanics;
using Chronoskimmer.ChronoskimmerCode.Powers;
using Chronoskimmer.ChronoskimmerCode.UI;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;

namespace Chronoskimmer.ChronoskimmerCode.Cards;

public abstract class ChronoskimmerMultiplayerCard(int cost, CardType type, CardRarity rarity, TargetType target,
    bool gainsBlock = false)
    : ChronoskimmerCard(cost, type, rarity, target, gainsBlock)
{
    public sealed override CardMultiplayerConstraint MultiplayerConstraint => CardMultiplayerConstraint.MultiplayerOnly;
}

[CustomID("CHRONOSKIMMER-GROUP_MEDITATION")]
public sealed class GroupMeditation() : ChronoskimmerMultiplayerCard(0, CardType.Skill, CardRarity.Uncommon, TargetType.AllAllies)
{
    protected override (int Basic, int Upgraded)[] DisplayValues => [(4, 6)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.Scry];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        if (CombatState is not { } combat) return;
        foreach (var player in combat.Players.Where(player => player.Creature.IsAlive))
            await OrderedScry.Execute(context, player, Value(1));
    }
}

[CustomID("CHRONOSKIMMER-IMPROVISE")]
public sealed class Improvise() : ChronoskimmerMultiplayerCard(1, CardType.Skill, CardRarity.Uncommon, TargetType.AnyAlly)
{
    public override IEnumerable<CardKeyword> CanonicalKeywords => [CardKeyword.Exhaust, ChronoskimmerKeywords.Discover];
    protected override CardKeyword[] RemoveOnUpgrade => [CardKeyword.Exhaust];

    protected override Task OnPlay(PlayerChoiceContext context, CardPlay play)
        => play.Target?.Player is { } player
            ? DiscoverySelection.Run(context, player, _ => true, int.MaxValue, anyColor: true, source: this)
            : Task.CompletedTask;
}

[CustomID("CHRONOSKIMMER-REVERSE_TIME")]
public sealed class ReverseTime() : ChronoskimmerMultiplayerCard(2, CardType.Skill, CardRarity.Rare, TargetType.Self)
{
    // Playtest 26 card list (#88): 6 (9) HP.
    protected override (int Basic, int Upgraded)[] DisplayValues => [(6, 9)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [CardKeyword.Exhaust];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        if (CombatState is not { } combat) return;
        var allies = combat.Players.Where(player => player != Owner).ToArray();
        if (allies.Length == 0) return;
        var chosen = allies.Length == 1 ? allies[0] : await AllySelection.Choose(context, Owner, allies);
        if (chosen is not null) await CreatureCmd.Heal(chosen.Creature, Value(1));
    }
}

// Playtest 26 card list (#88): Rare, and the upgrade adds Retain.
[CustomID("CHRONOSKIMMER-THE_OTHER_YOU")]
public sealed class TheOtherYou() : ChronoskimmerMultiplayerCard(2, CardType.Skill, CardRarity.Rare, TargetType.AnyAlly)
{
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.DelayedDamage];
    protected override CardKeyword[] AddOnUpgrade => [CardKeyword.Retain];

    protected override Task OnPlay(PlayerChoiceContext context, CardPlay play)
        => play.Target is { } ally
            ? Apply<TheOtherYouPower>(context, ally, 1)
            : Task.CompletedTask;
}
