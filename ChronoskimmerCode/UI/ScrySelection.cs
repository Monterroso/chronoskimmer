using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.Capstones;
using MegaCrit.Sts2.Core.Nodes.Screens.CardLibrary;
using MegaCrit.Sts2.addons.mega_text;

namespace Chronoskimmer.ChronoskimmerCode.UI;

internal static partial class ScrySelection
{
    internal static async Task<List<int>> Show(CardPile pile, IReadOnlyList<CardModel> current, IReadOnlyList<CardModel> unknown)
    {
        if (NCapstoneContainer.Instance is null || current.Count == 0) return [];
        NPlayerHand.Instance?.CancelAllCardPlay();
        var screen = NCardPileScreen.ShowScreen(pile, []);
        var selection = new ScryControls { Screen = screen, Current = current, Unknown = unknown };
        screen.AddChild(selection);
        return await selection.Result;
    }

    private sealed partial class ScryControls : Control
    {
        private readonly TaskCompletionSource<List<int>> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly HashSet<CardModel> _discard = [];
        private readonly HashSet<ulong> _restoredHighlights = [];
        private readonly List<(NCardGrid Grid, IReadOnlyList<CardModel> Cards)> _grids = [];
        private NCardGrid _scry = null!;
        private ScrollContainer _scroll = null!;
        private VBoxContainer _content = null!;
        private List<CardModel> _order = [];
        private float _laidOutWidth;
        private CardModel? _pressed;
        private Vector2 _pressPosition;
        private Vector2 _grabOffset;
        private NGridCardHolder? _dragged;
        private (int Index, NGridCardHolder Holder, Vector2 Position)[] _slots = [];
        private int _from;
        private int _to;

        internal NCardPileScreen Screen { get; init; } = null!;
        internal IReadOnlyList<CardModel> Current { get; init; } = [];
        internal IReadOnlyList<CardModel> Unknown { get; init; } = [];
        internal Task<List<int>> Result => _completion.Task;

        public override void _Ready()
        {
            MouseFilter = MouseFilterEnum.Ignore;
            SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            var prompt = Screen.GetNode<MegaRichTextLabel>("%BottomLabel");
            prompt.SetTextAutoSize("[center]" + new LocString("static_hover_tips", "CHRONOSKIMMER-SCRY.prompt").GetFormattedText() + "[/center]");
            _scry = Screen.GetNode<NCardGrid>("CardGrid");
            _order = Current.Reverse().ToList();
            _scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
            AddChild(_scroll);
            _scroll.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            _scroll.OffsetTop = _scry.OffsetTop;
            _scroll.OffsetLeft = _scry.OffsetLeft;
            _scroll.OffsetRight = _scry.OffsetRight;
            _scroll.OffsetBottom = -145;
            _content = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            _scroll.AddChild(_content);
            AddSection(_scry, _order);
            _scry.HolderPressed += ToggleDiscard;

            if (Unknown.Count > 0)
            {
                _content.AddChild(new HSeparator { CustomMinimumSize = new Vector2(0, 22) });
                var nativeGrid = PreloadManager.Cache.GetScene(SceneHelper.GetScenePath("cards/card_grid")).Instantiate<NCardGrid>();
                AddSection(nativeGrid, Unknown);
                nativeGrid.HolderPressed += holder => Inspect(nativeGrid, holder);
                nativeGrid.HolderAltPressed += holder => Inspect(nativeGrid, holder);
            }

            var confirm = PreloadManager.Cache.GetScene(SceneHelper.GetScenePath("ui/confirm_button")).Instantiate<NConfirmButton>();
            AddChild(confirm);
            confirm.SetAnchorsPreset(LayoutPreset.BottomRight);
            confirm.Position = Size - new Vector2(190, 100);
            confirm.Released += _ => Confirm();
            confirm.Enable();
            Resized += () => confirm.Position = Size - new Vector2(190, 100);
            VisibilityChanged += () => { if (!IsVisibleInTree()) FinishDrag(commit: false); };
            _content.Resized += ResizeSections;
            Callable.From(ResizeSections).CallDeferred();
        }

        private void AddSection(NCardGrid grid, IReadOnlyList<CardModel> cards)
        {
            if (grid.IsInsideTree()) grid.Reparent(_content, false);
            else _content.AddChild(grid);
            grid.SetAnchorsAndOffsetsPreset(LayoutPreset.TopLeft);
            grid.SetCanScroll(false);
            grid.MouseFilter = MouseFilterEnum.Pass;
            grid.YOffset = -72;
            _grids.Add((grid, cards));
        }

