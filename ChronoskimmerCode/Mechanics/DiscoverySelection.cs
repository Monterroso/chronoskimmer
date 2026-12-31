using Chronoskimmer.ChronoskimmerCode.Powers;
using Chronoskimmer.ChronoskimmerCode.Relics;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Extensions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.CommonUi;

namespace Chronoskimmer.ChronoskimmerCode.Mechanics;

internal static class DiscoverySelection
{
    internal static int ExtraOptions(Player player) => player.Creature.GetPowerAmount<CuriosityPower>();

    internal static int Picks(Player player, int count)
        => count > 0 && player.Relics.OfType<DecrepitMap>().FirstOrDefault()?.Use() == true
            ? count : 1 + player.Creature.GetPowerAmount<TimelineCrossoverPower>();

    private static CardModel[] GetPool(Player player, Func<CardModel, bool> filter, bool anyColor = false)
        => (anyColor ? ModelDb.AllCardPools : new[] { player.Character.CardPool })
            .SelectMany(p => p.GetUnlockedCards(player.UnlockState, player.RunState.CardMultiplayerConstraint))
            .Where(c => (c.Rarity is CardRarity.Common or CardRarity.Uncommon or CardRarity.Rare) && c.CanBeGeneratedInCombat && filter(c))
            .Distinct().ToArray();

    private static readonly HashSet<string> NextTurnCards = new(StringComparer.Ordinal)
    {
        "DODGE_AND_ROLL", "OUTMANEUVER",
        "CHRONOSKIMMER-NOT_NOW", "CHRONOSKIMMER-REPEAT_DEFEND",
        "CHRONOSKIMMER-EXPECT_PAIN", "CHRONOSKIMMER-ADAPTIVE_RIPOSTE",
        "CHRONOSKIMMER-DOUBLE_TIME"
    };

    internal static void MakeFreeUntilPlayed(CardModel card)
    {
        if (!card.EnergyCost.CostsX) card.EnergyCost.SetUntilPlayed(0);
        if (!card.HasStarCostX && card.GetStarCostWithModifiers() > 0)
            card.SetStarCostUntilPlayed(0);
    }

    // Playtest 27: start-of-turn effects also qualify. Cards are matched by their description text, so vanilla
    // and modded cards that say "At the start of your turn" (or "next turn") are found without a hand-kept list.
    private static readonly string[] TurnPhrases =
        ["start of your turn", "start of each turn", "start of every turn", "start of your next turn", "next turn"];

    private static readonly Dictionary<string, bool> RetainOnUpgrade = new(StringComparer.Ordinal);

    // Playtest 28: the check reads the English text whatever the game's language, so every language offers the same
    // cards. The English tables are loaded once; a card they don't hold (a modded card the game's tables don't
    // contain) uses its text in the current language. Answers are cached by card for the session.
    private static readonly Dictionary<string, bool> TurnStartCards = new(StringComparer.Ordinal);
    private static Dictionary<string, LocTable>? _englishTables;
    private static bool _englishLoaded;
    private static readonly Dictionary<string, Dictionary<string, string>?> ModEnglish = new(StringComparer.Ordinal);

    private static string? EnglishText(LocString text)
    {
        try
        {
            if (LocManager.Instance.Language == "eng") return text.GetRawText();
            if (!_englishLoaded)
            {
                _englishLoaded = true;
                _englishTables = LocManager.Instance._engTables ?? LocManager.LoadTablesFromPath("eng", allowOverride: false).tables;
            }
            if (_englishTables?.GetValueOrDefault(text.LocTable) is { } table && table.HasEntry(text.LocEntryKey))
                return table.GetRawText(text.LocEntryKey);
            // The mod's own cards: its English file.
            if (!ModEnglish.TryGetValue(text.LocTable, out var mod))
            {
                string path = $"{MainFile.ResPath}/localization/eng/{text.LocTable}.json";
                ModEnglish[text.LocTable] = mod = Godot.FileAccess.FileExists(path) ? LocManager.LoadTable(path) : null;
            }
            if (mod?.GetValueOrDefault(text.LocEntryKey) is { } entry) return entry;
        }
        catch (Exception error)
        {
            MainFile.Logger.Warn($"Could not read the English text of {text.LocEntryKey}: {error.Message}");
        }
        return null;
    }

