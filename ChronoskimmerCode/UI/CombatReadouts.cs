using BaseLib.Extensions;
using BaseLib.Patches.UI;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Helpers;
using Chronoskimmer.ChronoskimmerCode.Powers;
using Chronoskimmer.ChronoskimmerCode.Relics;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace Chronoskimmer.ChronoskimmerCode.UI;

internal static class CombatReadouts
{
    public static void Register()
    {
        ExtraCombatUi.RegisterCombatUiElement((ui, player, combat) =>
        {
            if (player.Relics.OfType<DrawPileRelic>().FirstOrDefault() is not { } relic) return null;
            var display = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Pass };
            var content = new VBoxContainer();
            var text = new Label { MouseFilter = Control.MouseFilterEnum.Stop };
            display.AddChild(content);
            content.AddChild(text);
            var singlePlayer = combat.Players.Count == 1;
            var playTop = new Button { Text = "Play top card", Visible = singlePlayer };
            var playBottom = new Button { Text = "Play bottom card", Visible = singlePlayer && relic.RevealsBottom };
            content.AddChild(playTop);
            content.AddChild(playBottom);
            bool busy = false;
            playTop.Pressed += () => TaskHelper.RunSafely(PlayEdge(false));
            playBottom.Pressed += () => TaskHelper.RunSafely(PlayEdge(true));
            ui.AddChild(display);

            var pile = PileType.Draw.GetPile(player);
            var timer = new Godot.Timer { WaitTime = 0.2 };
            display.AddChild(timer);
            timer.Timeout += Refresh;
            timer.Start();
            Refresh();
            return display;

            async Task PlayEdge(bool bottom)
            {
                if (busy || !singlePlayer || relic.IsUsedUp || !CombatManager.Instance.IsInProgress
                    || combat.CurrentSide != player.Creature.Side) return;
                busy = true;
                try
                {
                    var context = new HookPlayerChoiceContext(relic, player.NetId, combat, GameActionType.Combat);
                    await context.AssignTaskAndWaitForPauseOrCompletion(relic.TryPlayEdge(context, bottom));
                    if (context.Task is { } action) await action;
                    relic.InvokeExecutionFinished();
                }
                finally { busy = false; }
            }

            void Refresh()
            {
                var cards = pile.Cards;
                var top = cards.FirstOrDefault();
                var lines = new List<string> { top is null ? "Draw pile is empty" : "Top · " + CardLabel(top) };
                if (top is not null)
                {
                    int middleCount = Math.Max(0, cards.Count - (relic.RevealsBottom ? 2 : 1));
                    int unknown = 0;
                    for (int i = 1; i <= middleCount; i++)
                    {
                        if (relic.Seen.Contains(cards[i]))
                        {
                            if (unknown > 0) lines.Add(new string('▓', Math.Min(unknown, 6)));
                            unknown = 0;
                            lines.Add(CardLabel(cards[i]));
                        }
                        else unknown++;
                    }
                    if (unknown > 0) lines.Add(new string('▓', Math.Min(unknown, 6)));
                    if (relic.RevealsBottom && cards.Count > 1) lines.Add("Bottom · " + CardLabel(cards[^1]));
                }
                text.Text = string.Join("\n", lines);
                text.TooltipText = top?.GetDescriptionForPile(PileType.Draw) ?? "";
                var bottom = cards.LastOrDefault();
                bool blocked = busy || relic.IsUsedUp || !CombatManager.Instance.IsInProgress || combat.CurrentSide != player.Creature.Side;
                playTop.Disabled = blocked || top is null || top.Keywords.Contains(CardKeyword.Unplayable);
                playBottom.Disabled = blocked || bottom is null || bottom.Keywords.Contains(CardKeyword.Unplayable);
                display.Modulate = relic.IsUsedUp ? Colors.Gray : Colors.White;
            }
        }, ExtraCombatUi.CombatUiPositioning.Left);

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

    private static string CardLabel(MegaCrit.Sts2.Core.Models.CardModel card)
        => $"{(card.EnergyCost.CostsX ? "X" : card.EnergyCost.GetResolved().ToString())} · {card.Title}";

    private static void RefreshDamage(ScrollContainer scroll, Creature target, IReadOnlyList<DelayedAttack> pending, Player[] players)
    {
        var rows = scroll.GetChild<VBoxContainer>(0);
        int total = pending.Sum(attack => attack.Total);
        int blocked = Math.Min(total, target.Block);
        var labels = new List<(string Text, string Tooltip, Color Color)>
        {
            (blocked > 0 ? $"Delayed: {total} − {blocked} = {total - blocked}" : $"Delayed: {total}", "", Colors.White)
        };
        if (blocked > 0) labels.Add(($"Block · {blocked}", "", Colors.LightBlue));
        foreach (var hit in pending)
        {
            var owner = hit.Source.Owner;
            var color = owner.Character.MapDrawingColor;
            string prefix = players.Count(p => p.Character.MapDrawingColor == color) > 1
                ? $"P{Array.IndexOf(players, owner) + 1}: " : "";
            labels.Add(($"{prefix}{hit.DamagePerHit}{(hit.Hits > 1 ? $" × {hit.Hits}" : "")}",
                hit.Source.GetDescriptionForPile(PileType.Draw), color));
        }

        for (int i = 0; i < labels.Count; i++)
        {
            var line = i < rows.GetChildCount()
                ? rows.GetChild<Label>(i)
                : new Label { MouseFilter = Control.MouseFilterEnum.Stop };
            if (line.GetParent() is null) rows.AddChild(line);
            line.Text = labels[i].Text;
            line.TooltipText = labels[i].Tooltip;
            line.Modulate = labels[i].Color;
        }
        while (rows.GetChildCount() > labels.Count)
        {
            var last = rows.GetChild(-1);
            rows.RemoveChild(last);
            last.QueueFree();
        }
    }
}
