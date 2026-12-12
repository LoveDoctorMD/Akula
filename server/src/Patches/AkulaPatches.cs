using System.Reflection;
using Akula.Server.Services;
using HarmonyLib;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Helpers.Quest;
using SPTarkov.Server.Core.Models.Eft.Match;
using SPTarkov.Server.Core.Models.Eft.Quests;
using SPTarkov.Server.Core.Models.Eft.Ragfair;
using SPTarkov.Server.Core.Models.Eft.Trade;
using SPTarkov.Server.Core.Models.Spt.Bots;
using SPTarkov.Server.Core.Utils.Json;

namespace Akula.Server.Patches;

/// <summary>Every Harmony patch the mod uses. Each one fails soft: an exception is logged, never thrown into the game.</summary>
public static class AkulaPatches
{
    public static void EnableAll(ISptLogger<AkulaService> logger)
    {
        AbstractPatch[] patches =
        {
            new BotCardPatch(),
            new ContainerCardPatch(),
            new RaidStartPatch(),
            new RaidConfigurationPatch(),
            new CollectorSpawnPatch(),
            new PmcRaidEndPatch(),
            new ScavRaidEndPatch(),
            new AssortPatch(),
            new BuyPatch(),
            new AcceptQuestPatch(),
            new CompleteQuestPatch(),
            new DiscardPatch(),
            new CardMovePatch(),
            new CardSwapPatch(),
            new SellPatch(),
            new ClientQuestsPatch(),
            new NewlyAccessibleQuestsPatch(),
            new RepeatableBoardsPatch(),
            new AcceptRepeatablePatch(),
            new ReplaceRepeatablePatch(),
            new ProfileLoadPatch(),
            new FleaOfferPatch()
        };

        foreach (var patch in patches)
        {
            try
            {
                patch.Enable();
            }
            catch (Exception ex)
            {
                logger.Error($"[Akula] Could not apply {patch.GetType().Name}: {ex.Message}");
            }
        }
    }

    /// <summary>Takes the Akula quests this player should not see out of a quest list.</summary>
    internal static void HideQuests(MongoId sessionId, List<Quest>? quests) => Guard("quest list", () =>
    {
        var service = AkulaService.Instance;
        if (service == null || quests == null || quests.Count == 0)
        {
            return;
        }

        var hidden = service.HiddenQuests(sessionId);
        quests.RemoveAll(q => hidden.Contains(q.Id.ToString()));
    });

    /// <summary>Guard for a step that may safely run again: a collection changed under it by another request is retried.</summary>
    internal static void GuardRetry(string where, Action action)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (InvalidOperationException) when (attempt < 5)
            {
                Thread.Sleep(10);
            }
            catch (Exception ex)
            {
                AkulaService.Instance?.Debug($"{where} failed: {ex}");
                AkulaLog.Warn($"{where}: {ex.Message}");
                return;
            }
        }
    }

    internal static void Guard(string where, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            AkulaService.Instance?.Debug($"{where} failed: {ex}");
            AkulaLog.Warn($"{where}: {ex.Message}");
        }
    }
}

/// <summary>
/// Credit cards on generated bots. Hooks the last step of bot generation,
/// which runs whichever mod built the inventory (Progressive Bot System
/// replaces SPT's own inventory generator), and places the card itself.
/// </summary>
public sealed class BotCardPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(BotGenerator), "GenerateBot",
            new[] { typeof(MongoId), typeof(BotBase), typeof(BotType), typeof(BotGenerationDetails) });

    [PatchPostfix]
    public static void Postfix(MongoId sessionId, BotBase __result, BotGenerationDetails botGenerationDetails)
    {
        AkulaPatches.Guard("bot card", () => CardSpawner.Instance?.TryGiveCard(__result, botGenerationDetails, sessionId));
    }
}

/// <summary>1.2.22: cards in jackets, bodies, ground caches and safes, once the map's loot is made.</summary>
public sealed class ContainerCardPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(LocationLootGenerator), nameof(LocationLootGenerator.GenerateLocationLoot));

    [PatchPostfix]
    public static void Postfix(string locationId, List<SpawnpointTemplate> __result)
    {
        AkulaPatches.Guard("container cards", () => CardSpawner.Instance?.StockContainers(__result, locationId));
    }
}

