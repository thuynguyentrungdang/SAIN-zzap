using SAIN.SAINComponent.Classes.EnemyClasses;

partial class Program
{
    static void LocalLightMathTests()
    {
        Test("shade is neutral for lit, unknown, or close targets", () =>
        {
            Check(Near(LocalLightMath.ShadeMultiplier(0.6f, 30f, 1.35f, 6f, 30f), 1f), "level at threshold");
            Check(Near(LocalLightMath.ShadeMultiplier(0.9f, 30f, 1.35f, 6f, 30f), 1f), "bright");
            Check(Near(LocalLightMath.ShadeMultiplier(-1f, 30f, 1.35f, 6f, 30f), 1f), "unknown level");
            Check(Near(LocalLightMath.ShadeMultiplier(0f, 6f, 1.35f, 6f, 30f), 1f), "at min distance");
            Check(Near(LocalLightMath.ShadeMultiplier(0f, 3f, 1.35f, 6f, 30f), 1f), "inside min distance");
            Check(Near(LocalLightMath.ShadeMultiplier(float.NaN, 20f, 1.35f, 6f, 30f), 1f), "NaN level");
        });
        Test("shade worked examples: 1.17 at 20 m level 0.1, 1.35 max", () =>
        {
            Check(System.Math.Abs(LocalLightMath.ShadeMultiplier(0.1f, 20f, 1.35f, 6f, 30f) - 1.1701f) < 1e-3f, "20 m dark corridor");
            Check(Near(LocalLightMath.ShadeMultiplier(0f, 30f, 1.35f, 6f, 30f), 1.35f), "full dark at full dist");
            Check(Near(LocalLightMath.ShadeMultiplier(0f, 300f, 1.35f, 6f, 30f), 1.35f), "range clamps");
        });
        Test("shade bad config is neutral", () =>
        {
            Check(Near(LocalLightMath.ShadeMultiplier(0f, 20f, 1f, 6f, 30f), 1f), "maxCoef 1");
            Check(Near(LocalLightMath.ShadeMultiplier(0f, 20f, 1.35f, 30f, 30f), 1f), "full == min dist");
        });
        Test("ApplyShade never lowers and respects the cap", () =>
        {
            Check(Near(LocalLightMath.ApplyShade(0.66f, 1.17f, 3f), 0.7722f), "multiplies");
            Check(Near(LocalLightMath.ApplyShade(2.5f, 1.35f, 3f), 3f), "clamped to cap");
            Check(Near(LocalLightMath.ApplyShade(3.5f, 1.35f, 3f), 3.5f), "already above cap = unchanged");
            Check(Near(LocalLightMath.ApplyShade(1.2f, 1f, 3f), 1.2f), "shade 1 = unchanged");
        });
        Test("Skip: night (timeMod>1), light, NVG, contact, hit, close all bypass shade", () =>
        {
            Check(!LocalLightMath.Skip(100f, 20f, 6f, false, false, -1f, -10f, -10f, false, false, 1f), "plain day case is measured");
            Check(LocalLightMath.Skip(100f, 20f, 6f, false, false, -1f, -10f, -10f, false, false, 2.9f), "night timeMod");
            Check(LocalLightMath.Skip(100f, 20f, 6f, false, false, -1f, -10f, -10f, true, false, 1f), "nvg");
            Check(LocalLightMath.Skip(100f, 20f, 6f, false, false, -1f, -10f, -10f, false, true, 1f), "target light");
            Check(LocalLightMath.Skip(100f, 20f, 6f, true, false, -1f, -10f, -10f, false, false, 1f), "visible");
            Check(LocalLightMath.Skip(100f, 20f, 6f, false, true, 95f, -10f, -10f, false, false, 1f), "seen 5 s ago");
            Check(!LocalLightMath.Skip(100f, 20f, 6f, false, true, 80f, -10f, -10f, false, false, 1f), "seen 20 s ago is fine");
            Check(LocalLightMath.Skip(100f, 20f, 6f, false, false, -1f, 96f, -10f, false, false, 1f), "got hit 4 s ago");
            Check(LocalLightMath.Skip(100f, 5f, 6f, false, false, -1f, -10f, -10f, false, false, 1f), "within min dist");
            Check(LocalLightMath.Skip(100f, float.PositiveInfinity, 6f, false, false, -1f, -10f, -10f, false, false, 1f), "infinite dist");
        });
    }
}
