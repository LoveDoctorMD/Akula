using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using SPT.Reflection.Patching;

namespace Akula.Client;

/// <summary>
/// 1.2.56 (lovedoctor, Tests 9, 9.5 and 10: everything put in the transit box on Streets never arrived).
/// A transfer controller keeps two things per player: the box the player fills (a stash of its own,
/// GetOrAddTransferContainer) and a grid named after the profile id in the controller's shared Stash.
/// At the transit, MoveItemsFromTempStashToTransferStash copies the box into that grid, and Fika's
/// CoopGame.GetOwnSentItems sends only what is in the grid. The grid is made by InitPlayerStash, which
/// Fika calls from BaseGameController.CreateStashes. That coroutine first waits for the BTR's own
/// transfer stash, and on a BTR map (Streets, Woods) it can wait the whole raid: no grid, an empty
/// transfer list, no delivery. Akula makes the grid itself (TransitBoxEnsure).
/// InitPlayerStash also empties the box when it already holds items. A controller that already has
/// the player's grid is left alone; one that lacks it gets the grid without the wipe.
/// </summary>
public sealed class TransitBoxKeepPatch : ModulePatch
{
    [ThreadStatic] private static bool _noWipe;

    /// <summary>True while InitPlayerStash runs for a box that must keep its items.</summary>
    public static bool NoWipe => _noWipe;

    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(TransferItemsController), nameof(TransferItemsController.InitPlayerStash));

    public static bool HasGrid(TransferItemsController controller, string profileId) =>
        controller?.Stash?.Grids?.Any(g => g != null && g.ID == profileId) == true;

    [PatchPrefix]
    public static bool Prefix(TransferItemsController __instance, Player player)
    {
        try
        {
            if (player == null)
            {
                return true;
            }

            var caller = string.Join(" < ", new System.Diagnostics.StackTrace(1, false).GetFrames()?.Take(4)
                .Select(f => f.GetMethod()).Where(m => m != null).Select(m => $"{m.DeclaringType?.Name}.{m.Name}") ?? Enumerable.Empty<string>());
            var count = __instance.TryGetTransferContainer(player.ProfileId, out var box) && box?.Grid != null ? box.Grid.ItemCollection.Count() : 0;
            if (HasGrid(__instance, player.ProfileId))
            {
                AkulaPlugin.Debug($"transit box: {__instance.GetType().Name} already set up for {player.ProfileId} ({count} item(s) in the box); left as it is; from {caller}");
                return false;
            }

            _noWipe = count > 0;
            AkulaPlugin.Debug($"transit box: setting up {__instance.GetType().Name} for {player.ProfileId} ({count} item(s) in the box{(count > 0 ? ", kept" : "")}); from {caller}");
            return true;
        }
        catch (Exception ex)
        {
            AkulaPlugin.Debug($"transit box: {ex.Message}");
            return true;
        }
    }

    [PatchFinalizer]
    public static void Finalizer() => _noWipe = false;
}

/// <summary>1.2.56: InitPlayerStash's Grid.RemoveAll, skipped while TransitBoxKeepPatch says the box keeps its items.</summary>
public sealed class TransitBoxNoWipePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(Grid), nameof(Grid.RemoveAll));

    [PatchPrefix]
    public static bool Prefix() => !TransitBoxKeepPatch.NoWipe;
}

/// <summary>
/// 1.2.56: once a second in raid, the player's transit and BTR grids are made if Fika has not made
/// them (see TransitBoxKeepPatch). Runs with or without debug logging.
/// </summary>
public static class TransitBoxEnsure
{
    private static float _next;

    public static void Tick()
    {
        if (UnityEngine.Time.realtimeSinceStartup < _next)
        {
            return;
        }

        _next = UnityEngine.Time.realtimeSinceStartup + 1f;
        var world = Comfort.Common.Singleton<GameWorld>.Instance;
        var player = world?.MainPlayer;
        if (player == null || player.Profile == null || !player.HealthController.IsAlive)
        {
            return;
        }

        Ensure(world.TransitController?.TransferItemsController, player, "transit");
        Ensure(world.BtrController?.TransferItemsController, player, "BTR");
    }

