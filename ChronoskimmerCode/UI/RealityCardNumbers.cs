using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Godot;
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
    private sealed class LabelLayout
    {
        public string Text = "";
        public Vector2 Size;
        public int FontSize;
        public bool WasMetaUnderlined;
        public readonly Dictionary<string, Rect2?> Geometry = new(StringComparer.Ordinal);
    }

    private static readonly ConditionalWeakTable<MegaRichTextLabel, LabelLayout> Layouts = new();
    private static bool _enabled;
    private static bool _formatting;
    private static CardModel? _renderedDeckPreview;
    private const string Prefix = "[url=chronoskimmer-shape-";
    [GeneratedRegex("\\[(?:[^\\[\\]]+)\\]")]
    private static partial Regex BbCode();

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

        var layout = Layouts.GetOrCreateValue(label);
        int fontSize = label.GetThemeFontSize("normal_font_size");
        if (layout.Text != label.Text || layout.Size != label.Size || layout.FontSize != fontSize)
        {
            layout.Text = label.Text;
            layout.Size = label.Size;
            layout.FontSize = fontSize;
            layout.Geometry.Clear();
        }

        if (!layout.Geometry.TryGetValue(variable, out var local))
            layout.Geometry.Add(variable, local = Measure(label, variable, layout.Text, fontSize));
        if (local is not { } rect) return null;
        var transform = label.GetGlobalTransformWithCanvas();
        Vector2 start = transform * rect.Position;
        Vector2 finish = transform * rect.End;
        return new Rect2(start, finish - start).Abs();
    }

    private static Rect2? Measure(MegaRichTextLabel label, string variable, string text, int size)
    {
        string marker = Prefix + variable + "]";
        int tag = text.IndexOf(marker, StringComparison.Ordinal);
        if (tag < 0) return null;
        int end = text.IndexOf("[/url]", tag + marker.Length, StringComparison.Ordinal);
        if (end < 0) return null;
        int startCharacter = BbCode().Replace(text[..tag], "").Length;
        int length = BbCode().Replace(text[(tag + marker.Length)..end], "").Length;
        string parsed = label.GetParsedText();
        if (length == 0 || startCharacter + length > parsed.Length) return null;

        int line = label.GetCharacterLine(startCharacter);
        if (line < 0) return null;
        var range = label.GetLineRange(line);
        if (range.X < 0 || range.X > startCharacter || range.Y < range.X || range.Y > parsed.Length) return null;
        var font = label.GetThemeFont("normal_font");
        float Width(string segment) => font.GetStringSize(segment, fontSize: size).X;
        float lineWidth = Width(parsed[range.X..range.Y]);
        float preceding = Width(parsed[range.X..startCharacter]);
        float number = Width(parsed.Substring(startCharacter, length));
        float localX = (label.Size.X - lineWidth) / 2 + preceding;
        float localY = label.GetLineOffset(line);
        return new Rect2(localX, localY, number, label.GetLineHeight(line));
    }

    [HarmonyPatch(typeof(NCard), nameof(NCard.UpdateVisuals))]
    private static class WhileRenderingHand
    {
        private static void Prefix(NCard __instance, PileType pileType, out (bool Formatting, CardModel? Preview) __state)
        {
            __state = (_formatting, _renderedDeckPreview);
            _renderedDeckPreview = pileType == PileType.Hand && __instance.Model is { } model
                && model.Pile?.Type == PileType.Draw && DrawPileCardPlay.FindPreview(model) == __instance ? model : null;
            _formatting = _enabled && pileType == PileType.Hand
                && (__instance.Model?.Pile?.Type == PileType.Hand || _renderedDeckPreview is not null);
            if (__instance.IsNodeReady() && __instance.GetNodeOrNull<MegaRichTextLabel>("%DescriptionLabel") is { } label)
            {
                if (_formatting && !Layouts.TryGetValue(label, out _))
                {
                    Layouts.Add(label, new LabelLayout { WasMetaUnderlined = label.MetaUnderlined });
                    label.MetaUnderlined = false;
                }
                else if (!_formatting && Layouts.TryGetValue(label, out var layout))
                {
                    label.MetaUnderlined = layout.WasMetaUnderlined;
                    Layouts.Remove(label);
                }
            }
        }

        private static void Finalizer((bool Formatting, CardModel? Preview) __state)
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
            if (_formatting && __instance is DamageVar or BlockVar)
                __result = $"{Prefix}{__instance.Name}]{__result}[/url]";
        }
    }
}
