using Chronoskimmer.ChronoskimmerCode.Relics;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Combat;

namespace Chronoskimmer.ChronoskimmerCode.UI;

internal static class DrawPileReadout
{
    private static readonly Func<NPlayerHand, bool> CanPlayCards =
        AccessTools.MethodDelegate<Func<NPlayerHand, bool>>(AccessTools.Method(typeof(NPlayerHand), "CanPlayCards"));
    private static readonly Vector2 CardSize = new(93, 132);
    private const float CardScale = 0.29f;
    private const int MaxUnknown = 6;
    private sealed record Slot(CardModel? Card, bool Top, bool Bottom);

    public static void Add(NCombatUi ui, Player player, CombatState combat)
    {
        if (player.Relics.OfType<DrawPileRelic>().FirstOrDefault() is not { } relic) return;
        var pile = PileType.Draw.GetPile(player);
        var stack = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        var timer = new Godot.Timer { WaitTime = 0.10 };
        var tiles = new List<Control>();
        var rendered = new List<Slot>();
        stack.AddChild(timer);
        ui.AddChild(stack);
        timer.Timeout += Refresh;
        timer.Start();
        Refresh();

        void Refresh()
        {
            // Leave room for the Fool's bow above the Energy counter.
            stack.GlobalPosition = ui.EnergyCounterContainer.GlobalPosition + new Vector2(20, -230);
            if (NPlayerHand.Instance?.InCardPlay == true && tiles.Any(tile => !tile.Visible)) return;

            var slots = MakeSlots(pile.Cards, relic);
            if (rendered.SequenceEqual(slots)) return;
            foreach (var old in tiles)
            {
                stack.RemoveChild(old);
                old.QueueFree();
            }
            tiles.Clear();
            rendered = slots;

            for (int i = slots.Count - 1; i >= 0; i--)
            {
                var slot = slots[i];
                var tile = new Control { Size = CardSize, MouseFilter = Control.MouseFilterEnum.Ignore,
                    Position = new Vector2(-Math.Min(i, 15) * 2, -i * 20), ZIndex = slot.Top ? 2 : slot.Card is null ? 0 : 1 };
                stack.AddChild(tile);
                tiles.Add(tile);
                if (slot.Card is not { } card)
                {
                    tile.AddChild(new TextureRect
                    {
                        Texture = ResourceLoader.Load<Texture2D>("res://images/packed/run_history/card_back.png"),
                        Size = CardSize, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                        MouseFilter = Control.MouseFilterEnum.Ignore
                    });
                    continue;
                }

                var preview = CombatCardPreview.Add(tile, card, PileType.Hand, CardSize / 2, CardScale);
                if (preview?.CardNode is { } visual && !card.HasStarCostX && card.GetStarCostWithModifiers() <= 0)
                    HideStarCost(visual);
                if (preview is null || !slot.Top && !slot.Bottom) continue;
                preview.Hitbox.SetEnabled(true);
                preview.Hitbox.MousePressed += input =>
                {
                    if (input is not InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true }
                        || !CombatManager.Instance.IsInProgress || combat.CurrentSide != player.Creature.Side
                        || NPlayerHand.Instance is not { } hand || !CanPlayCards(hand) || !relic.CanPlayEdge(card, slot.Bottom))
                        return;
                    preview.Hitbox.AcceptEvent();
                    DrawPileCardPlay.Start(ui, hand, tile, relic, card, slot.Bottom);
                };
            }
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

    private static void HideStarCost(NCard card)
    {
        foreach (string name in new[] { "_starIcon", "_starLabel", "_unplayableStarIcon" })
            if (AccessTools.Field(typeof(NCard), name)?.GetValue(card) is CanvasItem item)
                item.Hide();
    }
}
