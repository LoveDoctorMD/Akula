using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Akula.Server.Data;

/// <summary>Runtime tables generated into db/akula_data.json by tools/generate.py.</summary>
public sealed class AkulaData
{
    [JsonPropertyName("traderId")] public string TraderId { get; set; } = "";
    [JsonPropertyName("tiers")] public List<TierDef> Tiers { get; set; } = new();
    [JsonPropertyName("looted")] public Dictionary<string, string> Looted { get; set; } = new();
    [JsonPropertyName("named")] public List<NamedDef> Named { get; set; } = new();
    [JsonPropertyName("spawns")] public SpawnTables Spawns { get; set; } = new();
    [JsonPropertyName("economy")] public EconomyDef Economy { get; set; } = new();
    [JsonPropertyName("messages")] public Dictionary<string, string> Messages { get; set; } = new();
    [JsonPropertyName("quests")] public QuestTables Quests { get; set; } = new();
    /// <summary>Barters whose cards must still carry a balance, by assort id (1.2.0).</summary>
    [JsonPropertyName("barters")] public Dictionary<string, BarterTerm> Barters { get; set; } = new();
    /// <summary>1.2.33: what a card paid into one of Akula's barters adds to his sales sum (loyalty), by template.</summary>
    [JsonPropertyName("tradeValues")] public Dictionary<string, long> TradeValues { get; set; } = new();
    /// <summary>1.2.34: barters a quest opens for good at any loyalty level, assort id -> quest id.</summary>
    [JsonPropertyName("questUnlocks")] public Dictionary<string, string> QuestUnlocks { get; set; } = new();
    /// <summary>1.2.34: the tribute seal's template.</summary>
    [JsonPropertyName("seal")] public string Seal { get; set; } = "";
}

public sealed class BarterTerm
{
    [JsonPropertyName("tier")] public int Tier { get; set; }
    [JsonPropertyName("min")] public long Min { get; set; }
}

public sealed class TierDef
{
    [JsonPropertyName("tier")] public int Tier { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("slots")] public int Slots { get; set; }
    [JsonPropertyName("loanCap")] public long LoanCap { get; set; }
    [JsonPropertyName("cut")] public double Cut { get; set; }
    [JsonPropertyName("interest")] public double Interest { get; set; }
    [JsonPropertyName("level")] public int Level { get; set; }
    [JsonPropertyName("rep")] public double Rep { get; set; }
    [JsonPropertyName("upgradePrice")] public long UpgradePrice { get; set; }
    [JsonPropertyName("personalTpl")] public string PersonalTpl { get; set; } = "";
    [JsonPropertyName("upgradeAssortId")] public string? UpgradeAssortId { get; set; }
    [JsonPropertyName("replaceAssortId")] public string ReplaceAssortId { get; set; } = "";
}

public sealed class NamedDef
{
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("tpl")] public string Tpl { get; set; } = "";
    [JsonPropertyName("drainedTpl")] public string DrainedTpl { get; set; } = "";
    [JsonPropertyName("roles")] public List<string> Roles { get; set; } = new();
    /// <summary>Per-kill chance for rank-and-file carriers; null for bosses, who use the boss roll.</summary>
    [JsonPropertyName("chance")] public double? Chance { get; set; }
    /// <summary>1.2.60: rolls like a boss but spawns as a squad of one role (Black Division), so pity gives one carrier.</summary>
    [JsonPropertyName("squad")] public bool Squad { get; set; }
    /// <summary>1.2.34: this boss's card can turn up in a safe or cache (a stash).</summary>
    [JsonPropertyName("stash")] public bool Stash { get; set; }
    /// <summary>1.2.34: maps a stash of this card can be on (location ids); empty = any map.</summary>
    [JsonPropertyName("stashMaps")] public List<string> StashMaps { get; set; } = new();
}

public sealed class SpawnTables
{
    [JsonPropertyName("scavRoles")] public List<string> ScavRoles { get; set; } = new();
    [JsonPropertyName("raiderGuardRoles")] public List<string> RaiderGuardRoles { get; set; } = new();
    [JsonPropertyName("unnamedBossRoles")] public List<string> UnnamedBossRoles { get; set; } = new();
    [JsonPropertyName("scav")] public SpawnRow Scav { get; set; } = new();
    [JsonPropertyName("pmc")] public List<SpawnRow> Pmc { get; set; } = new();
    [JsonPropertyName("raiderGuard")] public SpawnRow RaiderGuard { get; set; } = new();

    /// <summary>1.2.26: the most a Minnow ever holds, whatever carried it (a PMC row or container may run higher).</summary>
    [JsonPropertyName("minnowBalance")] public BalanceRange? MinnowBalance { get; set; }
    [JsonPropertyName("boss")] public BossRow Boss { get; set; } = new();
    /// <summary>1.2.22: cards in static loot containers (jackets, bodies, caches, safes).</summary>
    [JsonPropertyName("containers")] public List<ContainerRow> Containers { get; set; } = new();
}

