using System.Collections.Generic;
using System.Text.Json.Serialization;
using SPTarkov.Server.Core.Models.Eft.Common.Request;
using SPTarkov.Server.Core.Models.Utils;

namespace Akula.Server.Models;

/// <summary>items/moving action "AkulaLaunder" / "AkulaBorrow" / "AkulaRepay".</summary>
public record AkulaAmountRequest : BaseInteractionRequestData
{
    [JsonPropertyName("amount")] public long Amount { get; set; }
}

/// <summary>POST /akula/swipe, sent by the client when the five-second swipe completes.</summary>
public record SwipeRequest : IRequestData
{
    /// <summary>Every personal card the player is carrying (usually one).</summary>
    [JsonPropertyName("personal")] public List<string> PersonalCardIds { get; set; } = new();

    [JsonPropertyName("card")] public string CardId { get; set; } = "";

    [JsonPropertyName("tpl")] public string CardTpl { get; set; } = "";

    [JsonPropertyName("location")] public string? Location { get; set; }

    /// <summary>The machine's position key (1.2.0), for "swipe at the ATM you repaired".</summary>
    [JsonPropertyName("atm")] public string? Atm { get; set; }
}

public record SwipeResponse
{
    /// <summary>ok, partial, no_personal, not_yours, locked, empty, full, offline, invalid</summary>
    [JsonPropertyName("result")] public string Result { get; set; } = "invalid";
    [JsonPropertyName("moved")] public long Moved { get; set; }
    [JsonPropertyName("remaining")] public long Remaining { get; set; }
    [JsonPropertyName("balance")] public long Balance { get; set; }
    [JsonPropertyName("capacity")] public long Capacity { get; set; }
}

/// <summary>POST /akula/repair, sent by the client when an ATM repair completes (the battery is already spent).</summary>
public record RepairRequest : IRequestData
{
    [JsonPropertyName("location")] public string? Location { get; set; }

    [JsonPropertyName("atm")] public string? Atm { get; set; }

    /// <summary>1.3.1: the Fika raid (raid code) the repair happened in, so the others in it see it; null outside Fika.</summary>
    [JsonPropertyName("raid")] public string? Raid { get; set; }

    /// <summary>1.3.1: the machine's centre, for the others in the raid to find it.</summary>
    [JsonPropertyName("pos")] public float[]? Pos { get; set; }
}

/// <summary>
/// 1.3.1: one ATM's state in a shared (Fika) raid. The first word on a machine wins: whether it started
/// the raid working, and later its repair.
/// </summary>
public record AtmMark
{
    [JsonPropertyName("pos")] public float[] Pos { get; set; } = new float[3];
    [JsonPropertyName("on")] public bool On { get; set; }
    /// <summary>Repaired by a player (screen and sound), not one that started the raid working.</summary>
    [JsonPropertyName("repaired")] public bool Repaired { get; set; }
    /// <summary>Who repaired it (session id), so their own game does not play it twice.</summary>
    [JsonPropertyName("by")] public string? By { get; set; }
}

/// <summary>POST /akula/atmsync, in a Fika raid every few seconds: this game's decisions in, the raid's out.</summary>
public record AtmSyncRequest : IRequestData
{
    [JsonPropertyName("raid")] public string? Raid { get; set; }
    [JsonPropertyName("marks")] public List<AtmMark>? Marks { get; set; }
}

public record AtmSyncResponse
{
    [JsonPropertyName("marks")] public List<AtmMark> Marks { get; set; } = new();
}

public record RepairResponse
{
    /// <summary>ok, offline, invalid</summary>
    [JsonPropertyName("result")] public string Result { get; set; } = "invalid";
    /// <summary>ATMs repaired this raid (transits included).</summary>
    [JsonPropertyName("repairs")] public int Repairs { get; set; }
    /// <summary>Different maps with a repaired ATM this raid (transits included).</summary>
    [JsonPropertyName("maps")] public int Maps { get; set; }
}

/// <summary>POST /akula/atmpower, sent at raid start: which of the map's ATMs start working.</summary>
public record AtmPowerRequest : IRequestData
{
    [JsonPropertyName("location")] public string? Location { get; set; }

