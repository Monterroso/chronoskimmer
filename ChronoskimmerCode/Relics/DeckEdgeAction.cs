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
using MegaCrit.Sts2.Core.Nodes.Combat;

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

    private static async Task Execute(PlayCardAction action, CardModel card, bool bottom)
    {
        var player = action.Player;
        if (card.Owner != player || player.Creature.CombatState is not { } combat) return;
        var target = await combat.GetCreatureAsync(action.TargetId, 10);
        if (combat.CurrentSide != CombatSide.Player
            || player.Relics.OfType<DrawPileRelic>().FirstOrDefault() is not { } relic
            || !relic.CanPlayEdge(card, bottom) || !card.CanPlayTargeting(target))
            return;

        relic.SpendEdgePlay();
        var (energy, stars) = await card.SpendResources();
        await card.OnPlayWrapper(new GameActionPlayerChoiceContext(action), target, isAutoPlay: false,
            new ResourceInfo { EnergySpent = energy, EnergyValue = energy, StarsSpent = stars, StarValue = stars });
    }

    // Draw-pile cards enter the native play container from the pile during manual play.
    // The hand queue only has holders for cards that are already in hand.
    [HarmonyPatch(typeof(NCardPlayQueue), "OnActionEnqueued")]
    private static class SkipHandQueueForEdge
    {
        private static bool Prefix(GameAction action)
            => action is not PlayCardAction play || !Markers().Contains(play.CardModelId)
                || play.NetCombatCard.ToCardModelOrNull()?.Id == play.CardModelId;
    }
}