    private static void Ensure(TransferItemsController controller, Player player, string which)
    {
        if (controller?.Stash?.Grids == null || TransitBoxKeepPatch.HasGrid(controller, player.ProfileId))
        {
            return;
        }

        AkulaPlugin.Log.LogInfo($"transit box: Fika had not set up the {which} box for this raid; Akula set it up");
        controller.InitPlayerStash(player);
    }
}

/// <summary>1.2.55 tracing: the player walking into and out of a transit zone.</summary>
public sealed class TransitEnterLogPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(LocalTransitController), nameof(LocalTransitController.PlayerEnter));

    [PatchPrefix]
    public static void Prefix(Player player)
    {
        if (player != null && player.IsYourPlayer)
        {
            AkulaPlugin.Debug($"transit box: entered a transit zone (box holds {TransitBoxWatch.Count(player.ProfileId)})");
        }
    }
}

public sealed class TransitExitLogPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(LocalTransitController), nameof(LocalTransitController.PlayerExit));

    [PatchPrefix]
    public static void Prefix(Player player)
    {
        if (player != null && player.IsYourPlayer)
        {
            AkulaPlugin.Debug($"transit box: left a transit zone (box holds {TransitBoxWatch.Count(player.ProfileId)})");
        }
    }
}

/// <summary>1.2.55 tracing: the box's item count, logged each time it changes during a raid.</summary>
public static class TransitBoxWatch
{
    private static int _last = -1;
    private static float _next;

    public static int Count(string profileId)
    {
        try
        {
            var world = Comfort.Common.Singleton<GameWorld>.Instance;
            var controller = world?.TransitController?.TransferItemsController;
            if (controller == null || !controller.TryGetTransferContainer(profileId, out var box) || box?.Grid == null)
            {
                return -1;
            }

            return box.Grid.ItemCollection.Count();
        }
        catch
        {
            return -1;
        }
    }

    public static void Tick()
    {
        if (UnityEngine.Time.realtimeSinceStartup < _next)
        {
            return;
        }

        _next = UnityEngine.Time.realtimeSinceStartup + 1f;
        var player = Comfort.Common.Singleton<GameWorld>.Instance?.MainPlayer;
        if (player == null)
        {
            _last = -1;
            return;
        }

        var count = Count(player.ProfileId);
        if (count != _last)
        {
            if (_last >= 0 || count > 0)
            {
                AkulaPlugin.Debug($"transit box: now holds {(count < 0 ? "no box" : count + " item(s)")} (was {(_last < 0 ? "no box" : _last.ToString())})");
            }

            _last = count;
        }
    }
}

/// <summary>
/// 1.2.55: what Fika hands the server as the leg's transfer list (CoopGame.GetOwnSentItems), so a
/// delivery that goes missing again says whether the box was already empty at the leg's end.
/// </summary>
public sealed class TransitSentItemsLogPatch : ModulePatch
{
    private static readonly Type CoopGame = AccessTools.TypeByName("Fika.Core.Main.GameMode.CoopGame");

    public static bool Available => CoopGame != null && AccessTools.Method(CoopGame, "GetOwnSentItems") != null;

    protected override MethodBase GetTargetMethod() => AccessTools.Method(CoopGame, "GetOwnSentItems");

    [PatchPostfix]
    public static void Postfix(object __result)
    {
        try
        {
            if (__result is not IDictionary sent || sent.Count == 0)
            {
                AkulaPlugin.Debug("transit box: the leg's transfer list is empty (nothing in the transit or BTR box)");
                return;
            }

            foreach (DictionaryEntry entry in sent)
            {
                var items = entry.Value as ICollection;
                AkulaPlugin.Debug($"transit box: sending {items?.Count ?? 0} item(s) under {entry.Key}");
            }
        }
        catch (Exception ex)
        {
            AkulaPlugin.Debug($"transit box: {ex.Message}");
        }
    }
}
