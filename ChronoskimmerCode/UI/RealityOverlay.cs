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
    private static readonly Shader Grayscale = new()
    {
        Code = """
            shader_type canvas_item;
            uniform sampler2D screen_texture : hint_screen_texture, repeat_disable, filter_nearest;
            uniform sampler2D glow_mask : repeat_disable, filter_linear;
            void fragment() {
                vec3 original = texture(screen_texture, SCREEN_UV).rgb;
                float gray = dot(original, vec3(0.299, 0.587, 0.114));
                float inside = texture(glow_mask, UV).r;
                vec2 spread = SCREEN_PIXEL_SIZE * 7.0;
                float glow = texture(glow_mask, UV + vec2(spread.x, 0.0)).r
                           + texture(glow_mask, UV - vec2(spread.x, 0.0)).r
                           + texture(glow_mask, UV + vec2(0.0, spread.y)).r
                           + texture(glow_mask, UV - vec2(0.0, spread.y)).r;
                vec3 emphasized = max(original, vec3(gray)) * (1.0 + inside * 0.35);
                vec3 result = mix(vec3(gray * 0.57), emphasized, smoothstep(0.0, 0.44, inside));
                result += vec3(1.0, 0.77, 0.28) * glow * 0.09;
                COLOR = vec4(result, 1.0);
            }
            """
    };

    private readonly TaskCompletionSource<List<int>> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly List<(int Index, Control Anchor, bool Fallback)> _anchors = [];
    private List<int> _result = [];
    private Rect2[] _bounds = [];
    private Rect2I[] _maskRects = [];
    private Image? _mask;
    private ImageTexture? _maskTexture;
    private ShaderMaterial _material = null!;
    private NBackButton? _back;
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
        MouseFilter = MouseFilterEnum.Stop;
        _material = new ShaderMaterial { Shader = Grayscale };
        var shade = new ColorRect { MouseFilter = MouseFilterEnum.Ignore, Material = _material };
        AddChild(shade);
        shade.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        for (int index = 0; index < Targets.Count; index++)
        {
            var target = Targets[index];
            if (!target.CanDecrease && !target.CanIncrease) continue;
            if (target.Anchor is { } anchor && GodotObject.IsInstanceValid(anchor) && anchor.IsVisibleInTree()
                && _anchors.All(item => item.Anchor != anchor))
            {
                _anchors.Add((index, anchor, false));
                continue;
            }

            // Some rules have no numeral on the combat HUD, such as zero Block.
            var label = new MegaLabel { HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = MouseFilterEnum.Ignore };
            label.AddThemeColorOverride("font_color", Colors.Gold);
            label.AddThemeColorOverride("font_outline_color", Colors.Black);
            label.AddThemeConstantOverride("outline_size", 4);
            AddChild(label);
            label.SetTextAutoSize($"{target.Label}  {target.Value}");
            _anchors.Add((index, label, true));
        }

        _bounds = new Rect2[Targets.Count];
        _maskRects = new Rect2I[Targets.Count];
        _back = PreloadManager.Cache.GetScene(SceneHelper.GetScenePath("ui/back_button")).Instantiate<NBackButton>();
        AddChild(_back);
        _back.Released += _ => Finish();
        UpdateTargets();
    }

    public override void _Process(double delta) => UpdateTargets();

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

        // Put targets without native numerals in unused space at the right edge.
        float fallbackY = 95;
        foreach (var (index, anchor, fallback) in _anchors)
        {
            Rect2 bounds = default;
            if (GodotObject.IsInstanceValid(anchor) && anchor.IsVisibleInTree())
            {
                if (fallback)
                {
                    anchor.Size = anchor.GetCombinedMinimumSize();
                    anchor.Position = new Vector2(Math.Max(10, Size.X - anchor.Size.X - 22), fallbackY);
                    fallbackY += anchor.Size.Y + 7;
                }
                bounds = new Rect2(anchor.GlobalPosition - GlobalPosition, anchor.GetGlobalRect().Size).Grow(5);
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

    private int FindTarget(Vector2 mouse)
    {
        int closest = -1;
        float distance = float.MaxValue;
        foreach (var (index, _, _) in _anchors)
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

    public override void _GuiInput(InputEvent input)
    {
        if (input is not InputEventMouseButton { Pressed: true } button) return;
        if (button.ButtonIndex == MouseButton.Right)
        {
            _selected = -1;
            PositionArrows();
            AcceptEvent();
        }
        else if (button.ButtonIndex == MouseButton.Left)
        {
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
            AcceptEvent();
        }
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
