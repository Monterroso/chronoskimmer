using Chronoskimmer.ChronoskimmerCode.Cards;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.addons.mega_text;

namespace Chronoskimmer.ChronoskimmerCode.UI;

internal static class OrderedHandSelection
{
    internal static async Task<int> MoveToTop(PlayerChoiceContext context, CardModel source, bool required)
    {
        var hand = PileType.Hand.GetPile(source.Owner);
        int count = hand.Cards.Count;
        if (count == 0) return 0;
        var prompt = new LocString("static_hover_tips", required
            ? "CHRONOSKIMMER-REWIND.prompt" : "CHRONOSKIMMER-DELAY_THE_INEVITABLE.prompt");
        var prefs = new CardSelectorPrefs(prompt, required ? count : 0, count) { RequireManualConfirmation = true };
        var chosen = (await CardSelectCmd.FromHand(context, source.Owner, prefs, null, source))
            .Where(card => card.Pile == hand).Distinct().ToList();
        if (required) chosen.AddRange(hand.Cards.Except(chosen));
        for (int i = chosen.Count - 1; i >= 0; i--)
            await CardPileCmd.Add(chosen[i], PileType.Draw, CardPilePosition.Top, source);
        return chosen.Count;
    }

    [HarmonyPatch(typeof(NPlayerHand), nameof(NPlayerHand.SelectCards))]
    private static class TrackOrderedSelection
    {
        private static void Prefix(NPlayerHand __instance, AbstractModel? source)
        {
            if (source is Rewind or DelayTheInevitable) __instance.SetMeta("chronoskimmer_ordered_hand", true);
        }
    }

    [HarmonyPatch(typeof(NPlayerHand), "AfterCardsSelected")]
    private static class ClearOrderedSelection
    {
        private static void Prefix(NPlayerHand __instance)
        {
            if (__instance.HasMeta("chronoskimmer_ordered_hand"))
                __instance.RemoveMeta("chronoskimmer_ordered_hand");
        }
    }

    [HarmonyPatch(typeof(NSelectedHandCardHolder), nameof(NSelectedHandCardHolder.Create))]
    private static class CopyNativeLabel
    {
        // An exception here would abort the native selection callback before it refreshes the
        // confirm button, so the order label must never throw.
        private static void Postfix(NHandCardHolder originalHolder, NSelectedHandCardHolder __result)
        {
            try
            {
                if (NPlayerHand.Instance?.HasMeta("chronoskimmer_ordered_hand") != true
                    || originalHolder.GetNodeOrNull<Label>("%HandIndex") is not { } native) return;
                // Keep the script so the copy is still a MegaLabel with native auto-sizing.
                if (native.Duplicate() is not Label label) return;
                label.Name = "ChronoskimmerDeckOrder";
                label.MouseFilter = Control.MouseFilterEnum.Ignore;
                label.Show();
                __result.AddChild(label);
            }
            catch (Exception error)
            {
                MainFile.Logger.Warn($"Could not label the ordered hand selection: {error.Message}");
            }
        }
    }

    [HarmonyPatch(typeof(NPlayerHand), "OnCardSelected")]
    private static class RefreshAdded
    {
        private static void Postfix(Node __0) => Refresh(__0, removed: false);
    }

    [HarmonyPatch(typeof(NPlayerHand), "OnCardDeselected")]
    private static class RefreshRemoved
    {
        private static void Postfix(Node __0) => Refresh(__0, removed: true);
    }

    private static void Refresh(Node node, bool removed)
    {
        if (NPlayerHand.Instance?.HasMeta("chronoskimmer_ordered_hand") != true || node.GetParent() is not { } parent)
            return;
        int position = 0;
        foreach (var holder in parent.GetChildren().OfType<NSelectedHandCardHolder>())
        {
            if (removed && holder == node) continue;
            position++;
            switch (holder.GetNodeOrNull<Label>("ChronoskimmerDeckOrder"))
            {
                case MegaLabel mega: mega.SetTextAutoSize(position.ToString()); break;
                case { } plain: plain.Text = position.ToString(); break;
            }
        }
    }
}
