using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;

namespace Chronoskimmer.ChronoskimmerCode.Powers;

internal static class DelayedVigor
{
    private sealed record Snapshot(decimal Bonus);
    private static readonly ConditionalWeakTable<CardPlay, Snapshot> Plays = new();

    internal static async Task<DelayedAttack> Capture(PlayerChoiceContext context, DelayedAttack entry)
    {
        if (!entry.IsAttack || entry.FixedAmount || entry.Source is not { } card || entry.Play is not { } play)
            return entry;
        // Hybrid attacks may already have applied and spent Vigor on their immediate hit.
        if (Plays.TryGetValue(play, out var saved)) return entry with { VigorBonus = saved.Bonus };
        var power = entry.Dealer.GetPower<VigorPower>();
        decimal bonus = power?.ModifyDamageAdditive(null, entry.DamagePerHit, entry.Props, entry.Dealer, card, play) ?? 0;
        Plays.Add(play, new Snapshot(bonus));
        if (power is not null && bonus > 0)
            await PowerCmd.ModifyAmount(context, power, -bonus, entry.Dealer, card);
        return entry with { VigorBonus = bonus };
    }

    [HarmonyPatch(typeof(VigorPower), nameof(VigorPower.BeforeAttack))]
    private static class CaptureNativeAttack
    {
        private static bool Prefix(AttackCommand command)
            => !DelayedDamagePower.IsQueuedSource(command.ModelSource as CardModel, command.CardPlay);

        private static void Postfix(VigorPower __instance, AttackCommand command)
        {
            if (command.ModelSource is not CardModel { Type: CardType.Attack } card
                || command.CardPlay is not { } play || DelayedDamagePower.IsQueuedSource(card, play)
                || command.Attacker != __instance.Owner || Plays.TryGetValue(play, out _)) return;
            decimal bonus = __instance.ModifyDamageAdditive(null, 0, command.DamageProps, command.Attacker, card, play);
            if (bonus > 0) Plays.Add(play, new Snapshot(bonus));
        }
    }

    [HarmonyPatch(typeof(VigorPower), nameof(VigorPower.ModifyDamageAdditive))]
    private static class ExcludeLiveVigorFromQueuedHits
    {
        private static bool Prefix(Creature? target, CardModel? cardSource, CardPlay? cardPlay, ref decimal __result)
        {
            if (!DelayedDamagePower.IsQueuedSource(cardSource, cardPlay)
                || !DelayedDamagePower.MatchingDamage(target, cardSource, cardPlay)) return true;
            __result = 0;
            return false;
        }
    }
}
