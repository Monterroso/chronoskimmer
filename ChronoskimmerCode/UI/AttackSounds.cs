using Chronoskimmer.ChronoskimmerCode.Cards;
using Chronoskimmer.ChronoskimmerCode.Powers;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Audio.Debug;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Audio;

namespace Chronoskimmer.ChronoskimmerCode.UI;

// Playtest 28: the Chronoskimmer's attacks play a default hit sound unless a card names its own. Dazzling Blow,
// Follow-up, The Long Game, Premeditated Murder, Inspiration, ...NOW! and Prophecy Fulfilled play the game's
// heavy_attack. Toll of Time keeps its bell, Perfect Timing plays its anvil (playtest 28-1), and Temporal Byrd keeps
// God Byrd's sound.
// Playtest 29: the default hit sound is the supplied thud-default.wav instead of the game's blunt_attack. Cut Through
// Fate plays the game's slash_attack, Chapter's End book-clap, Temporal Weapon metal-bonk and Just Lucky coin-flick.
// The game's own sounds (TmpSfx) are played by NDebugAudioManager. A supplied sound is passed to the attack as its
// TmpHitSfx too, under the name "chronoskimmer:<file>", and the redirect below plays it through ModSounds instead, so
// it plays on every hit of the attack like the game's own hit sounds. The supplied blunt-attack, heavy-attack and
// slash-attack files are only used if the game's copies can't be loaded.
internal static class AttackSounds
{
    internal const string ModPrefix = "chronoskimmer:";

    private static string Mod(string name) => ModPrefix + name;

    // The supplied sound a hit sound name stands for, or null for one of the game's sounds.
    internal static string? ModSound(string? sfx)
        => sfx is not null && sfx.StartsWith(ModPrefix, StringComparison.Ordinal) ? sfx[ModPrefix.Length..] : null;

    internal static string? TmpSfxFor(CardModel? card) => card switch
    {
        TollOfTime or TemporalByrd or PerfectTiming => null,
        CutThroughFate => TmpSfx.slashAttack,
        ChaptersEnd => Mod(ModSounds.BookClap),
        TemporalWeapon => Mod(ModSounds.MetalBonk),
        JustLucky => Mod(ModSounds.CoinFlick),
        DazzlingBlow or FollowUp or TheLongGame or PremeditatedMurder or Inspiration or NowToken or ProphecyFulfilled
            => TmpSfx.heavyAttack,
        ChronoskimmerCard => Mod(ModSounds.ThudDefault),
        _ => null,
    };

    [HarmonyPatch(typeof(AttackCommand), nameof(AttackCommand.Execute))]
    private static class DefaultHitSound
    {
        [HarmonyPriority(Priority.High)]
        private static void Prefix(AttackCommand __instance)
        {
            if (__instance.ModelSource is not CardModel card) return;
            try
            {
                if (DelayedDamagePower.IsDealingHits)
                {
                    // The reversed sound reaching its impact on this hit has already played: the hit itself stays
                    // silent.
                    if (ReversedHitSounds.WasScheduled(card))
                    {
                        __instance.HitSfx = null;
                        __instance.TmpHitSfx = null;
                        return;
                    }
                }
                if (card is not ChronoskimmerCard || card.Type != CardType.Attack
                    || __instance.HitSfx is not null || __instance.TmpHitSfx is not null) return;
                if (TmpSfxFor(card) is { } sound) __instance.TmpHitSfx = sound;
            }
            catch (Exception error)
            {
                MainFile.Logger.Warn($"Could not set the hit sound of {card.Id.Entry}: {error.Message}");
            }
        }
    }

    // Playtest 30: a supplied hit sound played forwards by a sped-up Delayed hit is sped up with it. Just Lucky's
    // coin-flick plays 10% quieter.
    private static void PlaySupplied(string name, float volume)
    {
        float pitch = DelayedDamagePower.IsDealingHits ? Mechanics.DelayedPlayback.Speed : 1f;
        ModSounds.PlayQuiet(name, volume * ModSounds.VolumeOf(name), pitch: pitch);
    }

    // A supplied hit sound plays through ModSounds (the mod's volume setting and the game's SFX volume) instead of
    // the game's debug audio player, which only knows the game's own files.
    [HarmonyPatch(typeof(NDebugAudioManager), nameof(NDebugAudioManager.Play))]
    private static class PlaySuppliedHitSound
    {
        [HarmonyPriority(Priority.Low)]
        private static bool Prefix(string streamName, float volume)
        {
            if (ModSound(streamName) is not { } name) return true;
            if (HitSounds.AllowSupplied(name, "debug audio")) PlaySupplied(name, volume);
            return false;
        }
    }

