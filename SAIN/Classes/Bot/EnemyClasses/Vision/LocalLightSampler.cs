using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using EFT;
using UnityEngine;
using UnityEngine.Rendering;

namespace SAIN.SAINComponent.Classes.EnemyClasses;

/// <summary>
/// COMET port (SceneExposure): light level 0..1 at a target's eye, measured on the AI authority from the baked light probes, the
/// sun, and nearby lamps. Main thread only.
///
/// Cost control (skill rule 2): nothing runs unless LocalLightSettings.Enabled AND a gain-sight calc asked in the last 10 s.
/// A reading is reused 0.35 s (or until the target moves 1.5 m). AI targets are measured at most ONE per frame from a queue;
/// the asking bot gets "unknown" (-1 = no effect) until then. Human targets are measured on demand (few, and cached).
/// The lamp list is rebuilt at most every 15 s, 48 lights per tick. Per measure: at most 8 lamp line checks, bail-out if more.
/// </summary>
internal static class LocalLightSampler
{
    private const float CacheSeconds = 0.35f;
    private const float MoveThresholdSqr = 1.5f * 1.5f;
    private const float IdleSeconds = 10f;
    private const float RescanSeconds = 15f;
    private const int ScanSlice = 48;
    private const int MaxLampRays = 8;

    private sealed class Reading
    {
        public float Next;
        public float Level = -1f;
        public Vector3 Position;
        public bool Queued;
        public float RequestedAt;
        public Vector3 RequestedEye;
    }

    private struct Fixture
    {
        public Light Light;
        public CullingLightObject Culling;
        public Vector3 Position;
        public float Radius;
    }

    private static readonly Vector3[] _probeDirections =
    {
        Vector3.up,
        Vector3.down,
        Vector3.forward,
        Vector3.back,
        Vector3.left,
        Vector3.right,
    };

    private static readonly Color[] _probeColors = new Color[6];
    private static ConditionalWeakTable<Player, Reading> _targets = new();
    private static readonly Queue<Reading> _pendingAi = new();
    private static List<Fixture> _fixtures = new();
    private static List<Fixture> _building = new();
    private static Light[] _discovered;
    private static int _cursor;
    private static float _nextScan;
    private static float _retryAt;
    private const float FaultBackoffSeconds = 30f;
    private static float _lastRequest = -1000f;
    private static int _lastAiFrame = -1;
    private static bool _ready;

    private const string OmbarellaGuid = "Ombarella";
    private static int _ombarella = -1;

    /// <summary>True when the Ombarella plugin is loaded. Checked once, on first use in a raid (all plugins are loaded by then).</summary>
    private static bool OmbarellaLoaded
    {
        get
        {
            if (_ombarella < 0)
            {
                _ombarella = BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey(OmbarellaGuid) ? 1 : 0;
            }
            return _ombarella == 1;
        }
    }

    /// <summary>Level 0..1, or -1 = unknown (caller treats as no effect).</summary>
    public static float Read(Player target, Vector3 eye, float now, bool ai)
    {
        // Incompatible with Ombarella (user decision): it already slows spotting by the target's rendered light, stacking would double the nerf.
        if (OmbarellaLoaded)
        {
            return -1f;
        }
        _lastRequest = now;
        if (!_ready || !(eye.sqrMagnitude > 0f) || float.IsInfinity(eye.sqrMagnitude))
        {
            return -1f;
        }
        Reading reading = _targets.GetOrCreateValue(target);
        bool near = (eye - reading.Position).sqrMagnitude < MoveThresholdSqr;
        bool fresh = now < reading.Next && near;
        if (fresh)
        {
            return reading.Level;
        }
        if (!ai)
        {
            return Sample(reading, eye, now);
        }

        // One queue entry per target, even if several observers ask in the same frame.
        reading.RequestedAt = now;
        reading.RequestedEye = eye;
        if (!reading.Queued)
        {
            reading.Queued = true;
            _pendingAi.Enqueue(reading);
        }
        // Stale-but-near readings are still better than nothing for one more cache period.
        return near && now < reading.Next + CacheSeconds ? reading.Level : -1f;
    }

    /// <summary>Called once per world tick. Cheap no-op when the feature has not been asked for recently.</summary>
    public static void Tick(float now)
    {
        if (Time.unscaledTime < _retryAt || now - _lastRequest > IdleSeconds)
        {
            return;
        }
        try
        {
            RefreshFixtures(now);
            MeasurePendingAi(now);
        }
        catch (Exception)
        {
            // Drop the half-built state (readings go back to "unknown" = no effect) and back off 30 s of real time so a
            // persistent fault cannot throw every frame. Rethrown once so the caller logs the real exception.
            Clear();
            _retryAt = Time.unscaledTime + FaultBackoffSeconds;
            throw;
        }
    }

    public static void Clear()
    {
        _targets = new ConditionalWeakTable<Player, Reading>();
        _pendingAi.Clear();
        _fixtures.Clear();
        _building.Clear();
        _discovered = null;
        _cursor = 0;
        _nextScan = 0f;
        _retryAt = 0f;
        _lastRequest = -1000f;
        _lastAiFrame = -1;
        _ready = false;
    }

