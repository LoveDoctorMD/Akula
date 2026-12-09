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
