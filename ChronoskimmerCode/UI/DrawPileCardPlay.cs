using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.addons.mega_text;
using System.Runtime.CompilerServices;
using Chronoskimmer.ChronoskimmerCode.Relics;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Multiplayer;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Multiplayer.Game;

namespace Chronoskimmer.ChronoskimmerCode.UI;

internal static class DrawPileCardPlay
{
    private sealed record Edge(Control Preview, DrawPileRelic Relic, bool Bottom)
    {
        public int Count { get; set; } = 1;
        public Rect2 ReturnZone { get; set; }
        public Vector2 Position => Bottom ? new Vector2(-59, -34) : Vector2.Zero;
        public float Angle => Count < 2 ? 0 : HandPosHelper.GetAngle(2, Bottom ? 0 : 1);
    }
    private static readonly ConditionalWeakTable<NHandCardHolder, Edge> Edges = new();
    private static readonly ConditionalWeakTable<CardModel, NHandCardHolder> PreviewCards = new();
    private static readonly Action<NCardPlay, bool> CompletePlay =
        AccessTools.MethodDelegate<Action<NCardPlay, bool>>(AccessTools.Method(typeof(NCardPlay), "Cleanup"));
    private static readonly Vector2 RestScale = Vector2.One * (0.32f * 1.15f * 1.15f);
    private static readonly Vector2 HoverScale = Vector2.One * (0.43f * 1.15f * 1.15f);
    private static readonly AccessTools.FieldRef<NPlayerHand, NCardPlay?> HandPlay =
        AccessTools.FieldRefAccess<NPlayerHand, NCardPlay?>("_currentCardPlay");
    private static readonly AccessTools.FieldRef<NPlayerHand, HashSet<NHandCardHolder>> AwaitingQueue =
        AccessTools.FieldRefAccess<NPlayerHand, HashSet<NHandCardHolder>>("_holdersAwaitingQueue");
    private static readonly AccessTools.FieldRef<NMouseCardPlay, bool> ShortcutPlay =
        AccessTools.FieldRefAccess<NMouseCardPlay, bool>("_skipStartCardDrag");
    private static readonly Action<NHandCardHolder> StopAnimations =
        AccessTools.MethodDelegate<Action<NHandCardHolder>>(AccessTools.Method(typeof(NHandCardHolder), "StopAnimations"));
    private static readonly Action<NPlayerHand, NCardHolder> OnHolderPressed =
        AccessTools.MethodDelegate<Action<NPlayerHand, NCardHolder>>(AccessTools.Method(typeof(NPlayerHand), "OnHolderPressed"));

    private static readonly Func<NPlayerHand, bool> CanPlayCards =
        AccessTools.MethodDelegate<Func<NPlayerHand, bool>>(AccessTools.Method(typeof(NPlayerHand), "CanPlayCards"));
    private static readonly Action<NPlayerHand, NHandCardHolder, bool> StartCardPlay =
        AccessTools.MethodDelegate<Action<NPlayerHand, NHandCardHolder, bool>>(AccessTools.Method(typeof(NPlayerHand), "StartCardPlay"));

    internal static bool TryShortcut(NHandCardHolder? holder)
    {
        if (holder is null || !IsLive(holder) || !holder.IsVisibleInTree() || !Edges.TryGetValue(holder, out var edge)
            || holder.CardModel is not { } card || !edge.Relic.CanPlayEdge(card, edge.Bottom)
            || NPlayerHand.Instance is not { } hand || hand.CurrentMode != NPlayerHand.Mode.Play
            || NOverlayStack.Instance?.ScreenCount > 0 || !CanPlayCards(hand)) return false;
        StartCardPlay(hand, holder, true);
        return true;
    }

