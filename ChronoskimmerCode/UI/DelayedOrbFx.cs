using System.Runtime.CompilerServices;
using Chronoskimmer.ChronoskimmerCode.Powers;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Runs;

namespace Chronoskimmer.ChronoskimmerCode.UI;

internal sealed partial class DelayedOrbFx : Control
{
    private enum Motion { Orbit, Strike }
    private enum OrbitReturn { None, SeekTangent, RegainInfluence }

    private sealed class Orb
    {
        internal required DelayedAttack Entry;
        internal Creature? Target;
        internal Vector3 Position;
        internal Vector3 Velocity;
        internal Vector3 Acceleration;
        internal Motion Phase;
        internal float Age;
        internal bool LaunchPending;
        internal float LaunchSpeed;
        internal Vector3 Axis = Vector3.Right;
        internal Vector3 Across = Vector3.Up;
        internal OrbitReturn Return;
        internal float? TangentPhase;
        internal float ReturnAge;
        internal float NextLog;
        internal int LogId;
        internal float StrikeElapsed;
        internal Vector3 Destination;
        internal float Angle;
        internal float Tilt;
        internal float Size;
        internal float RadiusScale;
        internal float SpeedScale;
        internal bool NeedsForecast;
        internal Mote[] Motes = [];
    }

    private sealed class Mote
    {
        internal Vector3 Position;
        internal Vector3 Velocity;
        internal Vector3 StrikeOrigin;
        internal Vector3 StrikeVelocity;
        internal Vector3 StrikeAcceleration;
        internal float StrikeDuration;
        internal Vector3 WindupOrigin;
        internal Vector3 WindupVelocity;
        internal Vector3 WindupAcceleration;
        internal float WindupDuration;
        internal bool Behind;
        internal TaskCompletionSource? Impact;
        internal bool Landed;
        internal readonly List<(Vector3 Point, float Age)> Trail = [];
    }

    private const float FlightTime = 0.24f;
    private const float JumpTime = 0.14f;
    private const float OrbitReturnSeconds = 1;
    private int _nextOrbId;
    private const float TrailLife = 0.38f;

    private static readonly Color Attack = new("ff0000");
    private static readonly Color Ability = new("d8d800");
    private static readonly ConditionalWeakTable<NCombatUi, DelayedOrbFx> Layers = new();
    private readonly List<Orb> _orbs = [];
    private readonly Dictionary<object, (Vector3 Position, Vector3 Velocity)> _areaOrigins = new(ReferenceEqualityComparer.Instance);
    private const int MaxTrailSamples = 16;
    private static Shader? _orbShader;
    private readonly Dictionary<Mote, OrbView> _views = [];

    private sealed class OrbView
    {
        internal readonly Node2D Node = new();
        internal readonly ShaderMaterial Material = new() { Shader = _orbShader };
        internal readonly Vector4[] Samples = new Vector4[MaxTrailSamples];
        private Rect2 _bounds;

        internal OrbView()
        {
            Node.Material = Material;
            Node.Draw += () => Node.DrawRect(_bounds, Colors.White);
        }

        internal void SetBounds(Rect2 bounds)
        {
            if (_bounds == bounds) return;
            _bounds = bounds;
            Node.QueueRedraw();
        }
    }

    private Node2D? _rear;
    private Orb? _dragged;
    private Vector2 _grabOffset;
    private float _scale = 1;

    private static DelayedOrbFx? Layer(bool create)
    {
        if (NCombatRoom.Instance?.Ui is not { } ui || !GodotObject.IsInstanceValid(ui) || !ui.IsInsideTree()) return null;
        if (Layers.TryGetValue(ui, out var existing)) return GodotObject.IsInstanceValid(existing) ? existing : null;
        if (!create || !ChronoskimmerConfig.DelayedDamageEffects) return null;
        _orbShader ??= GD.Load<Shader>("res://Chronoskimmer/scenes/delayed_orb.gdshader");
        var layer = new DelayedOrbFx { MouseFilter = MouseFilterEnum.Ignore };
        CombatReadouts.AddAtHandOrder(ui, layer);
        if (NCombatRoom.Instance?.GetNodeOrNull<Control>("%EnemyContainer") is { } enemies)
        {
            // Match the combat scene's Z index so the background stays behind this layer.
            var rear = new Node2D();
            enemies.AddChild(rear);
            enemies.MoveChild(rear, 0);
            layer._rear = rear;
        }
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
        orb.LaunchPending = true;
        layer._orbs.Add(orb);
    }

