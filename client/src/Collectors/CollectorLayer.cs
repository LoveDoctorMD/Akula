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
/// 1.2.69 (lovedoctor): the Goons and three raiders at impossible difficulty (a
/// pair of raiders before), spawned by the server only in a raid where the debt
/// roll hit. The natural Goons are kept out of that raid. Out of combat they close in on the debtor;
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

        return CollectorBrains.Roles.Contains(bot.Profile.Info.Settings.Role)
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

/// <summary>
/// 1.2.69 (lovedoctor): the collectors move as one unit, after Black Division's regroup rule
/// (MoreBotsAPI's hunt layer): one leader, and the others keep a formation slot around him.
/// Rebuilt here because the game keeps the raiders and the Goons in separate groups, which
/// MoreBotsAPI's rule does not cover. After the second play test the leader no longer stops for
/// a small gap: he drops to a walk while the followers sprint back, and stops only for a member
/// who is far behind. The followers never stand and scan; they run with him the whole way.
/// </summary>
public static class CollectorSquad
{
    public enum Pace
    {
        Run,
        Walk,
        Hold
    }

    /// <summary>A member this far behind makes the leader drop to a walk.</summary>
    public const float SlowDistance = 25f;

    /// <summary>A member this far behind makes the leader stop outright.</summary>
    public const float HoldDistance = 45f;

    /// <summary>The leader runs again once everyone is this close.</summary>
    public const float RegroupedDistance = 12f;

    /// <summary>The leader never slows down longer than this for a member who cannot catch up.</summary>
    public const float MaxSlow = 8f;

    /// <summary>After giving up on a stuck member, the leader ignores stragglers this long.</summary>
    public const float IgnoreAfterGivingUp = 20f;

    /// <summary>Formation slots around the leader: (to his side, ahead of him) in metres.</summary>
    private static readonly Vector2[] Slots =
    {
        new(-3f, -3f), new(3f, -3f), new(-5f, -7f), new(5f, -7f), new(0f, -10f), new(0f, -5f)
    };

    private static readonly List<BotOwner> Members = new();
    private static float _refreshAt;
    private static object _world;
    private static float _slowSince = -1f;
    private static float _ignoreUntil;
    private static float _leaderReportedAt = -1f;
    private static Pace _leaderPace;
    private static bool _leaderSprinting;

    public static IReadOnlyList<BotOwner> Alive
    {
        get
        {
            Refresh();
            return Members;
        }
    }

    /// <summary>Knight leads; when he is down, Big Pipe, then Birdeye, then a raider.</summary>
    public static BotOwner Leader
    {
        get
        {
            BotOwner best = null;
            foreach (var bot in Alive)
            {
                if (best == null || Rank(bot) < Rank(best))
                {
                    best = bot;
                }
            }

            return best;
        }
    }

    private static int Rank(BotOwner bot) => bot.Profile.Info.Settings.Role switch
    {
        WildSpawnType.bossKnight => 0,
        WildSpawnType.followerBigPipe => 1,
        WildSpawnType.followerBirdEye => 2,
        _ => 3
    };

    /// <summary>
    /// For the leader: how fast may he go without losing the squad? Members already fighting are
    /// left out, so a fight on one side never slows the rest.
    /// </summary>
    public static Pace LeaderPace(BotOwner leader)
    {
        var farthest = 0f;
        foreach (var bot in Alive)
        {
            if (bot == leader || bot.Memory?.GoalEnemy != null)
            {
                continue;
            }

            farthest = Mathf.Max(farthest, Vector3.Distance(bot.Position, leader.Position));
        }

        if (_slowSince < 0f)
        {
            if (farthest > SlowDistance && Time.time >= _ignoreUntil)
            {
                _slowSince = Time.time;
            }
        }
        else if (farthest <= RegroupedDistance)
        {
            _slowSince = -1f;
        }
        else if (Time.time - _slowSince > MaxSlow)
        {
            _slowSince = -1f;
            _ignoreUntil = Time.time + IgnoreAfterGivingUp;
        }

        if (_slowSince < 0f)
        {
            return Pace.Run;
        }

        return farthest > HoldDistance ? Pace.Hold : Pace.Walk;
    }

    /// <summary>The leader tells the followers what he is doing, every frame he leads.</summary>
    public static void ReportLeader(Pace pace, bool sprinting)
    {
        _leaderReportedAt = Time.time;
        _leaderPace = pace;
        _leaderSprinting = sprinting;
    }

    private static bool LeaderReportFresh => _leaderReportedAt >= 0f && Time.time - _leaderReportedAt < 0.5f;

    /// <summary>True while the leader is standing still for the squad.</summary>
    public static bool LeaderHolding => LeaderReportFresh && _leaderPace == Pace.Hold;

    /// <summary>True while the leader is sprinting.</summary>
    public static bool LeaderSprinting => LeaderReportFresh && _leaderSprinting;

    /// <summary>
    /// A follower's place in the formation: beside and behind the leader, facing the debtor, so
    /// they move with him instead of all piling onto the same spot.
    /// </summary>
    public static Vector3 SlotFor(BotOwner follower, BotOwner leader, Vector3 target)
    {
        var index = 0;
        foreach (var bot in Alive)
        {
            if (bot == follower)
            {
                break;
            }

            if (bot != leader)
            {
                index++;
            }
        }

        var heading = target - leader.Position;
        heading.y = 0f;
        if (heading.sqrMagnitude < 0.01f)
        {
            heading = leader.LookDirection;
            heading.y = 0f;
        }

        heading = heading.sqrMagnitude < 0.01f ? Vector3.forward : heading.normalized;
        var side = Vector3.Cross(Vector3.up, heading);
        var slot = Slots[index % Slots.Length];
        return leader.Position + side * slot.x + heading * slot.y;
    }

