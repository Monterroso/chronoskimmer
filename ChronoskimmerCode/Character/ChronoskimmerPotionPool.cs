using BaseLib.Abstracts;
using Chronoskimmer.ChronoskimmerCode.Extensions;
using Godot;

namespace Chronoskimmer.ChronoskimmerCode.Character;

public class ChronoskimmerPotionPool : CustomPotionPoolModel
{
    public override Color LabOutlineColor => ChronoskimmerCharacter.Color;


    public override string BigEnergyIconPath => "charui/big_energy.png".ImagePath();
    public override string TextEnergyIconPath => "charui/text_energy.png".ImagePath();
}
