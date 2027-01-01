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
// The blend is a child of the native portrait, so it is clipped by the portrait mask of the card's canvas group.
// Playtest 29: the portrait rendered mostly black. The shader multiplied the defense art by itself, because in Godot 4
// a canvas item's fragment COLOR already holds the texture's colour, and it sampled the offense art with a mipmap
// filter although the art has no mipmaps, which reads as black on some renderers. The shader now takes the node's
// own modulate from the vertex colour, samples both artworks with a plain linear filter, and the artworks have
// mipmaps (SuperpositionArtwork).
// Playtest 30: the sides are switched: the defense art and Skill half on the left, the offense art and Attack half on
// the right, and the plaque reads "Skill / Attack". Aiming at an enemy now slides the wave to the left, and aiming at
// the owner slides it to the right.
// Playtest 29: while the card shows both halves, the native type label reads "Attack / Skill" with its own font,
// size and outline, and the plaque is stretched sideways from its centre to fit it. This replaces the playtest 28
// diagonal split.
internal sealed partial class SuperpositionBlend : TextureRect
{
    private const string BlendName = "ChronoskimmerSuperpositionBlend";
    private const string PlaqueName = "ChronoskimmerSuperpositionPlaque";
    // Playtest 32-1: the slider moves faster, on a hyperbolic curve: quickly at first, slowing down as it nears the
    // edge it is going to. The share of the way still to go is 1 / (1 + SlideSharpness * t), shifted and scaled so it
    // reaches 0 after SlideSeconds. It starts at about 21 portrait widths per second; it used to move at a steady 2.2.
    private const float SlideSharpness = 16f;
    private const float SlideSeconds = 0.5f;

    private static readonly Shader WaveShader = new()
    {
        Code = """
            shader_type canvas_item;
            uniform sampler2D offense : filter_linear, repeat_disable;
            uniform sampler2D defense : filter_linear, repeat_disable;
            uniform float boundary = 0.5;
            uniform float amplitude = 0.035;
            uniform float speed = 0.35;
            uniform float feather = 0.004;
            varying vec4 tint;
            void vertex() {
                tint = COLOR;
            }
            void fragment() {
                // One period over the portrait's height, shifting upwards over time.
                float wave = amplitude * sin((UV.y + TIME * speed) * 6.28318530718);
                // The edge travels a little past both sides so the wave leaves no sliver at either end.
                float edge = mix(-2.0 * amplitude, 1.0 + 2.0 * amplitude, boundary) + wave;
                float left = 1.0 - smoothstep(edge - feather, edge + feather, UV.x);
                vec4 shield = texture(defense, UV);
                vec4 attack = texture(offense, UV);
                // Playtest 30: the defense art is on the left of the wave, the offense art on the right.
                COLOR = mix(attack, shield, left) * tint;
            }
            """
    };

    private Superposition? _card;
    private NCard? _node;
    private ShaderMaterial _material = null!;
    private float _boundary = 0.5f;
    private float _slideFrom = 0.5f;
    private float _slideTo = 0.5f;
    private float _slideTime = SlideSeconds;

    private static float Remaining(float time)
    {
        if (time >= SlideSeconds) return 0;
        float end = 1 / (1 + SlideSharpness * SlideSeconds);
        return (1 / (1 + SlideSharpness * time) - end) / (1 - end);
    }

