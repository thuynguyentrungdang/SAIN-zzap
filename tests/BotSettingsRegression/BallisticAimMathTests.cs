using SAIN.SAINComponent.Classes.WeaponFunction;

partial class Program
{
    // The old SAIN formula (PlayerMovementController.Util before 2026-12-19), copied verbatim with Mathf = (float)Math.
    static float OldSainDrop(float horizontalDistance, float heightDifference, float muzzleVelocity, float gravity = 9.81f)
    {
        if (horizontalDistance < 0.01f)
        {
            return 0f;
        }
        var discriminant =
            muzzleVelocity * muzzleVelocity * muzzleVelocity * muzzleVelocity
            - gravity * (gravity * horizontalDistance * horizontalDistance + 2 * heightDifference * muzzleVelocity * muzzleVelocity);
        float timeOfFlight;
        if (discriminant < 0)
        {
            timeOfFlight = -1f;
        }
        else
        {
            var tanTheta = (muzzleVelocity * muzzleVelocity - (float)Math.Sqrt(discriminant)) / (gravity * horizontalDistance);
            var launchAngle = (float)Math.Atan(tanTheta);
            var horizontalVelocity = muzzleVelocity * (float)Math.Cos(launchAngle);
            timeOfFlight = horizontalDistance / horizontalVelocity;
        }
        if (timeOfFlight <= 0)
        {
            return 0f;
        }
        return 0.5f * gravity * timeOfFlight * timeOfFlight;
    }

    // Ammo rows from items.json (v m/s, mass g, diameter mm, BC).
    static readonly float[] M855 = { 922f, 4f, 5.7f, 0.233f };
    static readonly float[] PST9x19 = { 457f, 5.4f, 9f, 0.068f };
    static readonly float[] ACP45 = { 340f, 7.46f, 9f, 0.131f };
    static readonly float[] M433 = { 76f, 230f, 40f, 0.204f };
    static readonly float[] Buck525 = { 415f, 0.09f, 7f, 0.013f };

    static float Drag(float d, float h, float[] a) => BallisticAimMath.DragAwareDropOffset(d, h, a[0], a[1], a[2], a[3], 9.81f);

    static float Residual(float d, float h, float[] a)
    {
        float off = Drag(d, h, a);
        Check(BallisticAimMath.TrySimulateY(a[0], MathF.Atan2(h + off, d), a[1], a[2], a[3], 9.81f, d, out float y), "sim reaches target");
        return y - h;
    }

    static bool Within(float a, float b, float tol) => Math.Abs(a - b) <= tol;

