using Chronoskimmer.ChronoskimmerCode.Cards;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;

namespace Chronoskimmer.ChronoskimmerCode.UI;

// Playtest 26: Slow Down! shows the game's Slow icon over the temporary card background, like Assurance, Manifesting
// and On a Timer. Playtest 26 clarifications (#88): the background is the attached temp-art-background image, kept
// unchanged as images/card_portraits/temp_art_background.webp and scaled to the portrait size here. If it can't be
// loaded, the background is rebuilt in memory from the mod's existing icon portraits, which all share it: for each
// pixel, the portrait closest to the smooth background gradient is the one whose icon doesn't cover that pixel.
internal static class IconCardPortraits
{
    private const int BigWidth = 720, BigHeight = 547, SmallWidth = 420, SmallHeight = 319;

    // Icon portraits drawn over the shared temporary background, with their icons in different places.
    private static readonly string[] BackgroundSources =
    [
        "accelerate", "carpe_diem", "time_loop", "instant_gratification", "carve_future", "master_reality", "nirvana",
        "time_investment", "self_improvement", "foresight", "parallel_timeline", "reverberations", "wanderlust",
        "unleash_psyche", "future_mes_problem", "contingency_plan", "adaptive_riposte"
    ];

    private static Texture2D? _big, _small;
    private static bool _failed;

    private static Texture2D? Portrait(bool big)
    {
        if (_failed) return null;
        if ((big ? _big : _small) is { } cached && GodotObject.IsInstanceValid(cached)) return cached;
        try
        {
            var composed = Compose();
            if (composed is null)
            {
                _failed = true;
                return null;
            }
            _big = ImageTexture.CreateFromImage(composed);
            var small = (Image)composed.Duplicate();
            small.Resize(SmallWidth, SmallHeight, Image.Interpolation.Lanczos);
            _small = ImageTexture.CreateFromImage(small);
            return big ? _big : _small;
        }
        catch (Exception error)
        {
            _failed = true;
            MainFile.Logger.Warn($"Could not build the Slow Down! portrait: {error.Message}");
            return null;
        }
    }

    private static Image? Compose()
    {
        var background = Background();
        if (background is null || ModelDb.Power<SlowPower>().BigIcon is not { } iconTexture
            || InvertedTextures.ReadPixels(iconTexture) is not { } icon) return null;
        // Same footprint as the icons on the other temporary portraits: about 45% of the portrait height, centred.
        int size = (int)(BigHeight * 0.45f);
        float scale = size / (float)Math.Max(icon.GetWidth(), icon.GetHeight());
        icon.Resize(Math.Max(1, (int)(icon.GetWidth() * scale)), Math.Max(1, (int)(icon.GetHeight() * scale)),
            Image.Interpolation.Lanczos);
        var at = new Vector2I((BigWidth - icon.GetWidth()) / 2, (BigHeight - icon.GetHeight()) / 2);
        background.BlendRect(icon, new Rect2I(Vector2I.Zero, icon.GetSize()), at);
        return background;
    }

    private static Image? Background() => SuppliedBackground() ?? RebuiltBackground();

    private static Image? SuppliedBackground()
    {
        string path = $"{MainFile.ResPath}/images/card_portraits/temp_art_background.webp";
        if (!ResourceLoader.Exists(path) || ResourceLoader.Load<Texture2D>(path) is not { } texture
            || InvertedTextures.ReadPixels(texture) is not { } image) return null;
        if (image.GetFormat() != Image.Format.Rgba8) image.Convert(Image.Format.Rgba8);
        if (image.GetWidth() != BigWidth || image.GetHeight() != BigHeight)
            image.Resize(BigWidth, BigHeight, Image.Interpolation.Lanczos);
        return image;
    }

