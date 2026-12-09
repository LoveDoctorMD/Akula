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
using UnityEngine;

namespace Akula.Client.Ui;

/// <summary>
/// 1.2.37 (lovedoctor's fifth playtest: a barter's card showed 2/2 and a tick, then Akula answered that
/// the stash held none carrying enough): on Akula's deal screen, a card that must still carry a
/// balance shows that minimum on its icon (where a dogtag shows its level), and the count and the
/// tick only take cards that carry it.
/// </summary>
public static class BarterRequirement
{
    private static readonly Dictionary<string, (string Tpl, long Min)> Terms = BuildTerms();
    private static readonly List<WeakReference<TradingRequisitePanel>> Live = new List<WeakReference<TradingRequisitePanel>>();
    private static bool _hooked;

    private static readonly AccessTools.FieldRef<TradingRequisitePanel, Requisite> RequisiteOf =
        AccessTools.FieldRefAccess<TradingRequisitePanel, Requisite>("_requisite");
    private static readonly AccessTools.FieldRef<TradingRequisitePanel, Assortment> AssortmentOf =
        AccessTools.FieldRefAccess<TradingRequisitePanel, Assortment>("_traderAssortment");
    private static readonly AccessTools.FieldRef<Assortment, string> TraderIdOf =
        AccessTools.FieldRefAccess<Assortment, string>("_traderId");
    private static readonly AccessTools.FieldRef<Assortment, Item> SelectedOf =
        AccessTools.FieldRefAccess<Assortment, Item>("_selectedItem");
    private static readonly AccessTools.FieldRef<Assortment, Grid> StashGridOf =
        AccessTools.FieldRefAccess<Assortment, Grid>("_stashGrid");

    private static Dictionary<string, (string, long)> BuildTerms()
    {
        var terms = new Dictionary<string, (string, long)>();
        for (var i = 0; i < AkulaIds.BarterAssorts.Length; i++)
        {
            terms[AkulaIds.BarterAssorts[i]] = (AkulaIds.BarterCardTpls[i], AkulaIds.BarterMins[i]);
        }

        return terms;
    }

    // 1.2.47: the stand-in card items the deal screen shows as requirements, by item id, with the
    // balance each wants (0: any). Their inspect row says this instead of asking for a balance.
    private static readonly Dictionary<string, long> RequisiteMins = new Dictionary<string, long>();

    /// <summary>True when the item is a barter requirement's stand-in card; min is the balance it wants (0: any).</summary>
    public static bool RequiredMin(string itemId, out long min)
    {
        lock (RequisiteMins)
        {
            return RequisiteMins.TryGetValue(itemId ?? "", out min);
        }
    }

    private static void Remember(Requisite requisite, long min)
    {
        if (requisite?.RequiredItem == null)
        {
            return;
        }

        lock (RequisiteMins)
        {
            if (RequisiteMins.Count > 500)
            {
                RequisiteMins.Clear();
            }

            RequisiteMins[requisite.RequiredItem.Id] = min;
        }
    }

    private static long MinFor(Assortment assortment, Requisite requisite)
    {
        var offer = SelectedOf(assortment)?.Id.ToString();
        return offer != null && Terms.TryGetValue(offer, out var term) && term.Tpl == requisite.RequiredItem.TemplateId.ToString()
            ? term.Min
            : 0;
    }

    /// <summary>
    /// Every item in the player's stash, containers included. 1.2.48 (lovedoctor, Test 7 again: the log
    /// said "0 in stash"): the deal screen's own stash grid is not the player's stash, so neither the
    /// tally nor the preparation ever saw a card. The profile's inventory is.
    /// </summary>
    private static IEnumerable<Item> PlayerStash()
    {
        var inventory = SPT.Reflection.Utils.PatchConstants.BackEndSession?.Profile?.Inventory;
        return inventory?.GetPlayerItems(EPlayerItems.Stash) ?? Enumerable.Empty<Item>();
    }

    private static WeakReference<Assortment> _akulaAssortment;
    private static bool _preparing;