    internal static void Replace(DelayedAttack original, DelayedAttack replacement)
    {
        if (Layer(create: false) is not { } layer) return;
        foreach (var orb in layer._orbs.Where(orb => orb.Phase == Motion.Orbit && ReferenceEquals(orb.Entry, original)))
        {
            orb.Entry = replacement;
            orb.Size = Diameter(replacement.DamagePerHit);
            layer.ResizeCluster(orb);
        }
    }

    internal static Func<Task>? BeginStrike(Creature target, DelayedAttack entry)
    {
        if (!ChronoskimmerConfig.DelayedDamageEffects || Layer(create: false) is not { } layer
            || layer.CreatureBounds(target) is not { } bounds) return null;
        var orb = layer._orbs.FirstOrDefault(orb => orb.Target == target && ReferenceEquals(orb.Entry, entry)
            && orb.Phase == Motion.Orbit);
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
                        layer.PlaceMotes(child, 0);
                        layer._orbs.Add(child);
                    }
            }
            if (layer.HasRoom(target, ChronoskimmerConfig.OrbsPerEnemy)
                && layer._areaOrigins.TryGetValue(area, out var origin))
            {
                orb = layer.Create(entry, target, origin.Position);
                orb.Velocity = origin.Velocity;
                layer.PlaceMotes(orb, 0);
                layer._orbs.Add(orb);
            }
        }
        if (orb is null) return null;

        var center = bounds.GetCenter();
        if (layer._dragged == orb) layer._dragged = null;
        orb.Phase = Motion.Strike;
        orb.Destination = new Vector3(center.X, center.Y, 0);

        // Peers can use different graphics settings and frame rates. Their local visual clocks
        // must never gate a networked damage action.
        var impacts = RunManager.Instance.NetService.Type.IsMultiplayer() ? null : new Queue<Task>();
        for (int i = 0; i < orb.Motes.Length; i++)
        {
            var mote = orb.Motes[i];
            mote.StrikeDuration = ImpactTime(i, ChronoskimmerConfig.ClusterSpeedInfluence);
            mote.WindupOrigin = mote.Position;
            var velocity = mote.Velocity.LimitLength(1800 * layer._scale);
            float lift = Math.Max(0, ChronoskimmerConfig.OrbJumpAcceleration) * layer._scale;
            mote.WindupDuration = lift > 0 ? JumpTime : 0;
            mote.WindupVelocity = lift > 0 ? WindupVelocity(velocity, layer._scale) : velocity;
            mote.WindupAcceleration = new Vector3(0, -lift, 0);
            mote.StrikeOrigin = PositionAt(mote.WindupOrigin, mote.WindupVelocity,
                mote.WindupAcceleration, mote.WindupDuration);
            mote.StrikeVelocity = mote.WindupVelocity + mote.WindupAcceleration * mote.WindupDuration;
            mote.StrikeAcceleration = StrikeAcceleration(mote.StrikeOrigin, mote.StrikeVelocity,
                orb.Destination, mote.StrikeDuration);
            if (impacts is not null)
            {
                mote.Impact = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                impacts.Enqueue(mote.Impact.Task);
            }
        }
        Log(orb, "strike", orb.Motes[0]);
        var last = orb.Motes[^1];
        return impacts is null ? null : layer.WaitForImpacts(impacts, last.WindupDuration + last.StrikeDuration);
    }

    private static float ImpactTime(int index, float influencePercent)
    {
        float influence = Math.Clamp(influencePercent / 100f, 0.5f, 1f);
        float delay = FlightTime / Mathf.Pow(influence, index) - FlightTime;
        // Exceptional hit counts use a soft cap so they still finish in a practical time.
        const float normalDelay = 0.6f;
        return FlightTime + (delay <= normalDelay ? delay
            : normalDelay + 0.7f * (1 - Mathf.Exp(-(delay - normalDelay) / 0.7f)));
    }

    private static Vector3 WindupVelocity(Vector3 velocity, float scale)
    {
        var planar = new Vector2(velocity.X, velocity.Z).LimitLength(180 * scale);
        return new Vector3(planar.X, Math.Clamp(velocity.Y, -160 * scale, 0), planar.Y);
    }

    private static Vector3 PositionAt(Vector3 origin, Vector3 velocity, Vector3 acceleration, float time)
        => origin + (velocity + acceleration * (0.5f * time)) * time;

    private static Vector3 StrikeAcceleration(Vector3 origin, Vector3 velocity, Vector3 destination, float time)
        => 2 * (destination - origin - velocity * time) / (time * time);

    private bool HasRoom(Creature? target, int limit)
        => _orbs.Count(orb => orb.Target == target) < limit;

    private Func<Task> WaitForImpacts(Queue<Task> impacts, float lastImpact)
    {
        var timer = GetTree().CreateTimer(lastImpact + 0.4f);
        async Task Timeout() => await ToSignal(timer, SceneTreeTimer.SignalName.Timeout);
        var timeout = Timeout();

        // A paused or closed combat scene cannot keep the damage action waiting.
        async Task Next()
        {
            if (impacts.TryDequeue(out var impact))
                await Task.WhenAny(impact, timeout);
        }
        return Next;
    }

    private static float Diameter(int damage) => Mathf.Lerp(10, 100, Mathf.Clamp((damage - 1) / 199f, 0, 1))
        * ChronoskimmerConfig.OrbSizeMultiplier;

    private Orb Create(DelayedAttack entry, Creature? target, Vector3 position)
    {
        var orb = new Orb
        {
            Entry = entry, Target = target, Position = position, Size = Diameter(entry.DamagePerHit),
            LogId = ++_nextOrbId,
            NeedsForecast = true, Angle = GD.Randf() * Mathf.Tau, RadiusScale = (float)GD.RandRange(0.9f, 1.1f),
            Tilt = Mathf.DegToRad((float)GD.RandRange(0, ChronoskimmerConfig.OrbitTilt)),
            SpeedScale = (float)GD.RandRange(0.9f, 1.1f)
        };
        ResizeCluster(orb);
        return orb;
    }

    private void ResizeCluster(Orb orb)
    {
        int existing = orb.Motes.Length;
        int count = Math.Max(1, orb.Entry.Hits);
        if (existing == count) return;
        Array.Resize(ref orb.Motes, count);
        for (int i = existing; i < count; i++) orb.Motes[i] = new Mote();
        PlaceMotes(orb, 0);
    }

    private static Vector3 HelixOffset(int index, int count, float radius, float phase, Vector3 axis, Vector3 across)
    {
        if (count < 2) return Vector3.Zero;
        var up = axis.Cross(across);
        float angle = phase + index * (count <= 3 ? Mathf.Tau / count : 2.399963f);
        // Centering the offsets in PlaceMotes keeps the simulated point at the center of the cluster.
        float length = radius * Math.Min(0.65f * (count - 1), 4f);
        return radius * (across * Mathf.Cos(angle) + up * Mathf.Sin(angle))
            + axis * (length * (index / (float)(count - 1) - 0.5f));
    }

    private void PlaceMotes(Orb orb, float dt)
    {
        if (!orb.Velocity.IsZeroApprox())
        {
            var nextAxis = orb.Axis.Slerp(orb.Velocity.Normalized(), dt > 0 ? 1 - Mathf.Exp(-10 * dt) : 1);
            var across = orb.Across.Slide(nextAxis);
            if (across.LengthSquared() < 0.001f) across = orb.Axis.Cross(orb.Across).Slide(nextAxis);
            orb.Across = across.Normalized();
            orb.Axis = nextAxis.Normalized();
        }
        int count = orb.Motes.Length;
        if (count == 1)
        {
            orb.Motes[0].Position = orb.Position;
            orb.Motes[0].Velocity = orb.Velocity;
            return;
        }
        float radius = Math.Max(9, orb.Size * 0.72f) * _scale;
        float phase = orb.Age * 5 + orb.Angle;
        var centroid = Vector3.Zero;
        for (int i = 0; i < count; i++) centroid += HelixOffset(i, count, radius, phase, orb.Axis, orb.Across);
        centroid /= count;
        for (int i = 0; i < count; i++)
        {
            var mote = orb.Motes[i];
            var position = orb.Position + HelixOffset(i, count, radius, phase, orb.Axis, orb.Across) - centroid;
            mote.Velocity = dt > 0 ? (position - mote.Position) / dt : orb.Velocity;
            mote.Position = position;
        }
    }

    public override void _Process(double delta)
    {
        bool show = ChronoskimmerConfig.DelayedDamageEffects && CombatReadouts.CanShow();
        Visible = show;
        if (GodotObject.IsInstanceValid(_rear)) _rear!.Visible = show && GetParent<Control>().IsVisibleInTree();
        if (!show || !ChronoskimmerConfig.DraggableOrbs) _dragged = null;
        if (!ChronoskimmerConfig.DelayedDamageEffects)
        {
            Clear();
            return;
        }
        if (_orbs.Count == 0)
        {
            if (_areaOrigins.Count != 0) PruneAreaOrigins();
            return;
        }
        _scale = Math.Max(0.1f, Math.Min(GetViewportRect().Size.X / 1920, GetViewportRect().Size.Y / 1080));
        float dt = Math.Min(0.05f, (float)delta);
        for (int i = _orbs.Count - 1; i >= 0; i--)
        {
            var orb = _orbs[i];
            orb.Age += dt;
            if (orb.Phase == Motion.Strike)
            {
                if (AdvanceStrike(orb, dt)) { _orbs.RemoveAt(i); continue; }
            }
            else
            {
                if (!StillQueued(orb) || OrbitBounds(orb) is not { } bounds)
                {
                    if (_dragged == orb) _dragged = null;
                    _orbs.RemoveAt(i);
                    continue;
                }
                if (_dragged == orb)
                {
                    orb.Acceleration = Vector3.Zero;
                    orb.Velocity = orb.Velocity.MoveToward(Vector3.Zero, 900 * dt);
                }
                else AdvanceOrbit(orb, bounds, dt);
                PlaceMotes(orb, dt);
            }
            foreach (var mote in orb.Motes)
            {
                if (mote.Landed) continue;
                mote.Trail.RemoveAll(point => orb.Age - point.Age > TrailLife);
                if (mote.Trail.Count == 0 ||
                    (orb.Age - mote.Trail[^1].Age >= TrailLife / (MaxTrailSamples - 2)
                        && mote.Position.DistanceSquaredTo(mote.Trail[^1].Point) > 2f))
                    mote.Trail.Add((mote.Position, orb.Age));
            }
            if (ChronoskimmerConfig.OrbPhysicsLogging && orb.Age >= orb.NextLog)
            {
                orb.NextLog = orb.Age + 0.25f;
                var mote = orb.Phase == Motion.Strike ? orb.Motes.FirstOrDefault(mote => !mote.Landed) : null;
                var phase = _dragged == orb ? "drag" : mote is not null ? "flight"
                    : orb.Return == OrbitReturn.None ? "orbit" : orb.Return.ToString();
                Log(orb, phase, mote);
            }
        }
        if (_areaOrigins.Count != 0) PruneAreaOrigins();
        UpdateViews();
    }

    private static bool AdvanceStrike(Orb orb, float dt)
    {
        orb.StrikeElapsed += dt;
        bool allLanded = true;
        foreach (var mote in orb.Motes)
        {
            if (mote.Landed) continue;
            float elapsed = orb.StrikeElapsed - mote.WindupDuration;
            if (elapsed < 0)
            {
                mote.Position = PositionAt(mote.WindupOrigin, mote.WindupVelocity, mote.WindupAcceleration, orb.StrikeElapsed);
                mote.Velocity = mote.WindupVelocity + mote.WindupAcceleration * orb.StrikeElapsed;
                allLanded = false;
                continue;
            }
            float time = Math.Min(elapsed, mote.StrikeDuration);
            mote.Position = PositionAt(mote.StrikeOrigin, mote.StrikeVelocity, mote.StrikeAcceleration, time);
            mote.Velocity = mote.StrikeVelocity + mote.StrikeAcceleration * time;
            if (elapsed < mote.StrikeDuration)
            {
                allLanded = false;
                continue;
            }
            mote.Position = orb.Destination;
            mote.Landed = true;
            Log(orb, "impact", mote);
            mote.Impact?.TrySetResult();
        }
        return allLanded;
    }

    public override void _Input(InputEvent input)
    {
        if (!ChronoskimmerConfig.DraggableOrbs || !IsVisibleInTree() || NPlayerHand.Instance?.InCardPlay == true) return;
        if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left } button)
        {
            if (!button.Pressed)
            {
                if (_dragged is null) return;
                ReleaseDrag();
                GetViewport().SetInputAsHandled();
                return;
            }

            var mouse = GetLocalMousePosition();
            _dragged = _orbs.Where(orb => orb.Phase == Motion.Orbit)
                .SelectMany(orb => orb.Motes.Select(mote => (Orb: orb, Mote: mote)))
                .Where(pair => Point(pair.Mote.Position).DistanceSquaredTo(mouse) <= Math.Pow(Radius(pair.Orb, pair.Mote.Position.Z), 2))
                .OrderBy(pair => pair.Mote.Position.Z).FirstOrDefault().Orb;
            if (_dragged is null) return;
            _grabOffset = Point(_dragged.Position) - mouse;
            _dragged.LaunchPending = false;
            _dragged.LaunchSpeed = 0;
            _dragged.Velocity = Vector3.Zero;
            _dragged.Acceleration = Vector3.Zero;
            GetViewport().SetInputAsHandled();
        }
        if (input is InputEventMouseMotion motion && _dragged is { } dragged)
        {
            if (!Input.IsMouseButtonPressed(MouseButton.Left))
            {
                ReleaseDrag();
                return;
            }
            var local = GetLocalMousePosition() + _grabOffset;
            dragged.Position = new Vector3(local.X, local.Y, dragged.Position.Z);
            var velocity = motion.Velocity.LimitLength(1800 * _scale);
            dragged.Velocity = new Vector3(velocity.X, velocity.Y, 0);
            GetViewport().SetInputAsHandled();
        }
    }

    private void ReleaseDrag()
    {
        if (_dragged is not { } orb) return;
        orb.Return = OrbitReturn.SeekTangent;
        orb.TangentPhase = null;
        orb.ReturnAge = 0;
        _dragged = null;
        Log(orb, "release");
    }

    private static float JoiningAngle(Vector2 offset, float radius)
    {
        float distance = offset.Length();
        return offset.Angle() + (distance > radius ? Mathf.Acos(radius / distance) : 0);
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
        float desiredSpeed = Math.Max(1, ChronoskimmerConfig.OrbSpeed) * _scale * orb.SpeedScale;
        float orbitHeight = orb.Target is null
            ? CombatReadouts.AreaAnchor(GetViewportRect().Size).Y - GlobalPosition.Y + 16 * _scale
                - ChronoskimmerConfig.AreaOrbHeight * _scale
            : bounds.Position.Y - 72 * _scale;
        float angularSpeed = desiredSpeed / radius;
        float centerX = bounds.GetCenter().X;
        if (orb.Return == OrbitReturn.SeekTangent)
        {
            orb.TangentPhase ??= JoiningAngle(new Vector2(orb.Position.X - centerX, orb.Position.Z), radius);
            var join = OrbitPoint(orb.TangentPhase.Value, radius, centerX, orbitHeight, 0.10f + Mathf.Sin(orb.Tilt));
            orb.ReturnAge += dt;
            var offset = join - orb.Position;
            float steeringIn = Mathf.SmoothStep(0, 0.24f, orb.ReturnAge);
            orb.Acceleration = (offset * 5f - orb.Velocity * 3.9f).LimitLength(1300 * _scale) * steeringIn;
            orb.Velocity += orb.Acceleration * dt;
            orb.Position += orb.Velocity * dt;
            if (offset.Length() <= Math.Max(8 * _scale, radius * 0.18f) && orb.Velocity.Length() <= 100 * _scale)
            {
                orb.Angle = Mathf.Atan2(orb.Position.Z, orb.Position.X - centerX);
                orb.Return = OrbitReturn.RegainInfluence;
                orb.ReturnAge = 0;
                Log(orb, "tangent reached");
            }
            return;
        }
        orb.Angle = Mathf.PosMod(orb.Angle + angularSpeed * dt, Mathf.Tau);
        float sine = Mathf.Sin(orb.Angle);
        float cosine = Mathf.Cos(orb.Angle);
        float tilt = 0.10f + Mathf.Sin(orb.Tilt);
        var destination = OrbitPoint(orb.Angle, radius, centerX, orbitHeight, tilt);
        var tangent = new Vector3(-sine, tilt * cosine, cosine) * desiredSpeed;
        var displacement = destination - orb.Position;
        if (orb.LaunchPending)
        {
            orb.LaunchPending = false;
            orb.LaunchSpeed = InitialSpeed(desiredSpeed, displacement.Length());
            orb.Velocity = (displacement.IsZeroApprox() ? tangent.Normalized() : displacement.Normalized()) * orb.LaunchSpeed;
        }
        float proximity = 1 - Mathf.SmoothStep(radius * 0.5f, radius * 3, displacement.Length());
        float steering = Math.Max(1, ChronoskimmerConfig.OrbAcceleration) / 160f;
        var centripetal = new Vector3(-cosine, -tilt * sine, -sine) * desiredSpeed * angularSpeed;
        orb.Acceleration = steering * (displacement * Mathf.Lerp(10, 34, proximity)
            + (tangent - orb.Velocity) * Mathf.Lerp(4, 10, proximity) + centripetal * proximity);
        if (orb.Return == OrbitReturn.RegainInfluence)
        {
            orb.ReturnAge += dt;
            orb.Acceleration *= Mathf.SmoothStep(0, OrbitReturnSeconds, orb.ReturnAge);
            if (orb.ReturnAge >= OrbitReturnSeconds)
            {
                orb.Return = OrbitReturn.None;
                Log(orb, "orbit restored");
            }
        }
        orb.Acceleration = orb.Acceleration.LimitLength(4800 * _scale);
        orb.Velocity += orb.Acceleration * dt;
        if (orb.LaunchSpeed > 0)
        {
            orb.Velocity = orb.Velocity.LimitLength(LaunchSpeedLimit(orb.LaunchSpeed, desiredSpeed, orb.Age));
            if (orb.Age >= 2.5f) orb.LaunchSpeed = 0;
        }
        orb.Position += orb.Velocity * dt;
    }

    private static Vector3 OrbitPoint(float angle, float radius, float centerX, float height, float tilt)
        => new(centerX + Mathf.Cos(angle) * radius, height + tilt * Mathf.Sin(angle) * radius,
            Mathf.Sin(angle) * radius);

    private static float InitialSpeed(float orbitSpeed, float distance) => 1.5f * Math.Max(3 * orbitSpeed, 2 * distance);

    private static float LaunchSpeedLimit(float initialSpeed, float orbitSpeed, float age)
        => Mathf.Lerp(orbitSpeed, initialSpeed, Mathf.Exp(-age * 1.8f));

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

    private static void Log(Orb orb, string phase, Mote? mote = null)
    {
        if (!ChronoskimmerConfig.OrbPhysicsLogging) return;
        bool windingUp = mote is not null && orb.StrikeElapsed < mote.WindupDuration;
        var acceleration = mote is null ? orb.Acceleration : windingUp ? mote.WindupAcceleration : mote.StrikeAcceleration;
        var hit = mote is null ? "" : $" hit={Array.IndexOf(orb.Motes, mote) + 1}";
        MainFile.Logger.Info($"[Orb physics] orb={orb.LogId}{hit} phase={phase} age={orb.Age:F2} position={mote?.Position ?? orb.Position} velocity={mote?.Velocity ?? orb.Velocity} acceleration={acceleration}");
    }

    private void UpdateViews()
    {
        if (GodotObject.IsInstanceValid(_rear))
            _rear!.Transform = _rear.GetParent<CanvasItem>().GetGlobalTransformWithCanvas().AffineInverse()
                * GetGlobalTransformWithCanvas();

        var current = new HashSet<Mote>();
        var visible = _orbs.SelectMany(orb => orb.Motes.Select(mote => (Orb: orb, Mote: mote)))
            .Where(pair => !pair.Mote.Landed)
            .OrderByDescending(pair => Mathf.Round(pair.Mote.Position.Z / (4 * _scale)));
        float opacity = Mathf.Clamp(ChronoskimmerConfig.OrbTrailOpacity / 100f, 0, 1);
        int front = 0;
        int back = 0;
        foreach (var (orb, mote) in visible)
        {
            current.Add(mote);
            float threshold = (mote.Behind ? -4 : 4) * _scale;
            bool behind = mote.Behind = mote.Position.Z > threshold && GodotObject.IsInstanceValid(_rear);
            Node parent = behind ? _rear! : this;
            if (!_views.TryGetValue(mote, out var view))
            {
                view = new OrbView();
                _views.Add(mote, view);
                parent.AddChild(view.Node);
            }
            else if (view.Node.GetParent() != parent)
                view.Node.Reparent(parent, keepGlobalTransform: false);
            parent.MoveChild(view.Node, behind ? back++ : front++);
            UpdateView(orb, mote, view, opacity);
        }

        foreach (var mote in _views.Keys.Where(mote => !current.Contains(mote)).ToArray())
        {
            _views[mote].Node.Hide();
            _views[mote].Node.QueueFree();
            _views.Remove(mote);
        }
    }

    private static Vector2 Point(Vector3 value) => new(value.X, value.Y);

    private float Radius(Orb orb, float depth)
    {
        float scale = Mathf.Clamp(1 - depth * ChronoskimmerConfig.OrbDepthInfluence / (420 * _scale), 0.55f, 1.30f);
        return orb.Size * _scale * scale * 0.5f;
    }

    private void UpdateView(Orb orb, Mote mote, OrbView view, float opacity)
    {
        var center = Point(mote.Position);
        float radius = Radius(orb, mote.Position.Z);
        var velocity = Point(mote.Velocity);
        var axis = velocity.IsZeroApprox() ? Vector2.Right : velocity.Normalized();
        float stretch = 1 + Math.Min(velocity.Length() / (650 * _scale), 0.38f);
        var extent = Vector2.One * radius * stretch;
        var bounds = new Rect2(center - extent, extent * 2);

        var points = mote.Trail;
        int retained = Math.Min(MaxTrailSamples - 1, points.Count);
        int samples = opacity > 0 ? retained + 1 : 0;
        for (int i = 0; i < samples - 1; i++)
        {
            var (point, age) = points[points.Count - retained + i];
            float taper = Mathf.Sqrt(Mathf.Clamp(1 - (orb.Age - age) / TrailLife, 0, 1));
            float width = Radius(orb, point.Z) * taper;
            view.Samples[i] = new Vector4(point.X, point.Y, width, 0);
            var pad = Vector2.One * width;
            bounds = bounds.Expand(Point(point) - pad).Expand(Point(point) + pad);
        }
        if (samples > 0)
            view.Samples[samples - 1] = new Vector4(center.X, center.Y, radius, 0);

        var material = view.Material;
        material.SetShaderParameter("trail", view.Samples);
        material.SetShaderParameter("trail_count", samples);
        material.SetShaderParameter("head_center", center);
        material.SetShaderParameter("head_axis", axis);
        material.SetShaderParameter("head_radius", radius);
        material.SetShaderParameter("head_stretch", stretch);
        material.SetShaderParameter("accent_color", orb.Entry.IsAttack ? Attack : Ability);
        material.SetShaderParameter("trail_opacity", opacity);
        view.SetBounds(bounds.Grow(2));
    }

    private void Clear()
    {
        foreach (var orb in _orbs)
            foreach (var mote in orb.Motes)
                mote.Impact?.TrySetResult();
        _orbs.Clear();
        foreach (var view in _views.Values)
        {
            view.Node.Hide();
            view.Node.QueueFree();
        }
        _views.Clear();
        _dragged = null;
        _areaOrigins.Clear();
    }

    public override void _ExitTree()
    {
        Clear();
        if (GodotObject.IsInstanceValid(_rear) && !_rear!.IsQueuedForDeletion()) _rear.QueueFree();
    }
}
