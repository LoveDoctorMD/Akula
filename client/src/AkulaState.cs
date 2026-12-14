using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Akula.Shared;
using EFT;
using EFT.Communications;
using EFT.InventoryLogic;
using EFT.UI;
using Newtonsoft.Json;
using SPT.Common.Http;

namespace Akula.Client;

public sealed class LoanView
{
    [JsonProperty("owed")] public long Owed;
    [JsonProperty("principal")] public long Principal;
    [JsonProperty("rate")] public double Rate;
    [JsonProperty("raidsInDebt")] public int RaidsInDebt;
    [JsonProperty("dueIn")] public int DueIn;
    [JsonProperty("overdue")] public bool Overdue;
    [JsonProperty("interestDue")] public long InterestDue;
}

public sealed class CardView
{
    [JsonProperty("balance")] public long Balance;
    [JsonProperty("drained")] public bool Drained;
}

public sealed class StateSnapshot
{
    [JsonProperty("enabled")] public bool Enabled;
    [JsonProperty("ownedTier")] public int OwnedTier;
    [JsonProperty("cardId")] public string CardId;
    [JsonProperty("cardTier")] public int CardTier;
    [JsonProperty("cardMailed")] public bool CardMailed;
    /// <summary>1.2.61: the running Proof of Loyalty chain, quest id to the server's status (0: no entry).</summary>
    [JsonProperty("proofChain")] public Dictionary<string, int> ProofChain = new Dictionary<string, int>();
    [JsonProperty("balance")] public long Balance;
    [JsonProperty("capacity")] public long Capacity;
    [JsonProperty("locked")] public bool Locked;
    [JsonProperty("cut")] public double Cut;
    [JsonProperty("interest")] public double Interest;
    [JsonProperty("loanCap")] public long LoanCap;
    [JsonProperty("canBorrow")] public bool CanBorrow;
    [JsonProperty("borrowBlock")] public string BorrowBlock;
    [JsonProperty("loan")] public LoanView Loan;
    [JsonProperty("cards")] public Dictionary<string, CardView> Cards = new Dictionary<string, CardView>();
    [JsonProperty("objectives")] public Dictionary<string, double> Objectives = new Dictionary<string, double>();
    /// <summary>1.2.33: objectives of active quests that are met (by condition id).</summary>
    [JsonProperty("done")] public List<string> Done = new List<string>();
    [JsonProperty("atmMaps")] public List<string> AtmMaps = new List<string>();
    [JsonProperty("swipeSeconds")] public double SwipeSeconds = AkulaIds.SwipeSeconds;
    [JsonProperty("repairSeconds")] public double RepairSeconds = AkulaIds.RepairSeconds;
    [JsonProperty("collectors")] public bool Collectors;
    [JsonProperty("foreignCards")] public List<string> ForeignCards = new List<string>();
}

public sealed class SwipeResult
{
    [JsonProperty("result")] public string Result = "offline";
    [JsonProperty("moved")] public long Moved;
    [JsonProperty("remaining")] public long Remaining;
    [JsonProperty("balance")] public long Balance;
    [JsonProperty("capacity")] public long Capacity;
}

public sealed class RepairResult
{
    [JsonProperty("result")] public string Result = "offline";
    [JsonProperty("repairs")] public int Repairs;
    [JsonProperty("maps")] public int Maps;
}

/// <summary>
/// The client's copy of the ledger. The server is the authority; this cache only
/// feeds the UI and the quest progress bars, and is refreshed at natural moments
/// (menu, trader screen, raid start, after every transaction).
/// </summary>
public static class AkulaState
{
    private static readonly HashSet<string> Personal = new HashSet<string>(AkulaIds.PersonalCards);
    private static readonly HashSet<string> Looted = new HashSet<string>(AkulaIds.LootedCards.Concat(AkulaIds.NamedCards).Concat(AkulaIds.DrainedCards));

    public static StateSnapshot Current { get; private set; } = new StateSnapshot();

    public static event Action Changed;

    private static bool _loaded;

