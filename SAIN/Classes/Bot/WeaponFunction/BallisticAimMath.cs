using System;

namespace SAIN.SAINComponent.Classes.WeaponFunction;

/// <summary>
/// Bullet drop aim compensation for SAIN bots (AimClass) + the gravity switch rule (BotBulletGravityPatch).
/// Unity-free so the regression tests can link it.
///
/// EFT 4.1 facts this ports (read 2026-12-19):
///   TrajectoryCalculator.NextForPlayer: a = gravity + slowdown * -(G1(|v|) * kbc) * |v|^2 / (2 m) * v/|v|;
///     p += v*0.01 + 5e-5*a; v += a*0.01. NextForBot = same without gravity (AI shots, grenade launchers excepted).
///     kbc = m * 0.0014223 / (d^2 * BC), slowdown = 1.2 * d^2 * PI / 4 (m in kg, d in m).
///   Shot.CalculateG1DragCoefficient: INDEX lookup floor(v/343/0.05), table is not uniform after index 12 - copied verbatim.
///
/// Drag-aware offset = 2-sim fixed point (sim aims at the line of sight, then at LOS + first correction).
/// Worked examples (flat, g 9.81; residual = where the bullet lands vs target):
///   5.56 M855 922 m/s @300 m: 0.738 m up (old formula 0.52 -> 22 cm low with gravity on)
///   9x19 PST 457 m/s @200 m: 1.973 m up (old 0.94 -> 1.03 m low)
///   40x46 M433 76 m/s @100 m: 9.02 m up
/// Bad ammo data (mass/diameter/BC/speed &lt;= 0), d &lt; 0.01 m, more than 3 s of flight or a non-finite result fall back to
/// the old closed form (ClosedFormDropOffset).
/// </summary>
internal static class BallisticAimMath
{
    public const float DT = 0.01f;
    public const int MAX_STEPS = 300;

    /// <summary>The old SAIN formula's literal gravity (PlayerMovementController.Util default). Gravity OFF keeps it for parity.</summary>
    public const float LEGACY_GRAVITY = 9.81f;

    /// <summary>WeaponInfo.BulletSpeed default; used when a bot has no weapon info.</summary>
    public const float FALLBACK_BULLET_SPEED = 600f;

    public const float SLIDER_MAX = 1.5f;
    public const float DIST_BUCKET_M = 1f;
    public const float HEIGHT_BUCKET_M = 0.5f;

    // EFT Shot.G1 (Shot.cs:1186-1266), 79 entries, verbatim.
    private static readonly float[] G1Mach =
    {
        0f, 0.05f, 0.1f, 0.15f, 0.2f, 0.25f, 0.3f, 0.35f, 0.4f, 0.45f,
        0.5f, 0.55f, 0.6f, 0.7f, 0.725f, 0.75f, 0.775f, 0.8f, 0.825f, 0.85f,
        0.875f, 0.9f, 0.925f, 0.95f, 0.975f, 1f, 1.025f, 1.05f, 1.075f, 1.1f,
        1.125f, 1.15f, 1.2f, 1.25f, 1.3f, 1.35f, 1.4f, 1.45f, 1.5f, 1.55f,
        1.6f, 1.65f, 1.7f, 1.75f, 1.8f, 1.85f, 1.9f, 1.95f, 2f, 2.05f,
        2.1f, 2.15f, 2.2f, 2.25f, 2.3f, 2.35f, 2.4f, 2.45f, 2.5f, 2.6f,
        2.7f, 2.8f, 2.9f, 3f, 3.1f, 3.2f, 3.3f, 3.4f, 3.5f, 3.6f,
        3.7f, 3.8f, 3.9f, 4f, 4.2f, 4.4f, 4.6f, 4.8f, 5f,
    };

