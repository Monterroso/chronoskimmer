using System.Runtime.CompilerServices;
using System.Reflection;
using System.Reflection.Emit;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Hooks;
using Chronoskimmer.ChronoskimmerCode.UI;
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
    private sealed class Debt(int turn, int amount, DelayedAttack? visual)
    {
        internal int Turn { get; } = turn;
        internal int Amount { get; set; } = amount;
        internal DelayedAttack? Visual { get; set; } = visual;
    }

    private List<Debt> _debts = [];
    internal int PendingDamage => _debts.Sum(debt => debt.Amount);

    private static readonly AsyncLocal<Creature?> SettlingFor = new();

    // Settled debt is dealt as an exact native hit, so it plays the damage effects without being deferred again.
    internal static bool IsSettling(Creature? target) => target is not null && SettlingFor.Value == target;

    internal static void Trace(string message) => GD.Print($"[Chronoskimmer Deferred HP] {message}");

    protected override void DeepCloneFields()
    {
        base.DeepCloneFields();
        _debts = [];
    }

    internal bool CanDefer(int damage) => damage > 0 && !IsSettling(Owner) && Owner.Player?.PlayerCombatState is not null;

    internal bool Defer(int damage, Creature? dealer, bool attack)
    {
        if (!CanDefer(damage) || Owner.Player is not { PlayerCombatState: { } combat } player) return false;
        // Track the debtor's turns so extra turns advance the debt too.
        DelayedAttack? visual = attack && dealer?.Side == CombatSide.Enemy
            ? new(null, damage, 1, null, IsAttack: true, DebugOwner: player) : null;
        _debts.Add(new Debt(combat.TurnNumber + 1, damage, visual));
        if (visual is not null) DelayedOrbFx.QueuedDebt(Owner, dealer!, visual);
        return true;
    }

    internal bool Tracks(DelayedAttack entry) => _debts.Any(debt => ReferenceEquals(debt.Visual, entry));

    internal Task Settle(int amount)
    {
        bool trace = ChronoskimmerConfig.TraceDeferredDamage;
        int before = trace ? PendingDamage : 0;
        while (amount > 0 && _debts.Count > 0)
        {
            var debt = _debts[0];
            int prevented = Math.Min(amount, debt.Amount);
            debt.Amount -= prevented;
            amount -= prevented;
            if (debt.Amount == 0)
            {
                if (debt.Visual is { } cleared) DelayedOrbFx.PaidDebt(Owner, cleared, prevented, cleared: true);
                _debts.RemoveAt(0);
            }
            else if (debt.Visual is { } visual)
            {
                debt.Visual = visual with { DamagePerHit = debt.Amount };
                DelayedOrbFx.Replace(visual, debt.Visual);
                DelayedOrbFx.PaidDebt(Owner, debt.Visual, prevented, cleared: false);
            }
        }
        if (trace)
            Trace($"slot={Owner.CombatId} block_paid={before - PendingDamage} debt_after={PendingDamage}");
        RefreshHealthBar(Owner);
        return Task.CompletedTask;
    }

    private static readonly System.Reflection.MethodInfo? RefreshStateDisplay =
        AccessTools.Method(typeof(MegaCrit.Sts2.Core.Nodes.Combat.NCreatureStateDisplay), "RefreshValues");

    // Paying debt with Block changes no native value, so the health bar forecast is refreshed here.
    internal static void RefreshHealthBar(Creature creature)
    {
        var node = MegaCrit.Sts2.Core.Nodes.Rooms.NCombatRoom.Instance?.GetCreatureNode(creature);
        if (node is null || !GodotObject.IsInstanceValid(node)) return;
        var display = node.GetNodeOrNull<MegaCrit.Sts2.Core.Nodes.Combat.NCreatureStateDisplay>("%HealthBar");
        if (display is not null && RefreshStateDisplay is not null) RefreshStateDisplay.Invoke(display, null);
    }

    // Plays the native hit feedback, which an unpowered hit without a dealer leaves out.
    private void PlayHitFeedback()
    {
        if (MegaCrit.Sts2.Core.Nodes.Rooms.NCombatRoom.Instance?.GetCreatureNode(Owner) is not { } node
            || !GodotObject.IsInstanceValid(node)) return;
        VfxCmd.PlayOnCreatureCenter(Owner, VfxCmd.bluntPath, false);
        node.SetAnimationTrigger(MegaCrit.Sts2.Core.Animation.CreatureAnimator.hitTrigger);
        node.AnimShake();
    }

    public override IEnumerable<HealthBarForecastSegment> GetHealthBarForecastSegments(HealthBarForecastContext context)
        => HealthBarForecasts.Single(PendingDamage, new Color("00ffc6"), HealthBarForecastDirection.FromRight,
            HealthBarForecastOrder.ForSideTurnEnd(context.Creature, CombatSide.Player));

    public override Task AfterSideTurnEnd(PlayerChoiceContext context, CombatSide side, IEnumerable<Creature> participants)
        => side == Owner.Side && participants.Contains(Owner) && Owner.Player?.PlayerCombatState is { } combat
            ? Resolve(consume: true, throughTurn: combat.TurnNumber)
            : Task.CompletedTask;

    internal async Task Resolve(bool consume, int throughTurn = int.MaxValue)
    {
        var due = _debts.TakeWhile(debt => debt.Turn <= throughTurn).ToArray();
        int total = due.Sum(debt => debt.Amount);
        if (total <= 0 || !Owner.IsAlive) return;
        var impacts = new List<Func<Task>>();
        if (consume)
        {
            // The player takes the settled damage when the orbs land. Multiplayer does not wait on the visuals.
            foreach (var debt in due)
                if (debt.Visual is { } visual && DelayedOrbFx.BeginStrike(Owner, visual) is { } impact)
                    impacts.Add(impact);
            _debts.RemoveRange(0, due.Length);
        }
        if (impacts.Count > 0) await Task.WhenAll(impacts.Select(impact => impact()));
        Trace($"slot={Owner.CombatId} settled={total} turn={throughTurn} hp_before={Owner.CurrentHp} consume={consume}");
        var previous = SettlingFor.Value;
        SettlingFor.Value = Owner;
        try
        {
            var results = await CreatureCmd.Damage(new ThrowingPlayerChoiceContext(), Owner, total,
                ValueProp.Unblockable | ValueProp.Unpowered, dealer: null, cardSource: null, cardPlay: null);
            if (results.Any(result => result.UnblockedDamage > 0)) PlayHitFeedback();
        }
        finally { SettlingFor.Value = previous; }
        RefreshHealthBar(Owner);
    }
}