    private static bool MentionsTurnStart(CardModel card)
    {
        if (TurnStartCards.TryGetValue(card.Id.Entry, out bool cached)) return cached;
        bool result;
        try
        {
            string text = EnglishText(card.Description) ?? card.Description.GetRawText();
            result = TurnPhrases.Any(phrase => text.Contains(phrase, StringComparison.OrdinalIgnoreCase));
        }
        // Playtest 31: text that can't be read yet (checked at load, before the localization is ready) isn't cached.
        catch { return false; }
        return TurnStartCards[card.Id.Entry] = result;
    }

    // Playtest 27: with Master Reality in play, the options are shown upgraded, so cards that gain Retain
    // when upgraded qualify too. Each card is upgraded once on a throwaway copy and the answer is cached.
    private static bool GainsRetainOnUpgrade(CardModel card)
    {
        if (RetainOnUpgrade.TryGetValue(card.Id.Entry, out bool cached)) return cached;
        bool result = false;
        try
        {
            if (card.IsUpgradable)
            {
                // The copy has no owner, so the model's own upgrade step is used instead of CardCmd.Upgrade.
                var copy = card.ToMutable();
                copy.UpgradeInternal(true);
                copy.FinalizeUpgradeInternal();
                result = copy.Keywords.Contains(CardKeyword.Retain);
            }
        }
        catch (Exception error)
        {
            MainFile.Logger.Warn($"Could not check whether {card.Id.Entry} gains Retain when upgraded: {error.Message}");
        }
        return RetainOnUpgrade[card.Id.Entry] = result;
    }

    internal static bool UpgradesOptions(Player player) => player.Creature.GetPowerAmount<MasterRealityPower>() > 0;

    // Playtest 31: the English-text check for Premonition (Retain, start-of-turn and next-turn effects) runs for every
    // card once the game has loaded, instead of the first time each card is offered. The first frames after the mod
    // loads may come before the cards or the localization are ready, so it retries for a while; godot.log says how
    // many cards qualified.
    private static int _warmUpTries;

    internal static void WarmUpPremonition()
    {
        if (Godot.Engine.GetMainLoop() is not Godot.SceneTree tree) return;
        void Step()
        {
            if (++_warmUpTries % 30 != 0) return;
            bool done = false;
            try
            {
                if (LocManager.Instance is not null)
                {
                    var cards = ModelDb.AllCardPools.SelectMany(pool => pool.AllCards).Distinct().ToArray();
                    if (cards.Length > 0)
                    {
                        int count = cards.Count(IsPremonitionCandidate);
                        MainFile.Logger.Info($"[Premonition] checked {cards.Length} cards at load: {count} qualify.");
                        done = true;
                    }
                }
            }
            catch (Exception error)
            {
                if (_warmUpTries >= 30 * 60) MainFile.Logger.Warn($"Could not check Premonition's cards at load: {error.Message}");
            }
            if (done || _warmUpTries >= 30 * 60) tree.ProcessFrame -= Step;
        }
        tree.ProcessFrame += Step;
    }

    public static bool IsPremonitionCandidate(CardModel card)
        => card.Keywords.Contains(CardKeyword.Retain) || NextTurnCards.Contains(card.Id.Entry) || MentionsTurnStart(card);

    public static Func<CardModel, bool> PremonitionFilter(Player player)
    {
        bool upgraded = UpgradesOptions(player);
        return card => IsPremonitionCandidate(card) || upgraded && GainsRetainOnUpgrade(card);
    }

