using BaseLib.Extensions;
using Chronoskimmer.ChronoskimmerCode.Powers;
using Chronoskimmer.ChronoskimmerCode.UI;
using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes;
using Chronoskimmer.ChronoskimmerCode.Relics;
using MegaCrit.Sts2.Core.ValueProps;

namespace Chronoskimmer.ChronoskimmerCode.Mechanics;

internal static class RealityEditor
{
    private sealed record Edit(Func<int, Task> Change, bool CanDecrease = true, bool CanIncrease = true,
        Control? Anchor = null, Func<Rect2?>? Bounds = null, CardModel? Card = null, string? Variable = null);

    public static async Task Run(PlayerChoiceContext context, CardModel source)
    {
        var player = source.Owner;
        if (player.PlayerCombatState is not { } state || player.Creature.CombatState is not { } combat) return;
        var edits = new List<Edit>();
        var ui = NCombatRoom.Instance?.Ui;
        AddCreature(player.Creature);
        foreach (var creature in combat.HittableEnemies) AddCreature(creature);

        var energy = ui?.EnergyCounterContainer.GetChildren().OfType<NEnergyCounter>()
            .FirstOrDefault()?.GetNodeOrNull<Control>("Label");
        edits.Add(new Edit(delta => PlayerCmd.SetEnergy(state.Energy + delta, player), state.Energy > 0,
            Bounds: () => EnergyHalf(energy, maximum: false)));
        edits.Add(new Edit(async delta =>
        {
            await PowerCmd.Apply<RealityEnergyPower>(context, player.Creature, delta, player.Creature, source);
        }, Bounds: () => EnergyHalf(energy, maximum: true)));

        var handCards = PileType.Hand.GetPile(player).Cards.Where(card => card != source).ToArray();
        foreach (var (type, anchor) in new (PileType Type, Control? Anchor)[]
            { (PileType.Draw, ui?.DrawPile), (PileType.Discard, ui?.DiscardPile), (PileType.Exhaust, ui?.ExhaustPile) })
        {
            var pile = type.GetPile(player);
            edits.Add(new Edit(delta => MoveOne(type, delta), pile.Cards.Count > 0, handCards.Length > 0,
                anchor?.GetNodeOrNull<Control>("CountContainer/Count")));
        }

        var editableCards = handCards.AsEnumerable();
        var draw = PileType.Draw.GetPile(player).Cards;
        if (draw.Count > 0 && player.Relics.OfType<DrawPileRelic>().FirstOrDefault() is { } relic)
        {
            editableCards = editableCards.Append(draw[0]);
            if (relic.RevealsBottom && draw.Count > 1) editableCards = editableCards.Append(draw[^1]);
        }

        foreach (var card in editableCards)
        {
            var visual = RealityCardNumbers.FindVisual(card);
            if (!card.EnergyCost.CostsX && card.EnergyCost.GetResolved() >= 0)
            {
                int cost = card.EnergyCost.GetResolved();
                edits.Add(new Edit(delta =>
                {
                    card.EnergyCost.SetThisCombat(cost + delta);
                    return Task.CompletedTask;
                }, cost > 0, Anchor: visual?.GetNodeOrNull<Control>("%EnergyLabel"), Card: card));
            }

            if (!card.HasStarCostX && card.GetStarCostWithModifiers() > 0)
            {
                int cost = card.GetStarCostWithModifiers();
                edits.Add(new Edit(delta =>
                {
                    card.SetStarCostThisCombat(cost + delta);
                    return Task.CompletedTask;
                }, Anchor: visual?.GetNodeOrNull<Control>("%StarLabel"), Card: card));
            }

            foreach (var variable in card.DynamicVars.Values.Where(variable => RealityCardNumbers.CanEdit(card, variable)))
            {
                edits.Add(new Edit(delta =>
                {
                    if (variable is DamageVar or BlockVar)
                        RealityValues.ChangeCard(card, variable is DamageVar, delta);
                    else
                        variable.BaseValue += delta;
                    if (GodotObject.IsInstanceValid(visual)) visual!.UpdateVisuals(PileType.Hand, CardPreviewMode.Normal);
                    return Task.CompletedTask;
                }, variable.BaseValue > 0, Bounds: () => RealityCardNumbers.Bounds(card, variable.Name), Card: card, Variable: variable.Name));
            }
        }

        var relicNodes = NRun.Instance?.GlobalUi.RelicInventory.RelicNodes;
        foreach (var ownedRelic in player.Relics)
        {
            if (!RealityRelicCounters.TryGet(ownedRelic, context, out var change, out int maximum) || change is null) continue;
            var holder = relicNodes?.FirstOrDefault(node => node.Relic.Model == ownedRelic);
            edits.Add(new Edit(change, ownedRelic.DisplayAmount > 0, ownedRelic.DisplayAmount < maximum,
                holder?.GetNodeOrNull<Control>("%AmountLabel")));
        }

        var targets = edits.Select(edit => new RealitySelection.Target(edit.CanDecrease, edit.CanIncrease,
            edit.Anchor, edit.Bounds, edit.Card, edit.Variable)).ToArray();
        int index = await RealitySelection.Choose(context, player, targets);
        if (index >= 0 && index / 2 < edits.Count)
        {
            var edit = edits[index / 2];
            int delta = (index & 1) == 0 ? -1 : 1;
            if (delta < 0 ? edit.CanDecrease : edit.CanIncrease) await edit.Change(delta);
        }

        void AddCreature(Creature creature)
        {
            var node = NCombatRoom.Instance?.GetCreatureNode(creature);
            var display = node?.GetNodeOrNull<NCreatureStateDisplay>("%HealthBar");
            var healthBar = display?.GetNodeOrNull<NHealthBar>("%HealthBar");
            var hp = healthBar?.GetNodeOrNull<Control>("%HpLabel");
            var block = healthBar?.GetNodeOrNull<Control>("%BlockLabel");
            var icons = display?.GetNodeOrNull<NPowerContainer>("%PowerContainer")?.GetChildren().OfType<NPower>().ToArray() ?? [];
            edits.Add(new Edit(delta => creature == player.Creature
                ? RealityValues.ChangeHp(player, combat, delta)
                : CreatureCmd.SetCurrentHp(creature, creature.CurrentHp + delta),
                creature.CurrentHp > (creature.IsEnemy ? 0 : 1), creature.CurrentHp < creature.MaxHp, hp));
            edits.Add(new Edit(delta => delta > 0
                ? CreatureCmd.GainBlock(creature, 1, ValueProp.Unpowered, null)
                : CreatureCmd.LoseBlock(context, creature, 1, player.Creature), creature.Block > 0, Anchor: block));
            foreach (var power in creature.Powers.Where(p => p.DisplayAmount != 0 && p.StackType == PowerStackType.Counter && p is not DelayedDamagePower))
            {
                var icon = icons.FirstOrDefault(control => control.Model == power);
                var amountLabel = icon?.GetNodeOrNull<Control>("%AmountLabel");
                if (power is AllInTheirHeadsPower reverberations)
                    // Playtest 32: Reverberations counts ninths. Its icon shows thirds when it can (1/3, 2/3), and a
                    // change by 1 changes the number shown: a third at a time, or a ninth once it shows ninths.
                    edits.Add(new Edit(delta => PowerCmd.ModifyAmount(context, power,
                            delta * AllInTheirHeadsPower.DisplayStep(reverberations.Amount), player.Creature, source),
                        power.Amount > 0, Anchor: amountLabel));
                else if (power is EscapeArtistPower escape)
                    edits.Add(new Edit(delta => RealityMonsterEdits.ChangeEscape(context, escape, delta, source),
                        power.Amount > 1, Anchor: amountLabel));
                else
                    edits.Add(new Edit(delta => PowerCmd.ModifyAmount(context, power, delta, player.Creature, source),
                        power.Amount > 0, Anchor: amountLabel));
            }

            if (creature.Monster is { } monster)
            {
                var intentNodes = node?.IntentContainer.GetChildren().OfType<NIntent>().ToArray() ?? [];
                var intents = monster.NextMove.Intents.ToArray();
                for (int i = 0; i < intents.Length; i++)
                {
                    if (intents[i] is not AttackIntent) continue;
                    var attackNumber = intentNodes.ElementAtOrDefault(i)?.GetNodeOrNull<Control>("%Value");
                    edits.Add(new Edit(async delta =>
                    {
                        await PowerCmd.Apply<StrengthPower>(context, creature, delta, player.Creature, source);
                        if (node is not null) await node.RefreshIntents();
                    }, Bounds: () => RealityMonsterEdits.IntentNumberBounds(attackNumber, repeats: false)));
                    if (intents[i] is MultiAttackIntent multi)
                    {
                        edits.Add(new Edit(async delta =>
                        {
                            RealityMonsterEdits.ChangeRepeats(multi, delta);
                            if (node is not null) await node.RefreshIntents();
                        }, multi.Repeats > 1, Bounds: () => RealityMonsterEdits.IntentNumberBounds(attackNumber, repeats: true)));
                    }
                }
            }

            foreach (var attack in DelayedDamagePower.Entries(creature))
            {
                edits.Add(new Edit(delta => DelayedDamagePower.ChangeDamage(context, creature, attack, delta),
                    attack.DamagePerHit > 1, Bounds: () => VisibleRect(CombatReadouts.DelayedNumber(attack, hitCount: false))));
                if (attack.Hits > 1)
                    edits.Add(new Edit(delta => DelayedDamagePower.ChangeDamage(context, creature, attack, delta, adjustHits: true),
                        Bounds: () => VisibleRect(CombatReadouts.DelayedNumber(attack, hitCount: true))));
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

    private static Rect2? VisibleRect(Control? control)
        => control is not null && GodotObject.IsInstanceValid(control) && control.IsVisibleInTree()
            ? control.GetGlobalRect() : null;

    private static Rect2? EnergyHalf(Control? control, bool maximum)
    {
        if (VisibleRect(control) is not { } bounds) return null;
        float width = bounds.Size.X / 2;
        return new Rect2(bounds.Position + new Vector2(maximum ? width : 0, 0), new Vector2(width, bounds.Size.Y));
    }
}
