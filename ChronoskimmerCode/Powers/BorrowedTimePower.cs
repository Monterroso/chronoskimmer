using BaseLib.Utils.Attributes;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;

namespace Chronoskimmer.ChronoskimmerCode.Powers;

[CustomID("CHRONOSKIMMER-BORROWED_TIME_POWER")]
public sealed class ChronoskimmerBorrowedTimePower : ChronoskimmerBuff
{
    private readonly SortedDictionary<int, decimal> _dueByRound = [];

    internal void Defer(decimal damage)
    {
        if (damage <= 0 || Owner.CombatState is not { } combat) return;
        // Review assumption: HP loss comes due at the end of the owner's next turn.
        int due = combat.RoundNumber + 1;
        _dueByRound[due] = _dueByRound.GetValueOrDefault(due) + damage;
    }

    public override Task BeforeBlockGained(Creature creature, decimal amount, ValueProp props, CardModel? cardSource)
        => creature == Owner && amount > 0
            ? Settle(new ThrowingPlayerChoiceContext(), amount)
            : Task.CompletedTask;

    internal async Task Settle(PlayerChoiceContext context, decimal amount)
    {
        foreach (int round in _dueByRound.Keys.ToArray())
        {
            decimal prevented = Math.Min(amount, _dueByRound[round]);
            _dueByRound[round] -= prevented;
            amount -= prevented;
            if (_dueByRound[round] == 0) _dueByRound.Remove(round);
            if (amount <= 0) return;
        }
        await DelayedDamagePower.PreventIncomingDamage(context, Owner, (int)amount);
    }

    public override decimal ModifyBlockMultiplicative(Creature target, decimal block, ValueProp props,
        CardModel? cardSource, CardPlay? cardPlay) => target == Owner ? 0 : 1;

    public override async Task AfterSideTurnEnd(PlayerChoiceContext context, CombatSide side, IEnumerable<Creature> participants)
    {
        if (side != Owner.Side || Owner.CombatState is not { } combat) return;
        var due = _dueByRound.Keys.TakeWhile(round => round <= combat.RoundNumber).ToArray();
        decimal total = due.Sum(round => _dueByRound[round]);
        foreach (int round in due) _dueByRound.Remove(round);
        if (total > 0) await CreatureCmd.SetCurrentHp(Owner, Math.Max(0, Owner.CurrentHp - total));
    }
}

// Patch the actual HP mutation so preview calculations don't add entries to the debt ledger.
[HarmonyPatch(typeof(Creature), "LoseHpInternal", [typeof(decimal), typeof(bool)])]
internal static class DeferHpLoss
{
    private static void Prefix(Creature __instance, ref decimal __0, bool dryRun)
    {
        if (dryRun || __0 <= 0 || __instance.CombatState is null || __instance.GetPower<ChronoskimmerBorrowedTimePower>() is not { } borrowed)
            return;
        borrowed.Defer(__0);
        __0 = 0;
    }
}
