using BaseLib.Extensions;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;

namespace Chronoskimmer.ChronoskimmerCode.Mechanics;

internal static class CombatCardSelection
{
    internal static async Task<IReadOnlyList<CardModel>> Choose(PlayerChoiceContext context, CardModel source,
        PileType type, int minimum = 1, int maximum = 1, Func<CardModel, bool>? filter = null)
    {
        var player = source.Owner;
        var pile = type.GetPile(player);
        int count = filter is null ? pile.Cards.Count : pile.Cards.Count(filter);
        if (count == 0) return [];
        var prefs = new CardSelectorPrefs(new LocString("static_hover_tips", "CHRONOSKIMMER-SELECT.prompt"),
            Math.Min(minimum, count), Math.Min(maximum, count));
        var chosen = type == PileType.Hand
            ? await CardSelectCmd.FromHand(context, player, prefs, filter, source)
            : await CardSelectCmd.FromCombatPile(context, pile, player, prefs, filter);
        return chosen.ToArray();
    }
}
