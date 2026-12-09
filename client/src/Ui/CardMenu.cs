using System;
using System.Reflection;
using Akula.Shared;
using Comfort.Common;
using EFT;
using EFT.Communications;
using EFT.InventoryLogic;
using EFT.Trading;
using EFT.UI;
using HarmonyLib;
using SPT.Reflection.Patching;
using SPT.Reflection.Utils;
using UnityEngine;

namespace Akula.Client.Ui;

/// <summary>
/// Right-clicking the personal card on Akula's trader screen offers his
/// services: launder, borrow, repay. Each opens the game's own amount slider,
/// then its own confirmation window, then goes through the normal transaction
/// pipeline so roubles and standing update exactly like a trade.
/// </summary>
public sealed class CardMenuPatch : ModulePatch
{
    private static FieldInfo _traderField;

    protected override MethodBase GetTargetMethod()
    {
        _traderField = AccessTools.Field(typeof(ItemUiContext), "_trader");
        return AccessTools.Method(typeof(ItemUiContext), nameof(ItemUiContext.GetItemContextInteractions));
    }

    [PatchPostfix]
    public static void Postfix(ItemUiContext __instance, ItemContext itemContext, ContextInteractions<EItemInfoButton> __result)
    {
        try
        {
            if (__result == null || itemContext?.Item == null || AkulaState.InRaid)
            {
                return;
            }

            if (itemContext.ViewType != EItemViewType.TradingPlayer || !AkulaState.IsOwnCard(itemContext.Item))
            {
                return;
            }

            var trader = _traderField?.GetValue(__instance) as Trader;
            if (trader == null || trader.Id != AkulaIds.Trader)
            {
                return;
            }

            var state = AkulaState.Current;
            __result.method_2("akula_launder", "akula_ctx_launder".Localized(), () => CardServices.Launder(__instance));
            if (state.Loan == null)
            {
                __result.method_2("akula_borrow", "akula_ctx_borrow".Localized(), () => CardServices.Borrow(__instance));
            }
            else
            {
                __result.method_2("akula_repay", "akula_ctx_repay".Localized(), () => CardServices.Repay(__instance));
            }
        }
        catch (Exception ex)
        {
            AkulaPlugin.Log.LogWarning($"Card menu: {ex.Message}");
        }
    }
}

public static class CardServices
{
    private sealed class AmountOperation
    {
        public string Action;
        public long amount;

        public AmountOperation(string action, long value)
        {
            Action = action;
            amount = value;
        }
    }

    public static void Launder(ItemUiContext ui)
    {
        var s = AkulaState.Current;
        if (s.Locked)
        {
            Warn("akula_err_locked");
            return;
        }

        if (s.Balance <= 0)
        {
            Warn("akula_err_no_balance");
            return;
        }

        AskAmount(ui, "akula_dlg_launder_title", s.Balance, s.Balance, amount => LaunderAmount(ui, amount));
    }

    /// <summary>Launder a chosen amount: the confirmation window, then the transaction.</summary>
    public static void LaunderAmount(ItemUiContext ui, long amount)
    {
        var s = AkulaState.Current;
        amount = Math.Min(amount, s.Balance);
        if (amount <= 0)
        {
            Warn("akula_err_no_balance");
            return;
        }

        var kept = (long)Math.Ceiling(amount * s.Cut);
        var clean = amount - kept;
        var text = string.Format("akula_dlg_launder_confirm".Localized(),
            AkulaState.Money(amount), (s.Cut * 100).ToString("0"), AkulaState.Money(kept), AkulaState.Money(clean));
        Confirm(ui, "akula_dlg_launder_title", text, () =>
            Send("AkulaLaunder", amount, () => Done(string.Format("akula_laundered".Localized(), AkulaState.Money(amount), AkulaState.Money(clean)))));
    }

    public static void Borrow(ItemUiContext ui)
    {
        var s = AkulaState.Current;
        if (!s.CanBorrow)
        {
            Warn(s.BorrowBlock ?? "akula_err_generic");
            return;
        }

        AskAmount(ui, "akula_dlg_borrow_title", s.LoanCap, s.LoanCap, amount => BorrowAmount(ui, amount));
    }