    // Playtest 27: Master Reality upgrades Discover options before the choice is shown, instead of after.
    // Cards the player picks are already upgraded, so Master Reality's own hook leaves them as they are.
    internal static void UpgradeOptions(IEnumerable<CardModel> cards, Player player)
    {
        if (!UpgradesOptions(player)) return;
        foreach (var card in cards)
            if (card.IsUpgradable) CardCmd.Upgrade(card, CardPreviewStyle.None);
    }

    public static async Task Replace(PlayerChoiceContext context, CardModel original)
    {
        var player = original.Owner;
        var options = Roll(player, GetPool(player, c => c.Id != original.Id),
            3 + ExtraOptions(player));
        if (options.Count == 0) return;
        // Playtest 28: the prompt names the card being transformed.
        var prompt = new LocString("static_hover_tips", "CHRONOSKIMMER-REWRITE_FUTURE.prompt");
        prompt.Add("Card", original.Title);
        var chosen = await ChooseOne(context, options, player, canSkip: true, prompt);
        if (chosen is null || original.Pile?.Type != PileType.Draw) return;
        MakeFreeUntilPlayed(chosen);
        await CardCmd.Transform(original, chosen);
    }

    private static List<CardModel> Roll(Player player, CardModel[] pool, int count)
        => pool.Length == 0 || count <= 0 ? [] : CardFactory.GetDistinctForCombat(player, pool,
            Math.Min(count, pool.Length), player.RunState.Rng.CombatCardGeneration).ToList();

    public static async Task Run(PlayerChoiceContext context, Player player, Func<CardModel, bool> filter, int discount,
        bool randomOnly = false, int count = 1, bool anyColor = false, bool exhaust = false, CardModel? source = null)
    {
        if (player.Creature.CombatState is null) return;
        var pool = GetPool(player, c => c.Id != source?.Id && filter(c), anyColor);
        var cards = Roll(player, pool, randomOnly ? count : 3 + ExtraOptions(player));
        if (randomOnly)
        {
            foreach (var card in cards)
                await CardPileCmd.AddGeneratedCardToCombat(card, PileType.Hand, creator: player);
            return;
        }
        await Choose(context, player, cards, discount, exhaust);
    }

    public static async Task BranchingPaths(PlayerChoiceContext context, CardModel source, bool discounted)
    {
        var player = source.Owner;
        if (player.Creature.CombatState is null) return;
        var cards = new List<CardModel>();
        var types = new[] { CardType.Attack, CardType.Skill, CardType.Power };
        int count = 3 + ExtraOptions(player);
        for (int i = 0; i < count; i++)
        {
            var type = types[i % types.Length];
            cards.AddRange(Roll(player, GetPool(player, c => c.Rarity == CardRarity.Uncommon && c.Type == type
                && cards.All(option => option.Id != c.Id)), 1));
        }
        await Choose(context, player, cards, discounted ? 1 : 0);
    }

    public static async Task Glimpse(PlayerChoiceContext context, CardModel source)
    {
        var player = source.Owner;
        if (player.Creature.CombatState is null) return;
        var top = PileType.Draw.GetPile(player).Cards.FirstOrDefault();
        bool IsOther(CardModel card) => card.Id != source.Id;
        int count = 3 + ExtraOptions(player);
        List<CardModel> options;
        if (top is null)
        {
            // The empty-pile exception can generate types normally excluded from Discover.
            var combat = player.Creature.CombatState;
            options = ModelDb.AllCards.Where(card => IsOther(card)
                && card is not (Cards.Doppleganger or Cards.DejaVuStrike) && card.IsAllowedInRun(player.RunState))
                .TakeRandom(count, player.RunState.Rng.CombatCardGeneration)
                .Select(card => combat.CreateCard(card, player)).ToList();
        }
        else
        {
            // Playtest 27: the options match both the type and the color (card pool) of the top card. When no
            // card matches both, the type alone is used, then any card.
            var topPool = top.Pool;
            var matching = GetPool(player, card => IsOther(card) && card.Type == top.Type && card.Pool == topPool, anyColor: true);
            if (matching.Length == 0) matching = GetPool(player, card => IsOther(card) && card.Type == top.Type, anyColor: true);
            options = Roll(player, matching.Length > 0 ? matching : GetPool(player, IsOther, anyColor: true), count);
        }
        await Choose(context, player, options, int.MaxValue);
    }

