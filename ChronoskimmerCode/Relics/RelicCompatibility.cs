using System.Reflection;
using HarmonyLib;
using Chronoskimmer.ChronoskimmerCode.Character;
using Chronoskimmer.ChronoskimmerCode.Extensions;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace Chronoskimmer.ChronoskimmerCode.Relics;

internal static class RelicCompatibility
{
    [HarmonyPatch(typeof(RelicModel), nameof(RelicModel.FromSerializable))]
    private static class MigrateRelicIds
    {
        private static void Prefix(SerializableRelic save)
        {
            save.Id = save.Id?.Entry switch
            {
                "CHRONOSKIMMER-AMALGAM_CHUNK" => ModelDb.Relic<AmalgamChunk>().Id,
                "CHRONOSKIMMER-DECREPIT_MAP" => ModelDb.Relic<DecrepitMap>().Id,
                "CHRONOSKIMMER-LIGHTCONE" => ModelDb.Relic<Moondial>().Id,
                _ => save.Id
            };
        }
    }

    [HarmonyPatch]
    private static class CookieArtwork
    {
        private static IEnumerable<MethodBase> TargetMethods()
            => new[] { "PackedIconPath", "PackedIconOutlinePath", "BigIconPath" }
                .Select(name => AccessTools.PropertyGetter(typeof(RelicModel), name));

        private static void Postfix(RelicModel __instance, MethodBase __originalMethod, ref string __result)
        {
            if (__instance is not YummyCookie { IsCanonical: false } cookie
                || cookie.Owner?.Character is not ChronoskimmerCharacter) return;
            __result = (__originalMethod.Name switch
            {
                "get_BigIconPath" => "relics/big/yummy_cookie.png",
                "get_PackedIconOutlinePath" => "relics/outline/yummy_cookie.png",
                _ => "relics/yummy_cookie.png"
            }).ImagePath();
        }
    }
}