    private static void Refresh()
    {
        var world = Singleton<GameWorld>.Instance;
        if (!ReferenceEquals(world, _world))
        {
            _world = world;
            _slowSince = -1f;
            _ignoreUntil = 0f;
            _leaderReportedAt = -1f;
            _refreshAt = 0f;
        }

        if (Time.time < _refreshAt)
        {
            return;
        }

        _refreshAt = Time.time + 1f;
        Members.Clear();
        var bots = Singleton<IBotGame>.Instance?.BotsController?.Bots?.BotOwners;
        if (bots == null)
        {
            return;
        }

        foreach (var bot in bots)
        {
            if (bot != null && !bot.IsDead && bot.HealthController != null && bot.HealthController.IsAlive && CollectorLayer.IsCollector(bot))
            {
                Members.Add(bot);
            }
        }
    }
}

public sealed class CollectorHuntLogic : CustomLogic
{
    private float _nextRepath;
    private Vector3 _lastGuess;
    private string _doing = "";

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

        BotOwner.SetPose(1f);
        BotOwner.SetTargetMoveSpeed(1f);
        BotOwner.Steering.LookToMovingDirection();

        var leader = CollectorSquad.Leader;
        if (leader != null && leader != BotOwner)
        {
            FollowLeader(leader, target.Position);
            return;
        }

        var pace = leader == BotOwner ? CollectorSquad.LeaderPace(BotOwner) : CollectorSquad.Pace.Run;
        if (pace == CollectorSquad.Pace.Hold)
        {
            // Someone is far behind: stop until he is back, as Black Division's leader does.
            CollectorSquad.ReportLeader(pace, false);
            BotOwner.Sprint(false);
            BotOwner.StopMove();
            _nextRepath = 0;
            _doing = "holding for the squad";
            return;
        }

        var distance = Vector3.Distance(BotOwner.Position, target.Position);
        // They know where you are: run the whole way and slow to a careful walk only at the end.
        // A small gap in the squad only drops the leader to a walk so the others can catch up.
        var sprinting = pace == CollectorSquad.Pace.Run && distance > 30f;
        CollectorSquad.ReportLeader(pace, sprinting);
        BotOwner.Sprint(sprinting);

        if (Time.time < _nextRepath && Vector3.Distance(BotOwner.Position, _lastGuess) > 3f)
        {
            return;
        }

        // Straight at the debtor, with only a little error, refreshed often so they track you.
        var spread = Mathf.Clamp(distance * 0.1f, 3f, 12f);
        var guess = target.Position + new Vector3(Random.Range(-spread, spread), 0, Random.Range(-spread, spread));
        if (NavMesh.SamplePosition(guess, out var hit, 10f, NavMesh.AllAreas))
        {
            guess = hit.position;
        }

        _lastGuess = guess;
        _doing = pace == CollectorSquad.Pace.Walk ? "leading the squad, slowed for a straggler" : "leading the squad";
        BotOwner.GoToPoint(guess, true, -1f, false, false);
        _nextRepath = Time.time + Mathf.Lerp(2f, 5f, Mathf.InverseLerp(20f, 200f, distance));
    }

    /// <summary>
    /// Keep a formation slot by the leader and move whenever he moves: no standing around, no
    /// searching. They sprint whenever he does, and whenever they have fallen behind.
    /// </summary>
    private void FollowLeader(BotOwner leader, Vector3 target)
    {
        var gap = Vector3.Distance(BotOwner.Position, leader.Position);
        if (CollectorSquad.LeaderHolding && gap < 6f)
        {
            BotOwner.Sprint(false);
            BotOwner.StopMove();
            _nextRepath = 0;
            _doing = "holding with the leader";
            return;
        }

        BotOwner.Sprint(CollectorSquad.LeaderSprinting || gap > 8f);

        if (Time.time < _nextRepath)
        {
            return;
        }

        var point = CollectorSquad.SlotFor(BotOwner, leader, target);
        if (NavMesh.SamplePosition(point, out var hit, 5f, NavMesh.AllAreas))
        {
            point = hit.position;
        }
        else
        {
            point = leader.Position;
        }

        _lastGuess = point;
        _doing = gap > CollectorSquad.SlowDistance ? "sprinting back to the leader" : "moving with the leader";
        BotOwner.GoToPoint(point, true, -1f, false, false);
        _nextRepath = Time.time + 0.75f;
    }

    public override void BuildDebugText(StringBuilder stringBuilder)
    {
        stringBuilder.AppendLine($"Akula collector {_doing}, heading to {_lastGuess}");
    }
}

public static class CollectorBrains
{
    /// <summary>1.2.69 (lovedoctor): the collector squad: the Goons and the raiders.</summary>
    public static readonly List<WildSpawnType> Roles = new()
    {
        WildSpawnType.pmcBot, WildSpawnType.bossKnight, WildSpawnType.followerBigPipe, WildSpawnType.followerBirdEye
    };

    public static void Register()
    {
        // Raiders use the "PMC" brain; 1.2.69: the Goons have their own (Knight, BigPipe, BirdEye).
        // Priority sits under the combat layers so fighting always wins, and over patrol so they
        // do not wander off.
        BrainManager.AddCustomLayer(typeof(CollectorLayer), new List<string> { "PMC", "Knight", "BigPipe", "BirdEye" }, 60, Roles);
    }
}
