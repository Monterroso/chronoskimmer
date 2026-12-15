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
    protected override string PackedIconOutlinePath => "res://Chronoskimmer/images/relics/relic_outline.png";
    protected override string BigIconPath => $"{ArtName}.png".BigRelicImagePath();
}
