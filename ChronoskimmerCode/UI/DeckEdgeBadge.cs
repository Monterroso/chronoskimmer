using Godot;
using MegaCrit.Sts2.Core.Nodes.Cards;

namespace Chronoskimmer.ChronoskimmerCode.UI;

internal static class DeckEdgeBadge
{
    private static readonly Texture2D Top = GD.Load<Texture2D>("res://Chronoskimmer/images/scry/top.png");
    private static readonly Texture2D Bottom = GD.Load<Texture2D>("res://Chronoskimmer/images/scry/bottom.png");

    internal static void Set(NCard card, bool? bottom)
    {
        if (card.GetNodeOrNull<TextureRect>("%Frame") is not { } frame) return;
        var badge = frame.GetNodeOrNull<TextureRect>("ChronoskimmerEdge");
        if (badge is null)
        {
            if (!bottom.HasValue) return;
            badge = new TextureRect
            {
                Name = "ChronoskimmerEdge", MouseFilter = Control.MouseFilterEnum.Ignore,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, ZIndex = 3
            };
            frame.AddChild(badge);
        }
        float x = 0.01f * ChronoskimmerConfig.ScryIconHorizontalOffset;
        float y = 0.01f * ChronoskimmerConfig.ScryIconVerticalOffset;
        badge.SetAnchorAndOffset(Side.Left, 1 + x, -74);
        badge.SetAnchorAndOffset(Side.Right, 1 + x, -8);
        badge.SetAnchorAndOffset(Side.Top, y, 10);
        badge.SetAnchorAndOffset(Side.Bottom, y, 76);
        badge.Visible = bottom.HasValue;
        if (bottom.HasValue) badge.Texture = bottom.Value ? Bottom : Top;
    }
}
