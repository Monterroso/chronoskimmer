using Chronoskimmer.ChronoskimmerCode.Cards;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;

namespace Chronoskimmer.ChronoskimmerCode.UI;

internal static class CardStatusIcons
{
    private static bool UsesStats(CardModel card) => card is ChaosForm or LessonsOfThePast or Timescale;

    [HarmonyPatch]
    private static class DescriptionIcons
    {
        private static System.Reflection.MethodBase TargetMethod()
            => AccessTools.GetDeclaredMethods(typeof(CardModel))
                .Single(method => method.Name == nameof(CardModel.GetDescriptionForPile) && method.GetParameters().Length == 3);

        private static void Postfix(CardModel __instance, ref string __result)
        {
            if (!ChronoskimmerConfig.StatIcons || !UsesStats(__instance)) return;
            __result = ReplaceKeyword(ReplaceKeyword(__result, "Strength", "strength"), "Dexterity", "dexterity");
        }

        private static string ReplaceKeyword(string text, string keyword, string image)
        {
            string icon = $"[img=22x22]{MainFile.ResPath}/images/status/{image}.png[/img]";
            return text.Replace($"[gold]{keyword}[/gold]", icon, StringComparison.Ordinal)
                .Replace(keyword, icon, StringComparison.Ordinal);
        }
    }

    [HarmonyPatch(typeof(CardModel), nameof(CardModel.HoverTips), MethodType.Getter)]
    private static class StatTips
    {
        private static void Postfix(CardModel __instance, ref IEnumerable<IHoverTip> __result)
        {
            if (UsesStats(__instance))
                __result = IHoverTip.RemoveDupes(__result.Concat([
                    HoverTipFactory.FromPower<StrengthPower>(), HoverTipFactory.FromPower<DexterityPower>()
                ]));
        }
    }

    [HarmonyPatch(typeof(NHandCardHolder), nameof(NHandCardHolder.UpdateCard))]
    private static class HighlightEmptyDrawPile
    {
        private static void Postfix(NHandCardHolder __instance)
        {
            if (!MegaCrit.Sts2.Core.Combat.CombatManager.Instance.IsInProgress || !__instance.IsNodeReady() || __instance.CardNode is not { Model: GlimpseChaos { EmptyDrawPile: true } } visual)
                return;
            if (visual.CardHighlight is not { } highlight) return;
            highlight.Modulate = new Color("bd77ff");
            highlight.AnimShow();
        }
    }
}
