using Godot;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.addons.mega_text;

namespace Chronoskimmer.ChronoskimmerCode.UI;

internal sealed partial class RealityOverlay : Control, IOverlayScreen
{
    private readonly TaskCompletionSource<List<int>> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private List<int> _result = [];
    private NBackButton? _back;
    private Control? _firstEdit;

    internal IReadOnlyList<RealitySelection.Target> Targets { get; init; } = [];
    internal Task<List<int>> Selection => _completion.Task;
    public NetScreenType ScreenType => NetScreenType.CardSelection;
    public bool UseSharedBackstop => false;
    public Control? DefaultFocusedControl => _firstEdit ?? _back;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;
        var shade = new ColorRect
        {
            Color = Colors.White,
            MouseFilter = MouseFilterEnum.Ignore,
            Material = new ShaderMaterial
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
            }
        };
        AddChild(shade);
        shade.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        using var arrows = new NativeArrows();
        var placed = new List<Rect2>();
        var viewport = GetViewportRect().Size;
        foreach (var group in Targets.Select((target, index) => (target, index)).GroupBy(pair => pair.target.Anchor))
        {
            var rows = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
            AddChild(rows);
            foreach (var (target, index) in group)
            {
                var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
                rows.AddChild(row);
                var label = new MegaLabel { Text = $"{target.Label} · {target.Value}", MouseFilter = MouseFilterEnum.Ignore,
                    SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(172, 0) };
                label.AddThemeColorOverride("font_outline_color", Colors.Black);
                label.AddThemeConstantOverride("outline_size", 4);
                row.AddChild(label);
                var decrease = arrows.Add(row, forward: false, "Decrease by 1", () => Finish(index * 2),
                    target.CanDecrease, vertical: true);
                var increase = arrows.Add(row, forward: true, "Increase by 1", () => Finish(index * 2 + 1),
                    target.CanIncrease, vertical: true);
                _firstEdit ??= target.CanDecrease ? decrease : target.CanIncrease ? increase : null;
                decrease.Focused += _ => label.Modulate = Colors.Gold;
                increase.Focused += _ => label.Modulate = Colors.Gold;
                decrease.Unfocused += _ => label.Modulate = Colors.White;
                increase.Unfocused += _ => label.Modulate = Colors.White;
            }

            Vector2 size = rows.GetCombinedMinimumSize();
            var anchor = group.Key is { } control && GodotObject.IsInstanceValid(control)
                ? control.GetGlobalRect().GetCenter() : new Vector2(150, 90);
            var start = anchor - new Vector2(size.X / 2, size.Y + 14);
            rows.Position = FindPosition(start, size, viewport, placed);
            placed.Add(new Rect2(rows.Position, size));
        }

        _back = PreloadManager.Cache.GetScene(SceneHelper.GetScenePath("ui/back_button")).Instantiate<NBackButton>();
        AddChild(_back);
        _back.Released += _ => Finish();
    }

    private static Vector2 FindPosition(Vector2 start, Vector2 size, Vector2 viewport, IReadOnlyList<Rect2> placed)
    {
        Vector2 Clamp(Vector2 pos) => new(Math.Clamp(pos.X, 12, Math.Max(12, viewport.X - size.X - 12)),
            Math.Clamp(pos.Y, 42, Math.Max(42, viewport.Y - size.Y - 24)));
        var preferred = Clamp(start);
        if (!placed.Any(rect => rect.Intersects(new Rect2(preferred, size)))) return preferred;
        for (int offset = 1; offset <= 8; offset++)
        {
            foreach (var direction in new[] { Vector2.Down, Vector2.Up, Vector2.Right, Vector2.Left })
            {
                var candidate = Clamp(preferred + direction * new Vector2(size.X + 8, size.Y + 8) * offset);
                if (!placed.Any(rect => rect.Intersects(new Rect2(candidate, size)))) return candidate;
            }
        }
        return preferred;
    }

    public void AfterOverlayOpened() { }

    public void AfterOverlayShown()
    {
        Show();
        _back?.Enable();
    }

    public void AfterOverlayHidden()
    {
        _back?.Disable();
        Hide();
    }

    public void AfterOverlayClosed()
    {
        _completion.TrySetResult(_result);
        QueueFree();
    }

    public override void _ExitTree() => _completion.TrySetResult(_result);

    private void Finish(int? index = null)
    {
        if (_completion.Task.IsCompleted || NOverlayStack.Instance is not { } overlays) return;
        if (index.HasValue) _result = [index.Value];
        overlays.Remove(this);
    }
}
