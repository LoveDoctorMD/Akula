using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Akula.Shared;
using EFT.InventoryLogic;
using EFT.Trading;
using EFT.UI;
using EFT.UI.DragAndDrop;
using HarmonyLib;
using SPT.Reflection.Patching;

namespace Akula.Client.Ui;

/// <summary>
/// 1.2.49 (lovedoctor: put the seals at the top of Akula's screen, the way other traders lead with
/// ammo): the trader screen lays its items out in the order ItemSorter.Sort returns. While Akula's
/// grid is being built, the seal offers move to the front; everything else keeps the game's order.
/// Only Akula's trader grid: the stash's own sorting is untouched.
/// </summary>
public static class TraderOrder
{
    [ThreadStatic] private static bool _akulaGrid;

    private static readonly AccessTools.FieldRef<TraderDealScreen, Trader> TraderOf =
        AccessTools.FieldRefAccess<TraderDealScreen, Trader>("_trader");

    public static void Begin(TraderDealScreen screen)
    {
        var trader = TraderOf(screen);
        // Trader.Id is a field (Test 8: reading it as a property gave null, so the seals never moved).
        _akulaGrid = trader != null && trader.Id.ToString() == AkulaIds.Trader;
    }

    public static void End() => _akulaGrid = false;

    public static bool IsAkulaGrid => _akulaGrid;

    private static readonly AccessTools.FieldRef<TradingGridView, Assortment> GridAssortmentOf =
        AccessTools.FieldRefAccess<TradingGridView, Assortment>("_traderAssortment");

    private static readonly AccessTools.FieldRef<Assortment, string> AssortmentTraderOf =
        AccessTools.FieldRefAccess<Assortment, string>("_traderId");

    /// <summary>
    /// 1.2.52 (lovedoctor, Test 8.5: the seals still did not move): the trader grid is laid out by
    /// TradingGridView.ApplyFilter, which sorts the filtered items and places each with
    /// Grid.AddAnywhere in that order. PrepareTraderGrid only sorts items already placed.
    /// </summary>
    public static void Begin(TradingGridView view)
    {
        var assortment = GridAssortmentOf(view);
        _akulaGrid = assortment != null && AssortmentTraderOf(assortment) == AkulaIds.Trader;
    }

    public static void Reorder(List<Item> sorted)
    {
        if (sorted == null || sorted.Count < 2)
        {
            return;
        }

        if (!_akulaGrid)
        {
            OrderCards(sorted);
            return;
        }

        // 1.2.65 (lovedoctor): a card buyback (any tier's restore, or the Minnow replacement) leads,
        // ahead of the seals. The server only lists one when it is offered to this player.
        var buyback = sorted.Where(i => i != null && AkulaState.IsPersonalTpl(i.TemplateId.ToString())).ToList();
        var seals = sorted.Where(i => i?.TemplateId.ToString() == AkulaIds.Seal).ToList();
        if (buyback.Count == 0 && seals.Count == 0)
        {
            return;
        }

        var rest = sorted.Where(i => !buyback.Contains(i) && !seals.Contains(i)).ToList();
        sorted.Clear();
        sorted.AddRange(buyback);
        sorted.AddRange(seals);
        sorted.AddRange(rest);
        if (!_logged)
        {
            _logged = true;
            AkulaPlugin.Debug($"trader order: {buyback.Count} buyback and {seals.Count} seal offer(s) placed first of {sorted.Count}");
        }
    }

    private static bool _logged;
    private static bool _loggedCards;

    /// <summary>
    /// 1.2.65 (lovedoctor): the Sort button (ItemManipulator.Sort, a container or the stash) lays items
    /// out in this list's order. Akula's cards keep the places the game chose for cards, but fill them
    /// in his order: account cards, then looted Minnow, Hammerhead, Tiger, Great White, then swiped
    /// boss cards, intact boss cards, and seals. Everything else keeps the game's order.
    /// </summary>
    private static void OrderCards(List<Item> sorted)
    {
        var slots = new List<int>();
        for (var i = 0; i < sorted.Count; i++)
        {
            if (CardRank(sorted[i]) >= 0)
            {
                slots.Add(i);
            }
        }

        if (slots.Count < 2)
        {
            return;
        }

        // OrderBy is stable: cards of one kind keep the game's order among themselves.
        var cards = slots.Select(i => sorted[i]).OrderBy(CardRank).ToList();
        for (var k = 0; k < slots.Count; k++)
        {
            sorted[slots[k]] = cards[k];
        }

        if (!_loggedCards)
        {
            _loggedCards = true;
            AkulaPlugin.Debug($"card order: {cards.Count} Akula card(s) sorted");
        }
    }

    /// <summary>Sort rank of an Akula card, or -1 for anything else. Boss cards group per boss.</summary>
    private static int CardRank(Item item)
    {
        if (item == null)
        {
            return -1;
        }

        var tpl = item.TemplateId.ToString();
        int at;
        if ((at = Array.IndexOf(AkulaIds.PersonalCards, tpl)) >= 0)
        {
            return at;
        }

        if ((at = Array.IndexOf(AkulaIds.LootedCards, tpl)) >= 0)
        {
            return 100 + at;
        }

        if ((at = Array.IndexOf(AkulaIds.DrainedCards, tpl)) >= 0)
        {
            return 200 + at;
        }

        if ((at = Array.IndexOf(AkulaIds.NamedCards, tpl)) >= 0)
        {
            return 300 + at;
        }

        return tpl == AkulaIds.Seal ? 400 : -1;
    }
}

public sealed class TraderGridFilterPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(TradingGridView), "ApplyFilter");

    [PatchPrefix]
    public static void Prefix(TradingGridView __instance)
    {
        try
        {
            TraderOrder.Begin(__instance);
        }
        catch (Exception ex)
        {
            AkulaPlugin.Debug($"trader order: {ex.Message}");
        }
    }

    [PatchFinalizer]
    public static void Finalizer() => TraderOrder.End();
}

public sealed class TraderGridBuildPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(TraderDealScreen), "PrepareTraderGrid");

    [PatchPrefix]
    public static void Prefix(TraderDealScreen __instance)
    {
        try
        {
            TraderOrder.Begin(__instance);

            // 1.2.59 (lovedoctor, final test: the Great White buyback showed only after the store was
            // refreshed): opening Akula's screen reads the account again, so a card won back or bound
            // since the last look brings his stock up to date (AkulaState.RefreshCounter).
            if (TraderOrder.IsAkulaGrid)
            {
                _ = AkulaState.Refresh(false);
            }
        }
        catch (Exception ex)
        {
            AkulaPlugin.Debug($"trader order: {ex.Message}");
        }
    }

    [PatchFinalizer]
    public static void Finalizer() => TraderOrder.End();
}

public sealed class TraderSortPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(ItemSorter), nameof(ItemSorter.Sort));

    [PatchPostfix]
    public static void Postfix(List<Item> __result)
    {
        try
        {
            TraderOrder.Reorder(__result);
        }
        catch (Exception ex)
        {
            AkulaPlugin.Debug($"trader order: {ex.Message}");
        }
    }
}
