using BaseLib.Config;

namespace Chronoskimmer.ChronoskimmerCode;

[ConfigHoverTipsByDefault]
internal sealed class ChronoskimmerConfig : SimpleModConfig
{
    // Playtest 29: the defaults are the playtester's settings, and the log toggles have their own Logging section.
    [ConfigSection("Basic")]
    public static bool StatIcons { get; set; } = true;

    [ConfigTextInput(MaxLength = 32)]
    public static string TopdeckShortcut { get; set; } = "Shift+1";

    [ConfigTextInput(MaxLength = 32)]
    public static string BottomdeckShortcut { get; set; } = "Shift+2";

    [ConfigSection("Sounds")]
    public static bool TickingSounds { get; set; } = true;

    [ConfigSlider(0, 100, 1, Format = "{0:0}%")]
    public static float SoundVolumePercent { get; set; } = 50f;

    // Playtest 29-1: plays every supplied sound at the same loudness (ModSounds.Loudness).
    public static bool NormalizeSoundVolume { get; set; } = true;

    // Playtest 31: the enemy's own impact (take-damage) sound on hits from Chronoskimmer attacks, the second sound
    // heard with the mod's hit sounds (UI.HitSounds). Off by default; turn on to hear it as in the base game.
    public static bool EnemyDamageSounds { get; set; }

    // Playtest 31: while Accelerate is in play, the player's animations, sounds and the music play 50% faster.
    public static bool AccelerateSpeedUp { get; set; } = true;

    // Playtest 32: the Top and Bottom badge offsets are hidden from the settings screen until further notice. They are
    // still saved and used (a value set before stays in effect); the Scry section had only these two rows, so it is
    // hidden with them.
    [ConfigSection("Scry")]
    [ConfigHideInUI]
    [ConfigSlider(-100, 100, 1, Format = "{0:0}%")]
    public static float ScryIconHorizontalOffset { get; set; } = 6f;

    [ConfigHideInUI]
    [ConfigSlider(-100, 100, 1, Format = "{0:0}%")]
    public static float ScryIconVerticalOffset { get; set; } = -16f;

    [ConfigSection("DelayedDamageVfx")]
    public static bool DelayedDamageEffects { get; set; } = true;

    public static bool DraggableOrbs { get; set; } = true;

    [ConfigSlider(0, 100, 1, Format = "{0:0}%")]
    public static float FireworkVolumePercent { get; set; } = 50f;

    [ConfigSlider(0, 25)]
    public static int OrbsPerEnemy { get; set; } = 5;

    [ConfigSlider(0, 25)]
    public static int AreaOrbs { get; set; } = 5;

    [ConfigSlider(0, 1000, 10, Format = "{0:0} ms")]
    public static float SingleTargetLaunchDelay { get; set; } = 150f;

    [ConfigSlider(0, 1000, 10, Format = "{0:0} ms")]
    public static float AreaLaunchDelay { get; set; } = 150f;

    [ConfigSlider(5, 500, 1)]
    public static float OrbSpeed { get; set; } = 100f;

    [ConfigSlider(0.5, 4, 0.1)]
    public static float OrbSizeMultiplier { get; set; } = 2f;

    [ConfigSlider(-200, 200, 1)]
    public static float AreaOrbHeightOffset { get; set; } = -70f;

    [ConfigSlider(0, 400, 5, Format = "{0:0}%")]
    public static float OrbDepthPercent { get; set; } = 100f;

    [ConfigSlider(0, 100, 1, Format = "{0:0}%")]
    public static float OrbTrailOpacity { get; set; } = 100f;

    [ConfigSlider(10, 315, 5, Format = "{0:0}%")]
    public static float OrbAccelerationPercent { get; set; } = 100f;

    [ConfigSlider(0, 200, 5, Format = "{0:0}%")]
    public static float OrbSizeResistance { get; set; } = 100f;

    [ConfigSlider(0, 180, 1, Format = "{0:0}%")]
    public static float OrbJumpAccelerationPercent { get; set; } = 100f;

    [ConfigSlider(50, 100, 1, Format = "{0:0}%")]
    public static float ClusterSpeedInfluence { get; set; } = 80f;

    [ConfigSlider(0, 100, 1, Format = "{0:0}%")]
    public static float OrbitTiltPercent { get; set; } = 10f;

    [ConfigSection("Logging")]
    public static bool TraceDeferredDamage { get; set; }

    public static bool DetailedScryLogging { get; set; }

    public static bool OrbPhysicsLogging { get; set; }

    // Playtest 30: writes every attack and hit sound to godot.log, to find sounds that play twice.
    public static bool SoundLogging { get; set; }

    [ConfigIgnore]
    public static float OrbJumpAcceleration => 90f * OrbJumpAccelerationPercent;

    [ConfigIgnore]
    public static float OrbAcceleration => 1.6f * OrbAccelerationPercent;

    [ConfigIgnore]
    public static float OrbDepthInfluence => OrbDepthPercent / 200f;

    [ConfigIgnore]
    public static float AreaOrbHeight => AreaOrbHeightOffset - 105;
}
