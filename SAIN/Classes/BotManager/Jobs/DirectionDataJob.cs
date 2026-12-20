using System;
using System.Collections;
using System.Collections.Generic;
using SAIN.Components.PlayerComponentSpace;
using SAIN.Models.Direction;
using UnityEngine;

namespace SAIN.Components.BotControllerSpace.Classes.Raycasts;

/// <summary>
/// Keeps every player's distance/direction to every other player current (PlayerDistanceData: Position, Direction,
/// DirectionNormal, Distance). Every ~2 frames it recomputes every pair and publishes the values in the same frame
/// (the old job also made them visible in the frame it gathered them).
/// This used to schedule a job over a managed-reference struct with per-cycle TempJob allocations; the work is a few
/// hundred subtractions for a raid's player count, so it is a plain main-thread loop with no allocations
/// (nothing native, nothing to dispose). The values are the same ones the job produced. The angle/dot-product fields the
/// old job also filled had no readers anywhere and are gone.
/// </summary>
public class DirectionDataJob : BotManagerBase
{
    private bool _faultReported;

    public DirectionDataJob(BotManagerComponent botController)
        : base(botController)
    {
        botController.StartCoroutine(DirectionDataJobLoop());
    }

    private IEnumerator DirectionDataJobLoop()
    {
        yield return null;
        while (GameWorldComponent.Instance != null)
        {
            HashSet<PlayerComponent> players = GameWorldComponent.Instance.PlayerTracker?.AlivePlayerArray;
            if (players == null || players.Count <= 1)
            {
                yield return null;
                continue;
            }

            // C# cannot yield inside a try that has a catch, so the update is its own guarded segment.
            int owners = 0;
            try
            {
                owners = UpdatePairs(players);
            }
            catch (Exception ex)
            {
                ReportFault(ex);
            }

            if (owners > 0)
            {
                // Same cadence as the old job (gather frame, then one more frame before the next cycle).
                yield return null;
            }
            yield return null;
        }
    }

    // Recomputes every (owner, other) pair, in the order the owners' OtherPlayersData lists hold them, and publishes it. Returns the owner count.
    private int UpdatePairs(HashSet<PlayerComponent> players)
    {
        int owners = 0;
        foreach (PlayerComponent owner in players)
        {
            if (owner == null || owner.OtherPlayersData == null)
            {
                continue;
            }

            owners++;
            Vector3 ownerPosition = owner.Position;
            List<OtherPlayerData> others = owner.OtherPlayersData.DataList;
            for (int i = 0; i < others.Count; i++)
            {
                OtherPlayerData other = others[i];
                if (other == null || other.OtherPlayerComponent == null)
                {
                    continue;
                }

                Vector3 otherPosition = other.OtherPlayerComponent.Position;
                PairDirectionMath pair = PairDirectionMath.Between(
                    ownerPosition.x,
                    ownerPosition.y,
                    ownerPosition.z,
                    otherPosition.x,
                    otherPosition.y,
                    otherPosition.z
                );
                other.DistanceData.Set(otherPosition, in pair);
            }
        }
        return owners;
    }

    // First fault per raid only; the full exception, never silent. The loop carries on next cycle.
    private void ReportFault(Exception ex)
    {
        if (!_faultReported)
        {
            _faultReported = true;
            Logger.LogWarning($"[SAIN] Player direction job threw - skipped, job keeps running: {ex}");
        }
    }

    public void Dispose() { }
}
