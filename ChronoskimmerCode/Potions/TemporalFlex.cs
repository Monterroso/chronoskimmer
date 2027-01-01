using BaseLib.Utils.Attributes;
using Chronoskimmer.ChronoskimmerCode.Character;
using Chronoskimmer.ChronoskimmerCode.Powers;
using Chronoskimmer.ChronoskimmerCode.UI;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Potions;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Nodes.Potions;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace Chronoskimmer.ChronoskimmerCode.Potions;

// Playtest 24 brought Temporal Flex back (removed in playtest 20). It replaces the Flex Potion for the
// Chronoskimmer only. Its Strength lasts until the start of the next turn instead of the end of this one, so the
// Strength still counts when the Delayed damage it boosted is dealt. The sprite is the Flex Potion's, inverted.
[CustomID("CHRONOSKIMMER-TEMPORAL_FLEX")]
public sealed class TemporalFlex : ChronoskimmerPotion
{
    public override PotionRarity Rarity => PotionRarity.Common;
    public override PotionUsage Usage => PotionUsage.CombatOnly;
    public override TargetType TargetType => TargetType.AnyPlayer;
    protected override IEnumerable<DynamicVar> CanonicalVars => [new PowerVar<StrengthPower>(5)];
    public override IEnumerable<IHoverTip> ExtraHoverTips => [HoverTipFactory.FromPower<StrengthPower>()];
    public override string? CustomPackedImagePath => ModelDb.Potion<FlexPotion>().PackedImagePath;
    public override string? CustomPackedOutlinePath => ModelDb.Potion<FlexPotion>().PackedOutlinePath;

    protected override Task OnUse(PlayerChoiceContext context, Creature? target)
    {
        AssertValidForTargetedPotion(target);
        return PowerCmd.Apply<TemporalFlexPower>(context, target, DynamicVars.Strength.BaseValue, Owner.Creature, null);
    }
}

[CustomID("CHRONOSKIMMER-TEMPORAL_FLEX_POWER")]
public sealed class TemporalFlexPower : ChronoskimmerBuff
{
    // Flex Potion's own power icon, inverted like the potion (see TemporalFlexReplacement).
    public override string CustomPackedIconPath => ModelDb.Power<FlexPotionPower>().PackedIconPath;
    public override string CustomBigIconPath => ModelDb.Power<FlexPotionPower>().BigIconPath;

    public override Task BeforeApplied(Creature target, decimal amount, Creature? applier, CardModel? cardSource)
        => PowerCmd.Apply<StrengthPower>(new ThrowingPlayerChoiceContext(), target, amount, applier, cardSource, silent: true);

    public override Task AfterPowerAmountChanged(PlayerChoiceContext context, PowerModel power, decimal amount,
        Creature? applier, CardModel? cardSource)
        => power == this && amount != Amount
            ? PowerCmd.Apply<StrengthPower>(context, Owner, amount, applier, cardSource, silent: true)
            : Task.CompletedTask;

    public override async Task AfterPlayerTurnStartEarly(PlayerChoiceContext context, Player player)
    {
        if (player.Creature != Owner) return;
        int amount = Amount;
        Flash();
        await PowerCmd.Remove(this);
        await PowerCmd.Apply<StrengthPower>(context, Owner, -amount, Owner, null, silent: true);
    }
}

internal static class TemporalFlexReplacement
{
    [HarmonyPatch(typeof(PotionFactory), nameof(PotionFactory.GetPotionOptions))]
    private static class FilterPool
    {
        private static void Postfix(Player player, ref IEnumerable<PotionModel> __result)
        {
            if (player.Character is ChronoskimmerCharacter) __result = __result.Where(potion => potion is not FlexPotion);
        }
    }

    [HarmonyPatch(typeof(PotionCmd), nameof(PotionCmd.TryToProcure), [typeof(PotionModel), typeof(Player), typeof(int)])]
    private static class ReplaceDirectGrant
    {
        private static void Prefix(Player player, ref PotionModel potion)
        {
            if (player.Character is ChronoskimmerCharacter && potion is FlexPotion)
                potion = ModelDb.Potion<TemporalFlex>().ToMutable();
        }
    }

    // Chronoskimmer runs saved while Temporal Flex was gone hold Flex Potions: they become Temporal Flex again.
    [HarmonyPatch(typeof(Player), nameof(Player.FromSerializable))]
    private static class MigrateInventory
    {
        private static void Prefix(SerializablePlayer save)
        {
            if (save.CharacterId?.Entry != "CHRONOSKIMMER-CHRONOSKIMMER") return;
            foreach (var potion in save.Potions)
                if (potion.Id?.Entry == "FLEX_POTION") potion.Id = ModelDb.Potion<TemporalFlex>().Id;
        }
    }

    [HarmonyPatch(typeof(PotionModel), nameof(PotionModel.Image), MethodType.Getter)]
    private static class InvertImage
    {
        private static void Postfix(PotionModel __instance, ref Texture2D __result)
        {
            if (__instance is TemporalFlex) __result = InvertedTextures.Invert(__result, false)!;
        }
    }

    // Playtest 32-1: the potion bar still showed the Flex Potion's own sprite. The patch on PotionModel.Image doesn't
    // reach the potion node, probably because the short getter is inlined where the node reads it. The potion node
    // is now given the inverted sprite itself after it loads its images.
    [HarmonyPatch(typeof(NPotion), nameof(NPotion.Reload))]
    private static class InvertPotionNode
    {
        private static void Postfix(NPotion __instance) => Apply(__instance);
    }

    [HarmonyPatch(typeof(NPotion), nameof(NPotion._Ready))]
    private static class InvertPotionNodeOnReady
    {
        private static void Postfix(NPotion __instance) => Apply(__instance);
    }

    private static void Apply(NPotion node)
    {
        try
        {
            if (node.Model is not TemporalFlex || node.Image is not { } image || !GodotObject.IsInstanceValid(image)) return;
            var source = ResourceLoader.Load<Texture2D>(ModelDb.Potion<FlexPotion>().ImagePath);
            if (InvertedTextures.Invert(source, false) is { } inverted && image.Texture != inverted) image.Texture = inverted;
        }
        catch (Exception error)
        {
            MainFile.Logger.Warn($"Could not show Temporal Flex's sprite in the potion bar: {error.Message}");
        }
    }

    [HarmonyPatch(typeof(PotionModel), nameof(PotionModel.LargeImage), MethodType.Getter)]
    private static class InvertLargeImage
    {
        private static void Postfix(PotionModel __instance, ref Texture2D __result)
        {
            if (__instance is TemporalFlex) __result = InvertedTextures.Invert(__result, false)!;
        }
    }

    [HarmonyPatch(typeof(PowerModel), nameof(PowerModel.Icon), MethodType.Getter)]
    private static class InvertIcon
    {
        private static void Postfix(PowerModel __instance, ref Texture2D __result)
        {
            if (__instance is TemporalFlexPower) __result = InvertedTextures.Invert(__result, false)!;
        }
    }

    [HarmonyPatch(typeof(PowerModel), nameof(PowerModel.BigIcon), MethodType.Getter)]
    private static class InvertBigIcon
    {
        private static void Postfix(PowerModel __instance, ref Texture2D __result)
        {
            if (__instance is TemporalFlexPower) __result = InvertedTextures.Invert(__result, false)!;
        }
    }
}
