namespace SAIN.SAINComponent.SubComponents.CoverFinder;

/// <summary>
/// Point-vs-segment distance. Float-only (no Unity types) so the regression tests can link it.
/// </summary>
internal static class SegmentMath
{
    /// <summary>
    /// Squared distance from point p to the segment s-e (closest point clamped to the segment).
    /// Segments shorter than 0.1 m (squared length &lt; 0.01) are treated as a point at s.
    /// </summary>
    public static float SqrDistancePointToSegment(
        float px, float py, float pz,
        float sx, float sy, float sz,
        float ex, float ey, float ez)
    {
        float dx = ex - sx;
        float dy = ey - sy;
        float dz = ez - sz;
        float lengthSqr = dx * dx + dy * dy + dz * dz;

        float ox = px - sx;
        float oy = py - sy;
        float oz = pz - sz;
        if (lengthSqr < 0.01f)
        {
            return ox * ox + oy * oy + oz * oz;
        }

        // t = dot(p - s, dir) / |dir|^2, clamped to the segment.
        float t = (ox * dx + oy * dy + oz * dz) / lengthSqr;
        t = t < 0f ? 0f : (t > 1f ? 1f : t);

        float cx = px - (sx + t * dx);
        float cy = py - (sy + t * dy);
        float cz = pz - (sz + t * dz);
        return cx * cx + cy * cy + cz * cz;
    }
}
