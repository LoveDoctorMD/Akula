using System;
using System.Linq;
using System.Reflection;
using Akula.Shared;
using EFT;
using EFT.Trading;
using EFT.UI;
using HarmonyLib;
using SPT.Reflection.Patching;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Akula.Client.Ui;

/// <summary>
/// Akula's "Services" tab on the trader screen (the one Ragman uses for clothing). The tab
/// shows an account panel with Launder, Borrow and Repay. Each button opens the same amount
/// slider and confirmation window as the right-click menu on the account card.
/// </summary>
public sealed class ServicesAvailablePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(ServicesScreen), nameof(ServicesScreen.CheckAvailableServices));

    [PatchPrefix]
    public static bool Prefix(Trader trader, ref bool __result)
    {
        if (trader != null && trader.Id == AkulaIds.Trader)
        {
            __result = true;
            return false;
        }

        return true;
    }
}

public sealed class ServicesShowPatch : ModulePatch
{
    private static FieldInfo _current;

    protected override MethodBase GetTargetMethod()
    {
        _current = AccessTools.Field(typeof(ServicesScreen), "_currentServiceView");
        return AccessTools.Method(typeof(ServicesScreen), nameof(ServicesScreen.Show));
    }

    [PatchPrefix]
    public static bool Prefix(ServicesScreen __instance, Trader trader)
    {
        if (trader == null || trader.Id != AkulaIds.Trader)
        {
            AkulaServicesPanel.Hide();
            return true;
        }

        try
        {
            // Another trader's service view (Ragman's clothing) may still be open from before.
            if (_current?.GetValue(__instance) is ServiceView open && open != null)
            {
                open.Close();
            }

            _current?.SetValue(__instance, null);
            __instance.ShowGameObject();
            AkulaServicesPanel.Show(__instance);
        }
        catch (Exception ex)
        {
            AkulaPlugin.Log.LogWarning($"Akula services tab: {ex}");
        }

        return false;
    }
}

/// <summary>The game closes the current service view without a null check; Akula has none.</summary>
public sealed class ServicesClosePatch : ModulePatch
{
    private static FieldInfo _current;

    protected override MethodBase GetTargetMethod()
    {
        _current = AccessTools.Field(typeof(ServicesScreen), "_currentServiceView");
        return AccessTools.Method(typeof(ServicesScreen), nameof(ServicesScreen.Close));
    }

    [PatchPrefix]
    public static bool Prefix(ServicesScreen __instance)
    {
        AkulaServicesPanel.Hide();
        if (_current?.GetValue(__instance) is ServiceView view && view != null)
        {
            return true;
        }

        __instance.HideGameObject();
        return false;
    }
}

