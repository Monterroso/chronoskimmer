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
        internal readonly HashSet<NemesisPower> Nemeses = [];
        // Intangible each enemy already had when the enemy turn started.
        internal int HeldRound = -1;
        internal readonly HashSet<IntangiblePower> Held = [];
    }

    private static readonly ConditionalWeakTable<ICombatState, Turn> Turns = new();

    internal static async Task TickEnemies(PlayerChoiceContext context, ICombatState combat, IEnumerable<Creature> participants)
    {
        var turn = Turns.GetOrCreateValue(combat);
        if (turn.Round == combat.RoundNumber && turn.Tick is { } previous)
        {
            await previous.Task;
            return;
        }

        turn.Round = combat.RoundNumber;
        turn.Ticked.Clear();
        turn.Nemeses.Clear();
        var completion = new TaskCompletionSource();
        turn.Tick = completion;
        try
        {
            // Only Intangible held since the start of the enemy turn wears off before Delayed damage.
            // Intangible gained during the enemy turn still limits Delayed attacks to 1 damage.
            foreach (var enemy in combat.HittableEnemies.ToArray())
                if (enemy.GetPower<IntangiblePower>() is { } power && HeldAtTurnStart(power))
                {
                    await PowerCmd.Decrement(power);
                    turn.Ticked.Add(power);
                }
            // Playtest 23: Nemesis (Test Subject) applies its Intangible before Delayed damage resolves, not after.
            // The new Intangible counts as gained this enemy turn, and it skips this turn's native tick, as it would natively.
            foreach (var enemy in combat.HittableEnemies.ToArray())
                if (enemy.GetPower<NemesisPower>() is { } nemesis && turn.Nemeses.Add(nemesis))
                {
                    await nemesis.AfterSideTurnEnd(context, CombatSide.Enemy, participants);
                    if (enemy.GetPower<IntangiblePower>() is { } gained) turn.Ticked.Add(gained);
                }
            completion.SetResult();
        }
        catch (Exception error)
        {
            completion.SetException(error);
            await completion.Task;
        }
    }

    private static bool HeldAtTurnStart(IntangiblePower power)
    {
        if (power.Owner.CombatState is not { } combat) return false;
        // During the player turn, every enemy Intangible will have been held when the enemy turn starts.
        if (combat.CurrentSide != CombatSide.Enemy) return true;
        return Turns.TryGetValue(combat, out var turn) && turn.HeldRound == combat.RoundNumber && turn.Held.Contains(power);
    }

    [HarmonyPatch(typeof(Creature), nameof(Creature.AfterTurnStart))]
    private static class RecordHeldIntangible
    {
        private static void Prefix(Creature __instance, CombatSide side)
        {
            if (side != CombatSide.Enemy || !__instance.IsEnemy || __instance.CombatState is not { } combat) return;
            var turn = Turns.GetOrCreateValue(combat);
            if (turn.HeldRound != combat.RoundNumber)
            {
                turn.HeldRound = combat.RoundNumber;
                turn.Held.Clear();
            }
            if (__instance.GetPower<IntangiblePower>() is { } power) turn.Held.Add(power);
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

    private static bool NemesisAlreadyRan(NemesisPower power)
        => power.Owner.CombatState is { } combat && Turns.TryGetValue(combat, out var turn)
            && turn.Round == combat.RoundNumber && turn.Nemeses.Contains(power);

    [HarmonyPatch(typeof(NemesisPower), nameof(NemesisPower.AfterSideTurnEnd))]
    private static class SkipMovedNemesis
    {
        private static bool Prefix(NemesisPower __instance, CombatSide side, ref Task __result)
        {
            if (side != CombatSide.Enemy || !NemesisAlreadyRan(__instance)) return true;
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
                && HeldAtTurnStart(__instance)
                && DelayedDamagePower.ForecastAfterIntangible(target, cardSource, cardPlay))
                __result = decimal.MaxValue;
        }
    }
}
