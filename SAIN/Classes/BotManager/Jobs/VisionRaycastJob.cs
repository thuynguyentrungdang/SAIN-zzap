using System;
using System.Collections;
using System.Collections.Generic;
using SAIN.Helpers;
using SAIN.Models.Enums;
using SAIN.Models.Structs;
using SAIN.SAINComponent.Classes.EnemyClasses;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace SAIN.Components;

public class VisionRaycastJob : BotManagerBase
{
    private static readonly QueryParameters _losParams = new(LayersMaskController.HighPolyWithTerrainNoGrassMask);
    private static readonly QueryParameters _visParams = new(LayersMaskController.AI);
    private static readonly QueryParameters _shootParams = new(LayersMaskController.HighPolyWithTerrainMaskAI);

    private const float VISION_UPDATE_INTERVAL = 1f / 30f;
    private const float VISION_JOB_INTERVAL = 1f / 30f;
    private const int RAYCAST_CHECKS = 3;
    private const int MIN_BATCH_CAPACITY = 128;

    private bool _disposed = false;
    private readonly List<Enemy> _enemies = [];
    private readonly List<EBodyPartColliderType> _colliderTypes = [];
    private readonly List<Vector3> _castPoints = [];

    public VisionRaycastJob(BotManagerComponent botcontroller)
        : base(botcontroller)
    {
        botcontroller.StartCoroutine(EnemyVisionJob());
        botcontroller.StartCoroutine(UpdateEFTVision());
    }

