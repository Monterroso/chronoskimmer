using Chronoskimmer.ChronoskimmerCode.Cards;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Saves;

namespace Chronoskimmer.ChronoskimmerCode.UI;

// Playtest 27: the supplied sounds (Chronoskimmer/sounds). They play through Godot, like the Delayed damage
// fireworks, and follow the game's Master and SFX volume settings.
internal static class ModSounds
{
    internal const string BellToll = "bell-toll";
    internal const string BellTense = "bell-tense";
    internal const string TickOddA = "clock-ticking-rough-1a";
    internal const string TickOddB = "clock-ticking-rough-1b";
    internal const string TickEvenA = "clock-ticking-rough-2a";
    internal const string TickEvenB = "clock-ticking-rough-2b";
    internal const string OldTicking = "old-clock-ticking";
    // Playtest 29: the new supplied sounds.
    internal const string ThudDefault = "thud-default";
    internal const string BookClap = "book-clap";
    internal const string MetalBonk = "metal-bonk";
    internal const string CoinFlick = "coin-flick";
    internal const string BookPageTurn = "book-page-turn";
    internal const string Scry = "scry";
    internal const string Snap = "snap";
    internal const string AnvilDrop = "anvil-drop";
    internal const string MetalPipe = "jixaw-metal-pipe-falling-sound";
    private const string ReverbBus = "ChronoskimmerReverb";

    private static readonly Dictionary<string, AudioStream> Streams = new();
    private static readonly Dictionary<string, float?> Impacts = new();

    // Playtest 29: the attack sounds carry an "Impact Time" Vorbis comment, in seconds from the start of the file: the
    // moment the hit lands. Godot 4.5 keeps an Ogg file's comments in AudioStreamOggVorbis.Tags, so the time is read
    // from the sound itself. These copies of the supplied values are used only if the tag can't be read.
    private static readonly Dictionary<string, float> KnownImpacts = new()
    {
        [BellToll] = 0.32f, [AnvilDrop] = 0.52f, [MetalPipe] = 0.52f, [BookClap] = 0.13f, [MetalBonk] = 0.24f,
        [CoinFlick] = 0.87f,
    };

    // Playtest 29-1: the supplied files range from -35 to -9 LUFS, so some played far louder than others. Each one is
    // brought to -18 LUFS by a fixed gain in decibels, measured from the files with ffmpeg (EBU R128 integrated
    // loudness), and capped so that its loudest sample stays 0.5 dB under full scale. The files themselves are
    // unchanged; ChronoskimmerConfig.NormalizeSoundVolume turns the correction off.
    private static readonly Dictionary<string, float> LoudnessGainDb = new()
    {
        ["anvil-drop"] = -3.5f, // -14.5 LUFS, peak -2.0 dB
        ["bell-tense"] = -0.3f, // -22.2 LUFS, peak -0.2 dB
        ["bell-toll"] = -8.9f, // -9.1 LUFS, peak 0.0 dB
        ["book-clap"] = -2.2f, // -15.8 LUFS, peak 0.0 dB
        ["book-page-turn"] = 6.3f, // -24.3 LUFS, peak -6.8 dB (playtest 31 file)
        ["clock-ticking-rough-1a"] = 3.2f, // -24.7 LUFS, peak -3.7 dB
        ["clock-ticking-rough-1b"] = 8.4f, // -28.0 LUFS, peak -8.9 dB
        ["clock-ticking-rough-2a"] = 8.0f, // -26.9 LUFS, peak -8.5 dB
        ["clock-ticking-rough-2b"] = 3.0f, // -25.6 LUFS, peak -3.5 dB
        ["coin-flick"] = -3.4f, // -14.6 LUFS, peak 0.0 dB
        ["firework-blast"] = 1.7f, // -32.4 LUFS, peak -2.2 dB
        ["firework-large-blast"] = -0.5f, // -25.9 LUFS, peak 0.0 dB
        ["firework-launch"] = 6.6f, // -24.6 LUFS, peak -7.4 dB
        ["firework-twinkle"] = 0.2f, // -24.6 LUFS, peak -0.7 dB
        ["grandfather-clock-chime"] = -5.7f, // -12.3 LUFS, peak -0.6 dB
        ["jixaw-metal-pipe-falling-sound"] = -2.8f, // -15.2 LUFS, peak -4.8 dB
        ["metal-bonk"] = -1.8f, // -16.2 LUFS, peak -0.2 dB
        ["old-clock-ticking"] = 14.1f, // -35.3 LUFS, peak -14.6 dB
        ["scry"] = 7.0f, // -25.0 LUFS, peak -12.6 dB
        ["snap"] = 1.8f, // -30.3 LUFS, peak -2.3 dB
        ["thud-default"] = 8.2f, // -26.2 LUFS, peak -9.3 dB
        ["blunt-attack"] = -3.1f, // -14.9 LUFS, peak -2.1 dB
        ["heavy-attack"] = -1.4f, // -16.6 LUFS, peak -1.1 dB
        ["slash-attack"] = 4.1f, // -22.1 LUFS, peak -9.6 dB
    };

