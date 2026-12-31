using Chronoskimmer.ChronoskimmerCode.Powers;
using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;

namespace Chronoskimmer.ChronoskimmerCode.UI;

// Playtest 31: while Carpe Diem is in play, its status effect icon blinks beside the topdeck preview (the card it will
// exhaust at the end of the turn), as On a Timer's status blinks when it is about to be drawn. With 2 or more Carpe
// Diem in play, the icon shows their number, the same number as the status effect under the player.
internal sealed partial class CarpeDiemBadge : Control
{
    private const float IconSize = 64;
    private const float BlinkHz = 1f;
    private Player? _player;
    private Func<NHandCardHolder?>? _top;
    private TextureRect? _icon;
    private Label? _count;

    internal static CarpeDiemBadge Create(Player player, Func<NHandCardHolder?> top)
    {
        var badge = new CarpeDiemBadge
        {
            Name = "ChronoskimmerCarpeDiem", MouseFilter = MouseFilterEnum.Ignore, ZIndex = 5,
            _player = player, _top = top
        };
        badge._icon = new TextureRect
        {
            MouseFilter = MouseFilterEnum.Ignore, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, Size = new Vector2(IconSize, IconSize)
        };
        badge._count = new Label
        {
            MouseFilter = MouseFilterEnum.Ignore, HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom, Size = new Vector2(IconSize, IconSize)
        };
        badge._count.AddThemeFontSizeOverride("font_size", 28);
        badge._count.AddThemeColorOverride("font_color", Colors.White);
        badge._count.AddThemeColorOverride("font_outline_color", new Color(0.1f, 0.05f, 0.1f));
        badge._count.AddThemeConstantOverride("outline_size", 10);
        badge._icon.AddChild(badge._count);
        badge.AddChild(badge._icon);
        badge.Visible = false;
        return badge;
    }

    public override void _Process(double delta)
    {
        try { Refresh(); }
        catch (Exception error)
        {
            Visible = false;
            MainFile.Logger.Warn($"Could not show Carpe Diem beside the topdeck preview: {error.Message}");
            SetProcess(false);
        }
    }

    private void Refresh()
    {
        var power = _player?.Creature.GetPower<CheatTimePower>();
        var holder = _top?.Invoke();
        if (power is not { Amount: > 0 } || _icon is null || holder?.CardNode is not { } card
            || !GodotObject.IsInstanceValid(card) || !card.IsVisibleInTree())
        {
            if (Visible) Visible = false;
            return;
        }
        if (_icon.Texture != power.Icon) _icon.Texture = power.Icon;
        string count = power.Amount >= 2 ? power.Amount.ToString() : "";
        if (_count is not null && _count.Text != count) _count.Text = count;
        if (!Visible) Visible = true;

        // Beside the card's top right corner, at the card's scale.
        var transform = card.GetGlobalTransform();
        float scale = Math.Max(0.2f, transform.Scale.X);
        var corner = transform * new Vector2(NCard.defaultSize.X / 2, -NCard.defaultSize.Y / 2);
        _icon.Scale = new Vector2(scale, scale);
        _icon.GlobalPosition = corner + new Vector2(8, 0) * scale;
        double seconds = Time.GetTicksMsec() / 1000.0;
        float alpha = 0.35f + 0.65f * (0.5f + 0.5f * MathF.Cos((float)(seconds * BlinkHz * Math.Tau)));
        _icon.Modulate = new Color(1, 1, 1, alpha);
    }
}
