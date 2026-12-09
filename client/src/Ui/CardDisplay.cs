using System;
using System.Collections.Generic;
using System.Reflection;
using Akula.Shared;
using EFT;
using EFT.InventoryLogic;
using EFT.UI.DragAndDrop;
using HarmonyLib;
using SPT.Reflection.Patching;

namespace Akula.Client.Ui;

/// <summary>Our own attribute ids, for rows that have no vanilla equivalent.</summary>
public enum EAkulaAttribute
{
    AkulaCapacity = 9100,
    AkulaCut,
    AkulaInterest,
    AkulaCreditLimit,
    AkulaOwed,
    AkulaDue
}

/// <summary>Inspect-window rows for Akula's cards, read live from the ledger.</summary>
public sealed class CardAttributesPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(ItemFactory), nameof(ItemFactory.CreateItem), new[] { typeof(string), typeof(string), typeof(UnparsedData) });

    [PatchPostfix]
    public static void Postfix(Item __result)
    {
        try
        {
            if (AkulaState.IsPersonal(__result))
            {
                AddPersonal(__result);
            }
            else if (AkulaState.IsLooted(__result))
            {
                AddLooted(__result);
            }
        }
        catch (Exception ex)
        {
            AkulaPlugin.Debug($"card attributes: {ex.Message}");
        }
    }

    private static ItemAttribute Row(Enum id, string nameKey, Func<string> value) => new ItemAttribute(id)
    {
        Name = nameKey,
        DisplayNameFunc = () => nameKey.Localized(),
        StringValue = value,
        FullStringValue = value,
        DisplayType = () => EItemAttributeDisplayType.Compact,
        LabelVariations = EItemAttributeLabelVariations.None
    };

    private static void AddPersonal(Item item)
    {
        var tier = AkulaState.PersonalTier(item);
        var rows = new List<ItemAttribute>
        {
            Row(EItemAttributeId.Status, "akula_attr_status", () =>
            {
                if (AkulaState.IsForeignCard(item))
                {
                    return "akula_status_foreign".Localized();
                }

                return (AkulaState.Current.Locked ? "akula_status_locked" : "akula_status_active").Localized();
            }),
            Row(EItemAttributeId.MoneySum, "akula_attr_balance", () =>
                AkulaState.IsOwnCard(item) ? AkulaState.Money(AkulaState.Current.Balance) : "NOTHING".Localized()),
            Row(EAkulaAttribute.AkulaCapacity, "akula_attr_capacity", () =>
                AkulaState.IsOwnCard(item) && AkulaState.Current.Capacity > 0
                    ? AkulaState.Money(AkulaState.Current.Capacity)
                    : AkulaState.Money(AkulaIds.TierSlots[Math.Max(0, tier - 1)] * 1_000_000L)),
            Row(EAkulaAttribute.AkulaCut, "akula_attr_cut", () => AkulaState.Percent(AkulaIds.TierCut[Math.Max(0, tier - 1)])),
            Row(EAkulaAttribute.AkulaInterest, "akula_attr_interest", () => AkulaState.Percent(AkulaIds.TierInterest[Math.Max(0, tier - 1)])),
            Row(EAkulaAttribute.AkulaCreditLimit, "akula_attr_loan_cap", () =>
                AkulaState.IsOwnCard(item) && AkulaState.Current.LoanCap > 0
                    ? AkulaState.Money(AkulaState.Current.LoanCap)
                    : AkulaState.Money(AkulaIds.TierLoanCap[Math.Max(0, tier - 1)])),
            Row(EAkulaAttribute.AkulaOwed, "akula_attr_owed", () =>
                AkulaState.IsOwnCard(item) && AkulaState.Current.Loan != null ? AkulaState.Money(AkulaState.Current.Loan.Owed) : "NOTHING".Localized()),
            Row(EAkulaAttribute.AkulaDue, "akula_attr_due", () =>
            {
                var loan = AkulaState.IsOwnCard(item) ? AkulaState.Current.Loan : null;
                if (loan == null)
                {
                    // The game's own empty value ("-"), as its other inspect rows show it.
                    return "NOTHING".Localized();
                }

                if (loan.Overdue)
                {
                    return "akula_attr_overdue".Localized();
                }

                return loan.DueIn <= 1
                    ? "akula_attr_due_now".Localized()
                    : string.Format("akula_attr_due_in".Localized(), loan.DueIn);
            })
        };

        item.Attributes.AddRange(rows);
    }

    private static void AddLooted(Item item)
    {
        var row = Row(EItemAttributeId.MoneySum, "akula_attr_card_balance", () =>
        {
            // 1.2.47 (lovedoctor, Test 7): the icon of a barter requirement is a stand-in card the
            // deal screen made up. It has no balance; say what the barter wants instead (asking
            // the ledger about it used to show "?" and then a made-up balance).
            if (BarterRequirement.RequiredMin(item.Id, out var min))
            {
                return min > 0 ? "≥ " + AkulaState.Money(min) : "akula_attr_card_required_any".Localized();
            }

            if (AkulaState.Current.Cards.TryGetValue(item.Id, out var view))
            {
                return view.Drained && view.Balance <= 0 ? "akula_attr_card_drained".Localized() : AkulaState.Money(view.Balance);
            }

            CardBalances.Request(item);
            return "?";
        });
        row.DisplayNameFunc = () => (BarterRequirement.RequiredMin(item.Id, out _) ? "akula_attr_card_required" : "akula_attr_card_balance").Localized();
        item.Attributes.Add(row);
    }
}

