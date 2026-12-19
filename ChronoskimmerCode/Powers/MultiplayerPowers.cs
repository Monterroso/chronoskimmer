using System.Runtime.CompilerServices;
using BaseLib.Utils.Attributes;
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
    private sealed record SharedPayment(IReadOnlyList<(Creature Ally, int Amount)> Charges);
    private static readonly ConditionalWeakTable<DamageResult, SharedPayment> SharedDamage = new();

    // Record health changes before the next target of an area attack is evaluated.
    internal int ProtectFromLethalHit(DamageResult result, int damage)
    {
        if (damage < Owner.CurrentHp || Owner.CombatState is not { } combat) return damage;
        int remaining = damage - Owner.CurrentHp + 1;
        var charges = new List<(Creature Ally, int Amount)>();
        foreach (var player in combat.Players)
        {
            var ally = player.Creature;
            if (ally == Owner || ally.CurrentHp <= 1 || ally.GetPower<QuantumEntanglementPower>() is null) continue;
            int paid = Math.Min(remaining, ally.CurrentHp - 1);
            ally.SetCurrentHpInternal(ally.CurrentHp - paid);
            charges.Add((ally, paid));
            remaining -= paid;
            damage -= paid;
            if (remaining == 0) break;
        }
        if (charges.Count > 0) SharedDamage.Add(result, new(charges));
        return damage;
    }

    public override async Task AfterDamageGiven(PlayerChoiceContext context, Creature? dealer, DamageResult result,
        ValueProp props, Creature target, CardModel? cardSource)
    {
        if (target != Owner || !SharedDamage.TryGetValue(result, out var payment)
            || Owner.CombatState is not { } combat) return;
        SharedDamage.Remove(result);
        foreach (var (ally, amount) in payment.Charges)
            await Hook.AfterCurrentHpChanged(combat.RunState, combat, ally, -amount);
    }
}
