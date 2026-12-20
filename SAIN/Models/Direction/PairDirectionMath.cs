namespace SAIN.Models.Direction;

/// <summary>
/// Direction, unit direction and distance from an owner position to another player's position. Unity-free so the regression
/// tests can link it. Matches Vector3's own arithmetic exactly: magnitude is sqrt(x*x + y*y + z*z) and the unit vector is
/// zero at or below magnitude 1E-05 (Vector3.normalized), so the values equal what Position - Origin, .normalized and
/// .magnitude gave before.
/// </summary>
internal struct PairDirectionMath
{
    // Vector3.kEpsilon
    public const float NORMALIZE_EPSILON = 1E-05f;

    public float DirectionX;
    public float DirectionY;
    public float DirectionZ;
    public float NormalX;
    public float NormalY;
    public float NormalZ;
    public float Distance;

    public static PairDirectionMath Between(float ownerX, float ownerY, float ownerZ, float otherX, float otherY, float otherZ)
    {
        float dx = otherX - ownerX;
        float dy = otherY - ownerY;
        float dz = otherZ - ownerZ;
        float mag = (float)System.Math.Sqrt((dx * dx) + (dy * dy) + (dz * dz));
        PairDirectionMath result = default;
        result.DirectionX = dx;
        result.DirectionY = dy;
        result.DirectionZ = dz;
        result.Distance = mag;
        if (mag > NORMALIZE_EPSILON)
        {
            result.NormalX = dx / mag;
            result.NormalY = dy / mag;
            result.NormalZ = dz / mag;
        }
        return result;
    }
}
