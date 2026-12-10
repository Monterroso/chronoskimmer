using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.UI;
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

    public static async Task<List<int>> Show(IReadOnlyList<CardModel> current, IReadOnlyList<CardModel> known,
        IReadOnlyList<CardModel> unknown)
    {
        if (NOverlayStack.Instance is not { } overlays || current.Count == 0) return [];
        var prefs = new CardSelectorPrefs(Text("prompt"), 0, current.Count) { RequireManualConfirmation = true };
        var screen = NSimpleCardSelectScreen.Create(current, prefs);
        var order = current.Reverse().ToList();
        overlays.Push(screen);
        AddSections(screen, order, known, unknown);

        try
        {
            var discarded = (await screen.CardsSelected()).ToHashSet();
            var originalPositions = current.Select((card, index) => (card, index)).ToDictionary(p => p.card, p => p.index);
            return order.AsEnumerable().Reverse().Select(card => originalPositions[card] * 2 + (discarded.Contains(card) ? 1 : 0)).ToList();
        }
        catch (OperationCanceledException)
        {
            return [];
        }
    }

    private static LocString Text(string key) => new("static_hover_tips", $"CHRONOSKIMMER-SCRY.{key}");

    private static void AddSections(NSimpleCardSelectScreen screen, List<CardModel> order,
        IReadOnlyList<CardModel> known, IReadOnlyList<CardModel> unknown)
    {
        var deckView = PreloadManager.Cache.GetScene(SceneHelper.GetScenePath("screens/deck_view_screen")).Instantiate<Control>();
        var bar = deckView.GetNode<Control>("%SortingBg");
        var gridScene = PreloadManager.Cache.GetScene(SceneHelper.GetScenePath("cards/card_grid"));
        var scry = screen.GetNode<NCardGrid>("%CardGrid");
        var peek = screen.GetNode<NPeekButton>("%PeekButton");
        int rows = known.Count > 0 ? 3 : 2;
        Configure(scry, "order", 0, order);
        if (known.Count > 0) Configure(gridScene.Instantiate<NCardGrid>(), "known", 1, known);
        Configure(gridScene.Instantiate<NCardGrid>(), "unknown", rows - 1, unknown);
        deckView.Free();
        screen.AddChild(new DragCards { Grid = scry, Order = order });

        void Configure(NCardGrid grid, string title, int row, IReadOnlyList<CardModel> cards)
        {
            const float reservedTop = 38;
            const float reservedBottom = 138;
            const float headingHeight = 33;
            float topAnchor = (float)row / rows, bottomAnchor = (float)(row + 1) / rows;
            float top = Mathf.Lerp(reservedTop, -reservedBottom, topAnchor);
            float bottom = Mathf.Lerp(reservedTop, -reservedBottom, bottomAnchor);

            var slot = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
            screen.AddChild(slot);
            slot.SetAnchorAndOffset(Side.Left, 0, 48);
            slot.SetAnchorAndOffset(Side.Right, 1, -48);
            slot.SetAnchorAndOffset(Side.Top, topAnchor, top + headingHeight);
            slot.SetAnchorAndOffset(Side.Bottom, bottomAnchor, bottom);
            if (grid != scry) screen.AddChild(grid);
            const float gridScale = 0.71f;
            grid.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopLeft);
            grid.YOffset = -76;
            grid.ClipContents = true;
            grid.Scale = Vector2.One * gridScale;
            slot.Resized += FitGrid;
            FitGrid();
            Callable.From(() => { if (grid.IsInsideTree()) SetCards(grid, cards); }).CallDeferred();

            var heading = (Control)bar.Duplicate();
            screen.AddChild(heading);
            heading.SetAnchorAndOffset(Side.Left, 0, 48);
            heading.SetAnchorAndOffset(Side.Right, 1, -48);
            heading.SetAnchorAndOffset(Side.Top, topAnchor, top);
            heading.SetAnchorAndOffset(Side.Bottom, topAnchor, top + headingHeight);
            heading.Material = order[0].Owner.Character.CardPool.FrameMaterial;
            heading.MouseFilter = Control.MouseFilterEnum.Ignore;
            var label = new MegaLabel { HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
            heading.AddChild(label);
            label.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            label.SetTextAutoSize(Text(title).GetFormattedText());
            if (grid != scry)
            {
                grid.HolderPressed += Inspect;
                grid.HolderAltPressed += Inspect;
            }
            peek.AddTargets(heading);
            if (grid != scry) peek.AddTargets(grid);

            void FitGrid()
            {
                grid.Position = slot.Position;
                grid.Size = slot.Size / gridScale;
            }

            void Inspect(NCardHolder holder)
            {
                if (holder.CardModel is not { } card || NGame.Instance is not { } game) return;
                var sorted = grid.SortedCards.ToList();
                int index = sorted.IndexOf(card);
                if (index >= 0) game.GetInspectCardScreen().Open(sorted, index, grid.IsShowingUpgrades);
            }
        }
    }

    private static void SetCards(NCardGrid grid, IReadOnlyList<CardModel> cards)
        => grid.SetCards(cards, PileType.Draw, [SortingOrders.Ascending]);

    private sealed partial class DragCards : Node
    {
        private readonly HashSet<ulong> _holders = [];
        internal NCardGrid Grid { get; init; } = null!;
        internal List<CardModel> Order { get; init; } = [];

        public override void _Process(double delta)
        {
            if (!Grid.IsVisibleInTree()) return;
            foreach (var holder in Grid.CurrentlyDisplayedCardHolders)
            {
                if (!_holders.Add(holder.GetInstanceId())) continue;
                if (HighlightedCards(Grid).Contains(holder.CardModel)) holder.CardNode?.CardHighlight.AnimShow();
                holder.Hitbox.SetDragForwarding(
                    Callable.From<Vector2, Variant>(_ => Begin(holder)),
                    Callable.From<Vector2, Variant, bool>((_, source) => CanDrop(holder, source)),
                    Callable.From<Vector2, Variant>((_, source) => Drop(holder, source)));
            }
        }

        private Variant Begin(NGridCardHolder holder)
        {
            if (holder.CardModel is not { } card || CombatCardPreview.Create(card) is not { } visual) return default;
            var ghost = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
            ghost.AddChild(visual);
            visual.Scale = holder.Scale;
            visual.Ready += () => visual.UpdateVisuals(PileType.Draw, CardPreviewMode.Normal);
            holder.Hitbox.SetDragPreview(ghost);
            return Order.IndexOf(card);
        }

        private bool CanDrop(NGridCardHolder holder, Variant source)
            => source.VariantType == Variant.Type.Int && source.AsInt32() >= 0
                && source.AsInt32() < Order.Count && Order[source.AsInt32()] != holder.CardModel;

        private void Drop(NGridCardHolder holder, Variant source)
        {
            if (holder.CardModel is not { } target || !CanDrop(holder, source)) return;
            int from = source.AsInt32();
            int to = Order.IndexOf(target);
            if (to < 0) return;
            var card = Order[from];
            Order.RemoveAt(from);
            Order.Insert(to, card);
            SetCards(Grid, Order);
            Grid.SetScrollPosition(0);
        }
    }
}