    internal static void Attach(NPlayerHand hand, NHandCardHolder holder, Control preview, DrawPileRelic relic, bool bottom)
    {
        var edge = new Edge(preview, relic, bottom);
        Edges.Add(holder, edge);
        if (holder.CardModel is { } model)
        {
            PreviewCards.AddOrUpdate(model, holder);
            holder.TreeExited += () =>
            {
                if (holder.IsQueuedForDeletion() && PreviewCards.TryGetValue(model, out var current) && current == holder)
                    PreviewCards.Remove(model);
            };
        }
        Restore(holder, edge);
        holder.HolderFocused += _ =>
        {
            if (!RealityCardPin.IsPinned(holder) && !IsBeingPlayed(holder) && !hand.InCardPlay)
            {
                if (IsMultiplayer)
                {
                    // The preview sits under the multiplayer player list. Raise only the
                    // drawing order: the list keeps its input so players stay targetable.
                    holder.ZAsRelative = false;
                    holder.ZIndex = HoverAbovePlayerListZ;
                }
                else holder.ZIndex = 3;
                holder.SetAngleInstantly(0);
                holder.SetTargetScale(HoverScale);
            }
        };
        holder.HolderUnfocused += _ => ResetHover(holder);
        holder.HolderMouseClicked += _ =>
        {
            if (NOverlayStack.Instance?.Peek() is null && hand.CurrentMode == NPlayerHand.Mode.Play
                && holder.CardModel is { } card && relic.CanPlayEdge(card, bottom))
                OnHolderPressed(hand, holder);
        };
    }

    internal static void ResetHover(NHandCardHolder holder)
    {
        if (RealityCardPin.IsPinned(holder) || IsBeingPlayed(holder) || !Edges.TryGetValue(holder, out var edge)) return;
        holder.ZAsRelative = true;
        holder.ZIndex = edge.Bottom ? 0 : 1;
        holder.SetTargetAngle(edge.Angle);
        holder.SetTargetScale(RestScale);
    }

    internal static NCard? FindPreview(CardModel card)
        => PreviewCards.TryGetValue(card, out var holder) && GodotObject.IsInstanceValid(holder)
            && !holder.IsQueuedForDeletion() ? holder.CardNode : null;

    [HarmonyPatch(typeof(NHandCardHolder), nameof(NHandCardHolder.UpdateCard))]
    private static class SuppressSpentGlow
    {
        private static void Postfix(NHandCardHolder __instance)
        {
            if (Edges.TryGetValue(__instance, out var edge) && edge.Relic.SpentThisCombat)
                __instance.CardNode?.CardHighlight.AnimHide();
        }
    }

    internal static void RefreshPreviews()
    {
        foreach (var (_, holder) in PreviewCards)
            if (GodotObject.IsInstanceValid(holder) && holder.IsInsideTree() && !holder.IsQueuedForDeletion())
                holder.UpdateCard();
    }

    internal static void Arrange(NHandCardHolder? holder, int count)
    {
        if (holder is null || !Edges.TryGetValue(holder, out var edge) || edge.Count == count) return;
        edge.Count = count;
        if (!IsBeingPlayed(holder)) holder.SetTargetAngle(edge.Angle);
    }

    [HarmonyPatch(typeof(NCardPlay), "TryPlayCard")]
    private static class SubmitEdge
    {
        private static bool Prefix(NCardPlay __instance, Creature? target)
        {
            if (__instance.Holder is not { } holder || !Edges.TryGetValue(holder, out var edge)) return true;
            if (holder.CardModel is not { } card)
            {
                __instance.CancelPlayCard();
                return false;
            }

            bool targeted = card.TargetType is TargetType.AnyEnemy or TargetType.AnyAlly;
            if (!targeted) target = null;
            if (!edge.Relic.CanPlayEdge(card, edge.Bottom) || !card.CanPlayTargeting(target)
                || (target is not null && !target.IsHittable))
            {
                __instance.CancelPlayCard();
                return false;
            }

            if (targeted && NCombatRoom.Instance is { } room) room.LastTargetedCreature = target;
            DeckEdgeAction.Enqueue(card, edge.Bottom, target);
            CompletePlay(__instance, true);
            MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext.ActiveScreenContext.Instance.FocusOnDefaultControl();
            return false;
        }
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
        holder.ZAsRelative = true;
        holder.ZIndex = edge.Bottom ? 0 : 1;
        holder.SetAngleInstantly(edge.Angle);
        holder.SetScaleInstantly(RestScale);
        SetIndexIfAlive(holder, 0);
        holder.Hitbox.MouseFilter = Control.MouseFilterEnum.Stop;
        holder.Hitbox.SetEnabled(true);
    }