// The native block command uses the fully modified amount for conversion, while the
// preview hook still presents this character as gaining no regular Block.
[HarmonyPatch(typeof(CreatureCmd), nameof(CreatureCmd.GainBlock),
    [typeof(Creature), typeof(decimal), typeof(ValueProp), typeof(CardPlay), typeof(bool)])]
internal static class PayDebtWithBlock
{
    private static bool Prefix(Creature creature, decimal amount, ValueProp props, CardPlay? cardPlay,
        ref Task<decimal> __result)
    {
        if (creature.GetPower<ChronoskimmerBorrowedTimePower>() is not { } debt
            || creature.CombatState is not { } combat || creature.IsDead || CombatManager.Instance.IsOverOrEnding)
            return true;
        __result = ConvertBlock(combat, debt, creature, amount, props, cardPlay);
        return false;
    }

    private static async Task<decimal> ConvertBlock(ICombatState combat, ChronoskimmerBorrowedTimePower debt,
        Creature target, decimal amount, ValueProp props, CardPlay? play)
    {
        await Hook.BeforeBlockGained(combat, target, amount, props, play?.Card);
        int converted = DelayedBlock.Calculate(combat, target, amount, props, play?.Card, play, out var modifiers);
        await Hook.AfterModifyingBlockAmount(combat, 0, play?.Card, play, modifiers);
        await debt.Settle(Math.Max(0, converted));
        await Hook.AfterBlockGained(combat, target, 0, props, play?.Card);
        return 0;
    }
}

[HarmonyPatch(typeof(CreatureCmd), "GetDamageResults")]
internal static class RecordDeferredDamageDealer
{
    private static readonly ConditionalWeakTable<DamageResult, Creature> Dealers = new();

    private static void Postfix(Creature? dealer, DamageResults __result)
    {
        if (dealer?.Side != CombatSide.Enemy) return;
        foreach (var result in __result.AllResults())
            Dealers.TryAdd(result, dealer);
    }

    internal static Creature? GetDealer(DamageResult result) => Dealers.TryGetValue(result, out var dealer) ? dealer : null;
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

    // Patch the actual damage coroutine, never the preview entry point. Commit as soon as
    // final results exist so an overridden application path still sees the deferred hit.
    [HarmonyPatch]
    private static class ComputeActualDamage
    {
        private static MethodBase TargetMethod() => AccessTools.AsyncMoveNext(AccessTools.GetDeclaredMethods(typeof(CreatureCmd))
            .Single(method => method.Name == nameof(CreatureCmd.Damage)
                && method.GetCustomAttribute<AsyncStateMachineAttribute>() is not null
                && method.GetParameters()[1].ParameterType.GenericTypeArguments
                    .Any(type => type.Name == "DamageTargetData")));

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var commit = AccessTools.Method(typeof(ComputeActualDamage), nameof(CommitActualDamage));
            foreach (var instruction in instructions)
            {
                yield return instruction;
                if (instruction.operand is not MethodInfo native || native.DeclaringType != typeof(CreatureCmd)
                    || native.Name != "GetDamageResults" || native.ReturnType != typeof(DamageResults))
                    continue;
                Transpiled = true;

                // Keep the native call and arguments. The beta changed its final argument,
                // but the returned result and the actual damage coroutine are unchanged.
                yield return new CodeInstruction(OpCodes.Dup);
                yield return new CodeInstruction(OpCodes.Call, commit);
            }
        }

