using System;
using System.Reflection;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using SPT.Reflection.Patching;
using SPT.Reflection.Utils;

namespace Akula.Client;

/// <summary>
/// 1.2.25 (lovedoctor): cards a bot carries are found in raid from the moment it spawns.
/// The server spawns them FIR, but Fika's bot creation runs
/// <c>profile.SetSpawnedInSession(pmcFoundInRaid)</c> on every PMC, and with Fika's server
/// config at <c>"pmcFoundInRaid": false</c> that wiped the flag from everything the bot carried,
/// Akula's cards and dogtags included. After any bot profile is set non-FIR, Akula's cards on
/// it get their flag back; the rest of the bot's gear keeps whatever Fika or SPT decided.
/// The player's own PMC and scav are never touched, so a death still costs FIR.
/// </summary>
public sealed class BotCardFirPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(Profile), nameof(Profile.SetSpawnedInSession), new[] { typeof(bool) });

    [PatchPostfix]
    public static void Postfix(Profile __instance, bool value)
    {
        if (value || __instance?.Inventory == null)
        {
            return;
        }

        try
        {
            var session = PatchConstants.BackEndSession;
            if (session != null && (__instance.Id == session.Profile?.Id || __instance.Id == session.ProfileOfPet?.Id))
            {
                return;
            }

            // 1.3.1: Fika runs the same reset on the other human players in the raid; they are not bots.
            if (FikaHumanSpawnPatch.SpawningHuman)
            {
                return;
            }

            var restored = 0;
            foreach (var item in __instance.Inventory.GetPlayerItems(EPlayerItems.All))
            {
                if (AkulaState.IsLooted(item) && !item.SpawnedInSession)
                {
                    item.SpawnedInSession = true;
                    restored++;
                }
            }

            if (restored > 0)
            {
                AkulaPlugin.Debug($"{restored} card(s) on {__instance.Nickname} kept found in raid");
            }
        }
        catch (Exception ex)
        {
            AkulaPlugin.Debug($"bot card FIR: {ex.Message}");
        }
    }
}

/// <summary>
/// 1.3.1 (lovedoctor, Fika review): Fika's CoopHandler.SpawnObservedPlayer calls
/// <c>profile.SetSpawnedInSession(...)</c> for every other player it builds, humans included (its
/// spawn object says which). BotCardFirPatch took a teammate for a bot and made his looted cards
/// found in raid on this game's copy of him, so looting his body gave FIR cards he never had.
/// This marks the call as a human's while that synchronous part of the method runs.
/// </summary>
public sealed class FikaHumanSpawnPatch : ModulePatch
{
    private static readonly Type CoopHandler = AccessTools.TypeByName("Fika.Core.Main.Components.CoopHandler");

    [ThreadStatic] private static bool _human;

    public static bool SpawningHuman => _human;

    public static bool Available => CoopHandler != null && AccessTools.Method(CoopHandler, "SpawnObservedPlayer") != null;

    protected override MethodBase GetTargetMethod() => AccessTools.Method(CoopHandler, "SpawnObservedPlayer");

    [PatchPrefix]
    public static void Prefix(object __0)
    {
        try
        {
            _human = __0 != null && !Traverse.Create(__0).Field("IsAI").GetValue<bool>();
        }
        catch
        {
            _human = false;
        }
    }

    // The reset runs before the method's first await, so it is over once the method returns its task.
    [PatchFinalizer]
    public static void Finalizer() => _human = false;
}
