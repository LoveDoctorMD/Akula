using System.Collections.Generic;
using System.Text;
using Comfort.Common;
using DrakiaXYZ.BigBrain.Brains;
using EFT;
using UnityEngine;
using UnityEngine.AI;

namespace Akula.Client.Collectors;

/// <summary>
/// "The boys": the debt collectors Akula sends after a player who will not pay.
/// They are raiders at impossible difficulty, spawned by the server only in a
/// raid where the debt roll hit. Out of combat they close in on the debtor;
/// the moment they see anyone, the normal combat layers (SAIN's, when
/// installed) take over at higher priority.
/// </summary>
public sealed class CollectorLayer : CustomLayer
{
    public CollectorLayer(BotOwner botOwner, int priority) : base(botOwner, priority)
    {
    }

    public override string GetName() => "AkulaCollector";

    public static bool IsCollector(BotOwner bot)
    {
        if (bot?.Profile?.Info?.Settings == null || !AkulaState.Current.Collectors)
        {
            return false;
        }

        return bot.Profile.Info.Settings.Role == WildSpawnType.pmcBot
               && bot.Profile.Info.Settings.BotDifficulty == BotDifficulty.impossible;
    }

    public override bool IsActive()
    {
        if (!IsCollector(BotOwner) || BotOwner.Memory == null || BotOwner.Memory.GoalEnemy != null)
        {
            return false;
        }

        var target = Singleton<GameWorld>.Instance?.MainPlayer;
        return target != null && target.HealthController != null && target.HealthController.IsAlive;
    }

    public override Action GetNextAction() => new Action(typeof(CollectorHuntLogic), "Collecting");

    public override bool IsCurrentActionEnding() => !IsActive();
}

public sealed class CollectorHuntLogic : CustomLogic
{
    private float _nextRepath;
    private Vector3 _lastGuess;

    public CollectorHuntLogic(BotOwner botOwner) : base(botOwner)
    {
    }

    public override void Start()
    {
        _nextRepath = 0;
        BotOwner.PatrollingData?.Pause();
    }

    public override void Stop()
    {
        BotOwner.PatrollingData?.Unpause();
    }

    public override void Update(CustomLayer.ActionData data)
    {
        var target = Singleton<GameWorld>.Instance?.MainPlayer;
        if (target == null)
        {
            return;
        }

        var distance = Vector3.Distance(BotOwner.Position, target.Position);
        BotOwner.SetPose(1f);
        BotOwner.SetTargetMoveSpeed(1f);
        BotOwner.Steering.LookToMovingDirection();
        // Run while far away, slow down to a careful walk when close.
        BotOwner.Sprint(distance > 60f);

        if (Time.time < _nextRepath)
        {
            return;
        }

        // They know roughly where you are, and the guess tightens as they close in.
        var spread = Mathf.Clamp(distance * 0.25f, 4f, 30f);
        var guess = target.Position + new Vector3(Random.Range(-spread, spread), 0, Random.Range(-spread, spread));
        if (NavMesh.SamplePosition(guess, out var hit, 10f, NavMesh.AllAreas))
        {
            guess = hit.position;
        }

        _lastGuess = guess;
        BotOwner.GoToPoint(guess, true, -1f, false, false);
        _nextRepath = Time.time + Mathf.Lerp(4f, 12f, Mathf.InverseLerp(20f, 200f, distance));
    }

    public override void BuildDebugText(StringBuilder stringBuilder)
    {
        stringBuilder.AppendLine($"Akula collector heading to {_lastGuess}");
    }
}

public static class CollectorBrains
{
    public static void Register()
    {
        // Raiders use the "PMC" brain. Priority sits under the combat layers so
        // fighting always wins, and over patrol so they do not wander off.
        BrainManager.AddCustomLayer(typeof(CollectorLayer), new List<string> { "PMC" }, 60, new List<WildSpawnType> { WildSpawnType.pmcBot });
    }
}
