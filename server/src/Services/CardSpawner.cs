namespace Akula.Server.Services;

/// <summary>
/// Puts credit cards on freshly generated bots, using the carrier table from
/// the Ledger (section 3). Cards go where a person keeps a wallet: pockets,
/// rig or backpack. The balance is held server-side until the card leaves the
/// raid in someone's inventory.
/// </summary>
[Injectable(InjectionType.Singleton)]
public sealed class CardSpawner(ItemHelper itemHelper, InventoryHelper inventoryHelper)
{
    /// <summary>Where a person keeps a wallet, in order of preference.</summary>
    private static readonly string[] Slots = { "Pockets", "TacticalVest", "Backpack" };

    public static CardSpawner? Instance { get; private set; }

    public void Register() => Instance = this;

    public void TryGiveCard(BotBase bot, BotGenerationDetails details, MongoId sessionId)
    {
        var service = AkulaService.Instance;
        if (service == null || bot?.Inventory?.Items == null || details.IsPlayerScav)
        {
            return;
        }

        var spawns = service.Data.Spawns;
        var role = (details.RoleLowercase ?? details.Role ?? "").ToLowerInvariant();
        // 1.2.69 (lovedoctor): Akula's debt collectors (the Goons and three raiders) carry no card.
        if (service.IsCollectorBot(sessionId, role, details.BotDifficulty))
        {
            service.Debug($"no card: {role} is a debt collector");
            return;
        }

        string? tpl = null;
        string? named = null;
        int tier = 0;
        long balance = 0;

        var namedDef = service.Data.Named.FirstOrDefault(n => n.Roles.Contains(role));

        // 1.2.27 (lovedoctor): the pity counter. After enough kills without the card, one carrier
        // this raid is sure to have it.
        if (namedDef != null && service.TakePity(sessionId, namedDef, role))
        {
            tpl = namedDef.Tpl;
            named = namedDef.Key;
            balance = AkulaService.RollBalance(spawns.Boss.NamedMin, spawns.Boss.NamedMax);
            service.Debug($"pity: {role} carries {named}");
        }
        // A named card with its own chance belongs to rank and file (1.2.0: the Cultists' card on
        // every cultist). They roll for it first, then roll like any raider or guard.
        else if (namedDef?.Chance is > 0 && Random.Shared.NextDouble() < namedDef.Chance.Value)
        {
            tpl = namedDef.Tpl;
            named = namedDef.Key;
            balance = AkulaService.RollBalance(spawns.Boss.NamedMin, spawns.Boss.NamedMax);
        }
        else if (namedDef?.Chance is > 0)
        {
            namedDef = null;
            var row = spawns.RaiderGuardRoles.Contains(role) ? spawns.RaiderGuard : null;
            if (row == null || Random.Shared.NextDouble() >= row.Chance)
            {
                return;
            }

            tier = Pick(row.Tiers, row.Weights);
            balance = AkulaService.RollBalance(row.Min, row.Max);
        }
        else if (namedDef != null || spawns.UnnamedBossRoles.Contains(role))
        {
            // One roll per boss kill: no card, an ordinary card, or the named card.
            var boss = spawns.Boss;
            var roll = Random.Shared.NextDouble();
            var namedChance = namedDef != null ? boss.Named : 0;
            if (roll < namedChance)
            {
                tpl = namedDef!.Tpl;
                named = namedDef.Key;
                balance = AkulaService.RollBalance(boss.NamedMin, boss.NamedMax);
            }
            else if (roll < namedChance + boss.Ordinary + (namedDef == null ? boss.Named : 0))
            {
                tier = Pick(boss.OrdinaryTiers, boss.OrdinaryWeights);
                balance = AkulaService.RollBalance(boss.OrdinaryMin, boss.OrdinaryMax);
            }
        }
        else
        {
            SpawnRow? row = null;
            if (details.IsPmc)
            {
                // 1.2.24 (lovedoctor): the player's level picks the row, not the PMC's. Progressive bot
                // mods spawn PMCs well above the player (level 25 met mostly 30+ PMCs), which put
                // Tiger and Great White cards ahead of the band the player was in.
                var level = details.PlayerLevel is > 0
                    ? details.PlayerLevel.Value
                    : bot.Info?.Level ?? (details.BotLevel > 0 ? details.BotLevel : 1);
                row = spawns.Pmc.FirstOrDefault(r => level >= r.MinLevel && level <= r.MaxLevel);
            }
            else if (spawns.RaiderGuardRoles.Contains(role))
            {
                row = spawns.RaiderGuard;
            }
            else if (spawns.ScavRoles.Contains(role))
            {
                row = spawns.Scav;
            }

            if (row == null || Random.Shared.NextDouble() >= row.Chance)
            {
                return;
            }

            tier = Pick(row.Tiers, row.Weights);
            var (bmin, bmax) = BalanceFor(spawns, tier, row.Min, row.Max);
            balance = AkulaService.RollBalance(bmin, bmax);
        }

        if (tpl == null)
        {
            if (tier <= 0 || !service.Data.Looted.TryGetValue(tier.ToString(), out tpl))
            {
                return;
            }
        }

        var itemId = new MongoId();
        try
        {
            // Bosses, raiders and guards often go out with every pocket and rig cell
            // packed with spare rounds or magazines. Their card matters more than one
            // spare, so a spare makes way (up to a few, in case the first freed cell
            // does not accept the card).
            var makeWay = namedDef != null || spawns.UnnamedBossRoles.Contains(role) || spawns.RaiderGuardRoles.Contains(role);
            var placed = TryPlace(bot.Inventory, itemId, new MongoId(tpl));
            for (var freed = 0; !placed && makeWay && freed < 3; freed++)
            {
                var spare = FreeSpare(bot.Inventory);
                if (spare == null)
                {
                    break;
                }

                service.Debug($"{spare} made way for a card on {role}");
                placed = TryPlace(bot.Inventory, itemId, new MongoId(tpl));
            }

            if (!placed)
            {
                service.Debug($"no room for a card on {role}");
                return;
            }
        }
        catch (Exception ex)
        {
            service.Debug($"could not place a card on {role}: {ex.Message}");
            return;
        }

        service.RegisterPending(itemId.ToString(), tpl, tier, balance, named);
        service.Debug($"card on {role}: {(named ?? $"tier {tier}")} {balance}");
    }

