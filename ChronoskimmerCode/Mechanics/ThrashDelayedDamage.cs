using System.Reflection;
using System.Runtime.CompilerServices;
using Chronoskimmer.ChronoskimmerCode.Cards;
using Chronoskimmer.ChronoskimmerCode.Powers;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;

namespace Chronoskimmer.ChronoskimmerCode.Mechanics;

internal static class ThrashDelayedDamage
{
    private sealed class Bonus
    {
        internal int PerHit;
    }

    private sealed class Play(Thrash card, PlayerChoiceContext context)
    {
        internal Thrash Card { get; } = card;
        internal PlayerChoiceContext Context { get; } = context;
        internal int PreviousDamage { get; } = Bonuses.TryGetValue(card, out var bonus) ? bonus.PerHit : 0;
        internal bool PickedAttack { get; set; }
    }

    private static readonly ConditionalWeakTable<Thrash, Bonus> Bonuses = new();
    private static readonly AsyncLocal<Play?> Current = new();

    [HarmonyPatch(typeof(Thrash), "OnPlay")]
    private static class TrackThrashPlay
    {
        private static void Prefix(Thrash __instance, PlayerChoiceContext choiceContext, out Play? __state)
        {
            __state = Current.Value;
            Current.Value = new Play(__instance, choiceContext);
        }

        private static void Postfix(CardPlay cardPlay, ref Task __result)
        {
            if (Current.Value is { PreviousDamage: > 0 } play)
                __result = QueueAfterAttack(__result, cardPlay, play);
        }

        private static void Finalizer(Play? __state) => Current.Value = __state;

        private static async Task QueueAfterAttack(Task original, CardPlay cardPlay, Play play)
        {
            await original;
            if (cardPlay.Target is not { IsHittable: true } target) return;
            await DelayedDamagePower.Enqueue(play.Context, target, play.Card,
                play.PreviousDamage, play.Card.DynamicVars.HitCount.IntValue, cardPlay);
        }
    }

    [HarmonyPatch(typeof(CardCmd), nameof(CardCmd.Exhaust))]
    private static class AbsorbExhaustedAttack
    {
        private static void Prefix(PlayerChoiceContext choiceContext, CardModel card, out Play? __state)
        {
            __state = null;
            if (Current.Value is not { PickedAttack: false } play || play.Context != choiceContext
                || card.Owner != play.Card.Owner || card.Pile?.Type != PileType.Hand || card.Type != CardType.Attack)
                return;
            play.PickedAttack = true;
            __state = play;
        }

        private static void Postfix(CardModel card, Play? __state, ref Task<CardPileAddResult?> __result)
        {
            if (__state is not { } play) return;
            int damage = card.DynamicVars.Values.OfType<DelayedDamageVar>().Sum(variable => Math.Max(0, variable.IntValue));
            if (damage > 0) __result = AddBonus(__result, play.Card, card, damage);
        }

        private static async Task<CardPileAddResult?> AddBonus(Task<CardPileAddResult?> original, Thrash thrash,
            CardModel exhausted, int damage)
        {
            var result = await original;
            if (exhausted.Pile?.Type == PileType.Exhaust) Bonuses.GetOrCreateValue(thrash).PerHit += damage;
            return result;
        }
    }

    [HarmonyPatch(typeof(Thrash), "get_ExtraHoverTips")]
    private static class ExplainDelayedKeyword
    {
        private static void Postfix(Thrash __instance, ref IEnumerable<IHoverTip> __result)
        {
            if (Bonuses.TryGetValue(__instance, out var bonus) && bonus.PerHit > 0)
                __result = __result.Append(HoverTipFactory.FromKeyword(ChronoskimmerKeywords.DelayedDamage));
        }
    }

    [HarmonyPatch]
    private static class ShowBonus
    {
        private static MethodBase TargetMethod() => AccessTools.GetDeclaredMethods(typeof(CardModel)).Single(method =>
            method.Name == nameof(CardModel.GetDescriptionForPile) && method.GetParameters().Length == 3);

        private static void Postfix(CardModel __instance, ref string __result)
        {
            if (__instance is not Thrash thrash || !Bonuses.TryGetValue(thrash, out var bonus) || bonus.PerHit <= 0) return;
            var description = new LocString("static_hover_tips", "CHRONOSKIMMER-THRASH.delayed");
            description.Add("Damage", bonus.PerHit);
            __result += "\n" + description.GetFormattedText();
        }
    }
}
