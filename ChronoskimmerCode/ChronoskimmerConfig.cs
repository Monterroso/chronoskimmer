using BaseLib.Config;

namespace Chronoskimmer.ChronoskimmerCode;

[ConfigHoverTipsByDefault]
internal sealed class ChronoskimmerConfig : SimpleModConfig
{
    public static bool DelayedDamageEffects { get; set; } = true;

    [ConfigSlider(0, 25)]
    public static int OrbsPerEnemy { get; set; } = 5;

    [ConfigSlider(0, 25)]
    public static int AreaOrbs { get; set; } = 5;

    [ConfigSlider(5, 100, 1)]
    public static float OrbSpeed { get; set; } = 20f;

    [ConfigSlider(20, 500, 5)]
    public static float OrbAcceleration { get; set; } = 160f;

    [ConfigSlider(0, 45, 1)]
    public static float OrbitTilt { get; set; } = 15f;
}