/// <summary>Raid start: reset per-raid state and roll for collectors before the map is generated.</summary>
public sealed class RaidStartPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(LocationLifecycleService), nameof(LocationLifecycleService.StartLocalRaidAsync));

    [PatchPrefix]
    public static void Prefix(MongoId sessionId, StartLocalRaidRequestData request)
    {
        AkulaPatches.Guard("raid start", () =>
        {
            var isPmc = !string.Equals(request.PlayerSide, "Savage", StringComparison.OrdinalIgnoreCase);
            // 1.2.52: the client says whether this start continues a transit.
            // TransitionType: NONE = 0, COMMON = 1, EVENT = 2 (null when the client sends none).
            var transition = request.TransitionType is { } tt && (int)tt != 0;
            AkulaService.Instance?.OnRaidStart(sessionId, request.Location ?? "", isPmc, transition);
        });
    }
}

/// <summary>
/// 1.2.66: the collector roll, made when the client configures a raid (map and side), which in
/// Fika and plain SPT alike comes before the map is built.
/// </summary>
public sealed class RaidConfigurationPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(MatchController), nameof(MatchController.ConfigureOfflineRaid));

    [PatchPrefix]
    public static void Prefix(GetRaidConfigurationRequestData request, MongoId sessionId)
    {
        AkulaPatches.Guard("raid configuration", () =>
        {
            var isPmc = !string.Equals(request.Side?.ToString(), "Savage", StringComparison.OrdinalIgnoreCase);
            AkulaService.Instance?.OnRaidConfiguration(sessionId, request.Location ?? "", isPmc);
        });
    }
}

/// <summary>
/// The boys: 1.2.69 (lovedoctor): the Goons (Knight, with Big Pipe and Birdeye as supports) and
/// three raiders, one squad, all at "impossible" difficulty (that is how the client and
/// <see cref="CardSpawner"/> recognise them), spawning early and hunting the debtor. The map's
/// natural Goons are taken out of that raid, so the collector Goons are the only ones there.
/// Before 1.2.69 they were a pair of raiders.
/// </summary>
public sealed class CollectorSpawnPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(LocationLifecycleService), nameof(LocationLifecycleService.GenerateLocationAndLoot));

    [PatchPostfix]
    public static void Postfix(MongoId sessionId, LocationBase __result)
    {
        AkulaPatches.Guard("collector spawn", () =>
        {
            var service = AkulaService.Instance;
            if (service == null || __result == null || !service.CollectorsForMap(sessionId))
            {
                return;
            }

            var zones = (__result.OpenZones ?? "")
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToList();
            var spawns = (__result.BossLocationSpawn ?? new List<BossLocationSpawn>()).ToList();
            // 1.2.69 (lovedoctor): the natural Goons step aside; the collector Goons take their place.
            var natural = spawns.RemoveAll(s => string.Equals(s.BossName, AkulaService.CollectorBoss, StringComparison.OrdinalIgnoreCase));
            spawns.Add(new BossLocationSpawn
            {
                BossName = AkulaService.CollectorBoss,
                BossChance = 100,
                BossZone = zones.Count > 0 ? zones[Random.Shared.Next(zones.Count)] : "",
                BossDifficulty = "impossible",
                BossEscortType = "pmcBot",
                BossEscortDifficulty = "impossible",
                // The client spawns only the Supports when a wave has any, so the raiders are a
                // support too and the plain escort stays at zero.
                BossEscortAmount = "0",
                IsBossPlayer = false,
                IsRandomTimeSpawn = false,
                Time = Random.Shared.Next(90, 360),
                TriggerId = "",
                TriggerName = "",
                ForceSpawn = true,
                IgnoreMaxBots = true,
                ShowOnTarkovMap = false,
                ShowOnTarkovMapPvE = false,
                DependKarma = false,
                DependKarmaPVE = false,
                Supports = new List<BossSupport>
                {
                    new() { BossEscortType = "followerBigPipe", BossEscortDifficulty = new ListOrT<string>(new List<string> { "impossible" }, null), BossEscortAmount = "1" },
                    new() { BossEscortType = "followerBirdEye", BossEscortDifficulty = new ListOrT<string>(new List<string> { "impossible" }, null), BossEscortAmount = "1" },
                    new() { BossEscortType = "pmcBot", BossEscortDifficulty = new ListOrT<string>(new List<string> { "impossible" }, null), BossEscortAmount = "3" }
                },
                SpawnMode = new List<string> { "regular", "pve" }
            });
            __result.BossLocationSpawn = spawns;
            service.Debug($"collectors added to {__result.Id} (Goons and 3 raiders; natural Goons spawns removed: {natural})");
        });
    }
}

