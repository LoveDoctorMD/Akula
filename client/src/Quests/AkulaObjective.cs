using System;
using System.Collections.Generic;
using System.Reflection;
using EFT.Quests;
using HarmonyLib;
using SPT.Reflection.Patching;

namespace EFT.Quests
{
    /// <summary>
    /// Quest condition "AkulaObjective": swipes, washing, loans and the like.
    /// The server keeps the count; this condition shows it in the task screen
    /// with the vanilla progress bar. The class name is what the game's
    /// serializer matches against the quest's conditionType.
    /// </summary>
    public sealed class ConditionAkulaObjective : Condition
    {
        public string akulaType { get; set; }

        public float akulaParam { get; set; }

        /// <summary>1.2.35: the vanilla quest type whose icon this objective wears (PickUp, Merchant...).</summary>
        public string akulaIcon { get; set; }
    }
}

namespace Akula.Client.Quests
{
    public sealed class AkulaObjectiveChecker : ConditionProgressChecker
    {
        private static readonly List<WeakReference<AkulaObjectiveChecker>> Live = new List<WeakReference<AkulaObjectiveChecker>>();

        public AkulaObjectiveChecker(ConditionAkulaObjective condition) : base(condition)
        {
            SetCurrentValueGetter(_ => AkulaConnections.Value(condition));

            lock (Live)
            {
                Live.RemoveAll(w => !w.TryGetTarget(out _));
                Live.Add(new WeakReference<AkulaObjectiveChecker>(this));
            }
        }

        /// <summary>
        /// Re-test every live objective after the ledger changes, so tasks flip to "complete" on their own.
        /// The checker alone only moves the progress bar: the quest itself changes status when its
        /// conditions manager raises OnConditionValueChanged, which is what every vanilla connector does.
        /// </summary>
        public static void RetestAll()
        {
            List<AkulaObjectiveChecker> checkers = new List<AkulaObjectiveChecker>();
            lock (Live)
            {
                foreach (var weak in Live)
                {
                    if (weak.TryGetTarget(out var checker) && checker.HasGetter())
                    {
                        checkers.Add(checker);
                    }
                }
            }

            foreach (var checker in checkers)
            {
                try
                {
                    checker.Test();
                }
                catch (Exception ex)
                {
                    AkulaPlugin.Debug($"objective retest: {ex.Message}");
                }
            }

            AkulaConnections.NotifyAll();
        }
    }

    /// <summary>
    /// The vanilla ConditionsConnectorsManager has a connector per condition type and logs
    /// "has not been found in dictionary" for ours. This is our connector: it remembers which
    /// quest (and which status list) each Akula condition belongs to, and raises the manager's
    /// OnConditionValueChanged so the quest re-checks its status, like a visited place does.
    /// </summary>
    public static class AkulaConnections
    {
        private sealed class Link
        {
            public object Manager;
            public object Conditional;
            public EQuestStatus Status;
            public Condition Condition;
            public ConditionProgressChecker Checker;
        }

        private static readonly List<Link> Links = new List<Link>();

        public static void Connect(object manager, object conditional, EQuestStatus status, ConditionAkulaObjective condition)
        {
            ConditionProgressChecker checker = null;
            if (conditional is IConditional owner && owner.ProgressCheckers != null)
            {
                owner.ProgressCheckers.TryGetValue(condition, out checker);
            }

            var link = new Link { Manager = manager, Conditional = conditional, Status = status, Condition = condition, Checker = checker };
            lock (Links)
            {
                Links.RemoveAll(l => ReferenceEquals(l.Conditional, conditional) && ReferenceEquals(l.Condition, condition));
                Links.Add(link);
            }

            if (checker != null)
            {
                EnsureGetter(checker, condition);
                checker.OnDisconnect += Disconnected;
            }

            AkulaPlugin.Debug($"objective connected: {condition.id} ({condition.akulaType}) status={status} checker={checker?.GetType().Name ?? "none"}");

            // A task already met when the quest list loads (e.g. back from the raid it was done in).
            AkulaPlugin.OnMainThread(NotifyAll);
        }

        /// <summary>1.2.62: drop every link to a quest object that is being thrown away (ProofReset).</summary>
        public static void Forget(object conditional)
        {
            lock (Links)
            {
                Links.RemoveAll(l => ReferenceEquals(l.Conditional, conditional));
            }
        }

        private static void Disconnected(ConditionProgressChecker checker)
        {
            checker.OnDisconnect -= Disconnected;
            lock (Links)
            {
                Links.RemoveAll(l => ReferenceEquals(l.Checker, checker));
            }
        }

