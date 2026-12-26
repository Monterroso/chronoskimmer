using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace Chronoskimmer.ChronoskimmerCode.Potions;

// Playtest 24 brought Temporal Flex back, so its saved potions are kept (see TemporalFlexReplacement).
// Playtest 23 renamed Liquid Luck's ID to match its name, Vision Extract.
[HarmonyPatch(typeof(Player), nameof(Player.FromSerializable))]
internal static class PotionSaveMigration
{
    private static void Prefix(SerializablePlayer save)
    {
        foreach (var potion in save.Potions)
            potion.Id = potion.Id?.Entry switch
            {
                "CHRONOSKIMMER-LIQUID_LUCK" => ModelDb.Potion<VisionExtract>().Id,
                _ => potion.Id
            };
    }
}