    // Playtest 28: a prompt that replaces the choose-a-card screen's banner while that screen is open.
    private static string? _bannerOverride;

    internal static async Task<CardModel?> ChooseOne(PlayerChoiceContext context, IReadOnlyList<CardModel> cards,
        Player player, bool canSkip, LocString? customPrompt = null)
    {
        if (cards.Count == 0) return null;
        UpgradeOptions(cards, player);
        if (cards.Count <= 3)
        {
            string? previous = _bannerOverride;
            _bannerOverride = customPrompt?.GetFormattedText();
            try { return await CardSelectCmd.FromChooseACardScreen(context, cards, player, canSkip); }
            finally { _bannerOverride = previous; }
        }

        var prompt = customPrompt ?? new LocString("static_hover_tips", "CHRONOSKIMMER-DISCOVER.prompt");
        var prefs = new CardSelectorPrefs(prompt, canSkip ? 0 : 1, 1) { RequireManualConfirmation = true };
        return (await CardSelectCmd.FromSimpleGrid(context, cards, player, prefs)).FirstOrDefault();
    }

    private static async Task Choose(PlayerChoiceContext context, Player player, List<CardModel> cards, int discount,
        bool exhaust = false)
    {
        int picks = Picks(player, cards.Count);
        for (int i = 0; i < picks && cards.Count > 0; i++)
        {
            var card = await ChooseOne(context, cards, player, canSkip: true);
            if (card is null) break;
            cards.Remove(card);
            if (discount == int.MaxValue)
                MakeFreeUntilPlayed(card);
            else if (discount > 0 && !card.EnergyCost.CostsX)
                card.EnergyCost.SetUntilPlayed(Math.Max(0, card.EnergyCost.GetResolved() - discount), reduceOnly: true);
            if (exhaust && !card.Keywords.Contains(CardKeyword.Exhaust)) CardCmd.ApplyKeyword(card, CardKeyword.Exhaust);
            await CardPileCmd.AddGeneratedCardToCombat(card, PileType.Hand, creator: player);
        }
    }

    [HarmonyLib.HarmonyPatch(typeof(MegaCrit.Sts2.Core.Nodes.Screens.CardSelection.NChooseACardSelectionScreen), "_Ready")]
    private static class ChooseScreenPrompt
    {
        internal static void Postfix(MegaCrit.Sts2.Core.Nodes.Screens.CardSelection.NChooseACardSelectionScreen __instance)
        {
            if (_bannerOverride is not { } text) return;
            try { __instance._banner?.label?.SetTextAutoSize(text); }
            catch (Exception error) { MainFile.Logger.Warn($"Could not set the selection prompt: {error.Message}"); }
        }
    }

    // The screen may set its banner after _Ready, so the text is set again once the screen is shown.
    [HarmonyLib.HarmonyPatch(typeof(MegaCrit.Sts2.Core.Nodes.Screens.CardSelection.NChooseACardSelectionScreen),
        nameof(MegaCrit.Sts2.Core.Nodes.Screens.CardSelection.NChooseACardSelectionScreen.ShowScreen))]
    private static class ChooseScreenPromptAfterShow
    {
        private static void Postfix(MegaCrit.Sts2.Core.Nodes.Screens.CardSelection.NChooseACardSelectionScreen? __result)
        {
            if (__result is not null) ChooseScreenPrompt.Postfix(__result);
        }
    }
}
