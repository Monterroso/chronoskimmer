using BaseLib.Extensions;
using Chronoskimmer.ChronoskimmerCode.Cards;
using BaseLib.Hooks;
using Chronoskimmer.ChronoskimmerCode.Relics;
using Chronoskimmer.ChronoskimmerCode.UI;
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
    // fromBottom (playtest 27, Contemplate): the Scried cards are the bottom cards of the Draw Pile instead of the
    // top ones. The rest of the flow is the same; kept cards return to the bottom slots in the chosen order.
    public static async Task<IReadOnlyList<CardModel>> Execute(PlayerChoiceContext context, Player player, int amount,
        bool fromBottom = false)
    {
        if (CombatManager.Instance.IsOverOrEnding || player.Creature.CombatState is not { } combat) return [];
        int modified = BaseLibHooks.ModifyScryAmount(player, amount, out var modifiers);
        await BaseLibHooks.AfterModifyingScryAmount(context, player, modifiers, amount, modified);
        if (modified <= 0 || CombatManager.Instance.IsOverOrEnding) return [];

        var draw = PileType.Draw.GetPile(player);
        bool edgeBonus = !fromBottom && player.Relics.OfType<Aeondust>().Any();
        bool IsRevealed(CardModel card) => fromBottom
            ? draw.Cards.Skip(Math.Max(0, draw.Cards.Count - modified)).Contains(card)
            : draw.Cards.Take(modified + (edgeBonus ? 1 : 0)).Contains(card)
              || (edgeBonus && card == draw.Cards.LastOrDefault());

        var seen = draw.Cards.Where(IsRevealed).ToList();
        if (seen.Count == 0)
        {
            await BaseLibHooks.AfterScryed(context, player, modified, 0, [], []);
            return [];
        }
        var unknown = draw.Cards.Where(c => !seen.Contains(c)).OrderBy(c => c.Rarity).ThenBy(c => c).ToArray();
        var choice = await CombatChoice.SelectMany(context, player, () => ScrySelection.Show(draw, seen, unknown, edgeBonus));
        bool complete = choice.Count == seen.Count && choice.All(i => i >= 0 && i / 2 < seen.Count)
            && choice.Select(i => i / 2).Distinct().Count() == seen.Count;
        var codes = complete ? choice : Enumerable.Range(0, seen.Count).Select(i => i * 2).ToList();
        var discarded = codes.Where(i => (i & 1) != 0).Select(i => seen[i / 2])
            .Where(c => c.Pile == draw && c is not OnATimer).ToList();
        var discard = PileType.Discard.GetPile(player);
        foreach (var card in discarded)
        {
            await CardPileCmd.Add(card, discard);
            CombatManager.Instance.History.CardDiscarded(combat, card);
            await Hook.AfterCardDiscarded(combat, context, card);
        }

        var remaining = seen.Except(discarded).Where(c => c.Pile == draw).ToList();
        var order = codes.Select(i => seen[i / 2]).Where(c => c.Pile == draw && !discarded.Contains(c)).ToList();
        if (edgeBonus && order.Count > 0)
        {
            // Aeondust: the first card of the arrangement goes on top and the last goes on the bottom.
            // When the last card is discarded, the bottom slot is not used and every kept card goes on top.
            var arranged = codes.Select(i => seen[i / 2]).ToList();
            var bottom = arranged.Count > 1 && order[^1] == arranged[^1] && order.Count > 1 ? order[^1] : null;
            var top = order.Where(card => card != bottom).ToList();
            foreach (var card in order) draw.RemoveInternal(card, silent: true);
            for (int i = 0; i < top.Count; i++) draw.AddInternal(top[i], i, silent: true);
            if (bottom is not null) draw.AddInternal(bottom, draw.Cards.Count, silent: true);
            draw.InvokeContentsChanged();
        }
        else if (!remaining.SequenceEqual(order) && remaining.All(c => c.Pile == draw))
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
        return discarded;
    }
}
