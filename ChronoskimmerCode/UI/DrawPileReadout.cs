using HarmonyLib;
using Chronoskimmer.ChronoskimmerCode.Relics;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Multiplayer;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace Chronoskimmer.ChronoskimmerCode.UI;

internal static class DrawPileReadout
{
    private static readonly Func<NPlayerHand, bool> CanPlayCards =
        AccessTools.MethodDelegate<Func<NPlayerHand, bool>>(AccessTools.Method(typeof(NPlayerHand), "CanPlayCards"));
    private static readonly Vector2 CardSize = new(93, 132);
    private const float CardScale = 0.29f;
    private const int MaxUnknown = 6;
    private sealed record Slot(CardModel? Card, bool Top, bool Bottom);
    private sealed record Drag(CardModel Card, bool Bottom, Vector2 Start, Control Ghost);

    public static void Add(NCombatUi ui, Player player, CombatState combat)
    {
        if (player.Relics.OfType<DrawPileRelic>().FirstOrDefault() is not { } relic) return;
        var pile = PileType.Draw.GetPile(player);
        var stack = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        var timer = new Godot.Timer { WaitTime = 0.025 };
        var inputTiles = new List<Control>();
        var rendered = new List<Slot>();
        Drag? drag = null;
        bool targeting = false;
        bool wasSpent = false;
        stack.AddChild(timer);
        ui.AddChild(stack);
        stack.TreeExiting += CancelDrag;
        timer.Timeout += Tick;
        timer.Start();
        Refresh();


        void Tick()
        {
            var energy = ui.EnergyCounterContainer;
            // Keep the bottom of the card stack clear of the Fool's bow above the Energy counter.
            stack.GlobalPosition = energy.GlobalPosition + new Vector2(20, -230);
            if (drag is { } active)
            {
                if (Input.IsKeyPressed(Key.Escape) || Input.IsMouseButtonPressed(MouseButton.Right)
                    || !CanInteract() || !relic.CanPlayEdge(active.Card, active.Bottom))
                    CancelDrag();
                else if (Input.IsMouseButtonPressed(MouseButton.Left))
                {
                    Vector2 cursor = stack.GetGlobalMousePosition();
                    active.Ghost.GlobalPosition = active.Ghost.GlobalPosition.Lerp(cursor - CardSize / 2, 0.65f);
                    if (RequiresTarget(active.Card) && IsInPlayZone(active, cursor))
                    {
                        drag = null;
                        TaskHelper.RunSafely(SelectNativeTarget(active));
                    }
                }
                else
                {
                    var position = stack.GetGlobalMousePosition();
                    CancelDrag();
                    if (!RequiresTarget(active.Card) && IsInPlayZone(active, position))
                        DeckEdgeAction.Request(active.Card, active.Bottom, null);
                }
            }
            else if (!targeting) Refresh();
        }

        bool CanInteract() => !targeting && CombatManager.Instance.IsInProgress
            && combat.CurrentSide == player.Creature.Side && NPlayerHand.Instance is { } hand && CanPlayCards(hand);

        void Refresh()
        {
            var slots = MakeSlots(pile.Cards, relic);
            if (rendered.SequenceEqual(slots) && wasSpent == relic.SpentThisCombat) return;
            foreach (var tile in inputTiles)
            {
                NHoverTipSet.Remove(tile);
                stack.RemoveChild(tile);
                tile.QueueFree();
            }
            inputTiles.Clear();
            rendered = slots;
            wasSpent = relic.SpentThisCombat;
            for (int i = slots.Count - 1; i >= 0; i--)
            {
                var slot = slots[i];
                var tile = MakeTile(slot.Card);
                tile.Position = new Vector2(-Math.Min(i, 15) * 2, -i * 20);
                tile.ZIndex = slot.Top ? 2 : slot.Card is null ? 0 : 1;
                stack.AddChild(tile);
                inputTiles.Add(tile);
                if (slot.Card is not { } card) continue;
                tile.MouseFilter = Control.MouseFilterEnum.Stop;
                tile.MouseEntered += () =>
                {
                    if (drag is null)
                        NHoverTipSet.CreateAndShow(tile, HoverTipFactory.FromCard(card), HoverTipAlignment.Right);
                };
                tile.MouseExited += () => NHoverTipSet.Remove(tile);
                tile.GuiInput += input =>
                {
                    if (input is not InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true }
                        || (!slot.Top && !slot.Bottom) || drag is not null || !CanInteract()
                        || !relic.CanPlayEdge(card, slot.Bottom)) return;
                    NHoverTipSet.Remove(tile);
                    var ghost = MakeTile(card);
                    ghost.ZIndex = 40;
                    ghost.Modulate = new Color(1, 1, 1, 0.8f);
                    ui.AddChild(ghost);
                    var start = stack.GetGlobalMousePosition();
                    ghost.GlobalPosition = start - CardSize / 2;
                    drag = new Drag(card, slot.Bottom, start, ghost);
                    tile.AcceptEvent();
                };
            }
        }

