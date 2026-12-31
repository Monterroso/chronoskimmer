using BaseLib.Utils.Attributes;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Combat;

namespace Chronoskimmer.ChronoskimmerCode.Cards;

// Playtest 27: replaces Stolen Future (saves load it as Superposition). The card targets an enemy or its owner.
// Aimed at an enemy it is an Attack and deals damage; aimed at the owner it is a Skill and gains Block.
// The game has no target type for "an enemy or yourself", so the card uses AnyEnemy and the patches below
// also let the owner be hovered and chosen. While a target is hovered, and when the card is played, the card's
// type follows the target, so hooks that count Attacks or Skills see the right type and the frame updates.
internal enum SuperpositionArt { Split, Offense, Defense }

[CustomID("CHRONOSKIMMER-SUPERPOSITION")]
public sealed class Superposition() : ChronoskimmerCard(1, CardType.Skill, CardRarity.Uncommon, TargetType.AnyEnemy)
{
    private CardType _shownType = CardType.Skill;
    public override CardType Type => _shownType;

    // Issue #97: which supplied artwork the portrait shows. Untargeted, the two are side by side (playtest 30: defense
    // on the Skill-shaped left half, offense on the Attack-shaped right half); a target picks one, shown full size.
    internal SuperpositionArt ShownArt { get; private set; } = SuperpositionArt.Split;

    protected override int DamageDisplayValue => 2;
    protected override int BlockDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(6, 9), (7, 10)];

    internal bool TargetsOwner(Creature? target) => target is not null && target == Owner.Creature;

    // Used by SuperpositionArtwork to read the native Attack frame while the card shows as a Skill.
    internal void SetTypeQuietly(CardType type) => _shownType = type;

    private void Show(CardType type, SuperpositionArt art)
    {
        if (Type == type && ShownArt == art) return;
        _shownType = type;
        ShownArt = art;
        Refresh();
    }

    internal void ShowUntargeted() => Show(CardType.Skill, SuperpositionArt.Split);

    internal void ShowFor(Creature? target)
    {
        if (target is null || TargetsOwner(target)) Show(CardType.Skill, SuperpositionArt.Defense);
        else Show(CardType.Attack, SuperpositionArt.Offense);
    }

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        if (play.Target is { } target && !TargetsOwner(target) && target.IsHittable)
            await Attack(context, play, Value(2));
        else
            await Block(play, Value(1));

        if (CombatState is not { } combat) return;
        var copy = combat.CreateCard<Superposition>(Owner);
        if (IsUpgraded && copy.IsUpgradable) CardCmd.Upgrade(copy, MegaCrit.Sts2.Core.Nodes.CommonUi.CardPreviewStyle.None);
        if (!copy.Keywords.Contains(CardKeyword.Exhaust)) CardCmd.ApplyKeyword(copy, CardKeyword.Exhaust);
        if (!copy.Keywords.Contains(CardKeyword.Ethereal)) CardCmd.ApplyKeyword(copy, CardKeyword.Ethereal);
        // Playtest 28: no add-to-hand preview animation for the copy.
        await CardPileCmd.AddGeneratedCardToCombat(copy, PileType.Hand, creator: Owner);
    }

    // The card goes back to being a Skill, with both artworks, when it returns to the hand or Draw Pile.
    public override Task AfterCardChangedPiles(CardModel card, PileType oldPileType, AbstractModel? clonedBy)
    {
        if (card == this && Pile?.Type is PileType.Hand or PileType.Draw)
        {
            _playPending = false;
            ShowUntargeted();
        }
        return Task.CompletedTask;
    }

    private static Superposition? Targeting;
    // Playtest 28: set from the moment a play is submitted until the card is played, so the target unhover that
    // follows the submission does not turn the card back into a Skill before hooks see it as an Attack.
    private bool _playPending;

    private void Refresh()
    {
        try
        {
            if (NCard.FindOnTable(this, null) is { } node && GodotObject.IsInstanceValid(node)) node.Reload();
        }
        catch (Exception error)
        {
            MainFile.Logger.Warn($"Could not refresh Superposition's frame: {error.Message}");
        }
    }

    // Playtest 28: the card is played as the type of its target on every peer, whatever the local hover state.
    [HarmonyPatch(typeof(CardModel), nameof(CardModel.OnPlayWrapper))]
    private static class PlayWithTargetType
    {
        private static void Prefix(CardModel __instance, Creature? target)
        {
            if (__instance is not Superposition card) return;
            card._playPending = false;
            card.ShowFor(target);
        }
    }

    [HarmonyPatch(typeof(CardModel), nameof(CardModel.IsValidTarget))]
    private static class AllowOwnerTarget
    {
        private static void Postfix(CardModel __instance, Creature? target, ref bool __result)
        {
            if (!__result && __instance is Superposition card && card.TargetsOwner(target) && target!.IsAlive)
                __result = true;
        }
    }

    [HarmonyPatch(typeof(NTargetManager), nameof(NTargetManager.AllowedToTargetCreature))]
    private static class AllowOwnerHover
    {
        private static void Postfix(Creature creature, ref bool __result)
        {
            if (!__result && Targeting is { } card && card.TargetsOwner(creature) && creature.IsAlive) __result = true;
        }
    }

    [HarmonyPatch(typeof(NMouseCardPlay), "SingleCreatureTargeting")]
    private static class TrackMouseTargeting
    {
        private static void Prefix(NCardPlay __instance) => Targeting = __instance.Card as Superposition;
    }

    [HarmonyPatch(typeof(NControllerCardPlay), "SingleCreatureTargeting")]
    private static class TrackControllerTargeting
    {
        private static void Prefix(NCardPlay __instance) => Targeting = __instance.Card as Superposition;
    }

    [HarmonyPatch(typeof(NCardPlay), "OnCreatureHover")]
    private static class HoverTarget
    {
        private static void Postfix(NCardPlay __instance, NCreature creature)
        {
            if (__instance.Card is Superposition card) card.ShowFor(creature?.Entity);
        }
    }

    [HarmonyPatch(typeof(NCardPlay), "OnCreatureUnhover")]
    private static class UnhoverTarget
    {
        private static void Postfix(NCardPlay __instance)
        {
            if (__instance.Card is Superposition card && card.Pile?.Type != PileType.Play && !card._playPending)
                card.ShowUntargeted();
        }
    }

    [HarmonyPatch(typeof(NCardPlay), "TryPlayCard")]
    private static class PlayAsTarget
    {
        private static void Prefix(NCardPlay __instance, Creature? target)
        {
            if (__instance.Card is not Superposition card) return;
            card.ShowFor(target);
            if (target is not null) card._playPending = true;
        }
    }

    // Playtest 28: a play that was cancelled, or refused, returns the card to the hand: it shows both halves again.
    // The node is reloaded even if the model already says Split, since the hand holder can redraw it with the
    // plain frame when it returns.
    [HarmonyPatch(typeof(NCardPlay), "Cleanup")]
    private static class StopTracking
    {
        private static void Postfix(NCardPlay __instance, bool isFinished)
        {
            Targeting = null;
            if (__instance.Card is not Superposition card || card.Pile?.Type != PileType.Hand) return;
            if (!isFinished) card._playPending = false;
            if (card._playPending) return;
            card._shownType = CardType.Skill;
            card.ShownArt = SuperpositionArt.Split;
            card.Refresh();
        }
    }

    // Autoplay (for example a replayed card) picks an enemy; the card is an Attack then.
    public override Task BeforeCardPlayed(CardPlay cardPlay)
    {
        if (cardPlay.Card == this) ShowFor(cardPlay.Target);
        return Task.CompletedTask;
    }
}