    // The linear factor that brings a supplied sound to the shared loudness (1 for an unknown name or when off),
    // times the sound's own volume (VolumeOf).
    internal static float Loudness(string name)
        => (ChronoskimmerConfig.NormalizeSoundVolume && LoudnessGainDb.TryGetValue(name, out float db)
            ? Mathf.DbToLinear(db) : 1f) * VolumeOf(name);

    private static float GameVolume
    {
        get
        {
            var settings = SaveManager.Instance.SettingsSave;
            float volume = settings.VolumeMaster * settings.VolumeSfx;
            // The same curve the firework sounds use, so the mod's sounds sit at a similar level.
            return volume * volume * 5.2f * Mathf.Clamp(ChronoskimmerConfig.SoundVolumePercent / 100f, 0, 1);
        }
    }

    // Playtest 30: Just Lucky's coin-flick plays at 90% of its volume, wherever it is played (its timed hit, its
    // reversed Delayed hit and Reverberations' echo), with or without "Even sound volume".
    private static float VolumeOf(string name) => name == CoinFlick ? 0.9f : 1f;

    // The gain the mod's sounds play at, for a sound at the given share of its volume.
    internal static float Gain(float volume) => GameVolume * volume;

    private static Node? Root => Engine.GetMainLoop() is SceneTree tree ? tree.Root : null;

    // A supplied sound by its file name without the extension: an Ogg file, or a WAV file (thud-default).
    internal static AudioStream? Load(string name)
    {
        if (Streams.TryGetValue(name, out var stream) && GodotObject.IsInstanceValid(stream)) return stream;
        foreach (string extension in (string[])[".ogg", ".wav", ".mp3"])
        {
            string path = $"{MainFile.ResPath}/sounds/{name}{extension}";
            if (!ResourceLoader.Exists(path)) continue;
            stream = ResourceLoader.Load<AudioStream>(path);
            if (stream is null) continue;
            Streams[name] = stream;
            return stream;
        }
        return null;
    }