    // -------------------------------------------------------------------------------------
    // Static loot (1.2.22, lovedoctor: "spread the chances out to other loot pools"). Jackets,
    // bodies, ground caches and safes each roll once per raid when the map's loot is made;
    // a hit puts one card (FIR, balance held server-side like a bot's) in a random free cell.
    // -------------------------------------------------------------------------------------

    /// <summary>
    /// 1.2.26 (lovedoctor): a Minnow holds Minnow money wherever it drops. A row that runs higher
    /// (a high-level PMC row, a cache or safe) gives its Minnows the Minnow range instead.
    /// </summary>
    public static (long Min, long Max) BalanceFor(SpawnTables spawns, int tier, long min, long max)
    {
        var cap = spawns.MinnowBalance;
        return tier == 1 && cap != null && max > cap.Max ? (cap.Min, cap.Max) : (min, max);
    }

    public void StockContainers(List<SpawnpointTemplate>? loot, string locationId)
    {
        var service = AkulaService.Instance;
        var rows = service?.Data.Spawns.Containers;
        if (service == null || loot == null || rows == null || rows.Count == 0)
        {
            return;
        }

        var rowByTpl = new Dictionary<string, ContainerRow>();
        foreach (var row in rows)
        {
            foreach (var t in row.ContainerTpls)
            {
                rowByTpl[t] = row;
            }
        }

        int seen = 0, stocked = 0;
        foreach (var spawn in loot)
        {
            var items = spawn.Items?.ToList();
            var root = items?.FirstOrDefault(i => i.Id.ToString() == spawn.Root) ?? items?.FirstOrDefault();
            if (spawn.IsContainer != true || items == null || root == null
                || !rowByTpl.TryGetValue(root.Template.ToString(), out var r))
            {
                continue;
            }

            seen++;
            if (Random.Shared.NextDouble() >= r.Chance)
            {
                continue;
            }

            // 1.2.34 (lovedoctor): a safe or cache can be a boss's stash: that boss's named card, found in
            // raid and untouched, so it counts for The Wall. Only the map's own bosses (and those
            // with no home map) stash here.
            string? named = null;
            var tier = 0;
            string? tpl = null;
            if (r.NamedChance > 0 && Random.Shared.NextDouble() < r.NamedChance)
            {
                var pool = service.Data.Named
                    .Where(n => n.Stash && (n.StashMaps.Count == 0
                                            || n.StashMaps.Any(m => string.Equals(m, locationId, StringComparison.OrdinalIgnoreCase))))
                    .ToList();
                if (pool.Count > 0)
                {
                    var pickNamed = pool[Random.Shared.Next(pool.Count)];
                    named = pickNamed.Key;
                    tpl = pickNamed.Tpl;
                }
            }

            if (tpl == null)
            {
                tier = Pick(r.Tiers, r.Weights);
                if (!service.Data.Looted.TryGetValue(tier.ToString(), out tpl))
                {
                    continue;
                }
            }

            var cardTpl = new MongoId(tpl);
            var spots = new List<Spot>();
            AddGrids(spots, items.Cast<Item>().ToList(), root, "Container", cardTpl);
            var spot = spots.Count > 0 ? spots[Random.Shared.Next(spots.Count)] : null;
            if (spot == null)
            {
                service.Debug($"no room for a card in a {r.Key} on {locationId}");
                continue;
            }

            var (x, y) = spot.Free[Random.Shared.Next(spot.Free.Count)];
            var itemId = new MongoId();
            items.Add(new SptLootItem
            {
                Id = itemId,
                Template = cardTpl,
                ParentId = root.Id.ToString(),
                SlotId = spot.Grid.Name!,
                Location = new ItemLocation { X = x, Y = y, R = ItemRotation.Horizontal },
                Upd = new Upd { StackObjectsCount = 1, SpawnedInSession = true }
            });
            spawn.Items = items;

            long balance;
            if (named != null)
            {
                balance = AkulaService.RollBalance(service.Data.Spawns.Boss.NamedMin, service.Data.Spawns.Boss.NamedMax);
            }
            else
            {
                var (bmin, bmax) = BalanceFor(service.Data.Spawns, tier, r.Min, r.Max);
                balance = AkulaService.RollBalance(bmin, bmax);
            }

            service.RegisterPending(itemId.ToString(), tpl, tier, balance, named);
            service.Debug($"card in a {r.Key} on {locationId}: {(named != null ? $"boss stash {named}" : $"tier {tier}")} {balance}");
            stocked++;
        }

        service.Debug($"static loot on {locationId}: {stocked} card(s) in {seen} jackets, bodies, caches and safes");
    }

