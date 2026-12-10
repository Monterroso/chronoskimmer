using BaseLib.Patches.Content;
using MegaCrit.Sts2.Core.Entities.Cards;

namespace Chronoskimmer.ChronoskimmerCode.Mechanics;

public static class ChronoskimmerKeywords
{
    [CustomEnum, KeywordProperties(AutoKeywordPosition.Before)]
    public static CardKeyword Buried;
    [CustomEnum] public static CardKeyword Scry;
    [CustomEnum] public static CardKeyword DelayedDamage;
    [CustomEnum] public static CardKeyword DelayedBlock;
    [CustomEnum] public static CardKeyword Discover;
}