    // The moment of impact in a supplied attack sound, in seconds from its start, or null if it has none.
    internal static float? ImpactTime(string name)
    {
        if (Impacts.TryGetValue(name, out var cached)) return cached;
        float? impact = null;
        string from = "none";
        try
        {
            if (Load(name) is AudioStreamOggVorbis ogg)
                foreach (var (key, value) in ogg.Tags)
                {
                    string tag = key.AsString().Replace(" ", "").Replace("_", "").Replace("-", "");
                    if (!tag.Equals("impacttime", StringComparison.OrdinalIgnoreCase)) continue;
                    if (float.TryParse(value.AsString().Trim(), System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out float seconds) && seconds >= 0)
                    {
                        impact = seconds;
                        from = "file tag";
                    }
                    break;
                }
        }
        catch (Exception error)
        {
            MainFile.Logger.Warn($"Could not read the tags of {name}: {error.Message}");
        }
        if (impact is null && KnownImpacts.TryGetValue(name, out float known))
        {
            impact = known;
            from = "built-in value";
        }
        Impacts[name] = impact;
        MainFile.Logger.Info($"[Sounds] impact time of {name}: {(impact is { } time ? $"{time:0.###} s" : "none")} ({from})");
        return impact;
    }

    // Plays a sound once. pitchVariance 0.05 picks a random pitch between -5% and +5% around pitch.
    internal static void Play(string name, float volume = 1, float pitchVariance = 0, float pitch = 1)
    {
        HitSounds.RecordMod(name, volume, pitchVariance, pitch);
        PlayQuiet(name, volume, pitchVariance, pitch);
    }

    // Plays a sound once without recording it as the hit sound of the attack that is running, if any.
    internal static void PlayQuiet(string name, float volume = 1, float pitchVariance = 0, float pitch = 1)
    {
        try
        {
            float gain = GameVolume * volume * Loudness(name);
            if (gain <= 0 || Root is not { } root || Load(name) is not { } stream) return;
            var player = new AudioStreamPlayer
            {
                Stream = stream,
                VolumeDb = Mathf.LinearToDb(gain),
                // Playtest 31: an accelerated player's sounds play 50% faster (AcceleratePlayback).
                PitchScale = Math.Max(0.05f, (pitch + (float)GD.RandRange(-pitchVariance, pitchVariance))
                    * AcceleratePlayback.SoundRate)
            };
            player.Finished += player.QueueFree;
            root.AddChild(player);
            player.Play();
        }
        catch (Exception error)
        {
            MainFile.Logger.Warn($"Could not play {name}: {error.Message}");
        }
    }

    // A looping sound whose volume can change while it plays. Stop it with Stop().
    internal sealed class Loop
    {
        private readonly AudioStreamPlayer _player;
        private readonly float _loudness;
        private float _volume;

        private Loop(AudioStreamPlayer player, float volume, float loudness)
        {
            _player = player;
            _volume = volume;
            _loudness = loudness;
        }

        internal static Loop? Start(string name, float volume = 1, bool reverb = false)
        {
            try
            {
                if (Root is not { } root || Load(name) is not { } source) return null;
                var stream = (AudioStream)source.Duplicate();
                if (stream is AudioStreamOggVorbis ogg) ogg.Loop = true;
                var player = new AudioStreamPlayer { Stream = stream, Bus = reverb ? ReverbBusName() : "Master" };
                root.AddChild(player);
                var loop = new Loop(player, volume, Loudness(name));
                loop.Apply();
                player.Play();
                return loop;
            }
            catch (Exception error)
            {
                MainFile.Logger.Warn($"Could not loop {name}: {error.Message}");
                return null;
            }
        }

        internal float Volume
        {
            set
            {
                _volume = value;
                Apply();
            }
        }

        private void Apply()
        {
            if (!GodotObject.IsInstanceValid(_player)) return;
            float gain = GameVolume * _volume * _loudness;
            _player.VolumeDb = gain <= 0 ? -80 : Mathf.LinearToDb(gain);
        }

        internal void Stop()
        {
            if (GodotObject.IsInstanceValid(_player)) _player.QueueFree();
        }
    }

    internal const float RealityTickSeconds = 3f;

    // Playtest 32-1: plays single ticks cut from a ticking recording, one every interval, the first one interval after
    // it starts. old-clock-ticking ticks about once a second; its ticks start at about 0.78 s and 1.76 s (a tick and a
    // tock), each about 0.33 s long, found with ffmpeg's silencedetect. The two alternate.
    internal sealed class SparseTicks
    {
        private static readonly (float From, float Length)[] OldClockTicks = [(0.74f, 0.42f), (1.72f, 0.40f)];

        private readonly string _name;
        private readonly bool _reverb;
        private readonly Godot.Timer _timer;
        private readonly List<AudioStreamPlayer> _playing = [];
        private int _next;

        private SparseTicks(string name, bool reverb, Godot.Timer timer)
        {
            _name = name;
            _reverb = reverb;
            _timer = timer;
        }

        internal static SparseTicks? Start(string name, float interval, bool reverb = false)
        {
            try
            {
                if (Root is not { } root || Load(name) is null) return null;
                var timer = new Godot.Timer { WaitTime = interval, OneShot = false, Autostart = false };
                var ticks = new SparseTicks(name, reverb, timer);
                timer.Timeout += ticks.Tick;
                root.AddChild(timer);
                timer.Start();
                return ticks;
            }
            catch (Exception error)
            {
                MainFile.Logger.Warn($"Could not start the ticking of {name}: {error.Message}");
                return null;
            }
        }

        private void Tick()
        {
            try
            {
                float gain = GameVolume * Loudness(_name);
                if (gain <= 0 || Root is not { } root || Load(_name) is not { } source) return;
                var stream = (AudioStream)source.Duplicate();
                if (stream is AudioStreamOggVorbis ogg) ogg.Loop = false;
                var (from, length) = OldClockTicks[_next++ % OldClockTicks.Length];
                var player = new AudioStreamPlayer
                {
                    Stream = stream, Bus = _reverb ? ReverbBusName() : "Master", VolumeDb = Mathf.LinearToDb(gain)
                };
                root.AddChild(player);
                _playing.Add(player);
                player.Play(from);
                root.GetTree().CreateTimer(length).Timeout += () =>
                {
                    _playing.Remove(player);
                    if (GodotObject.IsInstanceValid(player)) player.QueueFree();
                };
            }
            catch (Exception error)
            {
                MainFile.Logger.Warn($"Could not play a tick of {_name}: {error.Message}");
            }
        }

        internal void Stop()
        {
            if (GodotObject.IsInstanceValid(_timer)) _timer.QueueFree();
            foreach (var player in _playing)
                if (GodotObject.IsInstanceValid(player)) player.QueueFree();
            _playing.Clear();
        }
    }

    // A bus with a reverb effect, created once and routed to Master.
    private static string ReverbBusName()
    {
        if (AudioServer.GetBusIndex(ReverbBus) >= 0) return ReverbBus;
        int index = AudioServer.BusCount;
        AudioServer.AddBus(index);
        AudioServer.SetBusName(index, ReverbBus);
        AudioServer.SetBusSend(index, "Master");
        AudioServer.AddBusEffect(index, new AudioEffectReverb { RoomSize = 0.85f, Damping = 0.4f, Wet = 0.45f, Dry = 0.8f, Spread = 1 });
        return ReverbBus;
    }

    // Playtest 28: On a Timer ticks once a second while it is in the local player's Draw Pile, with the supplied
    // clock-ticking-rough sounds instead of a loop: 1a or 1b (picked at random) on odd ticks, 2a or 2b on even ones.
    // The ticks get louder as the card nears the top. When the card is about to be drawn, its status effect flashes on
    // each tick, so the blink follows the clock.
    // Playtest 31: the volume is 1 / (POS / ED), where POS is the position of the first On a Timer from the top of the
    // Draw Pile (1 is the top card) and ED the number of cards drawn at the start of the turn, with every modifier
    // (the game's hand-draw hook, which counts each On a Timer, Pael's Blood, Machine Learning, Mind Rot, ...).
    // Anything above 1, or not a number, plays at full volume. For example, 30th with 7 drawn a turn plays at 23.3%.
    internal static class TimerTicking
    {
        private const double Interval = 1.0;
        private static bool _hooked;
        private static double _nextTick;
        private static int _tick;

        internal static void Ensure()
        {
            if (_hooked || Engine.GetMainLoop() is not SceneTree tree) return;
            _hooked = true;
            tree.ProcessFrame += Update;
        }

        internal static float VolumeAt(int position, int drawn)
        {
            float volume = 1f / ((float)position / drawn);
            return float.IsFinite(volume) && volume <= 1f ? Math.Max(0, volume) : 1f;
        }

        private static void Update()
        {
            double now = Time.GetTicksMsec() / 1000.0;
            int position = 0;
            int drawn = 0;
            Powers.OnATimerPower? power = null;
            try
            {
                if (CombatManager.Instance is { IsInProgress: true } manager
                    && !manager.IsOverOrEnding && manager.DebugOnlyGetState() is { } combat
                    && LocalContext.GetMe(combat) is { } me)
                {
                    var draw = PileType.Draw.GetPile(me).Cards;
                    for (int i = 0; i < draw.Count; i++)
                        if (draw[i] is OnATimer) { position = i + 1; break; }
                    power = me.Creature.GetPower<Powers.OnATimerPower>();
                    if (position > 0) drawn = Powers.OnATimerPower.HandDraw(me, combat);
                }
            }
            catch { position = 0; }

            if (position == 0)
            {
                // The next time the card is in the Draw Pile, the clock starts again from its first tick.
                _tick = 0;
                _nextTick = 0;
                return;
            }
            if (now < _nextTick) return;
            _nextTick = _tick == 0 || now - _nextTick > Interval ? now + Interval : _nextTick + Interval;
            _tick++;
            if (ChronoskimmerConfig.TickingSounds)
            {
                bool a = GD.Randf() < 0.5f;
                string name = _tick % 2 == 1 ? (a ? TickOddA : TickOddB) : (a ? TickEvenA : TickEvenB);
                PlayQuiet(name, VolumeAt(position, drawn));
            }
            try
            {
                if (power is not null && power.AboutToBeDrawn) power.Flash();
            }
            catch (Exception error)
            {
                MainFile.Logger.Warn($"Could not flash On a Timer: {error.Message}");
            }
        }
    }
}
