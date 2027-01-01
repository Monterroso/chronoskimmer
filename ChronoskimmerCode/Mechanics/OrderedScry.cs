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
    // The kept cards in their new order (leftmost first) and the card Aeondust moved to the far edge, if any.
    internal sealed record Result(IReadOnlyList<CardModel> Discarded, IReadOnlyList<CardModel> Kept, CardModel? EdgeCard);

    private static readonly Result Empty = new([], [], null);

    public static async Task<IReadOnlyList<CardModel>> Execute(PlayerChoiceContext context, Player player, int amount,
        bool fromBottom = false)
        => (await Run(context, player, amount, fromBottom)).Discarded;

    // fromBottom (playtest 27, Contemplate): the Scried cards are the bottom cards of the Draw Pile instead of the
    // top ones. Kept cards return to the bottom slots in the chosen order, the leftmost one highest.
    // Playtest 28: Aeondust applies to Contemplate as it does to Scry. Scry sees one more card from the top and the
    // bottom card; Contemplate sees one more card from the bottom and the top card, shown last. Mirroring Scry, where
    // the last card of the arrangement goes to the bottom, Contemplate puts its last card on top of the Draw Pile.
    // Playtest 32-1: Contemplate shows its cards bottom first, so with 10 cards it shows 10, 9 from left to right, and
    // with Aeondust 10, 9, 8, then the top card. The leftmost kept card goes back to the very bottom, the next one
    // above it, and so on, so a card that isn't moved stays where it was.
    internal static async Task<Result> Run(PlayerChoiceContext context, Player player, int amount,
        bool fromBottom = false)
    {
        if (CombatManager.Instance.IsOverOrEnding || player.Creature.CombatState is not { } combat) return Empty;
        int modified = BaseLibHooks.ModifyScryAmount(player, amount, out var modifiers);
        await BaseLibHooks.AfterModifyingScryAmount(context, player, modifiers, amount, modified);
        if (modified <= 0 || CombatManager.Instance.IsOverOrEnding) return Empty;

        var draw = PileType.Draw.GetPile(player);
        bool aeondust = player.Relics.OfType<Aeondust>().Any();
        int count = draw.Cards.Count;
        List<CardModel> seen;
        if (fromBottom)
        {
            int group = Math.Min(count, modified + (aeondust ? 1 : 0));
            seen = draw.Cards.Skip(count - group).Reverse().ToList();
            if (aeondust && count > group) seen.Add(draw.Cards[0]);
        }
        else
        {
            seen = draw.Cards.Take(modified + (aeondust ? 1 : 0)).ToList();
            if (aeondust && draw.Cards.LastOrDefault() is { } last && !seen.Contains(last)) seen.Add(last);
        }
        bool edgeBonus = aeondust && seen.Count > 1;

        if (seen.Count == 0)
        {
            await BaseLibHooks.AfterScryed(context, player, modified, 0, [], []);
            return Empty;
        }
        var unknown = draw.Cards.Where(c => !seen.Contains(c)).OrderBy(c => c.Rarity).ThenBy(c => c).ToArray();
        var choice = await CombatChoice.SelectMany(context, player,
            () => ScrySelection.Show(draw, seen, unknown, edgeBonus, fromBottom));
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

        var arranged = codes.Select(i => seen[i / 2]).ToList();
        var order = arranged.Where(c => c.Pile == draw && !discarded.Contains(c)).ToList();
        // Aeondust: the last card of the arrangement goes to the far edge (the bottom for Scry, the top for
        // Contemplate). When it is discarded, the edge slot is not used.
        var edge = edgeBonus && order.Count > 1 && order[^1] == arranged[^1] ? order[^1] : null;
        var main = order.Where(card => card != edge).ToList();
        if (order.Count > 0)
        {
            foreach (var card in order) draw.RemoveInternal(card, silent: true);
            if (fromBottom)
            {
                if (edge is not null) draw.AddInternal(edge, 0, silent: true);
                for (int i = main.Count - 1; i >= 0; i--) draw.AddInternal(main[i], draw.Cards.Count, silent: true);
            }
            else
            {
                for (int i = 0; i < main.Count; i++) draw.AddInternal(main[i], i, silent: true);
                if (edge is not null) draw.AddInternal(edge, draw.Cards.Count, silent: true);
            }
            draw.InvokeContentsChanged();
        }

        await BaseLibHooks.AfterScryed(context, player, modified, discarded.Count, seen, discarded);
        return new Result(discarded, main, edge);
    }
}
