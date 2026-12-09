using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using MegaCrit.Sts2.Core.Models.Powers;
using BaseLib.Patches.UI;
using Chronoskimmer.ChronoskimmerCode.Powers;
using Chronoskimmer.ChronoskimmerCode.Relics;
using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace Chronoskimmer.ChronoskimmerCode.UI;

internal static class CombatReadouts
{
    public static void Register()
    {
        ExtraCombatUi.RegisterCombatUiElement(DrawPileReadout.Add);
        ExtraCombatUi.RegisterCombatUiElement((ui, player, combat) =>
        {
            if (!combat.Players.Any(p => p.Relics.OfType<DrawPileRelic>().Any())) return;
            var timer = new Godot.Timer { WaitTime = 0.2 };
            ui.AddChild(timer);
            var entries = new Dictionary<Creature, ScrollContainer>();
            timer.Timeout += () =>
            {
                foreach (var enemy in combat.HittableEnemies)
                {
                    var pending = DelayedDamagePower.Entries(enemy);
                    if (!entries.TryGetValue(enemy, out var display))
                    {
                        if (pending.Count == 0 || NCombatRoom.Instance?.GetCreatureNode(enemy) is not { } node) continue;
                        display = new ScrollContainer { Size = new Vector2(180, 145), Position = new Vector2(105, -115),
                            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
                        display.AddChild(new VBoxContainer());
                        node.AddChild(display);
                        entries.Add(enemy, display);
                    }
                    if (!GodotObject.IsInstanceValid(display)) continue;
                    display.Visible = pending.Count > 0;
                    if (pending.Count > 0) RefreshDamage(display, enemy, pending, combat.Players.ToArray());
                }
            };
            timer.Start();
        });
    }

    private static void RefreshDamage(ScrollContainer scroll, Creature target, IReadOnlyList<DelayedAttack> pending, Player[] players)
    {
        var rows = scroll.GetChild<VBoxContainer>(0);
        var forecast = DelayedDamagePower.Predict(target, pending);
        var delayedIcon = GD.Load<Texture2D>("res://Chronoskimmer/images/powers/power.png");
        var blockIcon = new DefendIntent().GetTexture([target], target);
        var attackIcon = new SingleAttackIntent(1).GetTexture([target], target);
        var labels = new List<(Texture2D? Icon, string Text, string Tooltip, Color Color, IReadOnlyList<DelayedMultiplier> Multipliers)>
        {
            (delayedIcon, forecast.Blocked + forecast.Capped == 0
                ? $"{forecast.Total}"
                : $"{forecast.Total}{(forecast.Blocked > 0 ? $" − {forecast.Blocked}" : "")}{(forecast.Capped > 0 ? $" − {forecast.Capped}" : "")} = {forecast.HpLoss}",
                "Delayed damage after Block and Hard to Kill", Colors.White, [])
        };
        if (forecast.Blocked > 0)
            labels.Add((blockIcon, forecast.Blocked.ToString(), "Damage absorbed by Block", Colors.LightBlue, []));
        if (forecast.Capped > 0)
            labels.Add((target.GetPower<HardToKillPower>()?.Icon, forecast.Capped.ToString(), "Damage prevented by Hard to Kill", Colors.LightBlue, []));
        foreach (var hit in pending)
        {
            var owner = hit.Source.Owner;
            var color = owner.Character.MapDrawingColor;
            string prefix = players.Count(p => p.Character.MapDrawingColor == color) > 1
                ? $"P{Array.IndexOf(players, owner) + 1}: " : "";
            labels.Add((attackIcon, $"{prefix}{hit.DamagePerHit}{(hit.Hits > 1 ? $" × {hit.Hits}" : "")}",
                hit.Source.Title, color, hit.Multipliers));
        }

        for (int i = 0; i < labels.Count; i++)
        {
            var data = labels[i];
            var row = i < rows.GetChildCount() ? rows.GetChild<HBoxContainer>(i) : new HBoxContainer();
            if (row.GetParent() is null) rows.AddChild(row);
            var rowText = $"{data.Text}|{data.Tooltip}|{data.Color}|{string.Join(",", data.Multipliers.Select(m => $"{m.Name}:{m.Factor}"))}";
            if (row.HasMeta("chronoskimmer_readout") && row.GetMeta("chronoskimmer_readout").AsString() == rowText) continue;
            row.SetMeta("chronoskimmer_readout", rowText);
            foreach (var child in row.GetChildren())
            {
                row.RemoveChild(child);
                child.QueueFree();
            }
            AddCell(row, data.Icon, data.Text, data.Tooltip, data.Color);
            foreach (var modifier in data.Multipliers)
                AddCell(row, modifier.Icon, $"×{modifier.Factor:0.##}", modifier.Name, Colors.White);
        }
        while (rows.GetChildCount() > labels.Count)
        {
            var last = rows.GetChild(-1);
            rows.RemoveChild(last);
            last.QueueFree();
        }
    }

    private static void AddCell(HBoxContainer row, Texture2D? icon, string text, string tooltip, Color color)
    {
        if (icon is not null)
            row.AddChild(new TextureRect
            {
                Texture = icon, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                CustomMinimumSize = new Vector2(18, 18), TooltipText = tooltip
            });
        row.AddChild(new Label { Text = text, TooltipText = tooltip, MouseFilter = Control.MouseFilterEnum.Stop, Modulate = color });
    }
}
