using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;

namespace Chronoskimmer.ChronoskimmerCode.Powers;

// Delayed damage resolves after the enemy turn's native end-of-turn effects, including the
// Intangible duration tick. The forecast predicts the state at that moment.
internal static class DelayedIntangible
{
    [HarmonyPatch(typeof(IntangiblePower), nameof(IntangiblePower.ModifyDamageCap))]
    private static class ForecastAfterTick
    {
        private static void Postfix(IntangiblePower __instance, Creature? target, CardModel? cardSource,
            CardPlay? cardPlay, ref decimal __result)
        {
            // The last stack of Intangible expires before the Delayed damage lands, unless it was
            // gained this turn and skips its next duration tick.
            if (target == __instance.Owner && target.IsEnemy && __instance.Amount == 1
                && !__instance.SkipNextDurationTick
                && DelayedDamagePower.ForecastAfterIntangible(target, cardSource, cardPlay))
                __result = decimal.MaxValue;
        }
    }
}
