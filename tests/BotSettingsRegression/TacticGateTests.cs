using SAIN.Preset.Shared.GlobalSettings.Categories.General;
using SAIN.SAINComponent.Classes.Tactics;

partial class Program
{
    static void TacticGateTests()
    {
        Test("tactic gate: suppress only when switch on, enemy is AI and no human near", () =>
        {
            Check(TacticGateMath.Suppress(true, true, false), "on + AI + far must suppress");
            Check(!TacticGateMath.Suppress(false, true, false), "switch off must never suppress");
            Check(!TacticGateMath.Suppress(true, false, false), "human enemy must never suppress");
            Check(!TacticGateMath.Suppress(true, true, true), "human near must never suppress");
        });
        Test("tactic gate: human near is strictly closer than range, no human = far", () =>
        {
            Check(TacticGateMath.HumanNear(149f * 149f, 150f), "149 m is near");
            Check(!TacticGateMath.HumanNear(150f * 150f, 150f), "150 m is not near (strict)");
            Check(!TacticGateMath.HumanNear(float.MaxValue, 150f), "no human found is far");
            Check(!TacticGateMath.HumanNear(float.PositiveInfinity, 150f), "infinite distance is far");
            Check(TacticGateMath.HumanNear(100f * 100f, 0f), "range 0 falls back to 150 m");
        });
        Test("fork perf port settings: default off, old presets load off", () =>
        {
            var p = new PerformanceSettings();
            Check(!p.SkipTacticsVsFarAI && !p.ThrottleEnemyPlaceChecks && !p.EnemyPlaceFullLengthRay, "defaults must be off");
            var old = Newtonsoft.Json.JsonConvert.DeserializeObject<PerformanceSettings>("{\"PerformanceMode\":true}");
            Check(old.PerformanceMode && !old.SkipTacticsVsFarAI && !old.ThrottleEnemyPlaceChecks && !old.EnemyPlaceFullLengthRay, "missing keys load off");
        });
        Test("fork perf port settings have Korean name + description", () =>
        {
            foreach (string name in new[] { "SkipTacticsVsFarAI", "ThrottleEnemyPlaceChecks", "EnemyPlaceFullLengthRay" })
            {
                var f = typeof(PerformanceSettings).GetField(name);
                string en = ((SAIN.Preset.Shared.Attributes.NameAttribute)Attribute.GetCustomAttribute(f, typeof(SAIN.Preset.Shared.Attributes.NameAttribute))).Value;
                string desc = ((SAIN.Preset.Shared.Attributes.DescriptionAttribute)Attribute.GetCustomAttribute(f, typeof(SAIN.Preset.Shared.Attributes.DescriptionAttribute))).Value;
                Check(SAIN.Editor.KoreanSettingText.Map.ContainsKey(en), "korean name " + name);
                Check(SAIN.Editor.KoreanSettingText.Map.ContainsKey(desc), "korean description " + name);
            }
        });
    }
}
