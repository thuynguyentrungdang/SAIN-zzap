using System.Collections.Generic;
using System.Threading.Tasks;
using Comfort.Common;
using EFT;
using EFT.Interactive;
using EFT.InventoryLogic;
using SAIN.Components;
using SAIN.Preset.Shared.GlobalSettings;
using SAIN.SAINComponent.Classes.Tactics;
using UnityEngine;

namespace SAIN.SAINComponent.Classes.WeaponFunction;

/// <summary>
/// COMET port (W04 magazine recovery, trimmed): after QuickReloadPatch dropped the bot's old magazine, the bot walks back and
/// picks that same LootItem up again. BSG's own item taker cannot do it (it skips the transaction for an item the bot itself
/// dropped), so this runs the same steps COMET does: walk, line check, native pickup animation, native inventory transaction.
/// Differences from COMET, all to bound it: it only runs from PostCombatAction (the 14 s tidy-up window, never mid-fight), a
/// magazine farther than MagRecoveryMaxDistance or older than MagRecoveryMaxAge is forgotten (COMET has neither cap), one
/// remembered magazine per bot, no BigBrain layer, no JSON trace. Default OFF (CloseCombat.RecoverDroppedMagazine).
/// Authority only by construction: SAIN bots exist where the AI runs. Main thread. Seconds-based gates, no frame counts.
/// Counters weapon.magRecovery.* . Not game-tested.
/// </summary>
internal static class DroppedMagazineRecovery
{
    private const float ExpectSeconds = 3f;
    private const float PickRange = 1.5f;
    private const float NoProgressSeconds = 8f;
    private const float StepTimeoutSeconds = 8f;
    private const float TransactionTimeoutSeconds = 5f;

    private sealed class State
    {
        public float ExpectUntil;
        public LootItem Loot;
        public string ItemId;
        public float DroppedAt;
        public bool Active;
        public float ProgressAt;
        public float BestDistance;
        public float NextMove;
        public bool Arrived;
        public bool Stopped;
        public bool Picking;
        public bool Ready;
        public float PickupAt;
        public object PickupRequestedFrom;
        public int Token;
        public System.Action PickupCallback;
        public Task<IResult> Transaction;
        public float TransactionAt;
    }

    private static readonly Dictionary<string, State> _states = new();
    private static int _blockMask;

    /// <summary>QuickReloadPatch is about to drop this bot's magazine: the next magazine this bot throws is it.</summary>
    public static void Expect(string profileId, float now)
    {
        if (string.IsNullOrEmpty(profileId))
        {
            return;
        }
        if (!_states.TryGetValue(profileId, out State s))
        {
            s = new State();
            _states[profileId] = s;
        }
        s.ExpectUntil = now + ExpectSeconds;
    }

    /// <summary>GameWorld.ThrowItem postfix.</summary>
    public static void OnThrown(Item item, IPlayer player, LootItem loot)
    {
        if (loot == null || item is not Magazine || player == null || !_states.TryGetValue(player.ProfileId, out State s))
        {
            return;
        }
        float now = Time.time;
        if (now > s.ExpectUntil || !ReferenceEquals(loot.Item, item))
        {
            return;
        }
        ResetFlow(s);
        s.ExpectUntil = 0f;
        s.Loot = loot;
        s.ItemId = item.Id.ToString();
        s.DroppedAt = now;
        TacticDiagnostics.Count("weapon.magRecovery.dropped");
    }