    private static void RefreshFixtures(float now)
    {
        if (_discovered == null)
        {
            if (now < _nextScan)
            {
                return;
            }
            _discovered = UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None);
            _cursor = 0;
            _building.Clear();
        }
        // Keep the completed list usable while the new one is indexed.
        int end = Math.Min(_discovered.Length, _cursor + ScanSlice);
        while (_cursor < end)
        {
            Light light = _discovered[_cursor++];
            if (
                light == null
                || (light.type != LightType.Point && light.type != LightType.Spot)
                || light.GetComponentInParent<Player>() != null
                || light.GetComponentInParent<Camera>() != null
            )
            {
                continue;
            }
            _building.Add(
                new Fixture
                {
                    Light = light,
                    Culling = light.GetComponent<CullingLightObject>(),
                    Position = light.transform.position,
                    Radius = light.range,
                }
            );
        }
        if (_cursor < _discovered.Length)
        {
            return;
        }
        List<Fixture> done = _building;
        _building = _fixtures;
        _fixtures = done;
        _building.Clear();
        _discovered = null;
        _nextScan = now + RescanSeconds;
        _ready = true;
    }

    private static void MeasurePendingAi(float now)
    {
        if (_pendingAi.Count == 0 || _lastAiFrame == Time.frameCount)
        {
            return;
        }
        while (_pendingAi.Count > 0)
        {
            Reading reading = _pendingAi.Dequeue();
            reading.Queued = false;
            if (now - reading.RequestedAt > CacheSeconds)
            {
                continue;
            }
            _lastAiFrame = Time.frameCount;
            Sample(reading, reading.RequestedEye, now);
            return;
        }
    }

    private static float Sample(Reading reading, Vector3 eye, float now)
    {
        reading.Level = Measure(eye);
        reading.Next = now + CacheSeconds;
        reading.Position = eye;
        return reading.Level;
    }

    private static float Measure(Vector3 eye)
    {
        float level = -1f;
        LightProbes probes = LightmapSettings.lightProbes;
        if (probes != null && probes.count > 0)
        {
            LightProbes.GetInterpolatedProbe(eye, null, out SphericalHarmonicsL2 probe);
            probe.Evaluate(_probeDirections, _probeColors);
            float sum = 0f;
            for (int i = 0; i < _probeColors.Length; i++)
            {
                sum += Mathf.Max(0f, _probeColors[i].grayscale);
            }
            level = Mathf.Clamp01(sum / _probeColors.Length);
        }
        TOD_Sky sky = TOD_Sky.Instance;
        if (sky != null && sky.Initialized)
        {
            Vector3 sun = sky.SunDirection;
            if (sun.sqrMagnitude > 0.5f)
            {
                float day = Mathf.Clamp01(sun.y * 4f);
                bool inSun = day > 0f && !Physics.Raycast(eye, sun, 1500f, LayersMaskController.HighPolyWithTerrainMask, QueryTriggerInteraction.Ignore);
                level = Mathf.Max(level, inSun ? day : 0.12f * day);
            }
        }
        if (level >= LocalLightMath.DARK_LEVEL)
        {
            return level;
        }

        int rays = 0;
        List<Fixture> fixtures = _fixtures;
        for (int i = 0; i < fixtures.Count; i++)
        {
            Fixture entry = fixtures[i];
            Vector3 delta = eye - entry.Position;
            float squared = delta.sqrMagnitude;
            if (squared >= entry.Radius * entry.Radius)
            {
                continue;
            }
            Light light = entry.Light;
            if (light == null || !light.gameObject.activeInHierarchy)
            {
                continue;
            }
            level = Mathf.Max(0f, level);
            // EFT fades some lights relative to the render camera: read the logical switch + uncropped intensity instead.
            CullingLightObject culling = entry.Culling;
            float power = culling != null ? (culling.IsLightEnabled ? culling.CurrentLightIntensity : 0f) : (light.enabled ? light.intensity : 0f);
            if (!(power > 0f))
            {
                continue;
            }
            float distance = Mathf.Sqrt(squared);
            if (
                light.type == LightType.Spot
                && distance > 0.01f
                && Vector3.Dot(delta / distance, light.transform.forward) < Mathf.Cos(light.spotAngle * Mathf.Deg2Rad * 0.5f)
            )
            {
                continue;
            }
            float falloff = 1f - distance / entry.Radius;
            float contribution = power * light.color.grayscale * falloff * falloff;
            if (!(contribution > 0.01f))
            {
                continue;
            }
            // A crowded cluster must not generate unbounded physics work or give free concealment: unknown = no effect.
            if (++rays > MaxLampRays)
            {
                return -1f;
            }
            if (Physics.Linecast(eye, entry.Position, LayersMaskController.HighPolyWithTerrainMask, QueryTriggerInteraction.Ignore))
            {
                continue;
            }
            level = Mathf.Clamp01(level + contribution);
            if (level >= LocalLightMath.DARK_LEVEL)
            {
                break;
            }
        }
        return float.IsNaN(level) || float.IsInfinity(level) ? -1f : level;
    }
}
