using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Screens.CardLibrary;

namespace Chronoskimmer.ChronoskimmerCode.UI;

internal static partial class ScrySelection
{
    internal static async Task<List<int>> Show(CardPile pile, IReadOnlyList<CardModel> current,
        IReadOnlyList<CardModel> unknown, bool highlightEdges)
    {
        if (NOverlayStack.Instance is not { } overlays || current.Count == 0) return [];
        NPlayerHand.Instance?.CancelAllCardPlay();
        var prompt = new LocString("static_hover_tips", "CHRONOSKIMMER-SCRY.prompt");
        var upper = NCombatPileCardSelectScreen.Create(pile,
            new CardSelectorPrefs(prompt, 0, current.Count) { RequireManualConfirmation = true }, current.Contains);
        overlays.Push(upper);
        var interaction = new ScryControls { Grid = upper.GetNode<NCardGrid>("%CardGrid"),
            Order = current.ToList(), HighlightEdges = highlightEdges };
        upper.AddChild(interaction);
        interaction.ResetGrid();
        if (unknown.Count > 0)
        {
            var lower = NCombatPileCardSelectScreen.Create(pile,
                new CardSelectorPrefs(prompt, 0, 0) { RequireManualConfirmation = true }, unknown.Contains);
            upper.AddChild(lower);
            lower.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            lower.MouseFilter = Control.MouseFilterEnum.Ignore;
            upper.MoveChild(lower, interaction.Grid.GetIndex() + 1);
            var lowerGrid = lower.GetNode<NCardGrid>("%CardGrid");
            foreach (var child in lower.GetChildren().OfType<Control>())
                if (child != lowerGrid && !child.IsAncestorOf(lowerGrid)) child.Hide();
            lowerGrid.SetAnchorAndOffset(Side.Top, 0.50f, 0);
            lowerGrid.SetAnchorAndOffset(Side.Bottom, 1, 0);
            interaction.Grid.SetAnchorAndOffset(Side.Bottom, 0.50f, 0);
            ScryLayout.FadeAtSeam(interaction.Grid, upper: true);
            ScryLayout.FadeAtSeam(lowerGrid, upper: false);
            interaction.ResetGrid();
            lowerGrid.SetCards(unknown, PileType.Draw, [SortingOrders.Ascending]);
            upper.GetNode<NPeekButton>("%PeekButton").AddTargets(lower);
        }

        ScryLayout.MoveScrollbarLeft(interaction.Grid);
        var confirm = upper.GetNode<Control>("%Confirm");
        var peek = upper.GetNode<NPeekButton>("%PeekButton");
        confirm.ZIndex = 120;
        peek.ZIndex = 120;
        upper.MoveChild(peek, -1);
        upper.MoveChild(confirm, -1);

        try
        {
            var discarded = (await upper.CardsSelected()).ToHashSet();
            var indices = current.Select((card, index) => (card, index)).ToDictionary(pair => pair.card, pair => pair.index);
            return interaction.Order.Select(card => indices[card] * 2 + (discarded.Contains(card) ? 1 : 0)).ToList();
        }
        catch (OperationCanceledException) { return []; }
    }

    private sealed partial class ScryControls : Node
    {
        private static readonly AccessTools.FieldRef<NCardGrid, List<CardModel>> Selected =
            AccessTools.FieldRefAccess<NCardGrid, List<CardModel>>("_highlightedCards");
        private readonly Dictionary<NCardHighlight, Color> _edgeHighlights = [];
        private CardModel? _pressed;
        private Vector2 _pressPosition;
        private Vector2 _grabOffset;
        private NGridCardHolder? _dragged;
        private (int Index, NGridCardHolder Holder, Vector2 Position)[] _slots = [];
        private int _from;
        private int _to;

        internal NCardGrid Grid { get; init; } = null!;
        internal List<CardModel> Order { get; init; } = [];
        internal bool HighlightEdges { get; init; }