/// <summary>One roll per container of these templates when a map's loot is generated.</summary>
public sealed class ContainerRow
{
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    [JsonPropertyName("containers")] public List<string> ContainerTpls { get; set; } = new();
    [JsonPropertyName("chance")] public double Chance { get; set; }
    [JsonPropertyName("tiers")] public List<int> Tiers { get; set; } = new();
    [JsonPropertyName("weights")] public List<double> Weights { get; set; } = new();
    [JsonPropertyName("min")] public long Min { get; set; }
    [JsonPropertyName("max")] public long Max { get; set; }
    /// <summary>1.2.34: share of this container's cards that are a boss's named card (a stash).</summary>
    [JsonPropertyName("named_chance")] public double NamedChance { get; set; }
}

public sealed class BalanceRange
{
    [JsonPropertyName("min")] public long Min { get; set; }
    [JsonPropertyName("max")] public long Max { get; set; }
}

public sealed class SpawnRow
{
    [JsonPropertyName("min_level")] public int MinLevel { get; set; }
    [JsonPropertyName("max_level")] public int MaxLevel { get; set; } = 999;
    [JsonPropertyName("chance")] public double Chance { get; set; }
    [JsonPropertyName("tiers")] public List<int> Tiers { get; set; } = new();
    [JsonPropertyName("weights")] public List<double> Weights { get; set; } = new();
    [JsonPropertyName("min")] public long Min { get; set; }
    [JsonPropertyName("max")] public long Max { get; set; }
}

public sealed class BossRow
{
    [JsonPropertyName("none")] public double None { get; set; }
    [JsonPropertyName("ordinary")] public double Ordinary { get; set; }
    [JsonPropertyName("named")] public double Named { get; set; }
    [JsonPropertyName("ordinary_tiers")] public List<int> OrdinaryTiers { get; set; } = new();
    [JsonPropertyName("ordinary_weights")] public List<double> OrdinaryWeights { get; set; } = new();
    [JsonPropertyName("ordinary_min")] public long OrdinaryMin { get; set; }
    [JsonPropertyName("ordinary_max")] public long OrdinaryMax { get; set; }
    [JsonPropertyName("named_min")] public long NamedMin { get; set; }
    [JsonPropertyName("named_max")] public long NamedMax { get; set; }
    /// <summary>1.2.27: the named card is guaranteed by this kill of a boss (or the Priest).</summary>
    [JsonPropertyName("pity_boss")] public int PityBoss { get; set; } = 5;
    /// <summary>1.2.27: the same for rank-and-file carriers (the Cultists' card).</summary>
    [JsonPropertyName("pity_rank_and_file")] public int PityRankAndFile { get; set; } = 30;
}

public sealed class EconomyDef
{
    [JsonPropertyName("due_raids")] public int DueRaids { get; set; }
    [JsonPropertyName("rep_hit_due")] public double RepHitDue { get; set; }
    [JsonPropertyName("rep_hit_after")] public double RepHitAfter { get; set; }
    [JsonPropertyName("collector_start_raid")] public int CollectorStartRaid { get; set; }
    [JsonPropertyName("collector_base_chance")] public double CollectorBaseChance { get; set; }
    [JsonPropertyName("collector_step_chance")] public double CollectorStepChance { get; set; }
    [JsonPropertyName("collector_max_chance")] public double CollectorMaxChance { get; set; }
    [JsonPropertyName("lock_raid")] public int LockRaid { get; set; }
    [JsonPropertyName("on_time_bonus")] public double OnTimeBonus { get; set; }
    [JsonPropertyName("wash_drip_step")] public long WashDripStep { get; set; }
    [JsonPropertyName("wash_drip_rep")] public double WashDripRep { get; set; }
    [JsonPropertyName("replacement_fraction")] public double ReplacementFraction { get; set; }
    [JsonPropertyName("collection_card_rep")] public double CollectionCardRep { get; set; }
    [JsonPropertyName("collection_set_rep")] public double CollectionSetRep { get; set; }
    [JsonPropertyName("collection_cap_bonus")] public double CollectionCapBonus { get; set; }
    [JsonPropertyName("pol_rep_hit_on_fail")] public double PolRepHitOnFail { get; set; }
    [JsonPropertyName("pol_restore")] public double PolRestore { get; set; }
    [JsonPropertyName("pol_deadline_raids")] public int PolDeadlineRaids { get; set; }
    [JsonPropertyName("swipe_seconds")] public double SwipeSeconds { get; set; }
    [JsonPropertyName("repair_seconds")] public double RepairSeconds { get; set; } = 10;
    [JsonPropertyName("underTierMultiplier")] public double UnderTierMultiplier { get; set; } = 5;
    [JsonPropertyName("card_loss_rep")] public double CardLossRep { get; set; } = -0.10;
    [JsonPropertyName("rep_grace")] public double RepGrace { get; set; } = 0.20;
    [JsonPropertyName("goodwill_buffer")] public double GoodwillBuffer { get; set; } = 0.10;
    [JsonPropertyName("daily_rep")] public double DailyRep { get; set; } = 0.0;
    [JsonPropertyName("weekly_rep")] public double WeeklyRep { get; set; } = 0.0;
    /// <summary>1.2.33: laundering cut is this much lower while a loan is open.</summary>
    [JsonPropertyName("loan_wash_discount")] public double LoanWashDiscount { get; set; }
    [JsonPropertyName("daily_count")] public int DailyCount { get; set; } = 3;
    [JsonPropertyName("weekly_count")] public int WeeklyCount { get; set; } = 2;
}

