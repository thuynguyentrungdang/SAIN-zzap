using System;
using System.Collections.Generic;
using EFT;
using EFT.Ballistics;
using SAIN.Components;
using SAIN.Components.CoverFinder;
using SAIN.Helpers;
using SAIN.Models.Enums;
using SAIN.Preset.Shared.Enums;
using SAIN.Preset.Shared.GlobalSettings;
using SAIN.SAINComponent.Classes.EnemyClasses;
using SAIN.SAINComponent.SubComponents.CoverFinder;
using UnityEngine;

namespace SAIN.SAINComponent.Classes;

public enum CoverFinderState
{
    off = 0,
    on = 1,
}

public enum ECoverSeekingState
{
    None,
    NoCover,
    MoveTo,
    Shift,
    HoldInCover,
}

public class SAINCoverClass : BotComponentClassBase
{
    public ECoverSeekingState CoverSeekingState { get; private set; }

    public event Action OnSpottedInCover;

    public CoverPoint CoverInUse { get; private set; }

    /// <summary>zzap: the run to this cover stalled a few metres short (BotDecisionManager.ContinueMoveToCover) - take it as reached.</summary>
    public void AcceptCoverMovingTo()
    {
        if (CoverPoint_MovingTo == null)
        {
            return;
        }
        CoverInUse = CoverPoint_MovingTo;
        CoverPoint_MovingTo = null;
        _shallSprint = false;
        SetCoverSeekingState(ECoverSeekingState.HoldInCover);
    }

    private float _spottedTime;
    public bool SpottedInCover
    {
        get { return _spottedTime > Time.time; }
    }

    public bool HasCover
    {
        get { return CoverInUse != null; }
    }

    public CoverFinderState CurrentCoverFinderState { get; private set; }
    public List<CoverPoint> CoverPoints
    {
        get { return CoverFinder.CoverPoints; }
    }

    public CoverFinderComponent CoverFinder { get; }
    public float LastHitInCoverTime { get; private set; }
    public float TimeSinceLastHitInCover
    {
        get { return Time.time - LastHitInCoverTime; }
    }

    public SAINCoverClass(BotComponent bot)
        : base(bot)
    {
        TickRequirement = ESAINTickState.OnlyNoSleep;
        CoverFinder = bot.GetOrAddComponent<CoverFinderComponent>();
    }

    public override void Init()
    {
        CoverFinder.Init(Bot);
        base.Init();
    }

    public override void ManualUpdate()
    {
        base.ManualUpdate();
        bool active = Bot.HasEnemy;
        ActivateCoverFinder(active);
        if (active)
        {
            createDebug();
        }
    }

    private readonly List<CoverPoint> _coverPoints = [];

    private CoverPoint FindCoverPoint()
    {
        if (CoverPoints.Count == 0)
        {
            return null;
        }

        GetGoodCover(CoverPoints, _coverPoints, Bot.Transform.NavData.Position, Bot);
        if (_coverPoints.Count == 0)
        {
            return null;
        }

        _coverPoints.Sort((x, y) => x.PathData.PathLength.CompareTo(y.PathData.PathLength));
        for (int i = 0; i < _coverPoints.Count; i++)
        {
            CoverPoint coverPoint = _coverPoints[i];
            if (Bot.Mover.GoToCoverPoint(coverPoint, _shallSprint, ESprintUrgency.High))
            {
                return coverPoint;
            }
        }
        //Logger.LogWarning($"[{Bot.name}] No Cover Point found, even though there are {_coverPoints.Count} cover points available.");
        return null;
    }

    /// <summary>
    /// Filter coverpoints, only add good ones to the local list, and calc bot distance to them.
    /// </summary>
    private static void GetGoodCover(List<CoverPoint> coverPoints, List<CoverPoint> localList, Vector3 navPos, BotComponent bot)
    {
        localList.Clear();
        foreach (CoverPoint point in coverPoints)
        {
            // COMET port (CoverExposure): a point the enemy has shot at enough to be "Spotted" is not offered again
            // until its spotted period ends (FindPointInDirection already did this; the main selector did not).
            if (point == null || point.CoverData.IsBad || point.Spotted || (bot != null && ExposedCoverEscape.Rejects(bot, point)))
            {
                continue;
            }

            point.DistanceToBot = point.GetDistance(navPos);
            localList.Add(point);
        }
    }

