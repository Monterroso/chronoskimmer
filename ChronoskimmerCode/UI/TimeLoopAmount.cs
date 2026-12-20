using Chronoskimmer.ChronoskimmerCode.Powers;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.addons.mega_text;

namespace Chronoskimmer.ChronoskimmerCode.UI;

[HarmonyPatch(typeof(NPower), "RefreshAmount")]
internal static class TimeLoopAmount
{
    private static void Postfix(NPower __instance)
    {
        if (__instance.Model is TimeLoopPower loop)
            __instance.GetNode<MegaLabel>("%AmountLabel").SetTextAutoSize($"{Math.Min(99, loop.DisplayAmount)}%");
    }
}