    /// <summary>
    /// 1.2.33 (lovedoctor: no popup when "survive and extract" completed): Akula counts his
    /// objectives on the server, mostly when a raid ends, so the game never announces them.
    /// Every objective met since the last look gets the game's own quest notification. The
    /// first look after the game starts only learns what is already met.
    /// </summary>
    private static void AnnounceMetObjectives(StateSnapshot snapshot)
    {
        if (!_loaded || snapshot.Done == null)
        {
            return;
        }

        var before = new HashSet<string>(Current.Done ?? new List<string>());
        var now = new HashSet<string>(snapshot.Done);
        foreach (var condId in snapshot.Done.Where(c => !before.Contains(c)))
        {
            // 1.2.37 (lovedoctor's fifth playtest): an objective that finishes its task gets the game's
            // own "task complete" popup; only objectives that leave more to do get Akula's.
            if (Quests.AkulaConnections.FinishesTask(condId, now))
            {
                AkulaPlugin.Debug($"objective met (task complete): {condId}");
                continue;
            }

            var text = string.Format("akula_objective_done".Localized(), condId.Localized());
            AkulaPlugin.Debug($"objective met: {condId}");
            AkulaPlugin.OnMainThread(() =>
                NotificationManager.DisplayMessageNotification(text, ENotificationDurationType.Long, ENotificationIconType.Quest));
        }
    }

    /// <summary>
    /// 1.2.59 (lovedoctor, final test: the Great White buyback appeared on Akula's screen only after the
    /// store was refreshed): the counter's card offers follow the account (a card lost, mailed,
    /// bought back, bound), but the game keeps the stock it last fetched. When the account's card
    /// changes, have the game fetch Akula's stock again.
    /// </summary>
    private static void RefreshCounter()
    {
        try
        {
            var trader = SPT.Reflection.Utils.PatchConstants.BackEndSession?.Traders?.FirstOrDefault(t => t.Id == AkulaIds.Trader);
            if (trader == null)
            {
                return;
            }

            trader.ResetAssortmentTimeout();
            _ = trader.RefreshAssortment(false, true);
            AkulaPlugin.Debug("account card changed: Akula's stock fetched again");
        }
        catch (Exception ex)
        {
            AkulaPlugin.Debug($"counter refresh: {ex.Message}");
        }
    }

    private static bool _refreshing;
    private static bool _refreshQueued;
    private static readonly Dictionary<string, string> WantedCards = new Dictionary<string, string>();

    public static bool IsPersonal(Item item) => item != null && Personal.Contains(item.TemplateId.ToString());
    public static bool IsPersonalTpl(string tpl) => Personal.Contains(tpl);
    public static bool IsLooted(Item item) => item != null && Looted.Contains(item.TemplateId.ToString());

    public static int PersonalTier(Item item) => Array.IndexOf(AkulaIds.PersonalCards, item.TemplateId.ToString()) + 1;

    /// <summary>The player's own, bound personal card.</summary>
    public static bool IsOwnCard(Item item) => IsPersonal(item) && item.Id == Current.CardId;

    public static bool IsForeignCard(Item item)
    {
        if (!IsPersonal(item) || item.Id == Current.CardId)
        {
            return false;
        }

        if (Current.ForeignCards.Contains(item.Id))
        {
            return true;
        }

        // 1.2.37 (lovedoctor's fifth playtest: a card bought back, and the Hammerhead from Open Water,
        // read "Not your account" with no balance until the menus were flipped): a personal card
        // the ledger has not been asked about since it reached the stash is not called anyone
        // else's. Ask now; the cells and the status redraw when the answer comes.
        if (!IsChecked(item))
        {
            return false;
        }

        return Current.CardId != null && !IsEarnedUnbound(item) && !IsMailedHome(item);
    }

    /// <summary>
    /// 1.2.53 (lovedoctor, Test 8.5: the card sent home through a transit read "Not your account" until
    /// the menus were flipped): the ledger was asked while the card still sat in the mail window,
    /// before it moved into the stash, so the server had nothing to rebind yet. While the account
    /// says its card is out in the mail, a personal card of that tier is not called anyone else's;
    /// ask again (at most every few seconds) until the server binds it.
    /// </summary>
    /// <summary>1.2.56: a personal card of the mailed card's tier that the server has not bound yet (no refresh asked).</summary>
    /// 1.2.59 (lovedoctor, final test: the Great White from Apex showed no balance until the menus were
    /// flipped): the same wait for a card of a higher tier the account has earned (a band's reward,
    /// a card bought back at the counter), which the server binds on its next look.
    public static bool AwaitingBind(Item item)
    {
        if (!IsPersonal(item) || item.Id == Current.CardId || Current.ForeignCards.Contains(item.Id))
        {
            return false;
        }

        var tier = PersonalTier(item);
        return (Current.CardMailed && tier == Current.CardTier) || (tier > Current.CardTier && tier <= Current.OwnedTier);
    }

