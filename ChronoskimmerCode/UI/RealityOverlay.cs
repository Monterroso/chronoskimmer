using Godot;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Combat;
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
            void fragment() {
                vec3 original = texture(screen_texture, SCREEN_UV).rgb;
                float gray = dot(original, vec3(0.299, 0.587, 0.114));
                vec2 mask = texture(glow_mask, SCREEN_UV).rg;
                vec3 backdrop = vec3(gray * 0.57) + vec3(0.37, 0.81, 1.0) * mask.r;
                // Sample the original glyph at its drawn coordinates, over the halo.
                float ink = smoothstep(0.76, 0.98, max(original.r, max(original.g, original.b))) * mask.g;
                COLOR = vec4(mix(backdrop, vec3(0.56, 0.94, 1.0), ink), 1.0);
            }
            """
    };

    private readonly TaskCompletionSource<List<int>> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private List<int> _result = [];
    private Rect2[] _bounds = [];
    private Rect2I[] _maskRects = [];
    private bool[] _covered = [];
    private Vector2 _glowPointer = new(float.NaN, float.NaN);
    private Image? _mask;
    private byte[] _maskPixels = [];
    private ImageTexture? _maskTexture;
    private ShaderMaterial _material = null!;
    private GlyphCopy _glyphCopy = null!;
    private NBackButton? _back;
    private NPeekButton? _peek;
    private NCombatPilesContainer? _peekPiles;
    private Control? _combatBackstop;
    private MouseFilterEnum _previousMouseFilter;
    private NGoldArrowButton? _increase;
    private NGoldArrowButton? _decrease;
    private int _pressedArrow = -1;
    private int _selected = -1;

    internal Player Player { get; init; } = null!;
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
        AddChild(new BackBufferCopy { CopyMode = BackBufferCopy.CopyModeEnum.Viewport, ZIndex = 190 });
        var shade = new ColorRect { MouseFilter = MouseFilterEnum.Ignore, Material = _material, ZIndex = 191 };
        AddChild(shade);
        shade.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _glyphCopy = new GlyphCopy { ZIndex = 192, Targets = Targets, Bounds = () => _bounds };
        AddChild(_glyphCopy);
        _bounds = new Rect2[Targets.Count];
        _maskRects = new Rect2I[Targets.Count];
        _covered = new bool[Targets.Count];
        _back = PreloadManager.Cache.GetScene(SceneHelper.GetScenePath("ui/back_button")).Instantiate<NBackButton>();
        AddChild(_back);
        _back.ZIndex = 193;
        _back.Released += _ => Finish();
        _peek = PreloadManager.Cache.GetScene(SceneHelper.GetScenePath("combat/peek_button")).Instantiate<NPeekButton>();
        AddChild(_peek);
        _peek.ZIndex = 193;
        _peek.SetAnchorAndOffset(Side.Left, 0, 100);
        _peek.SetAnchorAndOffset(Side.Right, 0, 228);
        _peek.SetAnchorAndOffset(Side.Top, 0.5f, -64);
        _peek.SetAnchorAndOffset(Side.Bottom, 0.5f, 64);
        _peek.AddTargets(shade, _back, _glyphCopy);
        _peekPiles = PreloadManager.Cache.GetScene(SceneHelper.GetScenePath("combat/combat_piles_container"))
            .Instantiate<NCombatPilesContainer>();
        AddChild(_peekPiles);
        _peekPiles.Initialize(Player);
        _peekPiles.Disable();
        _peekPiles.Hide();
        _peek.Toggled += button =>
        {
            if (_peekPiles is { } piles)
            {
                piles.Visible = button.IsPeeking;
                if (button.IsPeeking) piles.Enable();
                else piles.Disable();
            }
            Select(-1);
            _pressedArrow = -1;
            PositionArrows();
        };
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
        if (_peek?.IsPeeking != true) UpdateTargets();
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
            _maskPixels = new byte[dimensions.X * dimensions.Y * 2];
            _mask = Image.CreateEmpty(dimensions.X, dimensions.Y, false, Image.Format.Rg8);
            _maskTexture = ImageTexture.CreateFromImage(_mask);
            _material.SetShaderParameter("glow_mask", _maskTexture);
        }

        var pointer = GetLocalMousePosition();
        changed |= pointer != _glowPointer;
        _glowPointer = pointer;
        var covers = HandCardRects();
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
                    bounds = new Rect2(globalRect.Position - GlobalPosition, globalRect.Size);
            }

            changed |= bounds != _bounds[index];
            _bounds[index] = bounds;
            // A number under a card in hand stays hidden, so its glow and glyph highlight are not drawn.
            bool covered = target.Card is null && bounds.HasArea()
                && covers.Any(cover => cover.HasPoint(bounds.GetCenter() + GlobalPosition));
            changed |= covered != _covered[index];
            _covered[index] = covered;
            float radius = Radius(bounds);
            var glow = bounds.HasArea() ? new Rect2(bounds.GetCenter() - Vector2.One * radius, Vector2.One * radius * 2) : default;
            _maskRects[index] = new Rect2I((Vector2I)(glow.Position / 4), (Vector2I)(glow.Size / 4) + Vector2I.One)
                .Intersection(new Rect2I(Vector2I.Zero, dimensions));
        }

        if (changed)
        {
            Array.Clear(_maskPixels);
            for (int index = 0; index < _maskRects.Length; index++)
            {
                var region = _maskRects[index];
                if (!region.HasArea() || _covered[index]) continue;
                var core = _bounds[index];
                var center = core.GetCenter();
                float radius = Radius(core);
                for (int y = region.Position.Y; y < region.End.Y; y++)
                for (int x = region.Position.X; x < region.End.X; x++)
                {
                    var point = new Vector2(x * 4 + 2, y * 4 + 2);
                    float halo = 1 - Mathf.SmoothStep(0, radius, point.DistanceTo(center));
                    float cursor = 1 - Mathf.SmoothStep(0, 76, point.DistanceTo(pointer));
                    int pixel = (y * dimensions.X + x) * 2;
                    _maskPixels[pixel] = Math.Max(_maskPixels[pixel],
                        (byte)Mathf.RoundToInt(255 * halo * (0.19f + 0.38f * cursor)));
                    if (Targets[index].Variable is null)
                    {
                        var relative = (point - center) / (core.Size * 0.72f + Vector2.One * 3);
                        byte textMask = (byte)Mathf.RoundToInt(255 * (1 - Mathf.SmoothStep(0.7f, 1.2f, relative.Length())));
                        _maskPixels[pixel + 1] = Math.Max(_maskPixels[pixel + 1], textMask);
                    }
                }
            }
            _mask!.SetData(dimensions.X, dimensions.Y, false, Image.Format.Rg8, _maskPixels);
            _maskTexture!.Update(_mask);
        }
        _glyphCopy.QueueRedraw();
        PositionArrows();
    }

    private static Rect2[] HandCardRects()
        => NPlayerHand.Instance is { } hand && hand.IsVisibleInTree()
            ? hand.Holders.Select(holder => holder.CardNode?.GetNodeOrNull<Control>("%Frame"))
                .Where(frame => frame is not null && GodotObject.IsInstanceValid(frame) && frame.IsVisibleInTree())
                .Select(frame => frame!.GetGlobalRect()).ToArray()
            : [];

    private static float Radius(Rect2 bounds) => bounds.HasArea() ? 7f * Mathf.Sqrt(Math.Max(bounds.Size.X, bounds.Size.Y)) : 0;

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
        if (_peek?.IsPeeking == true || Contains(_peek, pointer) || Contains(_back, pointer)) return;
        if (button.ButtonIndex != MouseButton.Left && button.ButtonIndex != MouseButton.Right) return;
        GetViewport().SetInputAsHandled();
        if (button.ButtonIndex == MouseButton.Right)
        {
            if (button.Pressed)
            {
                Select(-1);
                _pressedArrow = -1;
                PositionArrows();
            }
            return;
        }

        int arrow = Contains(_increase, pointer) ? 1 : Contains(_decrease, pointer) ? 0 : -1;
        if (!button.Pressed)
        {
            if (arrow >= 0 && arrow == _pressedArrow && _selected >= 0) Finish(_selected * 2 + arrow);
            _pressedArrow = -1;
            return;
        }
        if (arrow >= 0)
        {
            _pressedArrow = arrow;
            return;
        }

        int target = FindTarget(GetLocalMousePosition());
        if (target < 0 || target == _selected)
        {
            Select(-1);
            PositionArrows();
            return;
        }
        Select(target);
        if (_increase is null)
        {
            using var arrows = new NativeArrows();
            _increase = arrows.Add(this, forward: true, "Increase by 1", () => Finish(_selected * 2 + 1));
            _decrease = arrows.Add(this, forward: false, "Decrease by 1", () => Finish(_selected * 2));
            _increase.ZIndex = 193;
            _decrease.ZIndex = 193;
            MakePointerTransparent(_increase);
            MakePointerTransparent(_decrease);
        }
        PositionArrows();
    }

    private void Select(int target)
    {
        _selected = target;
        RealityCardPin.Select(target >= 0 ? Targets[target].Card : null);
    }

    private static bool Contains(Control? control, Vector2 point)
        => control is not null && control.IsVisibleInTree() && control.GetGlobalRect().HasPoint(point);

    private static void MakePointerTransparent(Control control)
    {
        control.MouseFilter = MouseFilterEnum.Ignore;
        foreach (var child in control.GetChildren().OfType<Control>()) MakePointerTransparent(child);
    }

    private void PositionArrows()
    {
        if (_increase is null || _decrease is null) return;
        if (_peek?.IsPeeking == true || _selected < 0 || !_bounds[_selected].HasArea())
        {
            _increase.Hide();
            _decrease.Hide();
            return;
        }

        var bounds = _bounds[_selected];
        var mouse = GetLocalMousePosition();
        float margin = bounds.Size.Y * 0.15f;
        _increase.Position = new Vector2(bounds.GetCenter().X - _increase.Size.X / 2,
            Math.Max(0, bounds.Position.Y - _increase.Size.Y - margin));
        _decrease.Position = new Vector2(bounds.GetCenter().X - _decrease.Size.X / 2,
            Math.Min(Size.Y - _decrease.Size.Y, bounds.End.Y + margin));
        bool near = Targets[_selected].Card is not null || bounds.Grow(52).HasPoint(mouse) || _pressedArrow >= 0;
        _increase.Visible = near && Targets[_selected].CanIncrease;
        _decrease.Visible = near && Targets[_selected].CanDecrease;
    }

    public void AfterOverlayOpened() { }

    public void AfterOverlayShown()
    {
        Show();
        _back?.Enable();
        _peek?.Enable();
    }

    public void AfterOverlayHidden()
    {
        Select(-1);
        RestoreBackstop();
        _back?.Disable();
        _peek?.Disable();
        Hide();
    }

    public void AfterOverlayClosed()
    {
        _peek?.SetPeeking(false);
        _completion.TrySetResult(_result);
        QueueFree();
    }

    public override void _ExitTree()
    {
        Select(-1);
        RestoreBackstop();
        _completion.TrySetResult(_result);
        _mask?.Dispose();
    }

    private sealed partial class GlyphCopy : Control
    {
        internal required IReadOnlyList<RealitySelection.Target> Targets { get; init; }
        internal required Func<Rect2[]> Bounds { get; init; }

        public override void _Ready() => MouseFilter = MouseFilterEnum.Ignore;

        public override void _Draw()
        {
            var bounds = Bounds();
            var server = TextServerManager.GetPrimaryInterface();
            var toLocal = GetGlobalTransformWithCanvas().AffineInverse();
            for (int i = 0; i < bounds.Length; i++)
            {
                if (!bounds[i].HasArea() || Targets[i] is not { Card: { } card, Variable: { } variable }) continue;
                var (transform, glyphs) = RealityCardNumbers.GetGlyphs(card, variable);
                DrawSetTransformMatrix(toLocal * transform);
                foreach (var glyph in glyphs)
                    server.FontDrawGlyph(glyph.Font, GetCanvasItem(), glyph.Size, glyph.Baseline, glyph.Index,
                        new Color(0.56f, 0.94f, 1.0f));
            }
        }
    }

    private void Finish(int? index = null)
    {
        if (_completion.Task.IsCompleted || NOverlayStack.Instance is not { } overlays) return;
        if (index.HasValue && index.Value >= 0) _result = [index.Value];
        overlays.Remove(this);
    }
}
