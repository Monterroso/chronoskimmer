using System.Runtime.CompilerServices;
using BaseLib.Utils.Attributes;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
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
    // The shared bar shows the pool, so the icon needs no stack number.
    public override PowerStackType StackType => PowerStackType.Single;
}

/// <summary>
/// The combined HP of the players linked by Quantum Entanglement. A linked player's HP loss
/// is charged to the pool instead of the player, so individual HP stays as it was when linked.
/// The pool only changes inside synced game commands, and every peer applies the same
/// changes in the same order. At the end of combat the net loss is divided among the players.
/// </summary>
internal sealed class SharedHpPool
{
    private static readonly ConditionalWeakTable<ICombatState, SharedHpPool> Pools = new();
    private readonly List<(Creature Member, int StartHp)> _members = [];
    private bool _collapseHandled;

    internal IReadOnlyList<Creature> Members => _members.Select(member => member.Member).ToArray();
    internal int Lost { get; private set; }
    internal bool Collapsed { get; private set; }
    internal int MaxHp => _members.Sum(member => member.Member.MaxHp);
    internal int CurrentHp => Math.Clamp(_members.Sum(member => member.StartHp) - Lost, 0, MaxHp);

    internal static SharedHpPool? For(ICombatState? combat)
        => combat is not null && Pools.TryGetValue(combat, out var pool) ? pool : null;

    /// <summary>The pool that absorbs this creature's HP loss, if it is a living linked player.</summary>
    internal static SharedHpPool? Absorbing(Creature creature)
        => creature.IsPlayer && creature.IsAlive && creature.GetPower<QuantumEntanglementPower>() is not null
            && For(creature.CombatState) is { Collapsed: false } pool && pool.Contains(creature) ? pool : null;

    /// <summary>Links the given living players. Players who are already linked keep their place.</summary>
    internal static SharedHpPool Link(ICombatState combat, IEnumerable<Creature> creatures)
    {
        var pool = Pools.GetOrCreateValue(combat);
        foreach (var creature in creatures)
            if (creature.IsAlive && !pool.Contains(creature)) pool._members.Add((creature, creature.CurrentHp));
        pool.Trace($"linked members={pool._members.Count} hp={pool.CurrentHp}/{pool.MaxHp}");
        return pool;
    }

    private bool Contains(Creature creature) => _members.Any(member => member.Member == creature);

    /// <summary>
    /// Charges HP loss to the pool. Returns the HP the member itself loses: zero, unless this
    /// loss empties the pool, in which case the member takes a lethal amount.
    /// </summary>
    internal int Absorb(Creature member, int loss)
    {
        if (loss <= 0) return 0;
        int before = CurrentHp;
        Lost += loss;
        Trace($"slot={member.CombatId} loss={loss} hp={before}->{CurrentHp}");
        if (CurrentHp > 0) return 0;
        Collapsed = true;
        return member.CurrentHp + Math.Max(0, loss - before);
    }

    internal void Heal(int amount)
    {
        if (amount <= 0) return;
        int before = CurrentHp;
        // Healing can refill the pool up to the combined max HP.
        Lost = Math.Max(Lost - amount, _members.Sum(member => member.StartHp) - MaxHp);
        Trace($"heal={amount} hp={before}->{CurrentHp}");
    }

    /// <summary>Linked players who must die with the pool. Returned only once.</summary>
    internal IReadOnlyCollection<Creature> TakeCollapseVictims()
    {
        if (!Collapsed || _collapseHandled) return [];
        _collapseHandled = true;
        return _members.Select(member => member.Member).Where(creature => creature.IsAlive).ToArray();
    }

    /// <summary>
    /// Ends the link and divides the net HP loss equally. A share that would take a player
    /// below 1 HP passes to the others, and any loss left when every player is at 1 HP is
    /// discarded. Net healing is shared the same way, up to each player's max HP.
    /// </summary>
    internal static async Task Settle(ICombatState combat)
    {
        if (For(combat) is not { } pool) return;
        Pools.Remove(combat);
        if (pool.Collapsed || pool.Lost == 0) return;
        var members = pool._members.Select(member => member.Member).Where(creature => creature.IsAlive).ToArray();
        if (members.Length == 0) return;
        var hp = members.Select(creature => creature.CurrentHp).ToArray();
        bool damage = pool.Lost > 0;
        int remaining = Math.Abs(pool.Lost);
        while (remaining > 0)
        {
            var open = Enumerable.Range(0, members.Length)
                .Where(i => damage ? hp[i] > 1 : hp[i] < members[i].MaxHp).ToArray();
            if (open.Length == 0) break;
            int share = remaining / open.Length;
            int extra = remaining % open.Length;
            int moved = 0;
            for (int k = 0; k < open.Length; k++)
            {
                int i = open[k];
                int wanted = share + (k < extra ? 1 : 0);
                int room = damage ? hp[i] - 1 : members[i].MaxHp - hp[i];
                int amount = Math.Min(wanted, room);
                hp[i] += damage ? -amount : amount;
                moved += amount;
            }
            remaining -= moved;
            if (moved == 0) break;
        }
        pool.Trace($"settled net={pool.Lost} discarded={remaining} hp={string.Join(",", hp)}");
        for (int i = 0; i < members.Length; i++)
            if (hp[i] != members[i].CurrentHp) await CreatureCmd.SetCurrentHp(members[i], hp[i]);
    }

    private void Trace(string message)
    {
        if (ChronoskimmerConfig.TraceDeferredDamage) MainFile.Logger.Info($"[Shared HP] {message}");
    }
}

// Healing a linked player refills the shared pool instead of the player's own HP.
[HarmonyPatch(typeof(CreatureCmd), nameof(CreatureCmd.Heal), [typeof(Creature), typeof(decimal), typeof(bool)])]
internal static class SharedHpHeal
{
    private static bool Prefix(Creature creature, decimal amount, ref Task __result)
    {
        if (amount <= 0 || SharedHpPool.Absorbing(creature) is not { } pool) return true;
        pool.Heal((int)amount);
        __result = Task.CompletedTask;
        return false;
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCombatEnd))]
internal static class SettleSharedHp
{
    private static void Postfix(ICombatState? combatState, ref Task __result)
    {
        if (SharedHpPool.For(combatState) is not null) __result = Settle(__result, combatState!);
    }

    private static async Task Settle(Task original, ICombatState combat)
    {
        await original;
        await SharedHpPool.Settle(combat);
    }
}
