using System;
using System.Linq;
using System.Threading.Tasks;
using Akula.Shared;
using Comfort.Common;
using EFT;
using EFT.Communications;
using EFT.InventoryLogic;
using EFT.UI;

namespace Akula.Client.Atm;

/// <summary>
/// Bringing a dead ATM back for the rest of the raid: the player holds still with
/// the multitool animation, the D Size battery is spent (the Toolset is kept), the
/// screen lights up and the server counts the repair for Akula's tasks.
/// </summary>
public static class AtmRepair
{
    public static void Begin(GamePlayerOwner owner, AkulaAtm atm)
    {
        if (AtmSwipe._busy || atm == null || atm.Working)
        {
            return;
        }

        var player = owner.Player;
        if (!(player.CurrentState is IdlePlayerState))
        {
            AtmSwipe.Warn("akula_atm_repair_moving");
            return;
        }

        if (FindPart(player, AkulaIds.RepairTool) == null || FindPart(player, AkulaIds.RepairPart) == null)
        {
            AtmSwipe.Warn("akula_atm_need_parts");
            return;
        }

        var seconds = (float)Math.Max(1, AkulaState.Current.RepairSeconds);
        AtmSwipe._busy = true;
        owner.ShowObjectivesPanel("akula_atm_repairing", seconds);
        try
        {
            player.CurrentManagedState.Plant(true, true, seconds, success =>
            {
                owner.CloseObjectivesPanel();
                owner.ClearInteractionState();
                if (!success)
                {
                    AtmSwipe._busy = false;
                    NotificationManager.DisplayWarningNotification("akula_atm_repair_moving".Localized());
                    return;
                }

                Finish(player, atm);
            });
        }
        catch (Exception ex)
        {
            AtmSwipe._busy = false;
            owner.CloseObjectivesPanel();
            AkulaPlugin.Log.LogWarning($"ATM repair could not start: {ex.Message}");
        }
    }

    private static async void Finish(Player player, AkulaAtm atm)
    {
        try
        {
            // Checked again: the parts could have been dropped during the ten seconds.
            var battery = FindPart(player, AkulaIds.RepairPart);
            if (battery == null || FindPart(player, AkulaIds.RepairTool) == null || atm == null)
            {
                AtmSwipe.Warn("akula_atm_need_parts");
                return;
            }

            if (!await SpendBattery(player, battery))
            {
                AtmSwipe.Warn("akula_atm_need_parts");
                return;
            }

            atm.Repaired = true;
            AtmScreen.TurnOn(atm, player);
            AtmSounds.Granted(AtmSwipe.SoundPoint(atm));
            NotificationManager.DisplayMessageNotification("akula_atm_repaired".Localized(),
                ENotificationDurationType.Default, ENotificationIconType.Default);
            Report(AtmKey(atm), AtmShare.Pos(atm.Center));
        }
        catch (Exception ex)
        {
            AkulaPlugin.Log.LogWarning($"ATM repair: {ex.Message}");
        }
        finally
        {
            AtmSwipe._busy = false;
        }
    }

    private static Item FindPart(Player player, string tpl) =>
        player.Inventory.GetPlayerItems(EPlayerItems.Equipment).FirstOrDefault(i => i.TemplateId.ToString() == tpl);

    /// <summary>
    /// Removes the battery through the inventory controller, so the raid's inventory (and Fika) see it go.
    /// The discard is only simulated here; the controller's transaction performs it, exactly once.
    /// (1.1.0 performed it here as well, so the transaction found a battery with no parent and failed,
    /// leaving the battery flashing in the inventory and the repair unreported.)
    /// </summary>
    private static async Task<bool> SpendBattery(Player player, Item battery)
    {
        var controller = player.InventoryController;
        var result = ItemManipulator.Discard(battery, controller, true);
        if (result.Failed)
        {
            AkulaPlugin.Log.LogWarning($"ATM repair: could not use the battery: {result.Error}");
            return false;
        }

        var done = await controller.TryRunNetworkTransaction(result, null);
        if (done == null || done.Failed)
        {
            AkulaPlugin.Log.LogWarning($"ATM repair: the battery could not be removed: {done?.Error}");
            return false;
        }

        AkulaPlugin.Debug("ATM repair: battery used");
        return true;
    }

    /// <summary>
    /// The machine's identity for "swipe at the ATM you repaired" objectives (1.2.0): its centre,
    /// rounded to the metre, with the map. Stable for one raid, which is all it is used for.
    /// </summary>
    public static string AtmKey(AkulaAtm atm) =>
        atm == null ? "" : $"{UnityEngine.Mathf.RoundToInt(atm.Center.x)},{UnityEngine.Mathf.RoundToInt(atm.Center.y)},{UnityEngine.Mathf.RoundToInt(atm.Center.z)}";

    private static async void Report(string atmKey, float[] pos)
    {
        // 1.3.1: with the Fika raid and the machine's position, so the others in the raid see it come on.
        var result = await AkulaState.Repair(Singleton<GameWorld>.Instance?.LocationId, atmKey, AtmShare.Raid, pos);
        AkulaPlugin.Debug($"ATM repair reported: {result?.Result} ({result?.Repairs} this raid, {result?.Maps} maps)");
        _ = AkulaState.Refresh(true);
    }
}
