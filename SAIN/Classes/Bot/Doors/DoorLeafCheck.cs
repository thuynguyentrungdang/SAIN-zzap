using EFT;
using EFT.Interactive;
using SAIN.Preset.Shared.GlobalSettings;
using UnityEngine;

namespace SAIN.SAINComponent.Classes.Mover;

/// <summary>
/// zzap fork (2026-10-13, user screenshots: bots wedged between an open door leaf and the wall, or between the two leaves of
/// a double door, while aiming at a visible enemy - fine again once the enemy was gone): the moves a bot makes while it fights
/// (dogfight back-off to a random point, diamond-step side taps) only ask the NavMesh, and the pocket behind an open leaf is
/// walkable NavMesh - the leaf is a physics collider only. These checks see the leaf itself.
/// </summary>
public static class DoorLeafCheck
{
    private static int _mask;
    private static readonly Collider[] _buffer = new Collider[32];

    // Door leaves sit on the door layer or on (Door)LowPolyCollider - doordash uses the same two for the collider the player
    // capsule hits. Everything found is filtered down to colliders that belong to a Door.
    private static int Mask
    {
        get
        {
            if (_mask == 0)
            {
                _mask = (1 << LayersMaskController.DoorLayer) | LayerMask.GetMask("DoorLowPolyCollider", "LowPolyCollider");
            }
            return _mask;
        }
    }

    private static bool OpenLeaf(Collider collider)
    {
        if (collider == null)
        {
            return false;
        }
        Door door = collider.GetComponentInParent<Door>();
        return door != null && door.DoorState != EDoorState.Shut && door.DoorState != EDoorState.Locked;
    }

    /// <summary>An open / opening door leaf within <paramref name="radius"/> of a standing body at <paramref name="point"/> (feet).</summary>
    public static bool OpenLeafNear(Vector3 point, float radius)
    {
        int count = Physics.OverlapSphereNonAlloc(point + Vector3.up * 1f, radius, _buffer, Mask, QueryTriggerInteraction.Ignore);
        bool found = false;
        for (int i = 0; i < count && i < _buffer.Length; i++)
        {
            if (OpenLeaf(_buffer[i]))
            {
                found = true;
                break;
            }
        }
        // static buffer: don't keep the raid's colliders alive into the menu (RamCleaner [leak holders] 10/14)
        System.Array.Clear(_buffer, 0, _buffer.Length);
        return found;
    }

    /// <summary>The door of the nearest open (not mid-swing) leaf within <paramref name="radius"/> of a standing body, or null.</summary>
    public static Door OpenLeafDoorNear(Vector3 point, float radius)
    {
        int count = Physics.OverlapSphereNonAlloc(point + Vector3.up * 1f, radius, _buffer, Mask, QueryTriggerInteraction.Ignore);
        Door best = null;
        float bestSq = float.MaxValue;
        for (int i = 0; i < count && i < _buffer.Length; i++)
        {
            Collider c = _buffer[i];
            Door door = c != null ? c.GetComponentInParent<Door>() : null;
            if (door == null || door.DoorState != EDoorState.Open)
            {
                continue;
            }
            float sq = (c.bounds.ClosestPoint(point + Vector3.up * 1f) - (point + Vector3.up * 1f)).sqrMagnitude;
            if (sq < bestSq)
            {
                bestSq = sq;
                best = door;
            }
        }
        System.Array.Clear(_buffer, 0, _buffer.Length);
        return best;
    }

    private static readonly Player[] _near = new Player[16];

