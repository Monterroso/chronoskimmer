using Godot;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;

namespace Chronoskimmer.ChronoskimmerCode.UI;

internal sealed partial class RealityOverlay : Control, IOverlayScreen
{
    private static readonly Shader Grayscale = new()
    {
        Code = """
            shader_type canvas_item;
            uniform sampler2D screen_texture : hint_screen_texture, repeat_disable, filter_nearest;
            uniform sampler2D glow_mask : repeat_disable, filter_linear;
            float brightness(vec2 uv) {
                vec3 sample_color = texture(screen_texture, uv).rgb;
                return dot(sample_color, vec3(0.299, 0.587, 0.114));
            }
            void fragment() {
                float gray = brightness(SCREEN_UV);
                float active = texture(glow_mask, UV).r;
                vec3 result = vec3(gray * 0.57);
                if (active > 0.01) {
                    vec2 step_size = SCREEN_PIXEL_SIZE * 2.0;
                    float a = brightness(SCREEN_UV + vec2(step_size.x, 0.0));
                    float b = brightness(SCREEN_UV + vec2(-step_size.x, 0.0));
                    float c = brightness(SCREEN_UV + vec2(0.0, step_size.y));
                    float d = brightness(SCREEN_UV + vec2(0.0, -step_size.y));
                    float lightest = max(max(a, b), max(c, d));
                    float darkest = min(min(a, b), min(c, d));
                    float glyph = smoothstep(0.18, 0.68, gray) * smoothstep(0.12, 0.42, gray - darkest);
                    float ring = smoothstep(0.10, 0.43, lightest - gray) * smoothstep(0.32, 0.66, lightest);
                    result += vec3(1.0, 0.31, 0.92) * (ring * 0.46 + glyph * 0.50) * active;
                }
                COLOR = vec4(result, 1.0);
            }
            """
    };

    private readonly TaskCompletionSource<List<int>> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private List<int> _result = [];
    private Rect2[] _bounds = [];
    private Rect2I[] _maskRects = [];
    private Image? _mask;
    private ImageTexture? _maskTexture;
    private ShaderMaterial _material = null!;
    private NBackButton? _back;
    private Control? _combatBackstop;
    private MouseFilterEnum _previousMouseFilter;
    private NGoldArrowButton? _increase;
    private NGoldArrowButton? _decrease;
    private int _hover = -1;
    private int _selected = -1;

