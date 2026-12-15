using Godot;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;

namespace Chronoskimmer.ChronoskimmerCode.UI;

internal sealed partial class DeckEdgeShortcuts : Control
{
    internal Func<NHandCardHolder?>? GetTop { get; set; }
    internal Func<NHandCardHolder?>? GetBottom { get; set; }

    public override void _Input(InputEvent input)
    {
        if (!IsVisibleInTree() || input is not InputEventKey { Pressed: true, Echo: false } key) return;
        var top = Parse(ChronoskimmerConfig.TopdeckShortcut);
        var bottom = Parse(ChronoskimmerConfig.BottomdeckShortcut);
        if ((top.Matches(key) && DrawPileCardPlay.TryShortcut(GetTop?.Invoke()))
            || (bottom.Matches(key) && DrawPileCardPlay.TryShortcut(GetBottom?.Invoke())))
            GetViewport().SetInputAsHandled();
    }

    internal readonly record struct Binding(Key Keycode, bool Shift, bool Ctrl, bool Alt, bool Meta)
    {
        internal bool Matches(InputEventKey key) => Keycode != Key.None
            && (Keycode == key.Keycode || Keycode == key.PhysicalKeycode)
            && Shift == key.ShiftPressed && Ctrl == key.CtrlPressed
            && Alt == key.AltPressed && Meta == key.MetaPressed;
    }

    internal static Binding Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return default;
        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        if (parts.Length == 0 || parts[^1].Length == 0) return default;
        Key key = OS.FindKeycodeFromString(parts[^1]);
        bool shift = false, ctrl = false, alt = false, meta = false;
        foreach (var part in parts[..^1])
        {
            switch (part.ToUpperInvariant())
            {
                case "SHIFT": shift = true; break;
                case "CTRL": case "CONTROL": ctrl = true; break;
                case "ALT": case "OPTION": alt = true; break;
                case "META": case "CMD": case "COMMAND": meta = true; break;
                default: return default;
            }
        }
        return new Binding(key, shift, ctrl, alt, meta);
    }
}
