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
        int most = Math.Min(maximum, count), least = Math.Min(minimum, count);
        // Playtest 27: a selection of more than one card says how many to choose, instead of "Choose a card".
        var prompt = new LocString("static_hover_tips", most > 1
            ? least >= most ? "CHRONOSKIMMER-SELECT_MANY.prompt" : "CHRONOSKIMMER-SELECT_UP_TO.prompt"
            : "CHRONOSKIMMER-SELECT.prompt");
        if (most > 1) prompt.Add("Amount", most);
        var prefs = new CardSelectorPrefs(prompt, least, most);
        var chosen = type == PileType.Hand
            ? await CardSelectCmd.FromHand(context, player, prefs, filter, source)
            : await CardSelectCmd.FromCombatPile(context, pile, player, prefs, filter);
        return chosen.ToArray();
    }
}
