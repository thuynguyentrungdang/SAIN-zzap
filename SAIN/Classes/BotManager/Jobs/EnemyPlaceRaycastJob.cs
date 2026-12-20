using System;
using System.Collections;
using System.Collections.Generic;
using SAIN.Preset.Shared.GlobalSettings;
using SAIN.SAINComponent.Classes.EnemyClasses;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace SAIN.Components;

/// <summary>
/// Distance + line-of-sight checks for every remembered enemy place (last seen / heard / squad seen / squad heard).
/// SAIN-4.6 fork port: the distances are two subtractions per place, so they are computed on the main thread instead of in a job
/// with 5 TempJob arrays; the raycast command / hit buffers are persistent grow-only arrays (released in Dispose).
/// Switches (Performance settings, both default off = the old behaviour): ThrottleEnemyPlaceChecks, EnemyPlaceFullLengthRay.
/// Runs on the bot authority only (the manager exists only where bots run).
/// </summary>
public class EnemyPlaceRaycastJob : BotManagerBase
{
    /// <summary>Fork value: a pause of 0.1 s real time between batches, about 8 batches a second.</summary>
    private const float THROTTLED_INTERVAL = 0.1f;

    public EnemyPlaceRaycastJob(BotManagerComponent botcontroller)
        : base(botcontroller)
    {
        botcontroller.StartCoroutine(EnemyPlaceJobLoop());
    }

    private readonly List<EnemyPlace> PlacesToCheck = new();
    private readonly List<(float ToBot, float ToEnemy)> _distances = new();
    private readonly HashSet<string> _faultsReported = new();
    private bool _raycastPending;
    private bool _disposed;
    private float _nextBatchTime;

    private IEnumerator EnemyPlaceJobLoop()
    {
        yield return null;

        while (!_disposed)
        {
            if (BotController == null)
            {
                yield return null;
                continue;
            }

            var bots = BotController.BotSpawnController?.SAINBots;
            if (bots == null || bots.Count == 0)
            {
                yield return null;
                continue;
            }

            if (BotController.BotGame?.Status == EFT.GameStatus.Stopping)
            {
                yield return null;
                continue;
            }

            // Real-time pause between batches (frame-rate independent); 0 = the old every-frame cadence.
            if (Time.unscaledTime < _nextBatchTime)
            {
                yield return null;
                continue;
            }

            // C# cannot yield inside a try that has a catch, so the cycle is two guarded segments around the yield.
            // A throw here used to end this coroutine for good; now it is logged once per raid, the buffers/handle are
            // cleaned up and the loop carries on.
            int count;
            try
            {
                count = ScheduleBatch(bots);
            }
            catch (Exception ex)
            {
                count = 0;
                ReportFault("schedule", ex);
                ReleaseBatch();
            }

            if (count == 0)
            {
                yield return null;
                continue;
            }

            yield return null;
            if (_disposed)
            {
                yield break;
            }

            try
            {
                ReadBatch(count);
            }
            catch (Exception ex)
            {
                ReportFault("read", ex);
                ReleaseBatch();
            }
            finally
            {
                PlacesToCheck.Clear();
                _distances.Clear();
            }

            var settings = GlobalSettingsClass.Instance?.General?.Performance;
            _nextBatchTime = settings != null && settings.ThrottleEnemyPlaceChecks ? Time.unscaledTime + THROTTLED_INTERVAL : 0f;
        }
    }