        void CancelDrag()
        {
            if (drag is null) return;
            if (GodotObject.IsInstanceValid(drag.Ghost)) drag.Ghost.QueueFree();
            drag = null;
        }

        bool IsInPlayZone(Drag active, Vector2 position)
            => position.DistanceTo(active.Start) >= 24 && position.Y < stack.GlobalPosition.Y - 24
                && !inputTiles.Any(tile => tile.GetGlobalRect().HasPoint(position));

        async Task SelectNativeTarget(Drag active)
        {
            var manager = NTargetManager.Instance;
            var ghost = active.Ghost;
            var visual = ghost.GetChildren().OfType<NCard>().FirstOrDefault();
            targeting = true;
            try
            {
                if (manager is null) return;
                if (visual is not null)
                {
                    visual.CardHighlight.AnimFlash();
                    manager.CreatureHovered += Hover;
                    manager.CreatureUnhovered += Unhover;
                }
                manager.StartTargeting(active.Card.TargetType, (Control?)visual ?? ghost, TargetMode.ReleaseMouseToTarget,
                    () => !GodotObject.IsInstanceValid(stack) || !stack.IsInsideTree()
                        || !relic.CanPlayEdge(active.Card, active.Bottom), ValidTarget);
                var target = TargetOf(await manager.SelectionFinished());
                if (target is not null && active.Card.IsValidTarget(target) && relic.CanPlayEdge(active.Card, active.Bottom))
                    DeckEdgeAction.Request(active.Card, active.Bottom, target);
            }
            finally
            {
                if (visual is not null && manager is not null && GodotObject.IsInstanceValid(manager))
                {
                    manager.CreatureHovered -= Hover;
                    manager.CreatureUnhovered -= Unhover;
                }
                if (GodotObject.IsInstanceValid(ghost)) ghost.QueueFree();
                targeting = false;
            }

            bool ValidTarget(Node node) => TargetOf(node) is { } creature && active.Card.IsValidTarget(creature);
            void Hover(NCreature node)
            {
                if (GodotObject.IsInstanceValid(visual)) visual!.SetPreviewTarget(node.Entity);
            }
            void Unhover(NCreature node)
            {
                if (GodotObject.IsInstanceValid(visual)) visual!.SetPreviewTarget(null);
            }
        }
    }

    private static bool RequiresTarget(CardModel card)
        => card.TargetType is TargetType.AnyEnemy or TargetType.AnyAlly or TargetType.AnyPlayer;

    private static Creature? TargetOf(Node? node) => node switch
    {
        NCreature creature => creature.Entity,
        NMultiplayerPlayerState peer => peer.Player.Creature,
        _ => null
    };

    private static List<Slot> MakeSlots(IReadOnlyList<CardModel> cards, DrawPileRelic relic)
    {
        if (cards.Count == 0) return [];
        var slots = new List<Slot> { new(cards[0], true, false) };
        int silhouettes = 0;
        for (int i = 1; i < cards.Count; i++)
        {
            if (relic.RevealsBottom && i == cards.Count - 1) slots.Add(new(cards[i], false, true));
            else if (relic.Seen.Contains(cards[i])) slots.Add(new(cards[i], false, false));
            else if (silhouettes++ < MaxUnknown) slots.Add(new(null, false, false));
        }
        return slots;
    }

    private static Control MakeTile(CardModel? card)
    {
        var tile = new Control { Size = CardSize, MouseFilter = Control.MouseFilterEnum.Ignore };
        if (card is not null && CombatCardPreview.Add(tile, card, PileType.Hand, CardSize / 2, CardScale,
                visual =>
                {
                    if (!card.HasStarCostX && card.GetStarCostWithModifiers() <= 0)
                        HideStarCost(visual);
                }))
            return tile;

        var back = new Panel { MouseFilter = Control.MouseFilterEnum.Ignore };
        tile.AddChild(back);
        back.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        back.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(0.12f, 0.09f, 0.18f, 0.95f), BorderColor = new Color(0.38f, 0.27f, 0.48f),
            BorderWidthLeft = 2, BorderWidthRight = 2, BorderWidthTop = 2, BorderWidthBottom = 2,
            CornerRadiusTopLeft = 8, CornerRadiusTopRight = 8, CornerRadiusBottomLeft = 8, CornerRadiusBottomRight = 8
        });
        if (card is not null)
        {
            var label = new Label { Text = card.Title, AutowrapMode = TextServer.AutowrapMode.WordSmart,
                HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
            back.AddChild(label);
            label.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        }
        return tile;
    }

    private static void HideStarCost(NCard card)
    {
        foreach (string name in new[] { "_starIcon", "_starLabel", "_unplayableStarIcon" })
            if (AccessTools.Field(typeof(NCard), name)?.GetValue(card) is CanvasItem item)
                item.Hide();
    }
}
