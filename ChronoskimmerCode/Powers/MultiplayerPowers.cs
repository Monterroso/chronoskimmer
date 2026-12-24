using System.Runtime.CompilerServices;
using BaseLib.Utils.Attributes;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using HarmonyLib;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;

namespace Chronoskimmer.ChronoskimmerCode.Powers;

[CustomID("CHRONOSKIMMER-THE_OTHER_YOU_POWER")]
public sealed class TheOtherYouPower : ChronoskimmerBuff
{
    public override async Task AfterDamageGiven(PlayerChoiceContext context, Creature? dealer, DamageResult result,
        ValueProp props, Creature target, CardModel? cardSource)
    {
        if (dealer != Owner || target.Side == Owner.Side || !target.IsHittable || result.TotalDamage <= 0
            || DelayedDamagePower.IsResolving) return;
        await DelayedDamagePower.AddSnapshot(context, target,
            new(null, result.TotalDamage * Amount, 1, null, IsAttack: false, DebugOwner: Owner.Player));
    }

    public override async Task AfterSideTurnEnd(PlayerChoiceContext context, CombatSide side, IEnumerable<Creature> participants)
    {
        if (side == Owner.Side) await PowerCmd.Remove(this);
    }
}

[CustomID("CHRONOSKIMMER-QUANTUM_ENTANGLEMENT_POWER")]
public sealed class QuantumEntanglementPower : ChronoskimmerBuff
{
    private sealed class SharedHealth(Creature[] members)
    {
        internal Creature[] Members { get; } = members;
        internal int Damage { get; set; }
        internal bool Settled { get; set; }
        internal int Capacity => Members.Where(member => member.IsAlive).Sum(member => member.CurrentHp);
        internal int Maximum => Members.Sum(member => member.MaxHp);
    }

    private static readonly ConditionalWeakTable<ICombatState, SharedHealth> Pools = new();

    internal static void Start(ICombatState combat)
        => Pools.GetValue(combat, state => new(state.Players.Select(player => player.Creature)
            .Where(creature => creature.IsAlive).ToArray()));

    internal static (int Current, int Maximum)? Status(ICombatState combat)
        => Pools.TryGetValue(combat, out var pool) && !pool.Settled
            ? (Math.Max(0, pool.Capacity - pool.Damage), pool.Maximum) : null;

    // The damage left for the player after the shared pool, without recording it.
    internal static int Remaining(Creature target, int damage)
    {
        if (damage <= 0 || target.CombatState is not { } combat || !Pools.TryGetValue(combat, out var pool)
            || pool.Settled || !pool.Members.Contains(target)) return damage;
        return damage - Math.Clamp(pool.Capacity - pool.Damage, 0, damage);
    }

    internal static int Redirect(Creature target, int damage)
    {
        if (damage <= 0 || target.CombatState is not { } combat || !Pools.TryGetValue(combat, out var pool)
            || pool.Settled || !pool.Members.Contains(target)) return damage;
        int absorbed = Math.Clamp(pool.Capacity - pool.Damage, 0, damage);
        pool.Damage += absorbed;
        return damage - absorbed;
    }

    [HarmonyPatch(typeof(CreatureCmd), nameof(CreatureCmd.SetCurrentHp))]
    private static class RedirectDirectHpLoss
    {
        private static bool Prefix(Creature creature, ref decimal amount, ref Task __result)
        {
            int damage = creature.CurrentHp - (int)amount;
            int remaining = Redirect(creature, damage);
            if (remaining == damage) return true;
            if (remaining > 0)
            {
                amount = creature.CurrentHp - remaining;
                return true;
            }
            __result = Task.CompletedTask;
            return false;
        }
    }

    internal static int[] DistributeDebt(IReadOnlyList<int> health, int debt)
    {
        var charges = new int[health.Count];
        var available = Enumerable.Range(0, health.Count).Where(index => health[index] > 1).ToArray();
        while (debt > 0 && available.Length > 0)
        {
            for (int i = 0; i < available.Length && debt > 0; i++)
            {
                int index = available[i];
                int desired = debt / (available.Length - i) + (debt % (available.Length - i) > 0 ? 1 : 0);
                int paid = Math.Min(desired, health[index] - 1 - charges[index]);
                charges[index] += paid;
                debt -= paid;
            }
            available = available.Where(index => health[index] - charges[index] > 1).ToArray();
        }
        return charges;
    }

    public override async Task AfterCombatVictory(CombatRoom room)
    {
        if (Owner.CombatState is not { } combat || !Pools.TryGetValue(combat, out var pool) || pool.Settled) return;
        pool.Settled = true;
        var bill = DistributeDebt(pool.Members.Select(member => member.CurrentHp).ToArray(), pool.Damage);
        for (int i = 0; i < bill.Length; i++)
            if (bill[i] > 0)
                await CreatureCmd.SetCurrentHp(pool.Members[i], pool.Members[i].CurrentHp - bill[i]);
    }
}
