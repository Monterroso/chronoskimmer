using BaseLib.Utils;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Runs;

namespace Chronoskimmer.ChronoskimmerCode.UI;

internal static class CombatChoice
{
    public static async Task<List<int>> SelectMany(PlayerChoiceContext context, Player player, Func<Task<List<int>>> show)
    {
        var synchronizer = RunManager.Instance.PlayerChoiceSynchronizer;
        uint id = synchronizer.ReserveChoiceId(player);
        await context.SignalPlayerChoiceBegunCompatibility(player, PlayerChoiceOptions.None);
        try
        {
            if (LocalContext.IsMe(player) && RunManager.Instance.NetService.Type != NetGameType.Replay)
            {
                var result = await show();
                synchronizer.SyncLocalChoice(player, id, PlayerChoiceResult.FromIndexes(result));
                return result;
            }
            return (await synchronizer.WaitForRemoteChoice(player, id)).AsIndexes();
        }
        finally { await context.SignalPlayerChoiceEnded(); }
    }
}
