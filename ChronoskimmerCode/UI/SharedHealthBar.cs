using System.Runtime.CompilerServices;
using Chronoskimmer.ChronoskimmerCode.Powers;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace Chronoskimmer.ChronoskimmerCode.UI;

/// <summary>
/// Shows the Quantum Entanglement pool with a native health bar. The bar is centered over the
/// linked players and spans their own health bars. It reads a display-only creature that never
/// joins the combat, so drawing it cannot change game state.
/// </summary>
internal sealed partial class SharedHealthBar : Control
{
    private static readonly ConditionalWeakTable<ICombatState, SharedHealthBar> Bars = new();
    private const float Gap = 18;
    private const float MinWidth = 160;

    private ICombatState? _combat;
    private SharedHpPool? _pool;
    private Creature? _display;
    private NHealthBar? _bar;
    private int _lastHp = -1;
    private int _lastMax = -1;
    private float _lastWidth = -1;

    internal static void Show(ICombatState combat, SharedHpPool pool)
    {
        try
        {
            if (Bars.TryGetValue(combat, out var existing) && GodotObject.IsInstanceValid(existing)
                && existing.IsInsideTree())
            {
                existing._pool = pool;
                existing.Refresh(force: true);
                return;
            }
            if (NCombatRoom.Instance?.Ui is not { } ui || !GodotObject.IsInstanceValid(ui) || !ui.IsInsideTree()) return;
            var template = pool.Members.Select(NativeBar).FirstOrDefault(bar => bar is not null);
            if (template is null || pool.Members.FirstOrDefault()?.Player is not { } owner) return;
            var bar = template.SceneFilePath is { Length: > 0 } path && ResourceLoader.Exists(path)
                ? GD.Load<PackedScene>(path).Instantiate<NHealthBar>()
                : template.Duplicate() as NHealthBar;
            if (bar is null) return;

            var holder = new SharedHealthBar
            {
                Name = "ChronoskimmerSharedHealthBar", MouseFilter = MouseFilterEnum.Ignore,
                _combat = combat, _pool = pool, _bar = bar
            };
            CombatReadouts.AddAtHandOrder(ui, holder);
            holder.AddChild(bar);
            IgnoreMouse(bar);
            holder._display = new Creature(owner, Math.Max(0, pool.CurrentHp), Math.Max(1, pool.MaxHp));
            bar.SetCreature(holder._display);
            Bars.AddOrUpdate(combat, holder);
            holder.Refresh(force: true);
            holder.Place();
        }
        catch (Exception error)
        {
            MainFile.Logger.Warn($"Could not show the shared health bar: {error.Message}");
        }
    }

    public override void _Process(double delta)
    {
        if (_combat is null || _pool is null || _bar is null || !GodotObject.IsInstanceValid(_bar)
            || SharedHpPool.For(_combat) != _pool || !CombatManager.Instance.IsInProgress)
        {
            QueueFree();
            return;
        }
        Visible = CombatReadouts.CanShow();
        if (!Visible) return;
        try
        {
            Refresh(force: false);
            Place();
        }
        catch (Exception error)
        {
            MainFile.Logger.Warn($"Removed the shared health bar after an error: {error.Message}");
            QueueFree();
        }
    }

    private void Refresh(bool force)
    {
        if (_pool is null || _display is null || _bar is null) return;
        int max = Math.Max(1, _pool.MaxHp);
        int hp = _pool.Collapsed ? 0 : Math.Clamp(_pool.CurrentHp, 0, max);
        if (!force && hp == _lastHp && max == _lastMax) return;
        if (_display.MaxHp != max) _display.SetMaxHpInternal(max);
        if (_display.CurrentHp != hp) _display.SetCurrentHpInternal(hp);
        _lastHp = hp;
        _lastMax = max;
        _bar.RefreshValues();
    }

    // Center the bar's own HP container, not the node origin, over the linked players.
    private void Place()
    {
        if (_pool is null || _bar is null) return;
        Rect2? bars = null;
        float top = float.MaxValue;
        float height = 0;
        foreach (var member in _pool.Members.Where(member => member.IsAlive))
        {
            if (NativeBar(member) is not { } native || !native.IsVisibleInTree()) continue;
            var rect = native.HpBarContainer.GetGlobalRect();
            bars = bars?.Merge(rect) ?? rect;
            height = Math.Max(height, rect.Size.Y);
            if (NCombatRoom.Instance?.GetCreatureNode(member) is { } node && GodotObject.IsInstanceValid(node))
                top = Math.Min(top, node.Hitbox.GetGlobalRect().Position.Y);
        }
        if (bars is not { } span || height <= 0)
        {
            _bar.Visible = false;
            return;
        }
        _bar.Visible = true;
        float width = Math.Max(MinWidth, span.Size.X);
        if (!Mathf.IsEqualApprox(width, _lastWidth))
        {
            _bar.SetHpBarContainerSizeWithOffsetsImmediately(new Vector2(width, height));
            _lastWidth = width;
        }
        if (top == float.MaxValue) top = span.Position.Y;
        var center = new Vector2(span.GetCenter().X, top - Gap - height * 0.5f);
        var current = _bar.HpBarContainer.GetGlobalRect().GetCenter();
        _bar.GlobalPosition += center - current;
    }

    private static NHealthBar? NativeBar(Creature creature)
        => NCombatRoom.Instance?.GetCreatureNode(creature) is { } node && GodotObject.IsInstanceValid(node)
            ? node.GetNodeOrNull<NCreatureStateDisplay>("%HealthBar")?.GetNodeOrNull<NHealthBar>("%HealthBar")
            : null;

    private static void IgnoreMouse(Node node)
    {
        if (node is Control control) control.MouseFilter = MouseFilterEnum.Ignore;
        foreach (var child in node.GetChildren()) IgnoreMouse(child);
    }
}
