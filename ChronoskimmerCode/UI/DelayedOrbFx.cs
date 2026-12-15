using System.Runtime.CompilerServices;
using Chronoskimmer.ChronoskimmerCode.Powers;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace Chronoskimmer.ChronoskimmerCode.UI;

internal sealed partial class DelayedOrbFx : Control
{
    private enum Motion { Launch, Orbit, Strike, Particle }

    private sealed class Orb
    {
        internal required DelayedAttack Entry;
        internal Creature? Target;
        internal Vector3 Position;
        internal Vector3 Velocity;
        internal Vector3 Acceleration;
        internal Vector3 Destination;
        internal Motion Phase;
        internal float Age;
        internal float Duration;
        internal float Angle;
        internal float Tilt;
        internal float Size;
        internal float RadiusScale;
        internal float SpeedScale;
        internal bool NeedsForecast;
        internal readonly List<(Vector3 Point, float Age)> Trail = [];
        internal TaskCompletionSource? Hit;
    }

    private static readonly Color Teal = new("00ffc6");
    private static readonly Color Attack = new("ff0000");
    private static readonly Color Ability = new("d8d800");
    private static readonly Color Outline = new(0.161f, 0, 0.161f, 0.75f);
    private static readonly ConditionalWeakTable<NCombatUi, DelayedOrbFx> Layers = new();
    private readonly List<Orb> _orbs = [];
    private readonly Dictionary<object, (Vector3 Position, Vector3 Velocity)> _areaOrigins = new(ReferenceEqualityComparer.Instance);
    private float _scale = 1;

    private static DelayedOrbFx? Layer(bool create)
    {
        if (NCombatRoom.Instance?.Ui is not { } ui || !GodotObject.IsInstanceValid(ui) || !ui.IsInsideTree()) return null;
        if (Layers.TryGetValue(ui, out var existing)) return GodotObject.IsInstanceValid(existing) ? existing : null;
        if (!create || !ChronoskimmerConfig.DelayedDamageEffects) return null;
        var layer = new DelayedOrbFx { MouseFilter = MouseFilterEnum.Ignore, ZIndex = 24 };
        ui.AddChild(layer);
        layer.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        layer._scale = Math.Min(ui.GetViewportRect().Size.X / 1920, ui.GetViewportRect().Size.Y / 1080);
        Layers.Add(ui, layer);
        return layer;
    }

    internal static void Queued(Creature? target, DelayedAttack entry)
    {
        if (!ChronoskimmerConfig.DelayedDamageEffects || Layer(create: true) is not { } layer) return;
        int limit = target is null ? ChronoskimmerConfig.AreaOrbs : ChronoskimmerConfig.OrbsPerEnemy;
        if (!layer.HasRoom(target, limit)) return;
        var origin = layer.CreatureBounds(entry.Dealer)?.GetCenter() ?? layer.Size * new Vector2(0.22f, 0.52f);
        var orb = layer.Create(entry, target, new Vector3(origin.X, origin.Y, 0));
        orb.Phase = Motion.Launch;
        orb.NeedsForecast = true;
        layer._orbs.Add(orb);
    }

    internal static void Replace(DelayedAttack original, DelayedAttack replacement)
    {
        if (Layer(create: false) is not { } layer) return;
        foreach (var orb in layer._orbs.Where(orb => ReferenceEquals(orb.Entry, original)))
        {
            orb.Entry = replacement;
            orb.Size = Diameter(replacement.Total);
        }
    }

