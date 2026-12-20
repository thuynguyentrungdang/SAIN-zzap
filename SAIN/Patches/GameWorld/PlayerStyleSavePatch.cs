using System.Reflection;
using HarmonyLib;
using SAIN.Components.BotControllerSpace.Classes;
using SPT.Reflection.Patching;

namespace SAIN.Patches.GameWorld;

/// <summary>
/// zzap: save the player style record at the very start of GameWorld.Dispose. GameWorld raises OnDispose only on the last
/// line of Dispose, and in the field (2026-09-28, an 18-min survived raid) SAIN's OnDispose-based teardown never ran -
/// no RAID SUMMARY while other mods' Dispose patches did. A prefix runs before anything in Dispose can throw.
/// </summary>
public class PlayerStyleSavePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(EFT.GameWorld), nameof(EFT.GameWorld.Dispose));
    }

    [PatchPrefix]
    public static void PatchPrefix(EFT.GameWorld __instance)
    {
        try
        {
            // zzap SimLab: the sim's final report needs the raid's scoreboard before SAIN's raid-end saves clear it.
            SAIN.SimLab.SimLabRunner.OnRaidWorldDisposing();
        }
        catch (System.Exception ex)
        {
            Logger.LogWarning($"[SimLab] final report at GameWorld.Dispose failed: {ex}");
        }
        try
        {
            PlayerStyleRecorder.Instance?.Dispose("gameWorldDispose");
        }
        catch (System.Exception ex)
        {
            Logger.LogWarning($"[PlayerStyle] save at GameWorld.Dispose failed: {ex}");
        }
        // Per-raid teardown. EFT raises GameWorld.OnDispose on the last line of Dispose and nulls it afterwards, so
        // once-only static subscriptions only worked for raid 1 and an earlier throw skipped it entirely. All idempotent.
        try
        {
            // QC: Dispose also runs for the hideout world; only tear down the world this component belongs to.
            var gwc = SAIN.Components.GameWorldComponent.Instance;
            if (gwc != null && (gwc.GameWorld == null || ReferenceEquals(gwc.GameWorld, __instance)))
            {
                gwc.DestroyComponent();
            }
        }
        catch (System.Exception ex)
        {
            Logger.LogWarning($"[Teardown] GameWorldComponent destroy at GameWorld.Dispose failed: {ex}");
        }
        try
        {
            SAINEnableClass.Clear();
        }
        catch (System.Exception ex)
        {
            Logger.LogWarning($"[Teardown] SAINEnableClass clear at GameWorld.Dispose failed: {ex}");
        }
        try
        {
            SAIN.Helpers.DebugGizmos.ClearGizmos();
        }
        catch (System.Exception ex)
        {
            Logger.LogWarning($"[Teardown] DebugGizmos clear at GameWorld.Dispose failed: {ex}");
        }
    }
}