    // -------------------------------------------------------------------------------------
    // Where on the body (lovedoctor, 2026-12-05: "make searching for them a rewarding challenge").
    // Each card picks a spot at random, weighted, among the spots this bot has room in:
    // pockets, rig, backpack, and any wallet or keycard holder it already carries (in those
    // three). Within the spot it takes a random free cell, not the first one, so the card is
    // not always in the top-left corner. Some cards come in a wallet of their own.
    // -------------------------------------------------------------------------------------

    private const string SimpleWallet = "5783c43d2459774bbe137486";

    /// <summary>Spot weights. A spot the bot lacks or has no room in drops out; the rest share its weight.</summary>
    private static readonly Dictionary<string, double> SpotWeights = new()
    {
        ["Pockets"] = 0.30,
        ["TacticalVest"] = 0.30,
        ["Backpack"] = 0.20,
        ["Wallet"] = 0.20
    };

    /// <summary>Share of cards (when the pockets or rig have a free cell) that come tucked in a wallet of their own.</summary>
    private const double OwnWalletChance = 0.15;

    /// <summary>Share of cards that go into a wallet or keycard holder the bot already carries, when one has room.</summary>
    private const double CarriedWalletChance = 0.60;

    private sealed record Spot(string Kind, Item Container, Grid Grid, List<(int X, int Y)> Free);

