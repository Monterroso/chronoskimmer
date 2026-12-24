using BaseLib.Patches.UI;
using System.Runtime.CompilerServices;
using Chronoskimmer.ChronoskimmerCode.Powers;
using Chronoskimmer.ChronoskimmerCode.Character;
using Chronoskimmer.ChronoskimmerCode.Relics;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Platform;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.Capstones;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;

namespace Chronoskimmer.ChronoskimmerCode.UI;

internal static class CombatReadouts
{
    private static readonly Color DamageColor = new("00ffc6");
    private static readonly Color AreaColor = new("ff8000");
    private static readonly Func<NTargetManager, Node?> GetHoveredTarget =
        AccessTools.MethodDelegate<Func<NTargetManager, Node?>>(AccessTools.PropertyGetter(typeof(NTargetManager), "HoveredNode"));

    private sealed record EnemyDisplay(VBoxContainer Panel, Label Total, Control Details, TextureRect Clip,
        Gradient Mask, VBoxContainer Rows, Label Borrowed, Dictionary<DelayedAttack, HBoxContainer> Attacks)
    {
        public double Phase { get; set; }
        public float Scroll { get; set; }
    }

    private const float ScrollStep = 40;
    private const float FadeHeight = 28;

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
            var layer = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
            AddAtHandOrder(ui, layer);
            var numbersTheme = new Theme();
            layer.Theme = numbersTheme;
            // Like an enemy's queue, the area queue shows its sum above one calculation per entry.
            // Each enemy's queue continues from the area value with the modifiers that only apply to it.
            var area = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Stop, Visible = false };
            var areaIcon = LoadIcon("delayed-area");
            var attackIcon = LoadIcon("delayed-attack");
            var areaAttackIcon = LoadIcon("delayed-attack-area");
            var effectIcon = LoadIcon("delayed-effect");
            var areaSummary = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            AddIcon(areaSummary, areaIcon);
            areaSummary.AddChild(LabelOf("Area ·", AreaColor));
            var areaTotal = LabelOf("", AreaColor);
            areaSummary.AddChild(areaTotal);
            area.AddChild(areaSummary);
            area.AddChild(new HSeparator { MouseFilter = Control.MouseFilterEnum.Ignore });
            var areaItems = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            area.AddChild(areaItems);
            layer.AddChild(area);
            var sharedHp = new ProgressBar { Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore,
                ShowPercentage = false, Size = new Vector2(255, 24) };
            var sharedHpText = LabelOf("", Colors.White);
            sharedHpText.HorizontalAlignment = HorizontalAlignment.Center;
            sharedHp.AddChild(sharedHpText);
            sharedHpText.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            layer.AddChild(sharedHp);
            area.MouseEntered += () =>
            {
                var tips = DelayedDamagePower.AreaEntries(combat).Select(EntryTip).ToArray();
                if (tips.Length > 0) NHoverTipSet.CreateAndShow(area, tips, HoverTipAlignment.Right);
            };
            area.MouseExited += () => NHoverTipSet.Remove(area);
            double areaPhase = 0;
            var players = combat.Players.ToArray();
            var names = players.Length > 1
                ? Abbreviations(players.Select(p => PlatformUtil.GetPlayerName(RunManager.Instance.NetService.Platform, p.NetId)).ToArray())
                : [];
            var attribution = players.Take(names.Length).Zip(names).ToDictionary(pair => pair.First, pair => pair.Second);
            bool hasIntentFont = false;
            var displays = new Dictionary<Creature, EnemyDisplay>();
            var timer = new Godot.Timer { WaitTime = 0.05 };
            layer.AddChild(timer);
            int tick = 0;
            var delayedIcon = LoadIcon("delayed-generic");

            timer.Timeout += () =>
            {
                if (!CanShow())
                {
                    if (layer.Visible && area.Visible) NHoverTipSet.Remove(area);
                    layer.Hide();
                    return;
                }
                layer.Show();
                var health = QuantumEntanglementPower.Status(combat);
                sharedHp.Visible = health.HasValue;
                if (health is { } pool)
                {
                    sharedHp.Position = new Vector2((layer.GetViewportRect().Size.X - sharedHp.Size.X) / 2, 80);
                    sharedHp.MaxValue = pool.Maximum;
                    sharedHp.Value = pool.Current;
                    sharedHpText.Text = $"{pool.Current} / {pool.Maximum}";
                }
                var targets = combat.HittableEnemies.Concat(combat.Players.Select(p => p.Creature)).Distinct().ToArray();
                foreach (var dead in displays.Keys.Where(c => !c.IsAlive || !targets.Contains(c)).ToArray())
                {
                    displays[dead].Panel.QueueFree();
                    displays.Remove(dead);
                }

                var targetManager = NRun.Instance?.GlobalUi.TargetManager;
                bool targeting = targetManager?.IsInSelection == true;
                var hovered = targeting ? GetHoveredTarget(targetManager!) : null;
                var mouse = layer.GetGlobalMousePosition();
                SetHover(area, targeting);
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
                    var pending = DelayedDamagePower.Entries(target);
                    int borrowed = target.GetPower<ChronoskimmerBorrowedTimePower>()?.PendingDamage ?? 0;
                    if (!displays.TryGetValue(target, out var view))
                    {
                        if (pending.Count == 0 && borrowed == 0) continue;
                        var panel = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Stop };
                        var summary = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
                        AddIcon(summary, delayedIcon);
                        var total = LabelOf("", DamageColor);
                        summary.AddChild(total);
                        panel.AddChild(summary);
                        var details = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
                        details.AddChild(new HSeparator());
                        // The clip's alpha masks the queued rows, so they fade out under the sum as they scroll.
                        var mask = new Gradient();
                        var clip = new TextureRect
                        {
                            Texture = new GradientTexture2D
                            {
                                Gradient = mask, Width = 4, Height = 256,
                                FillFrom = Vector2.Zero, FillTo = new Vector2(0, 1)
                            },
                            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                            StretchMode = TextureRect.StretchModeEnum.Scale,
                            ClipChildren = CanvasItem.ClipChildrenMode.Only,
                            MouseFilter = Control.MouseFilterEnum.Ignore
                        };
                        var rows = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
                        clip.AddChild(rows);
                        details.AddChild(clip);
                        panel.AddChild(details);
                        layer.AddChild(panel);
                        var borrowedRow = LabelOf("", DamageColor);
                        panel.AddChild(borrowedRow);
                        view = new(panel, total, details, clip, mask, rows, borrowedRow, new(ReferenceEqualityComparer.Instance));
                        displays[target] = view;
                        // The wheel scrolls the queue anywhere inside the preview, not only over a row.
                        var scrolled = view;
                        panel.GuiInput += input => ScrollRows(scrolled, panel, input);
                    }

                    view.Panel.Modulate = node == hovered ? new Color(1, 1, 1, 0.3f) : Colors.White;
                    SetPassive(view.Panel, targeting);
                    Vector2 anchor = new(bounds.End.X + 6, bounds.Position.Y + 12);
                    view.Phase = FloatReadout(view.Panel, anchor, mouse, view.Phase, targeting);
                    if (tick % 3 == 0 || view.Attacks.Count != pending.Count)
                        Refresh(layer, target, view, pending, borrowed, attribution, attackIcon, areaAttackIcon, effectIcon, areaIcon);
                    foreach (var row in view.Attacks.Values) SetHover(row, targeting);
                    LayoutRows(view);
                }

                var areaEntries = DelayedDamagePower.AreaEntries(combat);
                if (area.Visible && areaEntries.Count == 0) NHoverTipSet.Remove(area);
                area.Visible = areaEntries.Count > 0;
                if (area.Visible)
                {
                    string key = string.Join("|", areaEntries.Select(entry =>
                        $"{RuntimeHelpers.GetHashCode(entry)}:{DelayedDamagePower.IsDeferred(entry)}"));
                    if (!areaItems.HasMeta("chronoskimmer_area") || areaItems.GetMeta("chronoskimmer_area").AsString() != key)
                    {
                        areaItems.SetMeta("chronoskimmer_area", key);
                        foreach (var child in areaItems.GetChildren())
                        {
                            areaItems.RemoveChild(child);
                            child.QueueFree();
                        }
                        foreach (var entry in areaEntries)
                        {
                            var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
                            AddIcon(row, entry.IsAttack ? areaAttackIcon : areaIcon);
                            AddAreaCalculation(row, entry, attribution);
                            areaItems.AddChild(row);
                        }
                        areaTotal.Text = areaEntries.Where(entry => !DelayedDamagePower.IsDeferred(entry))
                            .Sum(entry => entry.Total).ToString();
                        // Containers never shrink on their own, so a removed row would keep the old width.
                        area.Size = Vector2.Zero;
                    }
                    areaPhase = FloatReadout(area, AreaAnchor(ui.GetViewportRect().Size),
                        mouse, areaPhase, targeting);
                }
                tick++;
            };
            timer.Start();
        });
    }

    private static void AddAreaCalculation(HBoxContainer parent, DelayedAttack entry, IReadOnlyDictionary<Player, string> attribution)
    {
        bool deferred = DelayedDamagePower.IsDeferred(entry);
        var color = deferred ? Colors.Gray : AreaColor;
        if (attribution.TryGetValue(entry.Owner, out var name))
            parent.AddChild(LabelOf(name, deferred ? Colors.Gray : entry.Owner.Character.MapDrawingColor));
        parent.AddChild(LabelOf(entry.BaseDamage.ToString(), color));
        if (entry.Hits > 1) parent.AddChild(LabelOf($"×{entry.Hits}", color));
        foreach (var modifier in entry.Modifiers) AddMultiplier(parent, modifier);
    }

    // Keeps the sum in place and scrolls only the queued rows when the queue would leave the screen.
    private static void LayoutRows(EnemyDisplay view)
    {
        if (!view.Panel.Visible || !view.Details.Visible) return;
        var content = view.Rows.GetCombinedMinimumSize();
        float viewportHeight = view.Panel.GetViewportRect().Size.Y;
        float scale = Math.Max(0.01f, view.Panel.Scale.Y);
        float top = view.Clip.GlobalPosition.Y;
        float available = Math.Max(ScrollStep * 1.5f, (viewportHeight - 12 - top) / scale);
        float height = Math.Min(content.Y, available);
        float maxScroll = Math.Max(0, content.Y - height);
        view.Scroll = Math.Clamp(view.Scroll, 0, maxScroll);
        view.Clip.CustomMinimumSize = new Vector2(content.X, height);
        view.Rows.Position = new Vector2(0, -view.Scroll);
        view.Rows.Size = content;
        // Containers grow but never shrink, so hidden multipliers left the sum's line too long.
        var fitted = view.Panel.GetCombinedMinimumSize();
        if (view.Panel.Size != fitted) view.Panel.Size = fitted;

        float fade = height > 0 ? Math.Min(0.45f, FadeHeight / height) : 0;
        var faded = new Color(1, 1, 1, 0);
        view.Mask.Offsets = [0, fade, 1 - fade, 1];
        view.Mask.Colors = [view.Scroll > 0.5f ? faded : Colors.White, Colors.White, Colors.White,
            view.Scroll < maxScroll - 0.5f ? faded : Colors.White];

        // Rows more than a screen height outside the viewport keep their size but skip drawing.
        foreach (var row in view.Attacks.Values)
        {
            float y = top + (row.Position.Y - view.Scroll) * scale;
            bool culled = y + row.Size.Y * scale < -viewportHeight || y > 2 * viewportHeight;
            bool wasCulled = row.HasMeta("chronoskimmer_culled");
            if (culled == wasCulled) continue;
            if (culled)
            {
                row.CustomMinimumSize = row.Size;
                row.SetMeta("chronoskimmer_culled", true);
            }
            else
            {
                row.CustomMinimumSize = Vector2.Zero;
                row.RemoveMeta("chronoskimmer_culled");
            }
            foreach (var child in row.GetChildren().OfType<CanvasItem>()) child.Visible = !culled;
        }
    }

    private static void ScrollRows(EnemyDisplay view, Control source, InputEvent input)
    {
        if (input is not InputEventMouseButton { Pressed: true } button
            || button.ButtonIndex is not (MouseButton.WheelUp or MouseButton.WheelDown)) return;
        view.Scroll += button.ButtonIndex == MouseButton.WheelDown ? ScrollStep : -ScrollStep;
        LayoutRows(view);
        source.AcceptEvent();
    }

    // The panel only takes the mouse wheel. Clicks and hover still reach the combat scene.
    private static void SetPassive(Control panel, bool targeting)
    {
        var filter = targeting ? Control.MouseFilterEnum.Ignore : Control.MouseFilterEnum.Stop;
        if (panel.MouseFilter != filter) panel.MouseFilter = filter;
    }

    internal static void AddAtHandOrder(NCombatUi ui, Control layer)
    {
        var hand = ui.Hand;
        var parent = hand.GetParent();
        parent.AddChild(layer);
        parent.MoveChild(layer, hand.GetIndex());
        layer.ZIndex = hand.ZIndex;
    }

    internal static bool CanShow() => CombatManager.Instance.IsInProgress
        && NCapstoneContainer.Instance?.CurrentCapstoneScreen is null
        && NMapScreen.Instance?.IsOpen != true
        && NOverlayStack.Instance?.Peek() is null or RealityOverlay;

    internal static Vector2 AreaAnchor(Vector2 viewportSize)
    {
        var inventory = NRun.Instance?.GlobalUi.RelicInventory;
        var bar = inventory?.GetGlobalRect() ?? default;
        float bottom = inventory?.RelicNodes.Where(relic => relic.IsVisibleInTree())
            .Select(relic => relic.GetGlobalRect().End.Y).DefaultIfEmpty(bar.Position.Y + 48).Max() ?? 64;
        return new Vector2(viewportSize.X * 0.57f, bottom + 14);
    }

    private static void SetHover(Control control, bool targeting)
    {
        var filter = targeting ? Control.MouseFilterEnum.Ignore : Control.MouseFilterEnum.Stop;
        if (control.MouseFilter == filter) return;
        if (targeting) NHoverTipSet.Remove(control);
        control.MouseFilter = filter;
    }

    private static double FloatReadout(Control readout, Vector2 anchor, Vector2 pointer, double phase, bool targeting)
    {
        bool near = !targeting && readout.GetGlobalRect().Grow(26).HasPoint(pointer);
        phase += near ? 0.045 : 0.13;
        var viewport = readout.GetViewportRect().Size;
        var size = readout.Size.Max(readout.GetCombinedMinimumSize()) * 1.12f;
        if (anchor.X + size.X > viewport.X - 8) anchor.X = Math.Max(8, viewport.X - size.X - 8);
        readout.GlobalPosition = anchor + new Vector2(0, 4 * (float)Math.Sin(phase + anchor.X / 160));
        readout.Scale = targeting ? Vector2.One : readout.Scale.Lerp(Vector2.One * (near ? 1.12f : 1f), 0.24f);
        return phase;
    }

    private static Texture2D LoadIcon(string name) =>
        GD.Load<Texture2D>($"res://Chronoskimmer/images/combat/{name}.png");

    private static IHoverTip EntryTip(DelayedAttack attack)
        => attack.Source is { } card ? HoverTipFactory.FromCard(card)
            : attack.Potion is { } potion ? HoverTipFactory.FromPotion(potion)
            : new HoverTip(new LocString("powers", "CHRONOSKIMMER-DELAYED_DAMAGE_POWER.title"),
                new LocString("powers", "CHRONOSKIMMER-DELAYED_DAMAGE_POWER.description"));

    private static void Refresh(Control layer, Creature target, EnemyDisplay view, IReadOnlyList<DelayedAttack> pending, int borrowed, IReadOnlyDictionary<Player, string> attribution,
        Texture2D attackIcon, Texture2D areaAttackIcon, Texture2D effectIcon, Texture2D areaIcon)
    {
        var projection = DelayedDamagePower.Project(target, pending);
        var due = pending.Where(entry => !DelayedDamagePower.IsDeferred(entry)).ToArray();
        var forecast = due.Length == pending.Count ? projection.Total : DelayedDamagePower.Project(target, due).Total;
        // A player only needs the sum of the Delayed damage they will take.
        bool sumOnly = target.IsPlayer;
        view.Details.Visible = !sumOnly;
        view.Borrowed.Visible = borrowed > 0 && !sumOnly;
        view.Borrowed.Text = $"♨  {borrowed} Borrowed Time";
        view.Total.Text = sumOnly || borrowed > 0 ? (forecast.HpLoss + borrowed).ToString() : forecast.Blocked + forecast.Capped > 0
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
                row.GuiInput += input => ScrollRows(view, row, input);
                row.MouseExited += () => NHoverTipSet.Remove(row);
            }
            bool deferred = DelayedDamagePower.IsDeferred(entry);
            bool culled = row.HasMeta("chronoskimmer_culled");
            string key = culled + deferred.ToString() + string.Join("|", item.Hits.Select(h => $"{h.Damage}:{h.DamageBeforeMultipliers}:{string.Join(",", h.Modifiers.Select(ModifierKey))}"));
            if (row.HasMeta("chronoskimmer_queue") && row.GetMeta("chronoskimmer_queue").AsString() == key) continue;
            row.SetMeta("chronoskimmer_queue", key);
            foreach (var child in row.GetChildren())
            {
                row.RemoveChild(child);
                child.QueueFree();
            }
            AddIcon(row, entry.IsArea ? (entry.IsAttack ? areaAttackIcon : areaIcon)
                : (entry.IsAttack ? attackIcon : effectIcon));

            var groups = new List<List<DelayedDamagePower.ProjectedHit>>();
            foreach (var hit in item.Hits)
            {
                if (groups.LastOrDefault() is { } last && last[0].Damage == hit.Damage
                    && last[0].DamageBeforeMultipliers == hit.DamageBeforeMultipliers
                    && last[0].Modifiers.Select(ModifierKey).SequenceEqual(hit.Modifiers.Select(ModifierKey)))
                    last.Add(hit);
                else groups.Add([hit]);
            }
            var color = entry.Owner.Character.MapDrawingColor;
            if (attribution.TryGetValue(entry.Owner, out var name)) row.AddChild(LabelOf(name, color));
            var shared = groups.Count > 1 && groups[0][0].Modifiers.Count > 0
                ? groups[0][0].Modifiers.Where(m => groups.All(g => g[0].Modifiers.Any(x => ModifierKey(x) == ModifierKey(m)))).ToArray()
                : [];
            if (groups.Count > 1) row.AddChild(LabelOf("(", color));
            for (int i = 0; i < groups.Count; i++)
            {
                var group = groups[i];
                if (i > 0) row.AddChild(LabelOf("+", color));
                var damageNumber = LabelOf(group[0].DamageBeforeMultipliers.ToString(), entry.IsArea ? AreaColor : DamageColor);
                damageNumber.SetMeta("shape_reality_damage", true);
                row.AddChild(damageNumber);
                if (group.Count > 1)
                {
                    var hitNumber = LabelOf($"×{group.Count}", entry.IsArea ? AreaColor : DamageColor);
                    hitNumber.SetMeta("shape_reality_count", true);
                    row.AddChild(hitNumber);
                }
                foreach (var m in group[0].Modifiers.Where(m => !shared.Any(x => ModifierKey(x) == ModifierKey(m))))
                    AddMultiplier(row, m);
            }
            if (groups.Count > 1) row.AddChild(LabelOf(")", color));
            foreach (var m in shared) AddMultiplier(row, m);
            if (deferred)
                foreach (var label in row.GetChildren().OfType<Label>())
                    label.AddThemeColorOverride("font_color", Colors.Gray);
            if (culled)
                foreach (var child in row.GetChildren().OfType<CanvasItem>()) child.Visible = false;
        }
        view.Panel.Visible = pending.Count > 0 || borrowed > 0;
    }

    internal static string[] Abbreviations(string[] names)
    {
        var letters = names.Select(name => string.Concat(name.Where(char.IsLetter))).ToArray();
        var labels = new string[names.Length];
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < letters.Length; i++)
        {
            string name = letters[i];
            for (int n = 1; n <= Math.Min(name.Length, 4); n++)
            {
                string prefix = name[..n];
                if (letters.Where((_, index) => index != i).Any(other =>
                    other.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))) continue;
                labels[i] = prefix;
                used.Add(prefix);
                break;
            }
        }
        for (int i = 0; i < labels.Length; i++)
        {
            if (labels[i] is not null) continue;
            string name = letters[i].Length > 0 ? letters[i] : names[i];
            string prefix = name.Length > 0 ? name[..Math.Min(name.Length, 4)] : "?";
            if (!used.Add(prefix))
            {
                int suffix = i + 1;
                prefix = prefix[..Math.Min(3, prefix.Length)];
                while (!used.Add($"{prefix}{suffix}")) suffix++;
                prefix += suffix;
            }
            labels[i] = prefix;
        }
        return labels;
    }

    [HarmonyPatch(typeof(NHandCardHolder), nameof(NHandCardHolder.BeginDrag))]
    private static class RaiseDraggedCard
    {
        private static void Postfix(NHandCardHolder __instance) => __instance.ZIndex = 60;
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

    private static readonly Vector2 SourceIconSize = new(32, 32);

    private static void AddIcon(HBoxContainer row, Texture2D? icon)
    {
        if (icon is null) return;
        row.AddChild(new TextureRect
        {
            Texture = icon, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            CustomMinimumSize = SourceIconSize, MouseFilter = Control.MouseFilterEnum.Ignore
        });
    }
}
