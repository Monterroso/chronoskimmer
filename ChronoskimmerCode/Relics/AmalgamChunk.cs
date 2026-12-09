using BaseLib.Utils.Attributes;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;

namespace Chronoskimmer.ChronoskimmerCode.Relics;

[CustomID("CHRONOSKIMMER-AMALGAM_CHUNK")]
public sealed class AmalgamChunk : ChronoskimmerRelic
{
    private bool _used;
    public override RelicRarity Rarity => RelicRarity.Uncommon;

    public override Task BeforeCombatStart()
    {
        _used = false;
        Status = RelicStatus.Normal;
        return Task.CompletedTask;
    }

    public override async Task BeforeDamageReceived(PlayerChoiceContext context, Creature target, decimal amount,
        ValueProp props, Creature? dealer, CardModel? source)
    {
        if (_used || target != Owner.Creature || amount <= target.Block || target.GetPower<BlockNextTurnPower>() is not { } power)
            return;
        _used = true;
        Flash();
        Status = RelicStatus.Disabled;
        int pending = power.Amount;
        await PowerCmd.Remove(power);
        await CreatureCmd.GainBlock(target, pending, ValueProp.Unpowered, null);
    }
}