    internal static Task Strike(Creature target, DelayedAttack entry)
    {
        if (!ChronoskimmerConfig.DelayedDamageEffects || Layer(create: false) is not { } layer
            || layer.CreatureBounds(target) is not { } bounds) return Task.CompletedTask;
        var orb = layer._orbs.FirstOrDefault(orb => orb.Target == target && ReferenceEquals(orb.Entry, entry)
            && orb.Phase is Motion.Launch or Motion.Orbit);
        if (orb is null && entry.AreaGroup is { } area)
        {
            var areaOrb = layer._orbs.FirstOrDefault(candidate => candidate.Target is null
                && ReferenceEquals(area, candidate.Entry.AreaGroup));
            if (areaOrb is not null)
            {
                layer._areaOrigins[area] = (areaOrb.Position, areaOrb.Velocity);
                layer._orbs.Remove(areaOrb);
                if (entry.Dealer.CombatState is { } combat)
                    foreach (var enemy in combat.HittableEnemies)
                    {
                        var branch = DelayedDamagePower.Entries(enemy).FirstOrDefault(candidate =>
                            ReferenceEquals(candidate.AreaGroup, area) && !DelayedDamagePower.IsDeferred(candidate));
                        if (branch is null || enemy == target || !layer.HasRoom(enemy, ChronoskimmerConfig.OrbsPerEnemy)) continue;
                        var child = layer.Create(branch, enemy, areaOrb.Position);
                        child.Velocity = areaOrb.Velocity;
                        child.Phase = Motion.Launch;
                        child.NeedsForecast = true;
                        layer._orbs.Add(child);
                    }
            }
            if (layer.HasRoom(target, ChronoskimmerConfig.OrbsPerEnemy)
                && layer._areaOrigins.TryGetValue(area, out var origin))
            {
                orb = layer.Create(entry, target, origin.Position);
                orb.Velocity = origin.Velocity;
                layer._orbs.Add(orb);
            }
        }
        if (orb is null) return Task.CompletedTask;

        var center = bounds.GetCenter();
        var impact = new Vector3(center.X, center.Y, 0);
        orb.Phase = Motion.Strike;
        orb.Age = 0;
        orb.Duration = 0.24f;
        orb.Destination = impact;
        orb.Acceleration = 2 * (impact - orb.Position - orb.Velocity * orb.Duration) / (orb.Duration * orb.Duration);
        var hit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        orb.Hit = hit;
        return layer.WaitForImpact(hit.Task);
    }

    private bool HasRoom(Creature? target, int limit)
        => _orbs.Count(orb => orb.Target == target && orb.Phase is not Motion.Particle) < limit;

    private async Task WaitForImpact(Task impact)
    {
        var timer = GetTree().CreateTimer(0.65);
        async Task Timeout() => await ToSignal(timer, SceneTreeTimer.SignalName.Timeout);
        // The visual cannot keep the turn locked if its scene stops processing.
        await Task.WhenAny(impact, Timeout());
    }

    private static float Diameter(int damage) => Mathf.Lerp(10, 100, Mathf.Clamp((damage - 1) / 199f, 0, 1));

    private Orb Create(DelayedAttack entry, Creature? target, Vector3 position) => new()
    {
        Entry = entry, Target = target, Position = position, Size = Diameter(entry.Total),
        Angle = GD.Randf() * Mathf.Tau, RadiusScale = (float)GD.RandRange(0.9f, 1.1f),
        Tilt = Mathf.DegToRad((float)GD.RandRange(0, ChronoskimmerConfig.OrbitTilt)),
        SpeedScale = (float)GD.RandRange(0.9f, 1.1f)
    };

    public override void _Process(double delta)
    {
        if (!ChronoskimmerConfig.DelayedDamageEffects)
        {
            Clear();
            QueueRedraw();
            return;
        }
        if (_orbs.Count == 0)
        {
            if (_areaOrigins.Count != 0) PruneAreaOrigins();
            return;
        }
        _scale = Math.Max(0.1f, Math.Min(GetViewportRect().Size.X / 1920, GetViewportRect().Size.Y / 1080));
        float dt = Math.Min(0.05f, (float)delta);
        var particles = new List<Orb>();
        for (int i = _orbs.Count - 1; i >= 0; i--)
        {
            var orb = _orbs[i];
            orb.Age += dt;
            if (orb.Phase == Motion.Particle)
            {
                if (orb.Age >= 0.5f) { _orbs.RemoveAt(i); continue; }
                orb.Position += orb.Velocity * dt;
            }
            else if (orb.Phase == Motion.Strike)
            {
                orb.Position += orb.Velocity * dt + orb.Acceleration * (dt * dt * 0.5f);
                orb.Velocity += orb.Acceleration * dt;
                if (orb.Age >= orb.Duration)
                {
                    orb.Position = orb.Destination;
                    Burst(orb, particles);
                    _orbs.RemoveAt(i);
                    orb.Hit?.TrySetResult();
                    continue;
                }
            }
            else
            {
                if (!StillQueued(orb) || OrbitBounds(orb) is not { } bounds)
                {
                    _orbs.RemoveAt(i);
                    continue;
                }
                AdvanceOrbit(orb, bounds, dt);
            }
            orb.Trail.RemoveAll(point => orb.Age - point.Age > 0.38f || orb.Age < point.Age);
            orb.Trail.Add((orb.Position, orb.Age));
        }
        _orbs.AddRange(particles);
        if (_areaOrigins.Count != 0) PruneAreaOrigins();
        QueueRedraw();
    }