    private bool CheckStartRun(Enemy enemy, out string reason)
    {
        if (enemy == null || !enemy.EnemyKnown)
        {
            reason = "noEnemy";
            return false;
        }
        if (NoBackTurning(enemy))
        {
            reason = "closeEnemyNoBackTurn";
            return false;
        }
        if (Bot.Decision.CurrentSelfDecision != ESelfActionType.None)
        {
            reason = "doing self operation";
            return true;
        }
        if (CoverInUse != null)
        {
            reason = "inCover";
            return false;
        }
        if (!Player.MovementContext.CanSprint)
        {
            reason = "cantSprint";
            return false;
        }
        //if (Bot.Cover.CoverPoints.Count == 0)
        //{
        //    reason = "noCoverPoints";
        //    return false;
        //}
        if (enemy.IsSniper && Bot.Info.PersonalitySettings.General.ENEMYSNIPER_ALWAYS_SPRINT_COVER)
        {
            reason = "EnemySniperRun";
            return true;
        }
        if (_startRunCoverTimer < Time.time)
        {
            reason = "timeToRun";
            return true;
        }
        // 15:34 sim (user: "shot and returning fire, still walking, never runs"): the 1-2 s walk at the start of every cover
        // move also ran while being shot at. Under fire, run now.
        if (BotOwner.Memory.IsUnderFire)
        {
            reason = "underFireRun";
            return true;
        }

        reason = "dontRunYet";
        return false;
    }

    private bool _noBackTurnActive;
    private float _nextShortDashCount;

    /// <summary>
    /// zzap: an enemy close by and seen just now -> walk to cover facing it instead of sprinting with the back
    /// turned (F6 General > Close Combat (zzap)).
    /// </summary>
    private bool NoBackTurning(Enemy enemy)
    {
        var settings = GlobalSettingsClass.Instance?.General?.CloseCombat;
        bool active = settings != null
            && settings.NoBackTurning
            && !Bot.Info.SkipsZzapCloseCombat(settings.PmcOnly)
            && enemy.Seen
            && (enemy.IsVisible || enemy.TimeSinceSeen < settings.SeenWithin)
            && enemy.KnownPlaces.LastKnownPosition is Vector3 known
            && (known - Bot.Position).magnitude < settings.Distance;
        if (active && settings.SprintIfCoverWithin > 0f && CoverPoint_MovingTo != null)
        {
            Vector3 toCover = CoverPoint_MovingTo.Position - Bot.Position;
            toCover.y = 0f;
            if (toCover.magnitude <= settings.SprintIfCoverWithin)
            {
                if (_nextShortDashCount < Time.time)
                {
                    _nextShortDashCount = Time.time + 2f;
                    SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("close.shortDashToCover");
                }
                active = false;
            }
        }
        if (active != _noBackTurnActive)
        {
            _noBackTurnActive = active;
            if (active)
            {
                SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("close.walkFacingEnemy");
                if (GlobalSettingsClass.Instance.General.SquadCombat.DiagnosticLogs)
                {
                    Logger.LogWarning(
                        $"[CloseCombat] [{Bot.name}] [{Bot.Info.Personality}] enemy close ({(enemy.KnownPlaces.LastKnownPosition.Value - Bot.Position).magnitude:0}m, "
                            + $"seen {(enemy.IsVisible ? "now" : $"{enemy.TimeSinceSeen:0.0}s ago")}) -> walk to cover facing it, no sprint (self={Bot.Decision.CurrentSelfDecision})"
                    );
                }
            }
        }
        return active;
    }

    public bool SprintingToCover
    {
        get { return _shallSprint && Bot.Mover.Moving; }
    }

    private bool _shallSprint;

