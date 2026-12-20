using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models.Powers;
using Chronoskimmer.ChronoskimmerCode.Powers;
using System.Runtime.CompilerServices;
using BaseLib.Commands;
using BaseLib.Extensions;
using BaseLib.Hooks;
using BaseLib.Utils.Attributes;
using Chronoskimmer.ChronoskimmerCode.Mechanics;
using HarmonyLib;
using Chronoskimmer.ChronoskimmerCode.Cards;
using Chronoskimmer.ChronoskimmerCode.Character;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Models.Cards;

using MegaCrit.Sts2.Core.Saves.Runs;

namespace Chronoskimmer.ChronoskimmerCode.Relics;

public abstract class DrawPileRelic : ChronoskimmerRelic, IAfterScryed
{
    private sealed class CombatData
    {
        public int EdgePlays { get; set; }
        public HashSet<CardModel> Seen { get; } = [];
        public CardModel? LastCard { get; set; }
        public int PlaysThisTurn { get; set; }
        public int StartingHp { get; set; }
    }

    private static readonly ConditionalWeakTable<DrawPileRelic, CombatData> States = new();
    private CombatData State => States.GetOrCreateValue(this);
    public virtual bool RevealsBottom => false;
    protected virtual int EdgePlaysPerCombat => 1;
    public bool SpentThisCombat => State.EdgePlays >= EdgePlaysPerCombat;
    public override bool ShowCounter => CombatManager.Instance.IsInProgress;
    public override int DisplayAmount => Math.Max(0, EdgePlaysPerCombat - State.EdgePlays);
    internal int MaximumCharges => EdgePlaysPerCombat;
    public IReadOnlySet<CardModel> Seen => State.Seen;
    public CardModel? LastCard => State.LastCard;
    public int PlaysThisTurn => State.PlaysThisTurn;
    public int StartingHp => State.StartingHp;

    public override Task BeforeCombatStart()
    {
        States.Remove(this);
        State.StartingHp = Owner.Creature.CurrentHp;
        Status = RelicStatus.Normal;
        InvokeDisplayAmountChanged();
        return Task.CompletedTask;
    }

    public override Task AfterCombatEnd(CombatRoom room)
    {
        States.Remove(this);
        Status = RelicStatus.Normal;
        InvokeDisplayAmountChanged();
        return Task.CompletedTask;
    }

    public override void ModifyShuffleOrder(Player player, List<CardModel> cards, bool isInitialShuffle)
    {
        if (player != Owner) return;
        State.Seen.Clear();
        // The game has already randomized the entire pile, so this preserves random order within each group.
        var buried = cards.Where(c => c.Keywords.Contains(ChronoskimmerKeywords.Buried)).ToArray();
        cards.RemoveAll(c => c.Keywords.Contains(ChronoskimmerKeywords.Buried));
        cards.AddRange(buried);
    }

    public Task AfterScryed(PlayerChoiceContext context, Player player, int scryAmount, int discardAmount,
        List<CardModel> seen, List<CardModel> discarded)
    {
        if (player != Owner) return Task.CompletedTask;
        State.Seen.UnionWith(seen.Except(discarded));
        return Task.CompletedTask;
    }

    public override Task AfterCardChangedPiles(CardModel card, PileType oldPileType, AbstractModel? source)
    {
        if (card.Owner == Owner && oldPileType == PileType.Draw && card.Pile?.Type != PileType.Draw)
            State.Seen.Remove(card);
        return Task.CompletedTask;
    }

    public override Task AfterPlayerTurnStart(PlayerChoiceContext context, Player player)
    {
        if (player == Owner) State.PlaysThisTurn = 0;
        return Task.CompletedTask;
    }

    public override Task AfterCardPlayed(PlayerChoiceContext context, CardPlay play)
    {
        if (play.Card.Owner != Owner) return Task.CompletedTask;
        State.PlaysThisTurn++;
        State.LastCard = play.Card;
        return Task.CompletedTask;
    }

