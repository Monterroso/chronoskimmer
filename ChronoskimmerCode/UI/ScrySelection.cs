using Godot;
using Chronoskimmer.ChronoskimmerCode.Cards;
using HarmonyLib;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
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
    private static PackedScene? _gridScene;
    internal static async Task<List<int>> Show(CardPile pile, IReadOnlyList<CardModel> current,
        IReadOnlyList<CardModel> unknown, bool highlightEdges)
    {
        if (NOverlayStack.Instance is not { } overlays || current.Count == 0) return [];
        NPlayerHand.Instance?.CancelAllCardPlay();
        var prompt = new LocString("static_hover_tips", "CHRONOSKIMMER-SCRY.prompt");
        var upper = NCombatPileCardSelectScreen.Create(pile,
            new CardSelectorPrefs(prompt, 0, current.Count) { RequireManualConfirmation = true }, current.Contains);
        upper.SetMeta("chronoskimmer_scry", true);
        upper.GetNode<NCardGrid>("%CardGrid").SetMeta("chronoskimmer_scry_grid", true);
        overlays.Push(upper);
        var interaction = new ScryControls { Grid = upper.GetNode<NCardGrid>("%CardGrid"),
            Order = current.ToList(), HighlightEdges = highlightEdges };
        upper.AddChild(interaction);
        if (unknown.Count > 0)
        {
            _gridScene ??= GD.Load<PackedScene>("res://scenes/cards/card_grid.tscn");
            var lowerGrid = _gridScene.Instantiate<NCardGrid>();
            upper.AddChild(lowerGrid);
            upper.MoveChild(lowerGrid, interaction.Grid.GetIndex() + 1);
            lowerGrid.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            lowerGrid.SetAnchorAndOffset(Side.Left, interaction.Grid.AnchorLeft, interaction.Grid.OffsetLeft);
            lowerGrid.SetAnchorAndOffset(Side.Right, interaction.Grid.AnchorRight, interaction.Grid.OffsetRight);
            lowerGrid.SetCards(unknown, PileType.Draw, [SortingOrders.Ascending]);
            lowerGrid.HolderAltPressed += holder =>
            {
                if (NControllerManager.Instance?.IsUsingDirectionalNavigation == true || holder.CardModel is not { } card) return;
                var cards = lowerGrid.SortedCards.ToList();
                int index = cards.IndexOf(card);
                if (index >= 0) NGame.Instance?.GetInspectCardScreen().Open(cards, index, lowerGrid.IsShowingUpgrades);
            };
            ScryLayout.PositionSeam(interaction.Grid, lowerGrid, current.Count);
            ScryLayout.ClipAtSeam(interaction.Grid, upper: true);
            ScryLayout.ClipAtSeam(lowerGrid, upper: false);
            interaction.LowerGrid = lowerGrid;
            upper.GetNode<NPeekButton>("%PeekButton").AddTargets(lowerGrid);
        }

        ScryLayout.InsetScrollbar(interaction.Grid);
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
        finally
        {
            if (GodotObject.IsInstanceValid(interaction.Grid)) interaction.ClearDecorations();
        }
    }

    [HarmonyPatch(typeof(NCombatPileCardSelectScreen), "OnCardClicked")]
    private static class KeepOnATimer
    {
        private static bool Prefix(NCombatPileCardSelectScreen __instance, CardModel card)
            => card is not OnATimer || !__instance.HasMeta("chronoskimmer_scry");
    }

    [HarmonyPatch(typeof(NCardGrid), nameof(NCardGrid.SetCards))]
    private static class KeepDeckOrder
    {
        private static void Prefix(NCardGrid __instance, ref List<SortingOrders> sortingPriority)
        {
            if (__instance.HasMeta("chronoskimmer_scry_grid")) sortingPriority = [SortingOrders.Ascending];
        }
    }

    private sealed partial class ScryControls : Node
    {
        private static readonly Action<NCombatPileCardSelectScreen, CardModel> SelectCard =
            AccessTools.MethodDelegate<Action<NCombatPileCardSelectScreen, CardModel>>(
                AccessTools.Method(typeof(NCombatPileCardSelectScreen), "OnCardClicked"));
        private ulong _dragStarted;
        private bool _crossedSlot;
        private static readonly AccessTools.FieldRef<NCardGrid, List<CardModel>> Selected =
            AccessTools.FieldRefAccess<NCardGrid, List<CardModel>>("_highlightedCards");
        private static readonly Texture2D TopBadge = GD.Load<Texture2D>("res://Chronoskimmer/images/scry/top.png");
        private static readonly Texture2D BottomBadge = GD.Load<Texture2D>("res://Chronoskimmer/images/scry/bottom.png");
        private CardModel? _pressed;
        private Vector2 _pressPosition;
        private Vector2 _grabOffset;
        private NGridCardHolder? _dragged;
        private (int Index, NGridCardHolder Holder, Vector2 Position)[] _slots = [];
        private int _from;
        private int _to;

        private readonly HashSet<NCard> _decorated = [];
        private readonly ScrySeamFade _upperFade = new(upper: true);
        private readonly ScrySeamFade _lowerFade = new(upper: false);

        public override void _ExitTree()
        {
            ClearDecorations();
        }

        internal NCardGrid Grid { get; init; } = null!;
        internal NCardGrid? LowerGrid { get; set; }
        internal List<CardModel> Order { get; init; } = [];
        internal bool HighlightEdges { get; init; }

        internal void ResetGrid()
        {
            ClearDecorations();
            Grid.SetCards(Order, PileType.Draw, [SortingOrders.Ascending]);
        }

        internal void ClearDecorations()
        {
            _upperFade.Clear();
            _lowerFade.Clear();
            foreach (var card in _decorated)
            {
                if (!GodotObject.IsInstanceValid(card)) continue;
                card.RotationDegrees = 0;
                if (card.GetNodeOrNull<TextureRect>("ChronoskimmerEdge") is { } badge) badge.Hide();
            }
            _decorated.Clear();
        }

        private void RefreshHighlights()
        {
            var selected = Selected(Grid);
            foreach (var holder in Grid.CurrentlyDisplayedCardHolders)
            {
                if (holder.CardModel is not { } card || holder.CardNode is not { } visual) continue;
                var texture = HighlightEdges ? card == Order[0] ? TopBadge : card == Order[^1] ? BottomBadge : null : null;
                bool rotate = selected.Contains(card);
                if (!rotate && texture is null && !_decorated.Contains(visual)) continue;
                if (rotate) visual.PivotOffset = visual.Size / 2;
                float rotation = rotate ? 5 : 0;
                if (visual.RotationDegrees != rotation) visual.RotationDegrees = rotation;
                var badge = visual.GetNodeOrNull<TextureRect>("ChronoskimmerEdge");
                if (badge is null && texture is not null)
                {
                    badge = new TextureRect
                    {
                        Name = "ChronoskimmerEdge", MouseFilter = Control.MouseFilterEnum.Ignore,
                        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                        StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, ZIndex = 3
                    };
                    visual.AddChild(badge);
                    badge.SetAnchorAndOffset(Side.Left, 1, -68);
                    badge.SetAnchorAndOffset(Side.Right, 1, -4);
                    badge.SetAnchorAndOffset(Side.Top, 0, 4);
                    badge.SetAnchorAndOffset(Side.Bottom, 0, 68);
                }
                if (badge is not null)
                {
                    if (badge.Texture != texture) badge.Texture = texture;
                    if (badge.Visible != (texture is not null)) badge.Visible = texture is not null;
                }
                if (rotate || texture is not null) _decorated.Add(visual);
                else _decorated.Remove(visual);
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
                    if (_dragged is { } dragged) UpdateSlot(dragged, pointer);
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
            _dragStarted = Time.GetTicksMsec();
            _crossedSlot = false;
            holder.Hitbox.SetEnabled(false);
            holder.ZIndex = 100;
        }

        public override void _Process(double delta)
        {
            if (!Grid.IsVisibleInTree()) return;
            RefreshHighlights();
            if (LowerGrid is { } lower)
            {
                ScryLayout.PositionSeam(Grid, lower, Order.Count);
                _upperFade.Refresh(Grid);
                _lowerFade.Refresh(lower);
            }

            if (_dragged is not { } dragged || !GodotObject.IsInstanceValid(dragged)) return;
            var pointer = Grid.GetGlobalMousePosition();
            dragged.GlobalPosition = pointer + _grabOffset;
            UpdateSlot(dragged, pointer);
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

        private void UpdateSlot(NGridCardHolder dragged, Vector2 pointer)
        {
            var gridSpace = dragged.GetParent<Control>().GetGlobalTransformWithCanvas().AffineInverse() * pointer;
            _to = _slots.MinBy(slot => slot.Position.DistanceSquaredTo(gridSpace)).Index;
            _crossedSlot |= _to != _from;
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
            if (!commit) return;
            var card = Order[_from];
            if (_to == _from)
            {
                if (!_crossedSlot && Time.GetTicksMsec() - _dragStarted <= 200 && GetParent() is NCombatPileCardSelectScreen screen)
                    SelectCard(screen, card);
                return;
            }
            Order.RemoveAt(_from);
            Order.Insert(_to, card);
            ResetGrid();
        }
    }
}
