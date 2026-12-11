using Chronoskimmer.ChronoskimmerCode.Cards;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;

namespace Chronoskimmer.ChronoskimmerCode.UI;

[HarmonyPatch]
internal static class KeepsakeDescription
{
    private static System.Reflection.MethodBase TargetMethod()
        => AccessTools.DeclaredMethod(typeof(CardModel), "GetDescriptionForPile",
            [typeof(PileType), AccessTools.Inner(typeof(CardModel), "DescriptionPreviewType"),
             typeof(MegaCrit.Sts2.Core.Entities.Creatures.Creature)]);

    private static readonly Func<CardKeyword, string> KeywordText =
        AccessTools.MethodDelegate<Func<CardKeyword, string>>(AccessTools.DeclaredMethod(
            AccessTools.TypeByName("MegaCrit.Sts2.Core.Entities.Cards.CardKeywordExtensions"), "GetCardText"));

    private static void Postfix(CardModel __instance, ref string __result)
    {
        if (__instance is not Keepsake) return;
        var keywordLines = __instance.Keywords.Select(KeywordText).ToHashSet(StringComparer.Ordinal);
        var lines = __result.Split('\n');
        var keywords = lines.Where(keywordLines.Contains).ToArray();
        if (keywords.Length > 1)
            __result = string.Join(' ', keywords) + "\n" + string.Join('\n', lines.Where(line => !keywordLines.Contains(line)));
    }
}