    public void UpdateCover(Enemy enemy)
    {
        if (Time.time - _timeLastUpdate < GetInterval())
        {
            return;
        }

        _timeLastUpdate = Time.time;

        _shallSprint = CheckStartRun(enemy, out string reason);

        if (CoverInUse != null)
        {
            // Hold in cover
            //if (!CoverInUse.CoverData.IsBad && CoverPoints.Contains(CoverInUse))
            // COMET port (CoverExposure): leave cover the enemy has found (Spotted) instead of holding it until it turns bad.
            if (!CoverInUse.CoverData.IsBad && !CoverInUse.Spotted && !ExposedCoverEscape.Rejects(Bot, CoverInUse))
            {
                Bot.Mover.GoToCoverPoint(CoverInUse, false, ESprintUrgency.High);
                _shallSprint = false;
                SetCoverSeekingState(ECoverSeekingState.HoldInCover);
                return;
            }
            CoverInUse = null;
        }

        // Move to cover
        if (CoverPoint_MovingTo != null && (CoverPoint_MovingTo.Spotted || ExposedCoverEscape.Rejects(Bot, CoverPoint_MovingTo)))
        {
            CoverPoint_MovingTo = null;
        }
        if (CoverPoint_MovingTo != null)
        {
            if (_shallSprint)
            {
                Bot.Mover.ActivePath?.RequestStartSprint(ESprintUrgency.High, $"runToCover, {reason}");
            }
            else
            {
                Bot.Mover.ActivePath?.RequestEndSprint(ESprintUrgency.High, $"noRunToCover, {reason}");
            }

            var pathStatus = CoverPoint_MovingTo.PathDistanceStatus;
            var straightStatus = CoverPoint_MovingTo.StraightDistanceStatus;
            if (straightStatus == CoverStatus.InCover || pathStatus == CoverStatus.InCover)
            {
                CoverInUse = CoverPoint_MovingTo;
                CoverPoint_MovingTo = null;
                _shallSprint = false;
                SetCoverSeekingState(ECoverSeekingState.HoldInCover);
                return;
            }
            if (CoverPoint_MovingTo != null && Bot.Mover.GoToCoverPoint(CoverPoint_MovingTo, _shallSprint, ESprintUrgency.High))
            {
                SetCoverSeekingState(ECoverSeekingState.MoveTo);
                return;
            }
        }

        if (CoverPoint_MovingTo == null)
        {
            CoverPoint_MovingTo = FindCoverPoint();
            if (CoverPoint_MovingTo == null)
            {
                const bool AGGRESSIVE_NO_COVER = true;
                // COMET port (exposed-cover escape): hit again at a spotted cover with no other cover -> break away. Default OFF.
                if (!ExposedCoverEscape.TryEscape(Bot, enemy))
                {
                    Bot.Mover.DogFight.DogFightMove(AGGRESSIVE_NO_COVER, enemy);
                }
                SetCoverSeekingState(ECoverSeekingState.NoCover);
                _shallSprint = false;
            }
            else
            {
                SetCoverSeekingState(ECoverSeekingState.MoveTo);
            }
        }
    }

    private float GetInterval()
    {
        if (CoverInUse == null && CoverPoint_MovingTo == null)
        {
            return 0.05f;
        }
        if (CoverPoint_MovingTo != null)
        {
            return Bot.Mover.Moving ? 1f : 0.05f;
        }
        if (CoverInUse != null)
        {
            return 0.5f;
        }
        return 0.05f;
    }

    private float _timeLastUpdate;

    private void SetCoverSeekingState(ECoverSeekingState behavior)
    {
        if (CoverSeekingState == behavior)
        {
            return;
        }

        switch (behavior)
        {
            case ECoverSeekingState.Shift:
                throw new NotImplementedException();

            case ECoverSeekingState.MoveTo:
                OnStartMoveToCover();
                break;

            case ECoverSeekingState.None:
                CoverInUse = null;
                CoverPoint_MovingTo = null;
                _shallSprint = false;
                return;

            default:
                break;
        }
        CoverSeekingState = behavior;
    }

    public void StopSeekingCover()
    {
        SetCoverSeekingState(ECoverSeekingState.None);
    }

    // zzap (2026-11-30, from COMET by Chazut, MIT - "Native SeekCover to ShiftCover handoff", Client/ShiftCoverOrigin.cs): in a Customs raid a scav went
    // SeekCover -> ShiftCover -> SeekCover 16 times. Stopping SeekCover clears CoverInUse, but the ShiftCover that follows needs
    // that point to compare candidates, found none and ended at once. The cover being left is kept for the ShiftCover that
    // starts right after it (same frame or the next, same enemy) and used once as its comparison point.
    private CoverPoint _shiftOrigin;
    private object _shiftOriginEnemy;
    private int _shiftOriginFrame = -10;