    private IEnumerator EnemyVisionJob()
    {
        WaitForSeconds wait = new(VISION_JOB_INTERVAL);
        yield return wait;
        while (BotController != null && !_disposed)
        {
            // C# cannot yield inside a try that has a catch, so the cycle is two guarded segments around the yield.
            // A throw used to end this coroutine for good (vision dead for every bot until raid end, TempJob arrays
            // leaked); now it is logged once per raid, the arrays/handle are cleaned up and the loop carries on.
            int enemyCount = 0;
            bool scheduled = false;
            try
            {
                HashSet<BotComponent> bots = BotController.BotSpawnController?.SAINBots;
                if (bots != null && bots.Count > 0)
                {
                    FindEnemies(bots, _enemies);
                    enemyCount = _enemies.Count;
                    if (enemyCount > 0)
                    {
                        int totalParts = 0;
                        for (int i = 0; i < enemyCount; i++)
                        {
                            totalParts += _enemies[i].Vision.EnemyParts.PartsArray.Length;
                        }
                        int totalRaycasts = totalParts * RAYCAST_CHECKS;

                        // No body parts means no commands and nothing to analyze (AnalyzeHits walks the same empty part lists).
                        if (totalRaycasts > 0)
                        {
                            ReserveBatch(totalRaycasts);
                            _batchCount = totalRaycasts;
                            NativeArray<RaycastCommand> commands = _commands.GetSubArray(0, totalRaycasts);
                            NativeArray<RaycastHit> hits = _hits.GetSubArray(0, totalRaycasts);
                            // The persistent buffer holds last cycle's results; start from the same zeroed state a fresh TempJob array had.
                            for (int i = 0; i < totalRaycasts; i++)
                            {
                                hits[i] = default;
                            }

                            CreateCommands(commands, enemyCount);
                            _handle = RaycastCommand.ScheduleBatch(commands, hits, 32);
                            scheduled = true;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                scheduled = false;
                ReportFault("schedule", ex);
                ReleaseBatch();
            }

            if (scheduled)
            {
                yield return null;

                try
                {
                    _handle.Complete();
                    if (!_disposed)
                    {
                        // Only the used prefix of the persistent buffers holds this cycle's results.
                        AnalyzeHits(_hits.GetSubArray(0, _batchCount), _commands.GetSubArray(0, _batchCount), enemyCount);
                    }
                }
                catch (Exception ex)
                {
                    ReportFault("read", ex);
                }
                finally
                {
                    ReleaseBatch();
                }
            }

            yield return wait;
        }
    }

    private IEnumerator UpdateEFTVision()
    {
        WaitForSeconds wait = new(VISION_UPDATE_INTERVAL);
        WaitForFixedUpdate waitForFixedUpdate = new();
        yield return wait;
        while (BotController != null)
        {
            yield return waitForFixedUpdate;
            HashSet<BotComponent> botGroup1 = BotController.BotSpawnController.BotGroup1;
            if (botGroup1.Count > 0)
            {
                float currentTime = Time.time;
                foreach (var bot in botGroup1)
                {
                    bot.Vision.BotLook.UpdateLook(currentTime);
                }
            }
            yield return null;

            yield return waitForFixedUpdate;
            HashSet<BotComponent> botGroup2 = BotController.BotSpawnController.BotGroup2;
            if (botGroup2.Count > 0)
            {
                float currentTime = Time.time;
                foreach (var bot in botGroup2)
                {
                    bot.Vision.BotLook.UpdateLook(currentTime);
                }
            }
            yield return null;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (!_handle.IsCompleted)
        {
            _handle.Complete();
        }
        ReleaseBatch();
        DisposeBuffers();

        _enemies.Clear();
        _colliderTypes.Clear();
        _castPoints.Clear();
    }

    private JobHandle _handle;
    // Persistent, grow-only (power of two) buffers reused every cycle; only the first _batchCount entries are live.
    // Freed in Dispose (BotJobsClass.Dispose, raid teardown).
    private NativeArray<RaycastHit> _hits;
    private NativeArray<RaycastCommand> _commands;
    private int _batchCount;
    private readonly HashSet<string> _faultsReported = [];

    // Makes sure the buffers hold at least `raycasts` entries. Only called with no job in flight (each cycle completes first).
    private void ReserveBatch(int raycasts)
    {
        if (_commands.IsCreated && _hits.IsCreated && _commands.Length >= raycasts && _hits.Length >= raycasts)
        {
            return;
        }

        DisposeBuffers();
        int capacity = Mathf.NextPowerOfTwo(Mathf.Max(raycasts, MIN_BATCH_CAPACITY));
        _commands = new NativeArray<RaycastCommand>(capacity, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
        _hits = new NativeArray<RaycastHit>(capacity, Allocator.Persistent);
    }

    // Completes the job. The buffers stay allocated for the next cycle. Safe to call twice and after a partial setup.
    private void ReleaseBatch()
    {
        try
        {
            _handle.Complete();
        }
        catch (Exception ex)
        {
            ReportFault("release", ex);
        }
        _batchCount = 0;
    }

    private void DisposeBuffers()
    {
        if (_hits.IsCreated)
        {
            _hits.Dispose();
        }
        if (_commands.IsCreated)
        {
            _commands.Dispose();
        }
        _hits = default;
        _commands = default;
    }

    // First fault per stage per raid only (this object lives one raid); the full exception, never silent.
    private void ReportFault(string stage, Exception ex)
    {
        if (_faultsReported.Add(stage))
        {
            Logger.LogWarning($"[SAIN] Vision raycast job threw in its {stage} step - skipped, job keeps running: {ex}");
        }
    }

    private void CreateCommands(NativeArray<RaycastCommand> raycastCommands, int enemyCount)
    {
        _colliderTypes.Clear();
        _castPoints.Clear();

        int commands = 0;

        const float MinDist = 0.01f;
        const float Padding = 0.05f;

        for (int i = 0; i < enemyCount; i++)
        {
            var enemy = _enemies[i];
            var botTransform = enemy.Bot.Transform;

            Vector3 eyePosition = botTransform.EyePosition;
            Vector3 weaponFirePort = botTransform.WeaponData.FirePort;

            var parts = enemy.Vision.EnemyParts.PartsArray;

            for (int j = 0; j < parts.Length; j++)
            {
                var part = parts[j];

                SAINBodyPartRaycast raycastData = part.GetRaycast();
                Vector3 castPoint = raycastData.CastPoint;

                _colliderTypes.Add(raycastData.ColliderType);
                _castPoints.Add(castPoint);

                Vector3 eyeVec = castPoint - eyePosition;
                float eyeMag = eyeVec.magnitude;
                Vector3 eyeDir = eyeMag > 1e-6f ? (eyeVec / eyeMag) : Vector3.forward;
                float eyeDist = Mathf.Max(eyeMag, MinDist);

                Vector3 weaponVec = castPoint - weaponFirePort;
                float weaponMag = weaponVec.magnitude;
                Vector3 weaponDir = weaponMag > 1e-6f ? (weaponVec / weaponMag) : Vector3.forward;
                float weaponDist = Mathf.Max(weaponMag, MinDist);

                raycastCommands[commands++] = new RaycastCommand(eyePosition, eyeDir, _losParams, eyeDist + Padding);
                raycastCommands[commands++] = new RaycastCommand(eyePosition, eyeDir, _visParams, eyeDist + Padding);
                raycastCommands[commands++] = new RaycastCommand(weaponFirePort, weaponDir, _shootParams, weaponDist + Padding);
            }
        }
    }

    private void AnalyzeHits(NativeArray<RaycastHit> raycastHits, NativeArray<RaycastCommand> commands, int enemyCount)
    {
        float time = Time.time;
        int hits = 0;
        int colliderTypeCount = 0;

        for (int i = 0; i < enemyCount; i++)
        {
            var enemy = _enemies[i];
            var parts = enemy.Vision.EnemyParts.PartsArray;
            for (int j = 0; j < parts.Length; j++)
            {
                var part = parts[j];
                EBodyPartColliderType colliderType = _colliderTypes[colliderTypeCount];
                Vector3 castPoint = _castPoints[colliderTypeCount];
                colliderTypeCount++;

                if (SAINPlugin.LoadedPreset.GlobalSettings.General.Debug.Gizmos.DrawLineOfSightGizmos)
                {
                    var cmd = commands[hits];
                    var hit = raycastHits[hits];

                    Vector3 from = cmd.from;

                    if (hit.collider == null)
                    {
                        DebugGizmos.DrawSphere(castPoint, 0.03f, Color.yellow, 0.2f);
                        DebugGizmos.DrawLine(from, castPoint, Color.green, 0.025f, 0.2f);
                    }
                }

                part.SetLineOfSight(castPoint, colliderType, raycastHits[hits++], ERaycastCheck.LineofSight, time);
                part.SetLineOfSight(castPoint, colliderType, raycastHits[hits++], ERaycastCheck.Vision, time);
                part.SetLineOfSight(castPoint, colliderType, raycastHits[hits++], ERaycastCheck.Shoot, time);
            }
        }
    }

    private static void FindEnemies(HashSet<BotComponent> bots, List<Enemy> enemies)
    {
        float currentTime = Time.time;
        enemies.Clear();
        foreach (BotComponent bot in bots)
        {
            if (bot != null)
            {
                foreach (Enemy enemy in bot.EnemyController.EnemiesArray)
                {
                    if (enemy.ShallCheckLoS(currentTime))
                    {
                        enemies.Add(enemy);
                    }
                }
            }
        }
    }
}
