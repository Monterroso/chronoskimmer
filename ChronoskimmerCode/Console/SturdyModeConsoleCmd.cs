using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.DevConsole;
using MegaCrit.Sts2.Core.DevConsole.ConsoleCommands;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;

namespace Chronoskimmer.ChronoskimmerCode.Console;

// Playtest 23 debug command: sets the issuing player's HP and energy to 10000 now and at the start of every turn.
// Sending it again turns it off. Values already set are kept.
// Playtest 32-1: HP is set to 10 times the damage Now or Never deals (999990), so the player survives it. Energy stays
// at 10000.
public sealed class SturdyModeConsoleCmd : AbstractConsoleCmd
{
    internal const int Amount = 10000;
    internal const int Health = 10 * Powers.EndOfTimePower.Damage;
    private static readonly ConditionalWeakTable<Player, object> Sturdy = new();

    public override string CmdName => "chronoskimmer_sturdy_mode";
    public override string Args => "";
    public override string Description => $"Toggle setting your HP to {Health} and energy to {Amount} now and at the start of every turn.";
    public override bool IsNetworked => true;

    internal static bool IsOn(Player player) => Sturdy.TryGetValue(player, out _);

    public override CmdResult Process(Player? issuingPlayer, string[] args)
    {
        if (issuingPlayer is null) return new CmdResult(false, "This command requires a run.");
        if (IsOn(issuingPlayer))
        {
            Sturdy.Remove(issuingPlayer);
            return new CmdResult(true, "Sturdy mode off.");
        }
        Sturdy.AddOrUpdate(issuingPlayer, new object());
        return new CmdResult(Apply(issuingPlayer), true, $"Sturdy mode on: HP is set to {Health} and energy to {Amount} every turn.");
    }

    internal static async Task Apply(Player player)
    {
        if (player.Creature is not { IsAlive: true } creature) return;
        await CreatureCmd.SetMaxAndCurrentHp(creature, Health);
        if (CombatManager.Instance.IsInProgress && creature.CombatState is not null)
            await PlayerCmd.SetEnergy(Amount, player);
    }

    [HarmonyPatch(typeof(Hook), nameof(Hook.AfterPlayerTurnStart))]
    private static class EveryTurn
    {
        private static void Postfix(Player player, ref Task __result)
        {
            if (IsOn(player)) __result = After(__result, player);
        }

        private static async Task After(Task native, Player player)
        {
            await native;
            if (IsOn(player)) await Apply(player);
        }
    }
}
