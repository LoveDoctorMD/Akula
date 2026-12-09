using System;
using System.Linq;
using System.Reflection;
using Akula.Client.Atm;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using EFT.UI;
using HarmonyLib;
using SPT.Reflection.Patching;

namespace Akula.Client;

/// <summary>
/// Raid start: wire up the map's ATMs and fetch this raid's ledger (which
/// cards on you are known, whether the boys are out).
/// </summary>
public sealed class RaidStartedPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(GameWorld), nameof(GameWorld.OnGameStarted));

    [PatchPostfix]
    public static void Postfix(GameWorld __instance)
    {
        try
        {
            var player = __instance.MainPlayer;
            if (player == null)
            {
                return;
            }

            AtmSounds.Reset();
            AtmScreen.Reset();
            AkulaPlugin.Instance.StartCoroutine(AtmFinder.Scan());
            AkulaPlugin.Instance.StartCoroutine(AtmScreen.PrimeMapScreens());
            _ = AtmPower.Begin(__instance.LocationId);
            AkulaPlugin.Instance.StartCoroutine(Diagnostics.AtmDiagnostics.DumpOnRaidStart(__instance));
            if (AkulaPlugin.DebugOn)
            {
                AkulaPlugin.Instance.StartCoroutine(Diagnostics.CardWatch.Run(__instance));
            }
            var cards = player.Inventory.GetPlayerItems(EPlayerItems.Equipment)
                .Where(i => AkulaState.IsPersonal(i) || AkulaState.IsLooted(i))
                .ToList();
            _ = AkulaState.Refresh(true, cards);
        }
        catch (Exception ex)
        {
            AkulaPlugin.Log.LogWarning($"Akula raid setup: {ex.Message}");
        }
    }
}

/// <summary>Back in the menu: the server has settled the raid, so read the ledger again.</summary>
public sealed class MenuShownPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.FirstMethod(typeof(MenuScreen), m =>
            m.Name == nameof(MenuScreen.Show)
            && m.GetParameters().Length > 0
            && m.GetParameters()[0].ParameterType == typeof(Profile));

    [PatchPostfix]
    public static void Postfix(Profile profile)
    {
        try
        {
            var cards = profile?.Inventory?.GetPlayerItems(EPlayerItems.Equipment | EPlayerItems.Stash)
                .Where(i => AkulaState.IsPersonal(i) || AkulaState.IsLooted(i))
                .ToList();
            _ = AkulaState.Refresh(false, cards);
        }
        catch (Exception ex)
        {
            AkulaPlugin.Debug($"menu refresh: {ex.Message}");
        }
    }
}
