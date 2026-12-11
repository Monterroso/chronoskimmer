using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Screens.CardLibrary;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.addons.mega_text;

namespace Chronoskimmer.ChronoskimmerCode.UI;

internal static partial class ScrySelection
{
    private static readonly AccessTools.FieldRef<NCardGrid, List<CardModel>> HighlightedCards =
        AccessTools.FieldRefAccess<NCardGrid, List<CardModel>>("_highlightedCards");

    internal static async Task<List<int>> Show(IReadOnlyList<CardModel> current, IReadOnlyList<CardModel> known,
        IReadOnlyList<CardModel> unknown)
    {
        if (NOverlayStack.Instance is not { } overlays || current.Count == 0) return [];
        var prefs = new CardSelectorPrefs(Text("prompt"), 0, current.Count) { RequireManualConfirmation = true };
        var order = current.Reverse().ToList();
        var screen = NSimpleCardSelectScreen.Create(order, prefs);
        overlays.Push(screen);

        var layout = new DeckSections { Screen = screen, Order = order, Known = known, Unknown = unknown };
        screen.AddChild(layout);
        try
        {
            var discarded = (await screen.CardsSelected()).ToHashSet();
            return order.AsEnumerable().Reverse().Select(card =>
                IndexOf(current, card) * 2 + (discarded.Contains(card) ? 1 : 0)).ToList();
        }
        catch (OperationCanceledException)
        {
            return [];
        }
    }

    private static int IndexOf(IReadOnlyList<CardModel> cards, CardModel card)
    {
        for (int i = 0; i < cards.Count; i++)
            if (cards[i] == card) return i;
        return -1;
    }

    private static LocString Text(string key) => new("static_hover_tips", $"CHRONOSKIMMER-SCRY.{key}");

    private sealed partial class DeckSections : Control
    {
        private readonly List<(NCardGrid Grid, IReadOnlyList<CardModel> Cards)> _sections = [];
        private readonly HashSet<ulong> _wiredHolders = [];
        private NCardGrid _scry = null!;
        private ScrollContainer _scroll = null!;
        private VBoxContainer _sectionsContainer = null!;
        private NGridCardHolder? _pressed;
        private Vector2 _pressPosition;
        private Vector2 _grabOffset;
        private Vector2[] _slots = [];
        private NGridCardHolder[] _holders = [];
        private int _from = -1;
        private int _destination = -1;
        private bool _dragging;

        internal NSimpleCardSelectScreen Screen { get; init; } = null!;
        internal List<CardModel> Order { get; init; } = [];
        internal IReadOnlyList<CardModel> Known { get; init; } = [];
        internal IReadOnlyList<CardModel> Unknown { get; init; } = [];

        public override void _Ready()
        {
            SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            MouseFilter = MouseFilterEnum.Ignore;
            _scry = Screen.GetNode<NCardGrid>("%CardGrid");
            _scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
            AddChild(_scroll);
            _scroll.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            _scroll.OffsetLeft = 170;
            _scroll.OffsetRight = -170;
            _scroll.OffsetTop = 78;
            _scroll.OffsetBottom = -150;
            _sectionsContainer = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            _scroll.AddChild(_sectionsContainer);

            var deck = PreloadManager.Cache.GetScene(SceneHelper.GetScenePath("screens/deck_view_screen")).Instantiate<Control>();
            var nativeHeading = deck.GetNode<Control>("%SortingBg");
            var gridScene = PreloadManager.Cache.GetScene(SceneHelper.GetScenePath("cards/card_grid"));
            AddSection(_scry, "order", Order, nativeHeading);
            if (Known.Count > 0) AddSection(gridScene.Instantiate<NCardGrid>(), "known", Known, nativeHeading);
            AddSection(gridScene.Instantiate<NCardGrid>(), "unknown", Unknown, nativeHeading);
            deck.Free();
            Screen.GetNode<NPeekButton>("%PeekButton").AddTargets(this);
            _sectionsContainer.Resized += ResizeSections;
            Callable.From(ResizeSections).CallDeferred();
        }

        private void AddSection(NCardGrid grid, string title, IReadOnlyList<CardModel> cards, Control nativeHeading)
        {
            var heading = (Control)nativeHeading.Duplicate();
            _sectionsContainer.AddChild(heading);
            heading.CustomMinimumSize = new Vector2(0, 45);
            heading.Material = Order[0].Owner.Character.CardPool.FrameMaterial;
            heading.MouseFilter = MouseFilterEnum.Ignore;
            var label = new MegaLabel { HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center, MouseFilter = MouseFilterEnum.Ignore };
            heading.AddChild(label);
            label.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            label.SetTextAutoSize(Text(title).GetFormattedText());

            if (grid == _scry) grid.Reparent(_sectionsContainer, false);
            else _sectionsContainer.AddChild(grid);
            grid.YOffset = -72;
            grid.SetCanScroll(false);
            grid.MouseFilter = MouseFilterEnum.Pass;
            _sections.Add((grid, cards));
            if (grid != _scry)
            {
                grid.HolderPressed += Inspect;
                grid.HolderAltPressed += Inspect;
            }

            void Inspect(NCardHolder holder)
            {
                if (holder.CardModel is not { } card || NGame.Instance is not { } game) return;
                int index = IndexOf(grid.SortedCards, card);
                if (index >= 0) game.GetInspectCardScreen().Open(grid.SortedCards.ToList(), index, grid.IsShowingUpgrades);
            }
        }