/// <summary>PMC raid end, after the server has applied the result to the profile.</summary>
public sealed class PmcRaidEndPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(LocationLifecycleService), "HandlePostRaidPmc");

    [PatchPostfix]
    public static void Postfix(MongoId sessionId, SptProfile fullServerProfile, bool isDead, bool isSurvived, bool isTransfer, EndLocalRaidRequestData request)
    {
        AkulaPatches.Guard("raid end", () =>
            AkulaService.Instance?.OnPmcRaidEnd(sessionId, fullServerProfile, request, isDead, isSurvived, isTransfer));
    }
}

/// <summary>Scav raid end: the debt clock counts scav raids too.</summary>
public sealed class ScavRaidEndPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(LocationLifecycleService), nameof(LocationLifecycleService.EndLocalRaidAsync));

    [PatchPrefix]
    public static void Prefix(MongoId sessionId, EndLocalRaidRequestData request)
    {
        AkulaPatches.Guard("scav raid end", () =>
        {
            var parts = (request.ServerId ?? "").Split('.');
            var isPmc = parts.Length > 1 && parts[1].Contains("pmc", StringComparison.OrdinalIgnoreCase);
            if (isPmc)
            {
                return;
            }

            AkulaService.Instance?.OnScavRaidEnd(sessionId, request, request.Results?.IsMapToMapTransfer() == true);
        });
    }
}

/// <summary>Akula's card counter only shows what this player may buy: the next tier, or a replacement.</summary>
public sealed class AssortPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(TraderAssortHelper), nameof(TraderAssortHelper.GetAssort));

    [PatchPostfix]
    public static void Postfix(MongoId sessionId, MongoId traderId, TraderAssort __result)
    {
        // 1.2.37: the client asks for the assort while a hand-in is still adding quests and mail
        // (lovedoctor's log at the Open Water hand-in: "Collection was modified"), which left the
        // counter unfiltered for that answer. Every step here can run twice, so run it again.
        AkulaPatches.GuardRetry("assort", () =>
        {
            var service = AkulaService.Instance;
            if (service == null || __result?.Items == null || traderId != service.TraderId)
            {
                return;
            }

            var pmc = AkulaLog.Profiles?.GetPmcProfile(sessionId);
            if (pmc == null)
            {
                return;
            }

            var (restore, restorePrice, replace, replacePrice) = service.CardOffers(sessionId, pmc);
            var cardAssorts = service.Data.Tiers
                .SelectMany(t => new[] { t.UpgradeAssortId, t.ReplaceAssortId })
                .Where(id => id != null && id != restore && id != replace)
                .Select(id => id!)
                .ToHashSet();

            // 1.2.34: quest-unlocked barters stay hidden until their quest is done (SPT's own quest
            // filter does this too; this keeps it true whatever order the filters run in).
            var done = pmc.Quests?.ToArray().Where(q => q.Status == QuestStatusEnum.Success).Select(q => q.QId.ToString()).ToHashSet()
                       ?? new HashSet<string>();
            foreach (var (assortId, questId) in service.Data.QuestUnlocks)
            {
                if (!done.Contains(questId))
                {
                    cardAssorts.Add(assortId);
                }
            }

            __result.Items.RemoveAll(i => cardAssorts.Contains(i.Id.ToString()) || (i.ParentId != null && cardAssorts.Contains(i.ParentId)));
            foreach (var id in cardAssorts)
            {
                var mongo = new MongoId(id);
                __result.BarterScheme?.Remove(mongo);
                __result.LoyalLevelItems?.Remove(mongo);
            }

            // The price depends on this player's standing; the purchase is charged from the
            // trader's own assort, so it is written there as well.
            foreach (var (id, price) in new[] { (restore, restorePrice), (replace, replacePrice) })
            {
                if (id == null)
                {
                    continue;
                }

                SetRoublePrice(__result, id, price);
                if (service.BaseAssort != null && !ReferenceEquals(service.BaseAssort, __result))
                {
                    SetRoublePrice(service.BaseAssort, id, price);
                }
            }
        });
    }

    private static void SetRoublePrice(TraderAssort assort, string assortId, long price)
    {
        if (assort.BarterScheme == null || !assort.BarterScheme.TryGetValue(new MongoId(assortId), out var schemes))
        {
            return;
        }

        foreach (var option in schemes)
        {
            foreach (var cost in option)
            {
                if (cost.Template.ToString() == AkulaIds.Roubles)
                {
                    cost.Count = price;
                }
            }
        }
    }
}

