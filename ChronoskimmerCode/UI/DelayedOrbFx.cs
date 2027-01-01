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
    // Linger: an orb that will be reused keeps moving around its target after a hit.
    // Escape: a cleared player orb flies upwards until it leaves the screen.
    private enum Motion { Orbit, AreaLift, Strike, Linger, Escape }

    private sealed class Orb
    {
        internal required DelayedAttack Entry;
        internal Creature? Target;
        internal Vector3 Position;
        internal Vector3 Velocity;
        internal Vector3 Acceleration;
        internal Motion Phase;
        internal float PlaybackSpeed = 1f;
        internal float Age;
        internal bool LaunchPending;
        internal float LaunchSpeed;
        internal Vector3 Axis = Vector3.Right;
        internal Vector3 Across = Vector3.Up;
        internal float ReleaseAge = -1;
        internal bool Borrowed;
        internal float StartDelay;
        internal float AreaLiftAcceleration;
        internal float LaunchDelay;
        internal bool PlayLaunchSound;
        internal bool FireworkOnImpact;
        internal Vector3 PlacedCenter;
        internal float HelixPhase;
        internal float OrbitRate;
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
        // Time Loop re-summons this area orb when it explodes.
        internal bool ReplayOnBurst;
        // A re-summoned area orb that waits for its replay entry.
        internal bool Provisional;
        // A thrown area orb ignores the right screen edge until it is back inside it.
        internal bool EdgeFree;
        // Instant Gratification, Time Loop and non-consuming triggers reuse this orb after it hits.
        internal bool LingerOnImpact;
        internal float LingerAge;
        // Playtest 23: a queued single-target orb keeps orbiting until its scheduled launch,
        // so it can start before the previous entry finishes resolving.
        internal float ScheduledLaunch = -1;
        internal Func<Task>? PreparedImpact;
        internal Mote[] Motes = [];
    }

    // Single-target strikes launched ahead of their damage, by queued entry.
    private readonly Dictionary<DelayedAttack, Orb> _prepared = new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<object, Orb> _replays = new(ReferenceEqualityComparer.Instance);
    private static readonly ConditionalWeakTable<Creature, StrongBox<Vector3>> LastImpact = new();

    private sealed class Mote
    {
        internal int Index;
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
        internal bool AreaWindup;
        internal bool Behind;
        internal TaskCompletionSource? Impact;
        internal bool Landed;
        internal readonly List<(Vector3 Point, float Age)> Trail = [];
    }

    private const float FlightTime = 0.24f;
    private const float JumpTime = 0.14f;
    private const float AreaRiseTime = 0.12f;
    private const float AreaJumpTime = AreaRiseTime * 3;
    // Steering builds from zero to full strength over OrbitReturnSeconds after a throw, without a coast.
    private const float ReleaseCoast = 0;
    private const float OrbitReturnSeconds = 1;
    // A reused orb gains 50% more velocity after it deals damage.
    private const float ReboundBoost = 1.5f;
    // How long a reused orb keeps moving around its target while it waits for the repeat that adopts it.
    private const float LingerSeconds = 0.6f;
    private int _nextOrbId;
    private const float TrailLife = 0.38f;

    private static readonly Color Attack = new("ff0000");
    private static readonly Color Ability = new("d8d800");
    private static readonly Color AreaColor = new("ff8000");
    private static readonly Color Cyan = new("00ffc6");

    // Playtest 28: the orb's body (cyan for the Chronoskimmer) takes the color of the other character involved: the
    // player it is on when a player gains Delayed damage, otherwise the player who applied it. The color is the
    // character's own name color from the game. Characters whose model can't be read use the colors from the brief.
    private static readonly Dictionary<string, Color> FallbackColors = new(StringComparer.Ordinal)
    {
        ["IRONCLAD"] = new("ff0000"), ["SILENT"] = new("00ff00"), ["DEFECT"] = new("0000ff"),
        ["NECROBINDER"] = new("ff00ff"), ["FOOL"] = new("ffb600"),
    };

    private static Color CharacterColor(Creature? creature)
    {
        if (creature?.Player?.Character is not { } character || character is Character.ChronoskimmerCharacter) return Cyan;
        var listed = FallbackColors.GetValueOrDefault(character.Id.Entry, Cyan);
        try
        {
            var name = character.NameColor;
            return name.A > 0 ? new Color(name.R, name.G, name.B) : listed;
        }
        catch { return listed; }
    }

    private static Color BaseColor(Orb orb)
    {
        try
        {
            if (orb.Target?.Player is not null) return CharacterColor(orb.Target);
            return CharacterColor(orb.Entry.Dealer);
        }
        catch { return Cyan; }
    }
    private static readonly ConditionalWeakTable<NCombatUi, DelayedOrbFx> Layers = new();
    private readonly List<Orb> _orbs = [];
    private readonly List<(Creature? Target, DelayedAttack Entry, Creature? BorrowedFrom)> _waiting = [];
    private sealed record AreaStrike(Dictionary<Creature, Func<Task>?> Callbacks, Vector3 Origin);
    private readonly Dictionary<object, AreaStrike> _areaStrikes = new(ReferenceEqualityComparer.Instance);
    private const int MaxTrailSamples = 16;
    private static Shader? _orbShader;
    private readonly List<(Orb Orb, Mote Mote)> _renderOrder = [];
    private DepthView? _frontView;
    private DepthView? _rearView;

    // Playtest 32-1: all orbs of a layer are drawn by one node. Its shader works out, for each pixel, which orb
    // surface (head or trail) is nearest and blends them from back to front, so one orb's trail can pass behind
    // another orb's head and in front of it again. Before this, each orb was drawn whole at one depth, so a trail
    // swapped in front of or behind a whole other orb at once.
    private const int MoteTexels = MaxTrailSamples + 5;

    private sealed class DepthView
    {
        internal readonly Node2D Node = new();
        private readonly ShaderMaterial _material = new() { Shader = _orbShader };
        private float[] _data = [];
        private ImageTexture? _texture;
        private int _rows;
        private Rect2 _bounds;
        private Rect2? _union;
        internal int Count { get; private set; }

        internal DepthView()
        {
            Node.Material = _material;
            Node.Draw += () =>
            {
                if (Count > 0) Node.DrawRect(_bounds, Colors.White);
            };
        }

        internal void Begin()
        {
            Count = 0;
            _union = null;
        }

        // One row of the data texture per orb: trail samples, head, colors and bounds.
        internal Span<float> Add(Rect2 bounds)
        {
            int stride = MoteTexels * 4;
            if ((Count + 1) * stride > _data.Length)
                Array.Resize(ref _data, Math.Max(stride * 8, _data.Length * 2));
            _union = _union is { } union ? union.Merge(bounds) : bounds;
            var row = _data.AsSpan(Count * stride, stride);
            row.Clear();
            Count++;
            return row;
        }

        internal void Commit(float opacity)
        {
            if (Count == 0)
            {
                Node.Visible = false;
                return;
            }
            Node.Visible = true;
            int rows = 8;
            while (rows < Count) rows *= 2;
            int length = rows * MoteTexels * 4;
            if (_data.Length < length) Array.Resize(ref _data, length);
            var bytes = System.Runtime.InteropServices.MemoryMarshal.AsBytes(_data.AsSpan(0, length)).ToArray();
            var image = Image.CreateFromData(MoteTexels, rows, false, Image.Format.Rgbaf, bytes);
            if (_texture is null || _rows != rows)
            {
                _texture = ImageTexture.CreateFromImage(image);
                _rows = rows;
                _material.SetShaderParameter("motes", _texture);
            }
            else _texture.Update(image);
            _material.SetShaderParameter("mote_count", Count);
            _material.SetShaderParameter("trail_opacity", opacity);
            var bounds = _union!.Value;
            if (_bounds != bounds)
            {
                _bounds = bounds;
                Node.QueueRedraw();
            }
        }
    }

    private DepthView? View(bool behind)
    {
        if (behind)
        {
            if (!GodotObject.IsInstanceValid(_rear)) return null;
            if (_rearView is null || !GodotObject.IsInstanceValid(_rearView.Node))
            {
                _rearView = new DepthView();
                _rear!.AddChild(_rearView.Node);
                _rear.MoveChild(_rearView.Node, 0);
            }
            return _rearView;
        }
        if (_frontView is null || !GodotObject.IsInstanceValid(_frontView.Node))
        {
            _frontView = new DepthView();
            AddChild(_frontView.Node);
            MoveChild(_frontView.Node, 0);
        }
        return _frontView;
    }

    private bool HasViews => _frontView is { Count: > 0 } || _rearView is { Count: > 0 };

    private Node2D? _rear;
    private Orb? _dragged;
    private Vector2 _grabOffset;
    private ulong _lastDragMotion;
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
        => Layer(create: true)?.QueueOrb(target, entry, borrowedFrom: null);

    internal static void QueuedDebt(Creature target, Creature dealer, DelayedAttack entry)
        => Layer(create: true)?.QueueOrb(target, entry, borrowedFrom: dealer);

    private void QueueOrb(Creature? target, DelayedAttack entry, Creature? borrowedFrom)
    {
        if (!ChronoskimmerConfig.DelayedDamageEffects) return;
        var limit = target is null ? ChronoskimmerConfig.AreaOrbs : ChronoskimmerConfig.OrbsPerEnemy;
        if (!HasRoom(target, limit))
        {
            _waiting.Add((target, entry, borrowedFrom));
            return;
        }
        SpawnOrb(target, entry, borrowedFrom, fromAbove: false);
    }

    private void SpawnOrb(Creature? target, DelayedAttack entry, Creature? borrowedFrom, bool fromAbove)
    {
        var origin = CreatureBounds(borrowedFrom ?? entry.Dealer)?.GetCenter() ?? Size * new Vector2(0.22f, 0.52f);
        if (fromAbove)
        {
            var viewportTop = GetGlobalTransformWithCanvas().AffineInverse() * GetViewportRect().Position;
            float x = target is not null && CreatureBounds(target) is { } bounds ? bounds.GetCenter().X : Size.X * 0.55f;
            origin = new Vector2(x - 110 * _scale, viewportTop.Y - 95 * _scale);
        }
        var orb = Create(entry, target, new Vector3(origin.X, origin.Y, 0));
        orb.Borrowed = borrowedFrom is not null;
        orb.NeedsForecast = !orb.Borrowed;
        orb.LaunchPending = !fromAbove;
        if (fromAbove)
        {
            orb.Velocity = new Vector3(210, 440, 70) * _scale;
            orb.ReleaseAge = 0;
        }
        _orbs.Add(orb);
    }

    private void RefillOrbs()
    {
        for (int i = 0; i < _waiting.Count;)
        {
            var (target, entry, dealer) = _waiting[i];
            if (!StillQueued(target, entry, dealer is not null))
            {
                _waiting.RemoveAt(i);
                continue;
            }
            var limit = target is null ? ChronoskimmerConfig.AreaOrbs : ChronoskimmerConfig.OrbsPerEnemy;
            if (!HasRoom(target, limit)) { i++; continue; }
            _waiting.RemoveAt(i);
            SpawnOrb(target, entry, dealer, fromAbove: true);
        }
    }

    internal static void RestoreArea(IEnumerable<DelayedAttack> entries)
    {
        if (Layer(create: false) is not { } layer) return;
        foreach (var entry in entries)
            if (entry.AreaGroup is { } group && layer._areaStrikes.Remove(group, out var strike))
                layer.BounceOrb(null, entry, strike.Origin);
    }

    internal static void Rebound(Creature target, DelayedAttack entry, DelayedAttack original)
    {
        if (Layer(create: false) is not { } layer || layer.CreatureBounds(target) is not { } bounds) return;
        Vector2 center = bounds.GetCenter();
        var origin = original.AreaGroup is { } group && layer._areaStrikes.TryGetValue(group, out var strike)
            ? strike.Origin : new Vector3(center.X, center.Y, 0);
        layer.BounceOrb(target, entry, origin);
    }

    internal static void ReboundArea(DelayedAttack entry, DelayedAttack original)
    {
        var layer = Layer(create: true);
        if (layer is null) return;
        if (original.AreaGroup is { } replayed && layer._replays.Remove(replayed, out var placeholder)
            && layer._orbs.Contains(placeholder))
        {
            placeholder.Entry = entry;
            placeholder.Provisional = false;
            placeholder.Size = Diameter(entry.DamagePerHit);
            layer.ResizeCluster(placeholder);
            return;
        }
        if (original.AreaGroup is { } group && layer._areaStrikes.TryGetValue(group, out var strike))
            layer.BounceOrb(null, entry, strike.Origin);
        else
            layer.QueueOrb(null, entry, borrowedFrom: null);
    }

    // Removes a re-summoned area orb whose replay did not happen.
    internal static void DropReplay(object? group)
    {
        if (group is null || Layer(create: false) is not { } layer || !layer._replays.Remove(group, out var orb)) return;
        if (layer._dragged == orb) layer._dragged = null;
        layer._orbs.Remove(orb);
    }

    // Time Loop keeps the exploded area orb and shrinks it to the replay's damage.
    private bool SummonReplay(Orb exploded, Vector3 origin)
    {
        exploded.ReplayOnBurst = false;
        if (exploded.Entry.AreaGroup is not { } group || _replays.ContainsKey(group)) return false;
        int damage = Mechanics.DelayedForecast.ReplayDamage(exploded.Entry.BaseDamage,
            exploded.Entry.Dealer.GetPowerAmount<TimeLoopPower>());
        if (damage <= 0) return false;
        Rearm(exploded, exploded.Entry with { DamagePerHit = damage, Hits = 1 }, null, origin);
        exploded.Provisional = true;
        exploded.Velocity = new Vector3(0, 0, 40 * _scale * ReboundBoost);
        exploded.ReleaseAge = 0;
        foreach (var mote in exploded.Motes) mote.Velocity = exploded.Velocity;
        _replays[group] = exploded;
        return true;
    }

    // Puts an orb that already hit back into play for a new entry. Its trail continues.
    private void Rearm(Orb orb, DelayedAttack entry, Creature? target, Vector3? position = null)
    {
        if (_dragged == orb) _dragged = null;
        orb.Entry = entry;
        orb.Target = target;
        orb.Phase = Motion.Orbit;
        orb.Size = Diameter(entry.DamagePerHit);
        orb.StrikeElapsed = 0;
        orb.StartDelay = 0;
        orb.LaunchDelay = 0;
        orb.LingerAge = 0;
        orb.FireworkOnImpact = false;
        orb.ReplayOnBurst = false;
        orb.Provisional = false;
        orb.LingerOnImpact = false;
        orb.ScheduledLaunch = -1;
        orb.PreparedImpact = null;
        orb.PlayLaunchSound = false;
        orb.LaunchPending = false;
        orb.LaunchSpeed = 0;
        orb.NeedsForecast = true;
        orb.SpeedScale = (float)GD.RandRange(0.9f, 1.1f);
        if (position is { } at)
        {
            orb.Position = at;
            orb.PlacedCenter = at;
        }
        foreach (var mote in orb.Motes)
        {
            mote.Landed = false;
            mote.Impact?.TrySetResult();
            mote.Impact = null;
            if (position is { } point) mote.Position = point;
        }
        int count = Math.Max(1, entry.Hits);
        if (orb.Motes.Length != count)
        {
            int existing = orb.Motes.Length;
            Array.Resize(ref orb.Motes, count);
            for (int i = existing; i < count; i++)
                orb.Motes[i] = new Mote { Index = i, Position = orb.Position, Velocity = orb.Velocity };
        }
    }

    private Orb? TakeLingering(Creature target)
        => _orbs.FirstOrDefault(orb => orb.Phase == Motion.Linger && orb.Target == target);

    // The orb keeps its momentum through the hit and swings around the target on a damped spring,
    // so a repeat that reuses it continues without a pause.
    private static void StartLinger(Orb orb)
    {
        orb.Phase = Motion.Linger;
        orb.LingerAge = 0;
        orb.StrikeElapsed = 0;
        foreach (var mote in orb.Motes)
        {
            mote.Landed = false;
            mote.Impact = null;
        }
    }

    internal static Func<Task>? ImmediateStrike(Creature target, DelayedAttack entry, bool repeat, bool reuse = false)
    {
        var pace = StrikePace.ForMultiplayer(StrikePace.DirectLead);
        var strike = ImmediateVisual(target, entry, repeat, reuse, pace);
        return pace is not null ? pace.Next : strike;
    }

    private static Func<Task>? ImmediateVisual(Creature target, DelayedAttack entry, bool repeat, bool reuse, StrikePace? pace)
    {
        if (!ChronoskimmerConfig.DelayedDamageEffects || Layer(create: true) is not { } layer
            || layer.CreatureBounds(target) is not { } bounds) return null;
        var destination = bounds.GetCenter();
        var source = layer.CreatureBounds(entry.Dealer)?.GetCenter() ?? layer.Size * new Vector2(0.22f, 0.52f);
        var direction = (destination - source).Normalized();
        if (direction.IsZeroApprox()) direction = Vector2.Right;
        // A repeat reuses the orb that is still moving from the previous hit.
        var lingering = repeat ? layer.TakeLingering(target) : null;
        var orb = lingering;
        if (orb is not null) layer.Rearm(orb, entry, target);
        else
        {
            var origin = repeat ? destination : source;
            orb = layer.Create(entry, target, new Vector3(origin.X, origin.Y, 0));
            layer._orbs.Add(orb);
        }
        orb.PlaybackSpeed = Mechanics.DelayedPlayback.Speed;
        orb.LingerOnImpact = reuse;
        if (repeat)
        {
            // Continue in the direction the orb was travelling when it hit.
            if (LastImpact.TryGetValue(target, out var impact) && !Point(impact.Value).IsZeroApprox())
                direction = Point(impact.Value).Normalized();
            float kick = 0.5f * ChronoskimmerConfig.OrbJumpAcceleration * JumpTime * layer._scale * ReboundBoost;
            var planar = direction.Rotated((float)GD.RandRange(-0.1 * Mathf.Pi, 0.1 * Mathf.Pi)) * kick;
            // The added velocity can also push the orb into or out of the screen.
            var added = new Vector3(planar.X, planar.Y, (float)GD.RandRange(-0.8, 0.8) * kick);
            foreach (var mote in orb.Motes)
                mote.Velocity = (lingering is null ? Vector3.Zero : mote.Velocity) + added;
        }
        return layer.StartStrike(orb, destination, wait: pace is null, liftMultiplier: 0, pace: pace);
    }

    private void BounceOrb(Creature? target, DelayedAttack entry, Vector3 origin)
    {
        if (!ChronoskimmerConfig.DelayedDamageEffects) return;
        // A queued or already-returning cluster needs no second representation.
        _waiting.RemoveAll(item => item.Target == target && ReferenceEquals(item.Entry, entry));
        if (_orbs.Any(orb => orb.Phase == Motion.Orbit && orb.Target == target && ReferenceEquals(orb.Entry, entry))) return;
        int limit = target is null ? ChronoskimmerConfig.AreaOrbs : ChronoskimmerConfig.OrbsPerEnemy;
        if (!HasRoom(target, limit))
        {
            _waiting.Add((target, entry, null));
            return;
        }
        var bounce = target is not null ? TakeLingering(target) : null;
        if (bounce is not null) Rearm(bounce, entry, target);
        else
        {
            bounce = Create(entry, target, origin);
            _orbs.Add(bounce);
        }
        bounce.NeedsForecast = true;
        bounce.Velocity = new Vector3(0, target is null ? 0 : -410 * _scale * ReboundBoost, 40 * _scale * ReboundBoost);
        foreach (var mote in bounce.Motes) mote.Velocity = bounce.Velocity;
        bounce.ReleaseAge = 0;
    }

    internal static void Replace(DelayedAttack original, DelayedAttack replacement)
    {
        if (Layer(create: false) is not { } layer) return;
        for (int i = 0; i < layer._waiting.Count; i++)
        {
            var pending = layer._waiting[i];
            if (ReferenceEquals(pending.Entry, original))
                layer._waiting[i] = (pending.Target, replacement, pending.BorrowedFrom);
        }
        foreach (var orb in layer._orbs.Where(orb => orb.Phase == Motion.Orbit && ReferenceEquals(orb.Entry, original)))
        {
            orb.Entry = replacement;
            orb.Size = Diameter(replacement.DamagePerHit);
            layer.ResizeCluster(orb);
        }
    }

    internal static Func<Task>? BeginStrike(Creature target, DelayedAttack entry, bool waitForImpact = true, bool areaTargetOnly = false,
        bool replay = false, bool reuse = false)
    {
        // Multiplayer hits follow a fixed schedule. The orbs fly to it, and the damage never waits on local graphics.
        var pace = waitForImpact ? StrikePace.ForMultiplayer(entry.IsArea ? StrikePace.AreaLead : StrikePace.SingleLead) : null;
        var strike = BeginVisualStrike(target, entry, waitForImpact && pace is null, areaTargetOnly, replay, reuse, pace);
        return pace is not null ? pace.Next : strike;
    }

    private static Func<Task>? BeginVisualStrike(Creature target, DelayedAttack entry, bool waitForImpact, bool areaTargetOnly,
        bool replay, bool reuse, StrikePace? pace)
    {
        if (!ChronoskimmerConfig.DelayedDamageEffects || Layer(create: false) is not { } layer
            || layer.CreatureBounds(target) is not { } bounds) return null;
        if (entry.IsArea && entry.AreaGroup is { } area)
            return layer.StartAreaStrike(target, entry, area, waitForImpact, areaTargetOnly,
                speed: Mechanics.DelayedPlayback.Speed, replay: replay, pace: pace);

        // Multiplayer never prepares a launch, so the prepared orb is single-player only.
        if (pace is null && layer._prepared.Remove(entry, out var prepared) && prepared.Target == target
            && ReferenceEquals(prepared.Entry, entry))
        {
            // An orb launched ahead of its turn may already have landed. Its impacts are then complete.
            if (prepared.PreparedImpact is { } launched) return launched;
            if (layer._orbs.Contains(prepared) && prepared.Phase == Motion.Orbit)
            {
                // Its turn came before the scheduled launch: launch it now.
                prepared.LingerOnImpact = reuse;
                prepared.ScheduledLaunch = -1;
                return layer.StartStrike(prepared, bounds.GetCenter(), waitForImpact);
            }
        }
        var orb = layer._orbs.FirstOrDefault(orb => orb.Target == target && ReferenceEquals(orb.Entry, entry)
            && orb.Phase == Motion.Orbit);
        if (orb is null) return null;
        orb.ScheduledLaunch = -1;
        orb.PlaybackSpeed = Mechanics.DelayedPlayback.Speed;
        orb.LingerOnImpact = reuse;
        return layer.StartStrike(orb, bounds.GetCenter(), waitForImpact, pace: pace);
    }

    internal static void PrepareArea(Creature target, DelayedAttack entry, float launchDelay, float speed, bool replay = false)
    {
        if (!ChronoskimmerConfig.DelayedDamageEffects || RunManager.Instance.NetService.Type.IsMultiplayer()
            || entry.AreaGroup is not { } area || Layer(create: false) is not { } layer) return;
        layer.StartAreaStrike(target, entry, area, wait: true, targetOnly: false, launchDelay, speed, replay);
    }

    // Launches a queued single-target orb after launchDelay seconds of playback, before its damage resolves.
    internal static void PrepareSingle(Creature target, DelayedAttack entry, float launchDelay, float speed, bool reuse)
    {
        if (!ChronoskimmerConfig.DelayedDamageEffects || RunManager.Instance.NetService.Type.IsMultiplayer()
            || entry.IsArea || Layer(create: false) is not { } layer || layer._prepared.ContainsKey(entry)) return;
        var orb = layer._orbs.FirstOrDefault(orb => orb.Target == target && ReferenceEquals(orb.Entry, entry)
            && orb.Phase == Motion.Orbit && !orb.Borrowed);
        if (orb is null) return;
        orb.PlaybackSpeed = speed;
        orb.LingerOnImpact = reuse;
        orb.PreparedImpact = null;
        orb.ScheduledLaunch = Math.Max(0, launchDelay);
        layer._prepared[entry] = orb;
    }

    private void LaunchScheduled(Orb orb, float dt)
    {
        if (orb.ScheduledLaunch < 0) return;
        orb.ScheduledLaunch -= dt;
        if (orb.ScheduledLaunch > 0) return;
        orb.ScheduledLaunch = -1;
        if (orb.Target is not { } target || CreatureBounds(target) is not { } bounds) return;
        orb.PreparedImpact = StartStrike(orb, bounds.GetCenter(), wait: true);
    }

    private Func<Task>? StartAreaStrike(Creature target, DelayedAttack entry, object area, bool wait, bool targetOnly, float launchDelay = 0, float speed = 1f,
        bool replay = false, StrikePace? pace = null)
    {
        if (_areaStrikes.TryGetValue(area, out var existing))
        {
            if (existing.Callbacks.TryGetValue(target, out var callback)) return callback;
            if (CreatureBounds(target) is not { } lateBounds) return null;
            // Enemies summoned after the area split get their own visual branch.
            var child = Create(entry, target, existing.Origin);
            child.PlaybackSpeed = speed;
            _orbs.Add(child);
            return existing.Callbacks[target] = StartStrike(child, lateBounds.GetCenter(), wait, liftMultiplier: 0, pace: pace);
        }

        var parent = _orbs.FirstOrDefault(orb => orb.Target is null && orb.Phase == Motion.Orbit
            && ReferenceEquals(area, orb.Entry.AreaGroup));
        if (parent is null || entry.Dealer.CombatState is not { } combat) return null;

        var branches = new Dictionary<Creature, (DelayedAttack Entry, Vector2 Center)>();
        foreach (var enemy in targetOnly ? new[] { target } : combat.HittableEnemies)
        {
            var attack = enemy == target ? entry : DelayedDamagePower.Entries(enemy).FirstOrDefault(candidate =>
                candidate.IsArea && ReferenceEquals(candidate.AreaGroup, area) && !DelayedDamagePower.IsDeferred(candidate));
            if (attack is not null && CreatureBounds(enemy) is { } bounds)
                branches.Add(enemy, (attack, bounds.GetCenter()));
        }
        var callbacks = new Dictionary<Creature, Func<Task>?>();

        if (branches.Count <= 1)
        {
            if (!branches.TryGetValue(target, out var branch)) return null;
            _areaStrikes.Add(area, new(callbacks, new Vector3(branch.Center.X, branch.Center.Y, 0)));
            parent.Target = target;
            parent.Entry = entry;
            parent.PlaybackSpeed = speed;
            parent.FireworkOnImpact = true;
            parent.ReplayOnBurst = replay;
            parent.StartDelay = launchDelay;
            parent.LaunchDelay = launchDelay;
            parent.PlayLaunchSound = ChronoskimmerConfig.OrbJumpAcceleration > 0;
            return callbacks[target] = StartStrike(parent, branch.Center, wait, pace: pace);
        }

        // Schedule every child from the same apex. Only the visual clock advances here;
        // the damage queue still resolves its original recipients and each hit in order.
        if (_dragged == parent) _dragged = null;
        float lift = Math.Max(0, ChronoskimmerConfig.OrbJumpAcceleration) * _scale;
        float delay = lift > 0 ? AreaJumpTime : 0;
        parent.Phase = Motion.AreaLift;
        parent.ReplayOnBurst = replay;
        parent.PlaybackSpeed = speed;
        parent.StartDelay = delay;
        parent.LaunchDelay = launchDelay;
        parent.PlayLaunchSound = delay > 0;
        parent.AreaLiftAcceleration = lift;
        var apex = parent.Position + new Vector3(0, AreaLiftOffset(delay, lift), 0);
        _areaStrikes.Add(area, new(callbacks, apex));
        foreach (var (enemy, branch) in branches)
        {
            var child = Create(branch.Entry, enemy, apex);
            child.StartDelay = launchDelay + delay;
            child.PlaybackSpeed = speed;
            _orbs.Add(child);
            callbacks.Add(enemy, StartStrike(child, branch.Center, wait, liftMultiplier: 0, pace: pace));
        }
        return callbacks.GetValueOrDefault(target);
    }

    private Func<Task>? StartStrike(Orb orb, Vector2 destination, bool wait, float liftMultiplier = 1, StrikePace? pace = null)
    {
        if (_dragged == orb) _dragged = null;
        orb.Phase = Motion.Strike;
        orb.Destination = new Vector3(destination.X, destination.Y, 0);

        var impacts = wait ? new Queue<Task>() : null;
        foreach (var mote in orb.Motes)
        {
            mote.StrikeDuration = ImpactTime(mote.Index, ChronoskimmerConfig.ClusterSpeedInfluence)
                / MathF.Sqrt(AccelerationFactor(orb.Size, ChronoskimmerConfig.OrbSizeResistance));
            mote.WindupOrigin = mote.Position;
            var velocity = mote.Velocity.LimitLength(1800 * _scale);
            float lift = Math.Max(0, ChronoskimmerConfig.OrbJumpAcceleration) * _scale * liftMultiplier;
            mote.WindupDuration = lift <= 0 ? 0 : orb.FireworkOnImpact ? AreaJumpTime : JumpTime;
            mote.AreaWindup = lift > 0 && orb.FireworkOnImpact;
            mote.WindupVelocity = lift > 0 ? WindupVelocity(velocity, _scale) : velocity;
            if (mote.AreaWindup) mote.WindupVelocity = new Vector3(mote.WindupVelocity.X, 0, mote.WindupVelocity.Z);
            mote.WindupAcceleration = new Vector3(0, -lift, 0);
            mote.StrikeOrigin = WindupPosition(mote, mote.WindupDuration);
            mote.StrikeVelocity = WindupVelocityAt(mote, mote.WindupDuration);
            if (pace is not null)
            {
                // Land on the multiplayer schedule, measured in this orb's playback time.
                float land = (pace.LandTime(mote.Index) - pace.Elapsed) * orb.PlaybackSpeed;
                mote.StrikeDuration = Math.Max(StrikePace.MinFlight, land - orb.StartDelay - mote.WindupDuration);
            }
            mote.StrikeAcceleration = StrikeAcceleration(mote.StrikeOrigin, mote.StrikeVelocity,
                orb.Destination, mote.StrikeDuration);
            if (impacts is not null)
            {
                mote.Impact = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                impacts.Enqueue(mote.Impact.Task);
            }
        }
        Log(orb, "strike", orb.Motes[0]);
        // Playtest 28: the hit sounds play backwards and end as each hit lands.
        // Playtest 30: sped-up Delayed damage plays its reversed sounds at the same speed.
        // Playtest 31: when the damage waits for this orb, each hit's sound also waits for the damage to reach it.
        var gate = impacts is null ? null : new ReversedHitSounds.Gate();
        if (gate is not null) ReversedHitSounds.Track(orb.Entry, gate);
        ReversedHitSounds.Schedule(orb.Entry,
            orb.Motes.Select(mote => (orb.StartDelay + mote.WindupDuration + mote.StrikeDuration) / orb.PlaybackSpeed),
            orb.PlaybackSpeed, gate);
        var last = orb.Motes[^1];
        return impacts is null ? null : WaitForImpacts(impacts, (orb.StartDelay + last.WindupDuration + last.StrikeDuration) / orb.PlaybackSpeed, gate);
    }

    // The area orb accelerates upwards, then brakes to exactly zero vertical speed.
    private static float AreaLiftOffset(float elapsed, float acceleration)
    {
        float rising = Math.Min(elapsed, AreaRiseTime);
        float braking = Math.Max(0, elapsed - AreaRiseTime);
        return acceleration * (-rising * rising * 0.5f - rising * braking + braking * braking * 0.25f);
    }

    private static Vector3 WindupPosition(Mote mote, float elapsed)
        => mote.AreaWindup
            ? mote.WindupOrigin + mote.WindupVelocity * elapsed
                + new Vector3(0, AreaLiftOffset(elapsed, -mote.WindupAcceleration.Y), 0)
            : PositionAt(mote.WindupOrigin, mote.WindupVelocity, mote.WindupAcceleration, elapsed);

    private static Vector3 WindupVelocityAt(Mote mote, float elapsed)
        => mote.AreaWindup
            ? mote.WindupVelocity + new Vector3(0, mote.WindupAcceleration.Y
                * (Math.Min(elapsed, AreaRiseTime) - Math.Max(0, elapsed - AreaRiseTime) * 0.5f), 0)
            : mote.WindupVelocity + mote.WindupAcceleration * elapsed;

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
        => _orbs.Count(orb => orb.Target == target && orb.Phase == Motion.Orbit) < limit;

    private Func<Task> WaitForImpacts(Queue<Task> impacts, float lastImpact, ReversedHitSounds.Gate? gate = null)
    {
        var timer = GetTree().CreateTimer(lastImpact + 0.4f);
        async Task Timeout() => await ToSignal(timer, SceneTreeTimer.SignalName.Timeout);
        var timeout = Timeout();

        // A paused or closed combat scene cannot keep the damage action waiting.
        async Task Next()
        {
            gate?.ReleaseNext();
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
            Tilt = (float)GD.RandRange(0, ChronoskimmerConfig.OrbitTiltPercent * 0.01f),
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
        for (int i = existing; i < count; i++) orb.Motes[i] = new Mote { Index = i };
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

    private static float AdvanceHelixPhase(float phase, float orbitRate, float steering, float dt)
        => Mathf.PosMod(phase + (5 + orbitRate) * steering * dt, Mathf.Tau);

    private float ClusterRadius(Orb orb) => Math.Max(9, orb.Size * 0.72f) * _scale;

    // Each mote is a visual offset from the simulated cluster center. The transported
    // frame avoids a sudden roll when the center crosses the camera axis.
    private void PlaceMotes(Orb orb, float dt)
    {
        if (dt > 0 && (_dragged == orb || orb.ReleaseAge >= 0 && orb.ReleaseAge <= ReleaseCoast))
        {
            var translation = orb.Position - orb.PlacedCenter;
            foreach (var mote in orb.Motes)
            {
                mote.Position += translation;
                mote.Velocity = orb.Velocity;
            }
            orb.PlacedCenter = orb.Position;
            return;
        }
        orb.PlacedCenter = orb.Position;
        // Reacquiring the orbit may reset its target angle, so the cluster keeps its own phase.
        float steering = orb.ReleaseAge < 0 ? 1 : ReleasedOrbitInfluence(orb.ReleaseAge);
        orb.HelixPhase = AdvanceHelixPhase(orb.HelixPhase, orb.OrbitRate, steering, dt);
        if (!orb.Velocity.IsZeroApprox())
        {
            var nextAxis = orb.Axis.Slerp(orb.Velocity.Normalized(), dt > 0 ? 1 - Mathf.Exp(-10 * dt * steering) : 1);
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
        float radius = ClusterRadius(orb);
        float phase = orb.HelixPhase;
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
        _scale = Math.Max(0.1f, Math.Min(GetViewportRect().Size.X / 1920, GetViewportRect().Size.Y / 1080));
        float frame = Math.Min(0.05f, (float)delta);
        AdvanceFireworks(frame);
        RefillOrbs();
        if (_orbs.Count == 0)
        {
            if (_areaStrikes.Count != 0) PruneAreaStrikes();
            // An orb removed outside this loop still has a view to free.
            if (HasViews) UpdateViews();
            return;
        }
        for (int i = _orbs.Count - 1; i >= 0; i--)
        {
            var orb = _orbs[i];
            float dt = frame * orb.PlaybackSpeed;
            orb.Age += dt;
            if (orb.PlayLaunchSound && orb.StrikeElapsed + dt >= orb.LaunchDelay)
            {
                orb.PlayLaunchSound = false;
                PlayFireworkSound("launch", orb.PlaybackSpeed);
            }
            if (orb.Phase == Motion.Strike)
            {
                if (AdvanceStrike(orb, dt))
                {
                    if (orb.FireworkOnImpact) BurstFirework(orb, orb.Destination);
                    if (orb.ReplayOnBurst && SummonReplay(orb, orb.Destination)) continue;
                    if (orb.LingerOnImpact)
                    {
                        StartLinger(orb);
                        continue;
                    }
                    _orbs.RemoveAt(i);
                    continue;
                }
                if (orb.StrikeElapsed < orb.StartDelay) continue;
            }
            else if (orb.Phase == Motion.Linger)
            {
                orb.LingerAge += frame;
                if (orb.LingerAge >= LingerSeconds || !AdvanceLinger(orb, dt))
                {
                    _orbs.RemoveAt(i);
                    continue;
                }
            }
            else if (orb.Phase == Motion.Escape)
            {
                if (!AdvanceEscape(orb, dt))
                {
                    _orbs.RemoveAt(i);
                    continue;
                }
            }
            else if (orb.Phase == Motion.AreaLift)
            {
                float previous = AreaLiftOffset(Math.Max(0, orb.StrikeElapsed - orb.LaunchDelay), orb.AreaLiftAcceleration);
                orb.StrikeElapsed += dt;
                if (orb.StrikeElapsed < orb.LaunchDelay) continue;
                float liftTime = orb.StrikeElapsed - orb.LaunchDelay;
                if (liftTime >= orb.StartDelay)
                {
                    var apex = orb.Position + new Vector3(0, AreaLiftOffset(orb.StartDelay, orb.AreaLiftAcceleration) - previous, 0);
                    BurstFirework(orb, apex);
                    if (orb.ReplayOnBurst && SummonReplay(orb, apex)) continue;
                    _orbs.RemoveAt(i);
                    continue;
                }
                float deltaY = AreaLiftOffset(liftTime, orb.AreaLiftAcceleration) - previous;
                orb.Position += new Vector3(0, deltaY, 0);
                orb.Velocity = new Vector3(0, deltaY / dt, 0);
                PlaceMotes(orb, dt);
            }
            else
            {
                if (!orb.Provisional && !StillQueued(orb) || OrbitBounds(orb) is not { } bounds)
                {
                    if (_dragged == orb) _dragged = null;
                    _orbs.RemoveAt(i);
                    continue;
                }
                if (_dragged == orb)
                {
                    orb.Acceleration = Vector3.Zero;

                }
                else AdvanceOrbit(orb, bounds, dt);
                LaunchScheduled(orb, dt);
                if (orb.Phase != Motion.Orbit) continue;
                if (orb.Target is null)
                {
                    float right = AreaRightLimit(orb);
                    if (orb.EdgeFree && orb.ReleaseAge < 0 && _dragged != orb && orb.Position.X <= right)
                        orb.EdgeFree = false;
                    if (!orb.EdgeFree && orb.Position.X > right)
                    {
                        orb.Position.X = right;
                        orb.Velocity.X = Math.Min(0, orb.Velocity.X);
                    }
                }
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
                    : orb.Phase == Motion.AreaLift ? "area lift" : orb.ReleaseAge >= 0 ? "release recovery" : "orbit";
                Log(orb, phase, mote);
            }
        }
        if (_areaStrikes.Count != 0) PruneAreaStrikes();
        if (_prepared.Count != 0)
            foreach (var (entry, orb) in _prepared.ToArray())
                if (!ReferenceEquals(orb.Entry, entry) || orb.PreparedImpact is null && !_orbs.Contains(orb)
                    || !StillQueued(orb.Target, entry, borrowed: false)) _prepared.Remove(entry);
        RefillOrbs();
        UpdateViews();
    }

    // A damped spring around the target: the orb overshoots and swings back while the next repeat starts.
    private bool AdvanceLinger(Orb orb, float dt)
    {
        if (orb.Target is not { IsHittable: true } target
            || CreatureBounds(target) is not { } bounds) return false;
        var center = bounds.GetCenter();
        orb.Destination = new Vector3(center.X, center.Y, 0);
        foreach (var mote in orb.Motes)
        {
            var acceleration = (orb.Destination - mote.Position) * 60f - mote.Velocity * 2.5f;
            mote.Velocity += acceleration * dt;
            mote.Position += mote.Velocity * dt;
        }
        orb.Position = orb.Motes[0].Position;
        orb.Velocity = orb.Motes[0].Velocity;
        return true;
    }

    // A cleared orb accelerates upwards and is removed once it is above the screen.
    private bool AdvanceEscape(Orb orb, float dt)
    {
        var lift = new Vector3(0, -2600 * _scale, 0);
        float top = (GetGlobalTransformWithCanvas().AffineInverse() * GetViewportRect().Position).Y;
        bool visible = false;
        foreach (var mote in orb.Motes)
        {
            mote.Velocity += lift * dt;
            mote.Position += mote.Velocity * dt;
            float margin = Radius(orb, mote.Position.Z) + ClusterRadius(orb);
            visible |= mote.Position.Y + margin >= top || mote.Trail.Any(point => point.Point.Y + margin >= top);
        }
        orb.Position = orb.Motes[0].Position;
        orb.Velocity = orb.Motes[0].Velocity;
        return visible;
    }

    // Future Me's Problem debt paid with Block. A cleared debt's orb flies upwards. A partly paid debt
    // keeps its orb, and a smaller orb sized by the Block paid flies out of it.
    internal static void PaidDebt(Creature owner, DelayedAttack remaining, int paid, bool cleared)
    {
        if (!ChronoskimmerConfig.DelayedDamageEffects || paid <= 0 || Layer(create: false) is not { } layer) return;
        layer._waiting.RemoveAll(item => cleared && item.Target == owner && ReferenceEquals(item.Entry, remaining));
        var orb = layer._orbs.FirstOrDefault(candidate => candidate.Borrowed && candidate.Target == owner
            && candidate.Phase == Motion.Orbit && ReferenceEquals(candidate.Entry, remaining));
        if (orb is null) return;
        if (layer._dragged == orb) layer._dragged = null;
        var escaping = orb;
        if (!cleared)
        {
            escaping = layer.Create(remaining with { DamagePerHit = paid }, owner, orb.Position);
            escaping.Borrowed = true;
            for (int i = 0; i < Math.Min(escaping.Motes.Length, orb.Motes.Length); i++)
            {
                escaping.Motes[i].Position = orb.Motes[i].Position;
                escaping.Motes[i].Velocity = orb.Motes[i].Velocity;
            }
            layer._orbs.Add(escaping);
        }
        escaping.Phase = Motion.Escape;
        escaping.LaunchPending = false;
        var kick = new Vector3((float)GD.RandRange(-160, 160), -520, (float)GD.RandRange(-60, 60)) * layer._scale;
        foreach (var mote in escaping.Motes)
            mote.Velocity = new Vector3(mote.Velocity.X * 0.4f, Math.Min(0, mote.Velocity.Y), mote.Velocity.Z * 0.4f) + kick;
    }

    private static bool AdvanceStrike(Orb orb, float dt)
    {
        orb.StrikeElapsed += dt;
        if (orb.StrikeElapsed < orb.StartDelay) return false;
        bool allLanded = true;
        foreach (var mote in orb.Motes)
        {
            if (mote.Landed) continue;
            float flight = orb.StrikeElapsed - orb.StartDelay;
            float elapsed = flight - mote.WindupDuration;
            if (elapsed < 0)
            {
                mote.Position = WindupPosition(mote, flight);
                mote.Velocity = WindupVelocityAt(mote, flight);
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
            if (orb.Target is { } struck) LastImpact.AddOrUpdate(struck, new StrongBox<Vector3>(mote.Velocity));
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
                TrackDrag(button.Position, reportedVelocity: null);
                ReleaseDrag();
                GetViewport().SetInputAsHandled();
                return;
            }

            var mouse = GetGlobalTransformWithCanvas().AffineInverse() * button.Position;
            _dragged = _orbs.Where(orb => orb.Phase == Motion.Orbit && CanGrab(orb, mouse))
                .MinBy(orb => orb.Position.Z);
            if (_dragged is null) return;
            _grabOffset = Point(_dragged.Position) - mouse;
            _lastDragMotion = Time.GetTicksMsec();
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
            TrackDrag(motion.Position, motion.Velocity);
            GetViewport().SetInputAsHandled();
        }
    }

    private void TrackDrag(Vector2 viewportPosition, Vector2? reportedVelocity)
    {
        if (_dragged is not { } orb) return;
        var inverse = GetGlobalTransformWithCanvas().AffineInverse();
        var point = inverse * viewportPosition + _grabOffset;
        var movement = point - Point(orb.Position);
        if (movement.LengthSquared() < 0.01f) return;
        ulong now = Time.GetTicksMsec();
        float seconds = Math.Max(0.008f, (now - _lastDragMotion) / 1000f);
        float speed = reportedVelocity is { } reported
            ? (inverse.BasisXform(reported)).Length() : movement.Length() / seconds;
        if (speed < 1) speed = movement.Length() / seconds;
        var velocity = DragVelocity(movement, speed, _scale);
        orb.Position = new Vector3(point.X, point.Y, orb.Position.Z);
        orb.Velocity = new Vector3(velocity.X, velocity.Y, 0);
        _lastDragMotion = now;
    }

    private static Vector2 DragVelocity(Vector2 movement, float speed, float scale)
        => movement.Normalized() * Math.Min(speed, 1800 * scale);

    private bool CanGrab(Orb orb, Vector2 mouse)
    {
        if (orb.Motes.Length > 1)
        {
            var center = Point(orb.Position);
            float radius = ClusterRadius(orb) + Radius(orb, orb.Position.Z);
            foreach (var mote in orb.Motes)
                radius = Math.Max(radius, center.DistanceTo(Point(mote.Position)) + Radius(orb, mote.Position.Z));
            return center.DistanceSquaredTo(mouse) <= radius * radius;
        }
        return orb.Motes.Any(mote => Point(mote.Position).DistanceSquaredTo(mouse)
            <= Mathf.Pow(Radius(orb, mote.Position.Z), 2));
    }

    private void ReleaseDrag()
    {
        if (_dragged is not { } orb) return;
        orb.ReleaseAge = 0;
        orb.EdgeFree = orb.Target is null;
        orb.Acceleration = Vector3.Zero;
        if (Time.GetTicksMsec() - _lastDragMotion > 120) orb.Velocity = Vector3.Zero;
        _dragged = null;
        Log(orb, "release");
    }

    // Steering builds linearly to its full value over one second after a throw.
    private static float ReleasedOrbitInfluence(float age)
        => Math.Clamp((age - ReleaseCoast) / OrbitReturnSeconds, 0, 1);

    private void AdvanceOrbit(Orb orb, Rect2 bounds, float dt)
    {
        var target = orb.Target ?? orb.Entry.Dealer.CombatState?.HittableEnemies.FirstOrDefault();
        if (orb.NeedsForecast && target is not null)
        {
            var multipliers = orb.Entry.Modifiers.Where(modifier => modifier.Additive == 0);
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
        float angularSpeed = (orb.Borrowed ? -desiredSpeed : desiredSpeed) / radius;
        orb.OrbitRate = angularSpeed;
        float centerX = bounds.GetCenter().X;
        if (orb.Target is null)
        {
            float right = AreaRightLimit(orb);
            radius = Math.Min(radius, Math.Max(26 * _scale, right * 0.5f));
            centerX = Math.Min(centerX, right - radius);
        }
        float influence = 1;
        if (orb.ReleaseAge >= 0)
        {
            float previous = orb.ReleaseAge;
            orb.ReleaseAge += dt;
            influence = ReleasedOrbitInfluence(orb.ReleaseAge);
            if (orb.ReleaseAge <= ReleaseCoast)
            {
                orb.Acceleration = Vector3.Zero;
                orb.Position += orb.Velocity * dt;
                return;
            }
            if (previous <= ReleaseCoast)
                orb.Angle = Mathf.Atan2(orb.Position.Z, orb.Position.X - centerX);
            if (influence >= 1) orb.ReleaseAge = -1;
        }
        orb.Angle = Mathf.PosMod(orb.Angle + angularSpeed * dt, Mathf.Tau);
        float sine = Mathf.Sin(orb.Angle);
        float cosine = Mathf.Cos(orb.Angle);
        float tilt = 0.10f + orb.Tilt;
        var destination = OrbitPoint(orb.Angle, radius, centerX, orbitHeight, tilt);
        var tangent = new Vector3(-sine, tilt * cosine, cosine) * (orb.Borrowed ? -desiredSpeed : desiredSpeed);
        var displacement = destination - orb.Position;
        if (orb.LaunchPending)
        {
            orb.LaunchPending = false;
            orb.LaunchSpeed = InitialSpeed(desiredSpeed, displacement.Length());
            orb.Velocity = (displacement.IsZeroApprox() ? tangent.Normalized() : displacement.Normalized()) * orb.LaunchSpeed;
        }
        float proximity = 1 - Mathf.SmoothStep(radius * 0.5f, radius * 3, displacement.Length());
        float steering = Math.Max(1, ChronoskimmerConfig.OrbAcceleration) / 160f;
        var centripetal = new Vector3(-cosine, -tilt * sine, -sine) * (desiredSpeed * Math.Abs(angularSpeed));
        // Blend force, never velocity. Tangential alignment returns more slowly than attraction
        // so a throw against the orbit does not acquire an immediate opposite component.
        // While a thrown orb recovers, align only its on-screen velocity. Where the orbit points into
        // the screen, a full 3D alignment turned the throw into depth motion and it appeared to stall.
        var alignment = tangent - orb.Velocity;
        if (orb.ReleaseAge >= 0) alignment = new Vector3(alignment.X, alignment.Y, alignment.Z * influence);
        orb.Acceleration = steering * influence * (displacement * Mathf.Lerp(10, 34, proximity)
            + alignment * (Mathf.Lerp(4, 10, proximity) * influence) + centripetal * proximity);
        orb.Acceleration = orb.Acceleration.LimitLength(4800 * _scale)
            * AccelerationFactor(orb.Size, ChronoskimmerConfig.OrbSizeResistance);
        orb.Velocity += orb.Acceleration * dt;
        if (orb.LaunchSpeed > 0)
        {
            // Playtest 23: brake on arrival. The launch speed decayed too slowly, so new orbs flew past the orbit.
            // Limiting speed in proportion to the remaining distance lets the orb settle onto its orbit point.
            float distance = displacement.Length();
            float arrival = Math.Max(desiredSpeed, LaunchArrivalRate * distance);
            orb.Velocity = orb.Velocity.LimitLength(Math.Min(arrival, LaunchSpeedLimit(orb.LaunchSpeed, desiredSpeed, orb.Age)));
            if (orb.Age >= 2.5f || distance <= radius * 0.15f) orb.LaunchSpeed = 0;
        }
        orb.Position += orb.Velocity * dt;
    }

    private static float AccelerationFactor(float diameter, float percent)
        => 1f / (1f + Math.Max(0, diameter - 10f) / 40f * Math.Max(0, percent) / 100f);

    private float AreaRightLimit(Orb orb)
        => Size.X - (orb.Size * 0.92f + 6) * _scale - ClusterRadius(orb);

    private static float AreaCoreRadius(float age)
    {
        float phase = Mathf.PosMod(age, 1.4f);
        float pulse = phase < 0.14f ? phase / 0.14f : 1 - (phase - 0.14f) / 1.26f;
        return Mathf.Lerp(0.50f, 0.78f, Mathf.SmoothStep(0, 1, pulse));
    }

    private static Vector3 OrbitPoint(float angle, float radius, float centerX, float height, float tilt)
        => new(centerX + Mathf.Cos(angle) * radius, height + tilt * Mathf.Sin(angle) * radius,
            Mathf.Sin(angle) * radius);

    // Speed per pixel of remaining distance while a new orb settles into orbit (1 / seconds).
    private const float LaunchArrivalRate = 4f;

    private static float InitialSpeed(float orbitSpeed, float distance) => 1.5f * Math.Max(3 * orbitSpeed, 2 * distance);

    private static float LaunchSpeedLimit(float initialSpeed, float orbitSpeed, float age)
        => Mathf.Lerp(orbitSpeed, initialSpeed, Mathf.Exp(-age * 1.8f));

    private static bool StillQueued(Orb orb) => StillQueued(orb.Target, orb.Entry, orb.Borrowed);

    private static bool StillQueued(Creature? target, DelayedAttack entry, bool borrowed) => borrowed
        ? target?.GetPower<ChronoskimmerBorrowedTimePower>()?.Tracks(entry) == true
        : target is not null
            ? DelayedDamagePower.Entries(target).Any(candidate => ReferenceEquals(candidate, entry))
            : entry.Dealer.CombatState is { } combat && DelayedDamagePower.AreaEntries(combat)
                .Any(candidate => ReferenceEquals(candidate, entry));

    private void PruneAreaStrikes()
    {
        var combat = _orbs.FirstOrDefault()?.Entry.Dealer.CombatState ?? CombatManager.Instance.DebugOnlyGetState();
        if (combat is null) { _areaStrikes.Clear(); return; }
        var active = DelayedDamagePower.AreaEntries(combat).Select(entry => entry.AreaGroup).ToHashSet();
        foreach (var area in _areaStrikes.Keys.Where(area => !active.Contains(area)).ToArray()) _areaStrikes.Remove(area);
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
        var hit = mote is null ? "" : $" hit={mote.Index + 1}";
        MainFile.Logger.Info($"[Orb physics] orb={orb.LogId}{hit} phase={phase} age={orb.Age:F2} position={mote?.Position ?? orb.Position} velocity={mote?.Velocity ?? orb.Velocity} acceleration={acceleration}");
    }

    // The two layers share viewport coordinates. Moving a view between them changes
    // occlusion by enemy art, but keeps its position and immutable trail samples.
    private void UpdateViews()
    {
        if (GodotObject.IsInstanceValid(_rear))
            _rear!.Transform = _rear.GetParent<CanvasItem>().GetGlobalTransformWithCanvas().AffineInverse()
                * GetGlobalTransformWithCanvas();

        _renderOrder.Clear();
        foreach (var orb in _orbs)
        {
            if (orb.Phase == Motion.Strike && orb.StrikeElapsed < orb.StartDelay) continue;
            foreach (var mote in orb.Motes)
                if (!mote.Landed) _renderOrder.Add((orb, mote));
        }
        float opacity = Mathf.Clamp(ChronoskimmerConfig.OrbTrailOpacity / 100f, 0, 1);
        var front = View(behind: false)!;
        var rear = View(behind: true);
        front.Begin();
        rear?.Begin();
        foreach (var (orb, mote) in _renderOrder)
        {
            float threshold = (mote.Behind ? -4 : 4) * _scale;
            bool behind = mote.Behind = mote.Position.Z > threshold && rear is not null;
            WriteMote(orb, mote, behind ? rear! : front, opacity);
        }
        front.Commit(opacity);
        rear?.Commit(opacity);
    }

    private static Vector2 Point(Vector3 value) => new(value.X, value.Y);

    private float Radius(Orb orb, float depth)
    {
        float scale = Mathf.Clamp(1 - depth * ChronoskimmerConfig.OrbDepthInfluence / (420 * _scale), 0.55f, 1.30f);
        return orb.Size * _scale * scale * 0.5f;
    }

    private void WriteMote(Orb orb, Mote mote, DepthView view, float opacity)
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
        Span<Vector4> trail = stackalloc Vector4[MaxTrailSamples];
        for (int i = 0; i < samples - 1; i++)
        {
            var (point, age) = points[points.Count - retained + i];
            float taper = Mathf.Sqrt(Mathf.Clamp(1 - (orb.Age - age) / TrailLife, 0, 1));
            float width = Radius(orb, point.Z) * taper;
            // The fourth value is the sample's depth, compared per pixel with the other orbs.
            trail[i] = new Vector4(point.X, point.Y, width, point.Z);
            var pad = Vector2.One * width;
            bounds = bounds.Expand(Point(point) - pad).Expand(Point(point) + pad);
        }
        if (samples > 0)
            trail[samples - 1] = new Vector4(center.X, center.Y, radius, mote.Position.Z);
        bounds = bounds.Grow(2);

        var row = view.Add(bounds);
        for (int i = 0; i < samples; i++) Set(row, i, trail[i].X, trail[i].Y, trail[i].Z, trail[i].W);
        Set(row, MaxTrailSamples, center.X, center.Y, axis.X, axis.Y);
        Set(row, MaxTrailSamples + 1, radius, stretch,
            orb.Target is null && orb.Entry.IsArea ? AreaCoreRadius(orb.Age) : 0.5f, samples);
        var accent = orb.Entry.IsArea ? AreaColor : orb.Entry.IsAttack ? Attack : Ability;
        var baseColor = BaseColor(orb);
        // The colors used to be source_color uniforms, which Godot converts to linear when 2D renders in HDR.
        // Texture data isn't converted, so the same conversion is done here.
        if (GetViewport()?.UseHdr2D == true)
        {
            accent = accent.SrgbToLinear();
            baseColor = baseColor.SrgbToLinear();
        }
        // Delayed damage on a player swaps the colors: red outside, cyan inside.
        Set(row, MaxTrailSamples + 2, accent.R, accent.G, accent.B, orb.Borrowed ? 1 : 0);
        Set(row, MaxTrailSamples + 3, baseColor.R, baseColor.G, baseColor.B, mote.Position.Z);
        Set(row, MaxTrailSamples + 4, bounds.Position.X, bounds.Position.Y, bounds.End.X, bounds.End.Y);

        static void Set(Span<float> row, int texel, float x, float y, float z, float w)
        {
            row[texel * 4] = x;
            row[texel * 4 + 1] = y;
            row[texel * 4 + 2] = z;
            row[texel * 4 + 3] = w;
        }
    }

    private void Clear()
    {
        foreach (var orb in _orbs)
            foreach (var mote in orb.Motes)
                mote.Impact?.TrySetResult();
        _orbs.Clear();
        _prepared.Clear();
        _waiting.Clear();
        _replays.Clear();
        ClearFireworks();
        foreach (var view in new[] { _frontView, _rearView })
            if (view is not null && GodotObject.IsInstanceValid(view.Node))
            {
                view.Node.Hide();
                view.Node.QueueFree();
            }
        _frontView = null;
        _rearView = null;
        _renderOrder.Clear();
        _dragged = null;
        _areaStrikes.Clear();
    }

    public override void _ExitTree()
    {
        Clear();
        if (GodotObject.IsInstanceValid(_rear) && !_rear!.IsQueuedForDeletion()) _rear.QueueFree();
    }
}
