using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;

namespace Chronoskimmer.ChronoskimmerCode.UI;

internal static class ScrySelection
{
    public static Task<List<int>> Show(IReadOnlyList<CardModel> current, IReadOnlyList<CardModel> known,
        IReadOnlyList<CardModel> unknown)
    {
        var result = new TaskCompletionSource<List<int>>();
        return CombatChoice.ShowOverlay(result, root =>
        {
            var column = new VBoxContainer();
            root.AddChild(column);
            var original = current.ToArray();
            var order = Enumerable.Range(0, original.Length).ToList();
            var discarded = new HashSet<int>();
            var movable = AddSection(column, "Scry · click to discard, arrows to reorder");
            var slots = new Dictionary<int, Control>();
            if (known.Count > 0)
            {
                column.AddChild(new HSeparator());
                var strip = AddSection(column, "Known order");
                foreach (var card in known) strip.AddChild(CardTile(card));
            }
            if (unknown.Count > 0)
            {
                column.AddChild(new HSeparator());
                var strip = AddSection(column, "Order unknown");
                foreach (var card in unknown) strip.AddChild(CardTile(card));
            }

            var confirm = new Button { Text = "Confirm" };
            confirm.Pressed += () => result.TrySetResult(order.Select(i => i * 2 + (discarded.Contains(i) ? 1 : 0)).ToList());
            column.AddChild(confirm);
            for (int i = 0; i < original.Length; i++)
            {
                int id = i;
                var slot = new VBoxContainer();
                slots.Add(id, slot);
                movable.AddChild(slot);
                var tile = CardTile(original[id]);
                tile.Pressed += Toggle;
                slot.AddChild(tile);
                var moves = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
                slot.AddChild(moves);
                var earlier = new Button { Text = "◀", TooltipText = "Closer to the top of the draw pile" };
                var later = new Button { Text = "▶", TooltipText = "Farther from the top of the draw pile" };
                earlier.Pressed += () => Move(-1);
                later.Pressed += () => Move(1);
                moves.AddChild(earlier);
                moves.AddChild(later);

                void Toggle()
                {
                    if (!discarded.Add(id)) discarded.Remove(id);
                    tile.Modulate = discarded.Contains(id) ? new Color(1, 0.55f, 0.55f, 0.65f) : Colors.White;
                }

                void Move(int step)
                {
                    int from = order.IndexOf(id), to = from + step;
                    if (to < 0 || to >= order.Count) return;
                    (order[from], order[to]) = (order[to], order[from]);
                    movable.MoveChild(slots[order[from]], from);
                    movable.MoveChild(slots[order[to]], to);
                }
            }
        });
    }

    private static HBoxContainer AddSection(VBoxContainer column, string label)
    {
        column.AddChild(new Label { Text = label });
        var scroll = new ScrollContainer { CustomMinimumSize = new Vector2(720, 126),
            VerticalScrollMode = ScrollContainer.ScrollMode.Disabled };
        column.AddChild(scroll);
        var row = new HBoxContainer();
        scroll.AddChild(row);
        return row;
    }

    private static Button CardTile(CardModel card)
    {
        var tile = new Button
        {
            Flat = true, CustomMinimumSize = new Vector2(97, 124),
            TooltipText = card.Title, MouseFilter = Control.MouseFilterEnum.Stop
        };
        if (!CombatCardPreview.Add(tile, card, PileType.Draw, new Vector2(48, 61), 0.30f))
            tile.Text = card.Title;
        return tile;
    }
}
