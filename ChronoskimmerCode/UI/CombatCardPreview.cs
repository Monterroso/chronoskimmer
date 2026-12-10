using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.UI;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;

namespace Chronoskimmer.ChronoskimmerCode.UI;

internal static class CombatCardPreview
{
    // Keep the preview's native card instance outside the game's shared card pool.
    internal static NCard? Create(CardModel model)
    {
        if (ResourceLoader.Load<PackedScene>("res://scenes/cards/card.tscn") is not { } scene) return null;
        var visual = scene.Instantiate<NCard>();
        visual.Model = model;
        visual.Visibility = ModelVisibility.Visible;
        return visual;
    }

    internal static NPreviewCardHolder? Add(Control parent, CardModel model, PileType pile, Vector2 position,
        float scale, bool showHoverTips = true)
    {
        if (Create(model) is not { } visual) return null;
        var holder = NPreviewCardHolder.Create(visual, showHoverTips, scaleOnHover: false);
        if (holder is null)
        {
            visual.Free();
            return null;
        }
        parent.AddChild(holder);
        holder.Position = position;
        holder.SetCardScale(Vector2.One * scale);
        visual.UpdateVisuals(pile, CardPreviewMode.Normal);
        return holder;
    }
}