    // The same for a supplied sound passed where the game expects an FMOD event.
    [HarmonyPatch(typeof(NAudioManager), nameof(NAudioManager.PlayOneShot), [typeof(string), typeof(float)])]
    private static class PlaySuppliedOneShot
    {
        [HarmonyPriority(Priority.Low)]
        private static bool Prefix(string path, float volume)
        {
            if (ModSound(path) is not { } name) return true;
            if (HitSounds.AllowSupplied(name, "FMOD one-shot")) PlaySupplied(name, volume);
            return false;
        }
    }
}

// Playtest 28 (prompt 27): Delayed damage plays its hit sound backwards. FMOD Studio events (most of the game's
// sounds) can't be played backwards from a mod: the game drives FMOD through a GDScript add-on and the Core API's
// FMOD::Sound and FMOD::Channel (the method in the linked FMOD answer) aren't reachable. The Chronoskimmer's hit
// sounds are Godot audio files instead, so each one is decoded once with Godot's AudioStreamPlayback.MixAudio, its
// samples are reversed in memory, and the result plays as an AudioStreamWav. Nothing is written to disk. Sounds that
// are FMOD events (for example God Byrd's attack, which Temporal Byrd plays) keep playing forwards.
// Playtest 29: a supplied attack sound with an "Impact Time" tag is timed so that the enemy takes the damage when the
// reversed sound reaches that moment, and the rest of the reversed sound plays on after the hit. A sound without one
// (thud-default and the game's own hit sounds) still ends as the hit lands. Toll of Time's bell keeps the pitch of
// the turn the hit lands on.
internal static class ReversedHitSounds
{
    private sealed record ReversedSound(AudioStreamWav Stream, float Length, float Lead);

    private sealed record Source(string Key, Func<AudioStream?> Load, string? ImpactName, float Pitch);

    private static readonly Dictionary<string, ReversedSound?> Reversed = new(StringComparer.Ordinal);
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<CardModel, StrongBox> Scheduled = new();
    // Hits closer together than this, for the same card, are one sound (an area attack strikes every enemy at once).
    private const double SameHit = 0.04;

    private sealed class StrongBox
    {
        internal double Until;
        internal readonly List<double> Hits = [];
    }

    private static double Now => Time.GetTicksMsec() / 1000.0;

    // A sound for the card's reversed hit was scheduled and its hit hasn't long passed.
    internal static bool WasScheduled(CardModel? card)
        => card is not null && Scheduled.TryGetValue(card, out var box) && Now <= box.Until;

    private static Source? SoundFor(CardModel? card)
    {
        if (card is TollOfTime toll)
            return new(ModSounds.BellToll, () => ModSounds.Load(ModSounds.BellToll), ModSounds.BellToll, toll.BellPitch);
        if (card is PerfectTiming)
            return new(ModSounds.AnvilDrop, () => ModSounds.Load(ModSounds.AnvilDrop), ModSounds.AnvilDrop, 1);
        if (AttackSounds.TmpSfxFor(card) is not { } sfx) return null;
        if (AttackSounds.ModSound(sfx) is { } name) return new(name, () => ModSounds.Load(name), name, 1);
        return new(sfx, () => LoadGame(sfx), null, 1);
    }

    private static AudioStream? LoadGame(string sfx)
    {
        try
        {
            string path = TmpSfx.GetPath(sfx);
            if (!string.IsNullOrEmpty(path) && ResourceLoader.Exists(path)
                && ResourceLoader.Load<AudioStream>(path) is { } stream) return stream;
        }
        catch { }
        // The supplied copies use dashes instead of underscores.
        return ModSounds.Load(sfx.Replace('_', '-'));
    }

