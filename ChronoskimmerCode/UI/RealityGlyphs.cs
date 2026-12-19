using Godot;

namespace Chronoskimmer.ChronoskimmerCode.UI;

// The engine supplies each shaped glyph's baseline, including wrapping,
// alignment, embedded icons, per-span fonts and the native label's offsets.
internal sealed partial class RealityGlyphs : RichTextEffect
{
    [Export]
    public string bbcode = "realitynum";

    internal readonly record struct Glyph(Rid Font, int Size, Vector2 Baseline, long Index);
    private sealed record Number(double Time, Rect2 Bounds, List<Glyph> Glyphs);
    private readonly Dictionary<string, Number> _numbers = new(StringComparer.Ordinal);
    internal RichTextLabel Label { get; init; } = null!;

    internal bool TryGetBounds(string key, out Rect2 bounds)
    {
        bool found = _numbers.TryGetValue(key, out var number);
        bounds = number?.Bounds ?? default;
        return found;
    }

    internal IReadOnlyList<Glyph> GetGlyphs(string key)
        => _numbers.TryGetValue(key, out var number) ? number.Glyphs : [];

    public override bool _ProcessCustomFX(CharFXTransform glyph)
    {
        if (glyph.Outline || !glyph.Visible || !glyph.Env.TryGetValue("key", out var key)) return true;
        var server = TextServerManager.GetPrimaryInterface();
        int fontSize = Label.GetThemeFontSize("normal_font_size");
        var pixelSize = new Vector2I(fontSize, 0);
        var glyphSize = server.FontGetGlyphSize(glyph.Font, pixelSize, glyph.GlyphIndex);
        Vector2 offset;
        if (glyphSize.X > 0 && glyphSize.Y > 0)
            offset = server.FontGetGlyphOffset(glyph.Font, pixelSize, glyph.GlyphIndex);
        else
        {
            glyphSize = new Vector2(server.FontGetGlyphAdvance(glyph.Font, fontSize, glyph.GlyphIndex).X, fontSize);
            offset = new Vector2(0, -fontSize * 0.8f);
        }
        var bounds = new Rect2(glyph.Transform.Origin + glyph.Offset + offset, glyphSize);
        string name = key.AsString();
        var visibleGlyph = new Glyph(glyph.Font, fontSize, glyph.Transform.Origin + glyph.Offset, glyph.GlyphIndex);
        if (_numbers.TryGetValue(name, out var previous) && previous.Time == glyph.ElapsedTime)
        {
            bounds = bounds.Merge(previous.Bounds);
            if (!previous.Glyphs.Contains(visibleGlyph)) previous.Glyphs.Add(visibleGlyph);
            _numbers[name] = previous with { Bounds = bounds };
        }
        else _numbers[name] = new Number(glyph.ElapsedTime, bounds, [visibleGlyph]);
        return true;
    }
}