    /// <summary>A random free cell in a weighted random spot that accepts the card.</summary>
    private bool TryPlace(BotBaseInventory inventory, MongoId itemId, MongoId tpl)
    {
        var items = inventory.Items!;
        var spots = Spots(items, tpl);

        // 1.2.24 (lovedoctor): a bot that carries a wallet with room keeps its card in it most of
        // the time, so opening a wallet is worth it (before this, about 1 wallet in 40 had one).
        var carried = spots.Where(s => s.Kind == "Wallet").ToList();
        if (carried.Count > 0 && Random.Shared.NextDouble() < CarriedWalletChance)
        {
            spots = carried;
        }

        // Sometimes the card travels in a wallet of its own: the wallet takes a pocket or
        // rig cell and the card sits inside it, one more thing to open when searching.
        if (Random.Shared.NextDouble() < OwnWalletChance && TryPlaceInNewWallet(items, spots, itemId, tpl))
        {
            return true;
        }

        var spot = PickSpot(spots);
        if (spot == null)
        {
            return false;
        }

        var (x, y) = spot.Free[Random.Shared.Next(spot.Free.Count)];
        items.Add(NewItem(itemId, tpl, spot.Container.Id.ToString(), spot.Grid.Name!, x, y));
        AkulaService.Instance?.Debug($"card goes in the {(spot.Kind == "Wallet" ? $"carried {spot.Container.Template}" : spot.Kind)} at {x},{y}");
        return true;
    }

    private bool TryPlaceInNewWallet(List<Item> items, List<Spot> spots, MongoId itemId, MongoId tpl)
    {
        var (found, wallet) = itemHelper.GetItem(new MongoId(SimpleWallet));
        var walletGrid = wallet?.Properties?.Grids?.FirstOrDefault();
        if (!found || walletGrid == null || !Accepts(walletGrid, tpl))
        {
            return false;
        }

        var host = PickSpot(spots.Where(s => s.Kind is "Pockets" or "TacticalVest" && Accepts(s.Grid, new MongoId(SimpleWallet))).ToList());
        if (host == null)
        {
            return false;
        }

        var walletId = new MongoId();
        var (x, y) = host.Free[Random.Shared.Next(host.Free.Count)];
        items.Add(NewItem(walletId, new MongoId(SimpleWallet), host.Container.Id.ToString(), host.Grid.Name!, x, y));
        items.Add(NewItem(itemId, tpl, walletId.ToString(), walletGrid.Name!, 0, 0));
        AkulaService.Instance?.Debug($"card goes in a new wallet in the {host.Kind} at {x},{y}");
        return true;
    }

    private static Item NewItem(MongoId id, MongoId tpl, string parentId, string grid, int x, int y) => new()
    {
        Id = id,
        Template = tpl,
        ParentId = parentId,
        SlotId = grid,
        Location = new ItemLocation { X = x, Y = y, R = ItemRotation.Horizontal },
        // 1.2.21: spawned found-in-raid, the way SPT spawns dogtags. Without the flag the client
        // left looted cards non-FIR even on a clean extract (lovedoctor's Interchange raid, 2026-12-05).
        // SPT still strips FIR from what a dead PMC keeps, so death gives nothing away.
        // 1.2.25: Fika re-flags PMC bots on the client ("pmcFoundInRaid": false wipes it);
        // the client's BotCardFirPatch puts the flag back on Akula's cards.
        Upd = new Upd { StackObjectsCount = 1, SpawnedInSession = true }
    };