        private float _laidOutWidth;
        private void ResizeSections()
        {
            float width = _sectionsContainer.Size.X;
            if (width < NCard.defaultSize.X || Mathf.IsEqualApprox(width, _laidOutWidth)) return;
            _laidOutWidth = width;
            FinishDrag(commit: false);
            var cardSize = NCard.defaultSize * NCardHolder.smallScale;
            int columns = Math.Max(1, (int)((width + 40) / (cardSize.X + 40)));
            foreach (var (grid, cards) in _sections)
            {
                int rows = (cards.Count + columns - 1) / columns;
                grid.CustomMinimumSize = new Vector2(0, rows * (cardSize.Y + 40));
                grid.Size = new Vector2(width, grid.CustomMinimumSize.Y);
                SetCards(grid, cards);
            }
        }

        private static void SetCards(NCardGrid grid, IReadOnlyList<CardModel> cards)
            => grid.SetCards(cards, PileType.Draw, [SortingOrders.Ascending]);

        public override void _Process(double delta)
        {
            if (!IsVisibleInTree()) return;
            foreach (var holder in _scry.CurrentlyDisplayedCardHolders)
            {
                if (!_wiredHolders.Add(holder.GetInstanceId())) continue;
                if (HighlightedCards(_scry).Contains(holder.CardModel)) holder.CardNode?.CardHighlight.AnimShow();
                holder.Hitbox.MousePressed += input =>
                {
                    if (input is not InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true }) return;
                    _pressed = holder;
                    _pressPosition = GetGlobalMousePosition();
                    _grabOffset = holder.GlobalPosition - _pressPosition;
                };
            }

            if (!_dragging || _pressed is not { } dragged || !GodotObject.IsInstanceValid(dragged)) return;
            var pointer = GetGlobalMousePosition();
            dragged.GlobalPosition = pointer + _grabOffset;
            var gridSpace = _holders[0].GetParent<Control>().GetGlobalTransformWithCanvas().AffineInverse() * pointer;
            _destination = Enumerable.Range(0, _slots.Length).MinBy(i => _slots[i].DistanceSquaredTo(gridSpace));
            for (int i = 0; i < _holders.Length; i++)
            {
                if (i == _from) continue;
                int slot = i > _from && i <= _destination ? i - 1 : i < _from && i >= _destination ? i + 1 : i;
                _holders[i].Position = _holders[i].Position.Lerp(_slots[slot], Math.Min(1, (float)delta * 20));
            }
        }

        public override void _Input(InputEvent input)
        {
            if (_pressed is not { } holder || !GodotObject.IsInstanceValid(holder) || !IsVisibleInTree()) return;
            if (!_dragging && input is InputEventMouseMotion && _pressPosition.DistanceSquaredTo(GetGlobalMousePosition()) >= 100)
            {
                _holders = Order.Select(card => _scry.GetCardHolder(card)).OfType<NGridCardHolder>().ToArray();
                _from = Array.IndexOf(_holders, holder);
                if (_from < 0 || _holders.Length != Order.Count) return;
                _slots = _holders.Select(card => card.Position).ToArray();
                _destination = _from;
                _dragging = true;
                holder.Hitbox.SetEnabled(false);
                holder.ZIndex = 100;
                GetViewport().SetInputAsHandled();
            }
            else if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false })
            {
                bool handled = _dragging;
                FinishDrag(_scroll.GetGlobalRect().HasPoint(GetGlobalMousePosition()));
                if (handled) GetViewport().SetInputAsHandled();
            }
        }

        private void FinishDrag(bool commit)
        {
            _pressed = null;
            if (!_dragging) return;
            _dragging = false;

            for (int i = 0; i < _holders.Length; i++)
                if (GodotObject.IsInstanceValid(_holders[i])) _holders[i].Position = _slots[i];
            if (GodotObject.IsInstanceValid(_holders[_from]))
            {
                _holders[_from].ZIndex = 0;
                _holders[_from].Hitbox.SetEnabled(true);
            }

            if (!commit || _destination == _from) return;
            var moved = Order[_from];
            Order.RemoveAt(_from);
            Order.Insert(_destination, moved);
            SetCards(_scry, Order);
        }
    }
}
