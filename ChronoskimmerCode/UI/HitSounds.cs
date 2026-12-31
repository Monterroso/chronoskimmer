using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Audio.Debug;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Audio;

namespace Chronoskimmer.ChronoskimmerCode.UI;

// Playtest 27: Reverberations' Delayed damage plays the sound of the hit it echoes, quieter in proportion to
// Reverberations (1/3 plays at a third of the volume, 3/3 and more at full volume).
// The game's attack sounds are FMOD events chosen inside AttackCommand, so the first sound an attack plays
// is recorded for the card that made it, and replayed at the scaled volume when the echo lands.
internal static class HitSounds
{
    private sealed class Capture(CardModel card, AttackCommand attack)
    {
        internal readonly CardModel Card = card;
        internal readonly AttackCommand Attack = attack;
        internal bool Done;
        // Playtest 30: how many times each supplied hit sound has played for this attack.
        internal readonly Dictionary<string, int> SuppliedPlays = new(StringComparer.Ordinal);
        // Playtest 31: how many times each enemy's take-damage sound has played for this attack.
        internal readonly Dictionary<MonsterModel, int> DamagePlays = new();
    }

    // Playtest 31: the last route each supplied sound was played through outside an attack's own flow, and when.
    private static readonly Dictionary<string, (string Route, double Time)> LastOutside = new(StringComparer.Ordinal);
    // Two routes asking for the same supplied sound closer together than this are one hit.
    private const double SameHitAcrossRoutes = 0.5;

    private static readonly AccessTools.FieldRef<AttackCommand, int> HitCount =
        AccessTools.FieldRefAccess<AttackCommand, int>("_hitCount");

    // Playtest 30: the default hit sound could be heard twice, at different moments, on one hit. A supplied hit sound
    // reaches the mod through two routes, the game's debug audio player and its FMOD one-shots, so an attack now
    // plays each supplied sound at most once per hit, whichever route asks for it first.
    internal static bool AllowSupplied(string name, string route)
    {
        // Reverberations' echo replays the sound on purpose.
        if (_replaying)
        {
            Log($"{name} via {route} (Reverberations echo)");
            return true;
        }
        if (Current.Value is not { } capture)
        {
            // Playtest 31: a sound the game asks for from outside the attack's flow (a timer or a node's callback)
            // isn't counted against the attack's hits. If another route already played it moments ago, it is the
            // same hit asked for twice.
            double now = Godot.Time.GetTicksMsec() / 1000.0;
            if (LastOutside.TryGetValue(name, out var last) && last.Route != route && now - last.Time < SameHitAcrossRoutes)
            {
                Log($"{name} via {route} (no attack running) skipped: {last.Route} played it {now - last.Time:0.000} s ago");
                return false;
            }
            LastOutside[name] = (route, now);
            Log($"{name} via {route} (no attack running)");
            return true;
        }
        int hits = 1;
        try { hits = Math.Max(1, HitCount(capture.Attack)); }
        catch { }
        int played = capture.SuppliedPlays.GetValueOrDefault(name);
        if (played >= hits)
        {
            Log($"{name} via {route} for {capture.Card.Id.Entry} skipped: already played {played} of {hits} hit(s)");
            return false;
        }
        capture.SuppliedPlays[name] = played + 1;
        Log($"{name} via {route} for {capture.Card.Id.Entry}, hit {played + 1} of {hits}");
        return true;
    }

    // Playtest 30: the "Log sounds" setting writes each sound an attack plays, so a doubled sound can be traced.
    internal static void Log(string message)
    {
        if (ChronoskimmerConfig.SoundLogging)
            MainFile.Logger.Info($"[Sounds] {Godot.Time.GetTicksMsec() / 1000.0:0.000} s: {message}");
    }

    private static string Playing => Current.Value is { } capture ? $" during {capture.Card.Id.Entry}'s attack" : "";

    private abstract record Sound
    {
        internal abstract void Play(float volume);
    }

