using BaseLib.Utils.Attributes;
using Chronoskimmer.ChronoskimmerCode.Cards;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;

namespace Chronoskimmer.ChronoskimmerCode.Powers;

[CustomID("CHRONOSKIMMER-ON_A_TIMER_POWER")]
public sealed class OnATimerPower : ChronoskimmerBuff
{
    private CardPile? _drawPile;
    private bool _pulsing;

    public override Task AfterApplied(Creature? applier, CardModel? cardSource)
    {
        _drawPile = Owner.Player?.PlayerCombatState?.DrawPile;
        if (_drawPile is not null)
        {
            _drawPile.ContentsChanged += UpdatePulse;
            UpdatePulse();
        }
        return Task.CompletedTask;
    }

    public override Task AfterRemoved(Creature oldOwner)
    {
        if (_drawPile is not null) _drawPile.ContentsChanged -= UpdatePulse;
        _drawPile = null;
        if (_pulsing) StopPulsing();
        _pulsing = false;
        return Task.CompletedTask;
    }

    private void UpdatePulse()
    {
        bool shouldPulse = _drawPile is { } pile && Owner.Player is { } player && Owner.CombatState is { } combat
            && pile.Cards.Any(card => card is OnATimer)
            && pile.Cards.Count == (int)Hook.ModifyHandDraw(combat, player, CombatManager.baseHandDrawCount, out _);
        if (shouldPulse == _pulsing) return;
        _pulsing = shouldPulse;
        if (_pulsing) StartPulsing();
        else StopPulsing();
    }

    public override decimal ModifyHandDraw(Player player, decimal count)
        => player.Creature == Owner ? count + Amount : count;

    public override Task AfterPowerAmountChanged(PlayerChoiceContext context, PowerModel power, decimal amount,
        Creature? applier, CardModel? cardSource)
    {
        if (power.Owner == Owner) UpdatePulse();
        return Task.CompletedTask;
    }
}

[CustomID("CHRONOSKIMMER-LESSONS_OF_THE_PAST_POWER")]
public sealed class LessonsOfThePastPower : ChronoskimmerBuff
{
    private int _granted;

    public override Task AfterApplied(Creature? applier, CardModel? cardSource)
        => Reconcile(Owner, Amount, new ThrowingPlayerChoiceContext());

    public override Task AfterPowerAmountChanged(PlayerChoiceContext context, PowerModel power, decimal amount,
        Creature? applier, CardModel? cardSource)
        => power == this ? Reconcile(Owner, Amount, context) : Task.CompletedTask;

    public override Task AfterRemoved(Creature oldOwner)
        => Reconcile(oldOwner, 0, new ThrowingPlayerChoiceContext());

    private async Task Reconcile(Creature owner, int desired, PlayerChoiceContext context)
    {
        int change = desired - _granted;
        if (change == 0 || owner.CombatState is null || !owner.IsAlive) return;
        _granted = desired;
        await PowerCmd.Apply<StrengthPower>(context, owner, change, owner, null, silent: true);
        await PowerCmd.Apply<DexterityPower>(context, owner, change, owner, null, silent: true);
    }
}

internal static class PilePassives
{
    internal static Task RefreshTimer(Player player)
        => Refresh<OnATimerPower>(player, player.PlayerCombatState?.DrawPile.Cards.OfType<OnATimer>().Count() ?? 0);

    // Lessons of the Past grants its bonus each time it leaves the draw pile. The bonus lasts for the combat.
    internal static Task GrantLessons(LessonsOfThePast card)
    {
        var creature = card.Owner.Creature;
        if (creature.CombatState is null || !creature.IsAlive || card.PassiveBonus <= 0) return Task.CompletedTask;
        return PowerCmd.Apply<LessonsOfThePastPower>(new ThrowingPlayerChoiceContext(), creature, card.PassiveBonus,
            creature, card, silent: true);
    }

    private static Task Refresh<T>(Player player, int amount) where T : PowerModel
    {
        var creature = player.Creature;
        if (creature.CombatState is null || !creature.IsAlive) return Task.CompletedTask;
        int change = amount - creature.GetPowerAmount<T>();
        return change == 0 ? Task.CompletedTask
            : PowerCmd.Apply<T>(new ThrowingPlayerChoiceContext(), creature, change, creature, null, silent: true);
    }

    [HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardChangedPiles))]
    private static class RefreshOnPileChange
    {
        private static void Postfix(CardModel card, ICombatState? combatState, PileType oldPile, ref Task __result)
        {
            if (combatState is null) return;
            if (card is OnATimer) __result = RefreshAfterMove(__result, card);
            else if (card is LessonsOfThePast lessons && oldPile == PileType.Draw
                && card.Pile?.Type is not (null or PileType.None or PileType.Draw or PileType.Deck))
                __result = GrantAfterMove(__result, lessons);
        }

        private static async Task RefreshAfterMove(Task original, CardModel card)
        {
            await original;
            await RefreshTimer(card.Owner);
        }

        private static async Task GrantAfterMove(Task original, LessonsOfThePast card)
        {
            await original;
            await GrantLessons(card);
        }
    }
}
