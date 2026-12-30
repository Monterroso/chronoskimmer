using Godot;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.addons.mega_text;

namespace Chronoskimmer.ChronoskimmerCode.UI;

// Playtest 28-1: the deck order numbers of Scry and Contemplate use the label Rewind and Delay the Inevitable show:
// the hand card holder's own %HandIndex label, with its font, size, outline and place on the right side of the
// card. The holder scene is loaded once, outside the scene tree, to copy the label.
internal static class DeckOrderLabel
{
    internal const string NodeName = "ChronoskimmerDeckOrder";
    private static Label? _template;
    private static bool _failed;

    internal static Label? Create()
    {
        if (Template() is not { } template) return null;
        try
        {
            if (template.Duplicate((int)(Node.DuplicateFlags.Scripts | Node.DuplicateFlags.Groups)) is not Label label)
                return null;
            label.Name = NodeName;
            label.MouseFilter = Control.MouseFilterEnum.Ignore;
            label.Show();
            return label;
        }
        catch (Exception error)
        {
            MainFile.Logger.Warn($"Could not copy the deck order label: {error.Message}");
            return null;
        }
    }

    internal static void SetText(Label label, string text)
    {
        if (label.Text == text) return;
        if (label is MegaLabel mega) mega.SetTextAutoSize(text);
        else label.Text = text;
    }

    private static Label? Template()
    {
        if (_template is not null && GodotObject.IsInstanceValid(_template)) return _template;
        if (_failed) return null;
        Node? holder = null;
        try
        {
            holder = GD.Load<PackedScene>(NHandCardHolder.ScenePath)?.Instantiate();
            var native = holder?.GetNodeOrNull<Label>("%HandIndex") ?? holder?.FindChild("HandIndex", true, false) as Label;
            if (native?.Duplicate((int)(Node.DuplicateFlags.Scripts | Node.DuplicateFlags.Groups)) is Label copy)
                _template = copy;
        }
        catch (Exception error)
        {
            MainFile.Logger.Warn($"Could not load the hand card holder's index label: {error.Message}");
        }
        finally
        {
            if (holder is not null && GodotObject.IsInstanceValid(holder)) holder.Free();
        }
        _failed = _template is null;
        return _template;
    }
}
