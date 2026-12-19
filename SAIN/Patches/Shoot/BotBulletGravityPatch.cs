using System;
using System.Reflection;
using EFT;
using EFT.Ballistics;
using HarmonyLib;
using SAIN.Preset.Shared.GlobalSettings;
using SAIN.SAINComponent.Classes.Tactics;
using SAIN.SAINComponent.Classes.WeaponFunction;
using SPT.Reflection.Patching;

namespace SAIN.Patches.Shoot;

/// <summary>
/// zzap 2026-12-19 "Bot Bullets Fall (Gravity)" (F6 ZZAP tab, default OFF): SAIN bots' bullets use EFT player physics
/// (gravity + drag) instead of the AI drag-only trajectory.
/// EFT Shot.method_1 (called by Shot.Create) gives an AI shooter's non-grenade-launcher shot TrajectoryCalculator.Initialize(..., isBotShot: true).
/// Initialize always stores gravity = Physics.gravity; Next() only picks NextForBot (no gravity) because _isBot is true, and nothing
/// steps the trajectory inside Create -> clearing _isBot here makes the shot exactly a player-physics shot.
/// Players, grenade launchers and Fika-observed bots already have _isBot false and exit at that check; vanilla (non-SAIN) bots
/// exit at the SAIN check. Never throws into Create.
/// </summary>
public class BotBulletGravityPatch : ModulePatch
{
    // Once per raid via GameWorld instance id compare (EFT nulls GameWorld.OnDispose after firing it, so a static subscription
    // only reset the flag once). Int id, not a GameWorld ref, so a finished raid's world is not kept alive.
    private static int _loggedWorldId;
    private static bool _loggedError;

    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(Shot), nameof(Shot.Create));
    }

    [PatchPostfix]
    public static void PatchPostfix(Shot __result)
    {
        try
        {
            // Cheapest first: one settings read per shot while OFF.
            if (GlobalSettingsClass.Instance?.General?.CloseCombat?.BotBulletGravity != true)
            {
                return;
            }
            TrajectoryCalculator trajectory = __result?.TrajectoryInfo;
            if (trajectory == null || !trajectory._isBot)
            {
                return;
            }
            if (!BallisticAimMath.ShouldApplyGravity(true, true, SAINEnableClass.GetSAIN(__result.PlayerProfileID, out _)))
            {
                return;
            }
            trajectory._isBot = false;
            TacticDiagnostics.Count("aim.bulletGravity.applied");
            if (AimClass.IsNewRaidForLog(ref _loggedWorldId))
            {
                Logger.LogWarning(
                    $"[SAIN] Bot bullet gravity ON: first SAIN bot shot uses player physics ({__result.Ammo?.TemplateId} v={__result.Speed:0} m/s)"
                );
            }
        }
        catch (Exception ex)
        {
            if (!_loggedError)
            {
                _loggedError = true;
                Logger.LogError($"[SAIN] BotBulletGravityPatch threw (logged once): {ex}");
            }
        }
    }
}
