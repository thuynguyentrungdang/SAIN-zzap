using System.Runtime.CompilerServices;
using EFT;
using EFT.Ballistics;
using SAIN.Components;
using SAIN.Models.Enums;
using SAIN.Preset.Shared.GlobalSettings;
using SAIN.SAINComponent.Classes.EnemyClasses;
using SAIN.SAINComponent.Classes.Tactics;
using SAIN.SAINComponent.SubComponents.CoverFinder;
using UnityEngine;
using UnityEngine.AI;

namespace SAIN.SAINComponent.Classes;

/// <summary>
/// COMET port (exposed-cover escape): a bot hit at a cover the enemy has found (Spotted) and hit AGAIN while SAIN can find no other
/// cover would stand at the spot (SeekCover's no-cover fallback only dogfights along the path to the enemy). Instead it breaks
/// away: sprints 9 m (then 4 m) sideways or directly away from the shooter to a point on a complete path, preferring a point
/// the shooter has no line to. The exposed origin cover is not offered again during the escape.
/// Default OFF (CloseCombat.ExposedCoverEscape). Not game-tested; all distances and the 6 s window are COMET's numbers.
/// Probing is capped at one NavMesh query per frame across all bots (cost control, not a gameplay timer).
/// </summary>
public static class ExposedCoverEscape
{
    private const float WindowSeconds = 6f;
    private const float AnchorRadiusSqr = 4f;
    private const float FarStep = 9f;
    private const float NearStep = 4f;

    private sealed class Escape
    {
        public CoverPoint Origin;
        public Collider OriginCollider;
        public Vector3 CoverPosition;
        public Vector3 Anchor;
        public Enemy Contact;
        public int ArmedFrame;
        public float Until;
        public bool Repeated;
        public bool Running;
        public int Candidate;
        public NavMeshPath FirstOpenRoute;
        public Vector3 Destination;
        public Vector3 Away;
        public Vector3? KnownShooter;
        public float Started;

        public bool AtOrigin(CoverPoint p) =>
            ReferenceEquals(p.Collider, OriginCollider) && (p.Position - CoverPosition).sqrMagnitude < 1f;

        public bool Rejects(CoverPoint p) => Repeated && AtOrigin(p);

        public bool IsOtherCover(CoverPoint p) => p != null && !AtOrigin(p) && !p.Spotted && !p.CoverData.IsBad;
    }

    private static readonly ConditionalWeakTable<BotComponent, Escape> _escapes = new();
    private static int _lastProbeFrame = -1;

    private static bool Enabled
    {
        get { return GlobalSettingsClass.Instance?.General?.CloseCombat?.ExposedCoverEscape == true; }
    }

    private static Escape Current(BotComponent b)
    {
        if (!_escapes.TryGetValue(b, out Escape e))
        {
            return null;
        }
        var cover = b.Cover;
        if (ReferenceEquals(e.Contact, b.GoalEnemy)
            && Time.time <= e.Until
            && (e.Running || (b.Position - e.Anchor).sqrMagnitude <= AnchorRadiusSqr)
            && !e.IsOtherCover(cover.CoverInUse)
            && !e.IsOtherCover(cover.CoverPoint_MovingTo))
        {
            return e;
        }
        _escapes.Remove(b);
        return null;
    }

    /// <summary>True when this cover point is the exposed origin of an escape that has been triggered (do not offer it).</summary>
    public static bool Rejects(BotComponent b, CoverPoint point)
    {
        if (point == null || !Enabled)
        {
            return false;
        }
        return Current(b)?.Rejects(point) == true;
    }