    static void BallisticAimMathTests()
    {
        Test("G1 drag: 79-entry table, index quirk matches EFT (JS replica values)", () =>
        {
            Check(BallisticAimMath.G1Count == 79, "table size");
            Check(BallisticAimMath.G1Drag(10f) == 0f, "below first index = 0");
            Check(Within(BallisticAimMath.G1Drag(200f), 0.201206f, 1e-5f), "200");
            Check(Within(BallisticAimMath.G1Drag(343f), 0.431100f, 1e-5f), "343 (extrapolated, quirk)");
            Check(Within(BallisticAimMath.G1Drag(415f), 0.786833f, 1e-5f), "415");
            Check(Within(BallisticAimMath.G1Drag(1800f), 0.4988f, 1e-6f), "1800 = last");
            Check(Within(BallisticAimMath.G1Drag(5000f), 0.4988f, 1e-6f), "5000 = last");
        });
        Test("Drag-aware offsets match the sim (flat and +/-20 m)", () =>
        {
            Check(Within(Drag(300f, 0f, M855), 0.738f, 0.005f), "M855 300 m: " + Drag(300f, 0f, M855));
            Check(Within(Drag(200f, 0f, PST9x19), 1.973f, 0.005f), "PST 200 m: " + Drag(200f, 0f, PST9x19));
            Check(Within(Drag(200f, 0f, ACP45), 2.155f, 0.005f), ".45 200 m: " + Drag(200f, 0f, ACP45));
            Check(Within(Drag(300f, 0f, PST9x19), 5.506f, 0.01f), "PST 300 m: " + Drag(300f, 0f, PST9x19));
            Check(Within(Drag(100f, 0f, M433), 9.017f, 0.01f), "M433 100 m: " + Drag(100f, 0f, M433));
            Check(Within(Drag(100f, 20f, PST9x19), 0.397f, 0.005f), "PST 100 m +20: " + Drag(100f, 20f, PST9x19));
            Check(Within(Drag(100f, -20f, PST9x19), 0.396f, 0.005f), "PST 100 m -20: " + Drag(100f, -20f, PST9x19));
        });
        Test("Drag-aware offset lands the bullet on target (residual <= 5 mm)", () =>
        {
            Check(Math.Abs(Residual(300f, 0f, M855)) <= 0.005f, "M855");
            Check(Math.Abs(Residual(200f, 0f, PST9x19)) <= 0.005f, "PST 200");
            Check(Math.Abs(Residual(300f, 0f, PST9x19)) <= 0.005f, "PST 300");
            Check(Math.Abs(Residual(200f, 0f, ACP45)) <= 0.005f, ".45");
            Check(Math.Abs(Residual(100f, 0f, M433)) <= 0.005f, "M433");
            Check(Math.Abs(Residual(100f, 20f, PST9x19)) <= 0.005f, "PST +20");
            Check(Math.Abs(Residual(100f, -20f, PST9x19)) <= 0.005f, "PST -20");
        });
        Test("Drag-aware falls back to the closed form on bad data or unreachable targets", () =>
        {
            float cf = BallisticAimMath.ClosedFormDropOffset(200f, 0f, 457f, 9.81f);
            Check(BallisticAimMath.DragAwareDropOffset(200f, 0f, 457f, 0f, 0f, 0f, 9.81f) == cf, "M716-like mass 0 / diam 0");
            Check(BallisticAimMath.DragAwareDropOffset(200f, 0f, 457f, 5.4f, 0f, 0.068f, 9.81f) == cf, "diam 0");
            Check(BallisticAimMath.DragAwareDropOffset(200f, 0f, 457f, 5.4f, 9f, 0f, 9.81f) == cf, "bc 0");
            Check(BallisticAimMath.DragAwareDropOffset(200f, 0f, 0f, 5.4f, 9f, 0.068f, 9.81f) == 0f, "v 0 -> 0");
            float buck = Drag(300f, 0f, Buck525);
            Check(Within(buck, 2.563f, 0.001f) && buck == BallisticAimMath.ClosedFormDropOffset(300f, 0f, 415f, 9.81f), "buckshot 300 m unreachable -> closed form " + buck);
            Check(BallisticAimMath.DragAwareDropOffset(0.005f, 0f, 457f, 5.4f, 9f, 0.068f, 9.81f) == 0f, "hDist < 0.01 -> 0");
            Check(BallisticAimMath.DragAwareDropOffset(float.NaN, 0f, 457f, 5.4f, 9f, 0.068f, 9.81f) == 0f, "NaN distance -> 0");
        });
        Test("Closed form is bit-identical to the old SAIN formula", () =>
        {
            foreach (float v in new[] { 76f, 300f, 350f, 400f, 900f })
                foreach (float d in new[] { 10f, 50f, 100f, 200f, 300f })
                    foreach (float h in new[] { -20f, 0f, 20f })
                    {
                        float now = BallisticAimMath.ClosedFormDropOffset(d, h, v, 9.81f);
                        Check(now == OldSainDrop(d, h, v), $"v{v} d{d} h{h}: {now} vs {OldSainDrop(d, h, v)}");
                    }
            Check(Within(BallisticAimMath.ClosedFormDropOffset(100f, 0f, 350f, 9.81f), 0.400f, 0.001f), "100 m 350 m/s");
            Check(Within(BallisticAimMath.ClosedFormDropOffset(300f, 0f, 900f, 9.81f), 0.545f, 0.001f), "300 m 900 m/s");
            Check(BallisticAimMath.ClosedFormDropOffset(300f, 0f, 50f, 9.81f) == 0f, "unreachable -> 0");
            Check(BallisticAimMath.ClosedFormDropOffset(0.005f, 0f, 350f, 9.81f) == 0f, "hDist < 0.01 -> 0");
        });
        Test("DropOffset: gravity OFF + slider 1 = old formula; slider scales; gravity ON = drag-aware", () =>
        {
            float old = OldSainDrop(200f, 0f, 457f);
            Check(BallisticAimMath.DropOffset(false, 1f, 200f, 0f, 457f, 5.4f, 9f, 0.068f, 9.81f) == old, "status quo");
            Check(BallisticAimMath.DropOffset(false, 0f, 200f, 0f, 457f, 5.4f, 9f, 0.068f, 9.81f) == 0f, "slider 0");
            Check(Within(BallisticAimMath.DropOffset(false, 0.5f, 200f, 0f, 457f, 5.4f, 9f, 0.068f, 9.81f), old * 0.5f, 1e-6f), "slider 0.5");
            Check(Within(BallisticAimMath.DropOffset(false, 2f, 200f, 0f, 457f, 5.4f, 9f, 0.068f, 9.81f), old * 1.5f, 1e-6f), "slider 2 clamps to 1.5");
            Check(BallisticAimMath.DropOffset(true, 1f, 200f, 0f, 457f, 5.4f, 9f, 0.068f, 9.81f) == Drag(200f, 0f, PST9x19), "gravity ON = drag-aware");
            Check(BallisticAimMath.ClampSlider(-1f) == 0f && BallisticAimMath.ClampSlider(float.NaN) == 1f && BallisticAimMath.ClampSlider(1f) == 1f, "clamp");
        });
        Test("Lead time and the gravity switch rule", () =>
        {
            Check(Within(BallisticAimMath.LeadTimeSeconds(100f, 900f), 0.1111f, 1e-4f), "100 m 900 m/s");
            Check(BallisticAimMath.LeadTimeSeconds(100f, 0f) == 0f, "speed 0 -> 0 (old: Infinity)");
            Check(BallisticAimMath.LeadTimeSeconds(100f, 900f) == 100f / 900f, "same division as before");
            int on = 0;
            foreach (bool a in new[] { false, true })
                foreach (bool b in new[] { false, true })
                    foreach (bool c in new[] { false, true })
                        if (BallisticAimMath.ShouldApplyGravity(a, b, c)) { on++; Check(a && b && c, "only all three"); }
            Check(on == 1, "exactly one true row");
        });
        Test("Per-bot cache: one compute per bucket + ammo key, error inside a bucket < 2 cm", () =>
        {
            var cache = new DragDropCache();
            float[] a = PST9x19;
            Check(!cache.Matches(200.4f, 0f, a[0], a[1], a[2], a[3]), "empty cache misses");
            cache.Store(200.4f, 0f, a[0], a[1], a[2], a[3], Drag(200.4f, 0f, a));
            Check(cache.Matches(200.6f, 0.2f, a[0], a[1], a[2], a[3]), "200.4 / 200.6 m same bucket");
            Check(Math.Abs(cache.Offset - Drag(200.6f, 0.2f, a)) < 0.02f, "bucket error < 2 cm");
            Check(!cache.Matches(201.1f, 0f, a[0], a[1], a[2], a[3]), "next distance bucket recomputes");
            Check(!cache.Matches(200.4f, 0.6f, a[0], a[1], a[2], a[3]), "next height bucket recomputes");
            Check(!cache.Matches(200.4f, 0f, 340f, a[1], a[2], a[3]), "ammo change recomputes");
            Check(!cache.Matches(float.NaN, 0f, a[0], a[1], a[2], a[3]), "NaN never matches");
            Check(cache.ComputeCount == 1, "one compute");
            cache.Invalidate();
            Check(!cache.Matches(200.4f, 0f, a[0], a[1], a[2], a[3]), "invalidate");
        });
        Test("Bullet drop settings: defaults are status quo (gravity off, slider 1, range 0..1.5)", () =>
        {
            var cc = new SAIN.Preset.Shared.GlobalSettings.Categories.General.CloseCombatSettings();
            Check(cc.BotBulletGravity == false, "gravity default off");
            Check(cc.AimDropCompensation == 1f, "slider default 1");
            var field = typeof(SAIN.Preset.Shared.GlobalSettings.Categories.General.CloseCombatSettings).GetField("AimDropCompensation");
            var mm = (SAIN.Preset.Shared.Attributes.MinMaxAttribute)Attribute.GetCustomAttribute(field, typeof(SAIN.Preset.Shared.Attributes.MinMaxAttribute));
            Check(mm != null, "slider has a range");
            var old = Newtonsoft.Json.JsonConvert.DeserializeObject<SAIN.Preset.Shared.GlobalSettings.Categories.General.CloseCombatSettings>("{\"PmcOnly\":false}");
            Check(old.BotBulletGravity == false && old.AimDropCompensation == 1f, "old preset without the keys loads defaults");
        });
        Test("Drop randomization: r = 0 is bit-identical (no roll needed)", () =>
        {
            foreach (float d in new[] { 0f, 1e-6f, 0.4f, 0.738f, 1.973f, 9.017f, 123.456f, -0.5f, float.NaN })
                foreach (float u in new[] { 0f, 0.25f, 0.5f, 1f, float.NaN })
                {
                    float got = BallisticAimMath.ApplyRandomization(d, 0f, u);
                    Check(got.Equals(d), $"r0 d{d} u{u}: {got}");
                    Check(BallisticAimMath.ApplyRandomization(d, -1f, u).Equals(d) && BallisticAimMath.ApplyRandomization(d, float.NaN, u).Equals(d), $"r<0 / NaN = off, d{d}");
                }
            foreach (float v in new[] { 76f, 457f, 922f })
                foreach (float dist in new[] { 10f, 100f, 300f })
                {
                    float off = BallisticAimMath.DropOffset(false, 1f, dist, 0f, v, 0f, 0f, 0f, 9.81f);
                    Check(BallisticAimMath.ApplyRandomization(off, 0f, 0.9f) == OldSainDrop(dist, 0f, v), $"default path = old formula v{v} d{dist}");
                }
        });
        Test("Drop randomization: multiplier bounds, clamps, zero/negative drop", () =>
        {
            foreach (float r in new[] { 0.1f, 0.3f, 0.5f, 1f })
            {
                Check(Within(BallisticAimMath.RollMultiplier(r, 0f), 1f - r, 1e-6f), "u0 = 1-r @" + r);
                Check(Within(BallisticAimMath.RollMultiplier(r, 1f), 1f + r, 1e-6f), "u1 = 1+r @" + r);
                Check(BallisticAimMath.RollMultiplier(r, 0.5f) == 1f, "u0.5 = 1 @" + r);
                Check(Within(BallisticAimMath.ApplyRandomization(2f, r, 1f), 2f * (1f + r), 1e-5f), "applied 2 m @" + r);
            }
            Check(BallisticAimMath.RollMultiplier(0f, 0f) == 1f && BallisticAimMath.RollMultiplier(0f, 1f) == 1f, "r0 -> 1");
            Check(Within(BallisticAimMath.RollMultiplier(5f, 1f), 2f, 1e-6f) && Within(BallisticAimMath.RollMultiplier(5f, 0f), 0f, 1e-6f), "r clamps to 1");
            Check(Within(BallisticAimMath.RollMultiplier(0.3f, -2f), 0.7f, 1e-6f) && Within(BallisticAimMath.RollMultiplier(0.3f, 7f), 1.3f, 1e-6f), "u clamps to [0,1]");
            Check(BallisticAimMath.RollMultiplier(0.3f, float.NaN) == 1f, "u NaN -> 1x");
            Check(BallisticAimMath.ClampRandomization(float.NaN) == 0f && BallisticAimMath.ClampRandomization(-0.2f) == 0f && BallisticAimMath.ClampRandomization(2f) == 1f && BallisticAimMath.ClampRandomization(0.4f) == 0.4f, "ClampRandomization");
            Check(BallisticAimMath.ApplyRandomization(0f, 0.5f, 1f) == 0f, "zero drop stays zero");
            Check(BallisticAimMath.ApplyRandomization(-1f, 0.5f, 1f) == 0f, "negative drop -> zero");
            Check(BallisticAimMath.ApplyRandomization(float.NaN, 0.5f, 1f) == 0f, "NaN drop -> zero");
        });
        Test("Drop randomization: re-roll on aim start and every 3 s (game time, not frames)", () =>
        {
            Check(BallisticAimMath.ShouldRerollDrop(true, 10f, 9.99f), "started aiming always rolls");
            Check(!BallisticAimMath.ShouldRerollDrop(false, 12.9f, 10f), "2.9 s keeps");
            Check(BallisticAimMath.ShouldRerollDrop(false, 13f, 10f), "3 s rolls");
            Check(BallisticAimMath.ShouldRerollDrop(false, 5f, 10f), "clock went back rolls");
            Check(BallisticAimMath.ShouldRerollDrop(false, float.NaN, 10f), "NaN time rolls");
            int rolls = 0;
            float last = 0f;
            for (int frame = 0; frame < 600; frame++) // 10 s at 60 fps
            {
                float now = 100f + frame / 60f;
                if (BallisticAimMath.ShouldRerollDrop(frame == 0, now, last)) { rolls++; last = now; }
            }
            int rolls144 = 0;
            last = 0f;
            for (int frame = 0; frame < 1440; frame++) // 10 s at 144 fps
            {
                float now = 100f + frame / 144f;
                if (BallisticAimMath.ShouldRerollDrop(frame == 0, now, last)) { rolls144++; last = now; }
            }
            Check(rolls == 4 && rolls144 == 4, $"rolls in 10 s: {rolls} @60, {rolls144} @144 (expected 4)");
        });
        Test("Drop randomization setting: default 0 (off), range 0..1", () =>
        {
            var cc = new SAIN.Preset.Shared.GlobalSettings.Categories.General.CloseCombatSettings();
            Check(cc.AimDropRandomization == 0f, "default 0");
            var field = typeof(SAIN.Preset.Shared.GlobalSettings.Categories.General.CloseCombatSettings).GetField("AimDropRandomization");
            Check(field != null && Attribute.GetCustomAttribute(field, typeof(SAIN.Preset.Shared.Attributes.MinMaxAttribute)) != null, "slider has a range");
            var old = Newtonsoft.Json.JsonConvert.DeserializeObject<SAIN.Preset.Shared.GlobalSettings.Categories.General.CloseCombatSettings>("{\"PmcOnly\":false}");
            Check(old.AimDropRandomization == 0f, "old preset without the key loads 0");
        });
        Test("Bullet drop settings have Korean name + description", () =>
        {
            foreach (string name in new[] { "BotBulletGravity", "AimDropCompensation", "AimDropRandomization" })
            {
                var f = typeof(SAIN.Preset.Shared.GlobalSettings.Categories.General.CloseCombatSettings).GetField(name);
                string en = ((SAIN.Preset.Shared.Attributes.NameAttribute)Attribute.GetCustomAttribute(f, typeof(SAIN.Preset.Shared.Attributes.NameAttribute))).Value;
                string desc = ((SAIN.Preset.Shared.Attributes.DescriptionAttribute)Attribute.GetCustomAttribute(f, typeof(SAIN.Preset.Shared.Attributes.DescriptionAttribute))).Value;
                Check(SAIN.Editor.KoreanSettingText.Map.ContainsKey(en), "korean name " + name);
                Check(SAIN.Editor.KoreanSettingText.Map.ContainsKey(desc), "korean description " + name);
            }
        });
    }
}
