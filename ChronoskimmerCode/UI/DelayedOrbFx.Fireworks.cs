using Godot;
using MegaCrit.Sts2.Core.Saves;

namespace Chronoskimmer.ChronoskimmerCode.UI;

internal sealed partial class DelayedOrbFx
{
    private sealed class Firework
    {
        internal readonly List<Spark> Sparks = [];
        internal bool HasTwinkled;
    }

    private sealed class Spark
    {
        internal Vector2 Position;
        internal Vector2 Velocity;
        internal Color Color;
        internal float Angle;
        internal float Radius;
        internal float PopTime;
        internal float Age;
    }

    private const float StarLife = 0.17f;
    private static readonly Color FireworkTeal = new("00ffc6");
    private static readonly Dictionary<string, AudioStream> FireworkSounds = new();
    private readonly List<Firework> _fireworks = [];
    private readonly List<(string Name, float Delay)> _pendingSounds = [];
    private readonly Vector2[] _star = new Vector2[8];
    private Node2D? _fireworkLayer;

    private static int SparkCount(int damage)
        => Mathf.RoundToInt(Mathf.Lerp(7, 30, Mathf.Clamp(damage / 100f, 0, 1)));

    private void BurstFirework(Orb orb, Vector3 origin, bool fullBurst = true)
    {
        if (!IsVisibleInTree()) return;
        _fireworkLayer ??= CreateFireworkLayer();
        var firework = new Firework { HasTwinkled = !fullBurst };
        Color accent = Accent(orb.Entry);
        float radius = Radius(orb, origin.Z) * 0.5f;
        int damage = orb.Entry.Total;
        for (int i = 0, count = fullBurst ? SparkCount(damage) : 4; i < count; i++)
        {
            firework.Sparks.Add(new Spark
            {
                Position = Point(origin),
                Velocity = Vector2.Right.Rotated(GD.Randf() * Mathf.Tau)
                    * (float)GD.RandRange(55.0, 250.0) * _scale,
                Color = GD.Randf() < 0.5f ? FireworkTeal : accent,
                Angle = GD.Randf() * Mathf.Tau,
                Radius = radius,
                PopTime = (float)GD.RandRange(0.22, 0.9)
            });
        }
        _fireworks.Add(firework);
        if (fullBurst) PlayFireworkSound(damage < 30 ? "blast" : "large-blast");
    }

    private Node2D CreateFireworkLayer()
    {
        var layer = new Node2D();
        layer.Draw += DrawFireworks;
        AddChild(layer);
        return layer;
    }

    private void AdvanceFireworks(float dt)
    {
        for (int i = _pendingSounds.Count - 1; i >= 0; i--)
        {
            var (name, delay) = _pendingSounds[i];
            delay -= dt;
            if (delay <= 0)
            {
                _pendingSounds.RemoveAt(i);
                PlayFireworkSound(name);
            }
            else _pendingSounds[i] = (name, delay);
        }
        if (_fireworks.Count == 0) return;
        foreach (var firework in _fireworks)
        {
            foreach (var spark in firework.Sparks)
            {
                float previous = spark.Age;
                spark.Age += dt;
                float flight = Math.Max(0, Math.Min(spark.Age, spark.PopTime) - previous);
                spark.Velocity += Vector2.Down * (260 * _scale * flight);
                spark.Position += spark.Velocity * flight;
                if (!firework.HasTwinkled && spark.Age >= spark.PopTime)
                {
                    firework.HasTwinkled = true;
                    if (IsVisibleInTree()) PlayFireworkSound("twinkle");
                }
            }
            firework.Sparks.RemoveAll(spark => spark.Age >= spark.PopTime + StarLife);
        }
        _fireworks.RemoveAll(firework => firework.Sparks.Count == 0);
        _fireworkLayer?.QueueRedraw();
    }

    private void DrawFireworks()
    {
        if (_fireworkLayer is not { } layer) return;
        foreach (var firework in _fireworks)
        foreach (var spark in firework.Sparks)
        {
            float elapsed = spark.Age - spark.PopTime;
            if (elapsed < 0)
            {
                layer.DrawCircle(spark.Position, spark.Radius, spark.Color, antialiased: true);
                continue;
            }
            float fade = Mathf.Clamp(1 - elapsed / StarLife, 0, 1);
            float radius = spark.Radius * (1 + fade);
            for (int i = 0; i < _star.Length; i++)
                _star[i] = spark.Position + Vector2.Right.Rotated(spark.Angle + i * Mathf.Pi / 4)
                    * radius * (i % 2 == 0 ? 1 : 0.25f);
            layer.DrawColoredPolygon(_star, new Color(Colors.White.Lerp(spark.Color, 1 - fade), fade));
        }
    }

    private void ScheduleFireworkSound(string name, float delay)
    {
        if (delay <= 0) PlayFireworkSound(name);
        else _pendingSounds.Add((name, delay));
    }

    private void PlayFireworkSound(string name)
    {
        if (!IsVisibleInTree()) return;
        var settings = SaveManager.Instance.SettingsSave;
        float volume = settings.VolumeMaster * settings.VolumeSfx;
        float gain = FireworkGain(volume, ChronoskimmerConfig.FireworkVolumePercent);
        if (gain <= 0) return;
        if (!FireworkSounds.TryGetValue(name, out var stream))
        {
            stream = GD.Load<AudioStream>($"{MainFile.ResPath}/sounds/firework-{name}.ogg");
            if (stream is null) return;
            FireworkSounds[name] = stream;
        }
        var player = new AudioStreamPlayer { Stream = stream, VolumeDb = Mathf.LinearToDb(gain) };
        player.Finished += player.QueueFree;
        AddChild(player);
        player.Play();
    }

    private static float FireworkGain(float gameVolume, float percentage)
        => gameVolume * gameVolume * 5.2f * Mathf.Clamp(percentage / 100f, 0, 1);

    private void ClearFireworks()
    {
        _pendingSounds.Clear();
        _fireworks.Clear();
        _fireworkLayer?.QueueRedraw();
    }
}
