using Godot;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using BaseLib.Extensions;
using Chronoskimmer.ChronoskimmerCode.Powers;
using Chronoskimmer.ChronoskimmerCode.UI;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;

namespace Chronoskimmer.ChronoskimmerCode.Mechanics;

internal static class RealityEditor
{
    private sealed record Edit(string Label, int Value, Func<int, Task> Change, bool CanDecrease = true,
        bool CanIncrease = true, Control? Anchor = null);

    public static async Task Run(PlayerChoiceContext context, CardModel source)
    {
        var player = source.Owner;
        if (player.PlayerCombatState is not { } state || player.Creature.CombatState is not { } combat) return;
        var edits = new List<Edit>();
        var ui = NCombatRoom.Instance?.Ui;
        AddCreature(player.Creature, "Your");
        var enemies = combat.HittableEnemies.ToArray();
        for (int i = 0; i < enemies.Length; i++) AddCreature(enemies[i], $"Enemy {i + 1}");
        var energy = ui?.EnergyCounterContainer.GetChildren().OfType<NEnergyCounter>().FirstOrDefault()?.GetNodeOrNull<Control>("Label");
        edits.Add(new Edit("Current energy", state.Energy, d => PlayerCmd.SetEnergy(state.Energy + d, player), state.Energy > 0, Anchor: energy));
        edits.Add(new Edit("Energy each turn (adjustment)", player.Creature.GetPowerAmount<RealityEnergyPower>(),
            async d => { await PowerCmd.Apply<RealityEnergyPower>(context, player.Creature, d, player.Creature, source); }));

        bool hasHandCard = PileType.Hand.GetPile(player).Cards.Any(c => c != source);
        foreach (var (type, anchor) in new (PileType Type, Control? Anchor)[]
            { (PileType.Draw, ui?.DrawPile), (PileType.Discard, ui?.DiscardPile), (PileType.Exhaust, ui?.ExhaustPile) })
        {
            var pile = type.GetPile(player);
            edits.Add(new Edit($"{type} pile size", pile.Cards.Count, d => MoveOne(type, d),
                pile.Cards.Count > 0, hasHandCard, anchor?.GetNodeOrNull<Control>("CountContainer/Count")));
        }

        foreach (var card in PileType.Hand.GetPile(player).Cards.Where(c => c != source && !c.EnergyCost.CostsX))
        {
            int cost = card.EnergyCost.GetResolved();
            edits.Add(new Edit($"{card.Title} energy cost", cost, d =>
            {
                card.EnergyCost.SetThisCombat(cost + d);
                return Task.CompletedTask;
            }, cost > 0, Anchor: EnergyLabel(card)));
        }

        var targets = edits.Select(e => new RealitySelection.Target(e.Label, e.Value, e.CanDecrease, e.CanIncrease, e.Anchor)).ToArray();
        int index = await RealitySelection.Choose(context, player, targets);
        if (index >= 0 && index / 2 < edits.Count)
        {
            var edit = edits[index / 2];
            int delta = (index & 1) == 0 ? -1 : 1;
            if (delta < 0 ? edit.CanDecrease : edit.CanIncrease) await edit.Change(delta);
        }

        void AddCreature(Creature creature, string label)
        {
            var node = NCombatRoom.Instance?.GetCreatureNode(creature);
            var display = node?.GetNodeOrNull<NCreatureStateDisplay>("%HealthBar");
            var healthBar = display?.GetNodeOrNull<NHealthBar>("%HealthBar");
            var hp = VisibleAnchor(healthBar?.GetNodeOrNull<Control>("%HpLabel"), node?.Hitbox);
            var block = healthBar?.GetNodeOrNull<Control>("%BlockLabel");
            var icons = display?.GetNodeOrNull<NPowerContainer>("%PowerContainer")?.GetChildren().OfType<NPower>().ToArray() ?? [];
            edits.Add(new Edit($"{label} HP", creature.CurrentHp, d => CreatureCmd.SetCurrentHp(creature, creature.CurrentHp + d),
                creature.CurrentHp > 1, creature.CurrentHp < creature.MaxHp, hp));
            edits.Add(new Edit($"{label} block", creature.Block, d => d > 0
                ? CreatureCmd.GainBlock(creature, 1, ValueProp.Unpowered, null)
                : CreatureCmd.LoseBlock(context, creature, 1, player.Creature), creature.Block > 0, Anchor: block));
            foreach (var power in creature.Powers.Where(p => p.Amount != 0 && p is not DelayedDamagePower))
            {
                var icon = icons.FirstOrDefault(control => control.Model == power);
                var amount = VisibleAnchor(icon?.GetNodeOrNull<Control>("%AmountLabel"), icon ?? hp);
                edits.Add(new Edit($"{label} {power.Title.GetFormattedText()}", power.Amount,
                    d => PowerCmd.ModifyAmount(context, power, d, player.Creature, source), power.Amount > 0, Anchor: amount));
            }
            var attacks = DelayedDamagePower.Entries(creature);
            for (int i = 0; i < attacks.Count; i++)
            {
                var attack = attacks[i];
                edits.Add(new Edit($"{label} delayed hit {i + 1}", attack.DamagePerHit,
                    d => DelayedDamagePower.ChangeDamage(context, creature, attack, d), attack.DamagePerHit > 1, Anchor: CombatReadouts.DelayedNumber(attack, hitCount: false)));
                if (attack.Hits > 1)
                    edits.Add(new Edit($"{label} delayed hit count {i + 1}", attack.Hits,
                        d => DelayedDamagePower.ChangeDamage(context, creature, attack, d, adjustHits: true), Anchor: CombatReadouts.DelayedNumber(attack, hitCount: true)));
            }
        }

        async Task MoveOne(PileType type, int delta)
        {
            var from = delta > 0 ? PileType.Hand : type;
            var selected = (await CombatCardSelection.Choose(context, source, from, filter: card => card != source)).FirstOrDefault();
            if (selected is null) return;
            if (delta < 0) await CardPileCmd.Add(selected, PileType.Hand);
            else if (type == PileType.Exhaust) await CardCmd.Exhaust(context, selected);
            else if (type == PileType.Discard) await CardCmd.Discard(context, selected);
            else await CardPileCmd.Add(selected, PileType.Draw, CardPilePosition.Top);
        }
    }

    private static Control? EnergyLabel(CardModel card)
    {
        var visual = NCard.FindOnTable(card, PileType.Hand);
        return VisibleAnchor(visual?.GetNodeOrNull<Control>("%EnergyLabel"), visual);
    }

    private static Control? VisibleAnchor(Control? control, Control? fallback)
        => control is not null && control.IsVisibleInTree() ? control : fallback;
}