    /// <summary>
    /// Called every frame from PostCombatAction.Update while the bot is calm. True = recovery used this frame (the caller skips
    /// the rest of its update). False = nothing to do (or gave up).
    /// </summary>
    public static bool Tick(BotComponent bot)
    {
        var cfg = GlobalSettingsClass.Instance?.General?.CloseCombat;
        if (cfg == null || !cfg.RecoverDroppedMagazine || bot == null || !_states.TryGetValue(bot.ProfileId, out State s) || s.Loot == null)
        {
            return false;
        }
        float now = Time.time;
        if (s.Transaction != null)
        {
            if (!s.Transaction.IsCompleted)
            {
                if (now - s.TransactionAt > TransactionTimeoutSeconds)
                {
                    Fail(bot, s, "transaction timeout");
                    return false;
                }
                return true;
            }
            FinishTransaction(bot, s);
            return false;
        }
        LootItem loot = s.Loot;
        if (loot == null || loot.Item == null || now - s.DroppedAt > cfg.MagRecoveryMaxAge)
        {
            Forget(bot, s, "gone or too old");
            return false;
        }
        Vector3 goal = loot.transform.position;
        float distance = Vector3.Distance(bot.Position, goal);
        if (!s.Active)
        {
            if (distance > cfg.MagRecoveryMaxDistance)
            {
                Forget(bot, s, "too far");
                return false;
            }
            s.Active = true;
            s.ProgressAt = now;
            s.BestDistance = distance;
            s.NextMove = 0f;
            TacticDiagnostics.Count("weapon.magRecovery.started");
        }
        if (distance < s.BestDistance - 0.2f)
        {
            s.BestDistance = distance;
            s.ProgressAt = now;
        }
        if (now - s.ProgressAt > NoProgressSeconds && !s.Picking)
        {
            Fail(bot, s, "no progress");
            return false;
        }
        if (distance > PickRange)
        {
            if (now >= s.NextMove)
            {
                s.NextMove = now + 1f;
                if (!bot.Mover.WalkToPoint(goal, true, 1.2f))
                {
                    Fail(bot, s, "walk declined");
                    return false;
                }
            }
            bot.Mover.SetTargetMoveSpeed(0.8f);
            bot.Mover.SetTargetPose(1f);
            bot.Steering.LookToMovingDirection();
            return true;
        }
        if (!s.Stopped)
        {
            s.Stopped = true;
            bot.Mover.Stop();
        }
        bot.Steering.LookToPoint(goal + Vector3.up * 0.2f);
        // Proximity alone must not collect a magazine through a wall or from another floor.
        if (_blockMask == 0)
        {
            _blockMask = LayerMask.GetMask("HighPolyCollider", "Terrain", "Door");
        }
        if (
            Physics.Linecast(bot.Position + Vector3.up * 1.4f, goal + Vector3.up * 0.05f, out RaycastHit hit, _blockMask, QueryTriggerInteraction.Ignore)
            && hit.collider.GetComponentInParent<LootItem>() != loot
        )
        {
            Fail(bot, s, "pickup obstructed");
            return false;
        }
        if (!s.Arrived)
        {
            s.Arrived = true;
            s.Ready = false;
            s.PickupAt = now;
        }
        Player player = bot.Player;
        var movement = player.MovementContext;
        if (s.Picking && !s.Ready && !ReferenceEquals(movement.OverridenState, movement.PickUpState))
        {
            // native pickup state was interrupted
            s.Picking = false;
            s.PickupRequestedFrom = null;
            s.Token++;
        }
        if (!s.Picking)
        {
            // The move state's Pickup is empty until it is back in Idle: retry on state change rather than assume it started.
            var current = player.CurrentManagedState;
            if (movement.OverridenState == null && !ReferenceEquals(s.PickupRequestedFrom, current))
            {
                s.PickupRequestedFrom = current;
                int token = ++s.Token;
                s.PickupCallback = () =>
                {
                    if (s.Token == token)
                    {
                        s.Ready = true;
                    }
                };
                current.Pickup(true, s.PickupCallback);
                s.Picking = ReferenceEquals(movement.OverridenState, movement.PickUpState);
            }
            if (!s.Picking && now - s.PickupAt > StepTimeoutSeconds)
            {
                Fail(bot, s, "pickup state not entered");
                return false;
            }
            return true;
        }
        if (!s.Ready)
        {
            if (now - s.PickupAt > StepTimeoutSeconds)
            {
                Fail(bot, s, "pickup animation did not finish");
                return false;
            }
            return true;
        }
        var inventory = player.InventoryController;
        var place = ItemManipulator.QuickFindAppropriatePlace(loot.Item, inventory, new[] { inventory.Inventory.Equipment }, ItemManipulator.EMoveItemOrder.PickUp, true);
        if (!place.Succeeded)
        {
            Fail(bot, s, "no inventory space");
            return false;
        }
        // Native transaction consumes the existing LootItem: nothing spawned or duplicated.
        s.TransactionAt = now;
        s.Transaction = inventory.TryRunNetworkTransaction(place, null);
        return true;
    }

    /// <summary>The caller stops asking (action ended, enemy heard, healing). Leaves the magazine remembered for a later try.</summary>
    public static void Release(BotComponent bot)
    {
        if (bot != null && _states.TryGetValue(bot.ProfileId, out State s) && (s.Active || s.Picking))
        {
            Interrupt(bot, s);
        }
    }

    public static void Clear()
    {
        _states.Clear();
    }

    private static void FinishTransaction(BotComponent bot, State s)
    {
        Task<IResult> task = s.Transaction;
        s.Transaction = null;
        bool confirmed = false;
        if (task.Status == TaskStatus.RanToCompletion && task.Result.Succeed)
        {
            foreach (Item item in bot.Player.Inventory.Equipment.GetAllItems())
            {
                if (item.Id.ToString() == s.ItemId)
                {
                    confirmed = true;
                    break;
                }
            }
        }
        else if (task.IsFaulted)
        {
            _ = task.Exception; // observe it
        }
        if (confirmed)
        {
            TacticDiagnostics.Count("weapon.magRecovery.completed");
            Forget(bot, s, null);
        }
        else
        {
            Fail(bot, s, "transaction not confirmed");
        }
    }

    private static void Fail(BotComponent bot, State s, string reason)
    {
        TacticDiagnostics.Count("weapon.magRecovery.failed");
        Forget(bot, s, reason);
    }

    private static void Forget(BotComponent bot, State s, string reason)
    {
        if (reason != null && TacticDiagnostics.LogOn)
        {
            TacticDiagnostics.LogCloseCombat($"[MagRecovery] [{bot.name}] gave up: {reason}");
        }
        Interrupt(bot, s);
        s.Loot = null;
        s.ItemId = null;
        s.Transaction = null;
    }

    private static void Interrupt(BotComponent bot, State s)
    {
        var movement = bot.Player.MovementContext;
        if (s.Picking && ReferenceEquals(movement.OverridenState, movement.PickUpState) && (ReferenceEquals(movement.PickupAction, s.PickupCallback) || (s.Ready && movement.PickupAction == null)))
        {
            try
            {
                bot.Player.CurrentManagedState.Pickup(false, null);
                bot.Player.UpdateInteractionCast();
            }
            catch (System.Exception)
            {
                // leaving the native pickup state is best-effort
            }
        }
        if (ReferenceEquals(movement.PickupAction, s.PickupCallback))
        {
            movement.PickupAction = null;
        }
        // only cancel movement this feature started (a calm bot's cover walk etc. must survive a "too far" give-up)
        bool wasMoving = s.Active;
        ResetFlow(s);
        if (wasMoving)
        {
            bot.Mover.Stop();
        }
    }

    private static void ResetFlow(State s)
    {
        s.Active = false;
        s.Arrived = false;
        s.Stopped = false;
        s.Picking = false;
        s.Ready = false;
        s.Token++;
        s.PickupRequestedFrom = null;
        s.PickupCallback = null;
    }
}
