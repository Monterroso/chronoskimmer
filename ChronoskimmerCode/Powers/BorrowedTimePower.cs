using BaseLib.Hooks;
using BaseLib.Utils;
using BaseLib.Utils.Attributes;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;

namespace Chronoskimmer.ChronoskimmerCode.Powers;

[CustomID("CHRONOSKIMMER-FUTURE_MES_PROBLEM_POWER")]
public sealed class ChronoskimmerBorrowedTimePower : ChronoskimmerBuff
{
    private SortedDictionary<int, int> _dueByTurn = [];
    internal int PendingDamage => _dueByTurn.Values.Sum();

    protected override void DeepCloneFields()
    {
        base.DeepCloneFields();
        _dueByTurn = [];
    }

    internal void Defer(int damage)
    {
        if (damage <= 0 || Owner.Player?.PlayerCombatState is not { } combat) return;
        // Use this player's turns so extra turns also advance the debt.
        int due = combat.TurnNumber + 1;
        _dueByTurn[due] = _dueByTurn.GetValueOrDefault(due) + damage;
    }

    public override Task BeforeBlockGained(Creature creature, decimal amount, ValueProp props, MegaCrit.Sts2.Core.Models.CardModel? cardSource)
        => creature == Owner && amount > 0
            ? Settle((int)amount)
            : Task.CompletedTask;

    internal Task Settle(int amount)
    {
        foreach (int turn in _dueByTurn.Keys.ToArray())
        {
            int prevented = Math.Min(amount, _dueByTurn[turn]);
            _dueByTurn[turn] -= prevented;
            amount -= prevented;
            if (_dueByTurn[turn] == 0) _dueByTurn.Remove(turn);
            if (amount == 0) break;
        }
        return Task.CompletedTask;
    }

    public override decimal ModifyBlockMultiplicative(Creature target, decimal block, ValueProp props,
        MegaCrit.Sts2.Core.Models.CardModel? cardSource, MegaCrit.Sts2.Core.Entities.Cards.CardPlay? cardPlay)
        => target == Owner && !DelayedBlock.IsCalculating ? 0 : 1;

    public override IEnumerable<HealthBarForecastSegment> GetHealthBarForecastSegments(HealthBarForecastContext context)
        => HealthBarForecasts.Single(PendingDamage, new Color("00ffc6"), HealthBarForecastDirection.FromRight,
            HealthBarForecastOrder.ForSideTurnEnd(context.Creature, CombatSide.Player));

    public override Task AfterSideTurnEnd(PlayerChoiceContext context, CombatSide side, IEnumerable<Creature> participants)
        => side == Owner.Side && participants.Contains(Owner) && Owner.Player?.PlayerCombatState is { } combat
            ? Resolve(consume: true, throughTurn: combat.TurnNumber)
            : Task.CompletedTask;

    internal async Task Resolve(bool consume, int throughTurn = int.MaxValue)
    {
        var due = _dueByTurn.Keys.TakeWhile(turn => turn <= throughTurn).ToArray();
        int total = due.Sum(turn => _dueByTurn[turn]);
        if (consume)
            foreach (int turn in due) _dueByTurn.Remove(turn);
        if (total <= 0 || !Owner.IsAlive) return;
        if (ChronoskimmerConfig.TraceDeferredDamage)
            MainFile.Logger.Info($"[Deferred HP] slot={Owner.CombatId} settled={total} turn={throughTurn} hp_before={Owner.CurrentHp} consume={consume}");
        await CreatureCmd.TriggerAnim(Owner, "Hit", 0f);
        await CreatureCmd.SetCurrentHp(Owner, Math.Max(0, Owner.CurrentHp - total));
    }
}

// At this point the game has calculated the hit and redirects. Update the actual results before
// the mutation and hit animation so preview calls never enqueue debt or show a false fatal hit.
[HarmonyPatch(typeof(CreatureCmd), "ApplyDamageResults")]
internal static class DeferHpLoss
{
    private static readonly Action<DamageResult, int> SetUnblocked =
        AccessTools.MethodDelegate<Action<DamageResult, int>>(
            AccessTools.PropertySetter(typeof(DamageResult), nameof(DamageResult.UnblockedDamage)));
    private static readonly Action<DamageResult, int> SetOverkill =
        AccessTools.MethodDelegate<Action<DamageResult, int>>(
            AccessTools.PropertySetter(typeof(DamageResult), nameof(DamageResult.OverkillDamage)));
    private static readonly Action<DamageResult, bool> SetKilled =
        AccessTools.MethodDelegate<Action<DamageResult, bool>>(
            AccessTools.PropertySetter(typeof(DamageResult), nameof(DamageResult.WasTargetKilled)));

    private static void Prefix(ICombatState? combatState, DamageResults results)
    {
        if (combatState is null) return;
        foreach (var result in results.AllResults())
        {
            int damage = result.UnblockedDamage + result.OverkillDamage;
            if (damage <= 0) continue;
            var target = result.Receiver;
            var borrowed = target.GetPower<ChronoskimmerBorrowedTimePower>();
            int before = borrowed?.PendingDamage ?? 0;
            borrowed?.Defer(damage);
            if (ChronoskimmerConfig.TraceDeferredDamage && target.IsPlayer)
                MainFile.Logger.Info($"[Deferred HP] round={combatState.RoundNumber} slot={target.CombatId} hp_before={target.CurrentHp} incoming={damage} debt_before={before} debt_after={borrowed?.PendingDamage ?? 0} power_present={borrowed is not null}");
            if (borrowed is null) continue;
            SetUnblocked(result, 0);
            SetOverkill(result, 0);
            SetKilled(result, false);
        }
    }
}
