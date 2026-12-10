using Godot;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes.CommonUi;

namespace Chronoskimmer.ChronoskimmerCode.UI;

internal sealed class NativeArrows : IDisposable
{
    private readonly Control _source = PreloadManager.Cache
        .GetScene(SceneHelper.GetScenePath("screens/inspect_relic_screen/inspect_relic_screen"))
        .Instantiate<Control>();

    internal NGoldArrowButton Add(HBoxContainer row, bool forward, string help, Action pressed,
        bool enabled = true, bool vertical = false)
    {
        var template = _source.GetNode<NGoldArrowButton>(forward ? "RightArrow" : "LeftArrow");
        var slot = new Control { CustomMinimumSize = new Vector2(28, 26), MouseFilter = Control.MouseFilterEnum.Ignore };
        var arrow = (NGoldArrowButton)template.Duplicate();
        row.AddChild(slot);
        slot.AddChild(arrow);
        arrow.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        arrow.TooltipText = help;
        if (vertical && arrow.GetNodeOrNull<TextureRect>("TextureRect") is { } icon)
        {
            icon.PivotOffset = icon.Size / 2;
            icon.Rotation = -Mathf.Pi / 2;
        }
        if (!enabled) arrow.Disable();
        arrow.Released += _ => pressed();
        return arrow;
    }

    public void Dispose() => _source.Free();
}
