using Chronoskimmer.ChronoskimmerCode.Powers;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Audio.Debug;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Audio;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace Chronoskimmer.ChronoskimmerCode.UI;

// Playtest 31: while a player has Accelerate's power (ChronoskimmerWrathPower), that player's animations and sounds
// play 50% faster, and so does the music for the accelerated player. The "Accelerate speed-up" setting (Sounds)
// turns this off. Each peer reads the power from the shared combat state, so in multiplayer everyone sees and hears
// an accelerated player sped up; the music is only sped up on the accelerated player's own game.
// - Animations: the player's Spine animation state plays at 1.5x (MegaAnimationState.SetTimeScale), and the delay
//   between the attack animation and its damage is shortened to match.
// - Sounds: sounds played while the player's card or attack is running. The mod's own sounds and the game's Godot
//   audio files (NDebugAudioManager) play at a 1.5x pitch scale, which plays them 50% faster. The game's FMOD one-shot
//   events are started as an FMOD event instance with a 1.5x pitch when the game's FMOD add-on offers one; otherwise
//   they play as usual.
// - Music: the FMOD music events held by the game's audio nodes get a 1.5x pitch while the local player is
//   accelerated, and 1x again afterwards.
// A higher pitch scale is how Godot and FMOD play a sound faster, so these sounds are also higher.
internal static class AcceleratePlayback
{
    internal const float Rate = 1.5f;
    private static readonly AsyncLocal<Creature?> Actor = new();
    private static bool _hooked;
    private static double _nextScan;
    private static readonly Dictionary<ulong, float> Animations = new();
    private static readonly HashSet<ulong> MusicEvents = [];
    private static bool _loggedNoMusic;

    internal static bool IsAccelerated(Creature? creature)
        => ChronoskimmerConfig.AccelerateSpeedUp && creature is { IsAlive: true }
            && creature.GetPower<ChronoskimmerWrathPower>() is not null;

    // The speed of the sounds played in this flow: 1.5 while an accelerated player's card or attack runs.
    internal static float SoundRate => IsAccelerated(Actor.Value) ? Rate : 1f;

    internal static void Ensure()
    {
        if (_hooked || Engine.GetMainLoop() is not SceneTree tree) return;
        _hooked = true;
        tree.ProcessFrame += Update;
    }

    private static void Update()
    {
        double now = Time.GetTicksMsec() / 1000.0;
        if (now < _nextScan) return;
        _nextScan = now + 0.25;
        try { UpdateAnimations(); }
        catch (Exception error) { MainFile.Logger.Warn($"Could not set Accelerate's animation speed: {error.Message}"); }
        try { UpdateMusic(); }
        catch (Exception error) { MainFile.Logger.Warn($"Could not set Accelerate's music speed: {error.Message}"); }
    }

    private static ICombatState? Combat
        => CombatManager.Instance is { IsInProgress: true } manager && !manager.IsOverOrEnding
            ? manager.DebugOnlyGetState() : null;

    private static void UpdateAnimations()
    {
        if (Combat is not { } combat || NCombatRoom.Instance is not { } room)
        {
            Animations.Clear();
            return;
        }
        foreach (var creature in combat.PlayerCreatures)
        {
            if (room.GetCreatureNode(creature)?.Visuals?.SpineBody is not { } sprite || !sprite.IsAnimationStateReady())
                continue;
            float scale = IsAccelerated(creature) ? Rate : 1f;
            ulong id = creature.GetHashCode() is var hash ? (ulong)(uint)hash : 0;
            // Only touch a creature the mod sped up, so the game's own time scales are left alone otherwise.
            if (scale == 1f && !Animations.ContainsKey(id)) continue;
            if (Animations.TryGetValue(id, out float applied) && applied == scale) continue;
            using var state = sprite.GetAnimationState();
            state.SetTimeScale(scale);
            if (scale == 1f) Animations.Remove(id);
            else Animations[id] = scale;
            HitSounds.Log($"Accelerate: animations of {creature.Player?.NetId} at {scale:0.0}x");
        }
    }

    private static void UpdateMusic()
    {
        bool accelerated = Combat is { } combat && LocalContext.GetMe(combat) is { } me && IsAccelerated(me.Creature);
        if (!accelerated && MusicEvents.Count == 0) return;
        float pitch = accelerated ? Rate : 1f;
        var found = new List<GodotObject>();
        foreach (var node in new Node?[] { NRunMusicController.Instance?._proxy, NAudioManager.Instance?._audioNode })
            if (node is not null && GodotObject.IsInstanceValid(node)) CollectMusicEvents(node, found);
        if (found.Count == 0 && accelerated && !_loggedNoMusic)
        {
            _loggedNoMusic = true;
            MainFile.Logger.Info("[Accelerate] no FMOD music event was found to speed up.");
        }
        foreach (var music in found)
        {
            ulong id = music.GetInstanceId();
            if (!accelerated && !MusicEvents.Contains(id)) continue;
            try
            {
                if (music.Get("pitch").VariantType == Variant.Type.Float && Math.Abs(music.Get("pitch").AsSingle() - pitch) < 0.001f)
                    continue;
                if (music.HasMethod("set_pitch")) music.Call("set_pitch", pitch);
                else music.Set("pitch", pitch);
                if (accelerated) MusicEvents.Add(id);
                HitSounds.Log($"Accelerate: music event {id} at pitch {pitch:0.0}");
            }
            catch (Exception error)
            {
                MainFile.Logger.Warn($"Could not set the music's pitch: {error.Message}");
            }
        }
        if (!accelerated) MusicEvents.Clear();
    }

