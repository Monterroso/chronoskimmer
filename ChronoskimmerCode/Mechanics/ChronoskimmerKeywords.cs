using BaseLib.Patches.Content;
using MegaCrit.Sts2.Core.Entities.Cards;

namespace Chronoskimmer.ChronoskimmerCode.Mechanics;

public static class ChronoskimmerKeywords
{
    [CustomEnum, KeywordProperties(AutoKeywordPosition.After)]
    public static CardKeyword Buried;
    [CustomEnum] public static CardKeyword Scry;
    [CustomEnum] public static CardKeyword Delayed;
    [CustomEnum] public static CardKeyword Discover;
    [CustomEnum, KeywordProperties(AutoKeywordPosition.Before)]
    public static CardKeyword Stance;
}