/// <summary>
/// The personal card shows its balance in the corner of its cell, the way a
/// stack of money shows its count. Looted cards do the same once known.
/// </summary>
public sealed class CardCellPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(GridItemView), nameof(GridItemView.SetCountValue));

    [PatchPostfix]
    public static void Postfix(GridItemView __instance)
    {
        Draw(__instance);
        BarterRequirement.NoteViewType(__instance);
    }

    /// <summary>Writes a card's balance into its cell (also used by the trader screen's own cells).</summary>
    public static void Draw(GridItemView __instance)
    {
        try
        {
            var item = __instance.Item;
            if (AkulaState.IsPersonal(item) && !AkulaState.IsChecked(item))
            {
                // 1.2.37: a personal card new to the stash (bought, from the mail, a quest reward)
                // shows its balance as soon as the ledger has bound it, without leaving the screen.
                CardBalances.Watch(__instance);
            }
            else if (AkulaState.IsOwnCard(item))
            {
                var color = AkulaState.Current.Locked ? "#c40000" : GridItemView.GetStackColor(item);
                __instance.SetItemValue(GridItemView.EItemValueFormat.OneValue, true, color, AkulaState.Short(AkulaState.Current.Balance));
            }
            else if (AkulaState.AwaitingBind(item))
            {
                // 1.2.56 (lovedoctor, Test 10: the card taken from the BTR mail showed no balance until the
                // menus were flipped): it was checked while still in the mail window, so it counted as
                // checked once in the stash and nothing waited for the server to bind it. Keep asking.
                CardBalances.WatchBind(__instance);
            }
            else if (AkulaState.IsLooted(item))
            {
                if (AkulaState.Current.Cards.TryGetValue(item.Id, out var view))
                {
                    __instance.SetItemValue(GridItemView.EItemValueFormat.OneValue, true, GridItemView.GetStackColor(item), AkulaState.Short(view.Balance));
                }
                else
                {
                    // 1.2.24: ask for the balance as soon as the card is on screen (a body, a
                    // jacket, the stash), so it is known before the player inspects it, and
                    // redraw this cell when the answer comes.
                    CardBalances.Watch(__instance);
                    CardBalances.Request(item);
                }
            }
        }
        catch (Exception ex)
        {
            AkulaPlugin.Debug($"card cell: {ex.Message}");
        }
    }
}

