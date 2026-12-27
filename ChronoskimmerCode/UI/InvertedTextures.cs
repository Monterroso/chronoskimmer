using System.Runtime.CompilerServices;
using Godot;

namespace Chronoskimmer.ChronoskimmerCode.UI;

// Playtest 24: Temporal Byrd and Temporal Flex reuse the game's own artwork with its colours inverted (and, for
// cards, flipped horizontally). The textures are built in memory from the native ones, so the mod ships no new
// image files for them.
internal static class InvertedTextures
{
    private sealed class Cache
    {
        internal Texture2D? Inverted;
        internal Texture2D? Flipped;
    }

    private static readonly ConditionalWeakTable<Texture2D, Cache> Built = new();

    internal static Texture2D? Invert(Texture2D? source, bool flipHorizontally)
    {
        if (source is null || !GodotObject.IsInstanceValid(source)) return source;
        var cache = Built.GetOrCreateValue(source);
        var cached = flipHorizontally ? cache.Flipped : cache.Inverted;
        if (cached is not null && GodotObject.IsInstanceValid(cached)) return cached;
        try
        {
            if (ReadPixels(source) is not { } image) return source;
            byte[] data = image.GetData();
            for (int i = 0; i + 3 < data.Length; i += 4)
            {
                data[i] = (byte)(255 - data[i]);
                data[i + 1] = (byte)(255 - data[i + 1]);
                data[i + 2] = (byte)(255 - data[i + 2]);
            }
            var inverted = Image.CreateFromData(image.GetWidth(), image.GetHeight(), false, Image.Format.Rgba8, data);
            if (flipHorizontally) inverted.FlipX();
            var texture = ImageTexture.CreateFromImage(inverted);
            if (flipHorizontally) cache.Flipped = texture;
            else cache.Inverted = texture;
            return texture;
        }
        catch (Exception error)
        {
            MainFile.Logger.Warn($"Could not invert {source.ResourcePath}: {error.Message}");
            return source;
        }
    }

    // Returns an uncompressed RGBA8 copy of a texture's pixels, or null if it can't be read.
    // Playtest 26: the game's packed icons (Flex Potion's power icon and sprite) are AtlasTextures over a
    // VRAM-compressed sheet. AtlasTexture.GetImage() copies its region with blit_rect, which fails on compressed
    // images ("Cannot blit_rect in compressed image formats") and gave a blank icon. The sheet is decompressed first
    // and the region is cut from the copy instead.
    internal static Image? ReadPixels(Texture2D source)
    {
        if (source is AtlasTexture atlas)
        {
            if (atlas.Atlas is not { } sheetTexture || ReadPixels(sheetTexture) is not { } sheet) return null;
            var region = atlas.Region;
            var margin = atlas.Margin;
            int width = Math.Max(1, (int)Math.Round(region.Size.X + margin.Size.X));
            int height = Math.Max(1, (int)Math.Round(region.Size.Y + margin.Size.Y));
            var image = Image.CreateEmpty(width, height, false, Image.Format.Rgba8);
            var rect = new Rect2I((int)region.Position.X, (int)region.Position.Y, (int)region.Size.X, (int)region.Size.Y);
            image.BlitRect(sheet, rect, new Vector2I((int)margin.Position.X, (int)margin.Position.Y));
            return image;
        }

        var pixels = source.GetImage();
        if (pixels is null || pixels.IsEmpty()) return null;
        pixels = (Image)pixels.Duplicate();
        if (pixels.IsCompressed() && pixels.Decompress() != Error.Ok) return null;
        if (pixels.HasMipmaps()) pixels.ClearMipmaps();
        if (pixels.GetFormat() != Image.Format.Rgba8) pixels.Convert(Image.Format.Rgba8);
        return pixels;
    }
}