    [HarmonyPatch(typeof(NPlayerHand), "StartCardPlay")]
    private static class NativeDrag
    {
        private static void Prefix(NHandCardHolder holder)
        {
            if (!Edges.TryGetValue(holder, out var edge)) return;
            var rect = holder.Hitbox.GetGlobalRect();
            edge.ReturnZone = rect.Grow(20);
            foreach (var sibling in edge.Preview.GetChildren().OfType<NHandCardHolder>())
                if (sibling != holder) edge.ReturnZone = edge.ReturnZone.Merge(sibling.Hitbox.GetGlobalRect().Grow(20));
        }

        private static void Postfix(NPlayerHand __instance, NHandCardHolder holder)
        {
            if (!Edges.TryGetValue(holder, out var edge) || HandPlay(__instance) is not { } play) return;
            play.Finished += success =>
            {
                if (!success || !IsLive(holder) || !IsLive(edge.Preview)) return;
                AwaitingQueue(__instance).Remove(holder);
                Restore(holder, edge);
            };
            SetIndexIfAlive(holder, 0);
        }
    }

    [HarmonyPatch(typeof(NMouseCardPlay), "IsCardInPlayZone")]
    private static class PreviewReturnZone
    {
        private static void Postfix(NMouseCardPlay __instance, ref bool __result)
        {
            if (__result && __instance.Holder is { } holder && Edges.TryGetValue(holder, out var edge)
                && !ShortcutPlay(__instance))
            {
                var mouse = edge.Preview.GetGlobalMousePosition();
                // The preview overlaps the multiplayer player list. A name there is a valid
                // target, so hovering it must not count as returning the card.
                __result = !edge.ReturnZone.HasPoint(mouse) || IsOverPlayerList(mouse);
            }
        }
    }

    private const int HoverAbovePlayerListZ = 20;

    private static bool IsMultiplayer => RunManager.Instance.NetService.Type.IsMultiplayer();

    internal static bool IsOverPlayerList(Vector2 globalPoint)
    {
        if (!IsMultiplayer || NRun.Instance?.GlobalUi.MultiplayerPlayerContainer is not { } list
            || !list.IsVisibleInTree()) return false;
        return list.FindChildren("*", nameof(NMultiplayerPlayerState), true, false).OfType<NMultiplayerPlayerState>()
            .Any(state => state.IsVisibleInTree() && state.GetGlobalRect().HasPoint(globalPoint));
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

    [HarmonyPatch(typeof(NPlayerHand), "RefreshLayout")]
    private static class KeepHandNumbers
    {
        private static void Postfix(NPlayerHand __instance)
        {
            if (HandPlay(__instance) is not { } play || !GodotObject.IsInstanceValid(play) || play.IsQueuedForDeletion()
                || play.Holder is not { } holder || !IsLive(holder) || !Edges.TryGetValue(holder, out _)) return;
            var active = __instance.ActiveHolders;
            int index = 0;
            foreach (var activeHolder in active)
                if (activeHolder != holder && IsLive(activeHolder)) SetIndexIfAlive(activeHolder, ++index);
            SetIndexIfAlive(holder, 0);
        }
    }

    private static bool IsLive(Node node) => GodotObject.IsInstanceValid(node)
        && node.IsInsideTree() && !node.IsQueuedForDeletion();

    private static void SetIndexIfAlive(NHandCardHolder holder, int index)
    {
        if (IsLive(holder) && holder.IsNodeReady()
            && holder.GetNodeOrNull<MegaLabel>("%HandIndex") is { } label && IsLive(label))
        {
            label.SetTextAutoSize(index.ToString());
            label.Visible = index > 0 && SaveManager.Instance.PrefsSave.ShowCardIndices;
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
                __result = __instance.GetViewport().GetVisibleRect().Size.Y * 0.95f;
        }
    }
}
