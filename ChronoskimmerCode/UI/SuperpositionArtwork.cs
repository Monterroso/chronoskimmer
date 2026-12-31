using System.Runtime.CompilerServices;
using Chronoskimmer.ChronoskimmerCode.Cards;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;

namespace Chronoskimmer.ChronoskimmerCode.UI;

// Issue #97 (playtest 27 artwork): Superposition's two temporary artworks are kept unchanged as
// images/card_portraits/superposition_offense.webp and superposition_defense.webp and scaled to the two portrait
// sizes here, as IconCardPortraits does for the temporary background. Following the card's notes in Cards.csv:
// - untargeted, the portrait shows the defense art on its left half and the offense art on its right half, and the
//   frame and portrait border are the native Skill ones on the left half and the native Attack ones on the right
//   (playtest 30: switched from offense/Attack on the left);
// - while an enemy is targeted (or the card is played as an Attack) the offense art fills the portrait, and while the
//   owner is targeted (or it is played as a Skill) the defense art does, with the matching native frame.
// The split frame and border are cut from the game's own textures in memory, so the mod ships no new frame images.
internal static class SuperpositionArtwork
{
    private const int BigWidth = 720, BigHeight = 547, SmallWidth = 420, SmallHeight = 319;
    private const string Folder = "images/card_portraits";

    private sealed class Pair
    {
        internal Texture2D? Texture;
    }

    private static readonly Dictionary<(SuperpositionArt Art, bool Big), Texture2D> Portraits = new();
    private static readonly HashSet<(SuperpositionArt, bool)> FailedPortraits = new();
    // Split textures, keyed by the native Skill texture and then by the native Attack texture.
    private static readonly ConditionalWeakTable<Texture2D, ConditionalWeakTable<Texture2D, Pair>> Splits = new();
    private static bool _readingNative;

    private static Texture2D? Portrait(SuperpositionArt art, bool big)
    {
        var key = (art, big);
        if (Portraits.TryGetValue(key, out var cached) && GodotObject.IsInstanceValid(cached)) return cached;
        if (FailedPortraits.Contains(key)) return null;
        try
        {
            Image? image = art switch
            {
                SuperpositionArt.Offense => Load("offense"),
                SuperpositionArt.Defense => Load("defense"),
                _ => SplitPortrait(),
            };
            if (image is null)
            {
                FailedPortraits.Add(key);
                return null;
            }
            if (!big) image.Resize(SmallWidth, SmallHeight, Image.Interpolation.Lanczos);
            // Playtest 29: with mipmaps the art is sampled correctly however small the card is shown.
            image.GenerateMipmaps();
            var texture = ImageTexture.CreateFromImage(image);
            Portraits[key] = texture;
            return texture;
        }
        catch (Exception error)
        {
            FailedPortraits.Add(key);
            MainFile.Logger.Warn($"Could not build Superposition's {art} portrait: {error.Message}");
            return null;
        }
    }

    // Playtest 28: one artwork at the big portrait size, for the sliding blend (SuperpositionBlend).
    internal static Texture2D? Art(SuperpositionArt art) => Portrait(art, big: true);

    // The supplied art at the big portrait size.
    private static Image? Load(string name)
    {
        string path = $"{MainFile.ResPath}/{Folder}/superposition_{name}.webp";
        if (!ResourceLoader.Exists(path) || ResourceLoader.Load<Texture2D>(path) is not { } texture
            || InvertedTextures.ReadPixels(texture) is not { } image) return null;
        if (image.GetWidth() != BigWidth || image.GetHeight() != BigHeight)
            image.Resize(BigWidth, BigHeight, Image.Interpolation.Lanczos);
        return image;
    }

    // Playtest 30: the halves are switched. The left half of the defense art sits next to the right half of the
    // offense art. Each artwork's own left or right half is used, so both keep their place and scale from the
    // full-size version that appears on targeting.
    private static Image? SplitPortrait()
    {
        if (Load("offense") is not { } offense || Load("defense") is not { } defense) return null;
        int half = BigWidth / 2;
        offense.BlitRect(defense, new Rect2I(0, 0, half, BigHeight), Vector2I.Zero);
        return offense;
    }

    // Playtest 30: the native Attack texture with its left half replaced by the Skill one, so the rectangular Skill
    // half is on the left and the angled Attack half on the right.
    private static Texture2D Split(Texture2D skill, Texture2D attack)
    {
        if (skill == attack || !GodotObject.IsInstanceValid(skill) || !GodotObject.IsInstanceValid(attack)) return skill;
        var pair = Splits.GetValue(skill, _ => new()).GetValue(attack, _ => new());
        if (pair.Texture is { } cached && GodotObject.IsInstanceValid(cached)) return cached;
        try
        {
            if (InvertedTextures.ReadPixels(attack) is not { } right || InvertedTextures.ReadPixels(skill) is not { } left)
                return skill;
            if (left.GetSize() != right.GetSize())
                left.Resize(right.GetWidth(), right.GetHeight(), Image.Interpolation.Bilinear);
            int half = right.GetWidth() / 2;
            right.BlitRect(left, new Rect2I(0, 0, half, right.GetHeight()), Vector2I.Zero);
            pair.Texture = ImageTexture.CreateFromImage(right);
            return pair.Texture;
        }
        catch (Exception error)
        {
            MainFile.Logger.Warn($"Could not build Superposition's split frame: {error.Message}");
            pair.Texture = skill;
            return skill;
        }
    }

    // Reads a native texture (frame or portrait border) as it is for an Attack, then builds the split version.
    private static void SplitNative(Superposition card, ref Texture2D result, Func<CardModel, Texture2D> read)
    {
        if (_readingNative || card.ShownArt != SuperpositionArt.Split || result is null) return;
        var shown = card.Type;
        _readingNative = true;
        try
        {
            card.SetTypeQuietly(CardType.Skill);
            var skill = read(card);
            card.SetTypeQuietly(CardType.Attack);
            var attack = read(card);
            if (skill is not null && attack is not null) result = Split(skill, attack);
        }
        catch (Exception error)
        {
            MainFile.Logger.Warn($"Could not read Superposition's native frame: {error.Message}");
        }
        finally
        {
            card.SetTypeQuietly(shown);
            _readingNative = false;
        }
    }

    [HarmonyPatch(typeof(CardModel), nameof(CardModel.Portrait), MethodType.Getter)]
    private static class SmallPortrait
    {
        private static void Postfix(CardModel __instance, ref Texture2D __result)
        {
            if (__instance is Superposition card && Portrait(card.ShownArt, big: false) is { } portrait) __result = portrait;
        }
    }

    [HarmonyPatch(typeof(CardModel), nameof(CardModel.BigPortrait), MethodType.Getter)]
    private static class BigPortrait
    {
        private static void Postfix(CardModel __instance, ref Texture2D __result)
        {
            if (__instance is Superposition card && Portrait(card.ShownArt, big: true) is { } portrait) __result = portrait;
        }
    }

    [HarmonyPatch(typeof(CardModel), nameof(CardModel.Frame), MethodType.Getter)]
    private static class SplitFrame
    {
        private static void Postfix(CardModel __instance, ref Texture2D __result)
        {
            if (__instance is Superposition card) SplitNative(card, ref __result, model => model.Frame);
        }
    }

    [HarmonyPatch(typeof(CardModel), nameof(CardModel.PortraitBorder), MethodType.Getter)]
    private static class SplitPortraitBorder
    {
        private static void Postfix(CardModel __instance, ref Texture2D __result)
        {
            if (__instance is Superposition card) SplitNative(card, ref __result, model => model.PortraitBorder);
        }
    }
}
