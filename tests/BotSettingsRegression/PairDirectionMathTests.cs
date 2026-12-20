using SAIN.Models.Direction;

partial class Program
{
    static void PairDirectionMathTests()
    {
        Test("pair direction: 3-4-5 triangle gives direction, distance 5 and unit vector 0.6/0.8", () =>
        {
            var p = PairDirectionMath.Between(1f, 2f, 3f, 4f, 6f, 3f);
            Check(p.DirectionX == 3f && p.DirectionY == 4f && p.DirectionZ == 0f, "direction is other - owner");
            Check(p.Distance == 5f, "distance " + p.Distance);
            Check(Near(p.NormalX, 0.6f) && Near(p.NormalY, 0.8f) && p.NormalZ == 0f, "unit vector");
        });
        Test("pair direction: same position gives a zero unit vector (Vector3.normalized behaviour), not NaN", () =>
        {
            var p = PairDirectionMath.Between(5f, 5f, 5f, 5f, 5f, 5f);
            Check(p.Distance == 0f && p.NormalX == 0f && p.NormalY == 0f && p.NormalZ == 0f, "zero");
        });
        Test("pair direction: at or below 1E-05 the unit vector is zero, above it is unit length", () =>
        {
            var tiny = PairDirectionMath.Between(0f, 0f, 0f, 1E-05f, 0f, 0f);
            Check(tiny.NormalX == 0f && tiny.Distance == 1E-05f, "at epsilon stays zero");
            var small = PairDirectionMath.Between(0f, 0f, 0f, 2E-05f, 0f, 0f);
            Check(Near(small.NormalX, 1f), "just above epsilon is normalised");
        });
        Test("pair direction: owner and other are not symmetric, direction flips sign", () =>
        {
            var ab = PairDirectionMath.Between(0f, 0f, 0f, 10f, -2f, 7f);
            var ba = PairDirectionMath.Between(10f, -2f, 7f, 0f, 0f, 0f);
            Check(ab.DirectionX == -ba.DirectionX && ab.DirectionY == -ba.DirectionY && ab.DirectionZ == -ba.DirectionZ, "flipped");
            Check(ab.Distance == ba.Distance, "same distance");
            float len = (float)Math.Sqrt((ab.NormalX * ab.NormalX) + (ab.NormalY * ab.NormalY) + (ab.NormalZ * ab.NormalZ));
            Check(Near(len, 1f), "unit length " + len);
        });
    }
}
