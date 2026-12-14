using SPTarkov.Server.Core.Helpers.Quest;
using SPTarkov.Server.Core.Models.Eft.Trade;
using System.Collections.Concurrent;
using System.Globalization;

namespace Akula.Server.Services;

/// <summary>
/// Akula's ledger: personal cards, looted card balances, swipes, washing,
/// loans, the raid-counted debt clock, and the custom quest objectives.
/// Every rule here comes from the Ledger (docs/design); numbers come from
/// db/akula_data.json so nothing is hardcoded twice.
/// </summary>
[Injectable(InjectionType.Singleton)]
public sealed class AkulaService(
    ISptLogger<AkulaService> logger,
    AccountStore accounts,
    ProfileHelper profileHelper,
    SaveServer saveServer,
    TraderHelper traderHelper,
    MailSendService mailSendService,
    PaymentService paymentService,
    InventoryHelper inventoryHelper,
    LocaleService localeService,
    HttpResponseUtil httpResponseUtil,
    TemplateTable templateTable,
    JsonUtil jsonUtil,
    QuestHelper questHelper)
{
    /// <summary>Set by the loader; the Harmony patches reach the service through this.</summary>
    public static AkulaService? Instance { get; private set; }

    public AkulaData Data { get; private set; } = new();
    public AkulaConfig Config { get; private set; } = new();

    private MongoId _trader;
    private readonly HashSet<string> _personal = new();
    private readonly Dictionary<string, int> _personalTier = new();
    private readonly Dictionary<string, int> _lootedTier = new();
    private readonly Dictionary<string, NamedDef> _namedByTpl = new();
    private readonly Dictionary<string, NamedDef> _namedByDrained = new();
    private readonly HashSet<string> _proofQuests = new();
    private readonly Dictionary<string, RepeatableDef> _repeatables = new();
    private Func<HashSet<string>>? _botRoles;

    /// <summary>The trader's own assort (not a per-player copy); restore prices are written here too.</summary>
    public TraderAssort? BaseAssort { get; set; }

    /// <summary>Cards generated on bots this session and not yet carried out of a raid.</summary>
    private readonly ConcurrentDictionary<string, CardRecord> _pending = new();

    private readonly object _gate = new();
    private long _stackMax = 1_000_000;

    // ----------------------------------------------------------------------------------------
    // Setup
    // ----------------------------------------------------------------------------------------

    public void Initialise(AkulaData data, AkulaConfig config, Func<HashSet<string>> knownBotRoles)
    {
        Data = data;
        Config = config;
        _trader = new MongoId(data.TraderId);
        // 1.2.67: lets the account store tell a profile SPT's removal clean-up went through.
        accounts.FirstQuestId = data.Quests.Main.Count > 0 ? data.Quests.Main[0] : null;

        foreach (var tier in data.Tiers)
        {
            _personal.Add(tier.PersonalTpl);
            _personalTier[tier.PersonalTpl] = tier.Tier;
        }

        foreach (var (tier, tpl) in data.Looted)
        {
            _lootedTier[tpl] = int.Parse(tier, CultureInfo.InvariantCulture);
        }

        foreach (var named in data.Named)
        {
            _namedByTpl[named.Tpl] = named;
            _namedByDrained[named.DrainedTpl] = named;
        }

        _proofQuests.UnionWith(data.Quests.Proof.Values.SelectMany(chain => chain));
        foreach (var r in data.Quests.Repeatables)
        {
            _repeatables[r.Quest] = r;
        }

        _botRoles = knownBotRoles;

        // The capacity rule is grid slots times one rouble stack, read from the
        // template so a Server Value Modifier change carries through.
        if (templateTable.Items.TryGetValue(new MongoId(AkulaIds.Roubles), out var rub) && rub.Properties?.StackMaxSize is > 0)
        {
            _stackMax = rub.Properties.StackMaxSize.Value;
        }

        Instance = this;
    }

    public MongoId TraderId => _trader;
    public long StackMax => _stackMax;
    /// <summary>
    /// The Wall asks for one card from every named carrier. Carriers that cannot spawn
    /// (a boss whose map or mod is missing) would make it impossible, so their hand-ins
    /// are taken out. Runs late, after boss mods have registered their bot types.
    /// </summary>
    public int FilterWall()
    {
        var roles = _botRoles?.Invoke() ?? new HashSet<string>();
        if (roles.Count == 0 || Data.Quests.Wall.Count == 0)
        {
            return 0;
        }

        var missing = Data.Quests.Wall
            .Where(kv => Data.Named.FirstOrDefault(n => n.Key == kv.Value) is not { } named
                         || !named.Roles.Any(r => roles.Contains(r.ToLowerInvariant())))
            .Select(kv => kv.Key)
            .ToHashSet();
        if (missing.Count == 0)
        {
            return 0;
        }

        var removed = 0;
        foreach (var (_, quest) in templateTable.Quests)
        {
            var finish = quest.Conditions?.AvailableForFinish;
            if (finish != null)
            {
                removed += finish.RemoveAll(c => missing.Contains(c.Id.ToString()));
            }
        }

        return removed;
    }

    public bool IsPersonalTpl(string tpl) => _personal.Contains(tpl);

    private const string SecureContainerClass = "5448bf274bdc2dfc2f8b456a";

    /// <summary>
    /// 1.2.58 (lovedoctor: no client mod may get around the secure container rule): true when a personal
    /// card placed in <paramref name="slotId"/> of item <paramref name="parentId"/> would sit, at any
    /// depth, in a secure container or in a grid whose filter keeps personal cards out (wallets,
    /// cases; AkulaLateRules writes those filters). The walk stops after <paramref name="stopAtId"/>.
    /// </summary>
    public bool IsBarredPlace(IEnumerable<Item> items, string? parentId, string? slotId, string? stopAtId = null)
    {
        var byId = new Dictionary<string, Item>();
        foreach (var i in items)
        {
            byId.TryAdd(i.Id.ToString(), i);
        }

        for (var depth = 0; depth < 32 && parentId != null && byId.TryGetValue(parentId, out var parent); depth++)
        {
            if (templateTable.Items.TryGetValue(parent.Template, out var template))
            {
                if (template.Parent.ToString() == SecureContainerClass)
                {
                    return true;
                }

                var grid = template.Properties?.Grids?.FirstOrDefault(g => g.Name == slotId);
                if (grid?.Properties?.Filters?.Any(f => f.ExcludedFilter != null && _personal.Any(p => f.ExcludedFilter.Contains(new MongoId(p)))) == true)
                {
                    return true;
                }
            }

            if (parentId == stopAtId)
            {
                break;
            }

            slotId = parent.SlotId;
            parentId = parent.ParentId;
        }

        return false;
    }

    /// <summary>1.2.58: would moving <paramref name="itemId"/> (and what it holds) into that place put a personal card where it may not go?</summary>
    public bool MoveBarred(List<Item> items, string itemId, string? toId, string? toContainer)
    {
        // Only personal cards matter: walk up from each one to see whether the moved item is the
        // card or holds it. Any other move costs a scan of the inventory for personal cards, no more.
        var cards = items.Where(i => _personal.Contains(i.Template.ToString())).ToList();
        if (cards.Count == 0)
        {
            return false;
        }

        var parentOf = new Dictionary<string, string?>();
        foreach (var i in items)
        {
            parentOf.TryAdd(i.Id.ToString(), i.ParentId);
        }

        foreach (var card in cards)
        {
            var id = card.Id.ToString();
            var moves = false;
            for (var depth = 0; depth < 32 && id != null; depth++)
            {
                if (id == itemId)
                {
                    moves = true;
                    break;
                }

                id = parentOf.GetValueOrDefault(id);
            }

            if (!moves)
            {
                continue;
            }

            var inside = card.Id.ToString() != itemId && IsBarredPlace(items, card.ParentId, card.SlotId, itemId);
            if (inside || IsBarredPlace(items, toId, toContainer))
            {
                return true;
            }
        }

        return false;
    }

    public int PersonalTier(string tpl) => _personalTier.TryGetValue(tpl, out var t) ? t : 0;
    public bool IsLootedTpl(string tpl) => _lootedTier.ContainsKey(tpl) || _namedByTpl.ContainsKey(tpl) || _namedByDrained.ContainsKey(tpl);
    public NamedDef? NamedByTpl(string tpl) => _namedByTpl.GetValueOrDefault(tpl);

    public TierDef Tier(int tier) => Data.Tiers[Math.Clamp(tier, 1, Data.Tiers.Count) - 1];

    public long Capacity(int tier) => tier < 1 ? 0 : Tier(tier).Slots * _stackMax;

    public long LoanCap(AkulaAccount a)
    {
        if (a.OwnedTier < 1)
        {
            return 0;
        }

        return Tier(a.OwnedTier).LoanCap;
    }

    public double Rep(PmcData pmc) =>
        pmc.TradersInfo != null && pmc.TradersInfo.TryGetValue(_trader, out var info) ? info.Standing ?? 0 : 0;

    /// <summary>Standing the main line has paid this player: what Akula expects them to hold.</summary>
    public double EarnedRep(PmcData pmc)
    {
        double sum = 0;
        foreach (var q in pmc.Quests ?? new List<QuestStatus>())
        {
            if (q.Status == QuestStatusEnum.Success && Data.Quests.MainRep.TryGetValue(q.QId.ToString(), out var rep))
            {
                sum += rep;
            }
        }

        return sum;
    }

    /// <summary>The standing below which Akula's card counter charges the under-tier price.</summary>
    public double RepLine(PmcData pmc) => EarnedRep(pmc) - Data.Economy.RepGrace;

    public bool UnderLine(PmcData pmc) => Rep(pmc) + 1e-6 < RepLine(pmc);

    /// <summary>
    /// Standing from good conduct (washing, paying on time, dailies and weeklies) tops up
    /// to a little above what the main line paid, never further: it repairs a fall, it
    /// cannot bank a cushion against the next one.
    /// </summary>
    private void AddGoodwill(MongoId sessionId, PmcData pmc, double amount)
    {
        if (amount <= 0)
        {
            return;
        }

        var room = EarnedRep(pmc) + Data.Economy.GoodwillBuffer - Rep(pmc);
        AddRep(sessionId, Math.Min(amount, Math.Max(0, room)));
    }

    /// <summary>
    /// 1.2.33 (lovedoctor): Akula's loyalty levels want trade as well as standing. Cards paid into his
    /// barters and interest paid on his loans add to his sales sum (cards sold to him already do).
    /// </summary>
    private void AddTrade(PmcData pmc, double roubles, string why)
    {
        if (roubles <= 0 || pmc.TradersInfo == null || !pmc.TradersInfo.TryGetValue(_trader, out var info))
        {
            return;
        }

        info.SalesSum = (info.SalesSum ?? 0) + roubles;
        traderHelper.LevelUp(_trader, pmc);
        Debug($"trade with Akula +{Money((long)roubles)} ({why}), sales sum {Money((long)info.SalesSum)}, loyalty {info.LoyaltyLevel}");
    }

    public double? SalesSum(PmcData pmc) =>
        pmc.TradersInfo != null && pmc.TradersInfo.TryGetValue(_trader, out var info) ? info.SalesSum ?? 0 : null;

    /// <summary>1.2.37: undo SPT's own addition to Akula's sales sum for a trade (see BuyPatch).</summary>
    public void RestoreSalesSum(PmcData pmc, double? before)
    {
        if (before == null || pmc.TradersInfo == null || !pmc.TradersInfo.TryGetValue(_trader, out var info))
        {
            return;
        }

        lock (_gate)
        {
            if ((info.SalesSum ?? 0) != before)
            {
                Debug($"SPT's sales sum for this trade taken back: {Money((long)(info.SalesSum ?? 0))} -> {Money((long)before.Value)}");
                info.SalesSum = before;
                traderHelper.LevelUp(_trader, pmc);
            }
        }
    }

    /// <summary>
    /// What the cards in a barter payment are worth to Akula's sales sum. 1.2.37 (lovedoctor): only the
    /// money still on them counts: a looted or boss card's un-swiped balance. Swiped plastic is worth nothing here.
    /// </summary>
    public double BarterTradeValue(MongoId sessionId, PmcData pmc, ProcessBuyTradeRequestData request)
    {
        if (request.SchemeItems == null || pmc.Inventory?.Items == null)
        {
            return 0;
        }

        lock (_gate)
        {
            var a = accounts.Get(sessionId);
            var byId = pmc.Inventory.Items.ToDictionary(i => i.Id.ToString());
            return request.SchemeItems.Sum(s =>
                byId.ContainsKey(s.Id.ToString()) && a.Cards.TryGetValue(s.Id.ToString(), out var record) && record.Balance > 0
                    ? record.Balance
                    : 0);
        }
    }

    public void OnBarterTraded(PmcData pmc, double value)
    {
        lock (_gate)
        {
            AddTrade(pmc, value, "barter");
        }
    }

    /// <summary>
    /// 1.2.33: the laundering cut, less Data.Economy.LoanWashDiscount while a loan is open.
    /// </summary>
    private double WashCut(AkulaAccount a)
    {
        var cut = Tier(a.CardTier).Cut;
        return a.Loan != null ? Math.Max(0, cut - Data.Economy.LoanWashDiscount) : cut;
    }

    /// <summary>
    /// 1.2.33: the trade requirement is new, so an account keeps the loyalty level it already
    /// had: its sales sum is lifted once to that level's requirement.
    /// </summary>
    private void GrandfatherSales(MongoId sessionId, PmcData pmc, AkulaAccount a)
    {
        if (a.SalesGrandfathered || pmc.TradersInfo == null || !pmc.TradersInfo.TryGetValue(_trader, out var info))
        {
            return;
        }

        a.SalesGrandfathered = true;
        var levels = traderHelper.GetTrader(_trader, sessionId)?.LoyaltyLevels;
        var level = info.LoyaltyLevel ?? 1;
        if (levels == null || level <= 1 || level > levels.Count)
        {
            return; // loyalty 1 needs no sales: nothing to keep (a new, wiped or prestiged character)
        }

        // 1.2.34 (lovedoctor): the lift only ever keeps a level the account really earned. It needs
        // Akula history, and the kept level is capped by the card tier the account owns and by the
        // level's own player-level and standing requirements. A Minnow account (owned tier 1) is
        // never lifted, whatever loyalty its trader record says.
        if (a.RaidCount <= 0 && a.CareerWashed <= 0)
        {
            Debug("sales sum not lifted: no Akula history");
            return;
        }

        var keep = Math.Min(level, Math.Max(1, a.OwnedTier));
        var pmcLevel = pmc.Info?.Level ?? 1;
        var standing = info.Standing ?? 0;
        while (keep > 1 && ((levels[keep - 1].MinLevel ?? 0) > pmcLevel || (levels[keep - 1].MinStanding ?? 0) > standing))
        {
            keep--;
        }

        var need = keep > 1 ? levels[keep - 1].MinSalesSum ?? 0 : 0;
        if (need > 0 && (info.SalesSum ?? 0) < need)
        {
            info.SalesSum = need;
            Debug($"sales sum lifted to {Money((long)need)} to keep loyalty {keep} (record said {level}, owned tier {a.OwnedTier})");
        }
        else
        {
            Debug($"sales sum not lifted (loyalty {level}, kept {keep}, owned tier {a.OwnedTier})");
        }
    }

    /// <summary>Only the pre-1.2.0 debt lock remains; it lifts once no loan is open.</summary>
    public bool IsLocked(AkulaAccount a, PmcData pmc) => a.Locked && a.Loan != null;

    // ----------------------------------------------------------------------------------------
    // Personal card binding
    // ----------------------------------------------------------------------------------------

    /// <summary>
    /// Binds the personal card in this player's inventory to their account, and
    /// notices a card that has left the inventory outside a raid (discarded).
    /// Safe to call any time the player is not in a raid.
    /// </summary>
    public void SyncPersonalCard(MongoId sessionId, PmcData pmc, AkulaAccount a, bool allowLoss)
    {
        var items = pmc.Inventory?.Items;
        if (items == null || a.OwnedTier < 1)
        {
            return;
        }

        if (a.CardId != null)
        {
            if (items.Any(i => i.Id.ToString() == a.CardId))
            {
                a.CardMailed = false;
                a.CardAwaySince = 0;
                SwitchToEarnedCard(sessionId, items, a);
                return;
            }

            // 1.2.50: sent home through a transit. Not lost: it comes back in the mail under a new
            // id, and the first card of its tier to reach the stash takes the account back.
            if (a.CardMailed)
            {
                var foreignIds = ForeignCardIds(sessionId);
                var back = items.FirstOrDefault(i => _personal.Contains(i.Template.ToString())
                                                     && !foreignIds.Contains(i.Id.ToString())
                                                     && PersonalTier(i.Template.ToString()) == a.CardTier);
                if (back != null)
                {
                    Debug($"personal card back from the transit mail: {a.CardId} is now {back.Id}, balance {a.Balance} kept");
                    a.CardId = back.Id.ToString();
                    a.CardMailed = false;
                }
                else if (!_raidStarting && !a.Raid.InTransit && !CardOnItsWay(sessionId, a.CardTier))
                {
                    ReissueMailedCard(sessionId, a);
                }

                return;
            }

            if (!allowLoss)
            {
                return;
            }

            // 1.3.1: in a teammate's hands (or waiting to be found there), not thrown away.
            if (a.CardAwaySince > 0 || HolderOf(a.CardId, sessionId) != null)
            {
                if (a.CardAwaySince == 0)
                {
                    a.CardAwaySince = NowUnix();
                    Debug($"personal card {a.CardId} is with another player: still this account's card");
                }

                return;
            }

            // Thrown away or sold back outside a raid: the same as losing it.
            OnCardLost(sessionId, pmc, a);
        }

        // While Proof of Loyalty runs, Akula does not honour any card until the chain is done.
        if (a.Proof.Status == "offered")
        {
            return;
        }

        // Only a card of a tier the account already owns can become its card. Tiers are
        // raised by buying an upgrade from Akula, never by a card that turns up in the
        // inventory: in 1.1.14 a Megalodon given by COMMANDO bound itself and lifted the
        // account from Hammerhead to Megalodon (loan cap, interest, own_tier objectives,
        // replacement price and upgrades all follow OwnedTier).
        var foreign = ForeignCardIds(sessionId);
        var candidate = items
            .Where(i => _personal.Contains(i.Template.ToString()) && !foreign.Contains(i.Id.ToString())
                        && PersonalTier(i.Template.ToString()) <= a.OwnedTier)
            .OrderByDescending(i => PersonalTier(i.Template.ToString()))
            .FirstOrDefault();

        if (candidate == null)
        {
            return;
        }

        a.CardId = candidate.Id.ToString();
        a.CardTier = PersonalTier(candidate.Template.ToString());
        Debug($"bound personal card {a.CardId} ({Tier(a.CardTier).Name}) to {sessionId}");
    }

    /// <summary>
    /// 1.2.54: a personal card of this tier still on its way to the stash: in a transit or BTR
    /// delivery waiting to be sent, or in a message whose items were not collected yet.
    /// </summary>
    private bool CardOnItsWay(MongoId sessionId, int tier)
    {
        var profile = profileHelper.GetFullProfile(sessionId);
        if (profile == null)
        {
            return true; // cannot tell: do not send a second card
        }

        var foreign = ForeignCardIds(sessionId);
        bool Ours(Item i) => _personal.Contains(i.Template.ToString()) && PersonalTier(i.Template.ToString()) == tier
                             && !foreign.Contains(i.Id.ToString());

        if (profile.BtrDeliveryList?.Any(d => d.Items?.Any(Ours) == true) == true)
        {
            return true;
        }

        return profile.DialogueRecords?.Values.Any(d => d.Messages?.Any(m => m.RewardCollected != true
                   && m.Items?.Data?.Any(Ours) == true) == true) == true;
    }

    /// <summary>
    /// 1.2.54 (lovedoctor, Test 9: the transit delivery holding the card never came): the card left
    /// for the stash and is nowhere: not in the stash, not in a delivery, not in the mail. The
    /// loss is the courier's, so Akula mails a new card of the same tier. It stays "mailed", so the
    /// first card of that tier to reach the stash takes the account back with its balance.
    /// </summary>
    private void ReissueMailedCard(MongoId sessionId, AkulaAccount a)
    {
        var tier = Tier(Math.Max(1, a.CardTier));
        var card = new Item
        {
            Id = new MongoId(),
            Template = new MongoId(tier.PersonalTpl),
            Upd = new Upd { StackObjectsCount = 1, SpawnedInSession = false }
        };

        var text = Text("akula_msg_transit_card", Data.Messages.GetValueOrDefault("transit_card", ""))
            .Replace("{tier}", Text($"akula_tier_{tier.Tier}", tier.Name), StringComparison.Ordinal);
        try
        {
            mailSendService.SendDirectNpcMessageToPlayer(sessionId, _trader.ToString(), MessageType.MessageWithItems,
                text, new List<Item> { card }, 30L * 24 * 3600);
            Debug($"personal card {a.CardId} never came back from the transit: new {tier.Name} card {card.Id} mailed, balance {a.Balance} kept");
        }
        catch (Exception ex)
        {
            logger.Warning($"[Akula] Could not mail the replacement for the card lost in transit: {ex.Message}");
        }
    }

    /// <summary>
    /// A band's final quest pays out a higher card. Once it is in the stash it becomes the
    /// account's card: the balance moves onto it and the old one is dead plastic.
    /// </summary>
    private void SwitchToEarnedCard(MongoId sessionId, List<Item> items, AkulaAccount a)
    {
        if (a.CardTier >= a.OwnedTier)
        {
            return;
        }

        var foreign = ForeignCardIds(sessionId);
        var better = items
            .Where(i => _personal.Contains(i.Template.ToString()) && i.Id.ToString() != a.CardId
                        && !foreign.Contains(i.Id.ToString())
                        && PersonalTier(i.Template.ToString()) > a.CardTier
                        && PersonalTier(i.Template.ToString()) <= a.OwnedTier)
            .OrderByDescending(i => PersonalTier(i.Template.ToString()))
            .FirstOrDefault();
        if (better == null)
        {
            return;
        }

        var balance = a.Balance;
        RetireCard(a, silent: true);
        a.CardId = better.Id.ToString();
        a.CardTier = PersonalTier(better.Template.ToString());
        a.Balance = Math.Min(balance, Capacity(a.CardTier));
        Debug($"switched to earned card {a.CardId} ({Tier(a.CardTier).Name}), balance {a.Balance} carried over");
    }

    /// <summary>
    /// 1.2.36 (lovedoctor: no hoarding old tiers): a band's card quest takes back every card of the
    /// player's own below the tier it issues, in the same hand-in, so the client drops them at
    /// once. The account keeps its balance with no card bound; the new card (in the mail) binds
    /// as soon as it reaches the stash and the balance lands on it. Handing a card back is not a
    /// loss: no standing hit, no Proof of Loyalty.
    /// </summary>
    private void TakeBackOldCards(MongoId sessionId, PmcData pmc, AkulaAccount a, int newTier, ItemEventRouterResponse? output)
    {
        var items = pmc.Inventory?.Items;
        if (items == null)
        {
            return;
        }

        var foreign = ForeignCardIds(sessionId);
        var old = items
            .Where(i => _personal.Contains(i.Template.ToString()) && !foreign.Contains(i.Id.ToString())
                        && PersonalTier(i.Template.ToString()) < newTier)
            .Select(i => i.Id)
            .ToList();

        if (a.CardId != null && PersonalTier(items.FirstOrDefault(i => i.Id.ToString() == a.CardId)?.Template.ToString() ?? "") < newTier)
        {
            a.LostCardIds.Add(a.CardId);
            a.CardId = null; // the balance stays on the account until the new card binds
        }

        foreach (var id in old)
        {
            if (!a.LostCardIds.Contains(id.ToString()))
            {
                a.LostCardIds.Add(id.ToString());
            }

            if (output != null)
            {
                pmc.RemoveItem(id, sessionId, output);
            }
            else
            {
                items.RemoveAll(i => i.Id == id);
            }
        }

        if (a.LostCardIds.Count > 64)
        {
            a.LostCardIds.RemoveRange(0, a.LostCardIds.Count - 64);
        }

        Debug($"tier {newTier} issued: {old.Count} old card(s) taken back, balance {a.Balance} waits for the new card");
    }

    /// <summary>
    /// 1.2.36 (lovedoctor: Proof of Loyalty only showed after the next login): a discard or sale in
    /// the stash is checked in the same request, and a chain it starts goes to the client with
    /// the answer, as the quests a hand-in opens do.
    /// </summary>
    public void OnStashChanged(MongoId sessionId, PmcData pmc, ItemEventRouterResponse? output)
    {
        lock (_gate)
        {
            var a = accounts.TryGet(profileHelper.GetFullProfile(sessionId));
            if (a == null || a.CardId == null || pmc.Inventory?.Items?.Any(i => i.Id.ToString() == a.CardId) != false)
            {
                return;
            }

            var proofBefore = a.Proof.Status;
            SyncPersonalCard(sessionId, pmc, a, allowLoss: true);
            if (a.Proof.Status != "offered" || proofBefore == "offered"
                || output?.ProfileChanges == null || !output.ProfileChanges.TryGetValue(sessionId, out var changes) || changes == null)
            {
                return;
            }

            var chain = ProofChain(a.Proof.LostTier).ToHashSet();
            var visible = questHelper.GetClientQuests(sessionId).Where(q => chain.Contains(q.Id.ToString())).ToList();
            changes.Quests ??= new List<Quest>();
            changes.Quests.AddRange(visible);
            Debug($"card discarded: Proof of Loyalty (tier {a.Proof.LostTier}) sent with the answer, {visible.Count} quest(s)");
        }
    }

    /// <summary>
    /// The personal card is gone (died with it, or threw it away). Its balance goes with it,
    /// standing drops, and from Hammerhead up Akula wants Proof of Loyalty before he issues
    /// another: the chain pays out a card one tier lower.
    /// </summary>
    private void OnCardLost(MongoId sessionId, PmcData pmc, AkulaAccount a)
    {
        var lostTier = a.CardTier;
        var lostBalance = a.Balance;
        RetireCard(a, silent: false);
        if (_raidStarting)
        {
            // 1.2.51 (Test 8): a change made now would be written over when the raid ends.
            a.PendingRep += Data.Economy.CardLossRep;
            Debug($"card loss noticed at raid start: {Data.Economy.CardLossRep} standing held for the raid's end");
        }
        else
        {
            AddRep(sessionId, Data.Economy.CardLossRep);
        }

        var values = new Dictionary<string, string>
        {
            ["balance"] = Money(lostBalance),
            ["tier"] = Text($"akula_tier_{Math.Max(1, lostTier)}", Tier(Math.Max(1, lostTier)).Name),
            ["owned"] = Text($"akula_tier_{Math.Max(1, lostTier - 1)}", Tier(Math.Max(1, lostTier - 1)).Name)
        };

        if (lostTier >= 2 && ProofChain(lostTier).Count > 0)
        {
            StartProof(pmc, a, lostTier);
            Mail(sessionId, lostBalance > 0 ? "card_lost_pol" : "card_lost_pol_empty", values);
        }
        else
        {
            Mail(sessionId, lostBalance > 0 ? "card_lost" : "card_lost_empty", values);
        }
    }

    /// <summary>Personal card ids that must never bind to this player.</summary>
    public HashSet<string> ForeignCardIds(MongoId sessionId)
    {
        var set = new HashSet<string>();
        foreach (var (id, _, account) in accounts.All())
        {
            set.UnionWith(account.LostCardIds);
            if (id != sessionId && account.CardId != null)
            {
                set.Add(account.CardId);
            }
        }

        return set;
    }

    /// <summary>
    /// 1.3.1: the session of another player whose PMC or scav inventory holds this item, or null.
    /// Only Fika lets a card move between players, so in plain SPT this is always null.
    /// </summary>
    private string? HolderOf(string? itemId, MongoId ownerSession)
    {
        if (string.IsNullOrEmpty(itemId))
        {
            return null;
        }

        // Every profile, not only those with an Akula account: a teammate need never have met him.
        foreach (var (id, profile) in profileHelper.GetProfiles())
        {
            if (id.ToString() == ownerSession.ToString())
            {
                continue;
            }

            var pmcItems = profile.CharacterData?.PmcData?.Inventory?.Items;
            var scavItems = profile.CharacterData?.ScavData?.Inventory?.Items;
            if (pmcItems?.Any(i => i.Id.ToString() == itemId) == true || scavItems?.Any(i => i.Id.ToString() == itemId) == true)
            {
                return id.ToString();
            }
        }

        return null;
    }

    /// <summary>1.3.1: sessions in a raid right now (start seen, end not yet), with when it started.</summary>
    private readonly Dictionary<string, DateTime> _inRaid = new();

    /// <summary>
    /// 1.3.1 (lovedoctor, Fika): a personal card away from its owner stays theirs while another player
    /// holds it, and comes home when it is back in their inventory. Found on nobody once no one
    /// else is in a raid (dropped and left, or on a teammate who died with it), it is lost.
    /// </summary>
    private void ResolveAwayCards()
    {
        // A raid whose end never came (a crashed game) stops holding cards back after a while.
        foreach (var stale in _inRaid.Where(p => DateTime.UtcNow - p.Value > TimeSpan.FromHours(3)).Select(p => p.Key).ToList())
        {
            _inRaid.Remove(stale);
        }

        var changed = new List<MongoId>();
        foreach (var (id, profile, a) in accounts.All().ToList())
        {
            if (a.CardAwaySince == 0)
            {
                continue;
            }

            var pmc = profile.CharacterData?.PmcData;
            if (a.CardId == null || pmc?.Inventory?.Items == null)
            {
                a.CardAwaySince = 0;
                continue;
            }

            if (pmc.Inventory.Items.Any(i => i.Id.ToString() == a.CardId))
            {
                a.CardAwaySince = 0;
                Debug($"personal card {a.CardId} is back with its owner, balance {a.Balance} kept");
                changed.Add(id);
                continue;
            }

            if (a.CardMailed || HolderOf(a.CardId, id) != null || _inRaid.Count > 0)
            {
                continue; // still in someone's hands, or someone in a raid may yet bring it out
            }

            Debug($"personal card {a.CardId} was found on nobody after the raids ended: lost");
            a.CardAwaySince = 0;
            OnCardLost(id, pmc, a);
            changed.Add(id);
        }

        foreach (var id in changed)
        {
            _ = Save(id);
        }
    }

    private void RetireCard(AkulaAccount a, bool silent)
    {
        if (a.CardId != null)
        {
            a.LostCardIds.Add(a.CardId);
            if (a.LostCardIds.Count > 64)
            {
                a.LostCardIds.RemoveRange(0, a.LostCardIds.Count - 64);
            }
        }

        a.CardId = null;
        a.Balance = 0;
        if (!silent)
        {
            Debug("personal card retired");
        }
    }

    // ----------------------------------------------------------------------------------------
    // Looted card ledger
    // ----------------------------------------------------------------------------------------

    /// <summary>Registers a card that was just put on a bot.</summary>
    public void RegisterPending(string itemId, string tpl, int tier, long balance, string? named)
    {
        _pending[itemId] = new CardRecord
        {
            Tpl = tpl,
            Tier = tier,
            Named = named,
            Balance = balance,
            Original = balance,
            CreatedUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        };

        // Bots that are never looted leave their cards behind; keep the registry small.
        if (_pending.Count > 4000)
        {
            var cutoff = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 6 * 3600;
            foreach (var (key, value) in _pending)
            {
                if (value.CreatedUnix < cutoff)
                {
                    _pending.TryRemove(key, out _);
                }
            }
        }
    }

    /// <summary>
    /// Finds the record for a looted card wherever it is: freshly generated, in
    /// this player's ledger, or in another player's (co-op). A card the ledger
    /// has never seen (server restarted mid-raid, spawned by another mod) gets a
    /// balance rolled for its tier, exactly as if a bot had carried it.
    /// </summary>
    private CardRecord FindOrCreateCard(MongoId sessionId, string itemId, string tpl)
    {
        if (_pending.TryGetValue(itemId, out var pending))
        {
            return pending;
        }

        var own = accounts.Get(sessionId);
        if (own.Cards.TryGetValue(itemId, out var mine))
        {
            return mine;
        }

        foreach (var (_, _, account) in accounts.All())
        {
            if (account.Cards.TryGetValue(itemId, out var theirs))
            {
                return theirs;
            }
        }

        var created = RollUnknownCard(tpl);
        _pending[itemId] = created;
        return created;
    }

    private CardRecord RollUnknownCard(string tpl)
    {
        var record = new CardRecord { Tpl = tpl, CreatedUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds() };
        if (_namedByTpl.TryGetValue(tpl, out var named))
        {
            record.Named = named.Key;
            record.Tier = 0;
            record.Balance = RollBalance(Data.Spawns.Boss.NamedMin, Data.Spawns.Boss.NamedMax);
        }
        else if (_namedByDrained.ContainsKey(tpl))
        {
            record.Balance = 0;
        }
        else
        {
            record.Tier = _lootedTier.GetValueOrDefault(tpl, 1);
            var (min, max) = TierBalanceRange(record.Tier);
            record.Balance = RollBalance(min, max);
        }

        record.Original = record.Balance;
        return record;
    }

    /// <summary>The widest balance range any carrier uses for this tier.</summary>
    private (long Min, long Max) TierBalanceRange(int tier)
    {
        if (tier == 1 && Data.Spawns.MinnowBalance is { } minnow)
        {
            return (minnow.Min, minnow.Max);
        }

        var rows = new List<SpawnRow> { Data.Spawns.Scav, Data.Spawns.RaiderGuard };
        rows.AddRange(Data.Spawns.Pmc);
        var matching = rows.Where(r => r.Tiers.Contains(tier)).ToList();
        if (matching.Count == 0)
        {
            return (Data.Spawns.Boss.OrdinaryMin, Data.Spawns.Boss.OrdinaryMax);
        }

        return (matching.Min(r => r.Min), matching.Max(r => r.Max));
    }

    public static long RollBalance(long min, long max)
    {
        // Balances land on round hundreds, like a real statement.
        var value = Random.Shared.NextInt64(min, max + 1);
        return Math.Max(min, value / 100 * 100);
    }

    /// <summary>
    /// After a raid, move the records of every looted card the player carried out
    /// into their own ledger, and turn partly swiped named cards into drained ones.
    /// </summary>
    private HashSet<string> ClaimCards(MongoId sessionId, AkulaAccount a, IEnumerable<Item>? raidItems, List<Item>? serverItems)
    {
        // Named card keys the player brought out this raid (1.2.27: they reset the pity counter).
        var namedOut = new HashSet<string>();
        if (raidItems == null)
        {
            return namedOut;
        }

        var raidList = raidItems.ToList();
        Dictionary<string, Queue<string>>? orphans = null;
        foreach (var item in raidList)
        {
            var tpl = item.Template.ToString();
            if (!IsLootedTpl(tpl))
            {
                continue;
            }

            var id = item.Id.ToString();
            if (a.Cards.ContainsKey(id))
            {
                continue;
            }

            CardRecord? record = null;
            if (_pending.TryRemove(id, out var pending))
            {
                record = pending;
            }
            else
            {
                foreach (var (otherId, _, other) in accounts.All())
                {
                    if (otherId != sessionId && other.Cards.Remove(id, out var moved))
                    {
                        record = moved;
                        break;
                    }
                }
            }

            // 1.2.42: a card that came back under a new id (a transit) takes the record its old id
            // left behind: one whose card is neither in the raid's inventory nor the server's.
            // PMC raids only: a scav raid end has no view of the PMC's stash to rule cards out.
            if (record == null && serverItems != null)
            {
                orphans ??= OrphanRecords(a, raidList, serverItems);
                if (orphans.TryGetValue(tpl, out var queue) && queue.Count > 0)
                {
                    var oldId = queue.Dequeue();
                    record = a.Cards[oldId];
                    a.Cards.Remove(oldId);
                    Debug($"card {oldId} came back as {id} ({record.Balance} kept)");
                }
            }

            a.Cards[id] = record ?? RollUnknownCard(tpl);
            var claimed = a.Cards[id];
            if (claimed.Named != null && (serverItems == null || serverItems.Any(i => i.Id.ToString() == id)))
            {
                namedOut.Add(claimed.Named);
            }
        }

        if (serverItems == null)
        {
            return namedOut;
        }

        // A named card counts for the Collection only with its balance intact.
        foreach (var item in serverItems)
        {
            var id = item.Id.ToString();
            if (!a.Cards.TryGetValue(id, out var record) || record.Named == null)
            {
                continue;
            }

            if (record.Balance < record.Original && _namedByTpl.TryGetValue(item.Template.ToString(), out var named))
            {
                item.Template = new MongoId(named.DrainedTpl);
                record.Tpl = named.DrainedTpl;
            }
        }

        return namedOut;
    }

    /// <summary>
    /// 1.2.27 (lovedoctor): the named card pity counter. Every kill the player made this raid of a
    /// named card's carrier adds one to that card's counter; bringing that card out resets it.
    /// At the threshold, <see cref="CardSpawner"/> gives the next carrier the card.
    /// </summary>
    private void UpdatePity(MongoId sessionId, AkulaAccount a, EndLocalRaidRequestData request, HashSet<string> namedOut)
    {
        ClearPityIssued(sessionId);
        var victims = request.Results?.Profile?.Stats?.Eft?.Victims;
        if (victims != null)
        {
            foreach (var v in victims)
            {
                var role = (v.Role ?? "").ToLowerInvariant();
                var named = Data.Named.FirstOrDefault(n => n.Roles.Contains(role));
                if (named == null)
                {
                    continue;
                }

                // 1.2.69 (lovedoctor): the collector Goons carry no card, so killing them does not move
                // the Goons' pity counter. The natural Goons are kept out of a collector raid, so any
                // Goons killed in one are the collectors.
                if (a.Raid.Collectors && CollectorGoonsRoles.Contains(role))
                {
                    continue;
                }

                // 1.2.50 (lovedoctor, Test 8: Kolontay and Kaban killed on Streets counted again when
                // the Labs leg ended): after a transit the kill list holds every leg's kills.
                var victimId = v.ProfileId?.ToString();
                var victimKey = string.IsNullOrEmpty(victimId) ? $"{role}|{v.Name}|{v.Time}" : victimId;
                if (a.Raid.PityVictims.Contains(victimKey))
                {
                    continue;
                }

                a.Raid.PityVictims.Add(victimKey);
                a.NamedPity[named.Key] = a.NamedPity.GetValueOrDefault(named.Key) + 1;
                Debug($"pity: {named.Key} {a.NamedPity[named.Key]}/{PityThreshold(named)} after killing {role}");
            }
        }

        foreach (var key in namedOut)
        {
            if (a.NamedPity.Remove(key))
            {
                Debug($"pity: {key} reset, the card came out");
            }
        }
    }

    /// <summary>
    /// Kills without the card after which the next carrier is sure to have it: one less than the
    /// "guaranteed by" kill in the config (guaranteed by the 5th kill = 4 kills without it).
    /// </summary>
    public int PityThreshold(NamedDef named) =>
        (named.Chance is > 0 ? Data.Spawns.Boss.PityRankAndFile : Data.Spawns.Boss.PityBoss) - 1;

    /// <summary>
    /// Pity cards handed out this raid: "session|key" to the role chosen to carry it, so one
    /// carrier gets it, not a whole group.
    /// </summary>
    private readonly ConcurrentDictionary<string, string> pityIssued = new();

    /// <summary>
    /// True when this player's pity counter for the card has reached its threshold and this bot is
    /// the one to carry it this raid.
    /// 1.2.53 (lovedoctor, Test 8.5: Kaban at 5/4 and 6/4 dropped a Tiger, not his card): the server
    /// generates a pool of copies of each boss and the raid spawns one of them, so the card on the
    /// first copy was often on a Kaban that never appeared. For a boss, every copy of the first
    /// role chosen now carries it (one Kaban spawns, one card; for the Goons only the first of the
    /// three roles carries it). Rank and file (cultists, Black Division) really spawn many of one
    /// role, so they keep a single carrier.
    /// </summary>
    public bool TakePity(MongoId sessionId, NamedDef named, string role)
    {
        var threshold = PityThreshold(named);
        if (threshold <= 0)
        {
            return false;
        }

        var a = accounts.TryGet(profileHelper.GetFullProfile(sessionId));
        if (a == null || a.NamedPity.GetValueOrDefault(named.Key) < threshold)
        {
            return false;
        }

        var key = $"{sessionId}|{named.Key}";
        if (pityIssued.TryAdd(key, role))
        {
            return true;
        }

        // 1.2.60 (lovedoctor, final test: four Black Division kills, four named cards): Black Division rolls
        // like a boss but spawns as a squad of one role, so "every copy of the role" meant every soldier.
        return named.Chance is not > 0 && !named.Squad && pityIssued.TryGetValue(key, out var chosen) && chosen == role;
    }

    private void ClearPityIssued(MongoId sessionId)
    {
        var prefix = $"{sessionId}|";
        foreach (var key in pityIssued.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToList())
        {
            pityIssued.TryRemove(key, out _);
        }
    }

    /// <summary>
    /// 1.2.42 (lovedoctor's sixth playtest: a Propital barter said the stash held no Minnow carrying
    /// 30,000 while two did). Cards he carried out through a transit (Streets to Ground Zero) came
    /// home under new item ids, so the ledger had no record for them. The icons still showed a
    /// balance, rolled into the in-memory pending list, but barters read only the ledger and found
    /// none. Every looted card in the PMC's inventory now has a ledger record. Records whose card
    /// vanished are first handed to unrecorded cards of the same template, so a card that only
    /// changed its id keeps its balance. Then the pending balance the player was shown is kept,
    /// and a card seen nowhere gets one rolled. Returns how many cards were adopted.
    /// </summary>
    private int AdoptStashCards(MongoId sessionId, AkulaAccount a, PmcData pmc, bool matchOrphans)
    {
        var items = pmc.Inventory?.Items;
        if (items == null)
        {
            return 0;
        }

        var unrecorded = items
            .Where(i => IsLootedTpl(i.Template.ToString()) && !a.Cards.ContainsKey(i.Id.ToString()))
            .ToList();
        if (unrecorded.Count == 0)
        {
            return 0;
        }

        var adopted = 0;
        if (matchOrphans)
        {
            var present = items.Select(i => i.Id.ToString()).ToHashSet();
            var orphans = a.Cards.Where(kv => !present.Contains(kv.Key))
                .GroupBy(kv => kv.Value.Tpl)
                .ToDictionary(g => g.Key, g => new Queue<KeyValuePair<string, CardRecord>>(g.OrderBy(kv => kv.Value.CreatedUnix)));
            foreach (var item in unrecorded.OrderBy(i => i.Id.ToString()).ToList())
            {
                if (orphans.TryGetValue(item.Template.ToString(), out var queue) && queue.Count > 0)
                {
                    var (oldId, record) = queue.Dequeue();
                    a.Cards.Remove(oldId);
                    a.Cards[item.Id.ToString()] = record;
                    _pending.TryRemove(item.Id.ToString(), out _);
                    unrecorded.Remove(item);
                    adopted++;
                    Debug($"card {oldId} came back as {item.Id} ({record.Balance} kept)");
                }
            }
        }

        foreach (var item in unrecorded)
        {
            var id = item.Id.ToString();
            a.Cards[id] = _pending.TryRemove(id, out var pending) ? pending : RollUnknownCard(item.Template.ToString());
            adopted++;
            Debug($"card {id} had no ledger record; kept at {a.Cards[id].Balance}");
        }

        return adopted;
    }

    /// <summary>Record ids by template whose card is in neither list, oldest first.</summary>
    private static Dictionary<string, Queue<string>> OrphanRecords(AkulaAccount a, IEnumerable<Item> raidItems, IEnumerable<Item>? serverItems)
    {
        var present = raidItems.Select(i => i.Id.ToString()).ToHashSet();
        if (serverItems != null)
        {
            present.UnionWith(serverItems.Select(i => i.Id.ToString()));
        }

        return a.Cards.Where(kv => !present.Contains(kv.Key))
            .GroupBy(kv => kv.Value.Tpl)
            .ToDictionary(g => g.Key, g => new Queue<string>(g.OrderBy(kv => kv.Value.CreatedUnix).Select(kv => kv.Key)));
    }

    /// <summary>Forget records for cards that are no longer anywhere in the player's inventories.</summary>
    private void PruneCards(AkulaAccount a, SptProfile profile)
    {
        var present = new HashSet<string>();
        foreach (var items in new[] { profile.CharacterData?.PmcData?.Inventory?.Items, profile.CharacterData?.ScavData?.Inventory?.Items })
        {
            if (items == null)
            {
                continue;
            }

            foreach (var item in items)
            {
                present.Add(item.Id.ToString());
            }
        }

        foreach (var id in a.Cards.Keys.Where(id => !present.Contains(id)).ToList())
        {
            a.Cards.Remove(id);
        }
    }

    // ----------------------------------------------------------------------------------------
    // ATM swipe (in raid)
    // ----------------------------------------------------------------------------------------

    public SwipeResponse Swipe(MongoId sessionId, SwipeRequest request)
    {
        lock (_gate)
        {
            var profile = profileHelper.GetFullProfile(sessionId);
            var pmc = profile?.CharacterData?.PmcData;
            if (profile == null || pmc == null)
            {
                return new SwipeResponse { Result = "invalid" };
            }

            var a = accounts.Get(profile);
            var capacity = Capacity(a.CardTier);
            var response = new SwipeResponse { Balance = a.Balance, Capacity = capacity };

            if (!IsAtmMap(request.Location ?? a.Raid.Location))
            {
                response.Result = "offline";
                return response;
            }

            if (request.PersonalCardIds.Count == 0)
            {
                response.Result = "no_personal";
                return response;
            }

            if (a.CardId == null || !request.PersonalCardIds.Contains(a.CardId))
            {
                // Carrying a personal card, but not one bound to this player.
                response.Result = "not_yours";
                return response;
            }

            if (IsLocked(a, pmc))
            {
                response.Result = "locked";
                return response;
            }

            if (!IsLootedTpl(request.CardTpl))
            {
                response.Result = "invalid";
                return response;
            }

            var card = FindOrCreateCard(sessionId, request.CardId, request.CardTpl);
            response.Remaining = card.Balance;
            if (card.Balance <= 0)
            {
                response.Result = "empty";
                return response;
            }

            var room = capacity - a.Balance;
            if (room <= 0)
            {
                response.Result = "full";
                return response;
            }

            var moved = Math.Min(room, card.Balance);
            card.Balance -= moved;
            a.Balance += moved;
            a.Raid.Swipes++;
            a.Raid.Swiped += moved;

            // 1.2.31 (lovedoctor: a looted card from the stash finished Fresh Paint): a card the
            // player brought into the raid still pays out, but only cards looted in this raid
            // count for tasks, and only their money can be laundered for a wash task.
            var fresh = !a.Raid.CarriedIn.Contains(request.CardId ?? "");
            if (fresh)
            {
                a.Raid.FreshSwipes++;
                AddObjective(pmc, a, "swipe_amount", moved);
                AddObjective(pmc, a, "raid_swipe", 1);
                // 1.2.35 (lovedoctor: Open Water's launder step never counted): the money pools from the
                // moment the quest is active, not from when its wash step opens. Open Water swipes in
                // the same raid as the steps before the wash, and that money is what gets laundered.
                // Laundering still counts only once the earlier steps are done.
                foreach (var (condId, _) in ActiveObjectives(pmc, "wash"))
                {
                    a.WashPools[condId] = a.WashPools.GetValueOrDefault(condId) + moved;
                }

                var map = MapKey(request.Location ?? a.Raid.Location);
                if (map.Length > 0 && !a.Raid.SwipeMaps.Contains(map))
                {
                    a.Raid.SwipeMaps.Add(map);
                }

                SetObjective(pmc, a, "swipe_maps", a.Raid.SwipeMaps.Count);

                var atm = AtmId(request.Location ?? a.Raid.Location, request.Atm);
                if (atm != null && a.Raid.RepairedAtms.Contains(atm) && !a.Raid.SwipedRepaired.Contains(atm))
                {
                    a.Raid.SwipedRepaired.Add(atm);
                    AddObjective(pmc, a, "swipe_repaired", 1);
                }
            }

            response.Moved = moved;
            response.Remaining = card.Balance;
            response.Balance = a.Balance;
            response.Result = card.Balance > 0 ? "partial" : "ok";
            Debug($"swipe {request.CardId}: moved {moved}, card left {card.Balance}, personal {a.Balance}/{capacity}" +
                  (fresh ? "" : " (brought into the raid: no task counts it)"));
            return response;
        }
    }

    // ----------------------------------------------------------------------------------------
    // ATM repair (in raid): the client spends the battery and reports the repair
    // ----------------------------------------------------------------------------------------

    public RepairResponse Repair(MongoId sessionId, RepairRequest request)
    {
        lock (_gate)
        {
            var profile = profileHelper.GetFullProfile(sessionId);
            var pmc = profile?.CharacterData?.PmcData;
            if (profile == null || pmc == null)
            {
                return new RepairResponse { Result = "invalid" };
            }

            var a = accounts.Get(profile);
            var location = request.Location ?? a.Raid.Location;
            if (!IsAtmMap(location))
            {
                return new RepairResponse { Result = "offline" };
            }

            var map = MapKey(location);
            a.Raid.Repairs++;
            if (map.Length > 0 && !a.Raid.RepairMaps.Contains(map))
            {
                a.Raid.RepairMaps.Add(map);
            }

            var atm = AtmId(location, request.Atm);
            if (atm != null && !a.Raid.RepairedAtms.Contains(atm))
            {
                a.Raid.RepairedAtms.Add(atm);
            }

            // 1.3.1: the others in this Fika raid see (and hear) the machine come on.
            if (!string.IsNullOrWhiteSpace(request.Raid) && request.Pos is { Length: >= 3 })
            {
                if (!_atmRaids.TryGetValue(request.Raid.Trim(), out var shared))
                {
                    _atmRaids[request.Raid.Trim()] = shared = new AtmRaid();
                }

                Merge(shared, new AtmMark { Pos = request.Pos, On = true, Repaired = true, By = sessionId.ToString() });
            }

            AddObjective(pmc, a, "repair", 1);
            AddObjective(pmc, a, "raid_repair", 1);
            if (map == "shoreline")
            {
                // 1.2.33 (lovedoctor): Grid Work sends the player to Shoreline's only machine.
                AddObjective(pmc, a, "repair_shoreline", 1);
            }
            SetObjective(pmc, a, "repair_maps", a.Raid.RepairMaps.Count);

            // 1.2.31: "repair on N different maps" over any number of raids.
            foreach (var (condId, def) in OpenObjectives(pmc, a, "repair_maps_total"))
            {
                if (!a.ObjectiveMaps.TryGetValue(condId, out var maps))
                {
                    a.ObjectiveMaps[condId] = maps = new List<string>();
                }

                // 1.2.42 (lovedoctor: weeklies should take a week): with a param, "param repairs on each
                // of N maps". The list then holds one entry per repair, and progress counts repairs
                // toward value = N x param, at most param from any one map, from the N best maps.
                var perMap = (int)Math.Max(1, def.Param);
                if (perMap > 1)
                {
                    if (map.Length > 0)
                    {
                        maps.Add(map);
                    }

                    var mapsNeeded = Math.Max(1, (int)Math.Round(def.Value / perMap));
                    a.Objectives[condId] = Math.Min(def.Value, maps.GroupBy(m => m)
                        .Select(g => Math.Min(perMap, g.Count()))
                        .OrderByDescending(n => n)
                        .Take(mapsNeeded)
                        .Sum());
                    continue;
                }

                if (map.Length > 0 && !maps.Contains(map))
                {
                    maps.Add(map);
                }

                a.Objectives[condId] = Math.Min(def.Value, maps.Count);
            }

            Debug($"ATM repaired on {location}: {a.Raid.Repairs} this raid, maps [{string.Join(", ", a.Raid.RepairMaps)}]");
            return new RepairResponse { Result = "ok", Repairs = a.Raid.Repairs, Maps = a.Raid.RepairMaps.Count };
        }
    }

    /// <summary>One key per map: Ground Zero's two versions (sandbox, sandbox_high) count as one.</summary>
    private static string MapKey(string? location)
    {
        var key = (location ?? "").Trim().ToLowerInvariant();
        return key.EndsWith("_high") ? key[..^5] : key;
    }

    private static string? AtmId(string? location, string? atm) =>
        string.IsNullOrWhiteSpace(atm) ? null : $"{MapKey(location)}|{atm.Trim()}";

    public bool IsAtmMap(string? location)
    {
        if (Config.AtmMaps.Count == 0)
        {
            return false;
        }

        if (Config.AtmMaps.Contains("*"))
        {
            return true;
        }

        return location != null && Config.AtmMaps.Any(m => string.Equals(m, location, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// A draw is reused for this long, so the players of one Fika raid (who load the map within
    /// a minute or two of each other) all get the same one; a later raid draws again.
    /// </summary>
    private static readonly TimeSpan AtmDrawShared = TimeSpan.FromMinutes(5);

    private readonly Dictionary<string, (int Seed, DateTime At)> _atmDraws = new();

    /// <summary>Maps with a single ATM (map keys as <see cref="MapKey"/> gives them). It never starts working.</summary>
    private static readonly HashSet<string> LoneAtmMaps = new() { "shoreline" };

    /// <summary>Which ATMs start this raid working: a seed the client hashes each machine with.</summary>
    public AtmPowerResponse AtmPower(string? location, string? raid = null)
    {
        lock (_gate)
        {
            var share = Math.Clamp(Config.AtmStartWorking, 0, 1);
            // 1.3.1 (lovedoctor, Fika: host and client saw different ATMs working): in a Fika raid the
            // draw belongs to that raid (its code), not to whoever loads the map within five minutes.
            // The client sends "location|raid code", so a transit's next map draws again.
            var key = string.IsNullOrWhiteSpace(raid) ? MapKey(location) : raid.Trim();
            var now = DateTime.UtcNow;
            if (!_atmDraws.TryGetValue(key, out var draw) || (string.IsNullOrWhiteSpace(raid) && now - draw.At > AtmDrawShared))
            {
                draw = (Random.Shared.Next(1, int.MaxValue), now);
                _atmDraws[key] = draw;
                Debug($"ATM draw for {key}: seed {draw.Seed}, {share:P0} start working");
            }

            // 1.2.42 (lovedoctor's sixth playtest): Shoreline has one ATM, and Grid Work asks you to
            // repair it; when it rolled working there was nothing to repair. A lone ATM is always broken.
            var lone = LoneAtmMaps.Contains(MapKey(location));
            PruneAtmRaids(now);
            return new AtmPowerResponse { Seed = draw.Seed, Share = IsAtmMap(location) && !lone ? share : 0 };
        }
    }

    // ----------------------------------------------------------------------------------------
    // 1.3.1 (lovedoctor, Fika: the client's repairs never showed for the host, and the two saw
    // different machines working). Each Fika raid (by its raid code) keeps one list of ATM marks.
    // Every game in it sends what it decided and polls the list; the first word on a machine
    // wins, so all of them light the same screens, and a repair shows (and sounds) for everyone.
    // ----------------------------------------------------------------------------------------

    /// <summary>Two marks this close (metres) are the same machine; a machine's copies sit within 0.6 m.</summary>
    private const float AtmMatchDistance = 0.75f;

    private sealed class AtmRaid
    {
        public DateTime At = DateTime.UtcNow;
        public readonly List<AtmMark> Marks = new();
    }

    private readonly Dictionary<string, AtmRaid> _atmRaids = new();

    private void PruneAtmRaids(DateTime now)
    {
        foreach (var old in _atmRaids.Where(p => now - p.Value.At > TimeSpan.FromHours(6)).Select(p => p.Key).ToList())
        {
            _atmRaids.Remove(old);
        }

        foreach (var old in _atmDraws.Where(p => p.Key.Contains('|') && now - p.Value.At > TimeSpan.FromHours(6)).Select(p => p.Key).ToList())
        {
            _atmDraws.Remove(old);
        }
    }

    private static bool SameAtm(float[]? a, float[]? b)
    {
        if (a == null || b == null || a.Length < 3 || b.Length < 3)
        {
            return false;
        }

        var dx = a[0] - b[0];
        var dy = a[1] - b[1];
        var dz = a[2] - b[2];
        return dx * dx + dy * dy + dz * dz <= AtmMatchDistance * AtmMatchDistance;
    }

    /// <summary>Adds a mark, or upgrades the machine's mark to repaired. True when the list changed.</summary>
    private static bool Merge(AtmRaid raid, AtmMark mark)
    {
        var existing = raid.Marks.FirstOrDefault(m => SameAtm(m.Pos, mark.Pos));
        if (existing == null)
        {
            raid.Marks.Add(new AtmMark { Pos = mark.Pos, On = mark.On, Repaired = mark.Repaired, By = mark.By });
            return true;
        }

        if (mark.Repaired && !existing.On)
        {
            existing.On = true;
            existing.Repaired = true;
            existing.By = mark.By;
            return true;
        }

        return false;
    }

    public AtmSyncResponse AtmSync(MongoId sessionId, AtmSyncRequest request)
    {
        lock (_gate)
        {
            if (string.IsNullOrWhiteSpace(request.Raid))
            {
                return new AtmSyncResponse();
            }

            if (!_atmRaids.TryGetValue(request.Raid.Trim(), out var raid))
            {
                _atmRaids[request.Raid.Trim()] = raid = new AtmRaid();
            }

            var added = 0;
            foreach (var mark in request.Marks ?? new List<AtmMark>())
            {
                if (mark?.Pos == null || mark.Pos.Length < 3)
                {
                    continue;
                }

                // A game only proposes whether a machine starts the raid working; repairs come through /akula/repair.
                if (Merge(raid, new AtmMark { Pos = mark.Pos, On = mark.On }))
                {
                    added++;
                }
            }

            if (added > 0)
            {
                Debug($"ATM sync {request.Raid}: {added} machine(s) decided by {sessionId}, {raid.Marks.Count(m => m.On)} of {raid.Marks.Count} working");
            }

            return new AtmSyncResponse { Marks = raid.Marks.Select(m => m with { }).ToList() };
        }
    }

    // ----------------------------------------------------------------------------------------
    // Trader actions (out of raid): wash, borrow, repay
    // ----------------------------------------------------------------------------------------

    public ItemEventRouterResponse Launder(PmcData pmc, long amount, MongoId sessionId, ItemEventRouterResponse output)
    {
        lock (_gate)
        {
            var a = accounts.Get(sessionId);
            SyncPersonalCard(sessionId, pmc, a, allowLoss: true);

            if (a.CardId == null)
            {
                return Fail(output, "akula_err_no_card");
            }

            if (IsLocked(a, pmc))
            {
                return Fail(output, "akula_err_locked");
            }

            if (amount <= 0 || amount > a.Balance)
            {
                return Fail(output, "akula_err_no_balance");
            }

            var clean = (long)Math.Floor(amount * (1 - WashCut(a)));
            if (clean > 0 && !GiveRoubles(pmc, clean, sessionId, output))
            {
                return Fail(output, "akula_err_no_space");
            }

            a.Balance -= amount;
            a.CareerWashed += amount;

            // 1.2.31 (lovedoctor: Rolling Over done with money already on the card): a wash task
            // counts only roubles swiped from cards looted in raid since it opened.
            foreach (var (condId, def) in OpenObjectives(pmc, a, "wash"))
            {
                var pool = a.WashPools.GetValueOrDefault(condId);
                var counted = Math.Min(amount, pool);
                if (counted > 0)
                {
                    Bump(a, condId, def, counted);
                    a.WashPools[condId] = pool - counted;
                }

                Debug($"wash task {condId}: {counted} of {amount} counted (fresh money left {a.WashPools.GetValueOrDefault(condId)})");
            }

            // Career washing drip: +0.01 per 500,000 washed, paid as thresholds are crossed.
            var step = Math.Max(1, Data.Economy.WashDripStep);
            var earned = a.CareerWashed / step;
            if (earned > a.WashDripsPaid)
            {
                AddGoodwill(sessionId, pmc, (earned - a.WashDripsPaid) * Data.Economy.WashDripRep);
                a.WashDripsPaid = earned;
            }

            Debug($"wash {amount} -> {clean} clean at {Tier(a.CardTier).Name}{(a.Loan != null ? " (loan discount)" : "")}");
            return output;
        }
    }

    public ItemEventRouterResponse Borrow(PmcData pmc, long amount, MongoId sessionId, ItemEventRouterResponse output)
    {
        lock (_gate)
        {
            var a = accounts.Get(sessionId);
            SyncPersonalCard(sessionId, pmc, a, allowLoss: true);

            var block = BorrowBlock(a, pmc);
            if (block != null)
            {
                return Fail(output, block);
            }

            if (amount <= 0 || amount > LoanCap(a))
            {
                return Fail(output, "akula_err_over_cap");
            }

            if (!GiveRoubles(pmc, amount, sessionId, output))
            {
                return Fail(output, "akula_err_no_space");
            }

            a.LoanSeq++;
            a.Loan = new LoanState
            {
                Id = a.LoanSeq,
                Principal = amount,
                Owed = amount,
                TierAtTake = a.OwnedTier,
                Rate = Tier(a.OwnedTier).Interest
            };

            // "Survive three consecutive raids without taking on new debt."
            ResetObjectives(pmc, a, "survive_streak");

            foreach (var (condId, def) in OpenObjectives(pmc, a, "borrow"))
            {
                if (amount >= def.Param && Progress(a, condId) < def.Value)
                {
                    a.Objectives[condId] = def.Value;
                    a.LoanTracks[condId] = a.Loan.Id;
                }
            }

            Mail(sessionId, "loan_taken", new()
            {
                ["amount"] = Money(amount),
                ["rate"] = Percent(a.Loan.Rate),
                ["due"] = Data.Economy.DueRaids.ToString(CultureInfo.InvariantCulture)
            });
            return output;
        }
    }

    public ItemEventRouterResponse Repay(PmcData pmc, long amount, MongoId sessionId, ItemEventRouterResponse output)
    {
        lock (_gate)
        {
            var a = accounts.Get(sessionId);
            var loan = a.Loan;
            if (loan == null)
            {
                return Fail(output, "akula_err_no_loan");
            }

            var owed = (long)Math.Ceiling(loan.Owed - 1e-6);
            amount = Math.Min(amount, owed);
            if (amount <= 0)
            {
                return Fail(output, "akula_err_no_money");
            }

            if (StashRoubles(pmc) < amount)
            {
                return Fail(output, "akula_err_no_money");
            }

            var warnings = output.Warnings?.Count ?? 0;
            paymentService.AddPaymentToOutput(pmc, new MongoId(AkulaIds.Roubles), amount, sessionId, output, null);
            if ((output.Warnings?.Count ?? 0) > warnings)
            {
                return output;
            }

            // 1.2.33: interest counts toward Akula's sales sum. Payments go to the principal first,
            // so whatever is paid past it is interest.
            var principalLeft = Math.Max(0, loan.Principal - loan.Paid);
            loan.Paid += amount;
            AddTrade(pmc, Math.Max(0, amount - principalLeft), "loan interest");

            if (amount >= owed)
            {
                CloseLoan(sessionId, pmc, a);
                return output;
            }

            loan.Owed -= amount;

            // Good faith: a payment covering the interest accrued so far, while
            // overdue, resets the clock to a fresh due date at the normal rate.
            if (loan.RaidsInDebt >= Data.Economy.DueRaids && amount + 0.5 >= loan.InterestSinceReset)
            {
                loan.RaidsInDebt = 0;
                loan.Penalty = false;
                loan.InterestSinceReset = 0;
                Mail(sessionId, "good_faith", new() { ["owed"] = Money(loan.Owed) });
            }

            return output;
        }
    }

    private void CloseLoan(MongoId sessionId, PmcData pmc, AkulaAccount a)
    {
        var loan = a.Loan!;
        var onTime = !loan.WentOverdue
                     && loan.RaidsHeld >= 1
                     && loan.Principal >= Tier(Math.Max(1, loan.TierAtTake)).LoanCap / 2.0;

        // Loan tasks: repaying completes them once the borrow and raid steps are done. Repaid
        // too early (or, for "on time", after the due date) and the loan steps start over.
        foreach (var type in new[] { "repay", "repay_ontime" })
        {
            foreach (var (condId, def) in ActiveObjectives(pmc, type))
            {
                var borrow = BorrowFor(condId, def);
                if (borrow == null || !a.LoanTracks.TryGetValue(borrow, out var trackedLoan) || trackedLoan != loan.Id
                    || Progress(a, condId) >= def.Value)
                {
                    continue;
                }

                if (Open(a, condId, def) && (type == "repay" || !loan.WentOverdue))
                {
                    a.Objectives[condId] = def.Value;
                }
                else
                {
                    ResetLoanBlock(a, condId, def);
                }
            }
        }

        if (!loan.WentOverdue)
        {
            foreach (var (condId, def) in OpenObjectives(pmc, a, "loan_cycles"))
            {
                if (loan.Principal >= def.Param)
                {
                    Bump(a, condId, def, 1);
                }
            }
        }

        a.Loan = null;
        if (onTime)
        {
            AddGoodwill(sessionId, pmc, Data.Economy.OnTimeBonus);
        }

        Mail(sessionId, onTime ? "loan_repaid_bonus" : "loan_repaid", new());
        TryUnlock(sessionId, pmc, a);
    }

    /// <summary>Locale key of the reason borrowing is closed, or null when it is open.</summary>
    public string? BorrowBlock(AkulaAccount a, PmcData pmc)
    {
        if (a.OwnedTier < 1 || a.CardId == null)
        {
            return "akula_err_no_card";
        }

        if (IsLocked(a, pmc) || a.BorrowBlockedUntilRaid > a.RaidCount || a.Proof.Status == "offered")
        {
            return "akula_err_locked";
        }

        if (a.Loan != null)
        {
            return "akula_err_loan_active";
        }

        return null;
    }

    private bool GiveRoubles(PmcData pmc, long amount, MongoId sessionId, ItemEventRouterResponse output)
    {
        var stacks = new List<List<Item>>();
        var left = amount;
        while (left > 0)
        {
            var count = Math.Min(left, _stackMax);
            stacks.Add(new List<Item>
            {
                new()
                {
                    Id = new MongoId(),
                    Template = new MongoId(AkulaIds.Roubles),
                    Upd = new Upd { StackObjectsCount = count }
                }
            });
            left -= count;
        }

        if (!inventoryHelper.CanPlaceItemsInInventory(sessionId, stacks))
        {
            return false;
        }

        inventoryHelper.AddItemsToStash(sessionId, new AddItemsDirectRequest
        {
            ItemsWithModsToAdd = stacks,
            FoundInRaid = false,
            UseSortingTable = true
        }, pmc, output);
        return true;
    }

    private static long StashRoubles(PmcData pmc)
    {
        var items = pmc.Inventory?.Items;
        var stash = pmc.Inventory?.Stash;
        if (items == null || stash == null)
        {
            return 0;
        }

        // Only money in the stash tree pays Akula, as with every trader.
        var byId = items.ToDictionary(i => i.Id.ToString());
        long total = 0;
        foreach (var item in items.Where(i => i.Template.ToString() == AkulaIds.Roubles))
        {
            var cursor = item;
            var guard = 0;
            while (cursor.ParentId != null && guard++ < 32)
            {
                if (cursor.ParentId == stash.Value.ToString())
                {
                    total += (long)(item.Upd?.StackObjectsCount ?? 1);
                    break;
                }

                if (!byId.TryGetValue(cursor.ParentId, out var parent))
                {
                    break;
                }

                cursor = parent;
            }
        }

        return total;
    }

    private ItemEventRouterResponse Fail(ItemEventRouterResponse output, string localeKey)
    {
        return httpResponseUtil.AppendErrorToOutput(output, Text(localeKey));
    }

    // ----------------------------------------------------------------------------------------
    // Raid lifecycle
    // ----------------------------------------------------------------------------------------

    /// <summary>Called when a raid starts (or continues after a transit).</summary>
    public void OnRaidStart(MongoId sessionId, string location, bool isPmc, bool transition = true)
    {
        lock (_gate)
        {
            // 1.3.1: every player, Akula account or not: a teammate's card may be on them.
            _inRaid[sessionId.ToString()] = DateTime.UtcNow;
            var profile = profileHelper.GetFullProfile(sessionId);
            var pmc = profile?.CharacterData?.PmcData;
            if (profile == null || pmc == null)
            {
                return;
            }

            var a = accounts.TryGet(profile);
            if (a == null)
            {
                return;
            }

            // 1.2.52 (lovedoctor, Test 8.5: the game crashed loading the next map after a transit): a
            // transit whose next leg never started leaves InTransit set. A start the client does not
            // send as a transition is a new raid, whatever the last one left behind.
            // 1.3.1 (lovedoctor, Fika: the client's Streets leg after a Ground Zero transit came as
            // a new raid). The Fika client sends no transition type, so a start on the map the
            // transit led to, within 15 minutes of it, continues the raid too.
            transition = transition || (a.Raid.InTransit
                && NowUnix() - a.Raid.TransitAt <= 15 * 60
                && (a.Raid.TransitTo == "" || string.Equals(a.Raid.TransitTo, location, StringComparison.OrdinalIgnoreCase)));
            var continuing = a.Raid.InTransit && transition;

            // 1.2.54 (lovedoctor, Test 9: the card put in the transit box on Streets never reached the
            // server's transfer list, so no delivery was made and Ground Zero's start retired it).
            // Between two legs of a transit the only way the card leaves the player is that box,
            // so a card missing at a leg's start went home. If the delivery never turns up,
            // SyncPersonalCard has Akula send a new one once the raid is over.
            if (continuing && a.CardId != null && !a.CardMailed
                && pmc.Inventory?.Items?.Any(i => i.Id.ToString() == a.CardId) != true)
            {
                a.CardMailed = true;
                Debug($"personal card {a.CardId} missing at a transit leg's start: taken as sent home, balance {a.Balance} kept");
            }

            _raidStarting = true;
            try
            {
                SyncPersonalCard(sessionId, pmc, a, allowLoss: true);
            }
            finally
            {
                _raidStarting = false;
            }
            if (a.Raid.InTransit && !transition)
            {
                Debug("the last raid ended in a transit that was never continued; this is a new raid");
            }
            if (!continuing)
            {
                // 1.2.42: the stash is settled before a raid. Records of cards traded away since the
                // last raid go now, so at raid end AdoptStashCards hands an unrecorded card only a
                // record whose card truly vanished in the raid (an id change), never a paid one's.
                AdoptStashCards(sessionId, a, pmc, matchOrphans: false);
                PruneCards(a, profile);
                // A raid that never reported its end (crash, closed client) does not get to
                // finish a one-raid step in the next one.
                ResetRaidScoped(pmc, a);
                a.Raid = new RaidState();

                // 1.2.31: the looted cards the player takes in. They pay out, but no task counts them.
                a.Raid.CarriedIn = (pmc.Inventory?.Items ?? new List<Item>())
                    .Where(i => IsLootedTpl(i.Template.ToString()))
                    .Select(i => i.Id.ToString())
                    .ToList();
            }

            a.Raid.InTransit = false;
            a.Raid.IsPmc = isPmc;
            a.Raid.Location = location;

            if (!continuing)
            {
                // 1.2.66: the roll is made when the raid is configured (OnRaidConfiguration); this
                // start only records it. A start with no configuration before it rolls here.
                a.Raid.Collectors = isPmc && (_collectorCalls.TryGetValue(sessionId.ToString(), out var call)
                    ? call.Hit
                    : RollCollectors(a));
            }
        }
    }

    /// <summary>
    /// 1.2.66 (lovedoctor, debt collector test: no collectors on Streets, raid 5; then a pair on Woods,
    /// raid 6). Fika builds the map when the host creates the raid, two minutes before the raid
    /// start where the roll used to be made, so the roll landed after its map was built and was
    /// spent on the next one. The client asks for /client/raid/configuration (map and side) before
    /// any map is built, in Fika and in plain SPT alike, so the roll is made there and the spawn
    /// reads it. A new configuration replaces the last one, so an old roll is never carried over.
    /// </summary>
    public void OnRaidConfiguration(MongoId sessionId, string location, bool isPmc)
    {
        var a = accounts.TryGet(profileHelper.GetFullProfile(sessionId));
        if (a == null)
        {
            return;
        }

        var hit = isPmc && RollCollectors(a);
        _collectorCalls[sessionId.ToString()] = new CollectorCall(hit);
        Debug($"raid configured: {location}, {(isPmc ? "PMC" : "scav")}, collectors {(hit ? "coming" : "not coming")}");
    }

    /// <summary>
    /// True when the map being built gets the collectors: the configured raid's roll, which also
    /// covers the maps a transit leads to (the old behaviour). Without a configuration (a raid
    /// started straight away, as the sandbox tests do), the raid start's own roll.
    /// </summary>
    public bool CollectorsForMap(MongoId sessionId)
    {
        if (_collectorCalls.TryGetValue(sessionId.ToString(), out var call))
        {
            return call.Hit;
        }

        return CollectorsThisRaid(sessionId);
    }

    private sealed record CollectorCall(bool Hit);

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, CollectorCall> _collectorCalls = new();

    private bool RollCollectors(AkulaAccount a)
    {
        var loan = a.Loan;
        var e = Data.Economy;
        if (!Config.CollectorsEnabled || loan == null || loan.RaidsInDebt < e.CollectorStartRaid)
        {
            return false;
        }

        var chance = e.CollectorBaseChance + e.CollectorStepChance * (loan.RaidsInDebt - e.CollectorStartRaid);
        if (Config.CollectorScalesWithDebt && a.OwnedTier > 0)
        {
            chance += Config.CollectorDebtStep * Math.Floor(loan.Owed / Math.Max(1, LoanCap(a)));
        }

        chance = Math.Min(chance, e.CollectorMaxChance);
        var hit = Random.Shared.NextDouble() < chance;
        Debug($"collector roll {chance:P0}: {(hit ? "sent" : "not this raid")}");
        return hit;
    }

    public bool CollectorsThisRaid(MongoId sessionId)
    {
        var a = accounts.TryGet(profileHelper.GetFullProfile(sessionId));
        return a != null && a.Raid.Collectors && a.Raid.IsPmc;
    }

    /// <summary>1.2.69 (lovedoctor): the collector squad's leader (the Goons' Knight).</summary>
    public const string CollectorBoss = "bossKnight";

    /// <summary>1.2.69: every role in the collector squad, lowercase: the Goons and the raiders.</summary>
    public static readonly HashSet<string> CollectorRoles = new() { "bossknight", "followerbigpipe", "followerbirdeye", "pmcbot" };

    /// <summary>1.2.69: the Goons part of the squad. The natural Goons never share a raid with the collectors.</summary>
    public static readonly HashSet<string> CollectorGoonsRoles = new() { "bossknight", "followerbigpipe", "followerbirdeye" };

    /// <summary>
    /// 1.2.69 (lovedoctor): a bot from the collector squad. They carry no Akula card (no card farming by
    /// staying in debt). Only in a raid the collectors were sent to, so an "impossible" raider
    /// elsewhere keeps its card.
    /// </summary>
    public bool IsCollectorBot(MongoId sessionId, string role, string? difficulty) =>
        string.Equals(difficulty, "impossible", StringComparison.OrdinalIgnoreCase)
        && CollectorRoles.Contains(role)
        && CollectorsThisRaid(sessionId);

    /// <summary>
    /// Called after the server has applied the raid result to the PMC profile
    /// (so the inventory already reflects what was lost on death).
    /// </summary>
    public void OnPmcRaidEnd(MongoId sessionId, SptProfile profile, EndLocalRaidRequestData request, bool isDead, bool isSurvived, bool isTransfer)
    {
        lock (_gate)
        {
            // 1.3.1: out of the raid (a transit's next leg starts it again). Cards held back while
            // this player was in the raid are settled once this raid's end is written down.
            if (!isTransfer)
            {
                _inRaid.Remove(sessionId.ToString());
            }

            var pmc = profile.CharacterData?.PmcData;
            var a = accounts.TryGet(profile);
            if (pmc == null || a == null)
            {
                ResolveAwayCards();
                return;
            }

            ApplyPendingRep(sessionId, a);
            var raidItems = request.Results?.Profile?.Inventory?.Items;
            var exit = request.Results?.Result;
            var namedOut = ClaimCards(sessionId, a, raidItems, pmc.Inventory?.Items);

            // 1.2.55 (lovedoctor, Test 9.5: Kolontay's card went in the transit box on Streets and the
            // next leg's Kolontay was handed another by the pity): a named card sent home through a
            // transit or the BTR has come out of the raid, the same as one carried out.
            foreach (var item in request.TransferItems?.Values.Where(list => list != null).SelectMany(list => list) ?? Enumerable.Empty<Item>())
            {
                var tpl = item.Template.ToString();
                if (_namedByTpl.TryGetValue(tpl, out var sent) || _namedByDrained.TryGetValue(tpl, out sent))
                {
                    namedOut.Add(sent.Key);
                }
            }

            UpdatePity(sessionId, a, request, namedOut);

            // 1.2.50 (lovedoctor, Test 8): the personal card put in a transit's send-to-stash box goes
            // home by mail. Remember it, or the next leg's start takes it for lost.
            if (a.CardId != null && request.TransferItems != null
                && request.TransferItems.Values.Any(list => list?.Any(i => i.Id.ToString() == a.CardId) == true))
            {
                a.CardMailed = true;
                Debug($"personal card {a.CardId} sent home through the transit, balance {a.Balance} kept");
            }

            if (isTransfer)
            {
                a.Raid.InTransit = true;
                a.Raid.TransitTo = request.LocationTransit?.Location ?? "";
                a.Raid.TransitAt = NowUnix();
                return;
            }

            // 1.2.58 (lovedoctor: no client mod may get around the secure container rule): moves in raid
            // never reach the server, so a card put in the secure container, a wallet or a case
            // during the raid is only seen here. On death SPT keeps the secure container; a personal
            // card in a place it may not be is taken as lost on the body, like one in the pockets.
            if (isDead && pmc.Inventory?.Items != null)
            {
                var inv = pmc.Inventory.Items;
                var barred = inv.Where(i => _personal.Contains(i.Template.ToString()) && IsBarredPlace(inv, i.ParentId, i.SlotId))
                    .Select(i => i.Id.ToString()).ToHashSet();
                if (barred.Count > 0)
                {
                    inv.RemoveAll(i => barred.Contains(i.Id.ToString()));
                    logger.Info($"[Akula] personal card(s) {string.Join(", ", barred)} were in a secure container, wallet or case at death: lost with the body");
                }
            }

            var extracted = !isDead && (isSurvived || exit == ExitStatus.RUNNER);
            var carried = a.CardId != null && raidItems != null && raidItems.Any(i => i.Id.ToString() == a.CardId);
            var anyCard = raidItems != null && raidItems.Any(i => _personal.Contains(i.Template.ToString()));

            // The personal card did not come home: the balance on it is gone.
            if (a.CardMailed)
            {
                carried = false; // safe in the mail, but not carried out of this raid
            }
            else if (a.CardId != null && pmc.Inventory?.Items?.Any(i => i.Id.ToString() == a.CardId) != true)
            {
                // 1.3.1 (lovedoctor, Fika): only a death with the card on the body loses it here. A card
                // that is simply not on the player (handed to a teammate, or dropped and left) waits:
                // ResolveAwayCards keeps it theirs while someone holds it, and loses it only once it
                // turns up on nobody. A downed player revived by Keep Me Alive never reaches this.
                // Nobody else in a raid and nobody holding it (always so without Fika): lost here and
                // now, in the same order as before 1.3.1.
                if ((isDead && raidItems?.Any(i => i.Id.ToString() == a.CardId) == true)
                    || (_inRaid.Count == 0 && HolderOf(a.CardId, sessionId) == null))
                {
                    OnCardLost(sessionId, pmc, a);
                }
                else if (a.CardAwaySince == 0)
                {
                    a.CardAwaySince = NowUnix();
                    Debug($"personal card {a.CardId} not on the player at the raid's end ({(isDead ? "died without it" : "came out without it")}): waiting to see who has it, balance {a.Balance} kept");
                }

                carried = false;
            }

            if (extracted && carried)
            {
                foreach (var (condId, def) in OpenObjectives(pmc, a, "swipe_survive"))
                {
                    if (a.Raid.FreshSwipes >= Math.Max(1, def.Param))
                    {
                        Bump(a, condId, def, 1);
                    }
                }

                foreach (var (condId, def) in OpenObjectives(pmc, a, "extract_balance"))
                {
                    if (a.Balance >= def.Param)
                    {
                        a.Objectives[condId] = def.Value;
                    }
                }
            }

            if (extracted)
            {
                AddObjective(pmc, a, "survive", 1);
                if (!anyCard)
                {
                    AddObjective(pmc, a, "survive_nocard", 1);
                }
            }

            foreach (var (condId, def) in ActiveObjectives(pmc, "survive_streak"))
            {
                if (extracted)
                {
                    if (Open(a, condId, def))
                    {
                        Bump(a, condId, def, 1);
                    }
                }
                else
                {
                    a.Objectives[condId] = 0;
                }
            }

            CompleteRaid(sessionId, profile, pmc, a, extracted);
            SyncQuestFlags(pmc, a);
            ResolveAwayCards();
        }
    }

    /// <summary>Scav raids count for the debt clock too; a scav cannot carry the personal card.</summary>
    public void OnScavRaidEnd(MongoId sessionId, EndLocalRaidRequestData request, bool isTransfer)
    {
        lock (_gate)
        {
            if (!isTransfer)
            {
                _inRaid.Remove(sessionId.ToString()); // 1.3.1, as in OnPmcRaidEnd
            }

            var profile = profileHelper.GetFullProfile(sessionId);
            var pmc = profile?.CharacterData?.PmcData;
            var a = accounts.TryGet(profile);
            if (profile == null || pmc == null || a == null)
            {
                if (!isTransfer)
                {
                    ResolveAwayCards();
                }

                return;
            }

            ApplyPendingRep(sessionId, a);
            var namedOut = ClaimCards(sessionId, a, request.Results?.Profile?.Inventory?.Items, null);
            // A dead scav keeps nothing, so only a survived (or transiting) scav resets a counter.
            if (!isTransfer && request.Results?.Result is not (ExitStatus.SURVIVED or ExitStatus.RUNNER))
            {
                namedOut.Clear();
            }

            UpdatePity(sessionId, a, request, namedOut);
            if (isTransfer)
            {
                a.Raid.InTransit = true;
                a.Raid.TransitTo = request.LocationTransit?.Location ?? "";
                a.Raid.TransitAt = NowUnix();
                return;
            }

            // A scav raid breaks a "consecutive survival" streak only by dying.
            var died = request.Results?.Result is ExitStatus.KILLED or ExitStatus.MISSINGINACTION;
            if (died)
            {
                foreach (var (condId, _) in ActiveObjectives(pmc, "survive_streak"))
                {
                    a.Objectives[condId] = 0;
                }
            }

            CompleteRaid(sessionId, profile, pmc, a, !died);
            ResolveAwayCards();
        }
    }

    /// <summary>One completed raid, survived, died or ran through: the clock ticks.</summary>
    private void CompleteRaid(MongoId sessionId, SptProfile profile, PmcData pmc, AkulaAccount a, bool extracted)
    {
        a.RaidCount++;
        a.Raid.InTransit = false;

        if (a.Loan != null)
        {
            // "Carry the loan through N raids": counted for the quest whose borrow step took this loan.
            foreach (var (condId, def) in OpenObjectives(pmc, a, "loan_raids"))
            {
                var borrow = BorrowFor(condId, def);
                if (borrow != null && a.LoanTracks.TryGetValue(borrow, out var tracked) && tracked == a.Loan.Id
                    && (def.Param < 1 || extracted))
                {
                    Bump(a, condId, def, 1);
                }
            }

            TickDebt(sessionId, a);
        }

        // One-raid steps that were not finished this raid start over.
        ResetRaidScoped(pmc, a);

        TryUnlock(sessionId, pmc, a);
        AdoptStashCards(sessionId, a, pmc, matchOrphans: true);
        PruneCards(a, profile);
    }

    /// <summary>
    /// The 1.2.0 schedule, counted in raids since the loan was taken:
    /// 1 reminder, 2 warning (interest so far at the base rate), 3 overdue: standing -0.10 and
    /// double interest, 4 standing -0.15, 5 on: the boys come every raid and the rate keeps
    /// climbing one step per raid, with no ceiling.
    /// </summary>
    private void TickDebt(MongoId sessionId, AkulaAccount a)
    {
        var loan = a.Loan!;
        var e = Data.Economy;

        loan.RaidsInDebt++;
        loan.RaidsHeld++;

        var n = loan.RaidsInDebt;
        var rate = loan.Rate * InterestMultiplier(n);
        var interest = loan.Owed * rate;
        loan.Owed += interest;
        loan.InterestSinceReset += interest;

        var values = new Dictionary<string, string>
        {
            ["owed"] = Money(loan.Owed),
            ["rate"] = Percent(loan.Rate * InterestMultiplier(n + 1))
        };

        if (n == 1)
        {
            Mail(sessionId, "loan_reminder", values);
        }
        else if (n == e.DueRaids)
        {
            Mail(sessionId, "loan_warning", values);
        }
        else if (n == e.DueRaids + 1)
        {
            loan.Penalty = true;
            loan.WentOverdue = true;
            AddRep(sessionId, e.RepHitDue);
            Mail(sessionId, "loan_overdue", values);
        }
        else if (n == e.DueRaids + 2)
        {
            AddRep(sessionId, e.RepHitAfter);
            Mail(sessionId, "loan_collectors", values);
        }
        else if (n == e.DueRaids + 3)
        {
            Mail(sessionId, "loan_boys", values);
        }

        Debug($"debt tick: raid {n} in debt, owed {loan.Owed:0}, rate {rate:P1}");
    }

    /// <summary>How many times the base rate a loan pays on its n-th raid.</summary>
    private int InterestMultiplier(int raidsInDebt)
    {
        var due = Math.Max(1, Data.Economy.DueRaids);
        if (raidsInDebt <= due)
        {
            return 1;
        }

        return raidsInDebt <= due + 2 ? 2 : raidsInDebt - due;
    }

    private void TryUnlock(MongoId sessionId, PmcData pmc, AkulaAccount a)
    {
        if (!a.Locked || a.Loan != null)
        {
            return;
        }

        a.Locked = false;
        Mail(sessionId, "unlocked", new());
    }

    // ----------------------------------------------------------------------------------------
    // Proof of Loyalty: five quests after losing a card from Hammerhead up
    // ----------------------------------------------------------------------------------------

    /// <summary>The Proof of Loyalty chain for a lost card of this tier (Hammerhead and up).</summary>
    private List<string> ProofChain(int lostTier) =>
        Data.Quests.Proof.GetValueOrDefault(Math.Clamp(lostTier, 2, 5).ToString(CultureInfo.InvariantCulture)) ?? new List<string>();
    /// <summary>Opens the chain afresh: any earlier run of it is cleared from the profile.</summary>
    private void StartProof(PmcData pmc, AkulaAccount a, int lostTier)
    {
        pmc.Quests?.RemoveAll(q => _proofQuests.Contains(q.QId.ToString()));
        RemoveQuestCounters(pmc, _proofQuests);
        foreach (var questId in _proofQuests)
        {
            ResetObjectivesForQuest(a, questId);
        }

        a.Proof.Status = "offered";
        a.Proof.OfferedAtRaid = a.RaidCount;
        a.Proof.LostTier = lostTier;
    }

    /// <summary>The chain is done: Akula issues the card one tier below the one that was lost.</summary>
    private void FinishProof(MongoId sessionId, AkulaAccount a)
    {
        a.Proof.Status = "succeeded";
        var tier = Tier(Math.Max(1, a.Proof.LostTier - 1));
        var card = new Item
        {
            Id = new MongoId(),
            Template = new MongoId(tier.PersonalTpl),
            Upd = new Upd { StackObjectsCount = 1, SpawnedInSession = false }
        };

        var text = Text("akula_msg_pol_card", Data.Messages.GetValueOrDefault("pol_card", ""))
            .Replace("{tier}", Text($"akula_tier_{tier.Tier}", tier.Name), StringComparison.Ordinal);
        try
        {
            mailSendService.SendDirectNpcMessageToPlayer(sessionId, _trader.ToString(), MessageType.MessageWithItems,
                text, new List<Item> { card }, 30L * 24 * 3600);
        }
        catch (Exception ex)
        {
            logger.Warning($"[Akula] Could not deliver the Proof of Loyalty card: {ex.Message}");
        }
    }

    // ----------------------------------------------------------------------------------------
    // Quests
    // ----------------------------------------------------------------------------------------

    public void OnQuestAccepted(MongoId sessionId, PmcData pmc, string questId)
    {
        lock (_gate)
        {
            var a = accounts.Get(sessionId);
            ResetObjectivesForQuest(a, questId);
        }
    }

    /// <summary>Server-side check of the custom objectives before a quest is handed in.</summary>
    public bool ObjectivesComplete(MongoId sessionId, string questId)
    {
        var a = accounts.TryGet(profileHelper.GetFullProfile(sessionId));
        foreach (var (condId, def) in Data.Quests.Objectives)
        {
            if (def.Quest != questId)
            {
                continue;
            }

            if (a == null || Progress(a, condId, def) + 1e-6 < def.Value)
            {
                return false;
            }
        }

        return true;
    }

    public void OnQuestCompleted(MongoId sessionId, PmcData pmc, string questId, ItemEventRouterResponse? output = null)
    {
        lock (_gate)
        {
            var a = accounts.Get(sessionId);

            if (Data.Quests.Main.Count > 0 && questId == Data.Quests.Main[0])
            {
                // First Account issues the Minnow card; it binds once it reaches the stash.
                a.OwnedTier = Math.Max(a.OwnedTier, 1);
                if (a.CardTier == 0)
                {
                    a.CardTier = 1;
                }

                SyncPersonalCard(sessionId, pmc, a, allowLoss: false);
            }
            else if (Data.Quests.CardQuests.TryGetValue(questId, out var tier))
            {
                // A band's final quest: the new card arrives as the quest reward and becomes
                // the account's card once it is in the stash (SwitchToEarnedCard).
                a.OwnedTier = Math.Max(a.OwnedTier, tier);
                TakeBackOldCards(sessionId, pmc, a, tier, output);
                SyncPersonalCard(sessionId, pmc, a, allowLoss: false);
                Mail(sessionId, "tier_issued", new() { ["tier"] = Text($"akula_tier_{tier}", Tier(tier).Name) });
            }
            else if (a.Proof.Status == "offered" && ProofChain(a.Proof.LostTier) is { Count: > 0 } chain && questId == chain[^1])
            {
                FinishProof(sessionId, a);
            }
            else if (_repeatables.TryGetValue(questId, out var repeatable))
            {
                AddGoodwill(sessionId, pmc, repeatable.Kind == "weekly" ? Data.Economy.WeeklyRep : Data.Economy.DailyRep);
            }

            ResetObjectivesForQuest(a, questId);
        }
    }

    // Dailies and weeklies --------------------------------------------------------------------

    private static long NowUnix() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    /// <summary>1.2.31 (lovedoctor): a daily runs 24 hours from when it is handed out, a weekly 7 days.</summary>
    private static long BoardLength(string kind) => kind == "daily" ? 86400 : 7 * 86400;

    /// <summary>
    /// 1.2.31 (lovedoctor): the next task(s) for a board. Drawn from those the account tier allows,
    /// never the same kind of job as the board's last task (wash after wash, repair after
    /// repair), and on a multi-task board no two of one kind. The draw is seeded by the time it
    /// is made, so a restart does not reroll it.
    /// </summary>
    private List<string> DrawBoard(MongoId sessionId, AkulaAccount a, string kind, int count, long seed, IEnumerable<string>? exclude = null)
    {
        var tier = Math.Max(1, a.OwnedTier);
        var skip = new HashSet<string>(exclude ?? Enumerable.Empty<string>());
        var last = a.BoardLast.GetValueOrDefault(kind);
        var lastCat = last != null && _repeatables.TryGetValue(last, out var lastDef) ? lastDef.Category : null;
        // Every kind of job is as likely as any other, however many tasks it has.
        var pool = Data.Quests.Repeatables
            .Where(r => r.Kind == kind && r.MinTier <= tier && tier <= r.MaxTier && !skip.Contains(r.Quest))
            .OrderBy(r => StableHash($"{sessionId}|{kind}|{seed}|cat|{r.Category}"))
            .ThenBy(r => StableHash($"{sessionId}|{kind}|{seed}|{r.Quest}"))
            .ToList();

        var picked = new List<RepeatableDef>();
        foreach (var pass in new Func<RepeatableDef, bool>[]
                 {
                     r => r.Quest != last && r.Category != lastCat && picked.All(p => p.Category != r.Category),
                     r => r.Quest != last && picked.All(p => p.Category != r.Category),
                     r => true
                 })
        {
            foreach (var r in pool)
            {
                if (picked.Count >= count)
                {
                    break;
                }

                if (!picked.Contains(r) && pass(r))
                {
                    picked.Add(r);
                }
            }
        }

        if (picked.Count > 0)
        {
            a.BoardLast[kind] = picked[^1].Quest;
        }

        return picked.Select(r => r.Quest).ToList();
    }

    private static long StableHashSeed(string s) => (long)(StableHash(s) & long.MaxValue);

    private static ulong StableHash(string s)
    {
        // FNV-1a: string.GetHashCode changes every time the server starts.
        var hash = 14695981039346656037UL;
        foreach (var c in s)
        {
            hash = (hash ^ c) * 1099511628211UL;
        }

        return hash;
    }

    /// <summary>
    /// On profile load: a new day or week clears the old repeatables (done or not) so the new
    /// draw can be taken, and quests from earlier versions are taken out.
    /// </summary>
    public void OnProfileLoad(MongoId sessionId)
    {
        lock (_gate)
        {
            var profile = profileHelper.GetFullProfile(sessionId);
            var pmc = profile?.CharacterData?.PmcData;
            var a = accounts.TryGet(profile);
            if (pmc == null || a == null)
            {
                return;
            }

            // 1.2.31: whatever Akula counted since the client last loaded the profile shows in it.
            SyncQuestFlags(pmc, a);
            GrandfatherSales(sessionId, pmc, a);

            // 1.2.60 (lovedoctor, final test: a second Great White loss showed no Proof of Loyalty, and
            // finished chains piled up under "Show completed"): a finished chain stayed in the profile
            // as a record, so the next login loaded those quests as done and a new run of the same
            // tier looked finished. Only the chain that is running stays in the profile.
            var running = a.Proof.Status == "offered" ? ProofChain(a.Proof.LostTier).ToHashSet() : new HashSet<string>();
            var stale = _proofQuests.Where(q => !running.Contains(q)).ToHashSet();
            var cleared = pmc.Quests?.RemoveAll(q => stale.Contains(q.QId.ToString())) ?? 0;
            if (cleared > 0)
            {
                RemoveQuestCounters(pmc, stale);
                foreach (var questId in stale)
                {
                    ResetObjectivesForQuest(a, questId);
                }

                Debug($"profile load: cleared {cleared} finished Proof of Loyalty quest entries");
            }

            // 1.2.29: dailies and weeklies turn over in SyncBoards (Operational tasks), not here.
            var clear = new HashSet<string>(Data.Quests.Retired);
            if (clear.Count == 0)
            {
                return;
            }

            var removed = pmc.Quests?.RemoveAll(q => clear.Contains(q.QId.ToString())) ?? 0;
            RemoveQuestCounters(pmc, clear);
            foreach (var questId in clear)
            {
                ResetObjectivesForQuest(a, questId);
            }

            if (a.Locked && a.Loan == null)
            {
                a.Locked = false;
            }

            if (removed > 0)
            {
                Debug($"profile load: cleared {removed} repeatable/retired quest entries");
            }
        }
    }

    private static void RemoveQuestCounters(PmcData pmc, ICollection<string> questIds)
    {
        var counters = pmc.TaskConditionCounters;
        if (counters == null)
        {
            return;
        }

        foreach (var key in counters.Where(kv => kv.Value?.SourceId != null && questIds.Contains(kv.Value.SourceId.ToString()!)).Select(kv => kv.Key).ToList())
        {
            counters.Remove(key);
        }
    }

    /// <summary>
    /// 1.2.65 (lovedoctor: The Wall should appear, locked, the moment the last Great White task is done,
    /// and show only what is still missing): SPT leaves a task out of the client's list while a
    /// standing start condition is unmet, so the client never shows it as locked. Akula's tasks with
    /// a standing gate go back in once every task they follow is complete; the game then shows them
    /// locked with "Standing with Akula" under "Task unlock requirements" (it lists unmet conditions
    /// only), and unlocks them by itself when the standing is reached. Because a hand-in sends the
    /// difference between two lists, the last prerequisite's hand-in delivers the task at once.
    /// </summary>
    public void ShowStandingLocked(MongoId sessionId, List<Quest> quests)
    {
        _standingGated ??= Data.Quests.Main
            .Where(id => templateTable.Quests.TryGetValue(new MongoId(id), out var q)
                         && q.Conditions?.AvailableForStart?.Any(c => c.ConditionType == "TraderStanding") == true)
            .ToList();
        if (_standingGated.Count == 0)
        {
            return;
        }

        var pmc = profileHelper.GetPmcProfile(sessionId);
        if (pmc?.Quests == null)
        {
            return;
        }

        var done = pmc.Quests.Where(q => q.Status == QuestStatusEnum.Success).Select(q => q.QId.ToString()).ToHashSet();
        foreach (var id in _standingGated)
        {
            if (quests.Any(q => q.Id.ToString() == id) || !templateTable.Quests.TryGetValue(new MongoId(id), out var template))
            {
                continue;
            }

            var follows = template.Conditions!.AvailableForStart!
                .Where(c => c.ConditionType == "Quest" && c.Target != null)
                .SelectMany(c => c.Target!.IsList ? c.Target.List ?? new List<string>() : new List<string> { c.Target.Item! })
                .ToList();
            if (follows.Count == 0 || !follows.All(done.Contains))
            {
                continue;
            }

            var copy = jsonUtil.Deserialize<Quest>(jsonUtil.Serialize(template)!);
            if (copy != null)
            {
                quests.Add(copy);
            }
        }
    }

    private List<string>? _standingGated;

    /// <summary>Quest ids this player should not see in Akula's task list right now.</summary>
    public HashSet<string> HiddenQuests(MongoId sessionId)
    {
        var hidden = new HashSet<string>(Data.Quests.Retired);
        var profile = profileHelper.GetFullProfile(sessionId);
        var a = accounts.TryGet(profile);
        // Taken or finished; an "available" entry alone does not count.
        var present = (profile?.CharacterData?.PmcData?.Quests ?? new List<QuestStatus>())
            .Where(q => q.Status is QuestStatusEnum.Started or QuestStatusEnum.AvailableForFinish
                or QuestStatusEnum.Success or QuestStatusEnum.Fail)
            .Select(q => q.QId.ToString())
            .ToHashSet();

        // Proof of Loyalty only while it runs, and only the chain for the tier that was lost.
        // 1.2.60 (lovedoctor): a finished chain is no longer kept as a record under "Show completed";
        // the last quest of the chain stays visible until the next profile load clears it.
        var running = a?.Proof.Status == "offered" ? ProofChain(a.Proof.LostTier).ToHashSet() : new HashSet<string>();
        hidden.UnionWith(_proofQuests.Where(q => !running.Contains(q) && !present.Contains(q)));

        // 1.2.29: dailies and weeklies live on the Operational tasks boards (SyncBoards), never
        // in the ordinary task list.
        hidden.UnionWith(_repeatables.Keys);
        return hidden;
    }

    // Operational tasks (1.2.29, lovedoctor) --------------------------------------------------------
    // Akula's dailies and weeklies sit in pmcData.RepeatableQuests, on boards of their own (SPT
    // only runs the boards named in its quest config, and its Weekly opens at level 15). The
    // client files every board's quests under the trader's Operational tasks. The quest
    // templates stay in the database (rewards, hand-in) but are hidden from the task list.

    private const string DailyBoard = "AkulaDaily";
    private const string WeeklyBoard = "AkulaWeekly";
    private static readonly MongoId DailyBoardId = new("6b2a0c0000000000000ad001");
    private static readonly MongoId WeeklyBoardId = new("6b2a0c0000000000000ad007");

    /// <summary>Repeatables open once the Minnow band's card quest (the Hammerhead) is done.</summary>
    private bool BoardsUnlocked(PmcData pmc)
    {
        var minnowCard = Data.Quests.CardQuests.Where(kv => kv.Value == 2).Select(kv => kv.Key).FirstOrDefault();
        return minnowCard != null && pmc.Quests?.Any(q => q.QId.ToString() == minnowCard && q.Status == QuestStatusEnum.Success) == true;
    }

    /// <summary>The board layout this build hands out; an older one is turned over once.</summary>
    private const int BoardsVersion = 1;

    /// <summary>
    /// Puts Akula's boards in the profile and in the list the client gets, turning a board over
    /// when its timer runs out: its task (taken or not, done or not) goes and the next comes in.
    /// 1.2.31 (lovedoctor): one task per board, on a timer that starts when the task is handed out
    /// (24 hours for the daily, 7 days for the weekly), as the traders' own tasks run.
    /// </summary>
    public void SyncBoards(MongoId sessionId, List<PmcDataRepeatableQuest>? result)
    {
        lock (_gate)
        {
            var profile = profileHelper.GetFullProfile(sessionId);
            var pmc = profile?.CharacterData?.PmcData;
            var a = accounts.TryGet(profile);
            if (pmc == null)
            {
                return;
            }

            pmc.RepeatableQuests ??= new List<PmcDataRepeatableQuest>();
            var unlocked = a != null && BoardsUnlocked(pmc);
            var now = NowUnix();
            var migrate = a != null && a.BoardsVersion < BoardsVersion;
            foreach (var (kind, name, id) in new[]
                     {
                         ("daily", DailyBoard, DailyBoardId),
                         ("weekly", WeeklyBoard, WeeklyBoardId)
                     })
            {
                var end = now + BoardLength(kind);
                var board = pmc.RepeatableQuests.FirstOrDefault(b => b.Name == name);
                if (!unlocked)
                {
                    if (board != null)
                    {
                        pmc.RepeatableQuests.Remove(board);
                    }

                    result?.RemoveAll(b => b.Name == name);
                    continue;
                }

                if (board == null)
                {
                    board = new PmcDataRepeatableQuest
                    {
                        Id = id, Name = name, EndTime = 0, FreeChanges = 0, FreeChangesAvailable = 0,
                        ActiveQuests = new List<RepeatableQuest>(), InactiveQuests = new List<RepeatableQuest>(),
                        ChangeRequirement = new Dictionary<MongoId, ChangeRequirement>()
                    };
                    pmc.RepeatableQuests.Add(board);
                }

                if (migrate || board.EndTime <= now)
                {
                    TurnOverBoard(sessionId, pmc, a!, board, kind, end);
                }

                if (result != null && !result.Any(b => b.Name == name))
                {
                    result.Add(board);
                }
            }

            if (unlocked && migrate)
            {
                a!.BoardsVersion = BoardsVersion;
            }
        }
    }

    private void TurnOverBoard(MongoId sessionId, PmcData pmc, AkulaAccount a, PmcDataRepeatableQuest board, string kind, long end)
    {
        var ofKind = _repeatables.Values.Where(r => r.Kind == kind).Select(r => r.Quest).ToHashSet();
        pmc.Quests?.RemoveAll(q => ofKind.Contains(q.QId.ToString()));
        RemoveQuestCounters(pmc, ofKind);
        foreach (var questId in ofKind)
        {
            ResetObjectivesForQuest(a, questId);
        }

        var count = Math.Max(1, kind == "daily" ? Data.Economy.DailyCount : Data.Economy.WeeklyCount);
        var draw = DrawBoard(sessionId, a, kind, count, end);
        board.ActiveQuests = draw.Select(q => BoardQuest(sessionId, q, board.Name!)).OfType<RepeatableQuest>().ToList();
        board.InactiveQuests = new List<RepeatableQuest>();
        board.ChangeRequirement = board.ActiveQuests.ToDictionary(q => q.Id, _ => FreeChange());
        board.EndTime = end;
        if (kind == "daily")
        {
            a.DailyPeriod = end;
        }
        else
        {
            a.WeeklyPeriod = end;
        }

        Debug($"{board.Name}: new task until {end}: {string.Join(", ", draw.Select(q => $"{q} ({_repeatables[q].Category})"))}");
    }

    /// <summary>
    /// 1.2.30: the hand-in that opens the boards (the Minnow band's card quest) carries them to
    /// the client, which otherwise asks for boards only when the menu loads.
    /// </summary>
    public void PushBoardsIfOpened(MongoId sessionId, string questId, ItemEventRouterResponse? output)
    {
        if (output?.ProfileChanges == null || !output.ProfileChanges.TryGetValue(sessionId, out var changes) || changes == null
            || !Data.Quests.CardQuests.TryGetValue(questId, out var tier) || tier != 2)
        {
            return;
        }

        var boards = new List<PmcDataRepeatableQuest>();
        SyncBoards(sessionId, boards);
        changes.RepeatableQuests ??= new List<PmcDataRepeatableQuest>();
        changes.RepeatableQuests.AddRange(boards.Where(b => b.Name is DailyBoard or WeeklyBoard));
        Debug($"operational tasks open: {string.Join(", ", boards.Select(b => $"{b.Name} ({b.ActiveQuests?.Count ?? 0})"))}");
    }

    private static ChangeRequirement FreeChange() => new() { ChangeCost = new List<ChangeCost>(), ChangeStandingCost = 0 };

    /// <summary>A board copy of a repeatable's quest template.</summary>
    private RepeatableQuest? BoardQuest(MongoId sessionId, string questId, string boardName)
    {
        if (!templateTable.Quests.TryGetValue(new MongoId(questId), out var template))
        {
            AkulaLog.Warn($"repeatable {questId} has no quest template");
            return null;
        }

        // RepeatableQuest has required members a plain quest lacks: add them before converting.
        if (System.Text.Json.Nodes.JsonNode.Parse(jsonUtil.Serialize(template)!) is not System.Text.Json.Nodes.JsonObject node)
        {
            return null;
        }

        node["changeCost"] = new System.Text.Json.Nodes.JsonArray();
        node["changeStandingCost"] = 0;
        node["sptRepatableGroupName"] = boardName;
        node["side"] = "Pmc";
        node["questStatus"] = new System.Text.Json.Nodes.JsonObject
        {
            ["id"] = new MongoId().ToString(), ["uid"] = sessionId.ToString(), ["qid"] = questId,
            ["startTime"] = 0, ["status"] = 1, ["statusTimers"] = new System.Text.Json.Nodes.JsonObject()
        };
        var quest = jsonUtil.Deserialize<RepeatableQuest>(node.ToJsonString());
        if (quest == null)
        {
            return null;
        }

        // The board itself decides who sees it; start conditions would only confuse the client.
        quest.Conditions.AvailableForStart = new List<QuestCondition>();
        return quest;
    }

    /// <summary>True when the quest is one of Akula's dailies or weeklies.</summary>
    public bool IsBoardQuest(string questId) => _repeatables.ContainsKey(questId);

    /// <summary>
    /// The board's Replace button: swaps an Akula task for another one of the same kind and tier
    /// that is not on the board, free of charge. False when there is none left to give.
    /// </summary>
    public bool ReplaceBoardQuest(MongoId sessionId, PmcData pmc, string questId, ItemEventRouterResponse output)
    {
        lock (_gate)
        {
            var a = accounts.TryGet(profileHelper.GetFullProfile(sessionId));
            var board = pmc.RepeatableQuests?.FirstOrDefault(b => b.ActiveQuests?.Any(q => q.Id.ToString() == questId) == true);
            if (a == null || board == null || !_repeatables.TryGetValue(questId, out var def))
            {
                return false;
            }

            // 1.2.31: the replacement is another kind of job than the one turned down.
            var onBoard = board.ActiveQuests!.Select(q => q.Id.ToString()).ToHashSet();
            var lastBefore = a.BoardLast.GetValueOrDefault(def.Kind);
            a.BoardLast[def.Kind] = questId;
            var next = DrawBoard(sessionId, a, def.Kind, 1, StableHashSeed($"swap|{board.EndTime}|{questId}"), onBoard).FirstOrDefault();
            var fresh = next != null ? BoardQuest(sessionId, next, board.Name!) : null;
            if (fresh == null)
            {
                if (lastBefore != null)
                {
                    a.BoardLast[def.Kind] = lastBefore;
                }

                return false;
            }

            board.ActiveQuests!.RemoveAll(q => q.Id.ToString() == questId);
            board.ChangeRequirement?.Remove(new MongoId(questId));
            pmc.Quests?.RemoveAll(q => q.QId.ToString() == questId);
            RemoveQuestCounters(pmc, new[] { questId });
            ResetObjectivesForQuest(a, questId);
            board.ActiveQuests.Add(fresh);
            board.ChangeRequirement ??= new Dictionary<MongoId, ChangeRequirement>();
            board.ChangeRequirement[fresh.Id] = FreeChange();

            var changes = output.ProfileChanges[sessionId];
            changes.RepeatableQuests ??= new List<PmcDataRepeatableQuest>();
            changes.RepeatableQuests.Add(board);
            Debug($"{board.Name}: {questId} replaced by {fresh.Id}");
            return true;
        }
    }

    // Objective bookkeeping -------------------------------------------------------------------

    private IEnumerable<(string CondId, ObjectiveDef Def)> ActiveObjectives(PmcData pmc, string type)
    {
        foreach (var (condId, def) in Data.Quests.Objectives)
        {
            if (def.Type == type && IsQuestActive(pmc, def.Quest))
            {
                yield return (condId, def);
            }
        }
    }

    private static bool IsQuestActive(PmcData pmc, string questId)
    {
        var status = pmc.Quests?.FirstOrDefault(q => q.QId.ToString() == questId)?.Status;
        return status is QuestStatusEnum.Started or QuestStatusEnum.AvailableForFinish;
    }

    /// <summary>Active objectives of this type whose earlier steps are done.</summary>
    private IEnumerable<(string CondId, ObjectiveDef Def)> OpenObjectives(PmcData pmc, AkulaAccount a, string type) =>
        ActiveObjectives(pmc, type).Where(o => Open(a, o.CondId, o.Def)).ToList();

    /// <summary>The step a loan's sub-steps sit at in their quest (they are numbered step*10+k).</summary>
    private static int OuterStep(ObjectiveDef def) => def.Local ? def.Step / 10 : def.Step;

    /// <summary>
    /// Whether progress may count yet. In an ordered quest every earlier step must be done;
    /// a loan's own three steps (borrow, carry, repay) are always in order.
    /// </summary>
    private bool Open(AkulaAccount a, string condId, ObjectiveDef def)
    {
        var questOrdered = def.Ordered && (!def.Local || Data.Quests.Objectives.Values
            .Any(o => o.Quest == def.Quest && !o.Local && o.Ordered));
        foreach (var (otherId, other) in Data.Quests.Objectives)
        {
            if (otherId == condId || other.Quest != def.Quest)
            {
                continue;
            }

            var earlier = (questOrdered && OuterStep(other) < OuterStep(def))
                          || (def.Local && other.Local && OuterStep(other) == OuterStep(def) && other.Step < def.Step);
            if (earlier && Progress(a, otherId, other) + 1e-6 < other.Value)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The borrow step a loan's carry or repay step belongs to.</summary>
    private string? BorrowFor(string condId, ObjectiveDef def)
    {
        string? fallback = null;
        foreach (var (otherId, other) in Data.Quests.Objectives)
        {
            if (other.Quest != def.Quest || other.Type != "borrow")
            {
                continue;
            }

            if (def.Local && other.Local && OuterStep(other) == OuterStep(def))
            {
                return otherId;
            }

            fallback ??= otherId;
        }

        return fallback;
    }

    /// <summary>A loan step failed (repaid too soon, or late for "on time"): the whole loan block starts over.</summary>
    private void ResetLoanBlock(AkulaAccount a, string condId, ObjectiveDef def)
    {
        foreach (var (otherId, other) in Data.Quests.Objectives)
        {
            if (other.Quest == def.Quest && other.Type is "borrow" or "loan_raids" or "repay" or "repay_ontime"
                && (!def.Local || OuterStep(other) == OuterStep(def)))
            {
                a.Objectives[otherId] = 0;
                a.LoanTracks.Remove(otherId);
            }
        }
    }

    private static readonly HashSet<string> RaidScopedTypes = new()
    {
        "repair_maps", "raid_repair", "raid_swipe", "swipe_maps", "swipe_repaired", "survive", "survive_nocard"
    };

    /// <summary>
    /// At the end of a raid: one-raid counters that did not reach their target, and one-raid
    /// groups with any member short, go back to zero.
    /// </summary>
    private void ResetRaidScoped(PmcData pmc, AkulaAccount a)
    {
        var groups = new Dictionary<string, List<(string Id, ObjectiveDef Def)>>();
        foreach (var (condId, def) in Data.Quests.Objectives)
        {
            if (!IsQuestActive(pmc, def.Quest))
            {
                continue;
            }

            if (def.Group.Length > 0)
            {
                if (!groups.TryGetValue(def.Group, out var list))
                {
                    groups[def.Group] = list = new();
                }

                list.Add((condId, def));
            }
            else if (RaidScopedTypes.Contains(def.Type) && Progress(a, condId, def) + 1e-6 < def.Value)
            {
                a.Objectives[condId] = 0;
            }
        }

        foreach (var members in groups.Values)
        {
            if (members.Any(m => Progress(a, m.Id, m.Def) + 1e-6 < m.Def.Value))
            {
                foreach (var (id, _) in members)
                {
                    a.Objectives[id] = 0;
                }
            }
        }
    }

    private void AddObjective(PmcData pmc, AkulaAccount a, string type, double amount)
    {
        foreach (var (condId, def) in OpenObjectives(pmc, a, type))
        {
            Bump(a, condId, def, amount);
        }
    }

    /// <summary>For "N of something this raid": progress is the raid's count so far.</summary>
    private void SetObjective(PmcData pmc, AkulaAccount a, string type, double value)
    {
        foreach (var (condId, def) in OpenObjectives(pmc, a, type))
        {
            a.Objectives[condId] = Math.Max(a.Objectives.GetValueOrDefault(condId), Math.Min(def.Value, value));
        }
    }

    private static void Bump(AkulaAccount a, string condId, ObjectiveDef def, double amount)
    {
        a.Objectives[condId] = Math.Min(def.Value, a.Objectives.GetValueOrDefault(condId) + amount);
    }

    private void ResetObjectives(PmcData pmc, AkulaAccount a, string type)
    {
        foreach (var (condId, _) in ActiveObjectives(pmc, type))
        {
            a.Objectives[condId] = 0;
        }
    }

    private void ResetObjectivesForQuest(AkulaAccount a, string questId)
    {
        foreach (var (condId, def) in Data.Quests.Objectives)
        {
            if (def.Quest == questId)
            {
                a.Objectives.Remove(condId);
                a.LoanTracks.Remove(condId);
                a.WashPools.Remove(condId);
                a.ObjectiveMaps.Remove(condId);
            }
        }
    }

    private HashSet<string>? _akulaOnlyQuests;

    /// <summary>Quests whose every hand-in condition is an Akula objective (no items, no kills).</summary>
    private HashSet<string> AkulaOnlyQuests()
    {
        if (_akulaOnlyQuests != null)
        {
            return _akulaOnlyQuests;
        }

        var result = new HashSet<string>();
        foreach (var questId in Data.Quests.Objectives.Values.Select(d => d.Quest).Distinct())
        {
            if (templateTable.Quests.TryGetValue(new MongoId(questId), out var template)
                && template.Conditions?.AvailableForFinish is { Count: > 0 } finish
                && finish.All(c => c.ConditionType == AkulaIds.ConditionType))
            {
                result.Add(questId);
            }
        }

        return _akulaOnlyQuests = result;
    }

    /// <summary>
    /// 1.2.31 (lovedoctor: Two Machines showed done only after a game restart; survive steps only
    /// in the main menu): writes Akula's count into the profile the client loads. A met
    /// objective is listed in the quest's completed conditions, and a quest made only of Akula
    /// objectives moves to "ready to hand in" (and back, if a count falls again).
    /// </summary>
    public void SyncQuestFlags(PmcData pmc, AkulaAccount a)
    {
        if (pmc.Quests == null)
        {
            return;
        }

        var akulaOnly = AkulaOnlyQuests();
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        foreach (var quest in pmc.Quests)
        {
            if (quest.Status is not (QuestStatusEnum.Started or QuestStatusEnum.AvailableForFinish))
            {
                continue;
            }

            var questId = quest.QId.ToString();
            var all = true;
            var any = false;
            foreach (var (condId, def) in Data.Quests.Objectives)
            {
                if (def.Quest != questId)
                {
                    continue;
                }

                any = true;
                quest.CompletedConditions ??= new List<string>();
                var met = Progress(a, condId, def) + 1e-6 >= def.Value;
                if (met && !quest.CompletedConditions.Contains(condId))
                {
                    quest.CompletedConditions.Add(condId);
                }
                else if (!met)
                {
                    quest.CompletedConditions.Remove(condId);
                    all = false;
                }
            }

            if (!any || !akulaOnly.Contains(questId))
            {
                continue;
            }

            var target = all ? QuestStatusEnum.AvailableForFinish : QuestStatusEnum.Started;
            if (quest.Status != target)
            {
                quest.Status = target;
                quest.StatusTimers ??= new Dictionary<QuestStatusEnum, double>();
                quest.StatusTimers[target] = now;
                Debug($"quest {questId} {(all ? "ready to hand in" : "back in progress")} (Akula's count)");
            }
        }
    }

    private static double Progress(AkulaAccount a, string condId) => a.Objectives.GetValueOrDefault(condId);

    /// <summary>Progress including the computed objectives (card ownership).</summary>
    public double Progress(AkulaAccount a, string condId, ObjectiveDef def)
    {
        if (def.Type == "own_tier")
        {
            // 1.2.64 (lovedoctor: Whale Credit ticked "hold a Great White" with no Great White on him): the
            // card he holds now, not the highest tier he ever earned (that one survives Proof of Loyalty).
            return a.CardId != null && a.CardTier >= def.Param ? def.Value : 0;
        }

        return a.Objectives.GetValueOrDefault(condId);
    }

    // ----------------------------------------------------------------------------------------
    // Purchases (tier upgrades and replacements)
    // ----------------------------------------------------------------------------------------

    /// <summary>What this player may buy from the card counter right now.</summary>
    /// <remarks>
    /// Cards are earned by quests now. The counter sells two things: a restore of the highest
    /// tier the account has earned, to a player holding a lower card (after Proof of Loyalty),
    /// and a Minnow replacement to a player holding none. A restore costs 5% of the tier's
    /// capacity, five times that while standing sits below the line.
    /// </remarks>
    public (string? RestoreAssortId, long RestorePrice, string? ReplaceAssortId, long ReplacePrice) CardOffers(MongoId sessionId, PmcData pmc)
    {
        var a = accounts.Get(sessionId);
        SyncPersonalCard(sessionId, pmc, a, allowLoss: true);
        var proofRunning = a.Proof.Status == "offered";

        string? restore = null;
        long restorePrice = 0;
        // 1.2.35 (lovedoctor: the Hammerhead was for sale right after Open Water paid it out): no restore
        // while the earned card still sits in the mail; once it reaches the stash it binds on its own.
        if (a.CardId != null && a.CardTier < a.OwnedTier && !proofRunning && Tier(a.OwnedTier).UpgradeAssortId != null
            && !CardWaitingInMail(sessionId))
        {
            restore = Tier(a.OwnedTier).UpgradeAssortId;
            restorePrice = RestorePrice(a.OwnedTier, UnderLine(pmc));
        }

        string? replace = null;
        long price = 0;
        if (a.OwnedTier >= 1 && a.CardId == null && !proofRunning
            && !HoldsAnyOwnPersonalCard(sessionId, pmc) && !CardWaitingInMail(sessionId))
        {
            replace = Tier(1).ReplaceAssortId;
            price = (long)Math.Round(Capacity(1) * Data.Economy.ReplacementFraction);
        }

        return (restore, restorePrice, replace, price);
    }

    public long RestorePrice(int tier, bool underLine)
    {
        var price = Capacity(tier) * Data.Economy.ReplacementFraction;
        if (underLine)
        {
            price *= Math.Max(1, Data.Economy.UnderTierMultiplier);
        }

        return (long)Math.Round(price);
    }

    /// <summary>
    /// A personal card still sitting uncollected in a message (the First Account
    /// reward, for one). The player has a card; they just have not picked it up.
    /// </summary>
    private bool CardWaitingInMail(MongoId sessionId)
    {
        var dialogues = saveServer.GetProfile(sessionId)?.DialogueRecords;
        if (dialogues == null)
        {
            return false;
        }

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        foreach (var dialogue in dialogues.Values)
        {
            foreach (var message in dialogue.Messages ?? new List<Message>())
            {
                if (message.RewardCollected == true || message.Items?.Data == null)
                {
                    continue;
                }

                var expires = (message.DateTime ?? now) + (message.MaxStorageTime ?? 0);
                if (message.MaxStorageTime is > 0 && expires < now)
                {
                    continue;
                }

                if (message.Items.Data.Any(i => _personal.Contains(i.Template.ToString())))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private bool HoldsAnyOwnPersonalCard(MongoId sessionId, PmcData pmc)
    {
        var foreign = ForeignCardIds(sessionId);
        return pmc.Inventory?.Items?.Any(i => _personal.Contains(i.Template.ToString()) && !foreign.Contains(i.Id.ToString())) == true;
    }

    /// <summary>
    /// Some barters want looted cards that still carry at least a set balance. The game picks
    /// whichever cards of the right kind it finds first, so the payment is pointed at cards
    /// that qualify (the emptiest that do). Returns the error text when the stash has too few.
    /// </summary>
    public string? PickBarterCards(MongoId sessionId, PmcData pmc, ProcessBuyTradeRequestData request)
    {
        lock (_gate)
        {
            if (request.SchemeItems == null)
            {
                return null;
            }

            // The card kind (if any) whose cards must still carry a balance.
            string? minTpl = null;
            long min = 0;
            if (Data.Barters.TryGetValue(request.ItemId.ToString(), out var term)
                && Data.Looted.TryGetValue(term.Tier.ToString(CultureInfo.InvariantCulture), out var termTpl))
            {
                minTpl = termTpl;
                min = term.Min;
            }

            var items = pmc.Inventory?.Items ?? new List<Item>();
            var byId = items.ToDictionary(i => i.Id.ToString());
            // 1.2.42 (lovedoctor: a Salewa barter took one of his two Minnows over 30,000, and the Propital
            // barter then had too few): every looted card paid into any of his barters is the emptiest
            // of its kind that will do, not whichever the game grabbed first.
            var payingByTpl = request.SchemeItems
                .Where(s => byId.TryGetValue(s.Id.ToString(), out var item) && _lootedTier.ContainsKey(item.Template.ToString()))
                .GroupBy(s => byId[s.Id.ToString()].Template.ToString())
                .ToList();
            if (payingByTpl.Count == 0)
            {
                return null;
            }

            var a = accounts.Get(sessionId);
            AdoptStashCards(sessionId, a, pmc, matchOrphans: false);
            var picks = new List<(List<IdWithCount> Paying, List<Item> Cards)>();
            foreach (var group in payingByTpl)
            {
                var tpl = group.Key;
                var paying = group.ToList();
                var needed = (int)Math.Round(paying.Sum(s => s.Count ?? 1));
                var floor = tpl == minTpl ? min : 0;
                var usable = items
                    .Where(i => i.Template.ToString() == tpl
                                && a.Cards.TryGetValue(i.Id.ToString(), out var record) && record.Balance >= floor)
                    .OrderBy(i => a.Cards[i.Id.ToString()].Balance)
                    .ToList();
                if (usable.Count < needed)
                {
                    if (floor <= 0)
                    {
                        return null; // nothing to improve on; the game's own check answers
                    }

                    return string.Format(CultureInfo.InvariantCulture,
                        Text("akula_err_barter_balance", "Akula wants {0} cards carrying at least {1} each. Your stash holds {2} of them."),
                        needed, Money(floor), usable.Count);
                }

                picks.Add((paying, usable.Take(needed).ToList()));
            }

            foreach (var (paying, cards) in picks)
            {
                foreach (var s in paying)
                {
                    request.SchemeItems.Remove(s);
                }

                foreach (var card in cards)
                {
                    request.SchemeItems.Add(new IdWithCount { Id = card.Id, Count = 1 });
                }
            }

            return null;
        }
    }

    /// <summary>After a card purchase: bind the new card, move the balance, take back the old one.</summary>
    public void OnCardPurchased(MongoId sessionId, PmcData pmc, string assortId, ItemEventRouterResponse output)
    {
        lock (_gate)
        {
            var tierDef = Data.Tiers.FirstOrDefault(t => t.UpgradeAssortId == assortId || t.ReplaceAssortId == assortId);
            if (tierDef == null)
            {
                return;
            }

            var a = accounts.Get(sessionId);
            var isUpgrade = tierDef.UpgradeAssortId == assortId;
            var newItems = output.ProfileChanges?.TryGetValue(sessionId, out var change) == true
                ? change.Items?.NewItems ?? new List<Item>()
                : new List<Item>();

            var bought = newItems.FirstOrDefault(i => i.Template.ToString() == tierDef.PersonalTpl)
                         ?? pmc.Inventory?.Items?.LastOrDefault(i => i.Template.ToString() == tierDef.PersonalTpl && i.Id.ToString() != a.CardId);
            if (bought == null)
            {
                logger.Warning($"[Akula] Card purchase {assortId} completed but the new card was not found in the stash.");
                return;
            }

            if (isUpgrade)
            {
                // A restore: the balance moves onto the new card and the old one goes back to Akula.
                var oldId = a.CardId;
                var balance = a.Balance;
                RetireCard(a, silent: true);
                a.CardId = bought.Id.ToString();
                a.CardTier = tierDef.Tier;
                a.Balance = Math.Min(balance, Capacity(tierDef.Tier));
                a.OwnedTier = Math.Max(a.OwnedTier, tierDef.Tier);

                if (oldId != null && pmc.Inventory?.Items?.Any(i => i.Id.ToString() == oldId) == true)
                {
                    pmc.RemoveItem(new MongoId(oldId), sessionId, output);
                }

                Mail(sessionId, "tier_upgraded", new() { ["tier"] = Text($"akula_tier_{tierDef.Tier}", tierDef.Name) });
            }
            else
            {
                a.CardId = bought.Id.ToString();
                a.CardTier = tierDef.Tier;
                a.Balance = 0;
            }
        }
    }

    // ----------------------------------------------------------------------------------------
    // Client state
    // ----------------------------------------------------------------------------------------

    public AkulaStateResponse GetState(MongoId sessionId, bool inRaid, Dictionary<string, string>? askedCards = null)
    {
        lock (_gate)
        {
            var profile = profileHelper.GetFullProfile(sessionId);
            var pmc = profile?.CharacterData?.PmcData;
            var state = new AkulaStateResponse
            {
                AtmMaps = Config.AtmMaps.ToList(),
                SwipeSeconds = Data.Economy.SwipeSeconds,
                RepairSeconds = Data.Economy.RepairSeconds
            };

            if (profile == null || pmc == null)
            {
                return state;
            }

            var a = accounts.Get(profile);
            if (!inRaid)
            {
                // 1.3.1: a card handed back between raids (or thrown away by whoever held it) is settled here.
                ResolveAwayCards();
                SyncPersonalCard(sessionId, pmc, a, allowLoss: true);
                AdoptStashCards(sessionId, a, pmc, matchOrphans: false);
                // Out of raid but not between the two halves of a transit: the stash is all there is.
                if (!a.Raid.InTransit)
                {
                    PruneCards(a, profile);
                }
            }

            state.OwnedTier = a.OwnedTier;
            state.CardId = a.CardId;
            state.CardTier = a.CardTier;
            state.CardMailed = a.CardMailed;
            // 1.2.61: the running Proof of Loyalty chain and the server's status of each quest in it
            // (0: no entry yet), so the client can drop a finished run it still remembers (see
            // ProofReset in the client).
            if (a.Proof.Status == "offered")
            {
                foreach (var questId in ProofChain(a.Proof.LostTier))
                {
                    var entry = pmc.Quests?.FirstOrDefault(q => q.QId.ToString() == questId);
                    state.ProofChain[questId] = entry == null ? 0 : (int)entry.Status;
                }
            }

            state.Balance = a.Balance;
            state.Capacity = Capacity(a.CardTier);
            state.Locked = IsLocked(a, pmc);
            state.Cut = a.CardTier > 0 ? WashCut(a) : 0;
            state.Interest = a.OwnedTier > 0 ? Tier(a.OwnedTier).Interest : 0;
            state.LoanCap = LoanCap(a);
            state.BorrowBlock = BorrowBlock(a, pmc);
            state.CanBorrow = state.BorrowBlock == null;
            state.Collectors = a.Raid.Collectors && inRaid;
            state.ForeignCards = ForeignCardIds(sessionId).ToList();

            if (a.Loan != null)
            {
                var loan = a.Loan;
                state.Loan = new LoanView
                {
                    Owed = (long)Math.Ceiling(loan.Owed - 1e-6),
                    Principal = loan.Principal,
                    // The rate the next raid will charge.
                    Rate = loan.Rate * InterestMultiplier(loan.RaidsInDebt + 1),
                    RaidsInDebt = loan.RaidsInDebt,
                    DueIn = Math.Max(0, Data.Economy.DueRaids - loan.RaidsInDebt),
                    Overdue = loan.RaidsInDebt >= Data.Economy.DueRaids,
                    InterestDue = (long)Math.Ceiling(loan.InterestSinceReset - 1e-6)
                };
            }

            foreach (var (id, record) in a.Cards)
            {
                state.Cards[id] = new CardView { Balance = record.Balance, Drained = _namedByDrained.ContainsKey(record.Tpl) };
            }

            // Cards the player is looking at that are not in the ledger yet (picked up this raid).
            if (askedCards != null)
            {
                foreach (var (id, tpl) in askedCards.Take(256))
                {
                    if (!state.Cards.ContainsKey(id) && IsLootedTpl(tpl))
                    {
                        var record = FindOrCreateCard(sessionId, id, tpl);
                        state.Cards[id] = new CardView { Balance = record.Balance, Drained = _namedByDrained.ContainsKey(record.Tpl) };
                    }
                }
            }

            foreach (var (condId, def) in Data.Quests.Objectives)
            {
                state.Objectives[condId] = Progress(a, condId, def);
            }

            state.Done = Data.Quests.Objectives
                .Where(kv => IsQuestActive(pmc, kv.Value.Quest) && Progress(a, kv.Key, kv.Value) + 1e-6 >= kv.Value.Value)
                .Select(kv => kv.Key)
                .ToList();

            return state;
        }
    }

    // ----------------------------------------------------------------------------------------
    // Messages, rep, text
    // ----------------------------------------------------------------------------------------

    /// <summary>True while a raid start checks the personal card (see <see cref="AkulaAccount.PendingRep"/>).</summary>
    private bool _raidStarting;

    /// <summary>Standing held back at a raid's start, applied once SPT has saved the raid's result.</summary>
    private void ApplyPendingRep(MongoId sessionId, AkulaAccount a)
    {
        if (Math.Abs(a.PendingRep) < 1e-9)
        {
            return;
        }

        AddRep(sessionId, a.PendingRep);
        Debug($"held standing applied at the raid's end: {a.PendingRep}");
        a.PendingRep = 0;
    }

    private void AddRep(MongoId sessionId, double amount)
    {
        if (Math.Abs(amount) < 1e-9)
        {
            return;
        }

        traderHelper.AddStandingToTrader(sessionId, _trader, amount);
    }

    private void Mail(MongoId sessionId, string key, Dictionary<string, string> values)
    {
        var template = Text($"akula_msg_{key}", Data.Messages.GetValueOrDefault(key, ""));
        if (string.IsNullOrWhiteSpace(template))
        {
            return;
        }

        foreach (var (name, value) in values)
        {
            template = template.Replace("{" + name + "}", value, StringComparison.Ordinal);
        }

        try
        {
            mailSendService.SendDirectNpcMessageToPlayer(sessionId, _trader.ToString(), MessageType.NpcTraderMessage, template, null, null);
        }
        catch (Exception ex)
        {
            logger.Warning($"[Akula] Could not deliver Akula's message ({key}): {ex.Message}");
        }
    }

    /// <summary>Text from the game's locale tables (server language), falling back to English.</summary>
    public string Text(string key, string? fallback = null)
    {
        try
        {
            var db = localeService.GetLocaleDb();
            if (db.TryGetValue(key, out var value) && !string.IsNullOrEmpty(value))
            {
                return value;
            }

            var en = localeService.GetLocaleDb("en");
            if (en.TryGetValue(key, out value) && !string.IsNullOrEmpty(value))
            {
                return value;
            }
        }
        catch
        {
            // Locale tables not ready; fall through.
        }

        return fallback ?? key;
    }

    private static string Money(double amount) =>
        ((long)Math.Ceiling(amount - 1e-6)).ToString("#,0", CultureInfo.InvariantCulture);

    private static string Percent(double rate) =>
        (rate * 100).ToString(rate * 100 % 1 == 0 ? "0" : "0.#", CultureInfo.InvariantCulture);

    /// <summary>Always logged, debug or not.</summary>
    public void Info(string message) => logger.Info($"[Akula] {message}");

    public void Debug(string message)
    {
        if (Config.DebugLogging)
        {
            logger.Info($"[Akula] {message}");
        }
    }

    public async Task Save(MongoId sessionId)
    {
        try
        {
            await saveServer.SaveProfileAsync(sessionId);
        }
        catch (Exception ex)
        {
            logger.Warning($"[Akula] Profile save failed: {ex.Message}");
        }
    }
}
