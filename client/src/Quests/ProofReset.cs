using System;
using System.Linq;
using System.Reflection;
using EFT;
using EFT.Quests;
using HarmonyLib;
using SPT.Reflection.Patching;

namespace Akula.Client.Quests;

/// <summary>
/// 1.2.61 (lovedoctor: finish Proof of Loyalty, buy the card back, lose it again: does the chain need a
/// re-login every time?): the server clears the old run and opens the chain again, but the game keeps
/// the quests it already knows as done; a status the server sends for a known quest is ignored
/// (QuestBook.SetQuestStatusData only adds unknown ones). So a running-chain quest the server has no
/// entry for, which the game still shows as taken or done, is rebuilt from its template (1.2.62).
/// The game then unlocks the chain one quest at a time, as on a first run.
/// </summary>
public static class ProofReset
{
    private static WeakReference<QuestController> _controller;

    private static readonly MethodInfo LoadMethod = AccessTools.Method(typeof(QuestBook), "Load");

    public static void Remember(QuestController controller)
    {
        if (controller != null)
        {
            _controller = new WeakReference<QuestController>(controller);
        }
    }

    public static void Apply()
    {
        try
        {
            var chain = AkulaState.Current.ProofChain;
            if (chain == null || chain.Count == 0 || _controller == null || !_controller.TryGetTarget(out var controller) || controller?.Quests == null)
            {
                return;
            }

            // 1.2.62 (lovedoctor: after the 1.2.61 reset the chain froze; each hand-in went through only
            // after a trip to the main menu): setting the status left the quest object's own state from
            // the earlier run. Now the stale quest is taken out of the book with its saved data and its
            // condition counters, and the book loads it again from its template: a new quest object,
            // exactly as on a first run (QuestBook.method_9 builds one for any template it lacks).
            var book = controller.Quests;
            var rebuilt = 0;
            foreach (var kv in chain.ToList())
            {
                if (kv.Value != 0)
                {
                    continue; // the server has this quest: the game's copy is current
                }

                var quest = book.GetConditional(kv.Key);
                if (quest == null || quest.QuestStatus == EQuestStatus.Locked || quest.QuestStatus == EQuestStatus.AvailableForStart)
                {
                    continue;
                }

                var before = quest.QuestStatus;
                AkulaConnections.Forget(quest);
                ((System.Collections.Generic.ICollection<Quest>)book).Remove(quest);
                (quest as IDisposable)?.Dispose();
                book.list_1?.RemoveAll(d => d != null && d.Id == kv.Key);
                foreach (var key in book.ConditionCounters.Where(c => c.Value?.SourceId == kv.Key).Select(c => c.Key).ToList())
                {
                    book.ConditionCounters.Remove(key);
                }

                rebuilt++;
                AkulaPlugin.Debug($"proof of loyalty: {kv.Key} was {before} from an earlier run; taken out to be built fresh");
            }

            if (rebuilt > 0)
            {
                LoadMethod?.Invoke(book, null);
                foreach (var id in chain.Keys)
                {
                    AkulaPlugin.Debug($"proof of loyalty: {id} now {book.GetConditional(id)?.QuestStatus.ToString() ?? "missing"}");
                }
            }
        }
        catch (Exception ex)
        {
            AkulaPlugin.Debug($"proof of loyalty reset: {ex.Message}");
        }
    }
}

/// <summary>Keeps the game's quest controller, and checks the chain again when an answer brings quests.</summary>
public sealed class ProofResetPatch : ModulePatch
{
    private static readonly Type HandlerType = AccessTools.TypeByName("EFT.ProfileUpdatesHandler");

    private static readonly FieldInfo ControllerField = HandlerType == null ? null : AccessTools.Field(HandlerType, "_questController");

    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(HandlerType, "EFT.IProfileUpdatesHandler.UpdateProfile");

    [PatchPostfix]
    public static void Postfix(object __instance, ProfileChanges __0)
    {
        try
        {
            ProofReset.Remember(ControllerField?.GetValue(__instance) as QuestController);

            // A discard that opens the chain sends its quests with the answer (1.2.36): ask the
            // ledger for the chain's state, which then resets what the game remembers.
            if (__0?.Quests != null && __0.Quests.Length > 0 && !AkulaState.InRaid)
            {
                _ = AkulaState.Refresh(false);
            }
        }
        catch (Exception ex)
        {
            AkulaPlugin.Debug($"proof of loyalty reset hook: {ex.Message}");
        }
    }
}