    public bool CanPlayEdge(CardModel card, bool bottom)
    {
        if (SpentThisCombat || (bottom && !RevealsBottom) || Owner.Creature.CombatState is null
            || card.Keywords.Contains(CardKeyword.Unplayable)) return false;
        var cards = PileType.Draw.GetPile(Owner).Cards;
        return card == (bottom ? cards.LastOrDefault() : cards.FirstOrDefault());
    }

    internal void SpendEdgePlay()
    {
        ChangeCharges(-1);
        Flash();
    }

    internal void ChangeCharges(int delta)
    {
        State.EdgePlays = Math.Clamp(State.EdgePlays - delta, 0, EdgePlaysPerCombat);
        Status = SpentThisCombat ? RelicStatus.Disabled : RelicStatus.Normal;
        InvokeDisplayAmountChanged();
    }
}

[CustomID("CHRONOSKIMMER-SANDS_OF_TIME")]
public sealed class SandsOfTime : DrawPileRelic
{
    public override RelicRarity Rarity => RelicRarity.Starter;
}

[CustomID("CHRONOSKIMMER-AEONDUST")]
public sealed class Aeondust : DrawPileRelic
{
    public override RelicRarity Rarity => RelicRarity.Ancient;
    public override bool RevealsBottom => true;
    protected override int EdgePlaysPerCombat => 2;
}

[HarmonyPatch(typeof(TouchOfOrobas), nameof(TouchOfOrobas.GetUpgradedStarterRelic))]
internal static class TimeRelicUpgrade
{
    public static bool Prefix(RelicModel starterRelic, ref RelicModel __result)
    {
        if (starterRelic is not SandsOfTime) return true;
        __result = ModelDb.Relic<Aeondust>();
        return false;
    }
}

[CustomID("CHRONOSKIMMER-MERCURY_KNUCKLES")]
public sealed class MercuryKnuckles : ChronoskimmerRelic
{
    private bool _used;
    public override RelicRarity Rarity => RelicRarity.Common;

    public override Task AfterCombatEnd(CombatRoom room) => BeforeCombatStart();

    public override Task BeforeCombatStart()
    {
        _used = false;
        Status = RelicStatus.Normal;
        return Task.CompletedTask;
    }

    internal bool ModifyNextAttack(ref int damage)
    {
        if (_used) return false;
        _used = true;
        damage *= 2;
        Flash();
        Status = RelicStatus.Disabled;
        return true;
    }
}

[CustomID("CHRONOSKIMMER-CLOCKWORK_GEARS")]
public sealed class ClockworkGears : ChronoskimmerRelic
{
    private bool _used;
    public override RelicRarity Rarity => RelicRarity.Uncommon;

    public override Task AfterCombatEnd(CombatRoom room) => BeforeCombatStart();

    public override Task BeforeCombatStart()
    {
        _used = false;
        Status = RelicStatus.Normal;
        return Task.CompletedTask;
    }

    public override async Task AfterCardDrawn(PlayerChoiceContext context, CardModel card, bool fromHandDraw)
    {
        if (_used || card.Owner != Owner || !card.Keywords.Contains(CardKeyword.Unplayable)) return;
        _used = true;
        Flash();
        Status = RelicStatus.Disabled;
        await CardPileCmd.Draw(context, 2, Owner);
    }
}

[CustomID("CHRONOSKIMMER-RUNIC_SPHERE")]
public sealed class RunicSphere : ChronoskimmerRelic
{
    private bool _triggered;
    public override RelicRarity Rarity => RelicRarity.Rare;

    public override Task AfterPlayerTurnStartEarly(PlayerChoiceContext context, Player player)
    {
        if (player == Owner) _triggered = false;
        return Task.CompletedTask;
    }

    public override async Task AfterCardChangedPiles(CardModel card, PileType oldPileType, AbstractModel? source)
    {
        if (_triggered || card.Owner != Owner || card.Pile?.Type != PileType.Hand || card.Pile.Cards.Count < 10)
            return;
        _triggered = true;
        Flash();
        await PlayerCmd.GainEnergy(1, Owner);
    }
}

