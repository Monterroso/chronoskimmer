using System.Reflection;
using Chronoskimmer.ChronoskimmerCode.Powers;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;

namespace Chronoskimmer.ChronoskimmerCode.Mechanics;

// Curl Up reacts when the attacking card finishes being played, and Skittish reacts to the
// attack command. Delayed attack damage lands long after either, so each delayed attack hit
// lets them react the way they would to the original attack.
internal static class DelayedAttackReactions
{
    private static readonly Type? CurlUpData = AccessTools.Inner(typeof(CurlUpPower), "Data");
    private static readonly FieldInfo? PlayedCard = CurlUpData is null ? null : AccessTools.Field(CurlUpData, "playedCard");
    private static readonly MethodInfo? CurlUpInternalData = CurlUpData is null ? null
        : AccessTools.Method(typeof(PowerModel), "GetInternalData")?.MakeGenericMethod(CurlUpData);
    private static readonly MethodInfo? SetSkittishBlock =
        AccessTools.PropertySetter(typeof(SkittishPower), nameof(SkittishPower.HasGainedBlockThisTurn));
    private static readonly FieldInfo? SkittishSound = AccessTools.Field(typeof(SkittishPower), "_extendSfx");

    internal static async Task Apply(PlayerChoiceContext context, DelayedAttack entry, IReadOnlyCollection<DamageResult> results)
    {
        if (!entry.IsAttack || results.Count == 0) return;
        foreach (var target in results.Select(result => result.Receiver).Distinct().ToArray())
        {
            if (!target.IsAlive) continue;
            var hits = results.Where(result => result.Receiver == target).ToArray();
            await CurlUp(context, target, entry, hits);
            await Skittish(target, hits);
        }
    }

    private static async Task CurlUp(PlayerChoiceContext context, Creature target, DelayedAttack entry, DamageResult[] hits)
    {
        if (target.GetPower<CurlUpPower>() is not { } power || entry.Source is not { } card
            || !hits.Any(hit => hit.UnblockedDamage > 0 && !hit.WasTargetKilled)) return;
        try
        {
            if (CurlUpInternalData?.Invoke(power, null) is { } data && PlayedCard is not null
                && PlayedCard.GetValue(data) is null)
                PlayedCard.SetValue(data, card);
            var play = entry.Play ?? new CardPlay
            {
                Card = card, Player = entry.Owner, Target = target, IsAutoPlay = true, PlayIndex = 0, PlayCount = 1,
                Resources = default!, ResultPile = card.Pile?.Type ?? PileType.Discard
            };
            await power.AfterCardPlayed(context, play);
        }
        catch (Exception error)
        {
            MainFile.Logger.Warn($"Curl Up could not react to Delayed damage: {error.Message}");
        }
    }

    private static async Task Skittish(Creature target, DamageResult[] hits)
    {
        if (target.GetPower<SkittishPower>() is not { } power || power.HasGainedBlockThisTurn
            || !hits.Any(hit => hit.UnblockedDamage + hit.BlockedDamage > 0) || SetSkittishBlock is null) return;
        SetSkittishBlock.Invoke(power, [true]);
        power.Flash();
        if (SkittishSound?.GetValue(power) is string sound && sound.Length > 0) SfxCmd.Play(sound);
        await CreatureCmd.GainBlock(target, power.Amount, ValueProp.Unpowered, null);
    }
}
