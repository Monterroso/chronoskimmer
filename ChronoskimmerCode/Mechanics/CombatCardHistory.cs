using System.Runtime.CompilerServices;
using BaseLib.Hooks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;

namespace Chronoskimmer.ChronoskimmerCode.Mechanics;

internal static class CombatCardHistory
{
    private sealed class TurnData
    {
        public int Scries { get; set; }
    }

    private static readonly ConditionalWeakTable<ICombatState, Dictionary<Creature, TurnData>> State = new();

    internal static int ScryCount(ICombatState? combat, Creature creature) => Read(combat, creature)?.Scries ?? 0;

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
}
