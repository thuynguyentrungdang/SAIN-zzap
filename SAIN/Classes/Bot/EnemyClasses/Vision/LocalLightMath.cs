namespace SAIN.SAINComponent.Classes.EnemyClasses;

/// <summary>
/// COMET port (local light / shade detection). Unity-free so the regression tests can link it.
///
/// Stacking (skill rule 10) - what is already on the gain-sight path (EnemyGainSightClass.CalcModifier):
///   timeMod 1..(1+TIME_GAIN_SIGHT_SCALE_MAX[3]) (+1 standing still) from 10 m (200 m max), 1 in daylight; weatherMod 30-200 m;
///   move / peripheral / pose / elevation / third-party / unknown / parts / gear; native game factors on top.
/// Shade is a LOCAL darkness effect: it only has room to act when the global time-of-day penalty is not already slowing the bot,
/// so it is skipped when timeMod &gt; 1. Worked examples (target still, no NVG, level = light measured 0..1):
///   day, dark corridor, 20 m, level 0.1: shadow = 1 - 0.1/0.6 = 0.833, range = (20-6)/24 = 0.583,
///     factor = 1 + 0.35 * 0.833 * 0.583 = 1.17  -> a 10 s notice becomes 11.7 s.
///   day, full dark, 30 m+: factor = 1.35 (the max) -> 10 s becomes 13.5 s.
///   night, 100 m, still: native timeMod = lerp(1, 1+3+1, 90/190) = 2.9 -> shade skipped, total unchanged
///     (COMET original would give 2.9 * 1.35 = 3.9 -> 10 s becomes 39 s, double-counting darkness).
///   Whatever the other factors, shade never pushes the total above SHADE_RESULT_CAP (default 3x; a guess).
/// </summary>
internal static class LocalLightMath
{
    public const float DARK_LEVEL = 0.6f;

    /// <summary>1 = no effect. Light at or above DARK_LEVEL, unknown (&lt;0) light, or distance within minDist is neutral.</summary>
    public static float ShadeMultiplier(float level, float distance, float maxCoef, float minDist, float fullDist)
    {
        if (!(level >= 0f && level < DARK_LEVEL) || !(distance > minDist) || !(fullDist > minDist) || !(maxCoef > 1f))
        {
            return 1f;
        }
        float shadow = 1f - level / DARK_LEVEL;
        float range = (distance - minDist) / (fullDist - minDist);
        if (range > 1f)
        {
            range = 1f;
        }
        return 1f + (maxCoef - 1f) * shadow * range;
    }

    /// <summary>Apply shade to the finished modifier. Never lowers it, never lifts it above cap (unless it already was).</summary>
    public static float ApplyShade(float result, float shade, float cap)
    {
        if (!(shade > 1f) || !(result > 0f) || result >= cap)
        {
            return result;
        }
        float shaded = result * shade;
        return shaded > cap ? cap : shaded;
    }

    /// <summary>True when the native / other vision logic already decides this case and shade must not be measured or applied.</summary>
    public static bool Skip(
        float now,
        float distance,
        float minDist,
        bool visible,
        bool seen,
        float lastSeen,
        float lastReceivedHit,
        float lastDealtHit,
        bool nightVision,
        bool targetUsesLight,
        float timeMod
    )
    {
        if (!(distance > minDist) || float.IsInfinity(distance))
        {
            return true;
        }
        if (visible || (seen && Within(now, lastSeen, 10f)))
        {
            return true;
        }
        if (Within(now, lastReceivedHit, 8f) || Within(now, lastDealtHit, 8f))
        {
            return true;
        }
        // timeMod > 1 = the time-of-day penalty is already active (night / dusk): do not penalise darkness twice.
        return nightVision || targetUsesLight || timeMod > 1.0001f;
    }

    private static bool Within(float now, float timestamp, float seconds)
    {
        return timestamp >= 0f && now >= timestamp && now - timestamp <= seconds;
    }
}
