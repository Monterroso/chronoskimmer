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

// Playtest 28-1: the "Detailed Scry logging" setting writes the Scry screen's timings to godot.log, to find the
// cause of the short freeze when it opens.
internal static class ScryLog
{
    internal static void Info(string message)
    {
        if (ChronoskimmerConfig.DetailedScryLogging) MainFile.Logger.Info($"[Scry] {message}");
    }

    internal static string Ms(ulong sinceUsec) => $"{(Time.GetTicksUsec() - sinceUsec) / 1000.0:F2} ms";

    // Playtest 29: the 28-1 logs show one frame of about 135 ms after most openings, while the mod's own work in that
    // frame took under 0.1 ms. To find what the frame spends its time on, the log now also gives, from the opening
    // to the slow frame: the frame number, garbage collections, new nodes and objects, texture and video memory, and
    // the time the game's card grids spent setting up their cards.
    internal sealed class Snapshot
    {
        internal readonly ulong Usec = Time.GetTicksUsec();
        internal readonly ulong Frame = Engine.GetProcessFrames();
        private readonly int[] _collections = [GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2)];
        private readonly double _nodes = Performance.GetMonitor(Performance.Monitor.ObjectNodeCount);
        private readonly double _objects = Performance.GetMonitor(Performance.Monitor.ObjectCount);
        private readonly double _texture = Performance.GetMonitor(Performance.Monitor.RenderTextureMemUsed);
        private readonly double _video = Performance.GetMonitor(Performance.Monitor.RenderVideoMemUsed);
        private readonly double _grid = GridMs;

        internal string Since()
        {
            static string Mb(double bytes) => $"{bytes / (1024 * 1024):+0.0;-0.0;0} MB";
            return $"frame +{Engine.GetProcessFrames() - Frame}, {Ms(Usec)} since opening; "
                + $"GC +{GC.CollectionCount(0) - _collections[0]}/+{GC.CollectionCount(1) - _collections[1]}/+{GC.CollectionCount(2) - _collections[2]} (gen 0/1/2); "
                + $"nodes +{Performance.GetMonitor(Performance.Monitor.ObjectNodeCount) - _nodes:0}, "
                + $"objects +{Performance.GetMonitor(Performance.Monitor.ObjectCount) - _objects:0}; "
                + $"texture memory {Mb(Performance.GetMonitor(Performance.Monitor.RenderTextureMemUsed) - _texture)}, "
                + $"video memory {Mb(Performance.GetMonitor(Performance.Monitor.RenderVideoMemUsed) - _video)}; "
                + $"card grid setup {GridMs - _grid:F2} ms; "
                + $"process {Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000:F1} ms, "
                + $"draw calls {Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame):0}";
        }
    }

    // Time spent in the game's card grid setup (NCardGrid), counted only while Detailed Scry logging is on.
    internal static double GridMs;

    // Patched one method at a time from MainFile, so a method the game renames can't stop the mod's other patches.
    internal static class TimeGridSetup
    {
        internal static void Apply(Harmony harmony)
        {
            var prefix = new HarmonyMethod(AccessTools.Method(typeof(TimeGridSetup), nameof(Prefix)));
            var postfix = new HarmonyMethod(AccessTools.Method(typeof(TimeGridSetup), nameof(Postfix)));
            foreach (var method in AccessTools.GetDeclaredMethods(typeof(NCardGrid)).Where(method => method.Name is
                         "SetCards" or "InitGrid" or "ReallocateAll" or "ReallocateAbove" or "ReallocateBelow"
                         or "AllocateCardHolders" or "ReflowColumns" or "UpdateGridPositions"
                     && !method.IsGenericMethodDefinition && !method.IsAbstract))
            {
                try { harmony.Patch(method, prefix: prefix, postfix: postfix); }
                catch (Exception error) { MainFile.Logger.Warn($"Could not time NCardGrid.{method.Name}: {error.Message}"); }
            }
        }

        // Setup methods call each other: only the outermost call is counted.
        private static int _depth;

        private static void Prefix(out ulong __state)
        {
            __state = ChronoskimmerConfig.DetailedScryLogging ? Time.GetTicksUsec() : 0;
            if (__state != 0) _depth++;
        }

        private static void Postfix(NCardGrid __instance, ulong __state, System.Reflection.MethodBase __originalMethod)
        {
            if (__state == 0) return;
            _depth = Math.Max(0, _depth - 1);
            if (_depth > 0) return;
            double ms = (Time.GetTicksUsec() - __state) / 1000.0;
            GridMs += ms;
            if (ms > 8 && (__instance.HasMeta("chronoskimmer_scry_grid") || __instance.HasMeta("chronoskimmer_scry_lower")))
                Info($"card grid {__originalMethod.Name} took {ms:F2} ms "
                    + $"({(__instance.HasMeta("chronoskimmer_scry_lower") ? "unseen cards" : "Scried cards")})");
        }
    }
}

