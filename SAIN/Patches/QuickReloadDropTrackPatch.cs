using System;
using System.Reflection;
using EFT;
using EFT.Interactive;
using EFT.InventoryLogic;
using HarmonyLib;
using SAIN.SAINComponent.Classes.WeaponFunction;
using SPT.Reflection.Patching;
using UnityEngine;

namespace SAIN.Patches.Shoot;

/// <summary>
/// COMET port (W04): remembers the LootItem a bot's quick reload dropped (QuickReloadPatch marks the expected drop first), so
/// PostCombatAction can send the bot back for it. Cheap early-outs: only magazines, only a bot that was just marked.
/// Same 9-argument GameWorld.ThrowItem overload COMET patches (verified in the 4.1 source).
/// </summary>
public class QuickReloadDropTrackPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(
            typeof(EFT.GameWorld),
            nameof(EFT.GameWorld.ThrowItem),
            new[]
            {
                typeof(Item),
                typeof(IPlayer),
                typeof(Vector3),
                typeof(Quaternion),
                typeof(Vector3),
                typeof(Vector3),
                typeof(bool),
                typeof(bool),
                typeof(float),
            }
        );
    }

    [PatchPostfix]
    public static void Postfix(Item item, IPlayer player, LootItem __result)
    {
        try
        {
            DroppedMagazineRecovery.OnThrown(item, player, __result);
        }
        catch (Exception ex)
        {
            Logger.LogWarning($"SAIN: magazine drop tracking failed: {ex.GetType().Name}: {ex.Message}");
        }
    }
}
