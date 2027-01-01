using BaseLib.Extensions;
using Chronoskimmer.ChronoskimmerCode.Cards;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;

namespace Chronoskimmer.ChronoskimmerCode.UI;

// Playtest 28: supplied card art that ships unchanged as a WebP file, images/card_portraits/<card id>.webp (for
// example Time Dilation). It is scaled to the two portrait sizes in memory, as Superposition's art is (#97), so the
// mod adds no resized copies of the image. A card without such a file keeps its PNG portrait.
// Playtest 32: supplied art that comes as another image file is shipped unchanged too, as
// images/card_portraits/supplied/<card id>.png (Rewrite Future's art is the flattened image of the supplied Krita
// file), and scaled the same way.
internal static class WebpCardPortraits
{
    private const int BigWidth = 720, BigHeight = 547, SmallWidth = 420, SmallHeight = 319;
    private static readonly Dictionary<(string Id, bool Big), Texture2D?> Cache = new();

    private static Texture2D? Portrait(CardModel card, bool big)
    {
        if (card is not ChronoskimmerCard || card is Superposition) return null;
        string id = card.Id.Entry.RemovePrefix().ToLowerInvariant();
        var key = (id, big);
        if (Cache.TryGetValue(key, out var cached) && (cached is null || GodotObject.IsInstanceValid(cached)))
            return cached;
        Texture2D? result = null;
        try
        {
            string path = $"{MainFile.ResPath}/images/card_portraits/{id}.webp";
            if (!ResourceLoader.Exists(path)) path = $"{MainFile.ResPath}/images/card_portraits/supplied/{id}.png";
            if (ResourceLoader.Exists(path) && ResourceLoader.Load<Texture2D>(path) is { } texture
                && InvertedTextures.ReadPixels(texture) is { } image)
            {
                int width = big ? BigWidth : SmallWidth, height = big ? BigHeight : SmallHeight;
                if (image.GetWidth() != width || image.GetHeight() != height)
                    image.Resize(width, height, Image.Interpolation.Lanczos);
                result = ImageTexture.CreateFromImage(image);
            }
        }
        catch (Exception error)
        {
            MainFile.Logger.Warn($"Could not load the supplied portrait of {id}: {error.Message}");
        }
        Cache[key] = result;
        return result;
    }

    [HarmonyPatch(typeof(CardModel), nameof(CardModel.Portrait), MethodType.Getter)]
    private static class SmallPortrait
    {
        private static void Postfix(CardModel __instance, ref Texture2D __result)
        {
            if (Portrait(__instance, big: false) is { } portrait) __result = portrait;
        }
    }

    [HarmonyPatch(typeof(CardModel), nameof(CardModel.BigPortrait), MethodType.Getter)]
    private static class BigPortrait
    {
        private static void Postfix(CardModel __instance, ref Texture2D __result)
        {
            if (Portrait(__instance, big: true) is { } portrait) __result = portrait;
        }
    }
}