        public static void NotifyAll()
        {
            List<Link> links;
            lock (Links)
            {
                links = new List<Link>(Links);
            }

            foreach (var link in links)
            {
                var quest = link.Conditional as Quest;
                var before = quest != null ? quest.QuestStatus.ToString() : "?";
                var raised = "no delegate";
                try
                {
                    var field = AccessTools.Field(link.Manager.GetType(), "OnConditionValueChanged");
                    if (field?.GetValue(link.Manager) is Delegate changed)
                    {
                        changed.DynamicInvoke(link.Conditional, link.Status, link.Condition, true);
                        raised = "raised";
                    }
                }
                catch (Exception ex)
                {
                    raised = "failed: " + (ex.InnerException ?? ex).Message;
                }

                try
                {
                    // The game's own check did not move the quest: when every condition Akula owns for
                    // "ready to hand in" is met, set the status ourselves. The server checks the same
                    // objectives again when the task is handed in (CompleteQuestPatch).
                    var forced = false;
                    if (quest != null && link.Status == EQuestStatus.AvailableForFinish
                                      && quest.QuestStatus == EQuestStatus.Started && AllDone(quest))
                    {
                        quest.SetStatus(EQuestStatus.AvailableForFinish, true, false);
                        forced = true;
                    }

                    var checker = link.Checker;
                    AkulaPlugin.Debug($"objective {link.Condition?.id} ({(link.Condition as ConditionAkulaObjective)?.akulaType}): " +
                                      $"checker={checker?.GetType().Name ?? "none"} getter={checker?.HasGetter()} value={(checker != null && checker.HasGetter() ? checker.CurrentValue : -1)}/{link.Condition?.value} " +
                                      $"event={raised} quest {before} -> {(quest != null ? quest.QuestStatus.ToString() : "?")}{(forced ? " (set by Akula)" : "")}");
                }
                catch (Exception ex)
                {
                    AkulaPlugin.Debug($"objective notify {link.Condition?.id}: {(ex.InnerException ?? ex).Message}");
                }
            }
        }

        /// <summary>
        /// 1.2.37 (lovedoctor: two popups when a raid finished a task): true when meeting this objective
        /// leaves nothing else to do in its task, so the game's own "task complete" popup says it.
        /// </summary>
        public static bool FinishesTask(string condId, ICollection<string> done)
        {
            Quest quest = null;
            lock (Links)
            {
                foreach (var link in Links)
                {
                    if (link.Condition?.id.ToString() == condId && link.Conditional is Quest q)
                    {
                        quest = q;
                        break;
                    }
                }
            }

            if (quest == null || !quest.Template.Conditions.TryGetValue(EQuestStatus.AvailableForFinish, out var conditions))
            {
                return false;
            }

            // 1.2.59 (lovedoctor, final test: no popup for High Roller or Crossing): when the raid's end
            // already made the task ready to hand in, the game sees no change and says nothing, so
            // Akula's own popup has to.
            if (quest.QuestStatus == EQuestStatus.AvailableForFinish)
            {
                return false;
            }

            foreach (Condition condition in conditions)
            {
                if (condition.IsNecessary && (!(condition is ConditionAkulaObjective) || !done.Contains(condition.id.ToString())))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>Every necessary "ready to hand in" condition of the quest is an Akula objective that is met.</summary>
        private static bool AllDone(Quest quest)
        {
            if (!quest.Template.Conditions.TryGetValue(EQuestStatus.AvailableForFinish, out var conditions))
            {
                return false;
            }

            var any = false;
            foreach (Condition condition in conditions)
            {
                if (!condition.IsNecessary)
                {
                    continue;
                }

                if (!(condition is ConditionAkulaObjective))
                {
                    return false; // a vanilla condition: leave the quest to the game
                }

                if (!quest.ProgressCheckers.TryGetValue(condition, out var checker) || checker == null)
                {
                    return false;
                }

                EnsureGetter(checker, (ConditionAkulaObjective)condition);
                if (!checker.Test())
                {
                    return false;
                }

                any = true;
            }

            return any;
        }

        internal static double Value(ConditionAkulaObjective condition)
        {
            var objectives = AkulaState.Current.Objectives;
            return objectives != null && objectives.TryGetValue(condition.id.ToString(), out var value)
                ? Math.Min(value, condition.value)
                : 0d;
        }

        /// <summary>Like the vanilla connectors: the checker in the quest reads its value from us.</summary>
        internal static void EnsureGetter(ConditionProgressChecker checker, ConditionAkulaObjective condition)
        {
            if (checker != null && !checker.HasGetter())
            {
                checker.SetCurrentValueGetter(_ => Value(condition));
            }
        }
    }

    /// <summary>Hook Akula conditions into the quest's conditions manager (see AkulaConnections).</summary>
    public sealed class ConditionConnectorPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(ConditionsConnectorsManager<Quest>), "InvokeConditionsConnector");

        [PatchPrefix]
        public static bool Prefix(object __instance, object[] __args)
        {
            if (__args.Length >= 3 && __args[2] is ConditionAkulaObjective objective)
            {
                AkulaConnections.Connect(__instance, __args[0], (EQuestStatus)__args[1], objective);
                return false;
            }

            return true;
        }
    }

    /// <summary>Teach the game's quest serializer the new condition type.</summary>
    public sealed class ConditionTypePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => typeof(ConditionSerializer).GetConstructor(Type.EmptyTypes);

        [PatchPostfix]
        public static void Postfix(ConditionSerializer __instance)
        {
            if (!__instance._types.Contains(typeof(ConditionAkulaObjective)))
            {
                __instance._types.Add(typeof(ConditionAkulaObjective));
            }
        }
    }

    public sealed class ConditionCheckerPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(ConditionProgressCheckersFactory), nameof(ConditionProgressCheckersFactory.Create));

        [PatchPrefix]
        public static bool Prefix(Condition condition, ref ConditionProgressChecker __result)
        {
            if (condition is ConditionAkulaObjective objective)
            {
                __result = new AkulaObjectiveChecker(objective);
                return false;
            }

            return true;
        }
    }
}
