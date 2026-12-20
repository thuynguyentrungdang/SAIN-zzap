using System;
using SAIN.Components;
using SAIN.Preset.Shared.Enums;
using SAIN.Preset.Shared.GlobalSettings;
using SAIN.SAINComponent.Classes.Tactics;
using UnityEngine;

namespace SAIN.SAINComponent.Classes;

public class SAINAILimit : BotComponentClassBase
{
    public event Action<AILimitSetting> OnAILimitChanged;
    public AILimitSetting CurrentAILimit { get; private set; }
    public float ClosestPlayerDistanceSqr { get; private set; }

    public SAINAILimit(BotComponent sain)
        : base(sain)
    {
        TickRequirement = ESAINTickState.OnlyBotActive;
    }

    public override void ManualUpdate()
    {
        CheckAILimit();
        base.ManualUpdate();
    }

    private void CheckAILimit()
    {
        AILimitSetting lastLimit = CurrentAILimit;
        if (Bot.EnemyController.ActiveHumanEnemy)
        {
            CurrentAILimit = AILimitSetting.None;
            ClosestPlayerDistanceSqr = -1f;
        }
        else if (_checkDistanceTime < Time.time)
        {
            _checkDistanceTime = Time.time + GlobalSettings.General.AILimit.AILimitUpdateFrequency * UnityEngine.Random.Range(0.9f, 1.1f);
            var gameWorld = GameWorldComponent.Instance;
            if (
                gameWorld != null
                && GameWorldComponent.Instance.PlayerTracker.FindClosestHumanPlayer(out float closestPlayerDistance, PlayerComponent, out _)
                    != null
            )
            {
                CurrentAILimit = CheckDistances(closestPlayerDistance);
                ClosestPlayerDistanceSqr = closestPlayerDistance;
            }
        }
        if (lastLimit != CurrentAILimit)
        {
            OnAILimitChanged?.Invoke(CurrentAILimit);
        }
    }

    private AILimitSetting CheckDistances(float closestPlayerDist)
    {
        var aiLimit = GlobalSettingsClass.Instance.General.AILimit;
        if (closestPlayerDist < aiLimit.AILimitRanges[AILimitSetting.Far])
        {
            return AILimitSetting.None;
        }
        if (closestPlayerDist < aiLimit.AILimitRanges[AILimitSetting.VeryFar])
        {
            return AILimitSetting.Far;
        }
        if (closestPlayerDist < aiLimit.AILimitRanges[AILimitSetting.Narnia])
        {
            return AILimitSetting.VeryFar;
        }
        return AILimitSetting.Narnia;
    }

    /// <summary>
    /// Is a human player closer than the AI limit 'Far' range? Used by the "skip tactics vs far AI" switch only (kept apart from
    /// CurrentAILimit, which stops updating while a human enemy is known). Cached for 1 s of real time per bot, no allocation.
    /// Authority only: a Fika host/headless sees every human player in its own AlivePlayersDictionary; other peers do not run bots.
    /// </summary>
    internal bool IsHumanNearForTactics()
    {
        float now = Time.unscaledTime;
        if (now < _nearHumanRefreshTime)
        {
            return _nearHuman;
        }

        _nearHumanRefreshTime = now + NEAR_HUMAN_REFRESH * UnityEngine.Random.Range(0.9f, 1.1f);
        var tracker = GameWorldComponent.Instance?.PlayerTracker;
        float sqrDistance = float.MaxValue;
        if (tracker != null)
        {
            tracker.FindClosestHumanPlayer(out sqrDistance, Bot.Position, out _);
        }
        if (!TacticAiGate.HumansLogged)
        {
            // Only reached with the switch on (the gate calls this); one line per raid, covers the no-human case too.
            TacticAiGate.LogHumansOnce(tracker, Bot.Position);
        }

        // TryGetValue writes 0 into `range` on a miss, so fall back to the default range explicitly.
        float range;
        var ranges = GlobalSettings.General.AILimit.AILimitRanges;
        if (ranges == null || !ranges.TryGetValue(AILimitSetting.Far, out range))
        {
            range = TacticGateMath.DefaultNearHumanRange;
        }
        _nearHuman = TacticGateMath.HumanNear(sqrDistance, range);
        return _nearHuman;
    }

    private const float NEAR_HUMAN_REFRESH = 1f;
    private float _nearHumanRefreshTime;
    private bool _nearHuman;
    private float _checkDistanceTime;
}
