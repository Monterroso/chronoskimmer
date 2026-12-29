using Chronoskimmer.ChronoskimmerCode.Cards;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards;

namespace Chronoskimmer.ChronoskimmerCode.UI;

// Playtest 28: Superposition's two artworks are separated by a vertical sine wave whose period is the portrait's
// height and which keeps shifting. Targeting slides the wave across the portrait, like a before/after image slider,
// instead of snapping to one artwork: towards the right when an enemy is aimed at (the offense art fills the
// portrait) and towards the left when the owner is (the defense art does). Untargeted, the wave sits in the middle.
// While the card shows both halves, the type plaque is split by a diagonal from its bottom left to its top right
// corner, with "Attack" on the left and "Skill" on the right, so the plaque keeps its usual size.
// The blend is a child of the native portrait, so it is clipped by the portrait mask of the card's canvas group.
internal sealed partial class SuperpositionBlend : TextureRect
{
    private const string BlendName = "ChronoskimmerSuperpositionBlend";
    private const string PlaqueName = "ChronoskimmerSuperpositionPlaque";
    // Share of the portrait width the slider moves per second.
    private const float SlideSpeed = 2.2f;

    private static readonly Shader WaveShader = new()
    {
        Code = """
            shader_type canvas_item;
            uniform sampler2D offense : filter_linear_mipmap;
            uniform float boundary = 0.5;
            uniform float amplitude = 0.035;
            uniform float speed = 0.35;
            uniform float feather = 0.004;
            void fragment() {
                // One period over the portrait's height, shifting upwards over time.
                float wave = amplitude * sin((UV.y + TIME * speed) * 6.28318530718);
                // The edge travels a little past both sides so the wave leaves no sliver at either end.
                float edge = mix(-2.0 * amplitude, 1.0 + 2.0 * amplitude, boundary) + wave;
                float left = 1.0 - smoothstep(edge - feather, edge + feather, UV.x);
                vec4 defense = texture(TEXTURE, UV);
                vec4 attack = texture(offense, UV);
                COLOR = mix(defense, attack, left) * COLOR;
            }
            """
    };

    private Superposition? _card;
    private NCard? _node;
    private ShaderMaterial _material = null!;
    private float _boundary = 0.5f;

    private static float TargetBoundary(SuperpositionArt art) => art switch
    {
        SuperpositionArt.Offense => 1f,
        SuperpositionArt.Defense => 0f,
        _ => 0.5f,
    };

    public override void _Process(double delta)
    {
        if (_card is null || _node is null || !IsInstanceValid(_node) || _node.Model != _card)
        {
            QueueFree();
            return;
        }
        float target = TargetBoundary(_card.ShownArt);
        _boundary = Mathf.MoveToward(_boundary, target, (float)delta * SlideSpeed);
        _material.SetShaderParameter("boundary", _boundary);
    }

    // Adds, updates or removes the blend and the split plaque on a card node. Card nodes are pooled, so a node that
    // shows another card loses them.
    internal static void Refresh(NCard node)
    {
        try
        {
            var portrait = node._portrait;
            var existing = portrait?.GetNodeOrNull<SuperpositionBlend>(BlendName);
            if (node.Model is not Superposition card || portrait is null)
            {
                existing?.QueueFree();
                RefreshPlaque(node, split: false);
                return;
            }
            RefreshPlaque(node, card.ShownArt == SuperpositionArt.Split);
            if (SuperpositionArtwork.Art(SuperpositionArt.Defense) is not { } defense
                || SuperpositionArtwork.Art(SuperpositionArt.Offense) is not { } offense) return;
            if (existing is null || existing._card != card)
            {
                existing?.QueueFree();
                existing = new SuperpositionBlend
                {
                    Name = BlendName,
                    MouseFilter = MouseFilterEnum.Ignore,
                    ExpandMode = ExpandModeEnum.IgnoreSize,
                    StretchMode = StretchModeEnum.Scale,
                    _card = card,
                    _node = node,
                    _boundary = TargetBoundary(card.ShownArt),
                };
                existing._material = new ShaderMaterial { Shader = WaveShader };
                existing.Material = existing._material;
                existing.SetAnchorsPreset(LayoutPreset.FullRect);
                existing.OffsetLeft = existing.OffsetTop = existing.OffsetRight = existing.OffsetBottom = 0;
                portrait.AddChild(existing);
            }
            existing.Texture = defense;
            existing._material.SetShaderParameter("offense", offense);
            existing._material.SetShaderParameter("boundary", existing._boundary);
        }
        catch (Exception error)
        {
            MainFile.Logger.Warn($"Could not update Superposition's portrait blend: {error.Message}");
        }
    }

    private static void RefreshPlaque(NCard node, bool split)
    {
        var plaque = node._typePlaque;
        var label = node._typeLabel;
        if (plaque is null || label is null) return;
        var existing = plaque.GetNodeOrNull<Control>(PlaqueName);
        if (!split)
        {
            existing?.QueueFree();
            label.SelfModulate = Colors.White;
            return;
        }
        label.SelfModulate = Colors.Transparent;
        if (existing is not null) return;

        var overlay = new Control { Name = PlaqueName, MouseFilter = Control.MouseFilterEnum.Ignore };
        overlay.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        overlay.OffsetLeft = overlay.OffsetTop = overlay.OffsetRight = overlay.OffsetBottom = 0;
        var font = label.GetThemeFont("font");
        int size = Math.Max(8, (int)(label.GetThemeFontSize("font_size") * 0.62f));
        var color = label.GetThemeColor("font_color");
        var outline = label.GetThemeColor("font_outline_color");
        int outlineSize = Math.Max(1, label.GetThemeConstant("outline_size") / 2);

        Label Half(string text, bool left)
        {
            var half = new Label
            {
                Text = text,
                MouseFilter = Control.MouseFilterEnum.Ignore,
                HorizontalAlignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Right,
                VerticalAlignment = left ? VerticalAlignment.Top : VerticalAlignment.Bottom,
            };
            if (font is not null) half.AddThemeFontOverride("font", font);
            half.AddThemeFontSizeOverride("font_size", size);
            half.AddThemeColorOverride("font_color", color);
            half.AddThemeColorOverride("font_outline_color", outline);
            half.AddThemeConstantOverride("outline_size", outlineSize);
            half.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            half.OffsetLeft = left ? 5 : 0;
            half.OffsetRight = left ? 0 : -5;
            half.OffsetTop = 1;
            half.OffsetBottom = -1;
            return half;
        }

        var line = new Line2D { Width = 1.5f, DefaultColor = color, Antialiased = true };
        overlay.AddChild(Half(CardType.Attack.ToLocString().GetFormattedText(), left: true));
        overlay.AddChild(Half(CardType.Skill.ToLocString().GetFormattedText(), left: false));
        overlay.AddChild(line);
        // The diagonal follows the plaque's size, which the game sets from the label text.
        void Place()
        {
            if (!GodotObject.IsInstanceValid(line)) return;
            var area = overlay.Size;
            line.Points = [new Vector2(3, area.Y - 3), new Vector2(area.X - 3, 3)];
        }
        overlay.Resized += Place;
        plaque.AddChild(overlay);
        Place();
    }

    [HarmonyPatch(typeof(NCard), nameof(NCard.UpdatePortrait))]
    private static class AfterPortrait
    {
        private static void Postfix(NCard __instance) => Refresh(__instance);
    }

    [HarmonyPatch(typeof(NCard), nameof(NCard.UpdateTypePlaque))]
    private static class AfterTypePlaque
    {
        private static void Postfix(NCard __instance) => Refresh(__instance);
    }
}
