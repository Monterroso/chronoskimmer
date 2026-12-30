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

internal static partial class OrderedHandSelection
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
            if (__instance.GetNodeOrNull<HandOrderControls>(nameof(HandOrderControls)) is null)
                __instance.AddChild(new HandOrderControls { Name = nameof(HandOrderControls), Hand = __instance });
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
        // Playtest 28-1: the grown prompt lets the mouse through to the cards under it.
        header.MouseFilter = Control.MouseFilterEnum.Ignore;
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
            if (__instance.GetNodeOrNull<HandOrderControls>(nameof(HandOrderControls)) is { } controls)
            {
                controls.Finish();
                controls.QueueFree();
            }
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
                label.Name = DeckOrderLabel.NodeName;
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
        Renumber(parent.GetChildren().OfType<NSelectedHandCardHolder>().Where(holder => !removed || holder != node));
        // The native confirm button and selected-card layout refresh after the change.
        if (NPlayerHand.Instance is { } hand)
            Callable.From(() =>
            {
                if (!GodotObject.IsInstanceValid(hand) || !hand.IsInCardSelection) return;
                hand.RefreshSelectModeConfirmButton();
                hand._selectedHandCardContainer.RefreshHolderPositions();
            }).CallDeferred();
    }

    private static void Renumber(IEnumerable<NSelectedHandCardHolder> holders)
    {
        int position = 0;
        foreach (var holder in holders)
        {
            position++;
            if (holder.GetNodeOrNull<Label>(DeckOrderLabel.NodeName) is { } label)
                DeckOrderLabel.SetText(label, position.ToString());
        }
    }

    // Playtest 28-1, while Rewind's or Delay the Inevitable's selection is open:
    // - Each selected card's number moves with the card. The native holder is placed where the card is going and the
    //   card slides into it, so a number fixed to the holder was shown there before the card arrived.
    // - A selected card can be dragged to another place in the row, as in Scry. The other cards make room, the
    //   numbers follow the order the drop would leave, and the drop reorders the selection itself, so the cards go
    //   onto the Draw Pile in the order shown. A short click still returns a card to the hand.
    private sealed partial class HandOrderControls : Node
    {
        private const string BaseMeta = "chronoskimmer_label_base";
        internal NPlayerHand Hand { get; init; } = null!;
        private NSelectedHandCardHolder? _pressed;
        private Vector2 _pressPosition;
        private Vector2 _grabOffset;
        private NSelectedHandCardHolder? _dragged;
        private (NSelectedHandCardHolder Holder, Vector2 Position)[] _slots = [];
        private int _from;
        private int _to;

        private Control? Container => GodotObject.IsInstanceValid(Hand) ? Hand._selectedHandCardContainer : null;

        private List<NSelectedHandCardHolder> Holders()
            => Container?.GetChildren().OfType<NSelectedHandCardHolder>()
                .Where(holder => GodotObject.IsInstanceValid(holder) && !holder.IsQueuedForDeletion()).ToList() ?? [];

        public override void _Process(double delta)
        {
            if (Container is not { } container || !container.IsVisibleInTree()) return;
            foreach (var holder in Holders()) FollowCard(holder);
            if (_dragged is not { } dragged || !GodotObject.IsInstanceValid(dragged)) return;
            var pointer = container.GetGlobalMousePosition();
            if (!Input.IsMouseButtonPressed(MouseButton.Left))
            {
                UpdateSlot(pointer);
                FinishDrag(commit: true);
                return;
            }
            dragged.GlobalPosition = pointer + _grabOffset;
            UpdateSlot(pointer);
            for (int index = 0; index < _slots.Length; index++)
            {
                if (index == _from || !GodotObject.IsInstanceValid(_slots[index].Holder)) continue;
                int destination = index > _from && index <= _to ? index - 1 : index < _from && index >= _to ? index + 1 : index;
                var holder = _slots[index].Holder;
                holder.Position = holder.Position.Lerp(_slots[destination].Position, Math.Min(1, (float)delta * 20));
            }
        }

        // The label keeps its place on the card: the card's offset inside its holder is added to it.
        private static void FollowCard(NSelectedHandCardHolder holder)
        {
            if (holder.GetNodeOrNull<Label>(DeckOrderLabel.NodeName) is not { } label) return;
            if (!label.HasMeta(BaseMeta)) label.SetMeta(BaseMeta, label.Position);
            var offset = holder.CardNode is { } card && GodotObject.IsInstanceValid(card) ? card.Position : Vector2.Zero;
            var position = label.GetMeta(BaseMeta).AsVector2() + offset;
            if (label.Position != position) label.Position = position;
        }

        public override void _Input(InputEvent input)
        {
            if (Container is not { } container || !container.IsVisibleInTree() || !Hand.IsInCardSelection)
            {
                FinishDrag(commit: false);
                return;
            }
            var pointer = container.GetGlobalMousePosition();
            if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left } button)
            {
                if (button.Pressed)
                {
                    _pressed = FindHolder(GetViewport().GuiGetHoveredControl());
                    _pressPosition = pointer;
                    _grabOffset = (_pressed?.GlobalPosition ?? pointer) - pointer;
                }
                else
                {
                    bool dragging = _dragged is not null;
                    if (dragging) UpdateSlot(pointer);
                    FinishDrag(commit: true);
                    // The release would otherwise click the card and return it to the hand.
                    if (dragging) GetViewport().SetInputAsHandled();
                }
            }
            else if (_pressed is not null && _dragged is null && input is InputEventMouseMotion
                && pointer.DistanceSquaredTo(_pressPosition) > 100f)
            {
                BeginDrag();
                if (_dragged is not null) GetViewport().SetInputAsHandled();
            }
        }

        private NSelectedHandCardHolder? FindHolder(Node? hovered)
        {
            for (; hovered is not null && hovered != Hand; hovered = hovered.GetParent())
                if (hovered is NSelectedHandCardHolder holder && holder.GetParent() == Container) return holder;
            return null;
        }

        private void BeginDrag()
        {
            var holders = Holders();
            if (_pressed is not { } pressed || holders.IndexOf(pressed) is var from && from < 0 || holders.Count < 2) return;
            _from = from;
            _to = from;
            _slots = holders.Select(holder => (holder, holder.Position)).ToArray();
            _dragged = pressed;
            pressed.Hitbox.SetEnabled(false);
            pressed.ZIndex = 100;
        }

        private void UpdateSlot(Vector2 pointer)
        {
            if (_dragged is not { } dragged || _slots.Length == 0 || dragged.GetParent() is not Control parent) return;
            var local = parent.GetGlobalTransformWithCanvas().AffineInverse() * pointer;
            int to = Enumerable.Range(0, _slots.Length).MinBy(index => _slots[index].Position.DistanceSquaredTo(local));
            if (to == _to) return;
            _to = to;
            var order = _slots.Select(slot => slot.Holder).ToList();
            order.RemoveAt(_from);
            order.Insert(_to, dragged);
            Renumber(order);
        }

        internal void Finish() => FinishDrag(commit: false);

        private void FinishDrag(bool commit)
        {
            _pressed = null;
            if (_dragged is not { } dragged) return;
            _dragged = null;
            foreach (var slot in _slots)
                if (GodotObject.IsInstanceValid(slot.Holder)) slot.Holder.Position = slot.Position;
            if (GodotObject.IsInstanceValid(dragged))
            {
                dragged.ZIndex = 0;
                dragged.Hitbox.SetEnabled(true);
            }
            var holders = _slots.Select(slot => slot.Holder).ToList();
            _slots = [];
            if (commit && _to != _from && Container is { } container && GodotObject.IsInstanceValid(dragged))
            {
                holders.RemoveAt(_from);
                holders.Insert(_to, dragged);
                Reorder(container, holders);
            }
            Renumber(Holders());
        }

        // The holders change places in the container, and the native selection list takes the same order: it is the
        // order the cards are returned in, and the one sent to the other players.
        private void Reorder(Control container, List<NSelectedHandCardHolder> holders)
        {
            try
            {
                int first = holders.Where(GodotObject.IsInstanceValid).Min(holder => holder.GetIndex());
                for (int i = 0; i < holders.Count; i++)
                    if (GodotObject.IsInstanceValid(holders[i])) container.MoveChild(holders[i], first + i);
                var order = holders.Select(holder => holder.CardNode?.Model).ToList();
                var selected = Hand._selectedCards;
                var sorted = selected.OrderBy(card => order.IndexOf(card) is var index && index < 0 ? int.MaxValue : index).ToList();
                selected.Clear();
                selected.AddRange(sorted);
                Hand._selectedHandCardContainer.RefreshHolderPositions();
            }
            catch (Exception error)
            {
                MainFile.Logger.Warn($"Could not reorder the selected cards: {error.Message}");
            }
        }
    }
}