    private static Spot? PickSpot(List<Spot> spots)
    {
        if (spots.Count == 0)
        {
            return null;
        }

        // Weight per kind, split between that kind's grids by their free cells.
        var kinds = spots.GroupBy(s => s.Kind).ToList();
        var total = kinds.Sum(k => SpotWeights.GetValueOrDefault(k.Key, 0.1));
        var roll = Random.Shared.NextDouble() * total;
        foreach (var kind in kinds)
        {
            roll -= SpotWeights.GetValueOrDefault(kind.Key, 0.1);
            if (roll < 0 || kind == kinds[^1])
            {
                var grids = kind.ToList();
                var cell = Random.Shared.Next(grids.Sum(g => g.Free.Count));
                foreach (var g in grids)
                {
                    if (cell < g.Free.Count)
                    {
                        return g;
                    }

                    cell -= g.Free.Count;
                }

                return grids[^1];
            }
        }

        return null;
    }

    /// <summary>Every grid on the bot that would take the card and has a free cell.</summary>
    private List<Spot> Spots(List<Item> items, MongoId tpl)
    {
        var spots = new List<Spot>();
        foreach (var slot in Slots)
        {
            var container = items.FirstOrDefault(i => i.SlotId == slot);
            if (container == null)
            {
                continue;
            }

            AddGrids(spots, items, container, slot, tpl);

            // Wallets and keycard holders lying in this container.
            foreach (var inner in items.Where(i => i.ParentId == container.Id.ToString()).ToList())
            {
                var (ok, t) = itemHelper.GetItem(inner.Template);
                if (ok && t?.Properties?.Grids != null && t.Properties.Grids.Any() && IsCardHolder(inner.Template))
                {
                    AddGrids(spots, items, inner, "Wallet", tpl);
                }
            }
        }

        return spots;
    }

    /// <summary>Wallets and keycard holders: small cases whose only grid takes keycards.</summary>
    private bool IsCardHolder(MongoId tpl)
    {
        var (ok, t) = itemHelper.GetItem(tpl);
        var grids = t?.Properties?.Grids?.ToList();
        if (!ok || grids == null || grids.Count != 1)
        {
            return false;
        }

        var g = grids[0].Properties;
        var filters = g?.Filters?.ToList();
        return (g?.CellsH ?? 0) * (g?.CellsV ?? 0) <= 9 && filters != null
               && filters.Any(f => f.Filter != null && f.Filter.Contains(KeyCardClass));
    }

    private static readonly MongoId KeyCardClass = new("5c164d2286f774194c5e69fa");

