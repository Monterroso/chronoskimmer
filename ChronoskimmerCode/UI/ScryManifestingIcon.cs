using Chronoskimmer.ChronoskimmerCode.Powers;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;

namespace Chronoskimmer.ChronoskimmerCode.UI;

// Playtest 31: while Manifesting will draw when this Scry ends (the first Scry of the turn), its status effect icon
// blinks under the first card of the Scry screen, the card it will draw. A card marked for discard isn't drawn, so the
// icon moves to the first card that is kept. With more than one card to draw (an upgraded copy, or several copies),
// the number of cards is shown on the icon, as on the status effect under the player.
internal sealed class ScryManifestingIcon
{
    private const float Size = 72;
    private const float BlinkHz = 1f;
    private TextureRect? _icon;
    private Label? _count;

    internal static MomentaryInsightPower? Trigger()
    {
        try
        {
            if (CombatManager.Instance is not { IsInProgress: true } manager
                || manager.DebugOnlyGetState() is not { } combat || LocalContext.GetMe(combat) is not { } me) return null;
            return me.Creature.GetPower<MomentaryInsightPower>() is { WillTrigger: true } power ? power : null;
        }
        catch { return null; }
    }

    // Shows the icon under the holder's card, or hides it when holder is null.
    internal void Update(Control screen, NGridCardHolder? holder, MomentaryInsightPower? power)
    {
        if (holder?.CardNode is not { } card || !GodotObject.IsInstanceValid(card) || power is null)
        {
            if (_icon is not null && GodotObject.IsInstanceValid(_icon) && _icon.Visible) _icon.Visible = false;
            return;
        }
        if (_icon is null || !GodotObject.IsInstanceValid(_icon))
        {
            _icon = new TextureRect
            {
                Name = "ChronoskimmerManifesting", MouseFilter = Control.MouseFilterEnum.Ignore,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, ZIndex = 110,
                Size = new Vector2(Size, Size)
            };
            _count = new Label
            {
                MouseFilter = Control.MouseFilterEnum.Ignore, HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom, Size = new Vector2(Size, Size)
            };
            _count.AddThemeFontSizeOverride("font_size", 30);
            _count.AddThemeColorOverride("font_color", Colors.White);
            _count.AddThemeColorOverride("font_outline_color", new Color(0.1f, 0.05f, 0.1f));
            _count.AddThemeConstantOverride("outline_size", 10);
            _icon.AddChild(_count);
            screen.AddChild(_icon);
        }
        if (_icon.Texture != power.Icon) _icon.Texture = power.Icon;
        string count = power.Amount > 1 ? power.Amount.ToString() : "";
        if (_count is not null && _count.Text != count) _count.Text = count;
        if (!_icon.Visible) _icon.Visible = true;

        // Centred under the card frame, at the card's scale.
        var transform = card.GetGlobalTransform();
        float scale = Math.Max(0.2f, transform.Scale.X);
        Vector2 bottom = card.GetNodeOrNull<Control>("%Frame") is { } frame && frame.Size.Y > 1
            ? frame.GetGlobalTransform() * new Vector2(frame.Size.X / 2, frame.Size.Y)
            : transform * new Vector2(0, NCard.defaultSize.Y / 2);
        _icon.Scale = new Vector2(scale, scale);
        _icon.GlobalPosition = bottom + new Vector2(-Size / 2, 6) * scale;
        double seconds = Time.GetTicksMsec() / 1000.0;
        float alpha = 0.35f + 0.65f * (0.5f + 0.5f * MathF.Cos((float)(seconds * BlinkHz * Math.Tau)));
        _icon.Modulate = new Color(1, 1, 1, alpha);
    }

    internal void Clear()
    {
        if (_icon is not null && GodotObject.IsInstanceValid(_icon)) _icon.QueueFree();
        _icon = null;
        _count = null;
    }
}
