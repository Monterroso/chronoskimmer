using System.Runtime.CompilerServices;
using BaseLib.Utils.Attributes;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.ValueProps;

namespace Chronoskimmer.ChronoskimmerCode.Relics;

[CustomID("CHRONOSKIMMER-TEMPORITE")]
public sealed class AmalgamChunk : ChronoskimmerRelic
{
    protected override string ArtName => "temporite";
    private bool _used;
    private bool _guarding;
    public override RelicRarity Rarity => RelicRarity.Uncommon;

    public override Task AfterCombatEnd(CombatRoom room) => BeforeCombatStart();

    public override Task BeforeCombatStart()
    {
        _used = _guarding = false;
        Status = RelicStatus.Normal;
        return Task.CompletedTask;
    }

    public override Task AfterSideTurnEnd(PlayerChoiceContext context, CombatSide side, IEnumerable<Creature> participants)
    {
        _guarding = false;
        return Task.CompletedTask;
    }

    public override decimal ModifyHpLostBeforeOstyLate(Creature target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource
#if STS2_115
        , DamagePreviewTiming timing
#endif
        )
    {
        if (target != Owner.Creature || (_used && !_guarding) || props.HasFlag(ValueProp.Unblockable)
            || target.GetPower<BlockNextTurnPower>() is not { } power) return amount;
        int prevented = Math.Min((int)amount, power.Amount);
        if (prevented <= 0) return amount;
        TemporiteDamage.Record(this, power, prevented);
        return amount - prevented;
    }

    internal void Spend(BlockNextTurnPower power, int amount)
    {
        if (!_used)
        {
            _used = _guarding = true;
            Flash();
            Status = RelicStatus.Disabled;
        }
        power.SetAmount(Math.Max(0, power.Amount - amount));
    }

    public override async Task AfterModifyingHpLostBeforeOsty()
    {
        if (Owner.Creature.GetPower<BlockNextTurnPower>() is { Amount: 0 } power)
            await PowerCmd.Remove(power);
    }
}

// A preview calculates the same reduction, but only the matching applied result spends block.
[HarmonyPatch]
internal static class TemporiteDamage
{
    private sealed record Spend(AmalgamChunk Relic, BlockNextTurnPower Power, int Amount);
    [ThreadStatic] private static Spend? _pending;
    private static readonly ConditionalWeakTable<DamageResult, Spend> Costs = new();

    internal static void Record(AmalgamChunk relic, BlockNextTurnPower power, int amount)
        => _pending = new(relic, power, amount);

    [HarmonyPatch(typeof(CreatureCmd), "GetDamageResults")]
    private static class Calculate
    {
        private static void Prefix(out Spend? __state)
        {
            __state = _pending;
            _pending = null;
        }

        private static void Postfix(DamageResults __result)
        {
            if (_pending is { } cost) Costs.Add(__result.original, cost);
        }

        private static Exception? Finalizer(Exception? __exception, Spend? __state)
        {
            _pending = __state;
            return __exception;
        }
    }

    [HarmonyPatch(typeof(CreatureCmd), "ApplyDamageResults")]
    private static class Commit
    {
        private static void Prefix(DamageResults results)
        {
            if (!Costs.TryGetValue(results.original, out var cost)) return;
            Costs.Remove(results.original);
            cost.Relic.Spend(cost.Power, cost.Amount);
        }
    }
}
