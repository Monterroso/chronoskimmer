using System.Runtime.CompilerServices;
using Godot;
using Chronoskimmer.ChronoskimmerCode.Cards;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.addons.mega_text;

namespace Chronoskimmer.ChronoskimmerCode.UI;

internal static partial class RealityCardNumbers
{
    private static readonly ConditionalWeakTable<MegaRichTextLabel, RealityGlyphs> Glyphs = new();
    private static bool _enabled;
    private static CardModel? _formatting;
    private static CardModel? _renderedDeckPreview;

    internal static void SetEnabled(bool enabled)
    {
        _enabled = enabled;
        if (NPlayerHand.Instance is not { } hand) return;
        foreach (var holder in hand.ActiveHolders) holder.UpdateCard();
        DrawPileCardPlay.RefreshPreviews();
    }

    internal static NCard? FindVisual(CardModel card)
        => NCard.FindOnTable(card, PileType.Hand) ?? DrawPileCardPlay.FindPreview(card);

    internal static Rect2? Bounds(CardModel card, string variable)
    {
        if (FindVisual(card)?.GetNodeOrNull<MegaRichTextLabel>("%DescriptionLabel") is not { } label
            || !label.IsVisibleInTree())
            return null;

        return Glyphs.TryGetValue(label, out var effect) && effect.TryGetBounds(variable, out var rect)
            ? label.GetGlobalTransformWithCanvas() * rect : null;
    }

    internal static (Transform2D Transform, IReadOnlyList<RealityGlyphs.Glyph> Glyphs) GetGlyphs(CardModel card, string name)
    {
        if (FindVisual(card)?.GetNodeOrNull<MegaRichTextLabel>("%DescriptionLabel") is { } label
            && label.IsVisibleInTree() && Glyphs.TryGetValue(label, out var effect))
            return (label.GetGlobalTransformWithCanvas(), effect.GetGlyphs(name));
        return (Transform2D.Identity, []);
    }

    internal static bool CanEdit(CardModel card, DynamicVar variable)
        => variable is DamageVar or BlockVar || variable.BaseValue >= 0 &&
            card is ChronoskimmerCard custom && custom.IsRealityValue(variable.Name);

    internal static string Mark(CardModel card, string name, string text)
        => _formatting == card ? $"[realitynum key={name}]{text}[/realitynum]" : text;

    [HarmonyPatch(typeof(NCard), nameof(NCard.UpdateVisuals))]
    private static class WhileRenderingHand
    {
        private static void Prefix(NCard __instance, PileType pileType, out (CardModel? Formatting, CardModel? Preview) __state)
        {
            __state = (_formatting, _renderedDeckPreview);
            _renderedDeckPreview = pileType == PileType.Hand && __instance.Model is { } model
                && model.Pile?.Type == PileType.Draw && DrawPileCardPlay.FindPreview(model) == __instance ? model : null;
            _formatting = _enabled && pileType == PileType.Hand
                && (__instance.Model?.Pile?.Type == PileType.Hand || _renderedDeckPreview is not null) ? __instance.Model : null;
            if (__instance.IsNodeReady() && __instance.GetNodeOrNull<MegaRichTextLabel>("%DescriptionLabel") is { } label)
            {
                if (_formatting is not null && !Glyphs.TryGetValue(label, out _))
                {
                    var effect = new RealityGlyphs { Label = label };
                    Glyphs.Add(label, effect);
                    label.InstallEffect(effect);
                }
                else if (_formatting is null && Glyphs.TryGetValue(label, out var effect))
                {
                    var effects = label.CustomEffects;
                    effects.Remove(effect);
                    label.CustomEffects = effects;
                    Glyphs.Remove(label);
                }
            }
        }

        private static void Finalizer((CardModel? Formatting, CardModel? Preview) __state)
            => (_formatting, _renderedDeckPreview) = __state;
    }

    [HarmonyPatch(typeof(CardModel), nameof(CardModel.UpdateDynamicVarPreview))]
    private static class PreviewDrawCardAsHand
    {
        private static void Postfix(CardModel __instance, CardPreviewMode previewMode, Creature? target,
            DynamicVarSet dynamicVarSet)
        {
            if (__instance != _renderedDeckPreview) return;
            foreach (var value in dynamicVarSet.Values)
                value.UpdateCardPreview(__instance, previewMode, target, runGlobalHooks: true);
        }
    }

    [HarmonyPatch(typeof(DynamicVar), nameof(DynamicVar.ToHighlightedString))]
    private static class MarkNativeNumber
    {
        private static void Postfix(DynamicVar __instance, ref string __result)
        {
            if (_formatting is { } card && CanEdit(card, __instance))
                __result = $"[realitynum key={__instance.Name}]{__result}[/realitynum]";
        }
    }
}