    public void StopSeekingCoverForShift(object enemy)
    {
        _shiftOrigin = CoverInUse;
        _shiftOriginEnemy = enemy;
        _shiftOriginFrame = Time.frameCount;
        StopSeekingCover();
    }

    public CoverPoint TakeShiftOrigin(object enemy)
    {
        CoverPoint origin = Time.frameCount - _shiftOriginFrame <= 1 && ReferenceEquals(enemy, _shiftOriginEnemy) ? _shiftOrigin : null;
        _shiftOrigin = null;
        _shiftOriginEnemy = null;
        return origin;
    }

    // zzap (2026-11-30, user "fix the cover ping-pong"; Customs raid: Bot26 shifted (206,8) -> (199,7) and walked back 6 times in
    // 90 s): a ShiftCover that reached its taller point ends, and the SeekCover that follows has no cover in use, so
    // FindCoverPoint - sorting by path lengths still measured from the old spot - walked back to the old cover, where the next
    // shift began. The point reached is handed to that SeekCover once (within a second, same enemy) and held as its cover.
    private CoverPoint _shiftedCover;
    private object _shiftedEnemy;
    private float _shiftedTime = -10f;

    public void HandOverShiftedCover(CoverPoint point, object enemy)
    {
        _shiftedCover = point;
        _shiftedEnemy = enemy;
        _shiftedTime = Time.time;
    }

    public bool TakeShiftedCover(object enemy)
    {
        CoverPoint point = _shiftedCover;
        string fail = point == null ? "none"
            : Time.time - _shiftedTime > 1f ? "late"
            : !ReferenceEquals(enemy, _shiftedEnemy) ? "otherEnemy"
            : point.CoverData.IsBad ? "bad"
            : CoverInUse != null ? "held"
            : null;
        _shiftedCover = null;
        _shiftedEnemy = null;
        if (fail != null)
        {
            SAIN.SAINComponent.Classes.Tactics.TacticDiagnostics.Count("cover.shift.take." + fail);
            return false;
        }
        CoverInUse = point;
        CoverPoint_MovingTo = null;
        _shallSprint = false;
        SetCoverSeekingState(ECoverSeekingState.HoldInCover);
        return true;
    }

    private void OnStartMoveToCover()
    {
        _startRunCoverTimer = Time.time + (_runToCoverTime * UnityEngine.Random.Range(_runToCoverTimeRandomMin, _runToCoverTimeRandomMax));
    }

    private const float _runToCoverTime = 1.5f;
    private const float _runToCoverTimeRandomMin = 0.66f;
    private const float _runToCoverTimeRandomMax = 1.33f;
    private float _startRunCoverTimer;

    public CoverPoint CoverPoint_MovingTo { get; private set; }

    private bool CheckMoveToCover(CoverPoint coverPoint, bool sprint)
    {
        if (coverPoint != null && !coverPoint.CoverData.IsBad && Bot.Mover.GoToCoverPoint(coverPoint, sprint, ESprintUrgency.High))
        {
            return true;
        }
        return false;
    }

    public override void Dispose()
    {
        try
        {
            CoverFinder?.Dispose();
        }
        catch { }
        if (_debugCoverObject != null)
        {
            DebugGizmos.DestroyLabel(_debugCoverObject);
            _debugCoverObject = null;
        }
        base.Dispose();
    }

    public CoverPoint FindPointInDirection(Vector3 direction, float dotThreshold = 0.33f, float minDistance = 8f)
    {
        Vector3 botPosition = Bot.Position;
        for (int i = 0; i < CoverPoints.Count; i++)
        {
            CoverPoint point = CoverPoints[i];
            if (point != null && !point.Spotted && !point.CoverData.IsBad)
            {
                Vector3 coverPosition = point.Position;
                Vector3 directionToPoint = botPosition - coverPosition;

                if (
                    directionToPoint.sqrMagnitude > minDistance * minDistance
                    && Vector3.Dot(directionToPoint.normalized, direction.normalized) > dotThreshold
                )
                {
                    return point;
                }
            }
        }
        return null;
    }

