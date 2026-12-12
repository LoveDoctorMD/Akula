using System.IO;
using Path = System.IO.Path;
using System.Reflection;
using System.Text.Json;
using Akula.Server.Patches;
using Akula.Server.Services;
using SPTarkov.Server.Core.Helpers.Server;
using WTTServerCommonLib;

namespace Akula.Server;

/// <summary>Static handles for the Harmony patches, which cannot take constructor injection.</summary>
public static class AkulaLog
{
    public static ISptLogger<AkulaService>? Logger { get; set; }
    public static ProfileHelper? Profiles { get; set; }
    public static EventOutputHolder? Output { get; set; }
    public static HttpResponseUtil? Http { get; set; }

    public static void Warn(string message) => Logger?.Warning($"[Akula] {message}");
}

/// <summary>
/// Registers Akula with the server: items, trader, quests, locales, his card
/// counter, the container and trader restrictions from the Ledger, and the
/// patches that run the ledger.
/// </summary>
[Injectable(TypePriority = OnLoadOrder.Preload + 10)]
public sealed class AkulaLoader(
    ISptLogger<AkulaService> logger,
    ModHelper modHelper,
    ImageRouter imageRouter,
    TraderConfig traderConfig,
    TradersTable tradersTable,
    BotTable botTable,
    WTTServerCommonLib.WTTServerCommonLib wttCommon,
    AkulaService service,
    CardSpawner cardSpawner,
    ProfileHelper profileHelper,
    EventOutputHolder eventOutputHolder,
    HttpResponseUtil httpResponseUtil) : IOnLoad
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true
    };

    public async Task OnLoadAsync(CancellationToken cancellationToken)
    {
        AkulaLog.Logger = logger;
        AkulaLog.Profiles = profileHelper;
        AkulaLog.Output = eventOutputHolder;
        AkulaLog.Http = httpResponseUtil;

        var assembly = Assembly.GetExecutingAssembly();
        var modPath = modHelper.GetAbsolutePathToModFolder(assembly);

        AkulaData data;
        AkulaConfig config;
        try
        {
            data = JsonSerializer.Deserialize<AkulaData>(await File.ReadAllTextAsync(Path.Combine(modPath, "db", "akula_data.json"), cancellationToken), JsonOptions)
                   ?? throw new InvalidDataException("akula_data.json is empty");
            config = ReadConfig(modPath);
        }
        catch (Exception ex)
        {
            logger.Error($"[Akula] The mod's data files could not be read, so Akula will not open for business. Reinstall the mod. ({ex.Message})");
            return;
        }

        // Items, then the trader, then his tasks: CommonLib needs them in that order.
        await wttCommon.CustomItemServiceExtended.CreateCustomItems(assembly);
        await wttCommon.CustomLocaleService.CreateCustomLocales(assembly);

        var traderBase = modHelper.GetJsonDataFromFile<TraderBase>(modPath, "db/base.json");
        imageRouter.AddRoute(traderBase.Avatar!.Replace(".png", ""), Path.Combine(modPath, "db", "res", "akula.png"));
        traderConfig.UpdateTime.Add(new UpdateTime
        {
            Name = "Akula",
            TraderId = traderBase.Id,
            Seconds = new MinMax<int>(3600, 7200)
        });

        var assort = modHelper.GetJsonDataFromFile<TraderAssort>(modPath, "db/assort.json");
        tradersTable.TryAdd(traderBase.Id, new Trader
        {
            Base = traderBase,
            Assort = assort,
            QuestAssort = new Dictionary<string, Dictionary<MongoId, MongoId>>
            {
                { "Started", new Dictionary<MongoId, MongoId>() },
                { "Success", new Dictionary<MongoId, MongoId>() },
                { "Fail", new Dictionary<MongoId, MongoId>() }
            },
            Dialogue = new Dictionary<string, List<string>?>()
        });

        await wttCommon.CustomQuestService.CreateCustomQuests(assembly);

        // 1.2.34 (lovedoctor): barters a hard quest opens for good, whatever the loyalty level. SPT shows
        // an offer listed under "Success" only once that quest is done (they sit at loyalty 1).
        if (tradersTable.TryGetValue(traderBase.Id, out var akulaTrader) && akulaTrader.QuestAssort != null)
        {
            if (!akulaTrader.QuestAssort.TryGetValue("Success", out var success) || success == null)
            {
                success = new Dictionary<MongoId, MongoId>();
                akulaTrader.QuestAssort["Success"] = success;
            }

            foreach (var (assortId, questId) in data.QuestUnlocks)
            {
                success[new MongoId(assortId)] = new MongoId(questId);
            }
        }

        service.Initialise(data, config, () => botTable.Types.Keys.Select(k => k.ToLowerInvariant()).ToHashSet());
        cardSpawner.Register();
        BefriendCollectors();

        SetReplacementPrices(data, assort);
        service.BaseAssort = assort;
        // The flea, container and trader rules for cards run later, in AkulaLateRules,
        // so they also cover items and traders other mods add after this point.

        AkulaPatches.EnableAll(logger);
        service.Debug("Akula is open for business.");
    }

    private AkulaConfig ReadConfig(string modPath)
    {
        var path = Path.Combine(modPath, "config.jsonc");
        if (!File.Exists(path))
        {
            return new AkulaConfig();
        }

        try
        {
            return JsonSerializer.Deserialize<AkulaConfig>(File.ReadAllText(path), JsonOptions) ?? new AkulaConfig();
        }
        catch (Exception ex)
        {
            logger.Warning($"[Akula] config.jsonc could not be read, using the defaults. ({ex.Message})");
            return new AkulaConfig();
        }
    }

    /// <summary>
    /// 1.2.69 (lovedoctor): the collector Goons and raiders come as two groups (the game never puts
    /// raiders in Knight's group), so they are made friends of each other. Only at "impossible",
    /// the collectors' difficulty: natural Goons and raiders are left as they are.
    /// </summary>
    private void BefriendCollectors()
    {
        var goons = new[] { WildSpawnType.bossKnight, WildSpawnType.followerBigPipe, WildSpawnType.followerBirdEye };
        void Befriend(string role, IEnumerable<WildSpawnType> friends)
        {
            var type = botTable.Types.FirstOrDefault(t => string.Equals(t.Key, role, StringComparison.OrdinalIgnoreCase)).Value;
            if (type?.BotDifficulty == null || !type.BotDifficulty.TryGetValue("impossible", out var difficulty) || difficulty?.Mind == null)
            {
                logger.Warning($"[Akula] {role} has no impossible difficulty; the debt collectors may fight each other.");
                return;
            }

            var list = difficulty.Mind.FriendlyBotTypes ?? new List<WildSpawnType>();
            foreach (var friend in friends.Where(f => !list.Contains(f)))
            {
                list.Add(friend);
            }

            difficulty.Mind.FriendlyBotTypes = list;
        }

        Befriend("pmcbot", goons);
        foreach (var goon in goons)
        {
            Befriend(goon.ToString(), new[] { WildSpawnType.pmcBot });
        }
    }

    /// <summary>A replacement costs 10% of the tier's capacity, which depends on the rouble stack size.</summary>
    private void SetReplacementPrices(AkulaData data, TraderAssort assort)
    {
        foreach (var tier in data.Tiers)
        {
            if (!assort.BarterScheme.TryGetValue(new MongoId(tier.ReplaceAssortId), out var schemes))
            {
                continue;
            }

            var price = Math.Round(service.Capacity(tier.Tier) * data.Economy.ReplacementFraction);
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
}
