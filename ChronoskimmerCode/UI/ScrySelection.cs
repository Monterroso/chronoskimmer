using Godot;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;

namespace Chronoskimmer.ChronoskimmerCode.UI;

internal static class ScrySelection
{
    public static async Task<List<int>> Show(IReadOnlyList<CardModel> current, IReadOnlyList<CardModel> known,
        IReadOnlyList<CardModel> unknown)
    {
        if (NOverlayStack.Instance is not { } overlays || current.Count == 0) return [];
        var prefs = new CardSelectorPrefs(new LocString("static_hover_tips", "CHRONOSKIMMER-SCRY.prompt"), 0, current.Count)
            { RequireManualConfirmation = true };
        var screen = NSimpleCardSelectScreen.Create(current, prefs);
        var order = Enumerable.Range(0, current.Count).ToList();
        overlays.Push(screen);
        AddSections(screen, current, known, unknown, order);
        try
        {
            var discarded = (await screen.CardsSelected()).ToHashSet();
            return order.Select(i => i * 2 + (discarded.Contains(current[i]) ? 1 : 0)).ToList();
        }
        catch (OperationCanceledException)
        {
            return [];
        }
    }

    private static void AddSections(NSimpleCardSelectScreen screen, IReadOnlyList<CardModel> current,
        IReadOnlyList<CardModel> known, IReadOnlyList<CardModel> unknown, List<int> order)
    {
        var deckScene = PreloadManager.Cache.GetScene(SceneHelper.GetScenePath("screens/deck_view_screen"));
        var deckView = deckScene.Instantiate<Control>();
        var bar = deckView.GetNodeOrNull<Control>("%SortingBg");
        var inspectScene = PreloadManager.Cache.GetScene(SceneHelper.GetScenePath("screens/inspect_relic_screen/inspect_relic_screen"));
        var inspectView = inspectScene.Instantiate<Control>();
        var previous = inspectView.GetNode<NGoldArrowButton>("LeftArrow");
        var next = inspectView.GetNode<NGoldArrowButton>("RightArrow");
        var footer = new VBoxContainer();
        screen.AddChild(footer);
        footer.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomWide);
        footer.OffsetLeft = 85;
        footer.OffsetRight = -85;
        footer.OffsetBottom = -118;
        int rows = Convert.ToInt32(known.Count > 0) + Convert.ToInt32(unknown.Count > 0);
        footer.OffsetTop = -188 - rows * 110;
        var grid = screen.GetNode<NCardGrid>("%CardGrid");
        grid.OffsetBottom -= 70 + rows * 110;

        var reorder = AddSection(footer, "Scry order", bar, current[0], height: 42);
        var controls = new HBoxContainer[current.Count];
        for (int i = 0; i < current.Count; i++)
        {
            int cardIndex = i;
            var group = new HBoxContainer();
            controls[i] = group;
            reorder.AddChild(group);
            AddArrow(group, previous, "Move toward the top", () => Move(cardIndex, -1));
            group.AddChild(new Label { Text = current[i].Title });
            AddArrow(group, next, "Move toward the bottom", () => Move(cardIndex, 1));
        }

        if (known.Count > 0) AddCards(AddSection(footer, "Known order", bar, current[0], height: 82), known);
        if (unknown.Count > 0) AddCards(AddSection(footer, "Order unknown", bar, current[0], height: 82), unknown);
        inspectView.Free();
        deckView.Free();
        screen.GetNode<NPeekButton>("%PeekButton").AddTargets(footer);

        void Move(int cardIndex, int direction)
        {
            int from = order.IndexOf(cardIndex), to = from + direction;
            if (to < 0 || to >= order.Count) return;
            (order[from], order[to]) = (order[to], order[from]);
            reorder.MoveChild(controls[cardIndex], to);
        }
    }

    private static void AddArrow(HBoxContainer group, NGoldArrowButton template, string help, Action move)
    {
        var slot = new Control { CustomMinimumSize = new Vector2(28, 26), MouseFilter = Control.MouseFilterEnum.Ignore };
        var arrow = (NGoldArrowButton)template.Duplicate();
        group.AddChild(slot);
        slot.AddChild(arrow);
        arrow.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        arrow.TooltipText = help;
        arrow.Released += _ => move();
    }

    private static HBoxContainer AddSection(VBoxContainer footer, string title, Control? template, CardModel first, int height)
    {
        var heading = new Control { CustomMinimumSize = new Vector2(0, 24) };
        footer.AddChild(heading);
        if (template?.Duplicate() is Control bar)
        {
            heading.AddChild(bar);
            bar.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            bar.Material = first.Owner.Character.CardPool.FrameMaterial;
            bar.MouseFilter = Control.MouseFilterEnum.Ignore;
        }
        var label = new Label { Text = title, MouseFilter = Control.MouseFilterEnum.Ignore };
        heading.AddChild(label);
        label.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        var scroll = new ScrollContainer { CustomMinimumSize = new Vector2(0, height),
            VerticalScrollMode = ScrollContainer.ScrollMode.Disabled };
        footer.AddChild(scroll);
        var row = new HBoxContainer();
        scroll.AddChild(row);
        return row;
    }

    private static void AddCards(HBoxContainer row, IReadOnlyList<CardModel> cards)
    {
        foreach (var card in cards)
        {
            var tile = new Control { CustomMinimumSize = new Vector2(65, 80), TooltipText = card.Title };
            if (CombatCardPreview.Add(tile, card, PileType.Draw, new Vector2(32, 38), 0.20f) is null)
                tile.AddChild(new Label { Text = card.Title });
            row.AddChild(tile);
        }
    }
}
