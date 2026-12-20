using System.Text;
using SAIN.Components;
using SAIN.Components.PlayerComponentSpace;
using SAIN.Preset.Shared.GlobalSettings;
using UnityEngine;

namespace SAIN.SAINComponent.Classes.Tactics;

/// <summary>
/// SAIN-4.6 fork idea, switch Performance.SkipTacticsVsFarAI (default off): while a bot's enemy is another AI and no human
/// player is near the bot, the combat tactics answer "not applicable" before doing any work, so SAIN's own decision runs.
/// Gated hooks: DoorTacticClass ShallUse / ShallHoldDoor / ShallClearOnSearch / ShallStartSupportRole, SquadCombatClass
/// ShallUse / ShallTrade / ShallManeuver, RepositionClass ShallUse. NOT gated on purpose (already armed by a gated session, a
/// retreat/pull-back armed against an AI must still finish if the human leaves): DoorTacticClass.ShallEmergencyRetreat,
/// RepositionClass.ShallPullBack, RepositionClass.Observe (first-contact history is always recorded).
/// Evaluated on the authority only (bots only run there); the human-distance check is cached per bot
/// (SAINAILimit.IsHumanNearForTactics), no LINQ, no allocation.
/// </summary>
internal static class TacticAiGate
{
    private static bool _logged;
    private static bool _humansLogged;

    /// <summary>True once the per-raid human-list log line was written (reset in Clear()).</summary>
    internal static bool HumansLogged => _humansLogged;

    /// <summary>
    /// Verify log, once per raid, switch on only: which players the near-human check treats as human (PlayerComponent.IsAI == false).
    /// Expect on a Fika headless host: only ObservedPlayer entries, none with yours=True. Empty list = no human found.
    /// The string is built only here (one time per raid), never per tick.
    /// </summary>
    internal static void LogHumansOnce(PlayerSpawnTracker tracker, Vector3 botPosition)
    {
        if (_humansLogged)
        {
            return;
        }
        _humansLogged = true;
        var sb = new StringBuilder();
        if (tracker != null)
        {
            foreach (var component in tracker.AlivePlayersDictionary.Values)
            {
                if (component == null || component.Player == null || component.IsAI)
                {
                    continue;
                }
                if (sb.Length > 0)
                {
                    sb.Append(", ");
                }
                var player = component.Player;
                sb.Append(player.Profile?.Nickname)
                    .Append(" yours=").Append(player.IsYourPlayer)
                    .Append(' ').Append(player.GetType().Name)
                    .Append(' ').Append(Vector3.Distance(component.Position, botPosition).ToString("0")).Append('m');
            }
        }
        Logger.LogInfo($"[SAIN] TacticGate humans: headless={ModDetection.ProjectFikaHeadlessLoaded}{(tracker == null ? " tracker=null" : "")} [{sb}]");
    }

    /// <summary>
    /// True = skip the tactic. enemy null = the bot's goal enemy. Cheap: one settings read, then (switch on only) the enemy check.
    /// </summary>
    internal static bool Blocks(BotComponent bot, SAIN.SAINComponent.Classes.EnemyClasses.Enemy enemy)
    {
        var settings = GlobalSettingsClass.Instance?.General?.Performance;
        if (settings == null || !settings.SkipTacticsVsFarAI || bot == null)
        {
            return false;
        }

        enemy ??= bot.GoalEnemy;
        // No enemy / a human or player-controlled enemy: the tactics keep running as before.
        if (enemy?.EnemyPlayer == null || !enemy.IsAI)
        {
            return false;
        }

        var limit = bot.AILimit;
        if (limit == null || !TacticGateMath.Suppress(true, true, limit.IsHumanNearForTactics()))
        {
            return false;
        }

        if (!_logged)
        {
            _logged = true;
            Logger.LogInfo(
                "[SAIN] 'Skip Combat Tactics Vs Far AI' is on: combat tactics are skipped for bots fighting AI with no human player near (logged once per raid)."
            );
        }
        return true;
    }

    /// <summary>Raid end (BotManagerComponent.OnDestroy): the next raid logs again.</summary>
    internal static void Clear()
    {
        _logged = false;
        _humansLogged = false;
    }
}
