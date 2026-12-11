using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;

namespace Chronoskimmer.ChronoskimmerCode.Mechanics;

internal static class RealityValues
{
    private sealed class CardOffsets
    {
        public int Damage;
        public int Block;
    }

    private sealed class TemporaryChange
    {
        public int Hp;
        public int Gold;
    }

    private static readonly ConditionalWeakTable<CardModel, CardOffsets> Cards = new();
    private static readonly ConditionalWeakTable<ICombatState, Dictionary<Player, TemporaryChange>> CombatChanges = new();

    internal static void ChangeCard(CardModel card, bool damage, int delta)
    {
        var offsets = Cards.GetOrCreateValue(card);
        if (damage) offsets.Damage += delta;
        else offsets.Block += delta;
    }

    internal static async Task ChangeHp(Player player, ICombatState combat, int delta)
    {
        var creature = player.Creature;
        int before = creature.CurrentHp;
        await CreatureCmd.SetCurrentHp(creature, before + delta);
        ChangeFor(player, combat).Hp += creature.CurrentHp - before;
    }

    internal static Task ChangeGold(Player player, ICombatState combat, int delta)
    {
        player.Gold += delta;
        ChangeFor(player, combat).Gold += delta;
        return Task.CompletedTask;
    }

    private static TemporaryChange ChangeFor(Player player, ICombatState combat)
    {
        var changes = CombatChanges.GetOrCreateValue(combat);
        if (!changes.TryGetValue(player, out var change)) changes.Add(player, change = new());
        return change;
    }

    [HarmonyPatch(typeof(Hook), nameof(Hook.AfterCombatEnd))]
    private static class RestorePlayerValues
    {
        private static void Postfix(ICombatState? combatState, ref Task __result)
        {
            if (combatState is not null && CombatChanges.TryGetValue(combatState, out var changes))
            {
                CombatChanges.Remove(combatState);
                __result = Restore(__result, changes);
            }
        }

        private static async Task Restore(Task original, Dictionary<Player, TemporaryChange> changes)
        {
            await original;
            foreach (var (player, change) in changes)
            {
                player.Gold = Math.Max(0, player.Gold - change.Gold);
                if (change.Hp != 0 && player.Creature.IsAlive)
                    await CreatureCmd.SetCurrentHp(player.Creature,
                        Math.Clamp(player.Creature.CurrentHp - change.Hp, 1, player.Creature.MaxHp));
            }
        }
    }

    [HarmonyPatch(typeof(Hook), nameof(Hook.ModifyDamage))]
    private static class CardDamage
    {
        private static void Prefix(CardModel? cardSource, ModifyDamageHookType modifyDamageHookType, ref decimal damage)
        {
            if (modifyDamageHookType.HasFlag(ModifyDamageHookType.Additive) && cardSource is not null
                && Cards.TryGetValue(cardSource, out var offsets))
                damage = Math.Max(0, damage + offsets.Damage);
        }
    }

    [HarmonyPatch(typeof(Hook), nameof(Hook.ModifyBlock))]
    private static class CardBlock
    {
        private static void Prefix(CardModel? cardSource, ref decimal block)
        {
            if (cardSource is not null && Cards.TryGetValue(cardSource, out var offsets))
                block = Math.Max(0, block + offsets.Block);
        }
    }
}
