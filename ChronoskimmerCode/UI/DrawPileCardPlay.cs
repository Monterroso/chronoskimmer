using Chronoskimmer.ChronoskimmerCode.Relics;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Runs;

namespace Chronoskimmer.ChronoskimmerCode.UI;

internal static class DrawPileCardPlay
{
    private sealed record Play(CardModel Card, DrawPileRelic Relic, bool Bottom);
    private static readonly AsyncLocal<Play?> Active = new();
    private static readonly AccessTools.FieldRef<NPlayerHand, NCardPlay?> HandPlay =
        AccessTools.FieldRefAccess<NPlayerHand, NCardPlay?>("_currentCardPlay");

    internal static void Start(NCombatUi ui, NPlayerHand hand, Control tile, DrawPileRelic relic, CardModel card, bool bottom)
    {
        if (CombatCardPreview.Create(card) is not { } visual) return;
        var holder = NHandCardHolder.Create(visual, hand);
        holder.TopLevel = true;
        ui.AddChild(holder);
        holder.GlobalPosition = tile.GetGlobalRect().GetCenter();
        holder.ZIndex = 40;
        holder.BeginDrag();
        var play = NMouseCardPlay.Create(holder, MegaInput.cancel, wasStartedWithShortcut: false);
        hand.AddChild(play);
        HandPlay(hand) = play;
        tile.Hide();
        play.Finished += _ =>
        {
            if (GodotObject.IsInstanceValid(hand) && HandPlay(hand) == play) HandPlay(hand) = null;
            if (GodotObject.IsInstanceValid(tile)) tile.Show();
            if (GodotObject.IsInstanceValid(holder)) holder.QueueFree();
            if (RunManager.Instance.IsInProgress) RunManager.Instance.HoveredModelTracker.OnLocalCardDeselected();
        };
        RunManager.Instance.HoveredModelTracker.OnLocalCardSelected(card);

        // The native mouse controller keeps this context across its drag and targeting awaits.
        var previous = Active.Value;
        Active.Value = new(card, relic, bottom);
        try { play.Start(); }
        finally { Active.Value = previous; }
    }

    [HarmonyPatch(typeof(CardModel), nameof(CardModel.CanPlay),
        [typeof(UnplayableReason), typeof(AbstractModel)], [ArgumentType.Out, ArgumentType.Out])]
    private static class RelicResourceCheck
    {
        private static void Postfix(CardModel __instance, ref UnplayableReason reason, ref bool __result)
        {
            if (Active.Value is not { } play || play.Card != __instance) return;
            reason &= ~(UnplayableReason.EnergyCostTooHigh | UnplayableReason.StarCostTooHigh);
            __result = reason == UnplayableReason.None && play.Relic.CanPlayEdge(__instance, play.Bottom);
        }
    }

    [HarmonyPatch(typeof(CardModel), nameof(CardModel.TryManualPlay))]
    private static class QueueRelicPlay
    {
        private static bool Prefix(CardModel __instance, Creature? target, ref bool __result)
        {
            if (Active.Value is not { } play || play.Card != __instance) return true;
            __result = play.Relic.CanPlayEdge(__instance, play.Bottom) && __instance.IsValidTarget(target);
            if (__result) DeckEdgeAction.Request(__instance, play.Bottom, target);
            return false;
        }
    }
}