[CustomID("CHRONOSKIMMER-TREASURE_MAP")]
public sealed class DecrepitMap : ChronoskimmerRelic
{
    protected override string ArtName => "treasure_map";
    private bool _used;
    public override RelicRarity Rarity => RelicRarity.Rare;

    public override Task AfterCombatEnd(CombatRoom room) => BeforeCombatStart();

    public override Task BeforeCombatStart()
    {
        _used = false;
        Status = RelicStatus.Normal;
        return Task.CompletedTask;
    }

    internal bool Use()
    {
        if (_used) return false;
        _used = true;
        Flash();
        Status = RelicStatus.Disabled;
        return true;
    }
}

[CustomID("CHRONOSKIMMER-MOONDIAL")]
public sealed class Moondial : ChronoskimmerRelic
{
    private int _shuffles;
    protected override string ArtName => "moondial";
    public override RelicRarity Rarity => RelicRarity.Rare;
    public override bool ShowCounter => true;
    public override int DisplayAmount => _shuffles;

    public override Task BeforeCombatStart()
    {
        _shuffles = 1; // The opening deck shuffle precedes the first turn.
        InvokeDisplayAmountChanged();
        return Task.CompletedTask;
    }

    public override async Task AfterShuffle(PlayerChoiceContext context, Player shuffler)
    {
        if (shuffler != Owner) return;
        _shuffles = (_shuffles + 1) % 2;
        InvokeDisplayAmountChanged();
        if (_shuffles != 0) return;
        var pile = PileType.Draw.GetPile(Owner);
        int count = Math.Min(pile.Cards.Count(CanDiscard), Owner.RunState.CurrentActIndex + 1);
        if (count == 0) return;
        var prompt = new LocString("static_hover_tips", "CHRONOSKIMMER-MOONDIAL.prompt");
        var prefs = new CardSelectorPrefs(prompt, count, count) { RequireManualConfirmation = true };
        var selected = (await CardSelectCmd.FromCombatPile(context, pile, Owner, prefs, CanDiscard)).ToList();
        if (selected.Count > 0)
        {
            Flash();
            await CardCmd.Discard(context, selected);
        }
    }

    private static bool CanDiscard(CardModel card) => card is not OnATimer;
}

[CustomID("CHRONOSKIMMER-SNAIL_SHELL")]
public sealed class SnailShell : ChronoskimmerRelic
{
    [SavedProperty]
    public int CardsPlayed { get; set; }
    public override RelicRarity Rarity => RelicRarity.Shop;
    public override bool ShowCounter => true;
    public override int DisplayAmount => CardsPlayed;

    public override async Task AfterCardPlayed(PlayerChoiceContext context, CardPlay play)
    {
        if (play.Card.Owner != Owner || Owner.Creature.CombatState is not { } combat) return;
        CardsPlayed = (CardsPlayed + 1) % 12;
        InvokeDisplayAmountChanged();
        if (CardsPlayed != 0) return;

        Flash();
        await PowerCmd.Apply<StrengthPower>(context, Owner.Creature, 2, Owner.Creature, null);
        if (!CombatManager.Instance.IsInProgress) return;
        var cards = new[] { combat.CreateCard<Slimed>(Owner), combat.CreateCard<Slimed>(Owner) };
        CardCmd.PreviewCardPileAdd(await CardPileCmd.AddGeneratedCardsToCombat(cards,
            PileType.Draw, Owner, CardPilePosition.Random));
    }
}

[HarmonyPatch(typeof(DustyTome), nameof(DustyTome.SetupForPlayer))]
internal static class ShapeRealityReward
{
    public static bool Prefix(DustyTome __instance, Player player)
    {
        if (player.Character is not ChronoskimmerCharacter) return true;
        __instance.AncientCard = ModelDb.Card<ShapeReality>().Id;
        return false;
    }
}
