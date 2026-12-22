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
        // Scry refreshes every frame. Re-anchoring an unchanged badge invalidates the card layout.
        var state = new Vector3(x, y, bottom is null ? 0 : bottom.Value ? 2 : 1);
        if (badge.HasMeta("chronoskimmer_state") && badge.GetMeta("chronoskimmer_state").AsVector3() == state) return;
        badge.SetMeta("chronoskimmer_state", state);
        // Move both anchors together so Godot never clamps the near edge against the old far edge.
        badge.SetAnchor(Side.Right, 1 + x, keepOffset: false, pushOppositeAnchor: true);
        badge.SetAnchor(Side.Left, 1 + x, keepOffset: false, pushOppositeAnchor: true);
        badge.SetAnchor(Side.Bottom, y, keepOffset: false, pushOppositeAnchor: true);
        badge.SetAnchor(Side.Top, y, keepOffset: false, pushOppositeAnchor: true);
        badge.OffsetLeft = -74;
        badge.OffsetRight = -8;
        badge.OffsetTop = 48;
        badge.OffsetBottom = 114;
        badge.Visible = bottom.HasValue;
        if (bottom.HasValue) badge.Texture = bottom.Value ? Bottom : Top;
    }
}
