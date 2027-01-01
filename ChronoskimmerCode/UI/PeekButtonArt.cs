using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Combat;

namespace Chronoskimmer.ChronoskimmerCode.UI;

// Playtest 31: the Scry screen's Peek button shows the supplied art (images/scry/peek_button.webp) instead of the
// game's. Only the button's image changes: it keeps the game's node, hotkeys, hover, wiggle and flash, so it still
// peeks the same way. Every image inside the button's visuals gets the new image, the flash included, so the flash
// keeps the button's outline. The game's button elsewhere (the combat screen) is unchanged.
// Playtest 32: the art wasn't shown in playtest 31. The game's source couldn't be checked, so the replacement now
// covers every way the button could hold its image, and is applied again whenever the button may have reset it:
// - the visuals node itself is included (31 replaced only the nodes under it, so a visuals node that is itself the
//   image kept the game's art);
// - TextureRect, NinePatchRect, TextureButton and Sprite2D images are replaced, not only TextureRect;
// - it is applied again on the next frame, after the button's OnEnable and whenever it is toggled, in case the game
//   sets its image when it is enabled or peeks.
// godot.log says once which nodes got the art, or lists the button's nodes if none did.
internal static class PeekButtonArt
{
    private const string Path = $"{MainFile.ResPath}/images/scry/peek_button.webp";
    private const string Meta = "chronoskimmer_peek_art";
    private static Texture2D? _texture;
    private static bool _logged;

    internal static void Apply(NPeekButton button)
    {
        if (!GodotObject.IsInstanceValid(button)) return;
        button.SetMeta(Meta, true);
        Replace(button);
        // Once more after the game has finished setting the screen up.
        Callable.From(() => { if (GodotObject.IsInstanceValid(button)) Replace(button); }).CallDeferred();
    }

    private static Texture2D? Texture()
    {
        if (_texture is not null && GodotObject.IsInstanceValid(_texture)) return _texture;
        if (!ResourceLoader.Exists(Path))
        {
            MainFile.Logger.Warn($"The Peek button art is missing: {Path}");
            return null;
        }
        return _texture = ResourceLoader.Load<Texture2D>(Path);
    }

    private static void Replace(NPeekButton button)
    {
        try
        {
            if (Texture() is not { } texture) return;
            Node root = button._visuals is { } visuals && GodotObject.IsInstanceValid(visuals) ? visuals : button;
            var replaced = new List<string>();
            foreach (var node in SelfAndDescendants(root).Append(button._flash))
            {
                if (node is null || !GodotObject.IsInstanceValid(node)) continue;
                if (SetTexture(node, texture)) replaced.Add($"{node.Name} ({node.GetClass()})");
            }
            if (_logged) return;
            _logged = true;
            if (replaced.Count > 0)
                MainFile.Logger.Info($"Peek button art set on {string.Join(", ", replaced.Distinct())}.");
            else
                MainFile.Logger.Warn("The Peek button has no image to replace. Its nodes: "
                    + string.Join(", ", SelfAndDescendants(button).Select(node => $"{node.Name} ({node.GetClass()})")));
        }
        catch (Exception error)
        {
            MainFile.Logger.Warn($"Could not show the Scry Peek button art: {error.Message}");
        }
    }

    // Sets the art on a node that shows an image. Nodes that show none (a label, an empty container) are left alone.
    private static bool SetTexture(Node node, Texture2D texture)
    {
        switch (node)
        {
            case TextureRect rect when rect.Texture is not null:
                if (rect.Texture != texture) rect.Texture = texture;
                rect.ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize;
                rect.StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered;
                return true;
            case NinePatchRect patch when patch.Texture is not null:
                if (patch.Texture != texture) patch.Texture = texture;
                patch.PatchMarginLeft = patch.PatchMarginRight = patch.PatchMarginTop = patch.PatchMarginBottom = 0;
                patch.RegionRect = new Rect2();
                return true;
            case TextureButton textureButton when textureButton.TextureNormal is not null:
                textureButton.TextureNormal = texture;
                if (textureButton.TextureHover is not null) textureButton.TextureHover = texture;
                if (textureButton.TexturePressed is not null) textureButton.TexturePressed = texture;
                if (textureButton.TextureFocused is not null) textureButton.TextureFocused = texture;
                textureButton.IgnoreTextureSize = true;
                textureButton.StretchMode = TextureButton.StretchModeEnum.KeepAspectCentered;
                return true;
            case Sprite2D sprite when sprite.Texture is not null:
                if (sprite.Texture != texture)
                {
                    // Keep the sprite's size on screen.
                    var old = sprite.RegionEnabled ? sprite.RegionRect.Size : sprite.Texture.GetSize();
                    var size = texture.GetSize();
                    sprite.RegionEnabled = false;
                    sprite.Hframes = sprite.Vframes = 1;
                    sprite.Texture = texture;
                    if (size.X > 0 && size.Y > 0)
                    {
                        float ratio = Math.Min(old.X / size.X, old.Y / size.Y);
                        sprite.Scale *= ratio;
                    }
                }
                return true;
            default:
                return false;
        }
    }

    private static IEnumerable<Node> SelfAndDescendants(Node node)
    {
        yield return node;
        foreach (var child in node.GetChildren())
            foreach (var descendant in SelfAndDescendants(child)) yield return descendant;
    }

    // The game may set the button's image when it is enabled or toggled; set the art again afterwards.
    [HarmonyPatch(typeof(NPeekButton), "OnEnable")]
    private static class AfterEnable
    {
        private static void Postfix(NPeekButton __instance)
        {
            if (__instance.HasMeta(Meta)) Replace(__instance);
        }
    }

    [HarmonyPatch(typeof(NPeekButton), nameof(NPeekButton.SetPeeking))]
    private static class AfterToggle
    {
        private static void Postfix(NPeekButton __instance)
        {
            if (__instance.HasMeta(Meta)) Replace(__instance);
        }
    }
}