    private static float TargetBoundary(SuperpositionArt art) => art switch
    {
        SuperpositionArt.Offense => 0f,
        SuperpositionArt.Defense => 1f,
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
        if (target != _slideTo)
        {
            _slideFrom = _boundary;
            _slideTo = target;
            _slideTime = 0;
        }
        _slideTime = Math.Min(SlideSeconds, _slideTime + (float)delta);
        _boundary = _slideTo + (_slideFrom - _slideTo) * Remaining(_slideTime);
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
                    TextureFilter = TextureFilterEnum.Linear,
                    _card = card,
                    _node = node,
                    _boundary = TargetBoundary(card.ShownArt),
                };
                existing._slideFrom = existing._slideTo = existing._boundary;
                existing._material = new ShaderMaterial { Shader = WaveShader };
                existing.Material = existing._material;
                existing.SetAnchorsPreset(LayoutPreset.FullRect);
                existing.OffsetLeft = existing.OffsetTop = existing.OffsetRight = existing.OffsetBottom = 0;
                portrait.AddChild(existing);
            }
            existing.Texture = defense;
            existing._material.SetShaderParameter("defense", defense);
            existing._material.SetShaderParameter("offense", offense);
            existing._material.SetShaderParameter("boundary", existing._boundary);
        }
        catch (Exception error)
        {
            MainFile.Logger.Warn($"Could not update Superposition's portrait blend: {error.Message}");
        }
    }

    private const string PlaqueSizeMeta = "chronoskimmer_plaque_size";

    private static string BothTypes()
        => $"{CardType.Skill.ToLocString().GetFormattedText()} / {CardType.Attack.ToLocString().GetFormattedText()}";

    private static void RefreshPlaque(NCard node, bool split)
    {
        try
        {
            var plaque = node._typePlaque;
            var label = node._typeLabel;
            if (plaque is null || label is null) return;
            // The playtest 28 diagonal overlay, if a pooled card node still has one.
            plaque.GetNodeOrNull<Control>(PlaqueName)?.QueueFree();
            label.SelfModulate = Colors.White;
            if (!split)
            {
                Restore(plaque, label);
                return;
            }
            string text = BothTypes();
            // The native label keeps its font, size, colour and outline; only its text changes.
            int size = label.GetThemeFontSize("font_size");
            if (label.Text != text) label.Text = text;
            if (label.GetThemeFont("font") is not { } font || size <= 0) return;
            float margin = NCard._typePlaqueXMargin;
            float needed = font.GetStringSize(text, HorizontalAlignment.Left, -1, size).X
                + 2 * Math.Max(0, margin) + label.GetThemeConstant("outline_size");
            Widen(plaque, needed);
            if (!plaque.IsAncestorOf(label)) Widen(label, needed);
        }
        catch (Exception error)
        {
            MainFile.Logger.Warn($"Could not update Superposition's type plaque: {error.Message}");
        }
    }

    // Stretches a control sideways about its centre to the given width, remembering its own size and place.
    private static void Widen(Control control, float width)
    {
        if (control.Size.X >= width - 0.5f) return;
        if (!control.HasMeta(PlaqueSizeMeta)) control.SetMeta(PlaqueSizeMeta, new Rect2(control.Position, control.Size));
        float grow = width - control.Size.X;
        control.Position = new Vector2(control.Position.X - grow / 2, control.Position.Y);
        control.Size = new Vector2(width, control.Size.Y);
    }

    private static void Restore(Control plaque, Label label)
    {
        foreach (var control in (Control[])[plaque, label])
        {
            if (!control.HasMeta(PlaqueSizeMeta)) continue;
            var rect = control.GetMeta(PlaqueSizeMeta).AsRect2();
            control.RemoveMeta(PlaqueSizeMeta);
            control.Size = rect.Size;
            control.Position = rect.Position;
        }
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

    // The game sets the plaque's size and place again from its label: the wider plaque is applied after it.
    [HarmonyPatch(typeof(NCard), nameof(NCard.UpdateTypePlaqueSizeAndPosition))]
    private static class AfterTypePlaqueSize
    {
        private static void Prefix(NCard __instance)
        {
            // The game's own sizing starts from the plaque as it was.
            if (__instance._typePlaque is { } plaque && __instance._typeLabel is { } label) Restore(plaque, label);
        }

        private static void Postfix(NCard __instance)
            => RefreshPlaque(__instance, __instance.Model is Superposition { ShownArt: SuperpositionArt.Split });
    }
}