    private static readonly float[] G1Ballist =
    {
        0.2629f, 0.2558f, 0.2487f, 0.2413f, 0.2344f, 0.2278f, 0.2214f, 0.2155f, 0.2104f, 0.2061f,
        0.2032f, 0.202f, 0.2034f, 0.2165f, 0.223f, 0.2313f, 0.2417f, 0.2546f, 0.2706f, 0.2901f,
        0.3136f, 0.3415f, 0.3734f, 0.4084f, 0.4448f, 0.4805f, 0.5136f, 0.5427f, 0.5677f, 0.5883f,
        0.6053f, 0.6191f, 0.6393f, 0.6518f, 0.6589f, 0.6621f, 0.6625f, 0.6607f, 0.6573f, 0.6528f,
        0.6474f, 0.6413f, 0.6347f, 0.628f, 0.621f, 0.6141f, 0.6072f, 0.6003f, 0.5934f, 0.5867f,
        0.5804f, 0.5743f, 0.5685f, 0.563f, 0.5577f, 0.5527f, 0.5481f, 0.5438f, 0.5397f, 0.5325f,
        0.5264f, 0.5211f, 0.5168f, 0.5133f, 0.5105f, 0.5084f, 0.5067f, 0.5054f, 0.504f, 0.503f,
        0.5022f, 0.5016f, 0.501f, 0.5006f, 0.4998f, 0.4995f, 0.4992f, 0.499f, 0.4988f,
    };

    public static int G1Count => G1Mach.Length;

    /// <summary>Exact port of Shot.CalculateG1DragCoefficient (Shot.cs:767-782), index quirk included.</summary>
    public static float G1Drag(float velocity)
    {
        int num = (int)MathF.Floor(velocity / 343f / 0.05f);
        if (num <= 0)
        {
            return 0f;
        }
        if (num > G1Mach.Length - 1)
        {
            return G1Ballist[G1Ballist.Length - 1];
        }
        float num2 = G1Mach[num - 1] * 343f;
        float num3 = G1Mach[num] * 343f;
        float ballist = G1Ballist[num - 1];
        return (G1Ballist[num] - ballist) / (num3 - num2) * (velocity - num2) + ballist;
    }

    /// <summary>
    /// EFT player-physics flight in the vertical plane (x = horizontal, y = up, start at 0,0). Height y where the bullet
    /// crosses x = targetX (linear between steps). False when it takes more than MAX_STEPS (3 s) or goes non-finite.
    /// </summary>
    public static bool TrySimulateY(float v0, float angleRad, float massGram, float diamMm, float bc, float gravity, float targetX, out float y)
    {
        y = 0f;
        float m = massGram / 1000f;
        float mx2 = m * 2f;
        float d = diamMm / 1000f;
        float kbc = m * 0.0014223f / (d * d * bc);
        float slowdown = 1.2f * (d * d * 3.1415927f / 4f);
        float vx = v0 * MathF.Cos(angleRad);
        float vy = v0 * MathF.Sin(angleRad);
        float px = 0f;
        float py = 0f;
        for (int i = 0; i < MAX_STEPS; i++)
        {
            float mag = MathF.Sqrt(vx * vx + vy * vy);
            // Unity Vector3.normalized returns zero at |v| <= 1e-5: no drag term then.
            float k = mag > 1e-5f ? slowdown * -(G1Drag(mag) * kbc) * mag * mag / mx2 / mag : 0f;
            float ax = k * vx;
            float ay = -gravity + k * vy;
            float nx = px + vx * DT + 5E-05f * ax;
            float ny = py + vy * DT + 5E-05f * ay;
            if (nx >= targetX)
            {
                float a = (targetX - px) / (nx - px);
                y = py + a * (ny - py);
                return IsFinite(y);
            }
            if (!IsFinite(nx) || !IsFinite(ny))
            {
                return false;
            }
            px = nx;
            py = ny;
            vx += ax * DT;
            vy += ay * DT;
        }
        return false;
    }

    /// <summary>
    /// Vertical aim offset (m, up) that makes an EFT player-physics bullet land on a target hDist away horizontally and
    /// hDiff higher. Any guard -> ClosedFormDropOffset with the same gravity.
    /// </summary>
    public static float DragAwareDropOffset(float hDist, float hDiff, float v0, float massGram, float diamMm, float bc, float gravity)
    {
        if (!(hDist >= 0.01f) || !IsFinite(hDist) || !IsFinite(hDiff) || !(v0 > 0f) || !(massGram > 0f) || !(diamMm > 0f) || !(bc > 0f)
            || !(gravity > 0f) || !IsFinite(v0) || !IsFinite(gravity))
        {
            return ClosedFormDropOffset(hDist, hDiff, v0, gravity);
        }
        if (!TrySimulateY(v0, MathF.Atan2(hDiff, hDist), massGram, diamMm, bc, gravity, hDist, out float y1))
        {
            return ClosedFormDropOffset(hDist, hDiff, v0, gravity);
        }
        float o1 = hDiff - y1;
        if (!TrySimulateY(v0, MathF.Atan2(hDiff + o1, hDist), massGram, diamMm, bc, gravity, hDist, out float y2))
        {
            return ClosedFormDropOffset(hDist, hDiff, v0, gravity);
        }
        float o2 = o1 + (hDiff - y2);
        return IsFinite(o2) ? o2 : ClosedFormDropOffset(hDist, hDiff, v0, gravity);
    }

