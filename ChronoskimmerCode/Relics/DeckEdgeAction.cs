using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Runs;

namespace Chronoskimmer.ChronoskimmerCode.Relics;

internal static class DeckEdgeAction
{
    // The native packet has no origin field. A registered model ID distinct
    // from the real combat card marks an explicit draw-pile action.
    private static readonly string[] MarkerEntries =
        ["CHRONOSKIMMER-PATIENCE", "CHRONOSKIMMER-EXPUNGER", "STRIKE_IRONCLAD"];

    private static readonly Action<PlayCardAction, PlayerChoiceContext> SetChoiceContext =
        AccessTools.MethodDelegate<Action<PlayCardAction, PlayerChoiceContext>>(
            AccessTools.PropertySetter(typeof(PlayCardAction), nameof(PlayCardAction.PlayerChoiceContext)));

    private static IEnumerable<string> Markers(CardModel card) => MarkerEntries.Where(entry => entry != card.Id.Entry);

    internal static void Enqueue(CardModel card, bool bottom, Creature? target)
    {
        var marker = new ModelId(card.Id.Category, Markers(card).ElementAt(bottom ? 1 : 0));
        var action = new PlayCardAction(card.Owner, NetCombatCard.FromModel(card), marker, target?.CombatId);
        TaskHelper.RunSafely(card.OnEnqueuePlayVfx(target));
        RunManager.Instance.ActionQueueSynchronizer.RequestEnqueue(action);
    }

    private static bool IsMarked(PlayCardAction action, CardModel? card)
        => MarkerEntries.Contains(action.CardModelId.Entry) && card?.Id != action.CardModelId;

    [HarmonyPatch(typeof(PlayCardAction), "ExecuteAction")]
    private static class ExecuteDeckPlay
    {
        private static bool Prefix(PlayCardAction __instance, ref Task __result)
        {
            if (!MarkerEntries.Contains(__instance.CardModelId.Entry)) return true;
            var card = __instance.NetCombatCard.ToCardModelOrNull();
            if (!IsMarked(__instance, card)) return true;
            __result = card is null ? Task.CompletedTask : Execute(__instance, card);
            return false;
        }

        private static async Task Execute(PlayCardAction action, CardModel card)
        {
            var player = action.Player;
            if (player.Creature.CombatState is not { } combat || CombatManager.Instance.IsOverOrEnding) return;
            var target = await combat.GetCreatureAsync(action.TargetId, 10);
            var relic = player.Relics.OfType<DrawPileRelic>().FirstOrDefault();
            int edge = Array.IndexOf(Markers(card).Take(2).ToArray(), action.CardModelId.Entry);
            if (card.Owner != player || combat.CurrentSide != CombatSide.Player || player.Creature.IsDead
                || edge < 0 || relic?.CanPlayEdge(card, bottom: edge == 1) != true
                || !card.CanPlayTargeting(target) || (target is not null && !target.IsHittable))
            {
                Log.Warn($"Chronoskimmer deck-edge play canceled for {card.Id.Entry} during queue execution.");
                return;
            }

            relic.SpendEdgePlay();
            var (energy, stars) = await card.SpendResources();
            var context = new GameActionPlayerChoiceContext(action);
            SetChoiceContext(action, context);
            await card.OnPlayWrapper(context, target, isAutoPlay: false, new ResourceInfo
            {
                EnergySpent = energy, EnergyValue = energy, StarsSpent = stars, StarValue = stars
            });
        }
    }

    [HarmonyPatch(typeof(NCardPlayQueue), "OnActionEnqueued")]
    private static class SkipHandQueueForEdge
    {
        private static bool Prefix(GameAction action)
            => action is not PlayCardAction play || !MarkerEntries.Contains(play.CardModelId.Entry)
                || !IsMarked(play, play.NetCombatCard.ToCardModelOrNull());
    }
}
