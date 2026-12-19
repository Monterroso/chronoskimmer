using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;

namespace Chronoskimmer.ChronoskimmerCode.Powers;

internal static class DelayedIntangible
{
    private sealed class Turn
    {
        internal int Round = -1;
        internal TaskCompletionSource? Tick;
        internal readonly HashSet<IntangiblePower> Ticked = [];
    }

    private static readonly ConditionalWeakTable<ICombatState, Turn> Turns = new();

    internal static async Task TickEnemies(PlayerChoiceContext context, ICombatState combat)
    {
        var turn = Turns.GetOrCreateValue(combat);
        if (turn.Round == combat.RoundNumber && turn.Tick is { } previous)
        {
            await previous.Task;
            return;
        }

        turn.Round = combat.RoundNumber;
        turn.Ticked.Clear();
        var completion = new TaskCompletionSource();
        turn.Tick = completion;
        try
        {
            foreach (var enemy in combat.HittableEnemies.ToArray())
                if (enemy.GetPower<IntangiblePower>() is { } power)
                {
                    await PowerCmd.Decrement(power);
                    turn.Ticked.Add(power);
                }
            completion.SetResult();
        }
        catch (Exception error)
        {
            completion.SetException(error);
            await completion.Task;
        }
    }

    private static bool AlreadyTicked(IntangiblePower power)
        => power.Owner.CombatState is { } combat && Turns.TryGetValue(combat, out var turn)
            && turn.Round == combat.RoundNumber && turn.Ticked.Contains(power);

    [HarmonyPatch(typeof(IntangiblePower), nameof(IntangiblePower.AfterSideTurnEnd))]
    private static class SkipMovedTick
    {
        private static bool Prefix(IntangiblePower __instance, CombatSide side, ref Task __result)
        {
            if (side != CombatSide.Enemy || !AlreadyTicked(__instance)) return true;
            __result = Task.CompletedTask;
            return false;
        }
    }

    [HarmonyPatch(typeof(IntangiblePower), nameof(IntangiblePower.ModifyDamageCap))]
    private static class ForecastAfterTick
    {
        private static void Postfix(IntangiblePower __instance, Creature? target, CardModel? cardSource,
            CardPlay? cardPlay, ref decimal __result)
        {
            if (target == __instance.Owner && target.IsEnemy && __instance.Amount == 1 && !AlreadyTicked(__instance)
                && DelayedDamagePower.ForecastAfterIntangible(target, cardSource, cardPlay))
                __result = decimal.MaxValue;
        }
    }
}
