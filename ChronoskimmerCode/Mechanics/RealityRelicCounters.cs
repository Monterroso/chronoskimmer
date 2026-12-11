using Chronoskimmer.ChronoskimmerCode.Relics;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Relics;

namespace Chronoskimmer.ChronoskimmerCode.Mechanics;

internal static class RealityRelicCounters
{
    private static readonly IReadOnlyDictionary<Type, (string Property, string Threshold)> Counters =
        new Dictionary<Type, (string, string)>
        {
            [typeof(PenNib)] = (nameof(PenNib.AttacksPlayed), ""),
            [typeof(Nunchaku)] = (nameof(Nunchaku.AttacksPlayed), "Cards"),
            [typeof(HappyFlower)] = (nameof(HappyFlower.TurnsSeen), "Turns"),
            [typeof(Shuriken)] = ("AttacksPlayedThisTurn", "Cards"),
            [typeof(Kunai)] = ("AttacksPlayedThisTurn", "Cards"),
            [typeof(OrnamentalFan)] = ("AttacksPlayedThisTurn", "Cards"),
            [typeof(LetterOpener)] = ("SkillsPlayedThisTurn", "Cards")
        };

    internal static bool TryGet(RelicModel relic, out Action<int>? change, out int maximum)
    {
        change = null;
        maximum = 0;
        if (!relic.ShowCounter) return false;
        if (relic is DrawPileRelic edge)
        {
            change = edge.ChangeCharges;
            maximum = edge.MaximumCharges;
            return true;
        }
        if (!Counters.TryGetValue(relic.GetType(), out var spec)) return false;
        var property = AccessTools.Property(relic.GetType(), spec.Property);
        if (property?.GetSetMethod(nonPublic: true) is not { } setter || property.PropertyType != typeof(int)) return false;
        int period = spec.Threshold.Length == 0 ? 10 : relic.DynamicVars[spec.Threshold].IntValue;
        maximum = Math.Max(0, period - 1);
        change = delta =>
        {
            int value = (int)property.GetValue(relic)!;
            // Update the real counter through the relic's own setter so its effects
            // and the inventory amount label continue to agree.
            setter.Invoke(relic, [Math.Max(0, value + delta)]);
        };
        return true;
    }
}