    private sealed record FmodSound(string Path, Dictionary<string, float>? Parameters, float Volume) : Sound
    {
        internal override void Play(float volume)
        {
            if (NAudioManager.Instance is not { } audio) return;
            if (Parameters is null) audio.PlayOneShot(Path, Volume * volume);
            else audio.PlayOneShot(Path, Parameters, Volume * volume);
        }
    }

    private sealed record DebugSound(string Name, float Volume, PitchVariance Variance) : Sound
    {
        internal override void Play(float volume) => NDebugAudioManager.Instance?.Play(Name, Volume * volume, Variance);
    }

    private sealed record ModSound(string Name, float Volume, float PitchVariance, float Pitch) : Sound
    {
        internal override void Play(float volume) => ModSounds.Play(Name, Volume * volume, PitchVariance, Pitch);
    }

    private static readonly AsyncLocal<Capture?> Current = new();
    private static readonly ConditionalWeakTable<CardModel, Sound> Last = new();
    [ThreadStatic] private static bool _replaying;

    private static void Record(Sound sound)
    {
        if (_replaying || Current.Value is not { Done: false } capture) return;
        capture.Done = true;
        Last.AddOrUpdate(capture.Card, sound);
    }

    internal static void RecordMod(string name, float volume, float pitchVariance, float pitch = 1)
        => Record(new ModSound(name, volume, pitchVariance, pitch));

    // Records the hit sound of the card's attack directly, for a sound that starts before the attack runs.
    internal static void RecordModFor(CardModel card, string name, float volume, float pitchVariance, float pitch = 1)
    {
        if (!_replaying) Last.AddOrUpdate(card, new ModSound(name, volume, pitchVariance, pitch));
    }

    // Plays the recorded hit sound of the card at the given share of its volume, capped at its full volume.
    internal static void Replay(CardModel? card, float share)
    {
        if (card is null || share <= 0 || !Last.TryGetValue(card, out var sound)) return;
        _replaying = true;
        try { sound.Play(Math.Min(1f, share)); }
        catch (Exception error) { MainFile.Logger.Warn($"Could not replay the hit sound: {error.Message}"); }
        finally { _replaying = false; }
    }

    [HarmonyPatch(typeof(AttackCommand), nameof(AttackCommand.Execute))]
    private static class TrackAttack
    {
        private static void Prefix(AttackCommand __instance, out Capture? __state)
        {
            __state = Current.Value;
            Current.Value = __instance.ModelSource is CardModel card ? new Capture(card, __instance) : null;
        }

        // The attack's own continuations keep the capture; the caller goes back to what it had.
        private static void Postfix(Capture? __state) => Current.Value = __state;
    }

    // Delayed damage dealt outside an attack command (ability damage) is the Chronoskimmer's too.
    private static bool IsChronoskimmerAttack() => Powers.DelayedDamagePower.IsDealingHits;

    // Playtest 31: the doubled hit sound was heard only when a Chronoskimmer attack's target survived (a kill plays
    // the enemy's death sound instead of its take-damage sound) and never with attacks from other pools. The enemy's
    // take-damage sound is dropped on hits from Chronoskimmer attacks unless "Enemy hurt sounds" is on; when it is on,
    // it plays at most once per hit of the attack. Every take-damage sound is written to the "Log sounds" log.