    internal IReadOnlyList<RealitySelection.Target> Targets { get; init; } = [];
    internal Task<List<int>> Selection => _completion.Task;
    public NetScreenType ScreenType => NetScreenType.CardSelection;
    public bool UseSharedBackstop => false;
    public Control? DefaultFocusedControl => _back;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        _material = new ShaderMaterial { Shader = Grayscale };
        var shade = new ColorRect { MouseFilter = MouseFilterEnum.Ignore, Material = _material };
        AddChild(shade);
        shade.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _bounds = new Rect2[Targets.Count];
        _maskRects = new Rect2I[Targets.Count];
        _back = PreloadManager.Cache.GetScene(SceneHelper.GetScenePath("ui/back_button")).Instantiate<NBackButton>();
        AddChild(_back);
        _back.Released += _ => Finish();
        UpdateTargets();
    }

    public override void _Process(double delta)
    {
        if (NOverlayStack.Instance is { } stack && stack.Peek() == this
            && stack.GetNodeOrNull<Control>("OverlayBackstop") is { } backstop
            && _combatBackstop is null)
        {
            _combatBackstop = backstop;
            _previousMouseFilter = backstop.MouseFilter;
            backstop.MouseFilter = MouseFilterEnum.Ignore;
        }
        UpdateTargets();
    }

    private void RestoreBackstop()
    {
        if (GodotObject.IsInstanceValid(_combatBackstop)) _combatBackstop!.MouseFilter = _previousMouseFilter;
        _combatBackstop = null;
    }

    private void UpdateTargets()
    {
        if (!IsVisibleInTree() || Size.X < 4 || Size.Y < 4) return;
        var dimensions = new Vector2I(Mathf.CeilToInt(Size.X / 4), Mathf.CeilToInt(Size.Y / 4));
        bool changed = _mask is null || _mask.GetSize() != dimensions;
        if (changed)
        {
            _mask?.Dispose();
            _mask = Image.CreateEmpty(dimensions.X, dimensions.Y, false, Image.Format.L8);
            _maskTexture = ImageTexture.CreateFromImage(_mask);
            _material.SetShaderParameter("glow_mask", _maskTexture);
        }

        for (int index = 0; index < Targets.Count; index++)
        {
            var target = Targets[index];
            Rect2 bounds = default;
            if (target.CanDecrease || target.CanIncrease)
            {
                var anchor = target.Anchor;
                var global = target.Bounds?.Invoke()
                    ?? (anchor is not null && GodotObject.IsInstanceValid(anchor) && anchor.IsVisibleInTree()
                        ? TextBounds(anchor) : (Rect2?)null);
                if (global is { } globalRect && globalRect.HasArea())
                    bounds = new Rect2(globalRect.Position - GlobalPosition, globalRect.Size).Grow(3);
            }

            _bounds[index] = bounds;
            var rect = new Rect2I((Vector2I)(bounds.Position / 4), (Vector2I)(bounds.Size / 4))
                .Intersection(new Rect2I(Vector2I.Zero, dimensions));
            changed |= rect != _maskRects[index];
            _maskRects[index] = rect;
        }

        int hover = FindTarget(GetLocalMousePosition());
        if (changed || hover != _hover)
        {
            _hover = hover;
            _mask!.Fill(Colors.Black);
            for (int index = 0; index < _maskRects.Length; index++)
                if (_maskRects[index].HasArea()) _mask.FillRect(_maskRects[index], new Color(0.48f, 0.48f, 0.48f));
            if (_hover >= 0) _mask.FillRect(_maskRects[_hover], Colors.White);
            _maskTexture!.Update(_mask);
        }
        PositionArrows();
    }

    private static Rect2 TextBounds(Control control)
    {
        var bounds = control.GetGlobalRect();
        if (control is not Label label || string.IsNullOrWhiteSpace(label.Text)) return bounds;
        var font = label.LabelSettings?.Font ?? label.GetThemeFont("font");
        int size = label.LabelSettings?.FontSize ?? label.GetThemeFontSize("font_size");
        var text = font.GetStringSize(label.Text, fontSize: size);
        var scale = control.GetGlobalTransformWithCanvas().Scale.Abs();
        var measured = (text * scale).Min(bounds.Size);
        var offset = (bounds.Size - measured) / 2;
        if (label.HorizontalAlignment == HorizontalAlignment.Left) offset.X = 0;
        if (label.HorizontalAlignment == HorizontalAlignment.Right) offset.X *= 2;
        return new Rect2(bounds.Position + offset, measured);
    }

    private int FindTarget(Vector2 mouse)
    {
        int closest = -1;
        float distance = float.MaxValue;
        for (int index = 0; index < _bounds.Length; index++)
        {
            var bounds = _bounds[index];
            if (!bounds.HasArea() || !bounds.Grow(13).HasPoint(mouse)) continue;
            float candidate = mouse.DistanceSquaredTo(bounds.GetCenter()) + (bounds.HasPoint(mouse) ? 0 : 4096);
            if (candidate >= distance) continue;
            closest = index;
            distance = candidate;
        }
        return closest;
    }

    public override void _Input(InputEvent input)
    {
        if (!IsVisibleInTree() || input is not InputEventMouseButton button) return;
        var pointer = GetGlobalMousePosition();
        if (button.ButtonIndex != MouseButton.Left && button.ButtonIndex != MouseButton.Right) return;
        if (button.ButtonIndex == MouseButton.Left && (Contains(_back) || Contains(_increase) || Contains(_decrease)))
            return;
        GetViewport().SetInputAsHandled();
        if (!button.Pressed) return;
        if (button.ButtonIndex == MouseButton.Right)
        {
            _selected = -1;
            PositionArrows();
            return;
        }

        int target = FindTarget(GetLocalMousePosition());
        if (target < 0) return;
        _selected = target;
        if (_increase is null)
        {
            using var arrows = new NativeArrows();
            _increase = arrows.Add(this, forward: true, "Increase by 1", () => Finish(_selected * 2 + 1));
            _decrease = arrows.Add(this, forward: false, "Decrease by 1", () => Finish(_selected * 2));
        }
        PositionArrows();

        bool Contains(Control? control)
            => control is not null && control.IsVisibleInTree() && control.GetGlobalRect().HasPoint(pointer);
    }

    private void PositionArrows()
    {
        if (_increase is null || _decrease is null) return;
        if (_selected < 0 || !_bounds[_selected].HasArea())
        {
            _increase.Hide();
            _decrease.Hide();
            return;
        }

        var bounds = _bounds[_selected];
        var mouse = GetLocalMousePosition();
        float x = bounds.GetCenter().X - 14;
        _increase.Position = new Vector2(x, Math.Max(0, bounds.Position.Y - 31));
        _decrease.Position = new Vector2(x, Math.Min(Size.Y - 26, bounds.End.Y + 5));
        bool near = bounds.Grow(40).HasPoint(mouse);
        _increase.Visible = near && Targets[_selected].CanIncrease;
        _decrease.Visible = near && Targets[_selected].CanDecrease;
    }

    public void AfterOverlayOpened() { }

    public void AfterOverlayShown()
    {
        Show();
        _back?.Enable();
    }

    public void AfterOverlayHidden()
    {
        RestoreBackstop();
        _back?.Disable();
        Hide();
    }

    public void AfterOverlayClosed()
    {
        _completion.TrySetResult(_result);
        QueueFree();
    }

    public override void _ExitTree()
    {
        RestoreBackstop();
        _completion.TrySetResult(_result);
        _mask?.Dispose();
    }

    private void Finish(int? index = null)
    {
        if (_completion.Task.IsCompleted || NOverlayStack.Instance is not { } overlays) return;
        if (index.HasValue && index.Value >= 0) _result = [index.Value];
        overlays.Remove(this);
    }
}
