using System.Runtime.CompilerServices;
using EFT;
using EFT.InventoryLogic;
using SAIN.Components;
using SAIN.Models.Enums;
using SAIN.Preset.Shared.GlobalSettings;
using SAIN.SAINComponent.Classes.EnemyClasses;
using SAIN.SAINComponent.Classes.Tactics;
using UnityEngine;

namespace SAIN.SAINComponent.Classes.WeaponFunction;

/// <summary>
/// COMET port (W-opening shot): a PMC that catches an AI target looking away lines up ONE shot before firing, instead of
/// loosing the first round the moment aim is "complete". Gate on the trigger only - SAIN's own aim point, friendly-fire and
/// trigger code are untouched. Default OFF (CloseCombat.OpeningShot).
///
/// Per observer/target pair (SAIN makes one Enemy per observer). The state ends, handing control back to normal shooting,
/// on: pressure on the bot, any second visible enemy, sight lost or re-acquired, weapon change, time-out, or after the shot.
/// Timing is wall-clock seconds (Time.time), never frames. Not game-tested. COMET's "aim at the head" variant is NOT ported:
/// SAIN's own aim-target weights already choose the aim point.
/// </summary>
public static class OpeningShotGate
{
    /// <summary>Only a contact acquired this recently can get an opening shot.</summary>
    private const float FreshSeconds = 1.5f;
    /// <summary>Target facing the bot at or above this (dot) is a threat that is looking at us: no delay.</summary>
    private const float FacingLimit = 0.75f;
    /// <summary>Muzzle must point this close (dot) to the aim point before the delayed shot is allowed.</summary>
    private const float AlignedDot = 0.997f;

    private sealed class State
    {
        public Weapon Weapon;
        public float Deadline;
        public float SightStart;
        public float Settle;
        public float ReadySince = -1f;
        public float AuthorizedAt = -1f;
        public bool Finished;
    }

    // Enemy objects are per observer and collected with it, state included.
    private static readonly ConditionalWeakTable<Enemy, State> _states = new();

    /// <summary>
    /// Called where SAIN is about to shoot when aim is complete (target visible and shootable). Returns the aim-complete value
    /// to use: the input when the gate does not apply, false while the PMC is still lining up the shot.
    /// </summary>
    public static bool Filter(Enemy enemy, BotComponent bot, bool aimComplete)
    {
        var settings = GlobalSettingsClass.Instance?.General?.CloseCombat;
        if (settings == null || !settings.OpeningShot || enemy == null || !enemy.IsAI || bot == null)
        {
            return aimComplete;
        }
        _states.TryGetValue(enemy, out State state);
        if (state != null && state.Finished)
        {
            return aimComplete;
        }
        var shootData = bot.BotOwner.ShootData;
        if (shootData == null || shootData.Shooting)
        {
            return aimComplete;
        }
        float now = Time.time;
        if (state == null
            && (!enemy.Seen
                || now - enemy.Vision.TimeFirstSeen > FreshSeconds
                || enemy.EnemyInfo.PersonalLastShootTime >= 0f))
        {
            return aimComplete;
        }

        var weapon = bot.Player.HandsController?.Item as Weapon;
        bool eligible = weapon != null
            && (state == null || ReferenceEquals(weapon, state.Weapon))
            && IsOpportunity(bot, enemy, weapon);
        float sightStart = enemy.Vision.VisibleStartTime;
        if (state != null && (!eligible || now > state.Deadline || sightStart != state.SightStart))
        {
            state.Finished = true;
            TacticDiagnostics.Count("openingShot.released");
            return aimComplete;
        }
        if (!eligible)
        {
            return aimComplete;
        }
        if (state == null)
        {
            float min = Mathf.Clamp(settings.OpeningShotMinSeconds, 0.2f, 3f);
            float max = Mathf.Max(min, Mathf.Clamp(settings.OpeningShotMaxSeconds, 0.2f, 4f));
            float settle = min + Mathf.Clamp01((enemy.RealDistance - 10f) / 90f) * (max - min);
            state = new State
            {
                Weapon = weapon,
                Settle = settle,
                Deadline = now + FreshSeconds + settle,
                SightStart = sightStart,
            };
            _states.Add(enemy, state);
            TacticDiagnostics.Count("openingShot.started");
        }

        // Same look direction and aim point as SAIN, narrower tolerance for this one shot.
        var toAim = bot.BotOwner.AimingManager.CurrentAiming.EndTargetPoint - bot.Transform.WeaponData.WeaponRoot;
        var look = bot.PlayerComponent.CharacterController.CurrentControlLookDirection;
        bool aligned = aimComplete && toAim.sqrMagnitude > 0.0001f && Vector3.Dot(look, toAim.normalized) >= AlignedDot;
        if (!aimComplete)
        {
            state.ReadySince = -1f;
            return false;
        }
        if (state.ReadySince < 0f)
        {
            state.ReadySince = now;
        }
        if (!aligned || now - state.ReadySince < state.Settle)
        {
            return false;
        }
        state.AuthorizedAt = now;
        return true;
    }

    /// <summary>Called after a shot was fired (PlayerComponent.OnMakingShot). Ends the burst if it was the opening shot.</summary>
    public static void ObserveShot(BotComponent bot, IWeapon weapon)
    {
        var target = bot?.Shoot?.LastShotEnemy;
        if (target == null || !_states.TryGetValue(target, out State state) || state.Finished
            || !ReferenceEquals(state.Weapon, weapon) || bot.ManualShoot.Reason != EShootReason.None)
        {
            return;
        }
        var shootData = bot.BotOwner.ShootData;
        // BSG stamps LastTriggerPressd when the trigger is actually pressed. A burst another system started never matches.
        if (shootData == null || !shootData.Shooting || state.AuthorizedAt < 0f || shootData.LastTriggerPressd != state.AuthorizedAt)
        {
            return;
        }
        state.Finished = true;
        bot.Shoot.EndShoot();
        TacticDiagnostics.Count("openingShot.fired");
    }

    private static bool IsOpportunity(BotComponent bot, Enemy enemy, Weapon weapon)
    {
        if (!bot.Info.Profile.IsPMC || !bot.Player.IsAI || bot.GameEnding || bot.IsDead || !bot.BotActive
            || !ReferenceEquals(bot.GoalEnemy, enemy)
            || bot.ManualShoot.Reason != EShootReason.None
            || bot.BotOwner.WeaponManager.UnderbarrelLauncherController.IsActive
            || weapon.SelectedFireMode is not (Weapon.EFireMode.single or Weapon.EFireMode.fullauto
                or Weapon.EFireMode.semiauto or Weapon.EFireMode.doubleaction)
            || weapon.WeapClass == "grenadeLauncher")
        {
            return false;
        }
        // Only cues this PMC has: where the target faces, incoming fire, other enemies in sight, own movement.
        var toBot = bot.Position - enemy.EnemyPosition;
        toBot.y = 0f;
        var look = enemy.EnemyTransform.LookDirection;
        look.y = 0f;
        if (toBot.sqrMagnitude < 0.001f || look.sqrMagnitude < 0.001f)
        {
            return false;
        }
        bool pressure = bot.BotOwner.Memory.IsUnderFire || bot.Suppression.IsSuppressed
            || enemy.Status.ShotAtMeRecently || enemy.Status.ShotMeRecently
            || bot.EnemyController.VisibleEnemies.Count > 1 || bot.Player.IsSprintEnabled
            || (bot.Medical.TimeLastShot > 0f && bot.Medical.TimeSinceShot < 3f);
        return !pressure && Vector3.Dot(toBot.normalized, look.normalized) < FacingLimit;
    }
}
