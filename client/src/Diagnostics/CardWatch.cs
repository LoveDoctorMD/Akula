using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using UnityEngine;

namespace Akula.Client.Diagnostics;

/// <summary>
/// 1.2.30 (lovedoctor: "cards seem to spawn mostly in backpacks"): the server puts most cards in
/// rigs, pockets and wallets, so something moves them in raid. Every two seconds this reads
/// where each bot's Akula cards sit and logs ("[Akula] card watch") the spots when the bot
/// first shows up, every change while it lives (with the bot's position, so a looting stop
/// can be told apart), and the spots when it dies. A card that leaves the bot is logged as
/// "gone". Debug logging only; the player's own PMC is never watched.
/// </summary>
public static class CardWatch
{
    private sealed class Watched
    {
        public Player Player;
        public string Name;
        public Dictionary<string, string> Spots = new Dictionary<string, string>();
    }

    private static int _raid;

    public static IEnumerator Run(GameWorld world)
    {
        var raid = ++_raid;
        var watched = new Dictionary<string, Watched>();
        var wait = new WaitForSeconds(2f);
        while (raid == _raid && Singleton<GameWorld>.Instantiated && ReferenceEquals(Singleton<GameWorld>.Instance, world))
        {
            try
            {
                Scan(world, watched);
            }
            catch (Exception ex)
            {
                AkulaPlugin.Debug($"card watch: {ex.Message}");
            }

            yield return wait;
        }
    }

    private static void Scan(GameWorld world, Dictionary<string, Watched> watched)
    {
        var main = world.MainPlayer;
        foreach (var player in world.AllAlivePlayersList.ToList())
        {
            if (player == null || player == main || player.IsYourPlayer || watched.ContainsKey(player.ProfileId))
            {
                continue;
            }

            var w = new Watched
            {
                Player = player,
                Name = $"{player.Profile?.Info?.Settings?.Role} {player.Profile?.Nickname}"
            };
            w.Spots = Spots(player);
            watched[player.ProfileId] = w;
            if (w.Spots.Count > 0)
            {
                AkulaPlugin.Debug($"card watch: {w.Name} spawned with {Describe(w.Spots)}");
            }
        }

        foreach (var w in watched.Values)
        {
            // Dead bots keep their entry (Player = null) so they are never watched again.
            if (w.Player == null)
            {
                continue;
            }

            var dead = w.Player.HealthController == null || !w.Player.HealthController.IsAlive;
            var now = Spots(w.Player);
            if (w.Spots.Count > 0 || now.Count > 0)
            {
                foreach (var pair in now)
                {
                    if (!w.Spots.TryGetValue(pair.Key, out var before))
                    {
                        AkulaPlugin.Debug($"card watch: {w.Name} picked up a card into {pair.Value} at {Pos(w.Player)}");
                    }
                    else if (before != pair.Value)
                    {
                        AkulaPlugin.Debug($"card watch: {w.Name} moved a card {before} -> {pair.Value} at {Pos(w.Player)}");
                    }
                }

                foreach (var pair in w.Spots.Where(p => !now.ContainsKey(p.Key)))
                {
                    AkulaPlugin.Debug($"card watch: {w.Name} card gone from {pair.Value} at {Pos(w.Player)}");
                }
            }

            w.Spots = now;
            if (dead)
            {
                AkulaPlugin.Debug($"card watch: {w.Name} died with {(now.Count > 0 ? Describe(now) : "no cards")}");
                w.Player = null;
                w.Spots.Clear();
            }
        }
    }

    private static Dictionary<string, string> Spots(Player player)
    {
        var result = new Dictionary<string, string>();
        var items = player.Inventory?.GetPlayerItems(EPlayerItems.Equipment);
        if (items == null)
        {
            return result;
        }

        foreach (var item in items)
        {
            if (AkulaState.IsLooted(item))
            {
                result[item.Id.ToString()] = Where(item);
            }
        }

        return result;
    }

    /// <summary>"TacticalVest", "Pockets > Wallet", "Backpack"...: the equipment slot, then any case inside it.</summary>
    private static string Where(Item item)
    {
        var parts = new List<string>();
        var current = item;
        for (var depth = 0; depth < 8 && current?.Parent?.Container?.ParentItem != null; depth++)
        {
            var container = current.Parent.Container;
            var owner = container.ParentItem;
            if (owner is InventoryEquipment)
            {
                parts.Add(container.ID);
                break;
            }

            if (current != item)
            {
                parts.Add(current.ShortName.Localized());
            }

            current = owner;
        }

        parts.Reverse();
        return parts.Count == 0 ? "?" : string.Join(" > ", parts);
    }
    private static string Describe(Dictionary<string, string> spots) =>
        string.Join(", ", spots.Values.GroupBy(s => s).Select(g => g.Count() > 1 ? $"{g.Count()}x {g.Key}" : g.Key));

    private static string Pos(Player player) => player.Position.ToString("F0");
}