    private void AddGrids(List<Spot> spots, List<Item> items, Item container, string kind, MongoId tpl)
    {
        var (found, template) = itemHelper.GetItem(container.Template);
        if (!found || template?.Properties?.Grids == null)
        {
            return;
        }

        foreach (var grid in template.Properties.Grids)
        {
            var width = grid.Properties?.CellsH ?? 0;
            var height = grid.Properties?.CellsV ?? 0;
            if (width <= 0 || height <= 0 || !Accepts(grid, tpl))
            {
                continue;
            }

            var taken = new bool[height, width];
            foreach (var child in items.Where(i => i.ParentId == container.Id.ToString() && i.SlotId == grid.Name))
            {
                if (!ReadLocation(child.Location, out var x, out var y, out var vertical))
                {
                    continue;
                }

                var (w, h) = inventoryHelper.GetItemSize(child.Template, child.Id, items);
                if (vertical)
                {
                    (w, h) = (h, w);
                }

                for (var dy = 0; dy < h; dy++)
                for (var dx = 0; dx < w; dx++)
                {
                    if (y + dy < height && x + dx < width && y + dy >= 0 && x + dx >= 0)
                    {
                        taken[y + dy, x + dx] = true;
                    }
                }
            }

            var free = new List<(int, int)>();
            for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                if (!taken[y, x])
                {
                    free.Add((x, y));
                }
            }

            if (free.Count > 0)
            {
                spots.Add(new Spot(kind, container, grid, free));
            }
        }
    }

    private static readonly MongoId AmmoClass = new("5485a8684bdc2da71d8b4567");
    private static readonly MongoId MagazineClass = new("5448bc234bdc2d3c308b4569");

    /// <summary>
    /// Removes one spare from the pockets, rig or backpack to make room for a card:
    /// a loose ammo stack if there is one, otherwise a spare magazine with its rounds
    /// (Reshala's pockets hold nothing but magazines). Only items lying directly in
    /// those grids count, so the magazine in a weapon is never touched.
    /// Returns what was removed ("ammo" or "magazine"), or null when nothing could be.
    /// </summary>
    private string? FreeSpare(BotBaseInventory inventory)
    {
        var items = inventory.Items!;
        var containers = items.Where(i => Slots.Contains(i.SlotId)).Select(i => i.Id.ToString()).ToHashSet();
        var loose = items.Where(i => i.ParentId != null && containers.Contains(i.ParentId)).ToList();

        var ammo = loose.LastOrDefault(i => itemHelper.IsOfBaseclass(i.Template, AmmoClass)
                                            && items.All(c => c.ParentId != i.Id.ToString()));
        if (ammo != null)
        {
            items.Remove(ammo);
            return "ammo";
        }

        var magazine = loose.LastOrDefault(i => itemHelper.IsOfBaseclass(i.Template, MagazineClass));
        if (magazine == null)
        {
            return null;
        }

        var doomed = items.GetItemWithChildren(magazine.Id).Select(i => i.Id).ToHashSet();
        items.RemoveAll(i => doomed.Contains(i.Id));
        return "magazine";
    }

    private bool Accepts(Grid grid, MongoId tpl)
    {
        var filters = grid.Properties?.Filters?.ToList();
        if (filters == null || filters.Count == 0)
        {
            return true;
        }

        foreach (var filter in filters)
        {
            if (filter.ExcludedFilter != null && (filter.ExcludedFilter.Contains(tpl) || itemHelper.IsOfBaseclasses(tpl, filter.ExcludedFilter)))
            {
                return false;
            }
        }

        return filters.Any(f => f.Filter == null || f.Filter.Count == 0 || f.Filter.Contains(tpl) || itemHelper.IsOfBaseclasses(tpl, f.Filter));
    }

    private static bool ReadLocation(object? location, out int x, out int y, out bool vertical)
    {
        x = y = 0;
        vertical = false;
        switch (location)
        {
            case ItemLocation loc:
                x = loc.X ?? 0;
                y = loc.Y ?? 0;
                vertical = loc.R == ItemRotation.Vertical;
                return true;
            case System.Text.Json.JsonElement { ValueKind: System.Text.Json.JsonValueKind.Object } json:
                x = json.TryGetProperty("x", out var jx) && jx.TryGetInt32(out var vx) ? vx : 0;
                y = json.TryGetProperty("y", out var jy) && jy.TryGetInt32(out var vy) ? vy : 0;
                if (json.TryGetProperty("r", out var jr))
                {
                    vertical = jr.ValueKind == System.Text.Json.JsonValueKind.String
                        ? string.Equals(jr.GetString(), "Vertical", StringComparison.OrdinalIgnoreCase)
                        : jr.ValueKind == System.Text.Json.JsonValueKind.Number && jr.GetInt32() == 1;
                }

                return true;
            default:
                return false;
        }
    }

    /// <summary>A tier from the row, weighted so lower tiers come up more often. No weights: all equally likely.</summary>
    private static int Pick(List<int> options, List<double> weights)
    {
        if (options.Count == 0)
        {
            return 1;
        }

        if (weights.Count != options.Count || weights.Any(w => w < 0) || weights.Sum() <= 0)
        {
            return options[Random.Shared.Next(options.Count)];
        }

        var roll = Random.Shared.NextDouble() * weights.Sum();
        for (var i = 0; i < options.Count; i++)
        {
            roll -= weights[i];
            if (roll < 0)
            {
                return options[i];
            }
        }

        return options[^1];
    }
}
