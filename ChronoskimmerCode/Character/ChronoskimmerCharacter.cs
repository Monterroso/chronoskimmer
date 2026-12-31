using BaseLib.Abstracts;
using BaseLib.Utils.NodeFactories;
using Chronoskimmer.ChronoskimmerCode.Extensions;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Characters;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using Chronoskimmer.ChronoskimmerCode.Cards;
using Chronoskimmer.ChronoskimmerCode.Relics;
using BaseLib.Utils.Attributes;

namespace Chronoskimmer.ChronoskimmerCode.Character;

[CustomID("CHRONOSKIMMER-CHRONOSKIMMER")]
public class ChronoskimmerCharacter : PlaceholderCharacterModel
{
    public const string CharacterId = "Chronoskimmer";

    public static readonly Color Color = new("00ffab");

    public override Color NameColor => Color;
    public override Color MapDrawingColor => Color;
    public override Color EnergyLabelOutlineColor => new("00804a");
    public override CharacterGender Gender => CharacterGender.Neutral;
    public override int StartingHp => 75;
    public override int StartingGold => 99;

    public override IEnumerable<CardModel> StartingDeck => [
        ModelDb.Card<ChronoskimmerStrike>(),
        ModelDb.Card<ChronoskimmerStrike>(),
        ModelDb.Card<ChronoskimmerStrike>(),
        ModelDb.Card<ChronoskimmerStrike>(),
        ModelDb.Card<ChronoskimmerStrike>(),
        ModelDb.Card<ChronoskimmerDefend>(),
        ModelDb.Card<ChronoskimmerDefend>(),
        ModelDb.Card<ChronoskimmerDefend>(),
        ModelDb.Card<ChronoskimmerDefend>(),
        ModelDb.Card<ChronoskimmerDefend>(),
        ModelDb.Card<FutureStrike>(),
        ModelDb.Card<ThirdEye>()
    ];

    public override IReadOnlyList<RelicModel> StartingRelics =>
    [
        ModelDb.Relic<SandsOfTime>()
    ];

    public override CardPoolModel CardPool => ModelDb.CardPool<ChronoskimmerCardPool>();
    public override RelicPoolModel RelicPool => ModelDb.RelicPool<ChronoskimmerRelicPool>();
    public override PotionPoolModel PotionPool => ModelDb.PotionPool<ChronoskimmerPotionPool>();

    // Playtest 29-1: not the placeholder's Ironclad attack sound, which played over the mod's hit sounds. The game
    // plays this name as nothing (UI.AttackSounds).
    public override string CustomAttackSfx => UI.AttackSounds.SilentAttackSfx;

    /*  PlaceholderCharacterModel will utilize placeholder basegame assets for most of your character assets until you
        override all the other methods that define those assets.
        These are just some of the simplest assets, given some placeholders to differentiate your character with.
        You don't have to, but you're suggested to rename these images. */
    public override Control CustomIcon
    {
        get
        {
            var icon = NodeFactory<Control>.CreateFromResource(CustomIconTexturePath);
            icon.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            return icon;
        }
    }
    public override string CustomEnergyCounterPath => $"{MainFile.ResPath}/scenes/energy_counter.tscn";
    public override string CustomIconTexturePath => "chronoskimmer-icon.png".CharacterUiPath();
    public override string CustomCharacterSelectIconPath => "character-portrait.png".CharacterUiPath();
    public override string CustomCharacterSelectLockedIconPath => "char_select_char_name_locked.png".CharacterUiPath();
    public override string CustomMapMarkerPath => "map_marker_char_name.png".CharacterUiPath();

    [HarmonyPatch(typeof(CharacterModel), nameof(CharacterModel.IconOutlineTexture), MethodType.Getter)]
    private static class CharacterIconOutline
    {
        private static bool Prefix(CharacterModel __instance, ref Texture2D __result)
        {
            if (__instance is not ChronoskimmerCharacter) return true;
            __result = GD.Load<Texture2D>("chronoskimmer-icon-outline.png".CharacterUiPath());
            return false;
        }
    }

    [HarmonyPatch(typeof(NEnergyCounter), nameof(NEnergyCounter._Process))]
    private static class ReverseInnerEnergy
    {
        private static void Postfix(double delta, Player ____player, Control ____rotationLayers)
        {
            if (____player.Character is not ChronoskimmerCharacter
                || ____player.PlayerCombatState is not { } combat
                || ____rotationLayers.GetNodeOrNull<Control>("Energy2") is not { } inner) return;
            float degreesPerSecond = combat.Energy == 0 ? 5 : 30;
            inner.RotationDegrees -= 2 * degreesPerSecond * (float)delta;
        }
    }
}
