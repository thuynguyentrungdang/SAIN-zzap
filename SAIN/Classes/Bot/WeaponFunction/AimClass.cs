using System;
using EFT;
using SAIN.Classes;
using SAIN.Components;
using SAIN.Preset.Shared.GlobalSettings;
using SAIN.SAINComponent.Classes.EnemyClasses;
using SAIN.SAINComponent.Classes.Info;
using UnityEngine;

namespace SAIN.SAINComponent.Classes.WeaponFunction;

public class AimClass : BotComponentClassBase, IBotClass
{
    public AimClass(BotComponent sain)
        : base(sain)
    {
        TickRequirement = ESAINTickState.OnlyNoSleep;
    }

    public event Action<bool> OnAimAllowedOrBlocked;

    public bool CanAim { get; private set; }

    public float LastAimTime { get; set; }

    public AimStatus AimStatus
    {
        get
        {
            IBotAiming aim = BotOwner.AimingManager.CurrentAiming;
            if (aim is BotAimingData aimClass)
            {
                return aimClass._status;
            }
            if (aim != null && aim.IsReady)
            {
                return AimStatus.AimComplete;
            }
            return AimStatus.NoTarget;
        }
        set
        {
            if (BotOwner?.AimingManager?.CurrentAiming is BotAimingData aimClass)
            {
                aimClass._status = value;
            }
        }
    }

    public override void ManualUpdate()
    {
        checkCanAim();
        CheckLoseTarget();
        base.ManualUpdate();
    }

    public bool AimAtTarget(Vector3 shootPoint, Enemy enemy, out bool AimComplete, IBotAiming currentAiming, BotComponent bot)
    {
        BotOwner botOwner = bot.BotOwner;
        BotWeaponManager weaponManager = botOwner.WeaponManager;
        if (!weaponManager.HaveBullets || weaponManager.Reload.Reloading)
        {
            botOwner.ShootData.EndShoot();
            AimComplete = false;
            Bot.Aim.LoseAimTarget();
            return false;
        }

        Vector3 firePort = bot.Transform.WeaponData.FirePort;
        // zzap 2026-12-19: drop offset from BallisticAimMath. Settings read per call (F6 edits apply live).
        // Gravity OFF = old closed form x slider (slider 1 = identical to before). Gravity ON = drag-aware 2-sim, cached per bot.
        var closeCombat = GlobalSettingsClass.Instance?.General?.CloseCombat;
        bool gravityOn = closeCombat?.BotBulletGravity == true;
        float slider = BallisticAimMath.ClampSlider(closeCombat?.AimDropCompensation ?? 1f);
        WeaponInfo weaponInfo = bot.PlayerComponent?.Equipment?.CurrentWeaponInfo;
        float bulletSpeed = weaponInfo != null ? weaponInfo.BulletSpeed : BallisticAimMath.FALLBACK_BULLET_SPEED;
        Vector3 displacement = shootPoint - firePort;
        float hDist = new Vector3(displacement.x, 0, displacement.z).magnitude;
        float hDiff = displacement.y;
        // Not aiming before, or a different enemy: snap the smoother (below) and re-roll the drop multiplier.
        bool startedAiming = AimStatus == AimStatus.NoTarget || enemy != _lastAimEnemy;
        float drop;
        if (!gravityOn)
        {
            drop = BallisticAimMath.ClosedFormDropOffset(hDist, hDiff, bulletSpeed, BallisticAimMath.LEGACY_GRAVITY);
        }
        else
        {
            bool hasData = weaponInfo != null && weaponInfo.HasBallisticData;
            float mass = hasData ? weaponInfo.BulletMassGram : 0f;
            float diam = hasData ? weaponInfo.BulletDiameterMm : 0f;
            float bc = hasData ? weaponInfo.BallisticCoef : 0f;
            if (_dropCache.Matches(hDist, hDiff, bulletSpeed, mass, diam, bc))
            {
                drop = _dropCache.Offset;
            }
            else
            {
                drop = BallisticAimMath.DragAwareDropOffset(hDist, hDiff, bulletSpeed, mass, diam, bc, -Physics.gravity.y);
                _dropCache.Store(hDist, hDiff, bulletSpeed, mass, diam, bc, drop);
                if (hasData && IsNewRaidForLog(ref _dragAwareLogWorldId))
                {
                    Logger.LogWarning(
                        $"[SAIN] Drag-aware aim: {weaponInfo.Weapon?.ShortName} ({weaponInfo.AmmoCaliber}) v={bulletSpeed:0} m/s d={hDist:0.0}m offset={drop:0.000}m (slider {slider:0.00})"
                    );
                }
            }
        }
        float appliedDrop = drop * slider;
        // Per-bot drop multiplier in [1-r, 1+r], drop only (lead untouched), after the cache. r = 0: no RNG, offset unchanged.
        float randomization = BallisticAimMath.ClampRandomization(closeCombat?.AimDropRandomization ?? 0f);
        if (randomization > 0f)
        {
            float now = Time.time;
            if (BallisticAimMath.ShouldRerollDrop(startedAiming, now, _dropRollTime))
            {
                _dropRollU = UnityEngine.Random.value;
                _dropRollTime = now;
            }
            appliedDrop = BallisticAimMath.ApplyRandomization(appliedDrop, randomization, _dropRollU);
        }
        _appliedDrop = appliedDrop;
        Vector3 ballisticOffset = PlayerMovementController.Util.CalculateBallisticOffset(
            firePort,
            shootPoint,
            enemy.EnemyPlayer.Velocity,
            _appliedDrop,
            bulletSpeed
        );
        Vector3 aimPoint = shootPoint + ballisticOffset;

        var smoother = enemy.PositionSmoother;

        // If we weren't previously aiming, reset smoothing.
        if (startedAiming)
        {
            smoother.Snap(aimPoint);
            _lastAimEnemy = enemy;
        }

        // Feed desired aim point to the smoother to account for enemy movement.
        smoother.Update(aimPoint, enemy.EnemyPlayer.Velocity, Time.deltaTime);

        // Input the final aim point to EFT's bot aim system.
        currentAiming.SetTarget(smoother.Position);

        // Gravity ON: the barrel points `_appliedDrop` above the target but the bullet arcs down onto it, so check the straight
        // line fire port -> target instead (error vs the arc <= drop/4 mid-flight, zero at both ends). Gravity OFF: barrel line.
        Vector3 pointDirection = bot.Transform.WeaponData.PointDirection;
        Vector3 friendlyFireDirection =
            gravityOn && _appliedDrop > 0f
                ? (pointDirection * currentAiming.LastDist2Target - Vector3.up * _appliedDrop).normalized
                : pointDirection;
        if (
            !bot.FriendlyFire.UpdateFriendlyFireStatus(
                currentAiming.LastDist2Target,
                bot.Transform.WeaponData.FirePort,
                friendlyFireDirection,
                bot
            )
        )
        {
            botOwner.ShootData.EndShoot();
            AimComplete = false;
            Bot.Aim.LoseAimTarget();
            return false;
        }
        currentAiming.NodeUpdate();
        Bot.Steering.LookToPoint(currentAiming.EndTargetPoint);
        AimComplete =
            currentAiming.IsReady
            && (botOwner.ShootData.Shooting || Bot.Steering.IsLookingAtPoint(currentAiming.EndTargetPoint, out float dot, 0.85f));
        return true;
    }

