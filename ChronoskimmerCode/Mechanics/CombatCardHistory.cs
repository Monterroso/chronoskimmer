using System.Runtime.CompilerServices;
using BaseLib.Hooks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;

namespace Chronoskimmer.ChronoskimmerCode.Mechanics;

internal static class CombatCardHistory
{
    private sealed class TurnData
    {
        public int Scries { get; set; }
        public (int Hp, int Block)? PreviousEnd { get; set; }
    }

    private static readonly ConditionalWeakTable<ICombatState, Dictionary<Creature, TurnData>> State = new();

    internal static int ScryCount(ICombatState? combat, Creature creature) => Read(combat, creature)?.Scries ?? 0;

    internal static (int Hp, int Block)? PreviousEnd(ICombatState? combat, Creature creature)
        => Read(combat, creature)?.PreviousEnd;

    private static TurnData? Read(ICombatState? combat, Creature creature)
        => combat is not null && State.TryGetValue(combat, out var players) ? players.GetValueOrDefault(creature) : null;

    private static TurnData GetOrCreate(ICombatState combat, Creature creature)
    {
        var players = State.GetOrCreateValue(combat);
        if (!players.TryGetValue(creature, out var data)) players.Add(creature, data = new());
        return data;
    }

    [HarmonyPatch(typeof(BaseLibHooks), nameof(BaseLibHooks.AfterScryed))]
    private static class CountScry
    {
        private static void Prefix(Player player)
        {
            if (player.Creature.CombatState is { } combat) GetOrCreate(combat, player.Creature).Scries++;
        }
    }

    [HarmonyPatch(typeof(Hook), nameof(Hook.AfterSideTurnEnd))]
    private static class RecordTurnEnd
    {
        private static void Postfix(ICombatState combatState, CombatSide side, IEnumerable<Creature> participants, ref Task __result)
        {
            if (side == CombatSide.Player) __result = Record(__result, combatState, participants.ToArray());
        }

        private static async Task Record(Task turnEnd, ICombatState combat, IReadOnlyList<Creature> creatures)
        {
            await turnEnd;
            foreach (var creature in creatures.Where(creature => creature.IsPlayer))
                GetOrCreate(combat, creature).PreviousEnd = (creature.CurrentHp, creature.Block);
        }
    }
}
