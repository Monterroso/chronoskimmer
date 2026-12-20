using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;

namespace Chronoskimmer.ChronoskimmerCode.Powers;

// Store one decision per play. Hybrid cards can spend the charge with their immediate hit
// before they queue their delayed hit. Pure delayed attacks spend it when they queue.
internal static class DelayedGigantification
{
    private sealed record Snapshot(decimal Factor);
    private static readonly ConditionalWeakTable<CardPlay, Snapshot> Plays = new();

    internal static async Task<DelayedAttack> Capture(DelayedAttack entry)
    {
        if (!entry.IsAttack || entry.FixedAmount || entry.Source is not { } card || entry.Play is not { } play)
            return entry;
        if (Plays.TryGetValue(play, out var saved)) return entry with { GigantificationFactor = saved.Factor };

        var power = entry.Dealer.GetPower<GigantificationPower>();
        decimal factor = power?.ModifyDamageMultiplicative(null, entry.DamagePerHit, entry.Props,
            entry.Dealer, card, play) ?? 1m;
        Plays.Add(play, new Snapshot(factor));
        if (power is not null && factor > 1m) await PowerCmd.Decrement(power);
        return entry with { GigantificationFactor = factor };
    }

    [HarmonyPatch(typeof(GigantificationPower), nameof(GigantificationPower.BeforeAttack))]
    private static class CaptureNativeAttack
    {
        private static bool Prefix(AttackCommand command)
            => !DelayedDamagePower.IsQueuedSource(command.ModelSource as CardModel, command.CardPlay);

        private static void Postfix(GigantificationPower __instance, AttackCommand command)
        {
            if (command.ModelSource is not CardModel { Type: CardType.Attack } card
                || command.CardPlay is not { } play || DelayedDamagePower.IsQueuedSource(card, play)
                || card.Owner.Creature != __instance.Owner || Plays.TryGetValue(play, out _)) return;
            decimal factor = __instance.ModifyDamageMultiplicative(null, 0, command.DamageProps,
                command.Attacker, card, play);
            if (factor > 1m) Plays.Add(play, new Snapshot(factor));
        }
    }

    [HarmonyPatch(typeof(GigantificationPower), nameof(GigantificationPower.ModifyDamageMultiplicative))]
    private static class ExcludeLiveChargeFromQueuedHits
    {
        private static bool Prefix(Creature? target, CardModel? cardSource, CardPlay? cardPlay, ref decimal __result)
        {
            if (!DelayedDamagePower.IsQueuedSource(cardSource, cardPlay)
                || !DelayedDamagePower.MatchingDamage(target, cardSource, cardPlay)) return true;
            __result = 1m;
            return false;
        }
    }
}
