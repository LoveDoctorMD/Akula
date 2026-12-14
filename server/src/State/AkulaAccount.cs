using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Akula.Server.State;

/// <summary>
/// Everything Akula knows about one player. Persisted inside the player's own
/// SPT profile (profile.json, key "akula"), so it travels with backups and is
/// harmless if the mod is ever removed.
/// </summary>
public sealed class AkulaAccount
{
    [JsonPropertyName("v")] public int Version { get; set; } = 1;

    /// <summary>Highest tier ever issued or bought. 0 = no account yet.</summary>
    [JsonPropertyName("ownedTier")] public int OwnedTier { get; set; }

    /// <summary>Item id of the personal card currently held, or null when none is held.</summary>
    [JsonPropertyName("cardId")] public string? CardId { get; set; }

    [JsonPropertyName("cardTier")] public int CardTier { get; set; }

    /// <summary>Dirty roubles on the personal card.</summary>
    [JsonPropertyName("balance")] public long Balance { get; set; }

    [JsonPropertyName("locked")] public bool Locked { get; set; }

    [JsonPropertyName("loan")] public LoanState? Loan { get; set; }

    [JsonPropertyName("loanSeq")] public int LoanSeq { get; set; }

    /// <summary>Raids completed (PMC or Scav, survived or not) since the account was first seen.</summary>
    [JsonPropertyName("raids")] public long RaidCount { get; set; }

    [JsonPropertyName("careerWashed")] public long CareerWashed { get; set; }

    [JsonPropertyName("washDrips")] public long WashDripsPaid { get; set; }
    /// <summary>
    /// 1.2.50 (lovedoctor, Test 8): the personal card went home through a transit's send-to-stash. The
    /// mail gives it a new id, so it is not lost: the next card of its tier in the stash takes over.
    /// </summary>
    [JsonPropertyName("cardMailed")] public bool CardMailed { get; set; }
    /// <summary>
    /// 1.3.1 (lovedoctor, Fika: cards swapped between players were retired at the raid's end): when
    /// the personal card is missing after a raid the player did not die with it in, it may be in a
    /// teammate's hands. It stays this account's card (unix time it went missing, 0 = it is home)
    /// until it comes back, or is found on nobody once no one else is in a raid: then it is lost.
    /// </summary>
    [JsonPropertyName("cardAwaySince")] public long CardAwaySince { get; set; }
    /// <summary>
    /// 1.2.51: standing owed from a card loss noticed as a raid started. The raid's end writes the
    /// game's own copy of the trader standings back over the profile, which erased a change made
    /// at the start; it is applied at the raid's end instead.
    /// </summary>
    [JsonPropertyName("pendingRep")] public double PendingRep { get; set; }

    [JsonPropertyName("capBonus")] public bool CollectionCapBonus { get; set; }

    [JsonPropertyName("collectionCycle")] public int CollectionCycle { get; set; }

    [JsonPropertyName("collectionDone")] public List<string> CollectionHandedIn { get; set; } = new();

    [JsonPropertyName("collectionReset")] public bool CollectionResetPending { get; set; }

    [JsonPropertyName("proof")] public ProofState Proof { get; set; } = new();

    [JsonPropertyName("borrowBlockedUntil")] public long BorrowBlockedUntilRaid { get; set; }

    /// <summary>Progress of custom quest objectives, by condition id.</summary>
    [JsonPropertyName("objectives")] public Dictionary<string, double> Objectives { get; set; } = new();

    /// <summary>For loan objectives: condition id of the "borrow" step -> loan id it latched onto.</summary>
    [JsonPropertyName("loanTracks")] public Dictionary<string, int> LoanTracks { get; set; } = new();

    /// <summary>Looted and named card balances for cards this account holds, by item id.</summary>
    [JsonPropertyName("cards")] public Dictionary<string, CardRecord> Cards { get; set; } = new();

    /// <summary>
    /// 1.2.27 (lovedoctor): pity counter per named card key: the player's kills of that card's carriers
    /// since they last brought the card out. At the threshold, the carrier spawns with the card.
    /// </summary>
    [JsonPropertyName("namedPity")] public Dictionary<string, int> NamedPity { get; set; } = new();

    /// <summary>Personal card ids that were lost or seized. They stay dead plastic forever.</summary>
    [JsonPropertyName("lostCards")] public List<string> LostCardIds { get; set; } = new();

    [JsonPropertyName("raid")] public RaidState Raid { get; set; } = new();

    /// <summary>The day and week (UTC) the dailies and weeklies were last reset for (1.2.0).</summary>
    [JsonPropertyName("dailyPeriod")] public long DailyPeriod { get; set; }
    [JsonPropertyName("weeklyPeriod")] public long WeeklyPeriod { get; set; }

    /// <summary>
    /// 1.2.31 (lovedoctor): wash objectives only count money swiped from cards looted in raid while
    /// the task runs. Per wash condition id: roubles swiped that way and not yet laundered for it.
    /// </summary>
    [JsonPropertyName("washPools")] public Dictionary<string, long> WashPools { get; set; } = new();

    /// <summary>1.2.31: per "repair on N maps, any raids" condition id, the maps repaired on so far.</summary>
    [JsonPropertyName("objectiveMaps")] public Dictionary<string, List<string>> ObjectiveMaps { get; set; } = new();