/// <summary>Profile load: the day's and week's repeatables turn over, and retired quests go.</summary>
public sealed class ProfileLoadPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(ProfileController), nameof(ProfileController.GetCompleteProfile));

    [PatchPrefix]
    public static void Prefix(MongoId sessionId)
    {
        AkulaPatches.Guard("profile load", () => AkulaService.Instance?.OnProfileLoad(sessionId));
    }
}

/// <summary>After buying a card: bind it, carry the balance over, take the old card back.</summary>
public sealed class BuyPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(TradeHelper), nameof(TradeHelper.BuyItem));

    /// <summary>
    /// One personal card per purchase. The offers carry no per-restock limit (1.1.5: a player who
    /// loses several cards in a row must be able to buy each one back); the counter only shows a
    /// replacement while the player holds no card, and this keeps a single purchase to one card.
    /// </summary>
    /// <summary>What the prefix hands the postfix: the card value of the payment, and the sales sum before the trade.</summary>
    public sealed class TradeState
    {
        public double CardValue;
        public double? SalesBefore;
    }

    [PatchPrefix]
    public static bool Prefix(PmcData pmcData, ProcessBuyTradeRequestData buyRequestData, MongoId sessionId, ItemEventRouterResponse output, out TradeState? __state)
    {
        __state = null;
        var service = AkulaService.Instance;
        if (service == null || buyRequestData == null || buyRequestData.TransactionId != service.TraderId)
        {
            return true;
        }

        __state = new TradeState { SalesBefore = service.SalesSum(pmcData) };
        try
        {
            var id = buyRequestData.ItemId.ToString();
            if (service.Data.Tiers.Any(t => t.UpgradeAssortId == id || t.ReplaceAssortId == id))
            {
                if ((buyRequestData.Count ?? 1) > 1)
                {
                    buyRequestData.Count = 1;
                }

                // 1.2.63: the buybacks have no stock limit now, so a counter left open after a
                // buyback must not sell the card again: only the offer he has right now goes through.
                var (restore, _, replace, _) = service.CardOffers(sessionId, pmcData);
                if (id != restore && id != replace)
                {
                    service.Debug($"card offer {id} refused: not offered to this player right now");
                    AkulaLog.Http!.AppendErrorToOutput(output, service.Text("akula_err_offer_gone", "Akula has nothing like that for you right now."));
                    return false;
                }
            }

            // Barters that want cards still carrying a balance: pay with ones that do.
            var error = service.PickBarterCards(sessionId, pmcData, buyRequestData);
            if (error == null)
            {
                // 1.2.33: the cards paid count toward his loyalty sales sum, once the trade goes through.
                __state.CardValue = service.BarterTradeValue(sessionId, pmcData, buyRequestData);
                return true;
            }

            AkulaLog.Http!.AppendErrorToOutput(output, error);
            return false;
        }
        catch (Exception ex)
        {
            AkulaLog.Warn($"card purchase check: {ex.Message}");
            return true;
        }
    }

    [PatchPostfix]
    public static void Postfix(PmcData pmcData, ProcessBuyTradeRequestData buyRequestData, MongoId sessionId, ItemEventRouterResponse output, TradeState? __state)
    {
        AkulaPatches.Guard("card purchase", () =>
        {
            var service = AkulaService.Instance;
            if (service == null || __state == null || buyRequestData.TransactionId != service.TraderId)
            {
                return;
            }

            // 1.2.37 (lovedoctor: 1.6M "spent" with Akula without trading him one card with money on it):
            // SPT adds every purchase to the trader's sales sum, roubles paid or, for a barter, the
            // value of what was bought. Akula counts only the money on the cards paid in (and loan
            // interest), so his trades are put back to what they were before SPT's own count.
            service.RestoreSalesSum(pmcData, __state.SalesBefore);
            if ((output.Warnings?.Count ?? 0) > 0)
            {
                return;
            }

            service.OnBarterTraded(pmcData, __state.CardValue);
            service.OnCardPurchased(sessionId, pmcData, buyRequestData.ItemId.ToString(), output);
        });
    }
}

