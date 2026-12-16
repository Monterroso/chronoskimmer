using BaseLib.Config;

namespace Chronoskimmer.ChronoskimmerCode;

[ConfigHoverTipsByDefault]
internal sealed class ChronoskimmerConfig : SimpleModConfig
{
    [ConfigTextInput(MaxLength = 32)]
    public static string TopdeckShortcut { get; set; } = "Shift+1";

    [ConfigTextInput(MaxLength = 32)]
    public static string BottomdeckShortcut { get; set; } = "Shift+2";

    public static bool TraceDeferredDamage { get; set; }

    public static bool StatIcons { get; set; } = true;

    public static bool DelayedDamageEffects { get; set; } = true;

    [ConfigSlider(0, 25)]
    public static int OrbsPerEnemy { get; set; } = 5;

    [ConfigSlider(0, 25)]
    public static int AreaOrbs { get; set; } = 5;

    [ConfigSlider(5, 500, 1)]
    public static float OrbSpeed { get; set; } = 100f;

    [ConfigSlider(0.5, 4, 0.1)]
    public static float OrbSizeMultiplier { get; set; } = 2f;

    [ConfigSlider(-200, 200, 1)]
    public static float AreaOrbHeight { get; set; }

    [ConfigSlider(0, 2, 0.05)]
    public static float OrbDepthInfluence { get; set; } = 0.5f;

    public static bool OrbPhysicsLogging { get; set; }

    public static bool DraggableOrbs { get; set; } = true;

    [ConfigSlider(0, 100, 1)]
    public static float OrbTrailOpacity { get; set; } = 100f;

    [ConfigSlider(20, 500, 5)]
    public static float OrbAcceleration { get; set; } = 160f;

    [ConfigSlider(0, 16000, 50)]
    public static float OrbJumpAcceleration { get; set; } = 6000f;

    [ConfigSlider(50, 100, 1)]
    public static float ClusterSpeedInfluence { get; set; } = 90f;

    [ConfigSlider(0, 45, 1)]
    public static float OrbitTilt { get; set; } = 15f;
}
