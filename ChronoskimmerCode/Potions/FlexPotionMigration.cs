using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Potions;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace Chronoskimmer.ChronoskimmerCode.Potions;

// Playtest 20 restored the regular Flex Potion. Runs saved with Temporal Flex get Flex Potions back.
[HarmonyPatch(typeof(Player), nameof(Player.FromSerializable))]
internal static class FlexPotionMigration
{
    private static void Prefix(SerializablePlayer save)
    {
        foreach (var potion in save.Potions)
            if (potion.Id?.Entry == "CHRONOSKIMMER-TEMPORAL_FLEX") potion.Id = ModelDb.Potion<FlexPotion>().Id;
    }
}
