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
        var card = grid.CurrentlyDisplayedCardHolders.FirstOrDefault()?.CardNode;
        if (card is null || grid.GetGlobalTransformWithCanvas().Scale.Y <= 0) return;
        float cardHeight = card.GetGlobalRect().Size.Y / grid.GetGlobalTransformWithCanvas().Scale.Y;
        if (cardHeight <= 0) return;
        scrollbar.SetAnchorAndOffset(Side.Top, 0.5f, -cardHeight / 2);
        scrollbar.SetAnchorAndOffset(Side.Bottom, 0.5f, cardHeight / 2);
    }

    internal static void ClipAtSeam(NCardGrid grid, bool upper)
    {
        grid.ClipContents = true;
        var scrollbar = grid.GetNode<Control>("Scrollbar");
        if (!upper)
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
        if (upper) InsetScrollbar(grid);
        var area = grid.GetGlobalRect();
        float edge = upper ? area.End.Y : area.Position.Y;
        foreach (var holder in grid.CurrentlyDisplayedCardHolders)
        {
            if (holder.CardNode is not { } visual) continue;
            var bounds = visual.GetGlobalRect();
            float distance = upper ? edge - bounds.End.Y : bounds.Position.Y - edge;
            var color = holder.Modulate;
            color.A = Mathf.SmoothStep(-bounds.Size.Y * 0.55f, 35, distance);
            holder.Modulate = color;
        }
    }
}
