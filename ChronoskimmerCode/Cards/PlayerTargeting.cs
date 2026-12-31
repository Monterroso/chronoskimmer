using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Combat;

namespace Chronoskimmer.ChronoskimmerCode.Cards;

// Playtest 28-1: multiplayer cards that say "ally" (Improvise and The Other You, the game's AnyAlly targeting) only
// target another player, never the one playing them. Reverse Time already chooses among the other players.
// Protect says "player": it can target any living player, its owner included.
// Both the play check (CardModel.IsValidTarget) and the targeting arrow's hover check
// (NTargetManager.AllowedToTargetCreature) follow this, as they do for Superposition's self-targeting.
internal static class PlayerTargeting
{
    private static CardModel? _targeting;

    // null keeps the game's answer.
    private static bool? Allowed(CardModel? card, Creature? target)
    {
        if (card is not ChronoskimmerCard || target is null) return null;
        if (card.TargetType == TargetType.AnyAlly && target == card.Owner?.Creature) return false;
        if (card is Protect && target.Player is not null && target.IsAlive) return true;
        return null;
    }

    [HarmonyPatch(typeof(CardModel), nameof(CardModel.IsValidTarget))]
    private static class ValidTarget
    {
        private static void Postfix(CardModel __instance, Creature? target, ref bool __result)
        {
            if (Allowed(__instance, target) is { } allowed) __result = allowed;
        }
    }

    [HarmonyPatch(typeof(NTargetManager), nameof(NTargetManager.AllowedToTargetCreature))]
    private static class HoverTarget
    {
        private static void Postfix(Creature creature, ref bool __result)
        {
            if (Allowed(_targeting, creature) is { } allowed) __result = allowed;
        }
    }

    [HarmonyPatch(typeof(NMouseCardPlay), "SingleCreatureTargeting")]
    private static class TrackMouseTargeting
    {
        private static void Prefix(NCardPlay __instance) => _targeting = __instance.Card;
    }

    [HarmonyPatch(typeof(NControllerCardPlay), "SingleCreatureTargeting")]
    private static class TrackControllerTargeting
    {
        private static void Prefix(NCardPlay __instance) => _targeting = __instance.Card;
    }

    [HarmonyPatch(typeof(NCardPlay), "Cleanup")]
    private static class StopTracking
    {
        private static void Postfix() => _targeting = null;
    }
}