    private void AdvanceOrbit(Orb orb, Rect2 bounds, float dt)
    {
        var target = orb.Target ?? orb.Entry.Dealer.CombatState?.HittableEnemies.FirstOrDefault();
        if (orb.NeedsForecast && target is not null)
        {
            var multipliers = DelayedDamagePower.Project(target, [orb.Entry]).Entries
                .SelectMany(entry => entry.Hits.Take(1)).SelectMany(hit => hit.Modifiers).Where(modifier => modifier.Additive == 0);
            foreach (var modifier in multipliers) orb.SpeedScale *= (float)modifier.Factor;
            orb.SpeedScale = Math.Clamp(orb.SpeedScale, 0.2f, 6);
            orb.NeedsForecast = false;
        }
        float radius = Math.Max(26 * _scale, bounds.Size.X * 0.5f * orb.RadiusScale);
        float launch = 1 + 2 * Mathf.Exp(-orb.Age * 4);
        float desiredSpeed = Math.Max(1, ChronoskimmerConfig.OrbSpeed) * _scale * orb.SpeedScale * launch;
        float orbitHeight = bounds.Position.Y - (orb.Target is null ? 122 : 72) * _scale;
        orb.Angle = Mathf.PosMod(orb.Angle + desiredSpeed / radius * dt, Mathf.Tau);
        float sine = Mathf.Sin(orb.Angle);
        var destination = new Vector3(bounds.GetCenter().X + Mathf.Cos(orb.Angle) * radius,
            orbitHeight + (0.10f + Mathf.Sin(orb.Tilt)) * sine * radius, sine * radius);
        var previousVelocity = orb.Velocity;
        if (orb.Phase == Motion.Launch)
        {
            var desired = (destination - orb.Position) / Math.Max(0.10f, 0.55f - orb.Age);
            var acceleration = Math.Max(1, ChronoskimmerConfig.OrbAcceleration) * _scale * launch;
            orb.Velocity = orb.Velocity.MoveToward(desired, acceleration * dt * 22);
            orb.Position += orb.Velocity * dt;
            if (orb.Age >= 0.55f || orb.Position.DistanceTo(destination) < 8 * _scale)
                orb.Phase = Motion.Orbit;
        }
        else
        {
            var position = orb.Position.Lerp(destination, Math.Min(1, dt * Math.Max(4, ChronoskimmerConfig.OrbAcceleration / 15)));
            orb.Velocity = dt <= 0 ? Vector3.Zero : (position - orb.Position) / dt;
            orb.Position = position;
        }
        orb.Acceleration = dt <= 0 ? Vector3.Zero : (orb.Velocity - previousVelocity) / dt;
    }

    private bool StillQueued(Orb orb) => orb.Target is { } target
        ? DelayedDamagePower.Entries(target).Any(entry => ReferenceEquals(entry, orb.Entry))
        : orb.Entry.Dealer.CombatState is { } combat && DelayedDamagePower.AreaEntries(combat)
            .Any(entry => ReferenceEquals(entry, orb.Entry));

    private void PruneAreaOrigins()
    {
        var combat = _orbs.FirstOrDefault()?.Entry.Dealer.CombatState ?? CombatManager.Instance.DebugOnlyGetState();
        if (combat is null) { _areaOrigins.Clear(); return; }
        var active = DelayedDamagePower.AreaEntries(combat).Select(entry => entry.AreaGroup).ToHashSet();
        foreach (var area in _areaOrigins.Keys.Where(area => !active.Contains(area)).ToArray()) _areaOrigins.Remove(area);
    }

