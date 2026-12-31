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
    // Playtest 28: On a Timer is about to be drawn when it is within the next hand draw: its position from the top of
    // the Draw Pile is at most the number of cards drawn at the start of the turn. The status effect then blinks with
    // each tick of the clock (ModSounds.TimerTicking), once a second, with the game's own power flash. This replaces
    // the native pulse, whose own rhythm couldn't follow the ticks, and which only ran when the Draw Pile held
    // exactly one hand of cards.
    internal bool AboutToBeDrawn
    {
        get
        {
            try
            {
                if (Owner.Player is not { } player || Owner.CombatState is not { } combat
                    || player.PlayerCombatState?.DrawPile is not { } pile) return false;
                int draw = HandDraw(player, combat);
                var cards = pile.Cards;
                for (int i = 0; i < cards.Count && i < draw; i++)
                    if (cards[i] is OnATimer) return true;
            }
            catch { }
            return false;
        }
    }

    // The number of cards drawn at the start of the turn, with every modifier (On a Timer, Pael's Blood, Machine
    // Learning, Mind Rot, ...): the game's own hand-draw hook.
    internal static int HandDraw(Player player, ICombatState combat)
        => (int)Hook.ModifyHandDraw(combat, player, CombatManager.baseHandDrawCount, out _);

    public override decimal ModifyHandDraw(Player player, decimal count)
        => player.Creature == Owner ? count + Amount : count;
}

internal static class PilePassives
{
    internal static Task RefreshTimer(Player player)
        => Refresh<OnATimerPower>(player, player.PlayerCombatState?.DrawPile.Cards.OfType<OnATimer>().Count() ?? 0);

    // Lessons of the Past grants its Strength each time it enters the discard pile. The bonus lasts for the combat.
    // Playtest 26: it is plain Strength, without a separate Lessons of the Past buff icon.
    internal static Task GrantLessons(LessonsOfThePast card)
    {
        var creature = card.Owner.Creature;
        if (creature.CombatState is null || !creature.IsAlive || card.PassiveBonus <= 0) return Task.CompletedTask;
        return PowerCmd.Apply<StrengthPower>(new ThrowingPlayerChoiceContext(), creature, card.PassiveBonus,
            creature, card);
    }

    private static Task Refresh<T>(Player player, int amount) where T : PowerModel
    {
        var creature = player.Creature;
        if (creature.CombatState is null || !creature.IsAlive) return Task.CompletedTask;
        int change = amount - creature.GetPowerAmount<T>();
        return change == 0 ? Task.CompletedTask
            : PowerCmd.Apply<T>(new ThrowingPlayerChoiceContext(), creature, change, creature, null, silent: true);
    }

    // Playtest 28: transforming On a Timer in the Draw Pile swaps the card without moving it between piles, so its
    // status effect was kept for the rest of combat. The status is recounted after every transformation.
    [HarmonyPatch(typeof(CardCmd), nameof(CardCmd.Transform),
        [typeof(IEnumerable<CardTransformation>), typeof(MegaCrit.Sts2.Core.Random.Rng),
            typeof(MegaCrit.Sts2.Core.Nodes.CommonUi.CardPreviewStyle)])]
    private static class RefreshAfterTransform
    {
        private static void Prefix(ref IEnumerable<CardTransformation> transformations, out Player[] __state)
        {
            var list = transformations.ToList();
            transformations = list;
            __state = list.Where(item => item.Original is OnATimer || item.Replacement is OnATimer)
                .Select(item => item.Original.Owner).Where(owner => owner is not null).Distinct().ToArray();
        }

        private static void Postfix(Player[] __state, ref Task<IEnumerable<CardPileAddResult>> __result)
        {
            if (__state.Length > 0) __result = Refresh(__result, __state);
        }

        private static async Task<IEnumerable<CardPileAddResult>> Refresh(Task<IEnumerable<CardPileAddResult>> original,
            Player[] owners)
        {
            var result = await original;
            foreach (var owner in owners) await RefreshTimer(owner);
            return result;
        }
    }

    [HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardChangedPiles))]
    private static class RefreshOnPileChange
    {
        private static void Postfix(CardModel card, ICombatState? combatState, PileType oldPile, ref Task __result)
        {
            if (combatState is null) return;
            if (card is OnATimer) __result = RefreshAfterMove(__result, card);
            else if (card is LessonsOfThePast lessons && oldPile != PileType.Discard
                && card.Pile?.Type == PileType.Discard)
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
