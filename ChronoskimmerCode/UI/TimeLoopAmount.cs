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
            // Playtest 26: Reverberations' icon always shows the fraction (1/3, 3/3, 6/3).
            // Playtest 32: it counts ninths, and shows thirds when it can, otherwise ninths (4/9, 7/9).
            AllInTheirHeadsPower reverberations => AllInTheirHeadsPower.Fraction(reverberations.Amount),
            _ => null
        };
        if (text is not null) __instance.GetNode<MegaLabel>("%AmountLabel").SetTextAutoSize(text);
    }
}
