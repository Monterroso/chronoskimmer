using BaseLib.Patches.UI;
using System.Runtime.CompilerServices;
using Chronoskimmer.ChronoskimmerCode.Powers;
using Chronoskimmer.ChronoskimmerCode.Character;
using Chronoskimmer.ChronoskimmerCode.Relics;
using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace Chronoskimmer.ChronoskimmerCode.UI;

internal static class CombatReadouts
{
    private sealed record EnemyDisplay(VBoxContainer Panel, Label Total, VBoxContainer Rows, Label Borrowed,
        Dictionary<DelayedAttack, HBoxContainer> Attacks)
    {
        public double Phase { get; set; }
    }

    private static readonly ConditionalWeakTable<DelayedAttack, HBoxContainer> AttackRows = new();

    internal static Control? DelayedNumber(DelayedAttack attack, bool hitCount)
        => AttackRows.TryGetValue(attack, out var row) && GodotObject.IsInstanceValid(row)
            ? row.GetChildren().OfType<Control>().FirstOrDefault(child =>
                child.HasMeta(hitCount ? "shape_reality_count" : "shape_reality_damage")) : null;

    public static void Register()
    {
        ExtraCombatUi.RegisterCombatUiElement(DrawPileReadout.Add);
        ExtraCombatUi.RegisterCombatUiElement((ui, player, combat) =>
        {
            if (!combat.Players.Any(p => p.Character is ChronoskimmerCharacter || p.Relics.OfType<DrawPileRelic>().Any())) return;
            var layer = new Control { MouseFilter = Control.MouseFilterEnum.Ignore, ZIndex = 50 };
            ui.AddChild(layer);
            var numbersTheme = new Theme();
            layer.Theme = numbersTheme;
            var area = LabelOf("", Colors.Orange);
            area.MouseFilter = Control.MouseFilterEnum.Stop;
            layer.AddChild(area);
            area.MouseEntered += () =>
            {
                var tips = DelayedDamagePower.AreaEntries(combat).Select(EntryTip).ToArray();
                if (tips.Length > 0) NHoverTipSet.CreateAndShow(area, tips, HoverTipAlignment.Right);
            };
            area.MouseExited += () => NHoverTipSet.Remove(area);
            double areaPhase = 0;
            bool hasIntentFont = false;
            var displays = new Dictionary<Creature, EnemyDisplay>();
            var timer = new Godot.Timer { WaitTime = 0.05 };
            layer.AddChild(timer);
            int tick = 0;
            var delayedIcon = GD.Load<Texture2D>("res://Chronoskimmer/images/powers/power.png");

            timer.Timeout += () =>
            {
                var targets = combat.HittableEnemies.Concat(combat.Players.Select(p => p.Creature)).Distinct().ToArray();
                foreach (var dead in displays.Keys.Where(c => !c.IsAlive || !targets.Contains(c)).ToArray())
                {
                    displays[dead].Panel.QueueFree();
                    displays.Remove(dead);
                }

                float lowest = 0;
                foreach (var target in targets)
                {
                    if (NCombatRoom.Instance?.GetCreatureNode(target) is not { } node) continue;
                    if (!hasIntentFont && target.IsEnemy
                        && node.IntentContainer.GetChildren().OfType<NIntent>().FirstOrDefault()
                            ?.GetNodeOrNull<RichTextLabel>("%Value") is { } intentValue)
                    {
                        numbersTheme.SetFont("font", "Label", intentValue.GetThemeFont("normal_font"));
                        numbersTheme.SetFontSize("font_size", "Label", intentValue.GetThemeFontSize("normal_font_size"));
                        hasIntentFont = true;
                    }
                    var bounds = node.Hitbox.GetGlobalRect();
                    if (target.IsEnemy) lowest = Math.Max(lowest, bounds.End.Y);
                    var pending = DelayedDamagePower.Entries(target);
                    int borrowed = target.GetPower<ChronoskimmerBorrowedTimePower>()?.PendingDamage ?? 0;
                    if (!displays.TryGetValue(target, out var view))
                    {
                        if (pending.Count == 0 && borrowed == 0) continue;
                        var panel = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
                        var summary = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
                        AddIcon(summary, delayedIcon);
                        var total = LabelOf("", Colors.White);
                        summary.AddChild(total);
                        panel.AddChild(summary);
                        panel.AddChild(new HSeparator());
                        var rows = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
                        panel.AddChild(rows);
                        layer.AddChild(panel);
                        var borrowedRow = LabelOf("", Colors.MediumPurple);
                        panel.AddChild(borrowedRow);
                        view = new(panel, total, rows, borrowedRow, new(ReferenceEqualityComparer.Instance));
                        displays[target] = view;
                    }

                    Vector2 anchor = new(bounds.End.X + 6, bounds.Position.Y + 12);
                    view.Phase = FloatReadout(view.Panel, anchor, layer.GetGlobalMousePosition(), view.Phase);
                    if (tick % 3 == 0 || view.Attacks.Count != pending.Count)
                        Refresh(layer, target, view, pending, borrowed);
                }

                var areaEntries = DelayedDamagePower.AreaEntries(combat);
                if (area.Visible && areaEntries.Count == 0) NHoverTipSet.Remove(area);
                area.Visible = areaEntries.Count > 0;
                if (area.Visible)
                {
                    area.Text = $"✹  Area · {string.Join(" + ", areaEntries.Select(entry => entry.Hits == 1
                        ? $"{entry.DamagePerHit}" : $"{entry.DamagePerHit}×{entry.Hits}"))}";
                    areaPhase = FloatReadout(area, new Vector2(ui.GetViewportRect().Size.X * 0.57f, lowest + 60),
                        layer.GetGlobalMousePosition(), areaPhase);
                }
                tick++;
            };
            timer.Start();
        });
    }

    private static double FloatReadout(Control readout, Vector2 anchor, Vector2 pointer, double phase)
    {
        bool near = readout.GetGlobalRect().Grow(26).HasPoint(pointer);
        phase += near ? 0.045 : 0.13;
        readout.GlobalPosition = anchor + new Vector2(0, 4 * (float)Math.Sin(phase + anchor.X / 160));
        readout.Scale = readout.Scale.Lerp(Vector2.One * (near ? 1.12f : 1f), 0.24f);
        return phase;
    }

    private static IHoverTip EntryTip(DelayedAttack attack)
        => attack.Source is { } card ? HoverTipFactory.FromCard(card) : HoverTipFactory.FromPotion(attack.Potion!);

    private static void Refresh(Control layer, Creature target, EnemyDisplay view, IReadOnlyList<DelayedAttack> pending, int borrowed)
    {
        var projection = DelayedDamagePower.Project(target, pending);
        var forecast = projection.Total;
        view.Borrowed.Visible = borrowed > 0;
        view.Borrowed.Text = $"♨  {borrowed} Borrowed Time";
        view.Total.Text = borrowed > 0 ? (forecast.HpLoss + borrowed).ToString() : forecast.Blocked + forecast.Capped > 0
            ? $"{forecast.Total}{(forecast.Blocked > 0 ? $" − {forecast.Blocked} Block" : "")}{(forecast.Capped > 0 ? $" − {forecast.Capped} cap" : "")} = {forecast.HpLoss}"
            : forecast.Total.ToString();

        foreach (var previous in view.Attacks.Keys.Where(key => !pending.Any(entry => ReferenceEquals(key, entry))).ToArray())
        {
            var row = view.Attacks[previous];
            view.Attacks.Remove(previous);
            NHoverTipSet.Remove(row);
            Vector2 position = row.GlobalPosition;
            view.Rows.RemoveChild(row);
            layer.AddChild(row);
            row.GlobalPosition = position;
            row.MouseFilter = Control.MouseFilterEnum.Ignore;
            var tween = row.CreateTween().SetParallel();
            tween.TweenProperty(row, "global_position", position + new Vector2(80, -18), 0.34);
            tween.TweenProperty(row, "modulate:a", 0, 0.34);
            tween.Chain().TweenCallback(Callable.From(row.QueueFree));
        }

        var attackIcon = pending.Any(x => x.IsAttack) ? new SingleAttackIntent(1).GetTexture([target], target) : null;
        foreach (var item in projection.Entries)
        {
            var entry = item.Attack;
            if (!view.Attacks.TryGetValue(entry, out var row))
            {
                row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Stop };
                view.Rows.AddChild(row);
                view.Attacks.Add(entry, row);
                AttackRows.AddOrUpdate(entry, row);
                row.MouseEntered += () => NHoverTipSet.CreateAndShow(row, EntryTip(entry), HoverTipAlignment.Right);
                row.MouseExited += () => NHoverTipSet.Remove(row);
            }
            string key = string.Join("|", item.Hits.Select(h => $"{h.Damage}:{string.Join(",", h.Modifiers.Select(ModifierKey))}"));
            if (row.HasMeta("chronoskimmer_queue") && row.GetMeta("chronoskimmer_queue").AsString() == key) continue;
            row.SetMeta("chronoskimmer_queue", key);
            foreach (var child in row.GetChildren())
            {
                row.RemoveChild(child);
                child.QueueFree();
            }
            if (entry.IsArea) row.AddChild(LabelOf("✹", Colors.Orange));
            else if (entry.IsAttack) AddIcon(row, attackIcon);
            else row.AddChild(LabelOf("♨", Colors.Orange));

            var groups = new List<List<DelayedDamagePower.ProjectedHit>>();
            foreach (var hit in item.Hits)
            {
                if (groups.LastOrDefault() is { } last && last[0].Damage == hit.Damage
                    && last[0].Modifiers.Select(ModifierKey).SequenceEqual(hit.Modifiers.Select(ModifierKey)))
                    last.Add(hit);
                else groups.Add([hit]);
            }
            var color = entry.Owner.Character.MapDrawingColor;
            var shared = groups.Count > 1 && groups[0][0].Modifiers.Count > 0
                ? groups[0][0].Modifiers.Where(m => groups.All(g => g[0].Modifiers.Any(x => ModifierKey(x) == ModifierKey(m)))).ToArray()
                : [];
            if (groups.Count > 1) row.AddChild(LabelOf("(", color));
            for (int i = 0; i < groups.Count; i++)
            {
                var group = groups[i];
                if (i > 0) row.AddChild(LabelOf("+", color));
                var damageNumber = LabelOf(entry.DamagePerHit.ToString(), color);
                damageNumber.SetMeta("shape_reality_damage", true);
                row.AddChild(damageNumber);
                if (group.Count > 1)
                {
                    var hitNumber = LabelOf($"×{group.Count}", color);
                    hitNumber.SetMeta("shape_reality_count", true);
                    row.AddChild(hitNumber);
                }
                foreach (var m in group[0].Modifiers.Where(m => !shared.Any(x => ModifierKey(x) == ModifierKey(m))))
                    AddMultiplier(row, m);
            }
            if (groups.Count > 1) row.AddChild(LabelOf(")", color));
            foreach (var m in shared) AddMultiplier(row, m);
        }
        view.Panel.Visible = pending.Count > 0 || borrowed > 0;
    }

    private static string ModifierKey(DelayedMultiplier m) => $"{m.Name}:{m.Factor}:{m.Additive}";

    private static void AddMultiplier(HBoxContainer row, DelayedMultiplier m)
    {
        var amount = LabelOf(m.Additive != 0 ? $"{m.Additive:+0;−0}" : $"×{m.Factor:0.##}", Colors.White);
        amount.TooltipText = m.Name;
        row.AddChild(amount);
        AddIcon(row, m.Icon);
    }

    private static Label LabelOf(string text, Color color)
    {
        var label = new Label { Text = text, MouseFilter = Control.MouseFilterEnum.Ignore };
        label.AddThemeColorOverride("font_color", color);
        label.AddThemeColorOverride("font_outline_color", Colors.Black);
        label.AddThemeConstantOverride("outline_size", 5);
        return label;
    }

    private static void AddIcon(HBoxContainer row, Texture2D? icon)
    {
        if (icon is null) return;
        row.AddChild(new TextureRect
        {
            Texture = icon, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            CustomMinimumSize = new Vector2(18, 18), MouseFilter = Control.MouseFilterEnum.Ignore
        });
    }
}
