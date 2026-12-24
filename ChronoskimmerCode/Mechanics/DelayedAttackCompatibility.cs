using HarmonyLib;
using MegaCrit.Sts2.Core.Commands.Builders;

namespace Chronoskimmer.ChronoskimmerCode.Mechanics;

internal static class DelayedAttackCompatibility
{
    private const string FlakPatchOwner = "page.more_defect_animations";
    private static readonly System.Reflection.MethodInfo? ExecuteMoveNext =
        AccessTools.AsyncMoveNext(AccessTools.Method(typeof(AttackCommand), "ExecuteInternal"));

    // More Defect Animations can dispatch synthetic attacks into a failing BeforeAttack hook.
    // Check the live patch because mods can load after Chronoskimmer. Ordinary plays keep their
    // native attack pipeline. All peers use the same delayed damage path, even when they
    // have different cosmetic mods installed. The player count also covers replays.
    internal static bool UseDirectDamage(bool multiplayer) => multiplayer || (ExecuteMoveNext is not null
        && Harmony.GetPatchInfo(ExecuteMoveNext)?.Prefixes.Any(patch => patch.owner == FlakPatchOwner) == true);
}
