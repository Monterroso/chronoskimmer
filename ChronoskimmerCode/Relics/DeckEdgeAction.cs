using BaseLib.Extensions;
using Chronoskimmer.ChronoskimmerCode.Cards;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;

namespace Chronoskimmer.ChronoskimmerCode.Relics;

[HarmonyPatch(typeof(PlayCardAction), "ExecuteAction")]
internal static class DeckEdgeAction
{
    // Use a registered card ID for each edge so the request travels through the native queue.
    // A real play with one of these cards keeps its own ID and follows the normal path.
    private static ModelId[] Markers()
        => [ModelDb.Card<Patience>().Id, ModelDb.Card<Expunger>().Id, ModelDb.Card<StrikeIronclad>().Id];

    internal static void Request(CardModel card, bool bottom, Creature? target)
    {
        var markers = Markers().Where(id => id != card.Id).ToArray();
        RunManager.Instance.ActionQueueSynchronizer.RequestEnqueue(
            new PlayCardAction(card.Owner, NetCombatCard.FromModel(card), markers[bottom ? 1 : 0], target?.CombatId));
    }

    private static bool Prefix(PlayCardAction __instance, ref Task __result)
    {
        var id = __instance.CardModelId;
        var markers = Markers();
        if (!markers.Contains(id)) return true;
        var card = __instance.NetCombatCard.ToCardModelOrNull();
        if (card is not null && card.Id == id) return true;
        int edge = card is null ? -1 : Array.IndexOf(markers.Where(marker => marker != card.Id).ToArray(), id);
        __result = card is not null && edge is 0 or 1
            ? Execute(__instance, card, bottom: edge == 1) : Task.CompletedTask;
        return false;
    }

    private static Task Execute(PlayCardAction action, CardModel card, bool bottom)
    {
        var player = action.Player;
        if (card.Owner != player || card.Pile?.Type != PileType.Draw
            || player.Creature.CombatState is not { } combat || combat.CurrentSide != CombatSide.Player
            || player.Relics.OfType<DrawPileRelic>().FirstOrDefault() is not { } relic)
            return Task.CompletedTask;

        if (!relic.CanPlayEdge(card, bottom)) return Task.CompletedTask;
        return relic.TryPlayEdge(new GameActionPlayerChoiceContext(action), card, bottom, action.Target);
    }
}
