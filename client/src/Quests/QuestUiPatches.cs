using System;
using System.Linq;
using System.Reflection;
using Akula.Shared;
using EFT.Quests;
using HarmonyLib;
using SPT.Reflection.Patching;

namespace Akula.Client.Quests;

/// <summary>
/// 1.2.31 (lovedoctor: "DailyQuestName/Merchant"): the game names a repeatable after its quest type
/// ("DailyQuestName/Completion" = "Find and transfer"), never after the quest. Akula's
/// Operational tasks use their own name, which says what the task asks for.
/// </summary>
public sealed class BoardNamePatch : ModulePatch
{
    private static FieldInfo _questName;
    private static MethodInfo _traderId;

    protected override MethodBase GetTargetMethod()
    {
        var type = AccessTools.TypeByName("RepeatableQuestTemplate");
        var baseType = AccessTools.TypeByName("QuestTemplate");
        _questName = AccessTools.Field(baseType, "_questName");
        _traderId = AccessTools.PropertyGetter(baseType, "TraderId");
        return AccessTools.PropertyGetter(type, "NameLocaleKey");
    }

    [PatchPostfix]
    public static void Postfix(object __instance, ref string __result)
    {
        try
        {
            if (_traderId?.Invoke(__instance, null)?.ToString() != AkulaIds.Trader)
            {
                return;
            }

            if (_questName?.GetValue(__instance) is string name && name.Length > 0)
            {
                __result = name;
            }
        }
        catch (Exception ex)
        {
            AkulaPlugin.Debug($"task name: {ex.Message}");
        }
    }
}

/// <summary>
/// 1.2.31 (lovedoctor: no progress bar on laundering): the task screen only draws a bar for the
/// game's counting conditions. Akula objectives that count past one (roubles washed or swiped,
/// raids, repairs) get the same bar and "done/needed" counter.
/// </summary>
public sealed class ObjectiveCounterPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(AccessTools.TypeByName("ConditionalHelper"), "ConditionIsCounter");

    [PatchPostfix]
    public static void Postfix(Condition condition, ref bool __result)
    {
        if (!__result && condition is ConditionAkulaObjective objective && objective.value > 1)
        {
            __result = true;
        }
    }
}

/// <summary>
/// 1.2.35 (lovedoctor: symbols instead of step numbers): the task screen takes each objective's
/// icon from a table of the game's own condition types and has none for Akula's. Each Akula
/// objective names the vanilla quest type whose icon fits it (sell for laundering, survival for
/// extracting, the loyalty crown for loans...), and wears that icon.
/// </summary>
public sealed class ObjectiveIconPatch : ModulePatch
{
    private static FieldInfo _sprites;

    protected override MethodBase GetTargetMethod()
    {
        var type = AccessTools.TypeByName("EFT.UI.StaticIcons");
        _sprites = AccessTools.Field(type, "QuestTypeSprites");
        return AccessTools.Method(type, "GetQuestIcon");
    }

    [PatchPostfix]
    public static void Postfix(object __instance, Condition condition, ref UnityEngine.Sprite __result)
    {
        try
        {
            if (!(condition is ConditionAkulaObjective objective))
            {
                return;
            }

            var name = string.IsNullOrEmpty(objective.akulaIcon) ? "Completion" : objective.akulaIcon;
            if (!Enum.TryParse<QuestTemplate.EQuestType>(name, out var type)
                || !(_sprites?.GetValue(__instance) is System.Collections.IDictionary sprites)
                || !sprites.Contains(type))
            {
                return;
            }

            __result = sprites[type] as UnityEngine.Sprite ?? __result;
        }
        catch (Exception ex)
        {
            AkulaPlugin.Debug($"objective icon: {ex.Message}");
        }
    }
}

/// <summary>
/// 1.2.31 (lovedoctor: "survive and extract only completes on return to main menu"): the server
/// settles the raid before the after-raid screens, so ask for the objectives as soon as the
/// first of them shows instead of waiting for the main menu.
/// </summary>
public sealed class RaidResultPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.GetDeclaredMethods(AccessTools.TypeByName("SessionResultExitStatus"))
            .Where(m => m.Name == "Show")
            .OrderByDescending(m => m.GetParameters().Length)
            .First();

    [PatchPostfix]
    public static void Postfix()
    {
        try
        {
            _ = AkulaState.Refresh(false);
        }
        catch (Exception ex)
        {
            AkulaPlugin.Debug($"raid result refresh: {ex.Message}");
        }
    }
}
