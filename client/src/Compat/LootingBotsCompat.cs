using System;
using System.Linq;
using System.Reflection;
using EFT.InventoryLogic;
using HarmonyLib;
using SPT.Reflection.Patching;

namespace Akula.Client.Compat;

/// <summary>
/// 1.2.37 (lovedoctor's fifth playtest: about 200 drawers, jackets, bags and bodies gave 4 cards, while
/// almost every card on a PMC or scav was in the backpack). The Looting Bots mod lets bots walk to
/// containers and bodies and take anything worth more than a few thousand roubles, so they emptied
/// the cards out of the containers before the player got there and carried them in their packs.
/// Akula's cards are the player's to find: bots never pick one up, nor a wallet, rig or bag with
/// one inside. Applied only when Looting Bots is installed.
/// </summary>
public static class LootingBotsCompat
{
    public const string Guid = "me.skwizzy.lootingbots";
    private const string ControllerType = "LootingBots.Components.LootingInventoryController";

    public static void Enable()
    {
        var type = AccessTools.TypeByName(ControllerType);
        if (type == null)
        {
            AkulaPlugin.Log.LogWarning("Looting Bots is installed but its inventory controller was not found: bots may pick up Akula cards.");
            return;
        }

        foreach (var name in new[] { "AllowedToPickup", "AllowedToEquip" })
        {
            var method = AccessTools.Method(type, name);
            if (method == null)
            {
                AkulaPlugin.Log.LogWarning($"Looting Bots: {name} not found: bots may pick up Akula cards.");
                continue;
            }

            try
            {
                new KeepCardsPatch(method).Enable();
            }
            catch (Exception ex)
            {
                AkulaPlugin.Log.LogError($"Looting Bots {name} could not be patched: {ex.Message}");
            }
        }
    }

    /// <summary>The item is a card of Akula's, or holds one.</summary>
    public static bool HoldsCard(Item item)
    {
        if (item == null)
        {
            return false;
        }

        if (AkulaState.IsLooted(item) || AkulaState.IsPersonal(item))
        {
            return true;
        }

        return item is CompoundItem compound && compound.GetAllItems().Any(i => AkulaState.IsLooted(i) || AkulaState.IsPersonal(i));
    }

    private sealed class KeepCardsPatch : ModulePatch
    {
        private readonly MethodBase _target;

        public KeepCardsPatch(MethodBase target) => _target = target;

        protected override MethodBase GetTargetMethod() => _target;

        [PatchPrefix]
        public static bool Prefix(Item lootItem, ref bool __result)
        {
            try
            {
                if (HoldsCard(lootItem))
                {
                    __result = false;
                    return false;
                }
            }
            catch (Exception ex)
            {
                AkulaPlugin.Debug($"looting bots card check: {ex.Message}");
            }

            return true;
        }
    }
}