    /// <summary>
    /// 1.2.47 (lovedoctor, Test 7: cards in a wallet, money case or item case were accepted but the
    /// tally stayed 0/2 and only loose cards got the green border, some without the balance the
    /// barter wants): the game prepares only loose cards and ignores balances. For each card
    /// requirement of an Akula offer, prepare the cards the server will take: the emptiest ones of
    /// that kind anywhere in the stash that carry the barter's minimum. The tally, the green
    /// borders and the Deal button then all agree with what the trade will cost.
    /// </summary>
    public static void PrepareCards(Assortment assortment)
    {
        if (assortment == null || TraderIdOf(assortment) != AkulaIds.Trader || _preparing)
        {
            return;
        }

        _akulaAssortment = new WeakReference<Assortment>(assortment);
        if (assortment.CurrentRequisites == null)
        {
            return;
        }

        _preparing = true;
        try
        {
            var all = PlayerStash().Where(AkulaState.IsLooted).ToList();
            var changed = false;
            foreach (var requisite in assortment.CurrentRequisites)
            {
                if (requisite?.RequiredItem == null || !AkulaState.IsLooted(requisite.RequiredItem))
                {
                    continue;
                }

                var min = MinFor(assortment, requisite);
                Remember(requisite, min);
                var tpl = requisite.RequiredItem.TemplateId.ToString();
                var cards = all.Where(i => i.TemplateId.ToString() == tpl).ToList();
                var known = new List<(Item Card, long Balance)>();
                foreach (var card in cards)
                {
                    if (AkulaState.Current.Cards.TryGetValue(card.Id, out var view))
                    {
                        known.Add((card, view.Balance));
                    }
                    else
                    {
                        CardBalances.Request(card);
                        if (min <= 0)
                        {
                            known.Add((card, 0));
                        }
                    }
                }

                var needed = Math.Max(1, requisite.RequiredItemsCount);
                var pick = known.Where(k => k.Balance >= min).OrderBy(k => k.Balance).Take(needed).Select(k => k.Card).ToList();
                var prepared = requisite.PreparedItems?.Select(r => r.Item).Where(i => i != null).ToList() ?? new List<Item>();
                if (prepared.Count == pick.Count && prepared.All(pick.Contains))
                {
                    continue;
                }

                foreach (var item in prepared)
                {
                    requisite.RemoveItem(item);
                }

                foreach (var item in pick)
                {
                    requisite.PrepareItem(item);
                }

                changed = true;
                AkulaPlugin.Debug($"barter: {tpl} x{needed} (min {min}): {cards.Count} in stash, prepared {string.Join(", ", pick.Select(i => $"{i.Id}={(AkulaState.Current.Cards.TryGetValue(i.Id, out var v) ? v.Balance : 0)}"))}");
            }

            if (changed)
            {
                assortment.SetValidity();
            }
        }
        finally
        {
            _preparing = false;
        }

        RefreshBorders();
    }

    // 1.2.49 (lovedoctor, before Test 8: the tally counts cards in a wallet or case, but only loose
    // cards got the green border): the game sets the "prepared" border only on views in the
    // stash's own grid. Every trader-screen view of a looted card is tracked here and its border
    // follows Akula's prepared cards, wherever it sits.
    private static readonly List<WeakReference<TradingItemView>> CardViews = new List<WeakReference<TradingItemView>>();
    private static readonly AccessTools.FieldRef<TradingItemView, Assortment> ViewAssortmentOf =
        AccessTools.FieldRefAccess<TradingItemView, Assortment>("_traderAssortment");
    private static readonly MethodInfo SetPrepareBorderMethod = AccessTools.Method(typeof(TradingItemView), "SetPrepareBorder");

    private static readonly HashSet<string> SeenViewTypes = new HashSet<string>();

    /// <summary>Debug: which cell types show looted cards (to see if container windows use another one).</summary>
    public static void NoteViewType(GridItemView view)
    {
        if (!AkulaPlugin.DebugOn || view == null || !AkulaState.IsLooted(view.Item) || _akulaAssortment == null)
        {
            return;
        }

        var name = view.GetType().FullName ?? "?";
        if (SeenViewTypes.Add(name))
        {
            AkulaPlugin.Debug($"barter border: card cells of type {name} (parent '{view.transform.parent?.name}')");
        }
    }

    public static void TrackCardView(TradingItemView view)
    {
        if (view == null || !AkulaState.IsLooted(view.Item))
        {
            return;
        }

        CardViews.RemoveAll(w => !w.TryGetTarget(out var v) || v == null);
        if (!CardViews.Any(w => w.TryGetTarget(out var v) && v == view))
        {
            CardViews.Add(new WeakReference<TradingItemView>(view));
        }

        Border(view);
    }

    private static void RefreshBorders()
    {
        foreach (var w in CardViews.ToList())
        {
            if (w.TryGetTarget(out var view) && view != null && view.isActiveAndEnabled)
            {
                Border(view);
            }
        }
    }

    private static void Border(TradingItemView view)
    {
        try
        {
            var item = view.Item;
            var assortment = ViewAssortmentOf(view);
            if (assortment == null && _akulaAssortment != null && _akulaAssortment.TryGetTarget(out var current)
                && Traverse.Create(Traverse.Create(view).Field("Trader").GetValue()).Field("Id").GetValue()?.ToString() == AkulaIds.Trader)
            {
                assortment = current;
            }

            if (item == null || assortment == null || TraderIdOf(assortment) != AkulaIds.Trader || SetPrepareBorderMethod == null)
            {
                return;
            }

            var id = item.Id.ToString();
            var on = assortment.CurrentRequisites != null && assortment.CurrentRequisites.Any(r =>
                r?.PreparedItems != null && r.PreparedItems.Any(p => p.Item != null && p.Item.Id.ToString() == id));
            SetPrepareBorderMethod.Invoke(view, new object[] { on });
        }
        catch (Exception ex)
        {
            AkulaPlugin.Debug($"barter border: {ex.Message}");
        }
    }