    /// <summary>1.2.31: Operational tasks layout (1 = one task each, rolling timers).</summary>
    [JsonPropertyName("boardsVersion")] public int BoardsVersion { get; set; }
    /// <summary>1.2.33: the sales sum was lifted once to keep the loyalty level held before the trade requirement.</summary>
    [JsonPropertyName("salesGrandfathered")] public bool SalesGrandfathered { get; set; }

    /// <summary>1.2.31: the last task each board handed out ("daily"/"weekly" -> quest id), so the next one differs.</summary>
    [JsonPropertyName("boardLast")] public Dictionary<string, string> BoardLast { get; set; } = new();
}

public sealed class LoanState
{
    [JsonPropertyName("id")] public int Id { get; set; }
    [JsonPropertyName("principal")] public long Principal { get; set; }
    [JsonPropertyName("owed")] public double Owed { get; set; }
    [JsonPropertyName("tier")] public int TierAtTake { get; set; }
    [JsonPropertyName("rate")] public double Rate { get; set; }
    /// <summary>Raids completed since the loan was taken (the escalation counter).</summary>
    [JsonPropertyName("raidsInDebt")] public int RaidsInDebt { get; set; }
    /// <summary>Raids completed while this loan was open (never reset; for the on-time bonus).</summary>
    [JsonPropertyName("raidsHeld")] public int RaidsHeld { get; set; }
    [JsonPropertyName("penalty")] public bool Penalty { get; set; }
    [JsonPropertyName("interestSinceReset")] public double InterestSinceReset { get; set; }
    /// <summary>1.2.33: everything paid back so far (past the principal it is interest, which counts as trade).</summary>
    [JsonPropertyName("paid")] public double Paid { get; set; }
    [JsonPropertyName("halfCap")] public bool HalfCap { get; set; }
    [JsonPropertyName("wentOverdue")] public bool WentOverdue { get; set; }
}

public sealed class ProofState
{
    /// <summary>none, offered, succeeded, failed</summary>
    [JsonPropertyName("status")] public string Status { get; set; } = "none";
    [JsonPropertyName("offeredAtRaid")] public long OfferedAtRaid { get; set; }
    /// <summary>Tier of the card whose loss started this Proof of Loyalty.</summary>
    [JsonPropertyName("lostTier")] public int LostTier { get; set; }
}

public sealed class CardRecord
{
    [JsonPropertyName("tpl")] public string Tpl { get; set; } = "";
    [JsonPropertyName("tier")] public int Tier { get; set; }
    /// <summary>Named card key, or null for an ordinary tier card.</summary>
    [JsonPropertyName("named")] public string? Named { get; set; }
    [JsonPropertyName("balance")] public long Balance { get; set; }
    [JsonPropertyName("original")] public long Original { get; set; }
    [JsonPropertyName("created")] public long CreatedUnix { get; set; }
}

/// <summary>Per-raid scratch state, reset when a raid starts.</summary>
public sealed class RaidState
{
    [JsonPropertyName("swipes")] public int Swipes { get; set; }
    [JsonPropertyName("swiped")] public long Swiped { get; set; }
    [JsonPropertyName("tookLoan")] public bool TookLoan { get; set; }
    [JsonPropertyName("collectors")] public bool Collectors { get; set; }
    [JsonPropertyName("isPmc")] public bool IsPmc { get; set; } = true;
    [JsonPropertyName("location")] public string Location { get; set; } = "";
    /// <summary>ATMs repaired this raid, transits included.</summary>
    [JsonPropertyName("repairs")] public int Repairs { get; set; }
    /// <summary>Maps (normalised location ids) with a repaired ATM this raid, transits included.</summary>
    [JsonPropertyName("repairMaps")] public List<string> RepairMaps { get; set; } = new();
    /// <summary>Maps with a swipe this raid (1.2.0).</summary>
    [JsonPropertyName("swipeMaps")] public List<string> SwipeMaps { get; set; } = new();
    /// <summary>ATMs ("map|x,y,z") repaired this raid, and those of them already swiped at.</summary>
    [JsonPropertyName("repairedAtms")] public List<string> RepairedAtms { get; set; } = new();
    [JsonPropertyName("swipedRepaired")] public List<string> SwipedRepaired { get; set; } = new();
    /// <summary>The last raid ended in a map-to-map transit, so the next start continues this raid.</summary>
    [JsonPropertyName("inTransit")] public bool InTransit { get; set; }
    /// <summary>
    /// 1.3.1 (lovedoctor, Fika: the client's next leg came without a transition type): where the
    /// transit leads (lowercase, empty when the end did not say) and when it ended (unix seconds).
    /// </summary>
    [JsonPropertyName("transitTo")] public string TransitTo { get; set; } = "";
    [JsonPropertyName("transitAt")] public long TransitAt { get; set; }
    /// <summary>
    /// 1.2.31 (lovedoctor: a stash card finished Fresh Paint): looted cards the player brought into
    /// the raid. Swiping one still moves its money, but no task counts it.
    /// </summary>
    [JsonPropertyName("carriedIn")] public List<string> CarriedIn { get; set; } = new();
    /// <summary>1.2.31: swipes this raid of cards looted in it (the ones tasks count).</summary>
    [JsonPropertyName("freshSwipes")] public int FreshSwipes { get; set; }
    /// <summary>1.2.50: kills already counted for the pity counters this raid, across transits.</summary>
    [JsonPropertyName("pityVictims")] public List<string> PityVictims { get; set; } = new();
}
