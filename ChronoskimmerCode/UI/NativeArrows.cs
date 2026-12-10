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

    internal NGoldArrowButton Add(Control parent, bool forward, string help, Action pressed)
    {
        var template = _source.GetNode<NGoldArrowButton>(forward ? "RightArrow" : "LeftArrow");
        var arrow = (NGoldArrowButton)template.Duplicate();
        parent.AddChild(arrow);
        arrow.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopLeft);
        arrow.Size = new Vector2(28, 26);
        arrow.TooltipText = help;
        if (arrow.GetNodeOrNull<TextureRect>("TextureRect") is { } icon)
        {
            icon.PivotOffset = icon.Size / 2;
            icon.Rotation = -Mathf.Pi / 2;
        }
        arrow.Released += _ => pressed();
        return arrow;
    }

    public void Dispose() => _source.Free();
}
