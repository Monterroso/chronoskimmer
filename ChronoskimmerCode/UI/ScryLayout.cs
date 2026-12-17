using Godot;
using HarmonyLib;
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

    private static readonly Func<NCardGrid, int> Columns =
        AccessTools.MethodDelegate<Func<NCardGrid, int>>(AccessTools.PropertyGetter(typeof(NCardGrid), "Columns"));
    private static readonly AccessTools.FieldRef<NCardGrid, Vector2> CardSize =
        AccessTools.FieldRefAccess<NCardGrid, Vector2>("_cardSize");

    internal static void PositionSeam(NCardGrid upper, NCardGrid lower, int cards)
    {
        float height = upper.GetParent<Control>().Size.Y;
        if (height <= 0) return;
        int columns = Columns(upper);
        float position = upper.Position.Y + upper.YOffset + 80 + 40 + 1.5f * CardSize(upper).Y;
        float seam = columns > 0 && cards > columns ? Mathf.Clamp(position / height, 0.5f, 0.94f) : 0.5f;
        if (Mathf.IsEqualApprox(upper.AnchorBottom, seam) && Mathf.IsEqualApprox(lower.AnchorTop, seam)) return;
        upper.SetAnchorAndOffset(Side.Bottom, seam, 0);
        lower.SetAnchorAndOffset(Side.Top, seam, 0);
    }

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

}
