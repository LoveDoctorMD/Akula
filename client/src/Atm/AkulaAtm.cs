using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Comfort.Common;
using EFT;
using EFT.Communications;
using EFT.Interactive;
using EFT.InventoryLogic;
using EFT.UI;
using HarmonyLib;
using SPT.Reflection.Patching;
using UnityEngine;

namespace Akula.Client.Atm;

/// <summary>The interaction surface on an existing ATM, and its state for this raid.</summary>
public sealed class AkulaAtm : InteractableObject
{
    /// <summary>The machine's root object (the scene prop).</summary>
    public Transform Machine;

    /// <summary>Other copies of the same machine at the same spot.</summary>
    public readonly List<Transform> Twins = new List<Transform>();

    /// <summary>Lit by the map itself (Interchange power): works without a repair.</summary>
    public bool Lit;

    /// <summary>Repaired this raid with a Toolset and a D Size battery.</summary>
    public bool Repaired;

    /// <summary>One of the machines that started the raid working (AtmPower), not a player's repair.</summary>
    public bool StartedWorking;

    public Vector3 Center;

    public bool Working => Lit || Repaired || ScreenOn();

    private string _lastSeen;

    /// <summary>The map shows a glowing screen on this machine (or its twin) right now.</summary>
    private bool ScreenOn()
    {
        var on = AtmScreen.HasLiveScreen(Machine, out var seen);
        foreach (var twin in Twins)
        {
            if (on)
            {
                break;
            }

            on = AtmScreen.HasLiveScreen(twin, out var twinSeen);
            seen += twinSeen;
        }

        var line = $"ATM '{Machine?.name}' screen {(on ? "on" : "off")}: {(seen.Length > 0 ? seen : "no screen")}";
        if (line != _lastSeen)
        {
            _lastSeen = line;
            AkulaPlugin.Debug(line);
        }

        return on;
    }
}

/// <summary>
/// The F-menu at an ATM: one "Swipe" entry per looted card on the player, in
/// the same list style as doors and containers.
/// </summary>
public sealed class AtmActionsPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.FirstMethod(typeof(InteractionContextHelper),
            m => m.Name == nameof(InteractionContextHelper.GetAvailableActions)
                 && m.GetParameters().Length == 2
                 && m.GetParameters()[0].ParameterType == typeof(GamePlayerOwner)
                 && m.GetParameters()[1].ParameterType == typeof(IInteractive));

    [PatchPrefix]
    public static bool Prefix(GamePlayerOwner owner, IInteractive interactive, ref AvailableInteractionState __result)
    {
        if (!(interactive is AkulaAtm atm))
        {
            return true;
        }

        try
        {
            __result = new AvailableInteractionState { Actions = AtmSwipe.BuildActions(owner, atm) };
        }
        catch (Exception ex)
        {
            AkulaPlugin.Log.LogWarning($"ATM menu: {ex.Message}");
            __result = new AvailableInteractionState { Actions = new List<InteractionAction>() };
        }

        return false;
    }
}

public static class AtmSwipe
{
    /// <summary>A swipe or a repair is running. Shared so the two never overlap.</summary>
    internal static bool _busy;

    public static List<InteractionAction> BuildActions(GamePlayerOwner owner, AkulaAtm atm)
    {
        var player = owner.Player;
        var carried = player.Inventory.GetPlayerItems(EPlayerItems.Equipment).ToList();
        var cards = carried.Where(AkulaState.IsLooted).ToList();

        var actions = new List<InteractionAction>();
        if (!AkulaState.IsAtmMap(Singleton<GameWorld>.Instance?.LocationId))
        {
            actions.Add(new InteractionAction
            {
                Name = "akula_atm_no_cards".Localized(),
                Action = () => Decline(atm, "akula_atm_offline")
            });
            return actions;
        }

        if (!atm.Working)
        {
            actions.Add(new InteractionAction
            {
                Name = "akula_atm_repair".Localized(),
                Action = () => AtmRepair.Begin(owner, atm)
            });
            return actions;
        }

        if (cards.Count == 0)
        {
            actions.Add(new InteractionAction
            {
                Name = "akula_atm_no_cards".Localized(),
                Action = () => Decline(atm, "akula_atm_nothing")
            });
            return actions;
        }

        // Group identical templates so a pocket full of Tier 1 cards reads cleanly.
        foreach (var card in cards.OrderByDescending(c => c.TemplateId.ToString()))
        {
            var captured = card;
            actions.Add(new InteractionAction
            {
                Name = string.Format("akula_atm_swipe".Localized(), card.ShortName.Localized()),
                Action = () => Begin(owner, atm, captured, carried)
            });
        }

        return actions;
    }

