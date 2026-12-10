using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;

namespace Chronoskimmer.ChronoskimmerCode.UI;

internal static class RealitySelection
{
    internal sealed record Target(string Label, int Value, bool CanDecrease, bool CanIncrease, Control? Anchor);

    internal static async Task<int> Choose(PlayerChoiceContext context, Player player, IReadOnlyList<Target> options)
    {
        var choice = await CombatChoice.SelectMany(context, player, () =>
        {
            var completion = new TaskCompletionSource<List<int>>();
            return CombatChoice.ShowOverlay(completion, backdrop => Build(backdrop, options, completion), inPlace: true);
        });
        return choice.Count == 1 && choice[0] >= 0 && choice[0] / 2 < options.Count ? choice[0] : -1;
    }

    private static void Build(Control root, IReadOnlyList<Target> options, TaskCompletionSource<List<int>> result)
    {
        if (root is ColorRect backdrop)
        {
            backdrop.Color = Colors.White;
            backdrop.Material = new ShaderMaterial
            {
                Shader = new Shader { Code = """
                    shader_type canvas_item;
                    uniform sampler2D screen_texture : hint_screen_texture, repeat_disable, filter_nearest;
                    void fragment() {
                        vec3 original = texture(screen_texture, SCREEN_UV).rgb;
                        float gray = dot(original, vec3(0.299, 0.587, 0.114));
                        COLOR = vec4(vec3(gray * 0.57), 1.0);
                    }
                    """ }
            };
        }

        var placed = new List<Rect2>();
        var view = root.GetViewportRect().Size;
        foreach (var group in options.Select((target, i) => (target, i)).GroupBy(x => x.target.Anchor))
        {
            var panel = new PanelContainer { CustomMinimumSize = new Vector2(230, 45) };
            var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
                CustomMinimumSize = new Vector2(230, Math.Min(260, group.Count() * 34 + 5)) };
            var rows = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            root.AddChild(panel);
            panel.AddChild(scroll);
            scroll.AddChild(rows);
            foreach (var (target, index) in group)
            {
                var row = new HBoxContainer();
                var title = new Label { Text = $"{target.Label} · {target.Value}", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
                var down = new Button { Text = "▼", Disabled = !target.CanDecrease, TooltipText = "Decrease by 1" };
                var up = new Button { Text = "▲", Disabled = !target.CanIncrease, TooltipText = "Increase by 1" };
                down.Pressed += () => result.TrySetResult([index * 2]);
                up.Pressed += () => result.TrySetResult([index * 2 + 1]);
                down.MouseEntered += Focus;
                up.MouseEntered += Focus;
                down.MouseExited += Unfocus;
                up.MouseExited += Unfocus;
                rows.AddChild(row);
                row.AddChild(title);
                row.AddChild(down);
                row.AddChild(up);

                void Focus() => title.AddThemeColorOverride("font_color", Colors.Gold);
                void Unfocus() => title.RemoveThemeColorOverride("font_color");
            }

            var size = new Vector2(246, scroll.CustomMinimumSize.Y + 12);
            var position = group.Key is { } anchor && GodotObject.IsInstanceValid(anchor)
                ? anchor.GetGlobalRect().GetCenter() - new Vector2(size.X / 2, size.Y + 16)
                : new Vector2(20, 65);
            position.X = Math.Clamp(position.X, 12, Math.Max(12, view.X - size.X - 12));
            position.Y = Math.Clamp(position.Y, 48, Math.Max(48, view.Y - size.Y - 18));
            // Keep small target panels usable if several native anchors are close together.
            for (int offset = 0; offset < 18 && placed.Any(r => r.Intersects(new(position, size))); offset++)
            {
                position.X += size.X + 8;
                if (position.X + size.X >= view.X)
                {
                    position.X = 12;
                    position.Y = Math.Min(view.Y - size.Y - 18, position.Y + 44);
                }
            }
            placed.Add(new(position, size));
            panel.GlobalPosition = position;
        }
        var cancel = new Button { Text = "Cancel Shape Reality", Position = new Vector2(18, 14) };
        cancel.Pressed += () => result.TrySetResult([]);
        root.AddChild(cancel);
    }
}
