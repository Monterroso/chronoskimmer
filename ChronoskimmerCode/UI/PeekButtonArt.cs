using Godot;
using MegaCrit.Sts2.Core.Nodes.Combat;

namespace Chronoskimmer.ChronoskimmerCode.UI;

// Playtest 31: the Scry screen's Peek button shows the supplied art (images/scry/peek_button.webp) instead of the
// game's. Only the button's image changes: it keeps the game's node, hotkeys, hover, wiggle and flash, so it still
// peeks the same way. Every TextureRect inside the button's visuals gets the new image, the flash included, so the
// flash keeps the button's outline. The game's button elsewhere (the combat screen) is unchanged.
internal static class PeekButtonArt
{
    private const string Path = $"{MainFile.ResPath}/images/scry/peek_button.webp";
    private static Texture2D? _texture;

    internal static void Apply(NPeekButton button)
    {
        try
        {
            if (_texture is null || !GodotObject.IsInstanceValid(_texture))
            {
                if (!ResourceLoader.Exists(Path)) return;
                _texture = ResourceLoader.Load<Texture2D>(Path);
            }
            if (_texture is null) return;
            Node root = button._visuals is { } visuals && GodotObject.IsInstanceValid(visuals) ? visuals : button;
            int replaced = 0;
            foreach (var rect in Descendants(root).OfType<TextureRect>())
            {
                if (rect.Texture is null) continue;
                rect.Texture = _texture;
                rect.ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize;
                rect.StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered;
                replaced++;
            }
            if (button._flash is { } flash && GodotObject.IsInstanceValid(flash) && flash.Texture != _texture)
            {
                flash.Texture = _texture;
                replaced++;
            }
            if (replaced == 0) MainFile.Logger.Warn("The Peek button has no image to replace.");
        }
        catch (Exception error)
        {
            MainFile.Logger.Warn($"Could not show the Scry Peek button art: {error.Message}");
        }
    }

    private static IEnumerable<Node> Descendants(Node node)
    {
        foreach (var child in node.GetChildren())
        {
            yield return child;
            foreach (var grandchild in Descendants(child)) yield return grandchild;
        }
    }
}