    /// <summary>
    /// COMET port (SwingClear, DoorMotionAdapter): is the arc a leaf would sweep from <paramref name="fromAngle"/> to
    /// <paramref name="toAngle"/> free of OTHER doors' leaves and of people? 3 capsules (r 0.12) along the leaf per 10 degrees of
    /// swing. The mover itself is exempt only if the swing does not carry the leaf toward it. Statics are NOT tested here (the
    /// caller's own test does that). Once per swing decision, never per frame; allocation-free. Unknown geometry / overflow = false.
    /// </summary>
    public static bool SweepClear(Door door, float fromAngle, float toAngle, Player owner)
    {
        if (door == null || door.transform.parent == null)
        {
            return false;
        }
        if (GlobalSettingsClass.Instance?.General?.Doors?.SwingPathCheck == false)
        {
            return true;
        }
        var panels = door.CollisionColliders;
        if (panels == null || panels.Count > 16)
        {
            return false;
        }
        Vector3 local = default;
        bool haveLeaf = false;
        for (int i = 0; i < panels.Count; i++)
        {
            Collider panel = panels[i];
            if (panel == null || !panel.enabled || panel.isTrigger || !panel.gameObject.activeInHierarchy)
            {
                continue;
            }
            local = Quaternion.Inverse(door.transform.rotation) * (panel.bounds.center - door.transform.position);
            local.y = 0f;
            float half = local.magnitude;
            if (half >= 0.15f && half <= 2f)
            {
                haveLeaf = true;
                break;
            }
        }
        if (!haveLeaf)
        {
            return false;
        }

        // People near the hinge only (the arc is at most ~2 x 1.8 m from it), gathered once.
        Vector3 hinge = door.transform.position;
        var players = Comfort.Common.Singleton<GameWorld>.Instance?.AllAlivePlayersList;
        if (players == null || players.Count > 256)
        {
            return false;
        }
        int nearCount = 0;
        for (int i = 0; i < players.Count; i++)
        {
            Player p = players[i];
            if (p == null || Mathf.Abs(p.Position.y - hinge.y) > 3f)
            {
                continue;
            }
            Vector3 d = p.Position - hinge;
            d.y = 0f;
            if (d.sqrMagnitude > 16f)
            {
                continue;
            }
            if (nearCount >= _near.Length)
            {
                System.Array.Clear(_near, 0, _near.Length);
                return false;
            }
            _near[nearCount++] = p;
        }

        int mask = Mask;
        int steps = Mathf.Max(1, Mathf.CeilToInt(Mathf.Abs(Mathf.DeltaAngle(fromAngle, toAngle)) / 10f));
        Quaternion baseRotation = door.transform.parent.rotation;
        Quaternion q0 = door.transform.rotation;
        bool clear = true;
        try
        {
            for (int s = 1; s <= steps && clear; s++)
            {
                Quaternion q = door.GetDoorRotation(Mathf.Lerp(fromAngle, toAngle, s / (float)steps)) * baseRotation;
                for (int j = 1; j <= 3 && clear; j++)
                {
                    Vector3 point = hinge + q * (local * (j * 0.6f));
                    point.y = hinge.y + 0.9f;
                    int count = Physics.OverlapCapsuleNonAlloc(point - Vector3.up * 0.5f, point + Vector3.up * 0.5f, 0.12f, _buffer, mask, QueryTriggerInteraction.Ignore);
                    if (count >= _buffer.Length)
                    {
                        clear = false;
                        break;
                    }
                    for (int k = 0; k < count; k++)
                    {
                        Door other = _buffer[k] != null ? _buffer[k].GetComponentInParent<Door>() : null;
                        if (other != null && other != door)
                        {
                            clear = false;
                            break;
                        }
                    }
                    for (int n = 0; n < nearCount && clear; n++)
                    {
                        Player p = _near[n];
                        if (Mathf.Abs(p.Position.y - point.y) > 2f)
                        {
                            continue;
                        }
                        Vector3 diff = p.Position - point;
                        diff.y = 0f;
                        if (diff.sqrMagnitude >= 0.16f)
                        {
                            continue;
                        }
                        if (p == owner)
                        {
                            Vector3 before = hinge + q0 * (local * (j * 0.6f));
                            Vector3 prior = p.Position - before;
                            prior.y = 0f;
                            if (diff.sqrMagnitude >= prior.sqrMagnitude + 0.0001f)
                            {
                                continue; // the swing carries the leaf away from the mover
                            }
                        }
                        clear = false;
                    }
                }
            }
        }
        finally
        {
            System.Array.Clear(_buffer, 0, _buffer.Length);
            System.Array.Clear(_near, 0, _near.Length);
        }
        return clear;
    }

    /// <summary>An open / opening door leaf within <paramref name="distance"/> straight ahead along <paramref name="dir"/> (knee and chest height).</summary>
    public static bool OpenLeafAhead(Vector3 feet, Vector3 dir, float distance)
    {
        int mask = Mask;
        return (Physics.Raycast(feet + Vector3.up * 0.5f, dir, out RaycastHit low, distance, mask, QueryTriggerInteraction.Ignore) && OpenLeaf(low.collider))
            || (Physics.Raycast(feet + Vector3.up * 1.2f, dir, out RaycastHit high, distance, mask, QueryTriggerInteraction.Ignore) && OpenLeaf(high.collider));
    }
}
