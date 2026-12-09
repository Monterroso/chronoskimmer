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
        bool CanIncrease = true);

    public static async Task Run(PlayerChoiceContext context, CardModel source)
    {
        var player = source.Owner;
        if (player.PlayerCombatState is not { } state || player.Creature.CombatState is not { } combat) return;
        var edits = new List<Edit>();
        AddCreature(player.Creature, "Your");
        var enemies = combat.HittableEnemies.ToArray();
        for (int i = 0; i < enemies.Length; i++) AddCreature(enemies[i], $"Enemy {i + 1}");
        edits.Add(new Edit("Current energy", state.Energy, d => PlayerCmd.SetEnergy(state.Energy + d, player), state.Energy > 0));
        edits.Add(new Edit("Energy each turn (adjustment)", player.Creature.GetPowerAmount<RealityEnergyPower>(),
            async d => { await PowerCmd.Apply<RealityEnergyPower>(context, player.Creature, d, player.Creature, source); }));

        foreach (var pileType in new[] { PileType.Draw, PileType.Discard, PileType.Exhaust })
        {
            var pile = pileType.GetPile(player);
            bool hasHandCard = PileType.Hand.GetPile(player).Cards.Any(c => c != source);
            edits.Add(new Edit($"{pileType} pile size", pile.Cards.Count, d => MoveOne(pileType, d), pile.Cards.Count > 0, hasHandCard));
        }

        foreach (var card in PileType.Hand.GetPile(player).Cards.Where(c => c != source && !c.EnergyCost.CostsX))
        {
            int cost = card.EnergyCost.GetResolved();
            edits.Add(new Edit($"{card.Title} energy cost", cost, d =>
            {
                card.EnergyCost.SetThisCombat(cost + d);
                return Task.CompletedTask;
            }, cost > 0));
        }

        var options = edits.SelectMany(e => Options(e)).ToArray();
        int index = await CombatChoice.Select(context, player, "Shape Reality", options.Select(x => x.Label).ToArray());
        if (index >= 0 && index < options.Length)
            await options[index].Apply();

        void AddCreature(Creature creature, string label)
        {
            edits.Add(new Edit($"{label} HP", creature.CurrentHp, d => CreatureCmd.SetCurrentHp(creature, creature.CurrentHp + d),
                creature.CurrentHp > 1, creature.CurrentHp < creature.MaxHp));
            edits.Add(new Edit($"{label} block", creature.Block, d => d > 0
                ? CreatureCmd.GainBlock(creature, 1, ValueProp.Unpowered, null)
                : CreatureCmd.LoseBlock(context, creature, 1, player.Creature), creature.Block > 0));
            foreach (var power in creature.Powers.Where(p => p.Amount != 0 && p is not DelayedDamagePower))
                edits.Add(new Edit($"{label} {power.Title.GetFormattedText()}", power.Amount,
                    d => PowerCmd.ModifyAmount(context, power, d, player.Creature, source), power.Amount > 0));
            var attacks = DelayedDamagePower.Entries(creature);
            for (int i = 0; i < attacks.Count; i++)
            {
                var attack = attacks[i];
                edits.Add(new Edit($"{label} delayed hit {i + 1}", attack.DamagePerHit,
                    d => DelayedDamagePower.ChangeDamage(context, creature, attack, d), attack.DamagePerHit > 1));
                if (attack.Hits > 1)
                    edits.Add(new Edit($"{label} delayed hit count {i + 1}", attack.Hits,
                        d => DelayedDamagePower.ChangeDamage(context, creature, attack, d, adjustHits: true)));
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

    private static IEnumerable<(string Label, Func<Task> Apply)> Options(Edit edit)
    {
        if (edit.CanDecrease)
            yield return ($"{edit.Label}: {edit.Value} → {edit.Value - 1}", () => edit.Change(-1));
        if (edit.CanIncrease)
            yield return ($"{edit.Label}: {edit.Value} → {edit.Value + 1}", () => edit.Change(1));
    }
}