    public static bool IsMailedHome(Item item)
    {
        if (!Current.CardMailed || !IsPersonal(item) || PersonalTier(item) != Current.CardTier)
        {
            return false;
        }

        if (!InRaid && DateTime.UtcNow - _earnedRefreshAt > TimeSpan.FromSeconds(5))
        {
            _earnedRefreshAt = DateTime.UtcNow;
            _ = Refresh(false);
        }

        return true;
    }

    private static readonly HashSet<string> CheckedCards = new HashSet<string>();
    private static readonly HashSet<string> CheckingCards = new HashSet<string>();

    /// <summary>
    /// True once a ledger answer has come back after this personal card was first seen. The first
    /// look at an unseen card asks for one (requests in flight coalesce in Refresh).
    /// </summary>
    public static bool IsChecked(Item item)
    {
        if (item == null || item.Id == Current.CardId || Current.ForeignCards.Contains(item.Id))
        {
            return true;
        }

        lock (CheckedCards)
        {
            if (CheckedCards.Contains(item.Id))
            {
                return true;
            }

            if (!CheckingCards.Add(item.Id))
            {
                return false; // already asked; a request in flight answers it
            }
        }

        _ = Refresh(InRaid);
        return false;
    }

    private static DateTime _earnedRefreshAt = DateTime.MinValue;

    /// <summary>
    /// 1.2.35 (lovedoctor: the Hammerhead from Open Water read "Not your account" while the Minnow
    /// stayed active): a card of a higher tier the account has earned, not yet bound because the
    /// ledger was read before it reached the stash. The server binds it on the next look, so ask
    /// for one (at most every few seconds) and do not call it someone else's meanwhile.
    /// </summary>
    public static bool IsEarnedUnbound(Item item)
    {
        if (!IsPersonal(item) || item.Id == Current.CardId || Current.ForeignCards.Contains(item.Id))
        {
            return false;
        }

        var tier = PersonalTier(item);
        if (tier <= Current.CardTier || tier > Current.OwnedTier)
        {
            return false;
        }

        if (!InRaid && DateTime.UtcNow - _earnedRefreshAt > TimeSpan.FromSeconds(5))
        {
            _earnedRefreshAt = DateTime.UtcNow;
            _ = Refresh(false);
        }

        return true;
    }

    /// <summary>Fetch fresh state. Concurrent calls coalesce into one follow-up request.</summary>
    public static async Task Refresh(bool inRaid, IEnumerable<Item> knownCards = null)
    {
        // 1.2.24: cards asked about while a request is in flight wait for the follow-up
        // request instead of being forgotten.
        if (knownCards != null)
        {
            lock (WantedCards)
            {
                foreach (var card in knownCards.Where(IsLooted))
                {
                    WantedCards[card.Id] = card.TemplateId.ToString();
                }
            }
        }

        if (_refreshing)
        {
            _refreshQueued = true;
            return;
        }

        _refreshing = true;
        try
        {
            do
            {
                _refreshQueued = false;
                List<string> checking;
                lock (CheckedCards)
                {
                    checking = CheckingCards.ToList();
                    CheckingCards.Clear();
                }

                Dictionary<string, string> cards;
                lock (WantedCards)
                {
                    cards = new Dictionary<string, string>(WantedCards);
                    WantedCards.Clear();
                }

                var body = JsonConvert.SerializeObject(new { inRaid, cards });
                var json = await RequestHandler.PostJsonAsync("/akula/state", body);
                var snapshot = string.IsNullOrEmpty(json) ? null : JsonConvert.DeserializeObject<StateSnapshot>(json);
                if (snapshot != null)
                {
                    // Keep balances already looked up for cards this request did not ask about.
                    foreach (var pair in Current.Cards)
                    {
                        if (!snapshot.Cards.ContainsKey(pair.Key))
                        {
                            snapshot.Cards[pair.Key] = pair.Value;
                        }
                    }

                    AnnounceMetObjectives(snapshot);
                    var counterChanged = _loaded && !inRaid &&
                        (snapshot.CardId != Current.CardId || snapshot.CardTier != Current.CardTier ||
                         snapshot.OwnedTier != Current.OwnedTier || snapshot.CardMailed != Current.CardMailed);
                    Current = snapshot;
                    if (counterChanged)
                    {
                        AkulaPlugin.OnMainThread(RefreshCounter);
                    }

                    if (!inRaid && snapshot.ProofChain != null && snapshot.ProofChain.Count > 0)
                    {
                        AkulaPlugin.OnMainThread(Quests.ProofReset.Apply);
                    }
                    _loaded = true;
                    lock (CheckedCards)
                    {
                        CheckedCards.UnionWith(checking);
                    }

                    Changed?.Invoke();
                }
            }
            while (_refreshQueued);
        }
        catch (Exception ex)
        {
            AkulaPlugin.Log.LogWarning($"Could not reach Akula's ledger: {ex.Message}");
        }
        finally
        {
            _refreshing = false;
        }
    }