    // FMOD event instances (the FMOD add-on's FmodEvent) that the node keeps under a name mentioning music.
    private static void CollectMusicEvents(GodotObject node, List<GodotObject> found)
    {
        foreach (var property in node.GetPropertyList())
        {
            string name = property["name"].AsString();
            if (!name.Contains("music", StringComparison.OrdinalIgnoreCase)
                && !name.Contains("bgm", StringComparison.OrdinalIgnoreCase)) continue;
            Collect(node.Get(name), found, 0);
        }
    }

    private static void Collect(Variant value, List<GodotObject> found, int depth)
    {
        if (depth > 2) return;
        switch (value.VariantType)
        {
            case Variant.Type.Object:
                if (value.AsGodotObject() is { } obj && GodotObject.IsInstanceValid(obj)
                    && obj.GetClass().Contains("FmodEvent", StringComparison.Ordinal) && !found.Contains(obj))
                    found.Add(obj);
                break;
            case Variant.Type.Array:
                foreach (var item in value.AsGodotArray()) Collect(item, found, depth + 1);
                break;
            case Variant.Type.Dictionary:
                foreach (var item in value.AsGodotDictionary().Values) Collect(item, found, depth + 1);
                break;
        }
    }

    // FMOD one-shot through the FMOD add-on, at the given pitch. False if the add-on can't do it here.
    private static bool TryPlayFmod(string path, float volume, Dictionary<string, float>? parameters, float pitch)
    {
        try
        {
            if (!Engine.HasSingleton("FmodServer")) return false;
            var server = Engine.GetSingleton("FmodServer");
            if (!server.HasMethod("create_event_instance")) return false;
            if (server.Call("create_event_instance", path).AsGodotObject() is not { } instance
                || !GodotObject.IsInstanceValid(instance) || !instance.HasMethod("start")) return false;
            if (instance.HasMethod("set_volume")) instance.Call("set_volume", volume);
            if (instance.HasMethod("set_pitch")) instance.Call("set_pitch", pitch);
            if (parameters is not null && instance.HasMethod("set_parameter_by_name"))
                foreach (var (name, value) in parameters) instance.Call("set_parameter_by_name", name, value);
            instance.Call("start");
            if (instance.HasMethod("release")) instance.Call("release");
            HitSounds.Log($"Accelerate: FMOD {path} at pitch {pitch:0.0}");
            return true;
        }
        catch (Exception error)
        {
            MainFile.Logger.Warn($"Could not play {path} faster: {error.Message}");
            return false;
        }
    }

    // The player whose card is being played, or who attacks, owns the sounds and animation of this flow.
    [HarmonyPatch(typeof(CardModel), nameof(CardModel.OnPlayWrapper))]
    private static class TrackCardPlay
    {
        private static void Prefix(CardModel __instance, out Creature? __state)
        {
            __state = Actor.Value;
            Actor.Value = __instance.Owner?.Creature;
        }

        private static void Postfix(Creature? __state) => Actor.Value = __state;
    }

    [HarmonyPatch(typeof(AttackCommand), nameof(AttackCommand.Execute))]
    private static class TrackAttack
    {
        // Runs before the mod's other attack patches, so a timed hit sound already sees the shorter delay.
        [HarmonyPriority(Priority.First)]
        private static void Prefix(AttackCommand __instance, out Creature? __state)
        {
            __state = Actor.Value;
            if (__instance.Attacker is { IsPlayer: true } attacker) Actor.Value = attacker;
            if (IsAccelerated(__instance.Attacker) && !Shortened.TryGetValue(__instance, out _))
            {
                Shortened.Add(__instance, new object());
                __instance._attackerAnimDelay /= Rate;
            }
        }

        private static void Postfix(Creature? __state) => Actor.Value = __state;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<AttackCommand, object> Shortened = new();

    // The game's Godot audio files: the player they come from was just picked from the free list and started.
    [HarmonyPatch(typeof(NDebugAudioManager), nameof(NDebugAudioManager.Play))]
    private static class SpeedUpDebugSound
    {
        private static void Postfix(NDebugAudioManager __instance, int __result)
        {
            float rate = SoundRate;
            if (rate == 1f) return;
            try
            {
                foreach (var playing in __instance._playingSounds)
                {
                    if (playing.id != __result) continue;
                    if (playing.player is { } player && GodotObject.IsInstanceValid(player)) player.PitchScale *= rate;
                    break;
                }
            }
            catch (Exception error)
            {
                MainFile.Logger.Warn($"Could not play a game sound faster: {error.Message}");
            }
        }
    }

    [HarmonyPatch(typeof(NAudioManager), nameof(NAudioManager.PlayOneShot), [typeof(string), typeof(float)])]
    private static class SpeedUpOneShot
    {
        [HarmonyPriority(Priority.Last)]
        private static bool Prefix(string path, float volume, bool __runOriginal)
            => !__runOriginal || SoundRate == 1f || !TryPlayFmod(path, volume, null, SoundRate);
    }

    [HarmonyPatch(typeof(NAudioManager), nameof(NAudioManager.PlayOneShot),
        [typeof(string), typeof(Dictionary<string, float>), typeof(float)])]
    private static class SpeedUpOneShotWithParameters
    {
        [HarmonyPriority(Priority.Last)]
        private static bool Prefix(string path, Dictionary<string, float> parameters, float volume, bool __runOriginal)
            => !__runOriginal || SoundRate == 1f || !TryPlayFmod(path, volume, parameters, SoundRate);
    }
}
