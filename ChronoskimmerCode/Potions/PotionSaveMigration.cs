using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Potions;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace Chronoskimmer.ChronoskimmerCode.Potions;

// Playtest 20 restored the regular Flex Potion. Runs saved with Temporal Flex get Flex Potions back.
// Playtest 23 renamed Liquid Luck's ID to match its name, Vision Extract.
[HarmonyPatch(typeof(Player), nameof(Player.FromSerializable))]
internal static class PotionSaveMigration
{
    private static void Prefix(SerializablePlayer save)
    {
        foreach (var potion in save.Potions)
            potion.Id = potion.Id?.Entry switch
            {
                "CHRONOSKIMMER-TEMPORAL_FLEX" => ModelDb.Potion<FlexPotion>().Id,
                "CHRONOSKIMMER-LIQUID_LUCK" => ModelDb.Potion<VisionExtract>().Id,
                _ => potion.Id
            };
    }
}
