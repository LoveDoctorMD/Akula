using Akula.Server.Services;

namespace Akula.Server;

/// <summary>
/// The Ledger's hard rules for cards, applied after every other mod has loaded
/// its items and traders, and before the flea market builds its offers:
/// <list type="bullet">
/// <item>No card of any kind on the flea market, even if another mod opens it up.</item>
/// <item>No personal card in a secure container, wallet or case, including modded ones.</item>
/// <item>No trader but Akula buys his plastic, including modded traders.</item>
/// </list>
/// </summary>
[Injectable(TypePriority = OnLoadOrder.RagfairCallbacks - 1)]
public sealed class AkulaLateRules(
    ISptLogger<AkulaService> logger,
    TemplateTable templateTable,
    TradersTable tradersTable,
    RagfairConfig ragfairConfig,
    AkulaService service) : IOnLoad
{
    private const string MobContainer = "5448bf274bdc2dfc2f8b456a";

    // Containers a personal card may sit in: the stash and what you wear.
    private static readonly HashSet<string> CarryParents = new()
    {
        "5448e53e4bdc2d60728b4567", // Backpack
        "5448e5284bdc2dcb718b4567", // Vest
        "557596e64bdc2dc2118b4571", // Pockets
        "566abbb64bdc2d144c8b457d", // Stash
        "566965d44bdc2d814c8b4571", // LootContainer (world containers)
        "5671435f4bdc2d96058b4569", // LockableContainer
        "55d720f24bdc2d88028b456d"  // Inventory
    };

    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        if (service.Data.Tiers.Count == 0)
        {
            // Akula did not load (his loader already said why).
            return Task.CompletedTask;
        }

        try
        {
            var data = service.Data;
            var personal = data.Tiers.Select(t => new MongoId(t.PersonalTpl)).ToHashSet();
            var all = new HashSet<MongoId>(personal);
            all.UnionWith(data.Looted.Values.Select(v => new MongoId(v)));
            all.UnionWith(data.Named.SelectMany(n => new[] { new MongoId(n.Tpl), new MongoId(n.DrainedTpl) }));

            KeepOffFlea(all);
            LetWalletsHoldLootedCards(all.Except(personal).ToHashSet());
            LetMoneyHoldersTakeSeals(data.Seal);
            KeepPersonalCardsOutOfContainers(personal);
            KeepCardsAwayFromOtherTraders(all);

            var removed = service.FilterWall();
            if (removed > 0)
            {
                logger.Info($"[Akula] The Wall: {removed} hand-in(s) taken out for named carriers that cannot spawn in this install.");
            }
        }
        catch (Exception ex)
        {
            logger.Warning($"[Akula] Could not apply the card rules: {ex.Message}");
        }

        return Task.CompletedTask;
    }

    private void KeepOffFlea(HashSet<MongoId> cards)
    {
        foreach (var tpl in cards)
        {
            if (templateTable.Items.TryGetValue(tpl, out var template) && template.Properties != null)
            {
                template.Properties.CanSellOnRagfair = false;
                template.Properties.CanRequireOnRagfair = false;
            }
        }

        ragfairConfig.Dynamic.Blacklist.Custom.UnionWith(cards);
    }

    /// <summary>
    /// The personal card can never ride in the secure container, directly or
    /// inside a wallet or case. It can live in the stash and in what you wear.
    /// </summary>
    private void KeepPersonalCardsOutOfContainers(HashSet<MongoId> personal)
    {
        var changed = 0;
        foreach (var (_, template) in templateTable.Items)
        {
            var grids = template.Properties?.Grids;
            if (grids == null || CarryParents.Contains(template.Parent.ToString()))
            {
                continue;
            }

            // Personal cards themselves have no grids; this covers secure
            // containers, wallets, document cases and every other case.
            var isSecure = template.Parent.ToString() == MobContainer;
            foreach (var grid in grids)
            {
                var filters = grid.Properties?.Filters?.ToList();
                if (filters == null || filters.Count == 0)
                {
                    if (isSecure)
                    {
                        logger.Warning($"[Akula] Secure container {template.Id} has no item filter; personal cards cannot be kept out of it.");
                    }

                    continue;
                }

                foreach (var filter in filters)
                {
                    filter.ExcludedFilter ??= new HashSet<MongoId>();
                    foreach (var tpl in personal)
                    {
                        if (filter.ExcludedFilter.Add(tpl))
                        {
                            changed++;
                        }
                    }
                }
            }
        }

        service.Debug($"personal cards excluded from {changed} container filters");
    }

    private static readonly MongoId KeyCardClass = new("5c164d2286f774194c5e69fa");

    /// <summary>
    /// Wallets and keycard holders take keycards; Akula's cards are info items, so they would
    /// not fit. Looted and named cards are let in (1.1.19), so bots can carry them in a wallet
    /// and players can file them there. Personal cards stay out (see the next rule).
    /// </summary>
    private void LetWalletsHoldLootedCards(HashSet<MongoId> looted)
    {
        var holders = 0;
        foreach (var (_, template) in templateTable.Items)
        {
            var grids = template.Properties?.Grids?.ToList();
            if (grids == null || grids.Count != 1 || CarryParents.Contains(template.Parent.ToString()))
            {
                continue;
            }

            var g = grids[0].Properties;
            if ((g?.CellsH ?? 0) * (g?.CellsV ?? 0) > 9 || g?.Filters == null)
            {
                continue;
            }

            var opened = false;
            foreach (var filter in g.Filters)
            {
                if (filter.Filter != null && filter.Filter.Contains(KeyCardClass))
                {
                    filter.Filter.UnionWith(looted);
                    opened = true;
                }
            }

            if (opened)
            {
                holders++;
            }
        }

        service.Debug($"looted cards fit in {holders} wallets and keycard holders");

        // 1.2.33 (lovedoctor): the Money case takes looted and named cards too, to sort the stash.
        // Personal cards stay out (KeepPersonalCardsOutOfContainers excludes them from every case).
        if (templateTable.Items.TryGetValue(MoneyCase, out var moneyCase))
        {
            var filters = (moneyCase.Properties?.Grids ?? Enumerable.Empty<Grid>())
                .SelectMany(g => g.Properties?.Filters ?? Enumerable.Empty<GridFilter>())
                .Where(f => f.Filter != null)
                .ToList();
            foreach (var filter in filters)
            {
                filter.Filter!.UnionWith(looted);
            }

            service.Debug($"looted cards fit in the Money case ({filters.Count} filter(s))");
        }
    }

    private static readonly MongoId MoneyCase = new("59fb016586f7746d0d4b423a");
    private static readonly MongoId MoneyClass = new("543be5dd4bdc2deb348b4569");

    /// <summary>
    /// 1.2.40 (lovedoctor): the tribute seal is a coin, so it goes where money goes: every container
    /// whose filter takes the Money class (Wallet, WZ Wallet, Money case, modded wallets). It is an
    /// info item, so no such filter took it before. Secure containers and what you wear are left
    /// as they are (their own filters decide).
    /// </summary>
    private void LetMoneyHoldersTakeSeals(string seal)
    {
        if (string.IsNullOrEmpty(seal))
        {
            return;
        }

        var tpl = new MongoId(seal);
        var holders = new List<string>();
        foreach (var (id, template) in templateTable.Items)
        {
            var parent = template.Parent.ToString();
            var grids = template.Properties?.Grids;
            if (grids == null || parent == MobContainer || CarryParents.Contains(parent))
            {
                continue;
            }

            var opened = false;
            foreach (var filter in grids.SelectMany(g => g.Properties?.Filters ?? Enumerable.Empty<GridFilter>()))
            {
                if (filter.Filter != null && filter.Filter.Contains(MoneyClass))
                {
                    filter.Filter.Add(tpl);
                    filter.ExcludedFilter?.Remove(tpl);
                    opened = true;
                }
            }

            if (opened)
            {
                holders.Add(id.ToString());
            }
        }

        service.Debug($"tribute seals fit in {holders.Count} money holder(s): {string.Join(", ", holders)}");
    }

    /// <summary>No other trader buys Akula's plastic; only he deals in it.</summary>
    private void KeepCardsAwayFromOtherTraders(HashSet<MongoId> cards)
    {
        foreach (var (id, trader) in tradersTable)
        {
            if (id == service.TraderId || trader?.Base == null)
            {
                continue;
            }

            trader.Base.ItemsBuyProhibited ??= new ItemBuyData { Category = new HashSet<MongoId>(), IdList = new HashSet<MongoId>() };
            trader.Base.ItemsBuyProhibited.IdList ??= new HashSet<MongoId>();
            trader.Base.ItemsBuyProhibited.IdList.UnionWith(cards);
        }
    }
}
