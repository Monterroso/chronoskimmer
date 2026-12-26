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
            var image = source.GetImage();
            if (image is null || image.IsEmpty()) return source;
            bool mipmaps = image.HasMipmaps();
            if (image.IsCompressed() && image.Decompress() != Error.Ok) return source;
            if (image.GetFormat() != Image.Format.Rgba8) image.Convert(Image.Format.Rgba8);
            byte[] data = image.GetData();
            for (int i = 0; i + 3 < data.Length; i += 4)
            {
                data[i] = (byte)(255 - data[i]);
                data[i + 1] = (byte)(255 - data[i + 1]);
                data[i + 2] = (byte)(255 - data[i + 2]);
            }
            var inverted = Image.CreateFromData(image.GetWidth(), image.GetHeight(), false, Image.Format.Rgba8, data);
            if (flipHorizontally) inverted.FlipX();
            if (mipmaps) inverted.GenerateMipmaps();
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
}
