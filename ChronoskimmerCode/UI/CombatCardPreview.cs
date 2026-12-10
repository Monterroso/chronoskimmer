using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.UI;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;

namespace Chronoskimmer.ChronoskimmerCode.UI;

internal static class CombatCardPreview
{
    public static bool Add(Control parent, CardModel model, PileType pile, Vector2 position, float scale,
        Action<NCard>? customize = null)
    {
        // Native card scene, owned by this preview so its visual state never enters the game's reward card pool.
        if (ResourceLoader.Load<PackedScene>("res://scenes/cards/card.tscn") is not { } scene) return false;
        var visual = scene.Instantiate<NCard>();
        visual.Ready += () =>
        {
            visual.Model = model;
            visual.Visibility = ModelVisibility.Visible;
            visual.UpdateVisuals(pile, pile == PileType.Hand ? CardPreviewMode.Normal : CardPreviewMode.None);
            visual.Position = position;
            visual.Scale = Vector2.One * scale;
            IgnorePointer(visual);
            customize?.Invoke(visual);
        };
        parent.AddChild(visual);
        return true;
    }

    private static void IgnorePointer(Node node)
    {
        if (node is Control control) control.MouseFilter = Control.MouseFilterEnum.Ignore;
        foreach (var child in node.GetChildren()) IgnorePointer(child);
    }
}