    public static void BorrowAmount(ItemUiContext ui, long amount)
    {
        var s = AkulaState.Current;
        if (!s.CanBorrow)
        {
            Warn(s.BorrowBlock ?? "akula_err_generic");
            return;
        }

        amount = Math.Min(amount, s.LoanCap);
        if (amount <= 0)
        {
            Warn("akula_err_over_cap");
            return;
        }

        var text = string.Format("akula_dlg_borrow_confirm".Localized(),
            AkulaState.Money(amount), (s.Interest * 100).ToString("0.#"), AkulaIds.DueRaids);
        Confirm(ui, "akula_dlg_borrow_title", text, () =>
            Send("AkulaBorrow", amount, () => Done(string.Format("akula_borrowed".Localized(), AkulaState.Money(amount)))));
    }

    public static void Repay(ItemUiContext ui)
    {
        var s = AkulaState.Current;
        if (s.Loan == null)
        {
            Warn("akula_err_no_loan");
            return;
        }

        var owed = s.Loan.Owed;
        AskAmount(ui, "akula_dlg_repay_title", owed, owed, amount => RepayAmount(ui, amount));
    }

    public static void RepayAmount(ItemUiContext ui, long amount)
    {
        var s = AkulaState.Current;
        if (s.Loan == null)
        {
            Warn("akula_err_no_loan");
            return;
        }

        var owed = s.Loan.Owed;
        amount = Math.Min(amount, owed);
        if (amount <= 0)
        {
            Warn("akula_err_no_loan");
            return;
        }

        var text = string.Format("akula_dlg_repay_confirm".Localized(), AkulaState.Money(amount), AkulaState.Money(Math.Max(0, owed - amount)));
        Confirm(ui, "akula_dlg_repay_title", text, () =>
            Send("AkulaRepay", amount, () => Done(string.Format("akula_repaid".Localized(), AkulaState.Money(amount)))));
    }

    /// <summary>Most positions the amount slider may have.</summary>
    private const int MaxSteps = 50;

    /// <summary>
    /// The game's own split slider, reused as an amount picker. It builds one notch object per
    /// position, so a slider straight over a rouble balance (hundreds of thousands of positions)
    /// hung the game (1.1.6). The slider now moves in round steps (1, 2 or 5 × 10ⁿ roubles), at most
    /// <see cref="MaxSteps"/> of them; the last step is the full amount.
    /// </summary>
    private static void AskAmount(ItemUiContext ui, string titleKey, long max, long start, Action<long> accept)
    {
        max = Math.Max(1, max);
        var step = Step(max);
        var steps = (int)Math.Max(1, (max + step - 1) / step);
        var at = (int)Math.Min(steps, Math.Max(1, (start + step - 1) / step));
        var title = titleKey.Localized().ToUpper() + (step > 1 ? $"  (× {AkulaState.Money(step)})" : "");
        var dialog = ui.SplitDialog;
        dialog.Show(title, 1, steps, 1, steps, at, Input.mousePosition,
            value =>
            {
                dialog.Hide();
                if (value > 0)
                {
                    accept(Math.Min(max, value * step));
                }
            },
            () => dialog.Hide(),
            SplitDialog.ESplitDialogType.Int);
    }

    private static long Step(long max)
    {
        for (long magnitude = 1; ; magnitude *= 10)
        {
            foreach (var m in new long[] { 1, 2, 5 })
            {
                var step = m * magnitude;
                if ((max + step - 1) / step <= MaxSteps)
                {
                    return step;
                }
            }
        }
    }

    private static void Confirm(ItemUiContext ui, string titleKey, string text, Action accept)
    {
        ui.ShowMessageWindow(text, accept, () => { }, titleKey.Localized());
    }

    private static void Send(string action, long amount, Action onSuccess)
    {
        var session = PatchConstants.BackEndSession;
        if (session == null)
        {
            Warn("akula_err_generic");
            return;
        }

        session.SendOperationRightNow(new AmountOperation(action, amount), result =>
        {
            if (result.Succeed)
            {
                onSuccess();
            }
            else
            {
                Singleton<GUISounds>.Instance?.PlayUISound(EUISoundType.ErrorMessage);
            }

            _ = AkulaState.Refresh(false);
        });
    }

    private static void Done(string text)
    {
        Singleton<GUISounds>.Instance?.PlayUISound(EUISoundType.TradeOperationComplete);
        NotificationManager.DisplayMessageNotification(text, ENotificationDurationType.Default, ENotificationIconType.RagFair);
    }

    private static void Warn(string key)
    {
        Singleton<GUISounds>.Instance?.PlayUISound(EUISoundType.ErrorMessage);
        NotificationManager.DisplayWarningNotification(key.Localized());
    }
}
