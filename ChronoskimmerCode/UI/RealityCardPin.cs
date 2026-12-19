using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Combat;

namespace Chronoskimmer.ChronoskimmerCode.UI;

internal static class RealityCardPin
{
    private static NHandCardHolder? _holder;
    private static int _pinnedZ;
    private static readonly Action<NHandCardHolder> StopAnimations =
        AccessTools.MethodDelegate<Action<NHandCardHolder>>(AccessTools.DeclaredMethod(typeof(NHandCardHolder), "StopAnimations"));
    private static readonly Action<NPlayerHand, NHandCardHolder> Unfocus =
        AccessTools.MethodDelegate<Action<NPlayerHand, NHandCardHolder>>(AccessTools.DeclaredMethod(typeof(NPlayerHand), "OnHolderUnfocused"));

    internal static bool IsPinned(NHandCardHolder holder) => _holder == holder;

    internal static void Select(CardModel? card)
    {
        var next = card is null ? null : RealityCardNumbers.FindVisual(card)?.GetParent() as NHandCardHolder;
        if (next == _holder) return;
        var previous = _holder;
        _holder = null;
        if (GodotObject.IsInstanceValid(previous))
        {
            if (NPlayerHand.Instance is { } hand && hand.FocusedHolder == previous)
            {
                previous!.ZIndex = 0;
                Unfocus(hand, previous);
            }
            else
                DrawPileCardPlay.ResetHover(previous!);
        }

        _holder = next;
        if (GodotObject.IsInstanceValid(next))
        {
            _pinnedZ = next!.ZIndex;
            StopAnimations(next);
        }
    }

    [HarmonyPatch(typeof(NHandCardHolder), "DoCardHoverEffects")]
    private static class KeepDrawingOrder
    {
        private static void Postfix(NHandCardHolder __instance)
        {
            if (IsPinned(__instance)) __instance.ZIndex = _pinnedZ;
        }
    }

    [HarmonyPatch(typeof(NPlayerHand), "OnHolderFocused")]
    private static class KeepFocus
    {
        private static bool Prefix() => !GodotObject.IsInstanceValid(_holder);
    }

    [HarmonyPatch(typeof(NPlayerHand), "OnHolderUnfocused")]
    private static class KeepRaised
    {
        private static bool Prefix() => !GodotObject.IsInstanceValid(_holder);
    }
}
