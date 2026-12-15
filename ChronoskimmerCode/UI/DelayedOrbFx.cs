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
    private enum Motion { Orbit, Strike, Particle }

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

    private static readonly Color Attack = new("ff0000");
    private static readonly Color Ability = new("d8d800");
    private static readonly ConditionalWeakTable<NCombatUi, DelayedOrbFx> Layers = new();
    private readonly List<Orb> _orbs = [];
    private readonly Dictionary<object, (Vector3 Position, Vector3 Velocity)> _areaOrigins = new(ReferenceEqualityComparer.Instance);
    private readonly Vector2[] _vertices = new Vector2[4];
    private readonly Color[] _colors = new Color[4];
    private static readonly Vector2[] HeadUv = [new(0, 0), new(0, 1), new(1, 1), new(1, 0)];
    private static readonly Vector2[] TrailUv = [new(2, 0), new(2, 1), new(3, 1), new(3, 0)];
    private Node2D? _rear;
    private Orb? _dragged;
    private Vector2 _grabOffset;
    private float _scale = 1;

    private static DelayedOrbFx? Layer(bool create)
    {
        if (NCombatRoom.Instance?.Ui is not { } ui || !GodotObject.IsInstanceValid(ui) || !ui.IsInsideTree()) return null;
        if (Layers.TryGetValue(ui, out var existing)) return GodotObject.IsInstanceValid(existing) ? existing : null;
        if (!create || !ChronoskimmerConfig.DelayedDamageEffects) return null;
        var material = new ShaderMaterial
        {
            Shader = GD.Load<Shader>("res://Chronoskimmer/scenes/delayed_orb.gdshader")
        };
        var layer = new DelayedOrbFx { MouseFilter = MouseFilterEnum.Ignore, Material = material };
        ui.Hand.AddChild(layer);
        if (NCombatRoom.Instance?.GetNodeOrNull<Control>("%EnemyContainer") is { } enemies)
        {
            var rear = new Node2D { Material = material, ZIndex = -1 };
            enemies.AddChild(rear);
            enemies.MoveChild(rear, 0);
            layer._rear = rear;
            rear.Draw += () => layer.DrawLayer(rear, behind: true);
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
        orb.Phase = Motion.Orbit;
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
                        child.Phase = Motion.Orbit;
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
        if (layer._dragged == orb) layer._dragged = null;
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

    private static float Diameter(int damage) => Mathf.Lerp(10, 100, Mathf.Clamp((damage - 1) / 199f, 0, 1))
        * ChronoskimmerConfig.OrbSizeMultiplier;

    private Orb Create(DelayedAttack entry, Creature? target, Vector3 position) => new()
    {
        Entry = entry, Target = target, Position = position, Size = Diameter(entry.Total),
        Angle = GD.Randf() * Mathf.Tau, RadiusScale = (float)GD.RandRange(0.9f, 1.1f),
        Tilt = Mathf.DegToRad((float)GD.RandRange(0, ChronoskimmerConfig.OrbitTilt)),
        SpeedScale = (float)GD.RandRange(0.9f, 1.1f)
    };

    public override void _Process(double delta)
    {
        bool show = ChronoskimmerConfig.DelayedDamageEffects && CombatReadouts.CanShow();
        Visible = show;
        if (GodotObject.IsInstanceValid(_rear)) _rear!.Visible = show && GetParent<Control>().IsVisibleInTree();
        if (!show || !ChronoskimmerConfig.DraggableOrbs) _dragged = null;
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
            }
            orb.Trail.RemoveAll(point => orb.Age - point.Age > 0.38f || orb.Age < point.Age);
            if (orb.Trail.Count == 0 || orb.Position.DistanceSquaredTo(orb.Trail[^1].Point) > 2f)
                orb.Trail.Add((orb.Position, orb.Age));
        }
        _orbs.AddRange(particles);
        if (_areaOrigins.Count != 0) PruneAreaOrigins();
        QueueRedraw();
        if (GodotObject.IsInstanceValid(_rear)) _rear!.QueueRedraw();
    }

    public override void _Input(InputEvent input)
    {
        if (!ChronoskimmerConfig.DraggableOrbs || !IsVisibleInTree() || NPlayerHand.Instance?.InCardPlay == true) return;
        if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left } button)
        {
            if (!button.Pressed)
            {
                if (_dragged is null) return;
                _dragged = null;
                GetViewport().SetInputAsHandled();
                return;
            }

            var mouse = GetLocalMousePosition();
            _dragged = _orbs.Where(orb => orb.Phase == Motion.Orbit)
                .Where(orb => Point(orb.Position).DistanceSquaredTo(mouse) <= Math.Pow(Radius(orb, orb.Position.Z), 2))
                .OrderBy(orb => orb.Position.Z).FirstOrDefault();
            if (_dragged is null) return;
            _grabOffset = Point(_dragged.Position) - mouse;
            _dragged.Velocity = Vector3.Zero;
            _dragged.Acceleration = Vector3.Zero;
            GetViewport().SetInputAsHandled();
        }
        if (input is InputEventMouseMotion motion && _dragged is { } dragged)
        {
            if (!Input.IsMouseButtonPressed(MouseButton.Left))
            {
                _dragged = null;
                return;
            }
            var local = GetLocalMousePosition() + _grabOffset;
            dragged.Position = new Vector3(local.X, local.Y, dragged.Position.Z);
            var velocity = motion.Velocity.LimitLength(1800 * _scale);
            dragged.Velocity = new Vector3(velocity.X, velocity.Y, 0);
            GetViewport().SetInputAsHandled();
        }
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
        float orbitHeight = orb.Target is null
            ? CombatReadouts.AreaAnchor(GetViewportRect().Size).Y - GlobalPosition.Y + 16 * _scale
                - ChronoskimmerConfig.AreaOrbHeight * _scale
            : bounds.Position.Y - 72 * _scale;
        float angularSpeed = desiredSpeed / radius;
        orb.Angle = Mathf.PosMod(orb.Angle + angularSpeed * dt, Mathf.Tau);
        float sine = Mathf.Sin(orb.Angle);
        float cosine = Mathf.Cos(orb.Angle);
        float tilt = 0.10f + Mathf.Sin(orb.Tilt);
        var destination = new Vector3(bounds.GetCenter().X + cosine * radius,
            orbitHeight + tilt * sine * radius, sine * radius);
        var tangent = new Vector3(-sine, tilt * cosine, cosine) * desiredSpeed;
        var displacement = destination - orb.Position;
        float proximity = 1 - Mathf.SmoothStep(radius * 0.5f, radius * 3, displacement.Length());
        float steering = Math.Max(1, ChronoskimmerConfig.OrbAcceleration) / 160f;
        var centripetal = new Vector3(-cosine, -tilt * sine, -sine) * desiredSpeed * angularSpeed;
        orb.Acceleration = steering * (displacement * Mathf.Lerp(10, 34, proximity)
            + (tangent - orb.Velocity) * Mathf.Lerp(4, 10, proximity) + centripetal * proximity);
        orb.Acceleration = orb.Acceleration.LimitLength(4800 * _scale);
        orb.Velocity += orb.Acceleration * dt;
        orb.Position += orb.Velocity * dt;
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

    public override void _Draw() => DrawLayer(this, behind: false);

    private void DrawLayer(CanvasItem canvas, bool behind)
    {
        if (!IsVisibleInTree()) return;
        canvas.DrawSetTransformMatrix(canvas.GetGlobalTransformWithCanvas().AffineInverse() * GetGlobalTransformWithCanvas());
        foreach (var orb in _orbs.OrderByDescending(orb => orb.Position.Z))
        {
            float alpha = orb.Phase == Motion.Particle ? 1 - orb.Age / 0.5f : 1;
            if (orb.Velocity.Z <= 0) DrawTrail(canvas, orb, behind, alpha);
            if (IsBehind(orb.Position.Z) == behind)
                DrawHead(canvas, orb, alpha);
            if (orb.Velocity.Z > 0) DrawTrail(canvas, orb, behind, alpha);
        }
        canvas.DrawSetTransformMatrix(Transform2D.Identity);
    }

    private bool IsBehind(float depth) => depth > 0 && GodotObject.IsInstanceValid(_rear);
    private static Vector2 Point(Vector3 value) => new(value.X, value.Y);

    private float Radius(Orb orb, float depth)
    {
        float scale = Mathf.Clamp(1 - depth * ChronoskimmerConfig.OrbDepthInfluence / (420 * _scale), 0.55f, 1.30f);
        return orb.Size * _scale * scale * 0.5f;
    }

    private void DrawHead(CanvasItem canvas, Orb orb, float alpha)
    {
        var center = Point(orb.Position);
        float radius = Radius(orb, orb.Position.Z);
        var velocity = Point(orb.Velocity);
        var axis = velocity.IsZeroApprox() ? Vector2.Right : velocity.Normalized();
        var across = axis.Orthogonal() * radius;
        var along = axis * radius * (1 + Math.Min(velocity.Length() / (650 * _scale), 0.38f));
        DrawQuad(canvas, center - along, center + along, across, across, HeadUv, orb, alpha, alpha);
    }

    private void DrawTrail(CanvasItem canvas, Orb orb, bool behind, float alpha)
    {
        var points = orb.Trail;
        for (int index = 1; index < points.Count; index++)
        {
            var previous = points[index - 1];
            var next = points[index];
            if (IsBehind((previous.Point.Z + next.Point.Z) * 0.5f) != behind) continue;
            var begin = Point(previous.Point);
            var end = Point(next.Point);
            if (begin.IsEqualApprox(end)) continue;
            var before = Point(points[Math.Max(0, index - 2)].Point);
            var after = Point(points[Math.Min(points.Count - 1, index + 1)].Point);
            float beginFade = Mathf.Clamp(1 - (orb.Age - previous.Age) / 0.38f, 0, 1);
            float endFade = Mathf.Clamp(1 - (orb.Age - next.Age) / 0.38f, 0, 1);
            var startWidth = (end - before).Normalized().Orthogonal()
                * Radius(orb, previous.Point.Z) * Mathf.Sqrt(beginFade);
            var endWidth = (after - begin).Normalized().Orthogonal()
                * Radius(orb, next.Point.Z) * Mathf.Sqrt(endFade);
            DrawQuad(canvas, begin, end, startWidth, endWidth, TrailUv, orb,
                alpha * beginFade, alpha * endFade);
        }
    }

    private void DrawQuad(CanvasItem canvas, Vector2 start, Vector2 end, Vector2 startWidth, Vector2 endWidth,
        Vector2[] uv, Orb orb, float startAlpha, float endAlpha)
    {
        _vertices[0] = start - startWidth;
        _vertices[1] = start + startWidth;
        _vertices[2] = end + endWidth;
        _vertices[3] = end - endWidth;
        var accent = orb.Entry.IsAttack ? Attack : Ability;
        _colors[0] = _colors[1] = new Color(accent, startAlpha);
        _colors[2] = _colors[3] = new Color(accent, endAlpha);
        canvas.DrawPolygon(_vertices, _colors, uv);
    }

    private void Clear()
    {
        foreach (var orb in _orbs) orb.Hit?.TrySetResult();
        _orbs.Clear();
        _dragged = null;
        _areaOrigins.Clear();
    }

    public override void _ExitTree()
    {
        Clear();
        if (GodotObject.IsInstanceValid(_rear) && !_rear!.IsQueuedForDeletion()) _rear.QueueFree();
    }
}
