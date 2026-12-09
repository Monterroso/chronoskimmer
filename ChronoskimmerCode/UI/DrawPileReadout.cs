using BaseLib.Extensions;
using Chronoskimmer.ChronoskimmerCode.Relics;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.UI;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Pooling;

namespace Chronoskimmer.ChronoskimmerCode.UI;

internal static class DrawPileReadout
{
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
        bool busy = false;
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
                    active.Ghost.GlobalPosition = stack.GetGlobalMousePosition() - CardSize / 2;
                else
                {
                    var position = stack.GetGlobalMousePosition();
                    CancelDrag();
                    if (position.DistanceTo(active.Start) >= 24)
                        TaskHelper.RunSafely(PlayDrop(active, position));
                }
            }
            else Refresh();
        }

        bool CanInteract() => !busy && combat.Players.Count == 1 && CombatManager.Instance.IsInProgress
            && combat.CurrentSide == player.Creature.Side && NPlayerHand.Instance?.CanPlayCards() == true;

        void Refresh()
        {
            var slots = MakeSlots(pile.Cards, relic);
            if (rendered.SequenceEqual(slots) && wasSpent == relic.SpentThisCombat) return;
            foreach (var tile in inputTiles)
            {
                NHoverTipSet.Remove(tile);
                stack.RemoveChild(tile);
                FreeTile(tile);
            }
            inputTiles.Clear();
            rendered = slots;
            wasSpent = relic.SpentThisCombat;
            for (int i = slots.Count - 1; i >= 0; i--)
            {
                var slot = slots[i];
                var tile = MakeTile(slot.Card);
                tile.Position = new Vector2(-Math.Min(i, 15) * 2, -i * 20);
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
            if (GodotObject.IsInstanceValid(drag.Ghost)) FreeTile(drag.Ghost);
            drag = null;
        }

        async Task PlayDrop(Drag active, Vector2 position)
        {
            if (!CanInteract() || !relic.CanPlayEdge(active.Card, active.Bottom)) return;
            if (inputTiles.Any(tile => tile.GetGlobalRect().HasPoint(position))) return;

            Creature? target = null;
            if (active.Card.TargetType is TargetType.AnyEnemy or TargetType.AnyPlayer or TargetType.AnyAlly)
            {
                var candidates = combat.HittableEnemies.Concat(combat.Players.Select(p => p.Creature));
                target = candidates.FirstOrDefault(creature => creature.IsHittable
                    && active.Card.IsValidTarget(creature)
                    && NCombatRoom.Instance?.GetCreatureNode(creature)?.Hitbox.GetGlobalRect().HasPoint(position) == true);
                if (target is null) return;
            }
            else if (position.Y >= stack.GlobalPosition.Y - 24) return;

            busy = true;
            try
            {
                var context = new HookPlayerChoiceContext(relic, player.NetId, combat, GameActionType.Combat);
                await context.AssignTaskAndWaitForPauseOrCompletion(relic.TryPlayEdge(context, active.Card, active.Bottom, target));
                if (context.Task is { } action) await action;
                relic.InvokeExecutionFinished();
            }
            finally { busy = false; }
        }
    }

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
        if (card is not null && NCard.Create(card, ModelVisibility.Visible) is { } visual)
        {
            tile.AddChild(visual);
            visual.UpdateVisuals(PileType.Draw, CardPreviewMode.None);
            visual.SetMeta("chronoskimmer_card_position", visual.Position);
            visual.SetMeta("chronoskimmer_card_scale", visual.Scale);
            visual.Position = CardSize / 2;
            visual.Scale = Vector2.One * CardScale;
            IgnorePointer(visual);
            return tile;
        }

        var back = new Panel { MouseFilter = Control.MouseFilterEnum.Ignore };
        tile.AddChild(back);
        back.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        back.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(0.12f, 0.09f, 0.18f, 0.95f), BorderColor = new Color(0.38f, 0.27f, 0.48f),
            BorderWidthLeft = 2, BorderWidthRight = 2, BorderWidthTop = 2, BorderWidthBottom = 2,
            CornerRadiusTopLeft = 8, CornerRadiusTopRight = 8, CornerRadiusBottomLeft = 8, CornerRadiusBottomRight = 8
        });
        return tile;
    }

    private static void FreeTile(Control tile)
    {
        if (tile.GetChildCount() > 0 && tile.GetChild(0) is NCard card)
        {
            RestorePointer(card);
            card.Position = card.GetMeta("chronoskimmer_card_position").AsVector2();
            card.Scale = card.GetMeta("chronoskimmer_card_scale").AsVector2();
            card.RemoveMeta("chronoskimmer_card_position");
            card.RemoveMeta("chronoskimmer_card_scale");
            NodePool.Free(card);
        }
        tile.QueueFree();
    }

    private static void IgnorePointer(Node node)
    {
        if (node is Control control)
        {
            control.SetMeta("chronoskimmer_previous_mouse_filter", (int)control.MouseFilter);
            control.MouseFilter = Control.MouseFilterEnum.Ignore;
        }
        foreach (var child in node.GetChildren()) IgnorePointer(child);
    }

    private static void RestorePointer(Node node)
    {
        if (node is Control control && control.HasMeta("chronoskimmer_previous_mouse_filter"))
        {
            control.MouseFilter = (Control.MouseFilterEnum)control.GetMeta("chronoskimmer_previous_mouse_filter").AsInt32();
            control.RemoveMeta("chronoskimmer_previous_mouse_filter");
        }
        foreach (var child in node.GetChildren()) RestorePointer(child);
    }
}
