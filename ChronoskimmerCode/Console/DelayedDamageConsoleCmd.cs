using Chronoskimmer.ChronoskimmerCode.Powers;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.DevConsole;
using MegaCrit.Sts2.Core.DevConsole.ConsoleCommands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;

namespace Chronoskimmer.ChronoskimmerCode.Console;

public sealed class DelayedDamageConsoleCmd : AbstractConsoleCmd
{
    public override string CmdName => "chronoskimmer_delayed_damage";
    public override string Args => "<amount:int> [target-index:int]";
    public override string Description => "Queue Delayed damage for all enemies or the indexed combat creature.";
    public override bool IsNetworked => true;

    public override CmdResult Process(Player? issuingPlayer, string[] args)
    {
        if (issuingPlayer?.Creature.CombatState is not { } combat || !CombatManager.Instance.IsInProgress)
            return new CmdResult(false, "This command requires an active combat.");
        if (args.Length is < 1 or > 2 || !int.TryParse(args[0], out int damage) || damage < 1)
            return new CmdResult(false, $"Usage: {CmdName} {Args}. Amount must be positive.");

        IReadOnlyList<Creature> targets = combat.HittableEnemies.ToArray();
        if (args.Length == 2)
        {
            if (!int.TryParse(args[1], out int index) || index < 0 || index >= combat.Creatures.Count)
                return new CmdResult(false, $"Target index must be between 0 and {combat.Creatures.Count - 1}.");
            targets = [combat.Creatures[index]];
        }

        var hittable = targets.Where(target => target.IsHittable).ToArray();
        if (hittable.Length == 0) return new CmdResult(false, "No eligible targets.");
        return new CmdResult(Queue(issuingPlayer, hittable, damage), true, $"Queued {damage} Delayed damage.");
    }

    private static async Task Queue(Player player, IEnumerable<Creature> targets, int damage)
    {
        var context = new ThrowingPlayerChoiceContext();
        foreach (var target in targets)
            await DelayedDamagePower.AddSnapshot(context, target,
                new DelayedAttack(null, damage, 1, null, IsAttack: false, DebugOwner: player));
    }
}