public sealed class AcceptQuestPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(QuestController), nameof(QuestController.AcceptQuest));

    [PatchPostfix]
    public static void Postfix(PmcData pmcData, AcceptQuestRequestData acceptedQuest, MongoId sessionID)
    {
        AkulaPatches.Guard("quest accept", () =>
            AkulaService.Instance?.OnQuestAccepted(sessionID, pmcData, acceptedQuest.QuestId.ToString()));
    }
}

public sealed class CompleteQuestPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(QuestController), nameof(QuestController.CompleteQuest));

    /// <summary>
    /// 1.2.31 (lovedoctor: skipping Clean Volume or Working Credit with a task-skip mod answered
    /// "Akula declines"): the hand-in is no longer refused when Akula's own count is short.
    /// The game only offers the hand-in once every objective shows as met, so a short count
    /// means the task was skipped on purpose; it is logged and let through, as SPT does for
    /// every vanilla task.
    /// </summary>
    [PatchPrefix]
    public static void Prefix(CompleteQuestRequestData request, MongoId sessionId)
    {
        AkulaPatches.Guard("quest check", () =>
        {
            var service = AkulaService.Instance;
            var questId = request.QuestId.ToString();
            if (service != null && !service.ObjectivesComplete(sessionId, questId))
            {
                service.Debug($"quest {questId} handed in before Akula's count was met (task skip)");
            }
        });
    }

    [PatchPostfix]
    public static void Postfix(PmcData pmcData, CompleteQuestRequestData request, MongoId sessionId, ItemEventRouterResponse __result)
    {
        AkulaPatches.Guard("quest complete", () =>
            AkulaService.Instance?.OnQuestCompleted(sessionId, pmcData, request.QuestId.ToString(), __result));

        // 1.2.30 (lovedoctor: no Operational tasks after Open Water): the client only asks for the
        // boards when the menu loads, so send them with the hand-in that opens them.
        AkulaPatches.Guard("operational tasks push", () =>
            AkulaService.Instance?.PushBoardsIfOpened(sessionId, request.QuestId.ToString(), __result));
    }
}

/// <summary>1.2.36: a personal card thrown away in the stash starts Proof of Loyalty in the same answer.</summary>
public sealed class DiscardPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(InventoryController), nameof(InventoryController.DiscardItem));

    [PatchPostfix]
    public static void Postfix(PmcData pmcData, MongoId sessionId, ItemEventRouterResponse output) =>
        AkulaPatches.Guard("card discard", () => AkulaService.Instance?.OnStashChanged(sessionId, pmcData, output));
}