    /// <summary>1.3.1: "location|Fika raid code"; everyone in that raid gets one draw. Null outside Fika.</summary>
    [JsonPropertyName("raid")] public string? Raid { get; set; }
}

public record AtmPowerResponse
{
    /// <summary>This raid's draw; everyone loading the same map at about the same time gets the same one.</summary>
    [JsonPropertyName("seed")] public int Seed { get; set; }
    /// <summary>Share of broken ATMs that start working (0..1).</summary>
    [JsonPropertyName("share")] public double Share { get; set; }
}

/// <summary>GET-style POST /akula/state: everything the client shows.</summary>
public record AkulaStateResponse
{
    [JsonPropertyName("enabled")] public bool Enabled { get; set; } = true;
    [JsonPropertyName("ownedTier")] public int OwnedTier { get; set; }
    [JsonPropertyName("cardId")] public string? CardId { get; set; }
    [JsonPropertyName("cardTier")] public int CardTier { get; set; }
    /// <summary>1.2.53: the personal card went home in a transit's send-to-stash box and is not rebound yet.</summary>
    [JsonPropertyName("cardMailed")] public bool CardMailed { get; set; }
    /// <summary>1.2.61: the running Proof of Loyalty chain, quest id to the server's status (0: no entry).</summary>
    [JsonPropertyName("proofChain")] public Dictionary<string, int> ProofChain { get; set; } = new();
    [JsonPropertyName("balance")] public long Balance { get; set; }
    [JsonPropertyName("capacity")] public long Capacity { get; set; }
    [JsonPropertyName("locked")] public bool Locked { get; set; }
    [JsonPropertyName("cut")] public double Cut { get; set; }
    [JsonPropertyName("interest")] public double Interest { get; set; }
    [JsonPropertyName("loanCap")] public long LoanCap { get; set; }
    [JsonPropertyName("canBorrow")] public bool CanBorrow { get; set; }
    /// <summary>Locale key explaining why borrowing is closed, or null.</summary>
    [JsonPropertyName("borrowBlock")] public string? BorrowBlock { get; set; }
    [JsonPropertyName("loan")] public LoanView? Loan { get; set; }
    /// <summary>Balances of looted cards this player holds, by item id.</summary>
    [JsonPropertyName("cards")] public Dictionary<string, CardView> Cards { get; set; } = new();
    /// <summary>Custom objective progress, by condition id.</summary>
    [JsonPropertyName("objectives")] public Dictionary<string, double> Objectives { get; set; } = new();
    /// <summary>1.2.33: objectives of active quests that are met, so the client can announce new ones.</summary>
    [JsonPropertyName("done")] public List<string> Done { get; set; } = new();
    /// <summary>Location ids whose ATMs work, or "*".</summary>
    [JsonPropertyName("atmMaps")] public List<string> AtmMaps { get; set; } = new();
    [JsonPropertyName("swipeSeconds")] public double SwipeSeconds { get; set; }
    [JsonPropertyName("repairSeconds")] public double RepairSeconds { get; set; }
    [JsonPropertyName("collectors")] public bool Collectors { get; set; }
    /// <summary>Personal card ids that are dead plastic (lost, seized, or someone else's).</summary>
    [JsonPropertyName("foreignCards")] public List<string> ForeignCards { get; set; } = new();
}

public record LoanView
{
    [JsonPropertyName("owed")] public long Owed { get; set; }
    [JsonPropertyName("principal")] public long Principal { get; set; }
    [JsonPropertyName("rate")] public double Rate { get; set; }
    [JsonPropertyName("raidsInDebt")] public int RaidsInDebt { get; set; }
    /// <summary>Raids left before the due date; 0 means it comes due after the next raid; negative means overdue.</summary>
    [JsonPropertyName("dueIn")] public int DueIn { get; set; }
    [JsonPropertyName("overdue")] public bool Overdue { get; set; }
    [JsonPropertyName("interestDue")] public long InterestDue { get; set; }
}

public record CardView
{
    [JsonPropertyName("balance")] public long Balance { get; set; }
    [JsonPropertyName("drained")] public bool Drained { get; set; }
}
