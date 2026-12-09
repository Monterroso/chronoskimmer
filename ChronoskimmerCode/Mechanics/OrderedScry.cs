using BaseLib.Commands;
using BaseLib.Extensions;
using BaseLib.Hooks;
using Chronoskimmer.ChronoskimmerCode.Relics;
using Chronoskimmer.ChronoskimmerCode.UI;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;

namespace Chronoskimmer.ChronoskimmerCode.Mechanics;

internal static class OrderedScry
{
    public static async Task Execute(PlayerChoiceContext context, Player player, int amount)
    {
        if (player.Creature.CombatState is not { } combat) return;
        int modified = BaseLibHooks.ModifyScryAmount(player, amount, out var modifiers);
        await BaseLibHooks.AfterModifyingScryAmount(context, player, modifiers, amount, modified);
        if (modified <= 0) return;

        var draw = PileType.Draw.GetPile(player);
        bool edgeBonus = player.Relics.OfType<Aeondust>().Any();
        bool IsRevealed(CardModel card) =>
            draw.Cards.Take(modified + (edgeBonus ? 1 : 0)).Contains(card)
            || (edgeBonus && card == draw.Cards.LastOrDefault());

        var prefs = new CardSelectorPrefs(CardSelectorPrefs.DiscardSelectionPrompt, 0, modified + (edgeBonus ? 2 : 0));
        var discarded = (await BaseLibCardSelectCmd.FromCombatPileInOrder(context, draw, player, prefs,
            IsRevealed)).Where(c => c.Pile == draw && IsRevealed(c)).Distinct().ToList();
        var seen = draw.Cards.Where(IsRevealed).ToList();
        var discard = PileType.Discard.GetPile(player);
        foreach (var card in discarded)
        {
            await CardPileCmd.Add(card, discard);
            CombatManager.Instance.History.CardDiscarded(combat, card);
            await Hook.AfterCardDiscarded(combat, context, card);
        }

        var remaining = seen.Except(discarded).Where(c => c.Pile == draw).ToList();
        // Native discard selection first, then synchronized ordering by slot. Existing known slots
        // are filled by the chosen cards, so Aeondust never exposes or moves the unknown middle.
        var available = remaining.ToList();
        var order = new List<CardModel>();
        while (available.Count > 1)
        {
            int selected = await CombatChoice.Select(context, player,
                order.Count == 0 ? "Scry — choose the top revealed card" : "Scry — choose the next revealed card",
                available.Select(c => c.Title).ToArray());
            if (selected < 0) break;
            order.Add(available[selected]);
            available.RemoveAt(selected);
        }
        order.AddRange(available);
        if (!remaining.SequenceEqual(order) && remaining.All(c => c.Pile == draw))
        {
            var slots = draw.Cards.Select((card, i) => (card, i))
                .Where(item => remaining.Contains(item.card)).Select(item => item.i).ToArray();
            if (slots.Length == order.Count)
            {
                foreach (var card in remaining) draw.RemoveInternal(card, silent: true);
                for (int i = 0; i < order.Count; i++) draw.AddInternal(order[i], slots[i], silent: true);
                draw.InvokeContentsChanged();
            }
        }

        await BaseLibHooks.AfterScryed(context, player, modified, discarded.Count, seen, discarded);
    }
}