/// <summary>
/// 1.2.58 (lovedoctor: no client mod may get around the secure container rule): the game's grid filters
/// keep a personal card out of secure containers, wallets and cases, but only on the client. The
/// server refuses the move too, also for a backpack or rig that holds the card.
/// </summary>
public sealed class CardMovePatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(InventoryController), nameof(InventoryController.MoveItem));

    [PatchPrefix]
    public static bool Prefix(PmcData pmcData, InventoryMoveRequestData moveRequest, ItemEventRouterResponse output)
    {
        var service = AkulaService.Instance;
        var items = pmcData?.Inventory?.Items;
        if (service == null || items == null || moveRequest?.Item == null || moveRequest.To == null)
        {
            return true;
        }

        try
        {
            if (!service.MoveBarred(items, moveRequest.Item.Value.ToString(), moveRequest.To.Id?.ToString(), moveRequest.To.Container))
            {
                return true;
            }

            AkulaLog.Warn($"refused: a personal card moved into {moveRequest.To.Id}/{moveRequest.To.Container}");
            AkulaLog.Http!.AppendErrorToOutput(output, service.Text("akula_err_card_container"));
            return false;
        }
        catch (Exception ex)
        {
            AkulaLog.Warn($"card move check: {ex.Message}");
            return true;
        }
    }
}

/// <summary>1.2.58: the same for a swap of two items' places.</summary>
public sealed class CardSwapPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(InventoryController), nameof(InventoryController.SwapItem));

    [PatchPrefix]
    public static bool Prefix(PmcData pmcData, InventorySwapRequestData request, MongoId sessionId, ref ItemEventRouterResponse __result)
    {
        var service = AkulaService.Instance;
        var items = pmcData?.Inventory?.Items;
        if (service == null || items == null || request == null)
        {
            return true;
        }

        try
        {
            var barred = (request.Item != null && request.To != null && service.MoveBarred(items, request.Item.Value.ToString(), request.To.Id?.ToString(), request.To.Container))
                         || (request.Item2 != null && request.To2 != null && service.MoveBarred(items, request.Item2.Value.ToString(), request.To2.Id?.ToString(), request.To2.Container));
            if (!barred)
            {
                return true;
            }

            AkulaLog.Warn("refused: a swap that puts a personal card where it may not go");
            __result = AkulaLog.Http!.AppendErrorToOutput(AkulaLog.Output!.GetOutput(sessionId), service.Text("akula_err_card_container"));
            return false;
        }
        catch (Exception ex)
        {
            AkulaLog.Warn($"card swap check: {ex.Message}");
            return true;
        }
    }
}

/// <summary>1.2.36: the same for a personal card sold to a trader.</summary>
public sealed class SellPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(TradeController), nameof(TradeController.ConfirmTrading));

    [PatchPostfix]
    public static void Postfix(PmcData pmcData, MongoId sessionID, ItemEventRouterResponse __result) =>
        AkulaPatches.Guard("card sale", () => AkulaService.Instance?.OnStashChanged(sessionID, pmcData, __result));
}

/// <summary>
/// The server-side guard for the flea ban. The game already refuses to list an
/// item that can't be sold on the flea, but client mods can get around that, so
/// the server turns down any offer that contains a card, even one inside a container.
/// </summary>
public sealed class FleaOfferPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(RagfairController), nameof(RagfairController.AddPlayerOffer));

    [PatchPrefix]
    public static bool Prefix(PmcData pmcData, AddOfferRequestData offerRequest, MongoId sessionID, ref ItemEventRouterResponse __result)
    {
        var service = AkulaService.Instance;
        if (service == null || offerRequest?.Items == null || pmcData?.Inventory?.Items == null)
        {
            return true;
        }

        try
        {
            var items = pmcData.Inventory.Items;
            var listed = offerRequest.Items.Select(i => i.ToString()).ToHashSet();
            var queue = new Queue<string>(listed);
            while (queue.Count > 0)
            {
                var id = queue.Dequeue();
                foreach (var child in items.Where(i => i.ParentId == id))
                {
                    if (listed.Add(child.Id.ToString()))
                    {
                        queue.Enqueue(child.Id.ToString());
                    }
                }
            }

            var hasCard = items.Any(i => listed.Contains(i.Id.ToString())
                                         && (service.IsPersonalTpl(i.Template.ToString()) || service.IsLootedTpl(i.Template.ToString())));
            if (!hasCard)
            {
                return true;
            }

            __result = AkulaLog.Http!.AppendErrorToOutput(AkulaLog.Output!.GetOutput(sessionID), service.Text("akula_err_flea"));
            return false;
        }
        catch (Exception ex)
        {
            AkulaLog.Warn($"flea check: {ex.Message}");
            return true;
        }
    }
}

