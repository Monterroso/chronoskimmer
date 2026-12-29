using Chronoskimmer.ChronoskimmerCode.Cards;
using Chronoskimmer.ChronoskimmerCode.Powers;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Audio.Debug;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;

namespace Chronoskimmer.ChronoskimmerCode.UI;

// Playtest 28: the Chronoskimmer's attacks play the game's blunt_attack hit sound unless a card names its own.
// Dazzling Blow, Follow-up, The Long Game, Premeditated Murder, Inspiration, ...NOW! and Prophecy Fulfilled play
// heavy_attack. Toll of Time keeps its bell, Perfect Timing plays its anvil (playtest 28-1), and Temporal Byrd keeps God Byrd's
// sound.
// These are the game's own temporary sounds (TmpSfx), which NDebugAudioManager plays. The supplied blunt-attack,
// heavy-attack and slash-attack files in Chronoskimmer/sounds are only used if the game's copies can't be loaded.
internal static class AttackSounds
{
    internal static string? TmpSfxFor(CardModel? card) => card switch
    {
        TollOfTime or TemporalByrd or PerfectTiming => null,
        DazzlingBlow or FollowUp or TheLongGame or PremeditatedMurder or Inspiration or NowToken or ProphecyFulfilled
            => TmpSfx.heavyAttack,
        ChronoskimmerCard => TmpSfx.bluntAttack,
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
                    // The reversed sound ending on this hit has already played: the hit itself stays silent.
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
}

// Playtest 28 (prompt 27): Delayed damage plays its hit sound backwards, starting early so that the reversed sound
// ends as the hit lands. FMOD Studio events (most of the game's sounds) can't be played backwards from a mod: the
// game drives FMOD through a GDScript add-on and the Core API's FMOD::Sound and FMOD::Channel (the method in the
// linked FMOD answer) aren't reachable. The Chronoskimmer's hit sounds are Godot audio files instead, so each one is
// decoded once with Godot's AudioStreamPlayback.MixAudio, its samples are reversed in memory, and the result plays as
// an AudioStreamWav. Nothing is written to disk. Sounds that are FMOD events (for example God Byrd's attack, which
// Temporal Byrd plays) keep playing forwards.
internal static class ReversedHitSounds
{
    private static readonly Dictionary<string, AudioStreamWav?> Reversed = new(StringComparer.Ordinal);
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<CardModel, StrongBox> Scheduled = new();
    // Hits closer together than this, for the same card, are one sound (an area attack strikes every enemy at once).
    private const double SameHit = 0.04;

    private sealed class StrongBox
    {
        internal double Until;
        internal readonly List<double> Ends = [];
    }

    private static double Now => Time.GetTicksMsec() / 1000.0;

    // A sound for the card's reversed hit was scheduled and its hit hasn't long passed.
    internal static bool WasScheduled(CardModel? card)
        => card is not null && Scheduled.TryGetValue(card, out var box) && Now <= box.Until;

    private static (string Key, Func<AudioStream?> Load)? SoundFor(CardModel? card)
    {
        if (card is TollOfTime) return (ModSounds.BellToll, () => LoadMod($"{ModSounds.BellToll}.ogg"));
        if (card is PerfectTiming) return (PerfectTiming.AnvilDrop, () => LoadMod($"{PerfectTiming.AnvilDrop}.ogg"));
        if (AttackSounds.TmpSfxFor(card) is { } sfx) return (sfx, () => LoadGame(sfx));
        return null;
    }

    private static AudioStream? LoadMod(string file)
    {
        string path = $"{MainFile.ResPath}/sounds/{file}";
        return ResourceLoader.Exists(path) ? ResourceLoader.Load<AudioStream>(path) : null;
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
        return LoadMod(sfx.Replace('_', '-'));
    }

    private static AudioStreamWav? Reverse(string key, Func<AudioStream?> load)
    {
        if (Reversed.TryGetValue(key, out var cached) && (cached is null || GodotObject.IsInstanceValid(cached)))
            return cached;
        AudioStreamWav? result = null;
        try
        {
            if (load() is { } stream && stream.InstantiatePlayback() is { } playback)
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
                // Silence at either end would move the reversed sound's end away from the hit.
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
                    result = new AudioStreamWav
                    {
                        Format = AudioStreamWav.FormatEnum.Format16Bits, Stereo = true, MixRate = rate, Data = data
                    };
                }
            }
        }
        catch (Exception error)
        {
            MainFile.Logger.Warn($"Could not reverse the {key} sound: {error.Message}");
        }
        Reversed[key] = result;
        return result;
    }

    // Plays the reversed hit sound of the Delayed damage so that it ends at each of the given impact times (seconds
    // from now). Reverberations' hits play it at their share of the volume, capped at full volume.
    internal static void Schedule(DelayedAttack entry, IEnumerable<float> impacts)
    {
        try
        {
            if (entry.Source is not { } card || SoundFor(card) is not { } sound
                || Engine.GetMainLoop() is not SceneTree tree) return;
            if (Reverse(sound.Key, sound.Load) is not { } stream) return;
            float volume = Math.Min(1f, entry.EchoVolume ?? 1f);
            float length = (float)stream.GetLength();
            var box = Scheduled.GetValue(card, _ => new StrongBox());
            double now = Now;
            box.Ends.RemoveAll(end => end < now - 1);
            foreach (float impact in impacts)
            {
                double end = now + Math.Max(0, impact);
                box.Until = Math.Max(box.Until, end + 1.5);
                if (box.Ends.Any(other => Math.Abs(other - end) < SameHit)) continue;
                box.Ends.Add(end);
                PlayEndingAt(tree, stream, length, Math.Max(0, impact), volume);
            }
        }
        catch (Exception error)
        {
            MainFile.Logger.Warn($"Could not schedule the reversed hit sound: {error.Message}");
        }
    }

    private static void PlayEndingAt(SceneTree tree, AudioStream stream, float length, float untilImpact, float volume)
    {
        float gain = ModSounds.Gain(volume);
        if (gain <= 0) return;
        void Start(float from)
        {
            var player = new AudioStreamPlayer { Stream = stream, VolumeDb = Mathf.LinearToDb(gain) };
            player.Finished += player.QueueFree;
            tree.Root.AddChild(player);
            player.Play(from);
        }
        // A sound longer than the time left starts part of the way in, so it still ends on the hit.
        if (length <= untilImpact) tree.CreateTimer(untilImpact - length).Timeout += () => Start(0);
        else Start(length - untilImpact);
    }
}