        private void ResizeSections()
        {
            if (!IsInsideTree() || _content.Size.X < NCard.defaultSize.X ||
                Mathf.IsEqualApprox(_laidOutWidth, _content.Size.X))
                return;

            _laidOutWidth = _content.Size.X;
            FinishDrag(commit: false);
            var cardSize = NCard.defaultSize * NCardHolder.smallScale;
            int columns = Math.Max(1, (int)((_laidOutWidth + 40) / (cardSize.X + 40)));
            foreach (var (grid, cards) in _grids)
            {
                int rows = (cards.Count + columns - 1) / columns;
                grid.CustomMinimumSize = new Vector2(0, rows * (cardSize.Y + 40));
                grid.Size = new Vector2(_laidOutWidth, grid.CustomMinimumSize.Y);
                grid.SetCards(cards, PileType.Draw, [SortingOrders.Ascending]);
                if (grid == _scry) _restoredHighlights.Clear();
            }
        }

        private void ToggleDiscard(NCardHolder holder)
        {
            if (holder.CardModel is not { } card || !_order.Contains(card) || _dragged is not null) return;
            if (_discard.Remove(card)) _scry.UnhighlightCard(card);
            else
            {
                _discard.Add(card);
                _scry.HighlightCard(card);
            }
        }

        private static void Inspect(NCardGrid grid, NCardHolder holder)
        {
            if (NGame.Instance is not { } game) return;
            var cards = grid.SortedCards.ToList();
            int index = cards.IndexOf(holder.CardModel!);
            if (index >= 0) game.GetInspectCardScreen().Open(cards, index, grid.IsShowingUpgrades);
        }

        public override void _Input(InputEvent input)
        {
            if (!IsVisibleInTree()) return;
            var pointer = GetGlobalMousePosition();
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
                    FinishDrag(_scroll.GetGlobalRect().HasPoint(pointer) && _scry.GetGlobalRect().HasPoint(pointer));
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
            while (hovered is not null && hovered != _scry)
            {
                if (hovered is NGridCardHolder holder && holder.CardModel is { } card && _order.Contains(card)
                    && _scry.IsAncestorOf(holder))
                    return holder;
                hovered = hovered.GetParent();
            }
            return null;
        }

        private void BeginDrag()
        {
            if (_pressed is not { } pressed || _scry.GetCardHolder(pressed) is not { } holder) return;
            _from = _order.IndexOf(pressed);
            _to = _from;
            _slots = _order.Select((card, index) => (index, holder: _scry.GetCardHolder(card)))
                .Where(pair => pair.holder is not null)
                .Select(pair => (pair.index, pair.holder!, pair.holder!.Position)).ToArray();
            _dragged = holder;
            holder.Hitbox.SetEnabled(false);
            holder.ZIndex = 100;
        }

        public override void _Process(double delta)
        {
            foreach (var holder in _scry.CurrentlyDisplayedCardHolders)
                if (holder.CardModel is { } card && _discard.Contains(card) && _restoredHighlights.Add(holder.GetInstanceId()))
                    holder.CardNode?.CardHighlight.AnimShow();

            if (_dragged is not { } dragged || !GodotObject.IsInstanceValid(dragged)) return;
            var pointer = GetGlobalMousePosition();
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
            var card = _order[_from];
            _order.RemoveAt(_from);
            _order.Insert(_to, card);
            _scry.SetCards(_order, PileType.Draw, [SortingOrders.Ascending]);
            _restoredHighlights.Clear();
        }

        private void Confirm()
        {
            var indexes = Current.Select((card, index) => (card, index)).ToDictionary(pair => pair.card, pair => pair.index);
            _completion.TrySetResult(_order.AsEnumerable().Reverse()
                .Select(card => 2 * indexes[card] + (_discard.Contains(card) ? 1 : 0)).ToList());
            if (NCapstoneContainer.Instance?.CurrentCapstoneScreen == Screen)
                NCapstoneContainer.Instance.Close();
        }

        public override void _ExitTree() => _completion.TrySetResult([]);
    }

    // A pile notification must not replace the Scried list with the full draw pile while this capstone is open.
    [HarmonyPatch(typeof(NCardPileScreen), "OnPileContentsChanged")]
    private static class KeepScrySections
    {
        private static bool Prefix(NCardPileScreen __instance)
            => !__instance.GetChildren().OfType<ScryControls>().Any();
    }
}