    /// <summary>
    /// Exact port of the old SAIN formula (PlayerMovementController.Util CalculateSimpleBallisticOffset + CalculateTimeOfFlight,
    /// drag-less, aims for the flat-fire angle). Same float operation order and the same double-precision Mathf calls
    /// (Mathf.Sqrt/Atan/Cos = (float)Math.X) so gravity OFF + slider 1 aims exactly as before. 0 when hDist &lt; 0.01,
    /// unreachable (discriminant &lt; 0), time &lt;= 0, or (new) gravity &lt;= 0 / non-finite result.
    /// </summary>
    public static float ClosedFormDropOffset(float hDist, float hDiff, float v, float gravity)
    {
        if (!(hDist >= 0.01f) || !(gravity > 0f))
        {
            return 0f;
        }
        float muzzleVelocity = v;
        float discriminant =
            muzzleVelocity * muzzleVelocity * muzzleVelocity * muzzleVelocity
            - gravity * (gravity * hDist * hDist + 2 * hDiff * muzzleVelocity * muzzleVelocity);
        if (discriminant < 0)
        {
            return 0f;
        }
        float tanTheta = (muzzleVelocity * muzzleVelocity - (float)Math.Sqrt(discriminant)) / (gravity * hDist);
        float launchAngle = (float)Math.Atan(tanTheta);
        float horizontalVelocity = muzzleVelocity * (float)Math.Cos(launchAngle);
        float timeOfFlight = hDist / horizontalVelocity;
        if (timeOfFlight <= 0)
        {
            return 0f;
        }
        float verticalDrop = 0.5f * gravity * timeOfFlight * timeOfFlight;
        return IsFinite(verticalDrop) ? verticalDrop : 0f;
    }

    /// <summary>Lead time = distance / muzzle speed (old formula). 0 for speed &lt;= 1 (old gave Infinity at 0).</summary>
    public static float LeadTimeSeconds(float dist, float v)
    {
        return v > 1f ? dist / v : 0f;
    }

    /// <summary>Bot bullet gravity: setting on, the shot is an EFT bot shot (drag-only trajectory), and the shooter is a SAIN bot.</summary>
    public static bool ShouldApplyGravity(bool settingOn, bool isBotShot, bool isSainBot)
    {
        return settingOn && isBotShot && isSainBot;
    }

    /// <summary>Slider 0..1.5. NaN = 1 (default, status quo).</summary>
    public static float ClampSlider(float slider)
    {
        if (float.IsNaN(slider))
        {
            return 1f;
        }
        return slider < 0f ? 0f : slider > SLIDER_MAX ? SLIDER_MAX : slider;
    }

    /// <summary>Seconds between drop-multiplier re-rolls while a bot keeps aiming (AimDropRandomization).</summary>
    public const float DROP_REROLL_SECONDS = 3f;

    /// <summary>Randomization 0..1. NaN = 0 (default, off).</summary>
    public static float ClampRandomization(float r)
    {
        if (float.IsNaN(r))
        {
            return 0f;
        }
        return r < 0f ? 0f : r > 1f ? 1f : r;
    }

    /// <summary>Drop multiplier in [1-r, 1+r] from a uniform roll u01 in [0,1] (clamped; NaN = 0.5 = 1x). r &lt;= 0 -> exactly 1.</summary>
    public static float RollMultiplier(float r, float u01)
    {
        r = ClampRandomization(r);
        if (r == 0f)
        {
            return 1f;
        }
        float u = float.IsNaN(u01) ? 0.5f : u01 < 0f ? 0f : u01 > 1f ? 1f : u01;
        return 1f - r + 2f * r * u;
    }

