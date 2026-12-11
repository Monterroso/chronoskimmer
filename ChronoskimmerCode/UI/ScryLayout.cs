using Godot;
using MegaCrit.Sts2.Core.Nodes.Cards;

namespace Chronoskimmer.ChronoskimmerCode.UI;

internal static class ScryLayout
{
    private static readonly Shader CardFade = new()
    {
        Code = """
            shader_type canvas_item;
            render_mode unshaded;
            uniform sampler2D screen_texture : hint_screen_texture, repeat_disable, filter_nearest;
            uniform bool upper;
            void fragment() {
                vec4 cards = textureLod(screen_texture, SCREEN_UV, 0.0);
                if (cards.a > 0.0001) cards.rgb /= cards.a;
                float side = upper ? 0.5 - SCREEN_UV.y : SCREEN_UV.y - 0.5;
                cards.a *= smoothstep(0.0, 0.043, side);
                COLOR *= cards;
            }
            """
    };

    private static readonly Shader OuterShadow = new()
    {
        Code = """
            shader_type canvas_item;
            uniform bool upper;
            void fragment() {
                float edge = upper ? UV.y : 1.0 - UV.y;
                COLOR.a *= 1.0 - smoothstep(0.09, 0.19, edge);
            }
            """
    };

    internal static void MoveScrollbarLeft(NCardGrid grid)
    {
        var scrollbar = grid.GetNode<Control>("Scrollbar");
        scrollbar.SetAnchorAndOffset(Side.Left, 0, 30);
        scrollbar.SetAnchorAndOffset(Side.Right, 0, 80);
    }

    internal static void FadeAtSeam(NCardGrid grid, bool upper)
    {
        grid.ClipContents = true;
        MoveScrollbarLeft(grid);

        var border = grid.GetNode<TextureRect>("BorderGradient");
        var shadowMaterial = new ShaderMaterial { Shader = OuterShadow };
        shadowMaterial.SetShaderParameter("upper", upper);
        border.Material = shadowMaterial;
        border.MouseFilter = Control.MouseFilterEnum.Ignore;

        var content = grid.GetNode<Control>("%ScrollContainer");
        var groupMaterial = new ShaderMaterial { Shader = CardFade };
        groupMaterial.SetShaderParameter("upper", upper);
        var group = new CanvasGroup { Material = groupMaterial };
        var bounds = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        grid.AddChild(group);
        grid.MoveChild(group, 0);
        group.AddChild(bounds);
        var offsets = new Vector4(content.OffsetLeft, content.OffsetTop, content.OffsetRight, content.OffsetBottom);
        content.Reparent(bounds, false);
        content.OffsetLeft = offsets.X;
        content.OffsetTop = offsets.Y;
        content.OffsetRight = offsets.Z;
        content.OffsetBottom = offsets.W;
        grid.Resized += Fit;
        Fit();
        void Fit() => bounds.Size = grid.Size;
    }
}
