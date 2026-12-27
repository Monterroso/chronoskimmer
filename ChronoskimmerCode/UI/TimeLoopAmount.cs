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
        string? text = __instance.Model switch
        {
            TimeLoopPower loop => $"{loop.DisplayAmount}%",
            // Playtest 26: Reverberations counts thirds, so its icon always shows the fraction (1/3, 3/3, 6/3).
            AllInTheirHeadsPower reverberations => $"{reverberations.Amount}/3",
            _ => null
        };
        if (text is not null) __instance.GetNode<MegaLabel>("%AmountLabel").SetTextAutoSize(text);
    }
}
