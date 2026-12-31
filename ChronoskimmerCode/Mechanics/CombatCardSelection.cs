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
        PileType type, int minimum = 1, int maximum = 1, Func<CardModel, bool>? filter = null,
        string promptKey = "CHRONOSKIMMER-SELECT")
    {
        var player = source.Owner;
        var pile = type.GetPile(player);
        int count = filter is null ? pile.Cards.Count : pile.Cards.Count(filter);
        if (count == 0) return [];
        int most = Math.Min(maximum, count), least = Math.Min(minimum, count);
        // Playtest 27: a selection of more than one card says how many to choose, instead of "Choose a card".
        // Playtest 30-1: a card can pass its own prompt family (promptKey, promptKey_MANY, promptKey_UP_TO).
        var prompt = new LocString("static_hover_tips", most > 1
            ? least >= most ? $"{promptKey}_MANY.prompt" : $"{promptKey}_UP_TO.prompt"
            : $"{promptKey}.prompt");
        if (most > 1) prompt.Add("Amount", most);
        var prefs = new CardSelectorPrefs(prompt, least, most);
        var chosen = type == PileType.Hand
            ? await CardSelectCmd.FromHand(context, player, prefs, filter, source)
            : await CardSelectCmd.FromCombatPile(context, pile, player, prefs, filter);
        return chosen.ToArray();
    }
}