    /// <summary>
    /// The swipe: the Labs keycard animation and the reader's swipe sound, then the
    /// player holds still while the machine reads the card. The bank answers with the
    /// reader's granted or denied beep, played once at the ATM. Without a personal
    /// card the machine still reads the card and then declines it.
    /// </summary>
    private static void Begin(GamePlayerOwner owner, AkulaAtm atm, Item card, List<Item> carried)
    {
        if (_busy)
        {
            return;
        }

        var player = owner.Player;
        if (!(player.CurrentState is IdlePlayerState))
        {
            Warn("akula_atm_moving");
            return;
        }

        var personal = carried.Where(AkulaState.IsPersonal).Select(i => i.Id).ToList();
        _busy = true;
        owner.ClearInteractionState();

        try
        {
            player.SetInteractInHands(EInteraction.DoorCardOpen);
        }
        catch (Exception ex)
        {
            AkulaPlugin.Debug($"ATM swipe animation failed: {ex.Message}");
        }

        AkulaPlugin.Instance.StartCoroutine(Read(atm, card, personal));
    }

    /// <summary>The card passes the reader this far into the keycard animation.</summary>
    private const float SwipeAt = 0.5f;

    /// <summary>The reader's short pause between the swipe and its beep, as at a Labs door.</summary>
    private const float BeepAfter = 0.6f;

    /// <summary>Like a keycard reader: swipe, a brief pause, then the beep and the transfer.</summary>
    private static IEnumerator Read(AkulaAtm atm, Item card, List<string> personal)
    {
        yield return new WaitForSeconds(SwipeAt);
        if (atm != null)
        {
            AtmSounds.Swipe(SoundPoint(atm));
        }

        // The bank is asked while the reader pauses, so the beep is not held up by the network.
        Task<SwipeResult> request = personal.Count > 0
            ? AkulaState.Swipe(personal, card, Singleton<GameWorld>.Instance?.LocationId, AtmRepair.AtmKey(atm))
            : null;

        var beep = Time.time + BeepAfter;
        var giveUp = Time.time + 10f;
        while (Time.time < beep || (request != null && !request.IsCompleted && Time.time < giveUp))
        {
            yield return null;
        }

        try
        {
            if (request == null)
            {
                Decline(atm, "akula_atm_no_personal");
            }
            else if (!request.IsCompleted || request.IsFaulted || request.IsCanceled)
            {
                AkulaPlugin.Log.LogWarning($"ATM swipe: {request.Exception?.GetBaseException().Message ?? "no answer"}");
                Decline(atm, "akula_atm_offline");
            }
            else
            {
                Answer(atm, request.Result);
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private static void Answer(AkulaAtm atm, SwipeResult result)
    {
        try
        {
            switch (result?.Result)
            {
                case "ok":
                    Approve(atm, string.Format("akula_atm_success".Localized(), AkulaState.Money(result.Moved)));
                    break;
                case "partial":
                    Approve(atm, string.Format("akula_atm_partial".Localized(), AkulaState.Money(result.Moved), AkulaState.Money(result.Remaining)));
                    break;
                case "no_personal":
                    Decline(atm, "akula_atm_no_personal");
                    break;
                case "not_yours":
                    Decline(atm, "akula_atm_not_yours");
                    break;
                case "locked":
                    Decline(atm, "akula_atm_locked");
                    break;
                case "empty":
                    Decline(atm, "akula_atm_empty");
                    break;
                case "full":
                    Decline(atm, "akula_atm_full");
                    break;
                default:
                    Decline(atm, "akula_atm_offline");
                    break;
            }
        }
        catch (Exception ex)
        {
            AkulaPlugin.Log.LogWarning($"ATM swipe: {ex.Message}");
            Decline(atm, "akula_atm_offline");
        }
    }

    internal static Vector3 SoundPoint(AkulaAtm atm)
    {
        var box = atm.GetComponent<Collider>();
        return box != null ? box.bounds.center : atm.transform.position;
    }

    private static void Approve(AkulaAtm atm, string text)
    {
        if (atm != null)
        {
            AtmSounds.Granted(SoundPoint(atm));
        }
        else
        {
            Singleton<GUISounds>.Instance?.PlayUISound(EUISoundType.TradeOperationComplete);
        }

        NotificationManager.DisplayMessageNotification(text, ENotificationDurationType.Default, ENotificationIconType.RagFair);
    }

    /// <summary>A message with no reader beep: the machine never read a card.</summary>
    internal static void Warn(string key) => NotificationManager.DisplayWarningNotification(key.Localized());

    internal static void Decline(AkulaAtm atm, string key)
    {
        if (atm != null)
        {
            AtmSounds.Denied(SoundPoint(atm));
        }
        else
        {
            Singleton<GUISounds>.Instance?.PlayUISound(EUISoundType.ErrorMessage);
        }

        NotificationManager.DisplayWarningNotification(key.Localized());
    }
}