public sealed class QuestTables
{
    [JsonPropertyName("main")] public List<string> Main { get; set; } = new();
    /// <summary>Standing each main-line quest pays: the sum over completed ones is the standing Akula expects.</summary>
    [JsonPropertyName("mainRep")] public Dictionary<string, double> MainRep { get; set; } = new();
    /// <summary>Quests whose reward is a personal card, and its tier.</summary>
    [JsonPropertyName("cardQuests")] public Dictionary<string, int> CardQuests { get; set; } = new();
    /// <summary>Proof of Loyalty chains, in order, by the tier of the lost card (1.2.1).</summary>
    [JsonPropertyName("proof")] public Dictionary<string, List<string>> Proof { get; set; } = new();
    [JsonPropertyName("repeatables")] public List<RepeatableDef> Repeatables { get; set; } = new();
    /// <summary>The Wall's hand-in conditions: condition id -> named card key.</summary>
    [JsonPropertyName("wall")] public Dictionary<string, string> Wall { get; set; } = new();
    /// <summary>Quests from earlier versions, taken out of profiles.</summary>
    [JsonPropertyName("retired")] public List<string> Retired { get; set; } = new();
    [JsonPropertyName("objectives")] public Dictionary<string, ObjectiveDef> Objectives { get; set; } = new();
}

public sealed class RepeatableDef
{
    [JsonPropertyName("quest")] public string Quest { get; set; } = "";
    /// <summary>daily or weekly</summary>
    [JsonPropertyName("kind")] public string Kind { get; set; } = "";
    /// <summary>1.2.31: the kind of job (wash, repair, loan...); a board never hands out the same kind twice running.</summary>
    [JsonPropertyName("cat")] public string Category { get; set; } = "";
    [JsonPropertyName("min")] public int MinTier { get; set; }
    [JsonPropertyName("max")] public int MaxTier { get; set; }
}

/// <summary>One custom ("AkulaObjective") quest condition.</summary>
public sealed class ObjectiveDef
{
    [JsonPropertyName("quest")] public string Quest { get; set; } = "";
    [JsonPropertyName("type")] public string Type { get; set; } = "";
    [JsonPropertyName("value")] public double Value { get; set; }
    [JsonPropertyName("param")] public double Param { get; set; }
    /// <summary>Position in the quest; with Ordered, a step only counts once every earlier step is done.</summary>
    [JsonPropertyName("step")] public int Step { get; set; }
    /// <summary>Steps sharing a group must all happen in one raid, or they start over.</summary>
    [JsonPropertyName("group")] public string Group { get; set; } = "";
    [JsonPropertyName("ordered")] public bool Ordered { get; set; }
    /// <summary>One of a loan's three sub-steps (numbered step*10+k).</summary>
    [JsonPropertyName("local")] public bool Local { get; set; }
}

/// <summary>config.jsonc next to the mod dll.</summary>
public sealed class AkulaConfig
{
    [JsonPropertyName("atmMaps")] public List<string> AtmMaps { get; set; } = new() { "*" };
    [JsonPropertyName("atmStartWorking")] public double AtmStartWorking { get; set; } = 0.30;
    [JsonPropertyName("collectorScalesWithDebt")] public bool CollectorScalesWithDebt { get; set; }
    [JsonPropertyName("collectorDebtStep")] public double CollectorDebtStep { get; set; } = 0.05;
    [JsonPropertyName("borrowBlockAfterFailedProofRaids")] public int BorrowBlockAfterFailedProofRaids { get; set; }
    [JsonPropertyName("collectorsEnabled")] public bool CollectorsEnabled { get; set; } = true;
    [JsonPropertyName("debugLogging")] public bool DebugLogging { get; set; }
}