        internal void ResetGrid() => Grid.SetCards(Order, PileType.Draw, [SortingOrders.Ascending]);

        private void RefreshHighlights()
        {
            foreach (var holder in Grid.CurrentlyDisplayedCardHolders)
            {
                if (holder.CardModel is not { } card || holder.CardNode?.CardHighlight is not { } glow) continue;
                Color? color = Selected(Grid).Contains(card) ? NCardHighlight.playableColor
                    : HighlightEdges && card == Order[0] ? Colors.Gold
                    : HighlightEdges && card == Order[^1] ? new Color("a0692e") : null;
                if (color is { } tint)
                {
                    if (!_edgeHighlights.TryGetValue(glow, out var previous) || previous != tint)
                    {
                        glow.AnimShow();
                        _edgeHighlights[glow] = tint;
                    }
                    glow.Modulate = new Color(tint.R, tint.G, tint.B, glow.Modulate.A);
                }
                else if (_edgeHighlights.Remove(glow)) glow.AnimHide();
            }
        }

        public override void _Input(InputEvent input)
        {
            if (!Grid.IsVisibleInTree()) { FinishDrag(commit: false); return; }
            var pointer = Grid.GetGlobalMousePosition();
            if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left } button)
            {
                if (button.Pressed)
                {
                    var holder = FindScriedHolder(GetViewport().GuiGetHoveredControl());
                    _pressed = holder?.CardModel;
                    _pressPosition = pointer;
                    _grabOffset = (holder?.GlobalPosition ?? pointer) - pointer;
                }
                else
                {
                    bool dragging = _dragged is not null;
                    FinishDrag(Grid.GetGlobalRect().HasPoint(pointer));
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

        private NGridCardHolder? FindScriedHolder(Node? hovered)
        {
            while (hovered is not null && hovered != Grid)
            {
                if (hovered is NGridCardHolder holder && holder.CardModel is { } card && Order.Contains(card)
                    && Grid.IsAncestorOf(holder))
                    return holder;
                hovered = hovered.GetParent();
            }
            return null;
        }

        private void BeginDrag()
        {
            if (_pressed is not { } pressed || Grid.GetCardHolder(pressed) is not { } holder) return;
            _from = Order.IndexOf(pressed);
            _to = _from;
            _slots = Order.Select((card, index) => (index, holder: Grid.GetCardHolder(card)))
                .Where(pair => pair.holder is not null)
                .Select(pair => (pair.index, pair.holder!, pair.holder!.Position)).ToArray();
            _dragged = holder;
            holder.Hitbox.SetEnabled(false);
            holder.ZIndex = 100;
        }

        public override void _Process(double delta)
        {
            if (!Grid.IsVisibleInTree()) return;
            RefreshHighlights();

            if (_dragged is not { } dragged || !GodotObject.IsInstanceValid(dragged)) return;
            var pointer = Grid.GetGlobalMousePosition();
            dragged.GlobalPosition = pointer + _grabOffset;
            var gridSpace = dragged.GetParent<Control>().GetGlobalTransformWithCanvas().AffineInverse() * pointer;
            _to = _slots.MinBy(slot => slot.Position.DistanceSquaredTo(gridSpace)).Index;
            foreach (var slot in _slots)
            {
                if (slot.Index == _from || !GodotObject.IsInstanceValid(slot.Holder)) continue;
                int destination = slot.Index > _from && slot.Index <= _to ? slot.Index - 1
                    : slot.Index < _from && slot.Index >= _to ? slot.Index + 1 : slot.Index;
                var target = _slots.FirstOrDefault(item => item.Index == destination);
                if (target.Holder is not null)
                    slot.Holder.Position = slot.Holder.Position.Lerp(target.Position, Math.Min(1, (float)delta * 20));
            }
        }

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
            if (!commit || _to == _from) return;
            var card = Order[_from];
            Order.RemoveAt(_from);
            Order.Insert(_to, card);
            _edgeHighlights.Clear();
            ResetGrid();
        }
    }
}
