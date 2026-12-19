using Godot;
using MegaCrit.Sts2.Core.Entities.UI;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;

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
}
