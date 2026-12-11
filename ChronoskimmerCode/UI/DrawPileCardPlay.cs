using System.Runtime.CompilerServices;
using Chronoskimmer.ChronoskimmerCode.Relics;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Combat;

namespace Chronoskimmer.ChronoskimmerCode.UI;

internal static class DrawPileCardPlay
{
    private sealed record Edge(Control Preview, DrawPileRelic Relic, bool Bottom, Vector2 Position, float Angle);
    private static readonly ConditionalWeakTable<NHandCardHolder, Edge> Edges = new();
    private static readonly Vector2 RestScale = Vector2.One * 0.32f;
    private static readonly Vector2 HoverScale = Vector2.One * 0.43f;
    private static readonly AccessTools.FieldRef<NPlayerHand, NCardPlay?> HandPlay =
        AccessTools.FieldRefAccess<NPlayerHand, NCardPlay?>("_currentCardPlay");
    private static readonly AccessTools.FieldRef<NPlayerHand, HashSet<NHandCardHolder>> AwaitingQueue =
        AccessTools.FieldRefAccess<NPlayerHand, HashSet<NHandCardHolder>>("_holdersAwaitingQueue");
    private static readonly Action<NHandCardHolder> StopAnimations =
        AccessTools.MethodDelegate<Action<NHandCardHolder>>(AccessTools.Method(typeof(NHandCardHolder), "StopAnimations"));
    private static readonly Action<NPlayerHand, NCardHolder> OnHolderPressed =
        AccessTools.MethodDelegate<Action<NPlayerHand, NCardHolder>>(AccessTools.Method(typeof(NPlayerHand), "OnHolderPressed"));

    internal static void Attach(NPlayerHand hand, NHandCardHolder holder, Control preview, DrawPileRelic relic, bool bottom)
    {
        var edge = new Edge(preview, relic, bottom, bottom ? new Vector2(-59, -34) : Vector2.Zero, bottom ? -7 : 9);
        Edges.Add(holder, edge);
        Restore(holder, edge);
        holder.HolderFocused += _ =>
        {
            if (!IsBeingPlayed(holder) && !hand.InCardPlay)
            {
                holder.ZIndex = 3;
                holder.SetAngleInstantly(0);
                holder.SetTargetScale(HoverScale);
            }
        };
        holder.HolderUnfocused += _ =>
        {
            if (!IsBeingPlayed(holder))
            {
                holder.ZIndex = edge.Bottom ? 0 : 1;
                holder.SetTargetAngle(edge.Angle);
                holder.SetTargetScale(RestScale);
            }
        };
        holder.HolderMouseClicked += _ =>
        {
            if (hand.CurrentMode == NPlayerHand.Mode.Play && holder.CardModel is { } card && relic.CanPlayEdge(card, bottom))
                OnHolderPressed(hand, holder);
        };
    }

    internal static bool TryGetActiveEdge(CardModel card, out bool bottom)
    {
        bottom = false;
        if (NPlayerHand.Instance is not { } hand || HandPlay(hand)?.Holder is not { } holder
            || holder.CardModel != card || !Edges.TryGetValue(holder, out var edge))
            return false;
        bottom = edge.Bottom;
        return true;
    }

    private static bool IsBeingPlayed(NHandCardHolder holder)
        => NPlayerHand.Instance is { } hand && HandPlay(hand) is { } play
            && GodotObject.IsInstanceValid(play) && play.Holder == holder;

    private static void Restore(NHandCardHolder holder, Edge edge)
    {
        StopAnimations(holder);
        holder.CancelDrag();
        if (holder.GetParent() != edge.Preview) holder.Reparent(edge.Preview, false);
        holder.Position = edge.Position;
        holder.ZIndex = edge.Bottom ? 0 : 1;
        holder.SetAngleInstantly(edge.Angle);
        holder.SetScaleInstantly(RestScale);
        holder.SetIndexLabel(0);
        holder.Hitbox.MouseFilter = Control.MouseFilterEnum.Stop;
        holder.Hitbox.SetEnabled(true);
    }

    [HarmonyPatch(typeof(NPlayerHand), "StartCardPlay")]
    private static class NativeDrag
    {
        private static void Postfix(NPlayerHand __instance, NHandCardHolder holder)
        {
            if (!Edges.TryGetValue(holder, out var edge) || HandPlay(__instance) is not { } play) return;
            play.Finished += success =>
            {
                if (!success) return; // Native cancellation calls ReturnHolderToHand.
                AwaitingQueue(__instance).Remove(holder);
                Restore(holder, edge);
            };
            holder.SetIndexLabel(0);
        }
    }

    [HarmonyPatch(typeof(NPlayerHand), "ReturnHolderToHand")]
    private static class ReturnEdge
    {
        private static bool Prefix(NPlayerHand __instance, NHandCardHolder holder)
        {
            if (!Edges.TryGetValue(holder, out var edge)) return true;
            AwaitingQueue(__instance).Remove(holder);
            if (GodotObject.IsInstanceValid(edge.Preview) && edge.Preview.IsInsideTree()) Restore(holder, edge);
            else holder.QueueFree();
            return false;
        }
    }

    [HarmonyPatch(typeof(NMouseCardPlay), "get_PlayZoneThreshold")]
    private static class EdgePlayZone
    {
        private static void Postfix(NMouseCardPlay __instance, ref float __result)
        {
            // An edge starts higher than a hand card. Use the hand's play zone
            // so aiming down at a valid enemy does not cancel the play.
            if (__instance.Holder is { } holder && Edges.TryGetValue(holder, out _))
                __result = __instance.GetViewport().GetVisibleRect().Size.Y * 0.75f;
        }
    }
}
