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
using MegaCrit.Sts2.Core.ValueProps;

namespace Chronoskimmer.ChronoskimmerCode.Powers;

[CustomID("CHRONOSKIMMER-ON_A_TIMER_POWER")]
public sealed class OnATimerPower : ChronoskimmerBuff
{
    public override decimal ModifyHandDraw(Player player, decimal count)
        => player.Creature == Owner ? count + Amount : count;
}

[CustomID("CHRONOSKIMMER-LESSONS_OF_THE_PAST_POWER")]
public sealed class LessonsOfThePastPower : ChronoskimmerBuff
{
    public override decimal ModifyDamageAdditive(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
        => (dealer ?? cardSource?.Owner.Creature) == Owner && props.IsPoweredAttack() ? Amount : 0;

    public override decimal ModifyBlockAdditive(Creature target, decimal block, ValueProp props, CardModel? source, CardPlay? play)
        => (source?.Owner.Creature ?? target) == Owner && props.IsPoweredCardOrMonsterMoveBlock() ? Amount : 0;
}

internal static class PilePassives
{
    internal static Task RefreshTimer(Player player)
        => Refresh<OnATimerPower>(player, player.PlayerCombatState?.DrawPile.Cards.OfType<OnATimer>().Count() ?? 0);

    internal static Task RefreshLessons(Player player)
        => Refresh<LessonsOfThePastPower>(player, player.PlayerCombatState is { } combat
            ? combat.Hand.Cards.Concat(combat.DiscardPile.Cards).OfType<LessonsOfThePast>().Sum(card => card.PassiveBonus) : 0);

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
        private static void Postfix(CardModel card, ICombatState? combatState, ref Task __result)
        {
            if (combatState is not null && card is (OnATimer or LessonsOfThePast))
                __result = RefreshAfterMove(__result, card);
        }

        private static async Task RefreshAfterMove(Task original, CardModel card)
        {
            await original;
            if (card is OnATimer) await RefreshTimer(card.Owner);
            else await RefreshLessons(card.Owner);
        }
    }
}
