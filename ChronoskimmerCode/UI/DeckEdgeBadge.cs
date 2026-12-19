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
        badge.Visible = bottom.HasValue;
        if (!bottom.HasValue) return;
        badge.Texture = bottom.Value ? Bottom : Top;
        // Offsets are a percentage of the card scene size, not the frame's local pixels.
        var cardSize = card.Size.X > 0 && card.Size.Y > 0 ? card.Size : frame.Size;
        float size = cardSize.X * 0.157f;
        float marginX = cardSize.X * 0.02f;
        float marginY = cardSize.Y * 0.02f;
        float offsetX = cardSize.X * (bottom.Value ? ChronoskimmerConfig.ScryBottomOffsetX : ChronoskimmerConfig.ScryTopOffsetX) / 100f;
        float offsetY = cardSize.Y * (bottom.Value ? ChronoskimmerConfig.ScryBottomOffsetY : ChronoskimmerConfig.ScryTopOffsetY) / 100f;
        badge.SetAnchorAndOffset(Side.Left, 1, -marginX - size + offsetX);
        badge.SetAnchorAndOffset(Side.Right, 1, -marginX + offsetX);
        badge.SetAnchorAndOffset(Side.Top, 0, marginY + offsetY);
        badge.SetAnchorAndOffset(Side.Bottom, 0, marginY + size + offsetY);
    }
}
