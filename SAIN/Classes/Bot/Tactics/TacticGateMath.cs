namespace SAIN.SAINComponent.Classes.Tactics;

/// <summary>
/// Pure rules of the "skip combat tactics vs far AI" switch (Unity-free so tests/BotSettingsRegression can link it).
/// </summary>
internal static class TacticGateMath
{
    /// <summary>SAIN-4.6 fork value: AILimitRanges[Far] (150 m) when the preset has no entry.</summary>
    internal const float DefaultNearHumanRange = 150f;

    /// <summary>Tactics are skipped only when the switch is on, the enemy is AI, and no human is near the bot.</summary>
    internal static bool Suppress(bool switchOn, bool enemyIsAI, bool humanNear)
    {
        return switchOn && enemyIsAI && !humanNear;
    }

    /// <summary>A human closer than range (strict, like AILimit's tier check). No human found (MaxValue / infinity) = not near.</summary>
    internal static bool HumanNear(float closestHumanSqrDistance, float range)
    {
        if (range <= 0f)
        {
            range = DefaultNearHumanRange;
        }
        return closestHumanSqrDistance < range * range;
    }
}