    private Rect2? OrbitBounds(Orb orb)
    {
        if (orb.Target is { } target) return CreatureBounds(target);
        Rect2? merged = null;
        if (orb.Entry.Dealer.CombatState is { } combat)
            foreach (var enemy in combat.HittableEnemies)
                if (CreatureBounds(enemy) is { } bounds) merged = merged?.Merge(bounds) ?? bounds;
        return merged;
    }

    private Rect2? CreatureBounds(Creature target)
    {
        if (NCombatRoom.Instance?.GetCreatureNode(target) is not { } node || !GodotObject.IsInstanceValid(node)) return null;
        var bounds = node.Hitbox.GetGlobalRect();
        var health = node.GetNodeOrNull<NCreatureStateDisplay>("%HealthBar")
            ?.GetNodeOrNull<NHealthBar>("%HealthBar")?.GetGlobalRect() ?? default;
        if (health.Size.X > 10) { bounds.Position = new Vector2(health.Position.X, bounds.Position.Y); bounds.Size = new Vector2(health.Size.X, bounds.Size.Y); }
        return new Rect2(bounds.Position - GlobalPosition, bounds.Size);
    }

    private static void Burst(Orb orb, List<Orb> particles)
    {
        int count = GD.RandRange(3, 5);
        var opposite = new Vector2(-orb.Velocity.X, -orb.Velocity.Y).Normalized();
        if (opposite == Vector2.Zero) opposite = Vector2.Up;
        for (int i = 0; i < count; i++)
        {
            var direction = opposite.Rotated(Mathf.DegToRad((float)GD.RandRange(-22.5f, 22.5f))) * (float)GD.RandRange(75f, 180f);
            particles.Add(new Orb
            {
                Entry = orb.Entry, Phase = Motion.Particle, Position = orb.Position,
                Size = orb.Size * (float)GD.RandRange(0.15f, 0.30f), Velocity = new Vector3(direction.X, direction.Y, 0)
            });
        }
    }

    public override void _Draw()
    {
        foreach (var orb in _orbs.OrderByDescending(orb => orb.Position.Z))
        {
            float depth = Mathf.Clamp(1 - orb.Position.Z / (420 * _scale), 0.55f, 1.30f);
            float radius = orb.Size * _scale * depth * 0.5f;
            float alpha = orb.Phase == Motion.Particle ? 1 - orb.Age / 0.5f : 1;
            if (orb.Velocity.Z <= 0) DrawTrail(orb, radius, alpha);
            var center = new Vector2(orb.Position.X, orb.Position.Y);
            var direction = new Vector2(orb.Velocity.X, orb.Velocity.Y);
            DrawSetTransform(center, direction.Angle(), new Vector2(1 + Math.Min(direction.Length() / (420 * _scale), 0.50f), 1));
            DrawCircle(Vector2.Zero, radius + 1.7f * _scale, WithAlpha(Outline, alpha), antialiased: true);
            DrawCircle(Vector2.Zero, radius, WithAlpha(Teal, alpha), antialiased: true);
            DrawSetTransform(Vector2.Zero);
            if (orb.Velocity.Z > 0) DrawTrail(orb, radius, alpha);
        }
    }

    private void DrawTrail(Orb orb, float radius, float alpha)
    {
        var tint = orb.Entry.IsAttack ? Attack : Ability;
        for (int pass = 0; pass < 3; pass++)
            for (int i = 1; i < orb.Trail.Count; i++)
            {
                var a = orb.Trail[i - 1];
                var b = orb.Trail[i];
                float fade = Mathf.Clamp(1 - (orb.Age - b.Age) / 0.38f, 0, 1);
                float size = radius * fade * (pass == 0 ? 1.56f : pass == 1 ? 1.32f : 0.61f);
                var color = pass == 0 ? Outline : pass == 1 ? tint : Teal;
                DrawLine(new Vector2(a.Point.X, a.Point.Y), new Vector2(b.Point.X, b.Point.Y),
                    WithAlpha(color, alpha * fade), Math.Max(1, size), antialiased: true);
            }
    }

    private static Color WithAlpha(Color color, float alpha) => new(color.R, color.G, color.B, color.A * alpha);

    private void Clear()
    {
        foreach (var orb in _orbs) orb.Hit?.TrySetResult();
        _orbs.Clear();
        _areaOrigins.Clear();
    }

    public override void _ExitTree() => Clear();
}