        private static void CommitActualDamage(DamageResults results)
        {
            var target = results.original.Receiver;
            Prepare(target.CombatState ?? results.original.OriginalTarget?.CombatState, results);
        }
    }

    // When the actual damage coroutine is patched, it only prepares each hit. The native coroutine can
    // calculate a hit more than once, so the debt is recorded only for the results that are applied.
    private static bool Transpiled;

    private sealed class PreparedHit
    {
        internal required int Damage;
        internal required bool Deferred;
        internal bool Committed;
    }
    private static readonly ConditionalWeakTable<DamageResult, PreparedHit> Prepared = new();

    private static void Prefix(ICombatState? combatState, DamageResults results)
    {
        if (combatState is null) return;
        if (!Transpiled) Prepare(combatState, results);
        Commit(combatState, results.AllResults());
    }

    // A fallback for an application path that returns its results without ApplyDamageResults.
    [HarmonyPatch]
    private static class CommitReturnedResults
    {
        private static System.Reflection.MethodBase TargetMethod() => AccessTools.GetDeclaredMethods(typeof(CreatureCmd))
            .Single(method => method.Name == nameof(CreatureCmd.Damage)
                && method.GetParameters().Length > 1
                && method.GetParameters()[1].ParameterType.GenericTypeArguments.Any(type => type.Name == "DamageTargetData"));

        private static void Postfix(ref Task<IEnumerable<DamageResult>> __result) => __result = Wait(__result);

        private static async Task<IEnumerable<DamageResult>> Wait(Task<IEnumerable<DamageResult>> native)
        {
            var results = (await native).ToArray();
            if (results.FirstOrDefault()?.Receiver.CombatState is { } combat) Commit(combat, results);
            return results;
        }
    }

    private static void Prepare(ICombatState? combatState, DamageResults results)
    {
        if (combatState is null) return;
        foreach (var result in results.AllResults())
        {
            if (Prepared.TryGetValue(result, out _)) continue;
            int damage = result.UnblockedDamage + result.OverkillDamage;
            var target = result.Receiver;
            var borrowed = target.GetPower<ChronoskimmerBorrowedTimePower>();
            bool deferred = borrowed?.CanDefer(damage) == true;
            Prepared.Add(result, new PreparedHit { Damage = damage, Deferred = deferred });
            if (damage <= 0) continue;
            if (deferred)
            {
                SetUnblocked(result, 0);
                SetOverkill(result, 0);
                SetKilled(result, false);
                result.IntendedHpLoss = 0;
            }
            else if (target.IsPlayer)
            {
                int local = QuantumEntanglementPower.Remaining(target, damage);
                if (local == damage) continue;
                SetUnblocked(result, Math.Min(local, target.CurrentHp));
                SetOverkill(result, Math.Max(0, local - target.CurrentHp));
                SetKilled(result, local >= target.CurrentHp);
            }
        }
    }

    private static void Commit(ICombatState combatState, IEnumerable<DamageResult> results)
    {
        foreach (var result in results)
        {
            if (!Prepared.TryGetValue(result, out var hit) || hit.Committed) continue;
            hit.Committed = true;
            var target = result.Receiver;
            var borrowed = target.GetPower<ChronoskimmerBorrowedTimePower>();
            int before = borrowed?.PendingDamage ?? 0;
            if (hit.Damage > 0 && hit.Deferred)
                borrowed?.Defer(hit.Damage, RecordDeferredDamageDealer.GetDealer(result), result.Props.HasFlag(ValueProp.Move));
            else if (hit.Damage > 0 && target.IsPlayer)
                QuantumEntanglementPower.Redirect(target, hit.Damage);
            if (target.IsPlayer && (borrowed is not null || ChronoskimmerConfig.TraceDeferredDamage))
                ChronoskimmerBorrowedTimePower.Trace($"round={combatState.RoundNumber} slot={target.CombatId} hp_before={target.CurrentHp} incoming={hit.Damage} blocked={result.BlockedDamage} debt_before={before} debt_after={borrowed?.PendingDamage ?? 0} power_present={borrowed is not null}");
        }
    }
}