    [HarmonyPatch(typeof(MegaCrit.Sts2.Core.Commands.SfxCmd), nameof(MegaCrit.Sts2.Core.Commands.SfxCmd.PlayDamage))]
    private static class LimitDamageSound
    {
        [HarmonyPriority(Priority.High)]
        private static bool Prefix(MonsterModel monster, int damageAmount)
        {
            if (_replaying || Current.Value is not { } capture || capture.Card is not Cards.ChronoskimmerCard)
            {
                if (!ChronoskimmerConfig.EnemyDamageSounds && monster is not null && IsChronoskimmerAttack())
                {
                    Log($"take-damage sound of {monster.Id.Entry} skipped: Enemy hurt sounds is off");
                    return false;
                }
                Log($"take-damage sound of {monster?.Id.Entry} ({damageAmount}){Playing}");
                return true;
            }
            if (!ChronoskimmerConfig.EnemyDamageSounds)
            {
                Log($"take-damage sound of {monster.Id.Entry} for {capture.Card.Id.Entry} skipped: Enemy hurt sounds is off");
                return false;
            }
            int hits = 1;
            try { hits = Math.Max(1, HitCount(capture.Attack)); }
            catch { }
            int played = capture.DamagePlays.GetValueOrDefault(monster);
            if (played >= hits)
            {
                Log($"take-damage sound of {monster.Id.Entry} for {capture.Card.Id.Entry} skipped: already played {played} of {hits} hit(s)");
                return false;
            }
            capture.DamagePlays[monster] = played + 1;
            Log($"take-damage sound of {monster.Id.Entry} ({damageAmount}) for {capture.Card.Id.Entry}, hit {played + 1} of {hits}");
            return true;
        }
    }

    // Playtest 31: the enemy's impact events (event:/sfx/enemy/...enemy_impact_*, the playtest 30-1 logs show them
    // with every thud) are dropped on hits from Chronoskimmer attacks unless "Enemy hurt sounds" is on.
    private static bool SkipEnemyImpact(string path)
    {
        if (ChronoskimmerConfig.EnemyDamageSounds || _replaying
            || !path.Contains("enemy_impact", StringComparison.OrdinalIgnoreCase)) return false;
        bool ours = Current.Value?.Card is Cards.ChronoskimmerCard || IsChronoskimmerAttack();
        if (ours) Log($"FMOD {path}{Playing} skipped: Enemy hurt sounds is off");
        return ours;
    }

    [HarmonyPatch(typeof(NAudioManager), nameof(NAudioManager.PlayOneShot), [typeof(string), typeof(float)])]
    private static class SkipImpactOneShot
    {
        [HarmonyPriority(Priority.VeryHigh)]
        private static bool Prefix(string path) => !SkipEnemyImpact(path);
    }

    [HarmonyPatch(typeof(NAudioManager), nameof(NAudioManager.PlayOneShot),
        [typeof(string), typeof(Dictionary<string, float>), typeof(float)])]
    private static class SkipImpactOneShotWithParameters
    {
        [HarmonyPriority(Priority.VeryHigh)]
        private static bool Prefix(string path) => !SkipEnemyImpact(path);
    }

    [HarmonyPatch(typeof(NAudioManager), nameof(NAudioManager.PlayOneShot), [typeof(string), typeof(float)])]
    private static class RecordOneShot
    {
        [HarmonyPriority(Priority.High)]
        private static void Prefix(string path, float volume, bool __runOriginal)
        {
            if (!__runOriginal) return;
            Log($"FMOD {path}{Playing}");
            Record(new FmodSound(path, null, volume));
        }
    }

    [HarmonyPatch(typeof(NAudioManager), nameof(NAudioManager.PlayOneShot),
        [typeof(string), typeof(Dictionary<string, float>), typeof(float)])]
    private static class RecordOneShotWithParameters
    {
        [HarmonyPriority(Priority.High)]
        private static void Prefix(string path, Dictionary<string, float> parameters, float volume, bool __runOriginal)
        {
            if (!__runOriginal) return;
            Log($"FMOD {path} (with parameters){Playing}");
            Record(new FmodSound(path, parameters is null ? null : new(parameters), volume));
        }
    }

    [HarmonyPatch(typeof(NDebugAudioManager), nameof(NDebugAudioManager.Play))]
    private static class RecordDebugSound
    {
        // Runs before AttackSounds' redirect of the mod's own hit sounds, which skips the rest.
        [HarmonyPriority(Priority.High)]
        private static void Prefix(string streamName, float volume, PitchVariance variance)
        {
            Log($"debug audio {streamName}{Playing}");
            Record(new DebugSound(streamName, volume, variance));
        }
    }
}