    public static async Task<SwipeResult> Swipe(IEnumerable<string> personalIds, Item card, string location, string atm)
    {
        try
        {
            var body = JsonConvert.SerializeObject(new
            {
                personal = personalIds.ToList(),
                card = card.Id,
                tpl = card.TemplateId.ToString(),
                location,
                atm
            });
            var json = await RequestHandler.PostJsonAsync("/akula/swipe", body);
            var result = string.IsNullOrEmpty(json) ? null : JsonConvert.DeserializeObject<SwipeResult>(json);
            if (result != null)
            {
                Current.Balance = result.Balance;

                // 1.2.50 (lovedoctor, Test 8: a declined swipe showed his 2.1M Tiger card at 0 until the
                // menu): only a swipe that read the card says what is left on it. A decline sends no
                // card balance, and its default 0 used to overwrite the real one.
                var read = result.Result == "ok" || result.Result == "partial" || result.Result == "empty";
                if (read && Current.Cards.TryGetValue(card.Id, out var view))
                {
                    view.Balance = result.Remaining;
                }
                else if (read)
                {
                    Current.Cards[card.Id] = new CardView { Balance = result.Remaining };
                }

                Changed?.Invoke();

                // 1.2.30 (lovedoctor's Open Water swipe): the swipe moves objectives on the server
                // (swipe_repaired, swipe_amount...), but the reply carries only balances, so the
                // task waited for the next card lookup to tick. Fetch the objectives now.
                if (result.Moved > 0)
                {
                    _ = Refresh(true);
                }
            }

            return result ?? new SwipeResult();
        }
        catch (Exception ex)
        {
            AkulaPlugin.Log.LogWarning($"Swipe request failed: {ex.Message}");
            return new SwipeResult();
        }
    }

    public static async Task<RepairResult> Repair(string location, string atm, string raid = null, float[] pos = null)
    {
        try
        {
            var json = await RequestHandler.PostJsonAsync("/akula/repair", JsonConvert.SerializeObject(new { location, atm, raid, pos }));
            return string.IsNullOrEmpty(json) ? new RepairResult() : JsonConvert.DeserializeObject<RepairResult>(json);
        }
        catch (Exception ex)
        {
            AkulaPlugin.Log.LogWarning($"Repair report failed: {ex.Message}");
            return new RepairResult();
        }
    }

    /// <summary>True in a raid, false in the menu and the hideout.</summary>
    public static bool InRaid => Comfort.Common.Singleton<GameWorld>.Instantiated && !(Comfort.Common.Singleton<GameWorld>.Instance is HideoutGameWorld);

    public static bool IsAtmMap(string locationId)
    {
        var maps = Current.AtmMaps;
        if (maps == null || maps.Count == 0)
        {
            return false;
        }

        return maps.Contains("*") || maps.Any(m => string.Equals(m, locationId, StringComparison.OrdinalIgnoreCase));
    }

    // Formatting -----------------------------------------------------------------------------

    /// <summary>"1,250,000 ₽" with the game's own grouping style.</summary>
    public static string Money(long amount) => amount.FormatSeparate() + " ₽";

    /// <summary>Compact form for grid cells, as money stacks are shown: 1.2M, 450K.</summary>
    public static string Short(long amount)
    {
        if (amount >= 1_000_000)
        {
            return (amount / 1_000_000d).ToString(amount % 1_000_000 == 0 ? "0" : "0.0", CultureInfo.InvariantCulture) + "M";
        }

        if (amount >= 1_000)
        {
            return (amount / 1_000d).ToString(amount % 1_000 == 0 ? "0" : "0.#", CultureInfo.InvariantCulture) + "K";
        }

        return amount.ToString(CultureInfo.InvariantCulture);
    }

    public static string Percent(double rate) =>
        (rate * 100).ToString("0.#", CultureInfo.InvariantCulture) + "%";
}