    private static Image? RebuiltBackground()
    {
        var layers = new List<byte[]>();
        foreach (string name in BackgroundSources)
        {
            string path = $"{MainFile.ResPath}/images/card_portraits/big/{name}.png";
            if (!ResourceLoader.Exists(path) || ResourceLoader.Load<Texture2D>(path) is not { } texture) continue;
            if (InvertedTextures.ReadPixels(texture) is not { } image) continue;
            if (image.GetWidth() != BigWidth || image.GetHeight() != BigHeight)
                image.Resize(BigWidth, BigHeight, Image.Interpolation.Bilinear);
            layers.Add(image.GetData());
        }
        if (layers.Count < 3) return null;

        var model = FitGradient(layers[0]);
        var result = new byte[BigWidth * BigHeight * 4];
        for (int y = 0; y < BigHeight; y++)
        for (int x = 0; x < BigWidth; x++)
        {
            int i = (y * BigWidth + x) * 4;
            float best = float.MaxValue;
            byte[] chosen = layers[0];
            foreach (var layer in layers)
            {
                int p = y * BigWidth + x;
                float distance = Math.Abs(layer[i] - model[0][p]) + Math.Abs(layer[i + 1] - model[1][p])
                    + Math.Abs(layer[i + 2] - model[2][p]);
                if (distance >= best) continue;
                best = distance;
                chosen = layer;
            }
            result[i] = chosen[i];
            result[i + 1] = chosen[i + 1];
            result[i + 2] = chosen[i + 2];
            result[i + 3] = 255;
        }
        return Image.CreateFromData(BigWidth, BigHeight, false, Image.Format.Rgba8, result);
    }

    // A smooth cubic fit of the background gradient, from the portrait's outer frame, where no icon is drawn.
    private static float[][] FitGradient(byte[] pixels)
    {
        static double[] Terms(double x, double y)
            => [1, x, y, x * y, x * x, y * y, x * x * y, x * y * y, x * x * x, y * y * y];

        const int terms = 10;
        var models = new float[3][];
        for (int channel = 0; channel < 3; channel++)
        {
            var normal = new double[terms, terms + 1];
            for (int y = 0; y < BigHeight; y += 3)
            for (int x = 0; x < BigWidth; x += 3)
            {
                if (x >= 150 && x < BigWidth - 150 && y >= 100 && y < BigHeight - 100) continue;
                var t = Terms(x / (double)BigWidth, y / (double)BigHeight);
                double value = pixels[(y * BigWidth + x) * 4 + channel];
                for (int r = 0; r < terms; r++)
                {
                    for (int c = 0; c < terms; c++) normal[r, c] += t[r] * t[c];
                    normal[r, terms] += t[r] * value;
                }
            }
            var coefficients = Solve(normal, terms);
            var values = new float[BigWidth * BigHeight];
            for (int y = 0; y < BigHeight; y++)
            for (int x = 0; x < BigWidth; x++)
            {
                var t = Terms(x / (double)BigWidth, y / (double)BigHeight);
                double sum = 0;
                for (int k = 0; k < terms; k++) sum += coefficients[k] * t[k];
                values[y * BigWidth + x] = (float)sum;
            }
            models[channel] = values;
        }
        return models;
    }

    // Gaussian elimination with partial pivoting on an augmented n×(n+1) matrix.
    private static double[] Solve(double[,] m, int n)
    {
        for (int col = 0; col < n; col++)
        {
            int pivot = col;
            for (int row = col + 1; row < n; row++)
                if (Math.Abs(m[row, col]) > Math.Abs(m[pivot, col])) pivot = row;
            for (int k = 0; k <= n; k++) (m[col, k], m[pivot, k]) = (m[pivot, k], m[col, k]);
            if (Math.Abs(m[col, col]) < 1e-12) continue;
            for (int row = 0; row < n; row++)
            {
                if (row == col) continue;
                double factor = m[row, col] / m[col, col];
                for (int k = col; k <= n; k++) m[row, k] -= factor * m[col, k];
            }
        }
        var result = new double[n];
        for (int i = 0; i < n; i++) result[i] = Math.Abs(m[i, i]) < 1e-12 ? 0 : m[i, n] / m[i, i];
        return result;
    }

    [HarmonyPatch(typeof(CardModel), nameof(CardModel.Portrait), MethodType.Getter)]
    private static class SmallPortrait
    {
        private static void Postfix(CardModel __instance, ref Texture2D __result)
        {
            if (__instance is SlowDown && Portrait(big: false) is { } portrait) __result = portrait;
        }
    }

    [HarmonyPatch(typeof(CardModel), nameof(CardModel.BigPortrait), MethodType.Getter)]
    private static class BigPortrait
    {
        private static void Postfix(CardModel __instance, ref Texture2D __result)
        {
            if (__instance is SlowDown && Portrait(big: true) is { } portrait) __result = portrait;
        }
    }
}
