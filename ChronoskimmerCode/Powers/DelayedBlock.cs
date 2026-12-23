using HarmonyLib;
using Chronoskimmer.ChronoskimmerCode.Mechanics;
using BaseLib.Utils.Attributes;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;

namespace Chronoskimmer.ChronoskimmerCode.Powers;

internal static class DelayedBlock
{
    [ThreadStatic]
    private static bool _calculating;

    internal static bool IsCalculating => _calculating;

    // Delayed block previews use the Delayed block calculation, which Future Me's Problem does not zero.
    internal static void Preview(Action update)
    {
        bool previous = _calculating;
        _calculating = true;
        try { update(); }
        finally { _calculating = previous; }
    }

    internal static int Calculate(ICombatState combat, Creature owner, int amount, CardModel source, CardPlay? play)
        => Calculate(combat, owner, amount, ValueProp.Move, source, play, out _);

    internal static int Calculate(ICombatState combat, Creature owner, decimal amount, ValueProp props,
        CardModel? source, CardPlay? play, out IEnumerable<AbstractModel> modifiers)
    {
        bool previous = _calculating;
        _calculating = true;
        try { return (int)Hook.ModifyBlock(combat, owner, amount, props, source, play, out modifiers); }
        finally { _calculating = previous; }
    }

    internal static Task Enqueue(PlayerChoiceContext context, Creature target, int amount, CardModel? source)
        => amount > 0 && target.IsAlive
            ? PowerCmd.Apply<BlockNextTurnPower>(context, target, amount, target, source)
            : Task.CompletedTask;

    internal static async Task Resolve(PlayerChoiceContext context, BlockNextTurnPower power, bool consume)
    {
        var owner = power.Owner;
        int amount = power.Amount;
        if (consume) await PowerCmd.Remove(power);
        await Grant(owner, amount);
        await ReapplyAssurance(context, owner, amount);
        if (consume && owner.GetPowerAmount<InstantGratificationPower>() == 0
            && owner.GetPowerAmount<ChronoskimmerBorrowedTimePower>() == 0)
            await Repeat(context, owner, amount);
    }

    internal static async Task SettleApplied(BlockNextTurnPower power, int amount)
    {
        int settled = Math.Min(power.Amount, amount);
        if (settled <= 0) return;
        var owner = power.Owner;
        if (settled == power.Amount) await PowerCmd.Remove(power);
        else power.SetAmount(power.Amount - settled);
        await Grant(owner, settled);
        await ReapplyAssurance(new ThrowingPlayerChoiceContext(), owner, settled);
    }

    private static async Task ReapplyAssurance(PlayerChoiceContext context, Creature target, int amount)
    {
        if (!target.IsAlive || target.GetPower<AssurancePower>() is not { } power) return;
        await PowerCmd.ModifyAmount(context, power, -1, target, null);
        await Enqueue(context, target, amount, source: null);
    }

    private static Task Grant(Creature target, int amount)
        => target.GetPower<ChronoskimmerBorrowedTimePower>() is { } debt
            ? debt.Settle(amount)
            : CreatureCmd.GainBlock(target, amount, ValueProp.Unpowered, null);

    private static Task Repeat(PlayerChoiceContext context, Creature target, int amount)
        => Enqueue(context, target, DelayedForecast.ReplayDamage(amount, target.GetPowerAmount<TimeLoopPower>()), source: null);

    [HarmonyPatch(typeof(BlockNextTurnPower), nameof(BlockNextTurnPower.AfterBlockCleared))]
    private static class RepeatNativeBlock
    {
        private static void Prefix(BlockNextTurnPower __instance, Creature creature, out int __state)
            => __state = __instance.Owner == creature ? __instance.Amount : 0;

        private static void Postfix(Creature creature, int __state, ref Task __result)
        {
            if (__state > 0 && (creature.GetPowerAmount<TimeLoopPower>() > 0 || creature.GetPower<AssurancePower>() is not null))
                __result = AfterVanilla(__result, creature, __state);
        }

        private static async Task AfterVanilla(Task native, Creature target, int amount)
        {
            await native;
            var context = new ThrowingPlayerChoiceContext();
            await ReapplyAssurance(context, target, amount);
            await Repeat(context, target, amount);
        }
    }
}

[CustomID("CHRONOSKIMMER-ASSURANCE_POWER")]
public sealed class AssurancePower : ChronoskimmerBuff;
