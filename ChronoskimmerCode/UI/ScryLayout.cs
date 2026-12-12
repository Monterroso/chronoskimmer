using Godot;
using MegaCrit.Sts2.Core.Nodes.Cards;

namespace Chronoskimmer.ChronoskimmerCode.UI;

internal static class ScryLayout
{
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

    internal static void InsetScrollbar(NCardGrid grid)
    {
        var scrollbar = grid.GetNode<Control>("Scrollbar");
        scrollbar.SetAnchorAndOffset(Side.Left, 1, -255);
        scrollbar.SetAnchorAndOffset(Side.Right, 1, -205);
    }

    internal static void ClipAtSeam(NCardGrid grid, bool upper)
    {
        grid.ClipContents = true;
        var scrollbar = grid.GetNode<Control>("Scrollbar");
        if (upper)
        {
            scrollbar.OffsetTop = 14;
            scrollbar.OffsetBottom = -14;
        }
        else
        {
            // CardGrid updates this from its content size. Wheel input belongs to the grid.
            scrollbar.VisibilityChanged += () => { if (scrollbar.Visible) scrollbar.Hide(); };
            scrollbar.Hide();
        }
        var border = grid.GetNode<TextureRect>("BorderGradient");
        var shadow = new ShaderMaterial { Shader = OuterShadow };
        shadow.SetShaderParameter("upper", upper);
        border.Material = shadow;
        border.MouseFilter = Control.MouseFilterEnum.Ignore;
    }

    internal static void FadeCards(NCardGrid grid, bool upper)
    {
        var area = grid.GetGlobalRect();
        float edge = upper ? area.End.Y : area.Position.Y;
        foreach (var holder in grid.CurrentlyDisplayedCardHolders)
        {
            if (holder.CardNode is not { } visual) continue;
            var bounds = visual.GetGlobalRect();
            float distance = upper ? edge - bounds.GetCenter().Y : bounds.GetCenter().Y - edge;
            var color = holder.Modulate;
            color.A = Mathf.SmoothStep(-bounds.Size.Y / 2, bounds.Size.Y / 2 + 28, distance);
            holder.Modulate = color;
        }
    }
}