    private Enemy _lastAimEnemy;

    // zzap 2026-12-19 bullet drop: per-bot drag-aware cache (no alloc) + the drop actually applied this tick (for the FF line).
    private DragDropCache _dropCache;
    private float _appliedDrop;

    // AimDropRandomization: uniform roll behind the per-bot drop multiplier + game time of the last roll.
    private float _dropRollU = 0.5f;
    private float _dropRollTime;

    // Once per raid: first drag-aware compute is logged as evidence the feature ran.
    private static int _dragAwareLogWorldId;

    /// <summary>
    /// Once-per-raid log gate: true (and remembers the world's instance id) when the current GameWorld differs from the one
    /// last logged in. Stores an int id, not the GameWorld, so a static never keeps a finished raid's world alive.
    /// Replaces GameWorld.OnDispose resets (EFT nulls that event after the first raid end). No world -> no log. No alloc.
    /// </summary>
    public static bool IsNewRaidForLog(ref int lastLoggedWorldId)
    {
        GameWorld world = Comfort.Common.Singleton<GameWorld>.Instance;
        if (world == null)
        {
            return false;
        }
        int id = world.GetInstanceID();
        if (id == lastLoggedWorldId)
        {
            return false;
        }
        lastLoggedWorldId = id;
        return true;
    }

    private void checkCanAim()
    {
        bool couldAim = CanAim;
        CanAim = canAim();
        if (couldAim != CanAim)
        {
            OnAimAllowedOrBlocked?.Invoke(CanAim);
        }
    }

    private bool canAim()
    {
        if (Player.IsSprintEnabled)
        {
            return false;
        }
        if (BotOwner.WeaponManager.Reload.Reloading)
        {
            //return false;
        }
        if (!Bot.HasEnemy)
        {
            //return false;
        }
        return true;
    }

    public void LoseAimTarget()
    {
        if (BotOwner.AimingManager.CurrentAiming is BotAimingData aimClass && aimClass._status != AimStatus.NoTarget)
        {
            aimClass._status = AimStatus.NoTarget;
        }
    }

    private void CheckLoseTarget()
    {
        var weaponManager = BotOwner.WeaponManager;
        if (!CanAim || !weaponManager.HaveBullets || weaponManager.Reload.Reloading)
        {
            LoseAimTarget();
            BotOwner.ShootData?.EndShoot();
        }
    }
}
