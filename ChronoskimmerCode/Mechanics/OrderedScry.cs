using BaseLib.Extensions;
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
    public static async Task<IReadOnlyList<CardModel>> Execute(PlayerChoiceContext context, Player player, int amount)
    {
        if (player.Creature.CombatState is not { } combat) return [];
        int modified = BaseLibHooks.ModifyScryAmount(player, amount, out var modifiers);
        await BaseLibHooks.AfterModifyingScryAmount(context, player, modifiers, amount, modified);
        if (modified <= 0) return [];

        var draw = PileType.Draw.GetPile(player);
        bool edgeBonus = player.Relics.OfType<Aeondust>().Any();
        bool IsRevealed(CardModel card) =>
            draw.Cards.Take(modified + (edgeBonus ? 1 : 0)).Contains(card)
            || (edgeBonus && card == draw.Cards.LastOrDefault());

        var seen = draw.Cards.Where(IsRevealed).ToList();
        if (seen.Count == 0) return [];
        var remembered = player.Relics.OfType<DrawPileRelic>().FirstOrDefault()?.Seen;
        var known = draw.Cards.Where(c => !seen.Contains(c) && remembered?.Contains(c) == true).ToArray();
        var unknown = draw.Cards.Where(c => !seen.Contains(c) && remembered?.Contains(c) != true)
            .OrderBy(c => c.Rarity).ThenBy(c => c).ToArray();
        var choice = await CombatChoice.SelectMany(context, player, () => ScrySelection.Show(seen, known, unknown));
        bool complete = choice.Count == seen.Count && choice.All(i => i >= 0 && i / 2 < seen.Count)
            && choice.Select(i => i / 2).Distinct().Count() == seen.Count;
        var codes = complete ? choice : Enumerable.Range(0, seen.Count).Select(i => i * 2).ToList();
        var discarded = codes.Where(i => (i & 1) != 0).Select(i => seen[i / 2])
            .Where(c => c.Pile == draw).ToList();
        var discard = PileType.Discard.GetPile(player);
        foreach (var card in discarded)
        {
            await CardPileCmd.Add(card, discard);
            CombatManager.Instance.History.CardDiscarded(combat, card);
            await Hook.AfterCardDiscarded(combat, context, card);
        }

        var remaining = seen.Except(discarded).Where(c => c.Pile == draw).ToList();
        var order = codes.Where(i => (i & 1) == 0).Select(i => seen[i / 2]).Where(c => c.Pile == draw).ToList();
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
        return discarded;
    }
}
