using SAIN.SAINComponent.SubComponents.CoverFinder;

partial class Program
{
    static void SegmentMathTests()
    {
        Test("segment distance: enemy 0.5 m off the middle of a 10 m path is d2=0.25 (old formula gave 20.5)", () =>
        {
            float d2 = SegmentMath.SqrDistancePointToSegment(5f, 0f, 0.5f, 0f, 0f, 0f, 10f, 0f, 0f);
            Check(Near(d2, 0.25f), "d2 was " + d2);
            Check(d2 <= 0.5f, "path through the enemy must be rejected by the 0.5 threshold");
        });
        Test("segment distance clamps to the endpoints", () =>
        {
            Check(Near(SegmentMath.SqrDistancePointToSegment(-3f, 0f, 4f, 0f, 0f, 0f, 10f, 0f, 0f), 25f), "before start");
            Check(Near(SegmentMath.SqrDistancePointToSegment(13f, 0f, 4f, 0f, 0f, 0f, 10f, 0f, 0f), 25f), "after end");
        });
        Test("segment distance far from a long path stays large", () =>
        {
            Check(SegmentMath.SqrDistancePointToSegment(5f, 0f, 3f, 0f, 0f, 0f, 10f, 0f, 0f) > 0.5f, "3 m off must not be near");
        });
        Test("segment distance uses squared units for tiny segments", () =>
        {
            // old code compared |d| (0.6) to the squared threshold 0.5 -> not near; correct d2=0.36 -> near
            float d2 = SegmentMath.SqrDistancePointToSegment(0.6f, 0f, 0f, 0f, 0f, 0f, 0.05f, 0f, 0f);
            Check(Near(d2, 0.36f), "d2 was " + d2);
        });
    }
}