    private static void PrepareAgain()
    {
        if (_akulaAssortment != null && _akulaAssortment.TryGetTarget(out var assortment))
        {
            try
            {
                PrepareCards(assortment);
            }
            catch (Exception ex)
            {
                AkulaPlugin.Debug($"barter prepare: {ex.Message}");
            }
        }
    }

    /// <summary>The balance this requirement wants on each card, or 0.</summary>
    private static long MinFor(TradingRequisitePanel panel, out Requisite requisite, out Assortment assortment)
    {
        requisite = RequisiteOf(panel);
        assortment = AssortmentOf(panel);
        if (requisite?.RequiredItem == null || assortment == null || TraderIdOf(assortment) != AkulaIds.Trader)
        {
            return 0;
        }

        var offer = SelectedOf(assortment)?.Id.ToString();
        return offer != null && Terms.TryGetValue(offer, out var term) && term.Tpl == requisite.RequiredItem.TemplateId.ToString()
            ? term.Min
            : 0;
    }

    public static void Apply(TradingRequisitePanel panel)
    {
        var min = MinFor(panel, out var requisite, out var assortment);
        if (requisite?.RequiredItem != null && assortment != null && TraderIdOf(assortment) == AkulaIds.Trader && AkulaState.IsLooted(requisite.RequiredItem))
        {
            Remember(requisite, min);
        }

        if (min <= 0)
        {
            return;
        }

        Track(panel);
        if (panel._dogtagLevel != null)
        {
            panel._dogtagLevel.gameObject.SetActive(true);
            panel._dogtagLevel.text = "≥" + AkulaState.Short(min);
        }

        // Count the stash's cards of this kind that carry the balance; ask for any not yet known.
        var cards = PlayerStash().Where(i => i.TemplateId.ToString() == requisite.RequiredItem.TemplateId.ToString()).ToList();
        var qualifying = 0;
        foreach (var card in cards)
        {
            if (AkulaState.Current.Cards.TryGetValue(card.Id, out var view))
            {
                if (view.Balance >= min)
                {
                    qualifying++;
                }
            }
            else
            {
                CardBalances.Request(card);
            }
        }

        var needed = Math.Max(1, requisite.RequiredItemsCount);
        if (panel._count != null)
        {
            panel._count.text = $"{Math.Min(qualifying, needed)}/{needed}";
        }

        var enough = qualifying >= needed;
        panel._yesCheck?.SetActive(enough);
        panel._noCheck?.SetActive(!enough);
    }

    private static void Track(TradingRequisitePanel panel)
    {
        if (!_hooked)
        {
            _hooked = true;
            AkulaState.Changed += () => AkulaPlugin.OnMainThread(() =>
            {
                PrepareAgain();
                RedrawAll();
            });
        }

        Live.RemoveAll(w => !w.TryGetTarget(out var p) || p == null);
        if (!Live.Any(w => w.TryGetTarget(out var p) && p == panel))
        {
            Live.Add(new WeakReference<TradingRequisitePanel>(panel));
        }
    }

    private static void RedrawAll()
    {
        foreach (var w in Live.ToList())
        {
            if (w.TryGetTarget(out var panel) && panel != null && panel.isActiveAndEnabled)
            {
                try
                {
                    Apply(panel);
                }
                catch (Exception ex)
                {
                    AkulaPlugin.Debug($"barter requirement redraw: {ex.Message}");
                }
            }
        }
    }
}

public sealed class BarterRequirementShowPatch : ModulePatch
{
    // 1.2.42: the base UI class has Show overloads too, so name the panel's own (lovedoctor's sixth
    // playtest log: "Ambiguous match", and the panel kept the game's count until it updated).
    protected override MethodBase GetTargetMethod() =>
        AccessTools.DeclaredMethod(typeof(TradingRequisitePanel), nameof(TradingRequisitePanel.Show), new[] { typeof(Requisite), typeof(Assortment) });

    [PatchPostfix]
    public static void Postfix(TradingRequisitePanel __instance)
    {
        try
        {
            BarterRequirement.Apply(__instance);
        }
        catch (Exception ex)
        {
            AkulaPlugin.Debug($"barter requirement: {ex.Message}");
        }
    }
}

/// <summary>1.2.47: after the game picks the cards for an Akula offer, pick the ones the server will take.</summary>
public sealed class BarterPreparePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(Assortment), nameof(Assortment.SelectScheme));

    [PatchPostfix]
    public static void Postfix(Assortment __instance)
    {
        try
        {
            BarterRequirement.PrepareCards(__instance);
        }
        catch (Exception ex)
        {
            AkulaPlugin.Debug($"barter prepare: {ex.Message}");
        }
    }
}

public sealed class BarterRequirementUpdatePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(TradingRequisitePanel), nameof(TradingRequisitePanel.UpdateValues));

    [PatchPostfix]
    public static void Postfix(TradingRequisitePanel __instance)
    {
        try
        {
            BarterRequirement.Apply(__instance);
        }
        catch (Exception ex)
        {
            AkulaPlugin.Debug($"barter requirement: {ex.Message}");
        }
    }
}
