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
        RemoveGhostHolders(chosen);
        return chosen.Count;
    }

    // Playtest 23: topdecked cards could leave empty holders that kept their space in the hand.
    private static void RemoveGhostHolders(IReadOnlyCollection<CardModel> moved)
    {
        if (NPlayerHand.Instance is not { } hand || !GodotObject.IsInstanceValid(hand)) return;
        bool removed = false;
        foreach (var holder in hand.Holders.ToArray())
        {
            if (!GodotObject.IsInstanceValid(holder)) continue;
            var model = holder.CardNode?.Model;
            bool ghost = model is null ? holder.CardNode is null : moved.Contains(model) && model.Pile?.Type != PileType.Hand;
            if (!ghost) continue;
            hand.RemoveCardHolder(holder);
            if (GodotObject.IsInstanceValid(holder) && holder.GetParent() is null) holder.QueueFree();
            removed = true;
        }
        if (removed) hand.RefreshLayout();
    }

    [HarmonyPatch(typeof(NPlayerHand), nameof(NPlayerHand.SelectCards))]
    private static class TrackOrderedSelection
    {
        private static void Prefix(NPlayerHand __instance, AbstractModel? source)
        {
            if (source is Rewind or DelayTheInevitable) __instance.SetMeta("chronoskimmer_ordered_hand", true);
        }

        private static void Postfix(NPlayerHand __instance, AbstractModel? source)
        {
            if (source is not (Rewind or DelayTheInevitable)) return;
            Callable.From(() => RaiseHeader(__instance)).CallDeferred();
        }
    }

    private const string HeaderShiftMeta = "chronoskimmer_header_shift";
    private const string HeaderClipMeta = "chronoskimmer_header_clip";
    private const string HeaderScrollMeta = "chronoskimmer_header_scroll";

    // Playtest 23: the two-line Rewind prompt grew down into the selected cards, so it was raised by a line.
    // Playtest 24: the native header box is only one line tall, so everything past the first line was clipped.
    // The box now grows upward until every line fits: its bottom edge stays where the native one-line prompt
    // sits and the extra lines sit above it.
    private static void RaiseHeader(NPlayerHand hand)
    {
        if (!GodotObject.IsInstanceValid(hand) || !hand.HasMeta("chronoskimmer_ordered_hand")
            || hand._selectionHeader is not { } header || hand.HasMeta(HeaderShiftMeta)) return;
        int lines = Math.Max(Math.Max(1, header.GetLineCount()), header.GetParsedText().Count(c => c == '\n') + 1);
        if (lines <= 1) return;
        int fontSize = header.GetThemeFontSize("normal_font_size");
        float lineHeight = header.GetThemeFont("normal_font") is { } font
            ? font.GetHeight(fontSize) + header.GetThemeConstant("line_separation") : 0;
        if (lineHeight <= 0) lineHeight = header.GetContentHeight() / lines;
        if (lineHeight <= 0) lineHeight = fontSize * 1.2f;
        float needed = Math.Max(lineHeight * lines, header.GetContentHeight());
        float grow = Math.Max(lineHeight * (lines - 1), needed - header.Size.Y);
        if (grow <= 0) return;
        hand.SetMeta(HeaderClipMeta, header.ClipContents);
        hand.SetMeta(HeaderScrollMeta, header.ScrollActive);
        header.ScrollActive = false;
        header.ClipContents = false;
        header.OffsetTop -= grow;
        hand.SetMeta(HeaderShiftMeta, grow);
    }

    private static void RestoreHeader(NPlayerHand hand)
    {
        if (!hand.HasMeta(HeaderShiftMeta)) return;
        float grow = hand.GetMeta(HeaderShiftMeta).AsSingle();
        hand.RemoveMeta(HeaderShiftMeta);
        if (hand._selectionHeader is not { } header || !GodotObject.IsInstanceValid(header)) return;
        header.OffsetTop += grow;
        if (hand.HasMeta(HeaderClipMeta)) header.ClipContents = hand.GetMeta(HeaderClipMeta).AsBool();
        if (hand.HasMeta(HeaderScrollMeta)) header.ScrollActive = hand.GetMeta(HeaderScrollMeta).AsBool();
        hand.RemoveMeta(HeaderClipMeta);
        hand.RemoveMeta(HeaderScrollMeta);
    }

    [HarmonyPatch(typeof(NPlayerHand), "AfterCardsSelected")]
    private static class ClearOrderedSelection
    {
        private static void Prefix(NPlayerHand __instance)
        {
            if (__instance.HasMeta("chronoskimmer_ordered_hand"))
                __instance.RemoveMeta("chronoskimmer_ordered_hand");
            RestoreHeader(__instance);
        }
    }

    [HarmonyPatch(typeof(NSelectedHandCardHolder), nameof(NSelectedHandCardHolder.Create))]
    private static class CopyNativeLabel
    {
        private static void Postfix(NHandCardHolder originalHolder, NSelectedHandCardHolder __result)
        {
            if (NPlayerHand.Instance?.HasMeta("chronoskimmer_ordered_hand") != true
                || originalHolder.GetNodeOrNull<Label>("%HandIndex") is not { } native) return;
            // Playtest 23: Duplicate(0) dropped the label's MegaLabel script, so the cast threw inside the native
            // selection. The selected card then stayed as a transparent holder in the hand, the confirm button
            // was not refreshed and topdecked cards left empty holders behind. Keep the script, and never let
            // the label break the native selection.
            try
            {
                if (native.Duplicate((int)(Node.DuplicateFlags.Scripts | Node.DuplicateFlags.Groups)) is not Label label)
                    return;
                label.Name = "ChronoskimmerDeckOrder";
                label.MouseFilter = Control.MouseFilterEnum.Ignore;
                label.Show();
                __result.AddChild(label);
            }
            catch (Exception error)
            {
                MainFile.Logger.Warn($"Could not add the deck order label: {error.Message}");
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
                case { } label: label.Text = position.ToString(); break;
            }
        }
        // The native confirm button and selected-card layout refresh after the change.
        if (NPlayerHand.Instance is { } hand)
            Callable.From(() =>
            {
                if (!GodotObject.IsInstanceValid(hand) || !hand.IsInCardSelection) return;
                hand.RefreshSelectModeConfirmButton();
                hand._selectedHandCardContainer.RefreshHolderPositions();
            }).CallDeferred();
    }
}
