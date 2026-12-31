using BaseLib.Config;
using System.Reflection;
using Chronoskimmer.ChronoskimmerCode.UI;
using HarmonyLib;
using MegaCrit.Sts2.Core.Modding;

namespace Chronoskimmer.ChronoskimmerCode;

//You're recommended but not required to keep all your code in this package and all your assets in the Chronoskimmer folder.
[ModInitializer(nameof(Initialize))]
public static class MainFile
{
    public const string ModId = "Chronoskimmer"; //Used for resource filepath
    public const string ResPath = $"res://{ModId}";

    public static MegaCrit.Sts2.Core.Logging.Logger Logger { get; } = new(ModId, MegaCrit.Sts2.Core.Logging.LogType.Generic);

    public static void Initialize()
    {
        var assembly = Assembly.GetExecutingAssembly();

        //If you want to use scripts defined in your mod for Godot scenes, uncomment the following line.
        //Godot.Bridge.ScriptManagerBridge.LookupScriptsInAssembly(assembly);

        Harmony harmony = new(ModId);

        harmony.PatchAll(assembly);
        Cards.CardReplacements.KeepTypedCreateCard.Apply(harmony);
        ScryLog.TimeGridSetup.Apply(harmony);
        ModConfigRegistry.Register(ModId, new ChronoskimmerConfig());
        if (ChronoskimmerConfig.TraceDeferredDamage)
            Powers.ChronoskimmerBorrowedTimePower.Trace("damage tracing enabled");
        CombatReadouts.Register();
        ModSounds.TimerTicking.Ensure();
        AcceleratePlayback.Ensure();
        Mechanics.DiscoverySelection.WarmUpPremonition();
    }
}