    /// <summary>
    /// Randomized drop offset. r = 0 -> drop unchanged (bit-identical). Otherwise zero / negative / NaN drop -> 0, else drop x RollMultiplier.
    /// Applied to the drop offset only (lead is computed separately and never scaled).
    /// </summary>
    public static float ApplyRandomization(float drop, float r, float u01)
    {
        if (ClampRandomization(r) == 0f)
        {
            return drop;
        }
        if (!(drop > 0f) || !IsFinite(drop))
        {
            return 0f;
        }
        return drop * RollMultiplier(r, u01);
    }

    /// <summary>
    /// Re-roll the drop multiplier: bot just started aiming (new target / was not aiming), or DROP_REROLL_SECONDS of game time
    /// passed since the last roll. Negative or non-finite elapsed (clock reset, NaN) also re-rolls. Frame-rate independent.
    /// </summary>
    public static bool ShouldRerollDrop(bool startedAiming, float now, float lastRollTime)
    {
        if (startedAiming)
        {
            return true;
        }
        float elapsed = now - lastRollTime;
        return !(elapsed >= 0f) || float.IsInfinity(elapsed) || elapsed >= DROP_REROLL_SECONDS;
    }

    /// <summary>
    /// Aim offset (m, up) of whichever model is active, x slider: gravity ON = drag-aware, OFF = old closed form at the old
    /// 9.81 literal. Uncached reference path (AimClass caches the drag-aware part per bot, see DragDropCache).
    /// </summary>
    public static float DropOffset(bool gravityOn, float slider, float hDist, float hDiff, float v0, float massGram, float diamMm, float bc, float gravity)
    {
        float drop = gravityOn
            ? DragAwareDropOffset(hDist, hDiff, v0, massGram, diamMm, bc, gravity)
            : ClosedFormDropOffset(hDist, hDiff, v0, LEGACY_GRAVITY);
        return drop * ClampSlider(slider);
    }

    /// <summary>Bucket index for the per-bot cache (1 m distance, 0.5 m height).</summary>
    public static int BucketIndex(float value, float size)
    {
        return (int)MathF.Floor(value / size);
    }

    public static bool IsFinite(float f)
    {
        return !float.IsNaN(f) && !float.IsInfinity(f);
    }
}

/// <summary>
/// Per-bot cache of the drag-aware offset (struct field on AimClass, no allocation). Key = ammo params exact + 1 m distance
/// bucket + 0.5 m height bucket. Invalidation: ammo change (WeaponInfo refresh -> params differ), bucket change, bot dispose
/// (dies with AimClass). Gravity mode is not in the key: the cache is only used while gravity is ON, and gravity OFF computes
/// the cheap closed form every tick so it stays identical to the old code.
/// </summary>
internal struct DragDropCache
{
    private bool _valid;
    private int _distKey;
    private int _heightKey;
    private float _v;
    private float _mass;
    private float _diam;
    private float _bc;

    public float Offset { get; private set; }

    /// <summary>Times Store was called (tests: one compute per key).</summary>
    public int ComputeCount { get; private set; }

    public bool Matches(float hDist, float hDiff, float v, float mass, float diam, float bc)
    {
        if (!_valid || !BallisticAimMath.IsFinite(hDist) || !BallisticAimMath.IsFinite(hDiff) || hDist > 1e6f || hDiff > 1e6f || hDiff < -1e6f)
        {
            return false;
        }
        return BallisticAimMath.BucketIndex(hDist, BallisticAimMath.DIST_BUCKET_M) == _distKey
            && BallisticAimMath.BucketIndex(hDiff, BallisticAimMath.HEIGHT_BUCKET_M) == _heightKey
            && v == _v
            && mass == _mass
            && diam == _diam
            && bc == _bc;
    }

    public void Store(float hDist, float hDiff, float v, float mass, float diam, float bc, float offset)
    {
        ComputeCount++;
        Offset = offset;
        _valid = BallisticAimMath.IsFinite(hDist) && BallisticAimMath.IsFinite(hDiff) && hDist <= 1e6f && hDiff <= 1e6f && hDiff >= -1e6f;
        if (!_valid)
        {
            return;
        }
        _distKey = BallisticAimMath.BucketIndex(hDist, BallisticAimMath.DIST_BUCKET_M);
        _heightKey = BallisticAimMath.BucketIndex(hDiff, BallisticAimMath.HEIGHT_BUCKET_M);
        _v = v;
        _mass = mass;
        _diam = diam;
        _bc = bc;
    }

    public void Invalidate()
    {
        _valid = false;
    }
}