/// <summary>
/// 1.2.47 (lovedoctor, Test 7: on any trader screen the cards' balances vanished and only the
/// found-in-raid mark showed): the trader screen draws the stash with its own cell type, whose
/// SetCountValue does not run the base one. Same balance label there.
/// </summary>
public sealed class TradingCardCellPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.DeclaredMethod(typeof(TradingItemView), nameof(TradingItemView.SetCountValue));

    [PatchPostfix]
    public static void Postfix(TradingItemView __instance)
    {
        CardCellPatch.Draw(__instance);
        BarterRequirement.TrackCardView(__instance);
    }
}

/// <summary>
/// Balance lookups for looted cards the player sees or inspects. Before 1.2.24 a card asked
/// only when inspected, showed "?" until the answer came, a second card inside the 2-second
/// throttle was dropped, and nothing redrew the cell (lovedoctor: the balance appeared only after
/// moving the card). Now every card on screen asks once, lookups queue in AkulaState instead of
/// being dropped, and waiting cells redraw when the ledger answers.
/// </summary>
public static class CardBalances
{
    private static readonly Dictionary<string, float> Asked = new Dictionary<string, float>();
    private static readonly List<WeakReference<GridItemView>> Waiting = new List<WeakReference<GridItemView>>();
    private static bool _hooked;

    public static void Request(Item item)
    {
        if (item == null || AkulaState.Current.Cards.ContainsKey(item.Id) || BarterRequirement.RequiredMin(item.Id, out _))
        {
            return;
        }

        // One lookup per card every few seconds; the server answers the first one.
        var now = UnityEngine.Time.realtimeSinceStartup;
        if (Asked.TryGetValue(item.Id, out var at) && now - at < 5f)
        {
            return;
        }

        Asked[item.Id] = now;
        _ = AkulaState.Refresh(AkulaState.InRaid, new[] { item });
    }

    public static void Watch(GridItemView view)
    {
        if (!_hooked)
        {
            _hooked = true;
            AkulaState.Changed += () => AkulaPlugin.OnMainThread(Redraw);
        }

        foreach (var w in Waiting)
        {
            if (w.TryGetTarget(out var existing) && existing == view)
            {
                return;
            }
        }

        Waiting.Add(new WeakReference<GridItemView>(view));
    }

    private static float _bindRetryAt;
    private static int _bindTries;

    /// <summary>1.2.56: watch a cell whose card waits for the server to bind it, and ask the ledger again for a while.</summary>
    public static void WatchBind(GridItemView view)
    {
        Watch(view);
        if (_bindTries <= 0)
        {
            _bindTries = 10;
            _bindRetryAt = 0f;
        }
    }

    /// <summary>Out of raid, from AkulaPlugin.Update: one ledger refresh every 3 seconds while a card waits to be bound.</summary>
    public static void Tick()
    {
        var now = UnityEngine.Time.realtimeSinceStartup;
        if (_bindTries <= 0 || now < _bindRetryAt)
        {
            return;
        }

        _bindRetryAt = now + 3f;
        _bindTries--;
        _ = AkulaState.Refresh(false);
    }

    private static void Redraw()
    {
        var views = new List<GridItemView>();
        Waiting.RemoveAll(w =>
        {
            // Unity's == null also catches views that were destroyed or pooled away.
            if (!w.TryGetTarget(out var v) || v == null || v.Item == null)
            {
                return true;
            }

            var ready = AkulaState.IsPersonal(v.Item)
                ? AkulaState.IsChecked(v.Item) && !AkulaState.AwaitingBind(v.Item)
                : AkulaState.Current.Cards.ContainsKey(v.Item.Id);
            if (!ready)
            {
                return false;
            }

            views.Add(v);
            return true;
        });

        foreach (var v in views)
        {
            try
            {
                v.SetCountValue();
            }
            catch (Exception ex)
            {
                AkulaPlugin.Debug($"card redraw: {ex.Message}");
            }
        }
    }
}
