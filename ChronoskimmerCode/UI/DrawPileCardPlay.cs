using Chronoskimmer.ChronoskimmerCode.Relics;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Runs;

namespace Chronoskimmer.ChronoskimmerCode.UI;

internal static class DrawPileCardPlay
{
    private sealed record Play(CardModel Card, DrawPileRelic Relic, bool Bottom, NCardPlay Controller);
    private static Play? _active;
    private static readonly Action<NHandCardHolder> StopAnimations =
        AccessTools.MethodDelegate<Action<NHandCardHolder>>(AccessTools.Method(typeof(NHandCardHolder), "StopAnimations"));
    private static readonly AccessTools.FieldRef<NPlayerHand, NCardPlay?> HandPlay =
        AccessTools.FieldRefAccess<NPlayerHand, NCardPlay?>("_currentCardPlay");

    internal static void Start(NPlayerHand hand, NHandCardHolder holder, DrawPileRelic relic, bool bottom)
    {
        if (holder.CardModel is not { } card) return;
        var origin = holder.GlobalPosition;
        var slot = holder.Position;
        var scale = holder.Scale;
        var mouseFilter = holder.Hitbox.MouseFilter;
        holder.TopLevel = true;
        holder.GlobalPosition = origin;
        holder.BeginDrag();
        var play = NMouseCardPlay.Create(holder, MegaInput.cancel, wasStartedWithShortcut: false);
        hand.AddChild(play);
        HandPlay(hand) = play;
        _active = new(card, relic, bottom, play);
        play.Finished += _ =>
        {
            if (_active?.Controller == play) _active = null;
            if (GodotObject.IsInstanceValid(hand) && HandPlay(hand) == play) HandPlay(hand) = null;
            if (GodotObject.IsInstanceValid(holder))
            {
                StopAnimations(holder);
                holder.CancelDrag();
                holder.TopLevel = false;
                holder.Position = slot;
                holder.SetScaleInstantly(scale);
                holder.Hitbox.SetEnabled(false);
                holder.Hitbox.SetEnabled(true);
                holder.Hitbox.MouseFilter = mouseFilter;
            }
            if (RunManager.Instance.IsInProgress) RunManager.Instance.HoveredModelTracker.OnLocalCardDeselected();
        };
        RunManager.Instance.HoveredModelTracker.OnLocalCardSelected(card);
        play.Start();
    }

    [HarmonyPatch(typeof(CardModel), nameof(CardModel.TryManualPlay))]
    private static class QueueRelicPlay
    {
        private static bool Prefix(CardModel __instance, Creature? target, ref bool __result)
        {
            if (_active is not { } play || play.Card != __instance || !GodotObject.IsInstanceValid(play.Controller))
                return true;
            __result = play.Relic.CanPlayEdge(__instance, play.Bottom) && __instance.CanPlayTargeting(target);
            if (__result) DeckEdgeAction.Request(__instance, play.Bottom, target);
            return false;
        }
    }
}