internal static partial class ScrySelection
{
    private static PackedScene? _gridScene;
    // English ordinal: 1st, 2nd, 3rd, 4th, 11th, 12th, 13th, 21st, ...
    internal static string Ordinal(int number)
    {
        int tens = number % 100;
        string suffix = tens is >= 11 and <= 13 ? "th" : (number % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" };
        return $"{number}{suffix}";
    }

    internal static async Task<List<int>> Show(CardPile pile, IReadOnlyList<CardModel> current,
        IReadOnlyList<CardModel> unknown, bool highlightEdges, bool fromBottom = false)
    {
        if (NOverlayStack.Instance is not { } overlays || current.Count == 0) return [];
        ulong opened = Time.GetTicksUsec();
        var snapshot = ChronoskimmerConfig.DetailedScryLogging ? new ScryLog.Snapshot() : null;
        // Playtest 29: Scry plays the supplied scry sound as its screen opens.
        ModSounds.PlayQuiet(ModSounds.Scry);
        ScryLog.Info($"open: scried={current.Count} unknown={unknown.Count} pile={pile.Cards.Count} edges={highlightEdges} fromBottom={fromBottom}");
        NPlayerHand.Instance?.CancelAllCardPlay();
        int pileCount = pile.Cards.Count;
        LocString prompt;
        if (fromBottom)
        {
            // Playtest 28: Contemplate's prompt names the deck position of the leftmost card.
            // Playtest 32-1: that is now the bottom card.
            prompt = new LocString("static_hover_tips", "CHRONOSKIMMER-CONTEMPLATE.prompt");
            prompt.Add("Position", Ordinal(Math.Max(1, pileCount)));
        }
        else prompt = new LocString("static_hover_tips", "CHRONOSKIMMER-SCRY.prompt");
        var upper = NCombatPileCardSelectScreen.Create(pile,
            new CardSelectorPrefs(prompt, 0, current.Count) { RequireManualConfirmation = true }, current.Contains);
        upper.SetMeta("chronoskimmer_scry", true);
        upper.GetNode<NCardGrid>("%CardGrid").SetMeta("chronoskimmer_scry_grid", true);
        overlays.Push(upper);
        ScryLog.Info($"overlay pushed in {ScryLog.Ms(opened)}");
        FitTwoLinePrompt(upper);
        var interaction = new ScryControls { Grid = upper.GetNode<NCardGrid>("%CardGrid"),
            Order = current.ToList(), HighlightEdges = highlightEdges, FromBottom = fromBottom, PileCount = pileCount };
        upper.AddChild(interaction);
        if (unknown.Count > 0)
        {
            _gridScene ??= GD.Load<PackedScene>("res://scenes/cards/card_grid.tscn");
            var lowerGrid = _gridScene.Instantiate<NCardGrid>();
            lowerGrid.SetMeta("chronoskimmer_scry_lower", true);
            upper.AddChild(lowerGrid);
            upper.MoveChild(lowerGrid, interaction.Grid.GetIndex() + 1);
            lowerGrid.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            lowerGrid.SetAnchorAndOffset(Side.Left, interaction.Grid.AnchorLeft, interaction.Grid.OffsetLeft);
            lowerGrid.SetAnchorAndOffset(Side.Right, interaction.Grid.AnchorRight, interaction.Grid.OffsetRight);
            // Playtest 29: the seam is placed before the unseen cards are added, so the lower grid gets its final size
            // first. A grid that is resized afterwards can lay all of its cards out again.
            ScryLayout.PositionSeam(interaction.Grid, lowerGrid, current.Count);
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
        PeekButtonArt.Apply(peek);
        confirm.ZIndex = 120;
        peek.ZIndex = 120;
        upper.MoveChild(peek, -1);
        upper.MoveChild(confirm, -1);
        // Playtest 28-1: the numbers and badges are drawn now, before the first frame shows the screen. They used to
        // appear one frame later.
        interaction.Refresh();
        ScryLog.Info($"screen ready in {ScryLog.Ms(opened)} (holders={interaction.Grid.CurrentlyDisplayedCardHolders.Count()})");
        interaction.Opened = opened;
        interaction.Snapshot = snapshot;

        try
        {
            var discarded = (await upper.CardsSelected()).ToHashSet();
            var indices = current.Select((card, index) => (card, index)).ToDictionary(pair => pair.card, pair => pair.index);
            return interaction.Order.Select(card => indices[card] * 2 + (discarded.Contains(card) ? 1 : 0)).ToList();
        }
        catch (OperationCanceledException) { ScryLog.Info("cancelled"); return []; }
        finally
        {
            if (GodotObject.IsInstanceValid(interaction.Grid)) interaction.ClearDecorations();
            ScryLog.Info($"closed after {ScryLog.Ms(opened)}");
        }
    }

    // Playtest 28: the prompts have two lines. The native label is sized for one, so its box grows upwards by a line;
    // the font size stays the game's.
    // Playtest 28-1: the label keeps the game's wrapping. Turning word wrap on let its container shrink it to almost
    // no width, so the prompt became a narrow vertical column of letters. The lines break at the prompt's own line
    // break instead. The prompt also lets the mouse through, so it can't keep a card under it from being hovered.
    private static void FitTwoLinePrompt(NCombatPileCardSelectScreen screen)
    {
        try
        {
            if (screen._infoLabel is not { } label) return;
            PassMouseThrough(screen, label);
            var font = label.GetThemeFont("normal_font");
            int size = label.GetThemeFontSize("normal_font_size");
            float line = font is not null && size > 0 ? font.GetHeight(size) : 32;
            label.ScrollActive = false;
            float needed = line * 2 + 6;
            if (label.Size.Y < needed)
            {
                float grow = needed - label.Size.Y;
                label.CustomMinimumSize = new Vector2(label.CustomMinimumSize.X, needed);
                if (screen._bottomTextContainer is { } container) container.OffsetTop -= grow;
                else label.OffsetTop -= grow;
            }
        }
        catch (Exception error)
        {
            MainFile.Logger.Warn($"Could not fit the Scry prompt: {error.Message}");
        }
    }

    // The label and the boxes around it, up to the screen, ignore the mouse, except a box that holds a button.
    private static void PassMouseThrough(NCombatPileCardSelectScreen screen, Control label)
    {
        var buttons = new[] { screen.GetNodeOrNull<Control>("%Confirm"), screen.GetNodeOrNull<Control>("%PeekButton") }
            .Where(button => button is not null).ToArray();
        label.MouseFilter = Control.MouseFilterEnum.Ignore;
        for (var node = label.GetParent(); node is Control box && node != screen; node = node.GetParent())
        {
            if (buttons.Any(button => box.IsAncestorOf(button!))) break;
            box.MouseFilter = Control.MouseFilterEnum.Ignore;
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
        private readonly ScryManifestingIcon _manifesting = new();

        public override void _ExitTree()
        {
            ClearDecorations();
        }

        internal NCardGrid Grid { get; init; } = null!;
        internal NCardGrid? LowerGrid { get; set; }
        internal List<CardModel> Order { get; init; } = [];
        internal bool HighlightEdges { get; init; }
        internal bool FromBottom { get; init; }
        internal int PileCount { get; init; }
        internal ulong Opened { get; set; }
        internal ScryLog.Snapshot? Snapshot { get; set; }
        private bool _loggedFirstFrame;
        private readonly Dictionary<NGridCardHolder, Label> _numbers = [];

        internal void ResetGrid()
        {
            ClearDecorations();
            Grid.SetCards(Order, PileType.Draw, [SortingOrders.Ascending]);
        }

        internal void ClearDecorations()
        {
            _upperFade.Clear();
            _lowerFade.Clear();
            _manifesting.Clear();
            foreach (var card in _decorated)
            {
                if (!GodotObject.IsInstanceValid(card)) continue;
                card.RotationDegrees = 0;
                DeckEdgeBadge.Set(card, null);
            }
            _decorated.Clear();
            foreach (var label in _numbers.Values)
                if (GodotObject.IsInstanceValid(label)) label.QueueFree();
            _numbers.Clear();
        }

        // Playtest 28-1: while a card is dragged, the numbers already show the order it would leave.
        private List<CardModel> DisplayedOrder()
        {
            if (_dragged is null || _to == _from || (uint)_from >= Order.Count || (uint)_to >= Order.Count) return Order;
            var order = Order.ToList();
            var card = order[_from];
            order.RemoveAt(_from);
            order.Insert(_to, card);
            return order;
        }

        // Playtest 28: each Scried card shows where it will be in the Draw Pile once the Scry ends, with the top card
        // as 1, like Rewind and Delay the Inevitable. Cards marked for discard show no number.
        private const bool ScryEdgeBadges = false;

        private Dictionary<CardModel, int> Positions(List<CardModel> order, List<CardModel> selected)
        {
            var positions = new Dictionary<CardModel, int>();
            var kept = order.Where(card => !selected.Contains(card)).ToList();
            int total = PileCount - (order.Count - kept.Count);
            var edge = HighlightEdges && kept.Count > 1 && kept[^1] == order[^1] ? kept[^1] : null;
            var main = kept.Where(card => card != edge).ToList();
            // Playtest 32-1: Contemplate's leftmost card goes to the bottom, the next one above it.
            for (int i = 0; i < main.Count; i++) positions[main[i]] = FromBottom ? total - i : 1 + i;
            if (edge is not null) positions[edge] = FromBottom ? 1 : total;
            return positions;
        }

        // Playtest 28-1: the number sits on the far right side of the card, in the label Rewind and Delay the
        // Inevitable use (DeckOrderLabel). It belongs to the card's holder, so it moves with a dragged card.
        private void ShowNumber(NGridCardHolder holder, int? position)
        {
            if (!_numbers.TryGetValue(holder, out var label) || !GodotObject.IsInstanceValid(label))
            {
                if (position is null) return;
                label = DeckOrderLabel.Create() ?? FallbackLabel(holder);
                label.ZIndex = 4;
                holder.AddChild(label);
                _numbers[holder] = label;
                ScryLog.Info($"number label added (labels={_numbers.Count})");
            }
            // Scry refreshes every frame; only touch the label when its number changes.
            DeckOrderLabel.SetText(label, position?.ToString() ?? "");
            bool visible = position is not null;
            if (label.Visible != visible) label.Visible = visible;
            if (visible) PlaceNumber(holder, label);
        }

        private const string PlacedMeta = "chronoskimmer_label_placed";

        // Where the number's centre sits on Delay the Inevitable's and Rewind's selected cards, as a share of the card
        // frame from its top left corner: on the right edge, a little below the middle (measured from the playtest
        // 29-1 screenshot).
        private static readonly Vector2 NumberAnchor = new(0.95f, 0.573f);

        // Playtest 29: the number keeps the place it has on Delay the Inevitable's cards, at the same size relative to
        // the card, whatever scale the grid shows its cards at.
        // Playtest 29-1: it was drawn above the card instead. The copied label kept the anchors it has in the hand
        // holder, which the grid's holder (a different size) turned into another place. The label is now pinned to
        // the holder's top left corner and its centre is put on the card frame itself (%Frame, the box the Top and
        // Bottom badges use), at NumberAnchor, so it no longer depends on the holder's size.
        private static void PlaceNumber(NGridCardHolder holder, Label label)
        {
            if (holder.CardNode is not { } card || !GodotObject.IsInstanceValid(card)) return;
            if (!label.HasMeta(PlacedMeta))
            {
                var size = label.Size;
                // A box too small for the number (the hand holder's anchors can leave it empty) gets the fallback's.
                if (size.X < 40 || size.Y < 40) size = new Vector2(Math.Max(size.X, 80), Math.Max(size.Y, 60));
                label.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
                label.Size = size;
                label.PivotOffset = size / 2;
                label.HorizontalAlignment = HorizontalAlignment.Center;
                label.VerticalAlignment = VerticalAlignment.Center;
                label.SetMeta(PlacedMeta, true);
            }
            var toHolder = holder.GetGlobalTransform().AffineInverse();
            var local = toHolder * card.GetGlobalTransform();
            var scale = local.Scale;
            if (scale.X <= 0.01f || scale.Y <= 0.01f) scale = Vector2.One;
            Vector2 centre;
            if (card.GetNodeOrNull<Control>("%Frame") is { } frame && frame.Size.X > 1 && frame.Size.Y > 1)
                centre = toHolder * frame.GetGlobalTransform() * (frame.Size * NumberAnchor);
            else
                centre = local * ((NumberAnchor - new Vector2(0.5f, 0.5f)) * NCard.defaultSize);
            var position = centre - label.Size / 2;
            if (label.Position != position) label.Position = position;
            if (label.Scale != scale) label.Scale = scale;
        }

        // Used only if the hand holder's label can't be loaded: the same place, on the right side of the card.
        private static Label FallbackLabel(NGridCardHolder holder)
        {
            var label = new Label
            {
                Name = DeckOrderLabel.NodeName, MouseFilter = Control.MouseFilterEnum.Ignore,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            };
            if (holder.CardNode?._titleLabel?.GetThemeFont("font") is { } font) label.AddThemeFontOverride("font", font);
            label.AddThemeFontSizeOverride("font_size", 44);
            label.AddThemeColorOverride("font_color", Colors.White);
            label.AddThemeColorOverride("font_outline_color", new Color(0.1f, 0.05f, 0.1f));
            label.AddThemeConstantOverride("outline_size", 14);
            label.OffsetLeft = 120;
            label.OffsetRight = 200;
            label.OffsetTop = -30;
            label.OffsetBottom = 30;
            return label;
        }

        internal void Refresh()
        {
            try { RefreshHighlights(); }
            catch (Exception error) { MainFile.Logger.Warn($"Could not refresh the Scry screen: {error.Message}"); }
        }

        private void RefreshHighlights()
        {
            var selected = Selected(Grid);
            var order = DisplayedOrder();
            var positions = Positions(order, selected);
            foreach (var holder in Grid.CurrentlyDisplayedCardHolders)
            {
                if (holder.CardModel is not { } card || holder.CardNode is not { } visual) continue;
                ShowNumber(holder, positions.TryGetValue(card, out int position) ? position : null);
                // Contemplate with Aeondust: only its last card has an edge, the top of the Draw Pile.
                // Playtest 32-1: the Top and Bottom badges are off until further notice; the order numbers show
                // where each card goes.
                bool? bottom = !ScryEdgeBadges || !HighlightEdges || order.Count == 0 ? null
                    : FromBottom ? card == order[^1] ? false : null
                    : card == order[0] ? false : card == order[^1] ? true : null;
                bool rotate = selected.Contains(card);
                if (!rotate && !bottom.HasValue && !_decorated.Contains(visual)) continue;
                if (rotate) visual.PivotOffset = visual.Size / 2;
                float rotation = rotate ? 5 : 0;
                if (visual.RotationDegrees != rotation) visual.RotationDegrees = rotation;
                DeckEdgeBadge.Set(visual, bottom);
                if (rotate || bottom.HasValue) _decorated.Add(visual);
                else _decorated.Remove(visual);
            }
            // Playtest 31: Manifesting's blinking icon, under the first card it will draw.
            var power = ScryManifestingIcon.Trigger();
            NGridCardHolder? first = null;
            if (power is not null && GetParent() is Control screen)
            {
                var drawn = order.FirstOrDefault(card => !selected.Contains(card)) ?? order.FirstOrDefault();
                first = Grid.CurrentlyDisplayedCardHolders.FirstOrDefault(holder => holder.CardModel == drawn);
                _manifesting.Update(screen, first, power);
            }
            else _manifesting.Update(Grid, null, null);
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
            if (!Grid.IsVisibleInTree())
            {
                _manifesting.Update(Grid, null, null);
                return;
            }
            bool logging = ChronoskimmerConfig.DetailedScryLogging;
            ulong start = logging ? Time.GetTicksUsec() : 0;
            RefreshHighlights();
            ulong highlighted = logging ? Time.GetTicksUsec() : 0;
            if (LowerGrid is { } lower)
            {
                ScryLayout.PositionSeam(Grid, lower, Order.Count);
                _upperFade.Refresh(Grid);
                _lowerFade.Refresh(lower);
            }
            if (logging) LogFrame(delta, start, highlighted);

            if (_dragged is not { } dragged || !GodotObject.IsInstanceValid(dragged)) return;
            var pointer = Grid.GetGlobalMousePosition();
            // The release can be consumed by a card under the pointer, such as one selected for discard.
            if (!Input.IsMouseButtonPressed(MouseButton.Left))
            {
                UpdateSlot(dragged, pointer);
                FinishDrag(Grid.GetGlobalRect().HasPoint(pointer));
                return;
            }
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

        // Detailed Scry logging: the first frame after opening, and any frame that took long or followed a long gap.
        private void LogFrame(double delta, ulong start, ulong highlighted)
        {
            ulong end = Time.GetTicksUsec();
            double refresh = (highlighted - start) / 1000.0, seam = (end - highlighted) / 1000.0;
            if (!_loggedFirstFrame)
            {
                _loggedFirstFrame = true;
                ScryLog.Info($"first frame {(Opened > 0 ? ScryLog.Ms(Opened) : "?")} after opening: delta={delta * 1000:F1} ms "
                    + $"refresh={refresh:F2} ms seam={seam:F2} ms holders={Grid.CurrentlyDisplayedCardHolders.Count()} labels={_numbers.Count}"
                    + (LowerGrid is { } lower ? $" unseen holders={lower.CurrentlyDisplayedCardHolders.Count()}" : "")
                    + (Snapshot is { } first ? $"; {first.Since()}" : ""));
            }
            else if (delta > 0.05 || refresh + seam > 4)
                ScryLog.Info($"slow frame: delta={delta * 1000:F1} ms refresh={refresh:F2} ms seam={seam:F2} ms "
                    + $"fps={Engine.GetFramesPerSecond()} dragging={_dragged is not null}"
                    + (Snapshot is { } snapshot ? $"; {snapshot.Since()}" : ""));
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
            ulong start = Time.GetTicksUsec();
            ResetGrid();
            Refresh();
            ScryLog.Info($"moved a card from {_from + 1} to {_to + 1}; grid rebuilt in {ScryLog.Ms(start)}");
        }
    }
}