/// <summary>Hides Proof of Loyalty until it runs, repeatables outside this period's draw, and retired quests.</summary>
/// <summary>
/// 1.2.28: hides Akula quests at the helper, not the controller. Completing a quest sends the
/// client the difference between two <c>QuestHelper.GetClientQuests</c> calls, which the old
/// controller patch never saw, so finishing First Account pushed every daily and weekly.
/// </summary>
public sealed class ClientQuestsPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(QuestHelper), nameof(QuestHelper.GetClientQuests));

    [PatchPostfix]
    public static void Postfix(MongoId sessionId, List<Quest> __result)
    {
        AkulaPatches.HideQuests(sessionId, __result);
        // 1.2.65: a standing-gated task whose earlier tasks are all done is listed, locked.
        AkulaPatches.Guard("standing-locked quests", () => AkulaService.Instance?.ShowStandingLocked(sessionId, __result));
    }
}

/// <summary>1.2.29: Akula's Operational tasks boards, added to the list the client gets.</summary>
public sealed class RepeatableBoardsPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(RepeatableQuestController), nameof(RepeatableQuestController.GetClientRepeatableQuests));

    [PatchPostfix]
    public static void Postfix(MongoId sessionID, List<PmcDataRepeatableQuest> __result) =>
        AkulaPatches.Guard("operational tasks", () => AkulaService.Instance?.SyncBoards(sessionID, __result));
}

/// <summary>1.2.29: taking an Akula task from the board starts its objectives from zero.</summary>
public sealed class AcceptRepeatablePatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(RepeatableQuestController), nameof(RepeatableQuestController.AcceptRepeatableQuest));

    [PatchPostfix]
    public static void Postfix(PmcData pmcData, AcceptQuestRequestData acceptedQuest, MongoId sessionID)
    {
        AkulaPatches.Guard("operational task accept", () =>
        {
            var service = AkulaService.Instance;
            var questId = acceptedQuest.QuestId.ToString();
            if (service != null && service.IsBoardQuest(questId))
            {
                service.OnQuestAccepted(sessionID, pmcData, questId);
            }
        });
    }
}

/// <summary>
/// 1.2.29: Replace on an Akula task swaps in another Akula task. SPT's own replace would look
/// for a quest config named after the board and make a vanilla task.
/// </summary>
public sealed class ReplaceRepeatablePatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(RepeatableQuestController), nameof(RepeatableQuestController.ChangeRepeatableQuest));

    [PatchPrefix]
    public static bool Prefix(PmcData pmcData, RepeatableQuestChangeRequest changeRequest, MongoId sessionID, ref ItemEventRouterResponse __result)
    {
        var service = AkulaService.Instance;
        var questId = changeRequest?.QuestId.ToString() ?? "";
        if (service == null || !service.IsBoardQuest(questId))
        {
            return true;
        }

        try
        {
            var output = AkulaLog.Output!.GetOutput(sessionID);
            __result = service.ReplaceBoardQuest(sessionID, pmcData, questId, output)
                ? output
                : AkulaLog.Http!.AppendErrorToOutput(output, service.Text("akula_err_generic"));
        }
        catch (Exception ex)
        {
            AkulaLog.Warn($"operational task replace: {ex.Message}");
            __result = AkulaLog.Http!.AppendErrorToOutput(AkulaLog.Output!.GetOutput(sessionID), service.Text("akula_err_generic"));
        }

        return false;
    }
}

/// <summary>1.2.28: the same for quests a just-accepted quest unlocks.</summary>
public sealed class NewlyAccessibleQuestsPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(QuestHelper), nameof(QuestHelper.GetNewlyAccessibleQuestsWhenStartingQuest));

    [PatchPostfix]
    public static void Postfix(MongoId sessionId, List<Quest> __result) => AkulaPatches.HideQuests(sessionId, __result);
}