    private void createDebug()
    {
#if DEBUG
        if (SAINPlugin.DebugMode && CoverInUse != null)
        {
            DebugGizmos.DrawSphere(CoverInUse.Position, 0.1f, Color.cyan, 0.02f, $"[{Bot.name}] Cover In Use");
            DebugGizmos.DrawLine(CoverInUse.Position, Bot.Position + Vector3.up, Color.cyan, 0.075f, 0.02f, true);
        }
#endif
    }

    public void GetHit(DamageInfo DamageInfo, EBodyPart bodyPart, float floatVal)
    {
        if (CoverInUse != null)
        {
            bool wasSpotted = CoverInUse.Spotted;
            LastHitInCoverTime = Time.time;
            CoverInUse.GetHit(DamageInfo, bodyPart, Bot.GoalEnemy);
            if (CoverInUse.Spotted && !wasSpotted)
            {
                _spottedTime = Time.time + SpottedCoverPoint.SPOTTED_PERIOD;
                OnSpottedInCover?.Invoke();
            }
        }
        // COMET port (exposed-cover escape): after the cover has counted the hit. Default OFF.
        ExposedCoverEscape.ObserveHit(Bot, CoverInUse, DamageInfo);
    }

    public void ActivateCoverFinder(bool value)
    {
        if (value)
        {
            CoverFinder?.LookForCover();
            CurrentCoverFinderState = CoverFinderState.on;
        }
        if (!value)
        {
            CoverFinder?.StopLooking();
            CurrentCoverFinderState = CoverFinderState.off;
        }
    }

    //public void CheckResetCoverInUse()
    //{
    //    if (CoverInUse != null && CoverInUse.CoverData.IsBad)
    //    {
    //        CoverInUse = null;
    //        return;
    //    }
    //
    //    ECombatDecision decision = Bot.Decision.CurrentCombatDecision;
    //    if (decision != ECombatDecision.MoveToCover
    //        && decision != ECombatDecision.RunToCover
    //        && decision != ECombatDecision.Retreat
    //        && decision != ECombatDecision.HoldInCover
    //        && decision != ECombatDecision.ShiftCover)
    //    {
    //        CoverInUse = null;
    //    }
    //}

    public void SortPointsByPathDist()
    {
        CoverFinderComponent.OrderPointsByPathDist(CoverPoints);
    }

    public bool TrySetProneConditional(Enemy enemy)
    {
        var myMoveSettings = Bot.Info.FileSettings.Move;

        bool shallProne =
            myMoveSettings.PRONE_TOGGLE && GlobalSettingsClass.Instance.Move.PRONE_TOGGLE && Bot.Mover.Prone.ShallProneHide(enemy);
        if (
            shallProne
            && (
                Bot.Decision.CurrentSelfDecision != ESelfActionType.None
                || (myMoveSettings.PRONE_SUPPRESS_TOGGLE && Bot.Suppression.IsHeavySuppressed)
            )
        )
        {
            Bot.Mover.Prone.SetProne(true);
            return true;
        }

        //const float minCoverHeightToProne = 0.5f;
        //var point = CoverInUse;
        //if (point != null && shallProne && point.Collider.bounds.size.y < minCoverHeightToProne)
        //{
        //    Bot.Mover.Prone.SetProne(true);
        //    return true;
        //}
        Bot.Mover.Prone.SetProne(false);
        return false;
    }

    public bool CheckLimbsForCover(Enemy enemy)
    {
        if (enemy?.EnemyTransform == null)
        {
            return false;
        }

        var target = enemy.EnemyTransform.WeaponData.WeaponRoot;
        const float rayDistance = 3f;
        if (CheckLimbForCover(BodyPartType.leftLeg, target, rayDistance) || CheckLimbForCover(BodyPartType.leftArm, target, rayDistance))
        {
            return true;
        }
        else if (
            CheckLimbForCover(BodyPartType.rightLeg, target, rayDistance) || CheckLimbForCover(BodyPartType.rightArm, target, rayDistance)
        )
        {
            return true;
        }
        return false;
    }

    private bool CheckLimbForCover(BodyPartType bodyPartType, Vector3 target, float dist = 2f)
    {
        var position = BotOwner.MainParts[bodyPartType].Position;
        Vector3 direction = target - position;
        return Physics.Raycast(position, direction, dist, LayersMaskController.HighPolyWithTerrainMask);
    }

    private DebugLabel _debugCoverObject;
}