    /// <summary>Call from SAINCoverClass.GetHit AFTER the held cover has counted the hit (so Spotted is current).</summary>
    public static void ObserveHit(BotComponent b, CoverPoint held, DamageInfo hit)
    {
        if (!Enabled || b == null || b.GoalEnemy == null || b.IsDead || b.GameEnding
            || hit.DamageType != EDamageType.Bullet || hit.DidBodyDamage <= 0f || hit.DelayedDamage)
        {
            return;
        }
        Escape e = Current(b);
        if (e != null)
        {
            if (!e.Running && Time.frameCount != e.ArmedFrame)
            {
                if (!e.Repeated)
                {
                    // The damage event names the shooter but its transform is not evidence: use what the bot remembers,
                    // else the impact direction.
                    string shooter = hit.Player?.iPlayer?.ProfileId;
                    if (shooter != null && b.EnemyController.Enemies.TryGetValue(shooter, out Enemy known))
                    {
                        e.KnownShooter = known.KnownPlaces.LastKnownPosition;
                    }
                    e.Away = e.KnownShooter.HasValue ? e.Anchor - e.KnownShooter.Value : hit.Direction;
                    e.Away.y = 0f;
                    if (e.Away.sqrMagnitude < 0.001f)
                    {
                        e.Away = -b.Transform.LookDirection;
                        e.Away.y = 0f;
                    }
                    e.Away = e.Away.sqrMagnitude > 0.001f ? e.Away.normalized : Vector3.forward;
                    e.Repeated = true;
                    TacticDiagnostics.Count("coverEscape.armed");
                }
                e.Until = Time.time + WindowSeconds;
            }
        }
        else if (held != null && held.Spotted)
        {
            var first = new Escape
            {
                Origin = held,
                OriginCollider = held.Collider,
                CoverPosition = held.Position,
                Anchor = b.Position,
                Contact = b.GoalEnemy,
                ArmedFrame = Time.frameCount,
                Until = Time.time + WindowSeconds,
            };
            if (!first.IsOtherCover(b.Cover.CoverPoint_MovingTo))
            {
                _escapes.Add(b, first);
            }
        }
    }

    /// <summary>
    /// Replaces SeekCover's no-cover fallback call. True = the escape handles movement this tick (caller skips DogFightMove).
    /// </summary>
    public static bool TryEscape(BotComponent b, Enemy enemy)
    {
        if (!Enabled)
        {
            return false;
        }
        Escape e = Current(b);
        if (e == null || !e.Repeated || !ReferenceEquals(enemy, e.Contact))
        {
            return false;
        }
        if (e.Running)
        {
            // SAIN queues a new path behind the one it is cancelling: give it one handoff before testing ownership.
            if ((b.Position - e.Destination).sqrMagnitude > 1f
                && (Time.time - e.Started < 0.35f
                    || (b.Mover.ActivePath != null && b.Mover.ActivePath.Moving
                        && (b.Mover.ActivePath.Destination - e.Destination).sqrMagnitude < 1f)))
            {
                return true;
            }
            _escapes.Remove(b);
            return false;
        }
        if (_lastProbeFrame == Time.frameCount)
        {
            return false;
        }
        _lastProbeFrame = Time.frameCount;

        Vector3? threat = e.KnownShooter;
        Vector3 away = e.Away;
        Vector3 side = new Vector3(-away.z, 0f, away.x);
        if ((b.ProfileId.GetHashCode() & 1) != 0)
        {
            side = -side;
        }
        Vector3 offset = (e.Candidate % 3) switch { 0 => side, 1 => -side, _ => away };
        float distance = e.Candidate < 3 ? FarStep : NearStep;
        e.Candidate++;
        NavMeshPath route = null;
        if (b.Mover.CanGoToPoint(e.Anchor + offset * distance, out NavMeshPath candidate, true, 1f)
            && candidate.status == NavMeshPathStatus.PathComplete)
        {
            Vector3[] corners = candidate.corners;
            if (corners.Length >= 2)
            {
                Vector3 end = corners[corners.Length - 1];
                if (threat.HasValue
                    && Physics.Linecast(end + Vector3.up, threat.Value + Vector3.up, LayersMaskController.HighPolyWithTerrainMask, QueryTriggerInteraction.Ignore))
                {
                    route = candidate;
                }
                else if (e.FirstOpenRoute == null)
                {
                    e.FirstOpenRoute = candidate;
                }
            }
        }
        bool finishedRing = e.Candidate == 3 || e.Candidate == 6;
        if (route == null && (!finishedRing || (e.Candidate == 3 && e.FirstOpenRoute == null)))
        {
            return false;
        }
        route ??= e.FirstOpenRoute;
        if (route != null && b.Mover.RunToPointByWay(route, true, 0.75f, ESprintUrgency.High, false))
        {
            Vector3[] corners = route.corners;
            e.Destination = corners[corners.Length - 1];
            e.Running = true;
            e.Started = Time.time;
            e.Until = Time.time + WindowSeconds;
            TacticDiagnostics.Count("coverEscape.started");
            return true;
        }
        TacticDiagnostics.Count(route == null ? "coverEscape.noReachablePoint" : "coverEscape.moveRefused");
        // Retry only on fresh damage at this spot. Native movement runs in the meantime.
        e.Repeated = false;
        e.ArmedFrame = Time.frameCount;
        e.KnownShooter = null;
        e.FirstOpenRoute = null;
        e.Candidate = 0;
        return false;
    }
}
