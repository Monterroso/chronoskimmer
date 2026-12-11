using Chronoskimmer.ChronoskimmerCode.Cards;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace Chronoskimmer.ChronoskimmerCode.Mechanics;

[HarmonyPatch(typeof(CardModel), nameof(CardModel.FromSerializable))]
internal static class CardSaveMigration
{
    private static void Prefix(SerializableCard save)
    {
        save.Id = save.Id?.Entry switch
        {
            "CHRONOSKIMMER-VIVVID_VISIONS" => ModelDb.Card<VividVisions>().Id,
            "CHRONOSKIMMER-TEMPORAL_RESEARCH" => ModelDb.Card<Chronology>().Id,
            "CHRONOSKIMMER-FOREIGN_INFLUENCE" => ModelDb.Card<GlimpseChaos>().Id,
            "CHRONOSKIMMER-IMPROVISED_WEAPON" => ModelDb.Card<TemporalWeapon>().Id,
            "CHRONOSKIMMER-FLOW_OF_TIME" => ModelDb.Card<MomentaryInsight>().Id,
            "CHRONOSKIMMER-EPIPHANY" => ModelDb.Card<Inspiration>().Id,
            "CHRONOSKIMMER-CHEAT_DEATH" => ModelDb.Card<Epiphany>().Id,
            "CHRONOSKIMMER-MULTIPLE_TIMELINES" => ModelDb.Card<CrossingTimelines>().Id,
            "CHRONOSKIMMER-BLASPHEMOUS_DIVINITY" => ModelDb.Card<EndOfTimes>().Id,
            _ => save.Id
        };
    }
}