    private static ReversedSound? Reverse(Source source)
    {
        if (Reversed.TryGetValue(source.Key, out var cached)
            && (cached is null || GodotObject.IsInstanceValid(cached.Stream))) return cached;
        ReversedSound? result = null;
        try
        {
            if (source.Load() is { } stream && stream.InstantiatePlayback() is { } playback)
            {
                int rate = (int)AudioServer.GetMixRate();
                int total = (int)Math.Ceiling(stream.GetLength() * rate);
                var frames = new List<Vector2>(total);
                playback.Start(0);
                while (frames.Count < total)
                {
                    var chunk = playback.MixAudio(1f, Math.Min(4096, total - frames.Count));
                    if (chunk.Length == 0) break;
                    frames.AddRange(chunk);
                }
                // Silence at either end would move the reversed sound away from the hit.
                const float silent = 0.002f;
                int first = frames.FindIndex(frame => Math.Abs(frame.X) > silent || Math.Abs(frame.Y) > silent);
                int last = frames.FindLastIndex(frame => Math.Abs(frame.X) > silent || Math.Abs(frame.Y) > silent);
                if (first >= 0 && last > first)
                {
                    var data = new byte[(last - first + 1) * 4];
                    int offset = 0;
                    for (int i = last; i >= first; i--)
                    {
                        short left = (short)Math.Clamp(frames[i].X * 32767f, -32768f, 32767f);
                        short right = (short)Math.Clamp(frames[i].Y * 32767f, -32768f, 32767f);
                        data[offset++] = (byte)left;
                        data[offset++] = (byte)(left >> 8);
                        data[offset++] = (byte)right;
                        data[offset++] = (byte)(right >> 8);
                    }
                    var reversed = new AudioStreamWav
                    {
                        Format = AudioStreamWav.FormatEnum.Format16Bits, Stereo = true, MixRate = rate, Data = data
                    };
                    float length = (last - first + 1) / (float)rate;
                    // The impact, counted from the start of the reversed sound: the frames after it in the file.
                    float lead = length;
                    if (source.ImpactName is { } name && ModSounds.ImpactTime(name) is { } impact)
                    {
                        int frame = Math.Clamp((int)Math.Round(impact * rate), first, last);
                        lead = (last - frame) / (float)rate;
                    }
                    result = new ReversedSound(reversed, length, lead);
                }
            }
        }
        catch (Exception error)
        {
            MainFile.Logger.Warn($"Could not reverse the {source.Key} sound: {error.Message}");
        }
        Reversed[source.Key] = result;
        return result;
    }

    // Plays the reversed hit sound of the Delayed damage so that it reaches its impact at each of the given hit
    // times (seconds from now). Reverberations' hits play it at their share of the volume, capped at full volume.
    // Playtest 30: speed is the Delayed damage's playback speed; a sped-up sequence plays its sounds faster too.
    internal static void Schedule(DelayedAttack entry, IEnumerable<float> impacts, float speed = 1f)
    {
        try
        {
            if (entry.Source is not { } card || SoundFor(card) is not { } source
                || Engine.GetMainLoop() is not SceneTree tree) return;
            if (Reverse(source) is not { } sound) return;
            float volume = Math.Min(1f, entry.EchoVolume ?? 1f) * ModSounds.VolumeOf(source.Key);
            float pitch = Math.Clamp(source.Pitch * Math.Max(1f, speed), 0.05f, 5f);
            var box = Scheduled.GetValue(card, _ => new StrongBox());
            double now = Now;
            box.Hits.RemoveAll(hit => hit < now - 1);
            foreach (float impact in impacts)
            {
                double hit = now + Math.Max(0, impact);
                box.Until = Math.Max(box.Until, hit + 1.5);
                if (box.Hits.Any(other => Math.Abs(other - hit) < SameHit)) continue;
                box.Hits.Add(hit);
                HitSounds.Log($"reversed {source.Key} for {card.Id.Entry}, hit in {impact:0.000} s at pitch {pitch:0.00}");
                PlayReachingImpactIn(tree, sound, Math.Max(0, impact), volume, pitch);
            }
        }
        catch (Exception error)
        {
            MainFile.Logger.Warn($"Could not schedule the reversed hit sound: {error.Message}");
        }
    }

    private static void PlayReachingImpactIn(SceneTree tree, ReversedSound sound, float untilHit, float volume, float pitch)
    {
        float gain = ModSounds.Gain(volume);
        if (gain <= 0) return;
        void Start(float from)
        {
            var player = new AudioStreamPlayer
            {
                Stream = sound.Stream, VolumeDb = Mathf.LinearToDb(gain), PitchScale = pitch
            };
            player.Finished += player.QueueFree;
            tree.Root.AddChild(player);
            player.Play(from);
        }
        // At another pitch the sound reaches its impact sooner or later.
        float lead = sound.Lead / pitch;
        // A sound whose impact is further in than the time left starts part of the way in, so it still hits on time.
        if (lead <= untilHit) tree.CreateTimer(untilHit - lead).Timeout += () => Start(0);
        else Start(Math.Min(sound.Length, (lead - untilHit) * pitch));
    }
}
