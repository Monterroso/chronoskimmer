using BaseLib.Extensions;
using Chronoskimmer.ChronoskimmerCode.Extensions;
using BaseLib.Abstracts;
using BaseLib.Utils;
using Chronoskimmer.ChronoskimmerCode.Character;

namespace Chronoskimmer.ChronoskimmerCode.Relics;

[Pool(typeof(ChronoskimmerRelicPool))]
public abstract class ChronoskimmerRelic(bool autoAdd = true) : CustomRelicModel(autoAdd)
{
    protected virtual string ArtName => Id.Entry.RemovePrefix().ToLowerInvariant();
    public override string PackedIconPath => $"{ArtName}.png".RelicImagePath();
    protected override string PackedIconOutlinePath
    {
        get
        {
            string path = $"relics/outline/{ArtName}.png".ImagePath();
            return Godot.ResourceLoader.Exists(path) ? path : "relics/relic_outline.png".ImagePath();
        }
    }
    protected override string BigIconPath => $"{ArtName}.png".BigRelicImagePath();
}
