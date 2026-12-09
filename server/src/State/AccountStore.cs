using System;
using System.Collections.Generic;
using System.Text.Json;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Utils;

namespace Akula.Server.State;

/// <summary>
/// Reads and writes <see cref="AkulaAccount"/> records. Each account lives in its
/// owner's profile under the "akula" key, which SPT keeps through
/// <c>[JsonExtensionData]</c> and writes back on every profile save.
/// </summary>
[Injectable(InjectionType.Singleton)]
public sealed class AccountStore(ProfileHelper profileHelper, ISptLogger<AccountStore> logger)
{
    public const string Key = "akula";

    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    public AkulaAccount Get(MongoId sessionId) => Get(profileHelper.GetFullProfile(sessionId));

    public AkulaAccount Get(SptProfile profile)
    {
        var account = TryGet(profile);
        if (account != null)
        {
            return account;
        }

        // 1.2.34: an account opened under the trade requirement has nothing to grandfather.
        account = new AkulaAccount { SalesGrandfathered = true };
        profile.ExtensionData ??= new();
        profile.ExtensionData[Key] = account;
        return account;
    }

    /// <summary>The account in this profile, or null when the player has never met Akula.</summary>
    public AkulaAccount? TryGet(SptProfile? profile)
    {
        if (profile?.ExtensionData == null || !profile.ExtensionData.TryGetValue(Key, out var raw) || raw == null)
        {
            return null;
        }

        if (raw is AkulaAccount live)
        {
            return live;
        }

        AkulaAccount? parsed = null;
        try
        {
            parsed = raw switch
            {
                JsonElement element => element.Deserialize<AkulaAccount>(Options),
                string text => JsonSerializer.Deserialize<AkulaAccount>(text, Options),
                _ => JsonSerializer.Deserialize<AkulaAccount>(JsonSerializer.Serialize(raw), Options)
            };
        }
        catch (Exception ex)
        {
            logger.Error($"[Akula] Could not read the account stored in profile {profile.ProfileInfo?.ProfileId}; starting a fresh one. {ex.Message}");
        }

        parsed ??= new AkulaAccount { SalesGrandfathered = true };
        Normalise(parsed);

        // 1.2.67 (lovedoctor: a reinstall is a fresh start). SPT's removal clean-up
        // (removeModItemsFromProfile, removeInvalidTradersFromProfile) takes Akula's cards, quests
        // and standing out of the profile but leaves this record, so a reinstall found an account
        // with a tier and no card, took that for a card loss (-0.10, Proof of Loyalty) and offered
        // First Account again. Every account with progress has a First Account entry (it is what
        // opens tier 1), so progress without one means the clean-up ran: start the account over.
        if (WipedByCleanUp(profile, parsed))
        {
            logger.Info($"[Akula] profile {profile.ProfileInfo?.ProfileId} was cleaned of Akula's quests (mod removed and reinstalled): account tier {parsed.OwnedTier} started over");
            parsed = new AkulaAccount { SalesGrandfathered = true };
            Normalise(parsed);
        }

        profile.ExtensionData[Key] = parsed;
        return parsed;
    }

    /// <summary>First Account's quest id, set by the service when Akula's data loads.</summary>
    public string? FirstQuestId { get; set; }

    private bool WipedByCleanUp(SptProfile profile, AkulaAccount a)
    {
        if (FirstQuestId == null || (a.OwnedTier <= 0 && a.CardId == null && a.Loan == null))
        {
            return false;
        }

        var quests = profile.CharacterData?.PmcData?.Quests;
        return quests != null && !quests.Exists(q => q.QId.ToString() == FirstQuestId);
    }

    /// <summary>Every profile on this server that has an Akula account, with the account.</summary>
    public IEnumerable<(MongoId SessionId, SptProfile Profile, AkulaAccount Account)> All()
    {
        foreach (var (id, profile) in profileHelper.GetProfiles())
        {
            var account = TryGet(profile);
            if (account != null)
            {
                yield return (id, profile, account);
            }
        }
    }

    private static void Normalise(AkulaAccount a)
    {
        a.CollectionHandedIn ??= new List<string>();
        a.Objectives ??= new Dictionary<string, double>();
        a.LoanTracks ??= new Dictionary<string, int>();
        a.Cards ??= new Dictionary<string, CardRecord>();
        a.LostCardIds ??= new List<string>();
        a.Proof ??= new ProofState();
        a.Raid ??= new RaidState();
    }
}
