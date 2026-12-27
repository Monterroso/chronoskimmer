using Chronoskimmer.ChronoskimmerCode.Cards;
using Chronoskimmer.ChronoskimmerCode.Powers;
using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Vfx.Utilities;

namespace Chronoskimmer.ChronoskimmerCode.UI;

// Playtest 26-1: when Temporal Byrd's Delayed damage resolves, it plays God Byrd's own attack effect (the
// Byrdine attack VFX and sound that GodByrdPower uses), mirrored horizontally so it reads as the time-reversed
// version of the base-game card.
internal static class TemporalByrdFx
{
    internal static void Play(DelayedAttack entry)
    {
        if (entry.Source is not TemporalByrd) return;
        try
        {
            if (NCombatRoom.Instance is not { } room || !GodotObject.IsInstanceValid(room)) return;
            Creature anchor = entry.Owner.PlayerCombatState?.GetPet<ByrdineMonster>() ?? entry.Dealer;
            SfxCmd.Play(GodByrdPower._attackSfx);
            if (NByrdineAttackVfx.Create(anchor) is not { } vfx) return;
            vfx.Scale = new Vector2(-Mathf.Abs(vfx.Scale.X), vfx.Scale.Y);
            room.CombatVfxContainer.AddChild(vfx);
            // _Ready may reset the transform from the creature, so flip again once the node is in the tree.
            if (vfx.Scale.X > 0) vfx.Scale = new Vector2(-vfx.Scale.X, vfx.Scale.Y);
        }
        catch (Exception error)
        {
            MainFile.Logger.Warn($"Could not play the Temporal Byrd effect: {error.Message}");
        }
    }
}