    /// <summary>Collects the places, fills the commands and schedules the batch. Returns the command count (0 = nothing scheduled).</summary>
    private int ScheduleBatch(HashSet<BotComponent> bots)
    {
        PlacesToCheck.Clear();
        _distances.Clear();
        foreach (BotComponent bot in bots)
        {
            if (bot?.BotActive == true)
            {
                foreach (Enemy enemy in bot.EnemyController.EnemiesArray)
                {
                    if (enemy?.EnemyKnown == true)
                    {
                        if (enemy.KnownPlaces.LastHeardPlace != null)
                        {
                            PlacesToCheck.Add(enemy.KnownPlaces.LastHeardPlace);
                        }

                        if (enemy.KnownPlaces.LastSeenPlace != null)
                        {
                            PlacesToCheck.Add(enemy.KnownPlaces.LastSeenPlace);
                        }

                        if (enemy.KnownPlaces.LastSquadHeardPlace != null)
                        {
                            PlacesToCheck.Add(enemy.KnownPlaces.LastSquadHeardPlace);
                        }

                        if (enemy.KnownPlaces.LastSquadSeenPlace != null)
                        {
                            PlacesToCheck.Add(enemy.KnownPlaces.LastSquadSeenPlace);
                        }
                    }
                }
            }
        }

        int count = PlacesToCheck.Count;
        if (count == 0)
        {
            return 0;
        }

        Reserve(count);
        NativeArray<RaycastCommand> commands = _commands.GetSubArray(0, count);
        NativeArray<RaycastHit> hits = _hits.GetSubArray(0, count);
        // The persistent buffer holds last batch's results; start from the same zeroed state a fresh TempJob array had.
        for (int i = 0; i < count; i++)
        {
            hits[i] = default;
        }

        bool fullLength = GlobalSettingsClass.Instance?.General?.Performance?.EnemyPlaceFullLengthRay == true;
        var query = new QueryParameters { layerMask = Mask };
        for (int i = 0; i < count; i++)
        {
            EnemyPlace place = PlacesToCheck[i];
            var owner = place.PlaceData.Owner.Transform;
            Vector3 position = place.Position;
            _distances.Add(((owner.Position - position).magnitude, (place.PlaceData.OwnerEnemy.EnemyTransform.Position - position).magnitude));

            Vector3 headPosition = owner.EyePosition;
            Vector3 placePosition = position + Vector3.up;
            commands[i] = fullLength ? FullLengthRay(headPosition, placePosition, query) : LegacyRay(headPosition, placePosition, query);
        }

        _raycastHandle = RaycastCommand.ScheduleBatch(commands, hits, 32);
        _raycastPending = true;
        return count;
    }

    private void ReadBatch(int count)
    {
        _raycastHandle.Complete();
        _raycastPending = false;

        NativeArray<RaycastHit> hits = _hits.GetSubArray(0, count);
        for (int i = 0; i < count; i++)
        {
            EnemyPlace place = PlacesToCheck[i];
            if (place != null)
            {
                RaycastHit hit = hits[i];
                place.SetDistances(_distances[i].ToBot, _distances[i].ToEnemy, place.PlaceData.Owner);
                place.SetVisibilityOfPlace(hit.collider == null, place.PlaceData.Owner);
            }
        }
    }

    /// <summary>
    /// The old command (switch off): direction = (place + 1 m up) - eye, NOT normalized (length = the full distance), ray length
    /// fixed at 1 m. Only about the first metre in front of the eye is tested, so a place behind a wall reads as visible.
    /// </summary>
    internal static RaycastCommand LegacyRay(Vector3 eye, Vector3 target, QueryParameters query)
    {
        return new RaycastCommand(eye, target - eye, query, 1f);
    }

    /// <summary>
    /// Fixed command (EnemyPlaceFullLengthRay on, fork RaycastJob.cs PathRay): unit direction, ray length = the full
    /// eye -> (place + 1 m up) distance, so any collider in between hides the place.
    /// </summary>
    internal static RaycastCommand FullLengthRay(Vector3 eye, Vector3 target, QueryParameters query)
    {
        Vector3 delta = target - eye;
        float distance = delta.magnitude;
        return new RaycastCommand(eye, distance > 0f ? delta / distance : Vector3.forward, query, distance);
    }

    public void Dispose()
    {
        _disposed = true;
        ReleaseBatch();
        PlacesToCheck.Clear();
        _distances.Clear();
    }

    // Persistent, grow-only (power-of-two) buffers. Release points: Dispose (raid teardown through BotJobsClass.Dispose) and the
    // fault paths above; Reserve reallocates lazily afterwards.
    private NativeArray<RaycastHit> _hits;
    private NativeArray<RaycastCommand> _commands;
    private JobHandle _raycastHandle;

    private void Reserve(int count)
    {
        if (_commands.IsCreated && _hits.IsCreated && _commands.Length >= count)
        {
            return;
        }

        ReleaseBatch();
        int capacity = Mathf.NextPowerOfTwo(count);
        _commands = new NativeArray<RaycastCommand>(capacity, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
        _hits = new NativeArray<RaycastHit>(capacity, Allocator.Persistent);
    }

    private void ReleaseBatch()
    {
        if (_raycastPending)
        {
            _raycastHandle.Complete();
            _raycastPending = false;
        }

        if (_commands.IsCreated)
        {
            _commands.Dispose();
        }

        if (_hits.IsCreated)
        {
            _hits.Dispose();
        }

        _commands = default;
        _hits = default;
    }

    private void ReportFault(string stage, Exception ex)
    {
        if (_faultsReported.Add(stage))
        {
            Logger.LogWarning($"[SAIN] Enemy place raycast job threw in its {stage} step - skipped, job keeps running: {ex}");
        }
    }

    private readonly LayerMask Mask = LayersMaskController.HighPolyWithTerrainMaskAI;
}
