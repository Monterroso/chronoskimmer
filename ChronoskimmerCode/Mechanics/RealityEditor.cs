using Godot;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using BaseLib.Extensions;
using Chronoskimmer.ChronoskimmerCode.Powers;
using Chronoskimmer.ChronoskimmerCode.UI;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization;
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
        edits.Add(new Edit("Current energy", state.Energy, d => PlayerCmd.SetEnergy(state.Energy + d, player), state.Energy > 0, Anchor: ui?.EnergyCounterContainer));
        edits.Add(new Edit("Energy each turn (adjustment)", player.Creature.GetPowerAmount<RealityEnergyPower>(),
            async d => { await PowerCmd.Apply<RealityEnergyPower>(context, player.Creature, d, player.Creature, source); }, Anchor: ui?.EnergyCounterContainer));

        foreach (var pileType in new[] { PileType.Draw, PileType.Discard, PileType.Exhaust })
        {
            var pile = pileType.GetPile(player);
            bool hasHandCard = PileType.Hand.GetPile(player).Cards.Any(c => c != source);
            edits.Add(new Edit($"{pileType} pile size", pile.Cards.Count, d => MoveOne(pileType, d), pile.Cards.Count > 0, hasHandCard, pileType == PileType.Draw ? ui?.DrawPile : ui?.DiscardPile));
        }

        foreach (var card in PileType.Hand.GetPile(player).Cards.Where(c => c != source && !c.EnergyCost.CostsX))
        {
            int cost = card.EnergyCost.GetResolved();
            edits.Add(new Edit($"{card.Title} energy cost", cost, d =>
            {
                card.EnergyCost.SetThisCombat(cost + d);
                return Task.CompletedTask;
            }, cost > 0, Anchor: NCard.FindOnTable(card, PileType.Hand)));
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
            var anchor = NCombatRoom.Instance?.GetCreatureNode(creature)?.Hitbox;
            edits.Add(new Edit($"{label} HP", creature.CurrentHp, d => CreatureCmd.SetCurrentHp(creature, creature.CurrentHp + d),
                creature.CurrentHp > 1, creature.CurrentHp < creature.MaxHp, anchor));
            edits.Add(new Edit($"{label} block", creature.Block, d => d > 0
                ? CreatureCmd.GainBlock(creature, 1, ValueProp.Unpowered, null)
                : CreatureCmd.LoseBlock(context, creature, 1, player.Creature), creature.Block > 0, Anchor: anchor));
            foreach (var power in creature.Powers.Where(p => p.Amount != 0 && p is not DelayedDamagePower))
                edits.Add(new Edit($"{label} {power.Title.GetFormattedText()}", power.Amount,
                    d => PowerCmd.ModifyAmount(context, power, d, player.Creature, source), power.Amount > 0, Anchor: anchor));
            var attacks = DelayedDamagePower.Entries(creature);
            for (int i = 0; i < attacks.Count; i++)
            {
                var attack = attacks[i];
                edits.Add(new Edit($"{label} delayed hit {i + 1}", attack.DamagePerHit,
                    d => DelayedDamagePower.ChangeDamage(context, creature, attack, d), attack.DamagePerHit > 1, Anchor: anchor));
                if (attack.Hits > 1)
                    edits.Add(new Edit($"{label} delayed hit count {i + 1}", attack.Hits,
                        d => DelayedDamagePower.ChangeDamage(context, creature, attack, d, adjustHits: true), Anchor: anchor));
            }
        }

        async Task MoveOne(PileType type, int delta)
        {
            var from = (delta > 0 ? PileType.Hand : type).GetPile(player);
            var cards = from.Cards.Where(c => c != source).ToArray();
            if (cards.Length == 0) return;
            var prefs = new CardSelectorPrefs(new LocString("static_hover_tips", "CHRONOSKIMMER-SELECT.prompt"), 1);
            var selected = (await CardSelectCmd.FromSimpleGrid(context, cards, player, prefs)).FirstOrDefault();
            if (selected is null) return;
            if (delta < 0) await CardPileCmd.Add(selected, PileType.Hand);
            else if (type == PileType.Exhaust) await CardCmd.Exhaust(context, selected);
            else if (type == PileType.Discard) await CardCmd.Discard(context, selected);
            else await CardPileCmd.Add(selected, PileType.Draw, CardPilePosition.Top);
        }
    }

}
