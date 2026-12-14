using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using Newtonsoft.Json;
using SPT.Common.Http;
using UnityEngine;

namespace Akula.Client.Atm;

/// <summary>
/// 1.3.1 (lovedoctor, Fika: the client's repairs never showed for the host, and the two saw different
/// machines working from the start). In a Fika raid every game keeps the map's ATMs in step through
/// the server, by the raid's code:
/// <list type="bullet">
/// <item>A machine's start-of-raid roll is not lit here; it is proposed. The server keeps the first
/// word on each machine, so every game lights the same ones, even when a machine's two copies
/// loaded in a different order on another PC and rolled from a slightly different spot.</item>
/// <item>A repair is reported with the machine's position. The others light its screen and play
/// the same granted sound at the machine when their next poll (every 3 s) brings it.</item>
/// </list>
/// Outside Fika (no raid code) none of this runs and AtmPower works as before.
/// </summary>
public static class AtmShare
{
#pragma warning disable CS0649 // filled by Json.NET
    private sealed class Mark
    {
        [JsonProperty("pos")] public float[] Pos;
        [JsonProperty("on")] public bool On;
        [JsonProperty("repaired")] public bool Repaired;
        [JsonProperty("by")] public string By;
    }

    private sealed class SyncAnswer
    {
        [JsonProperty("marks")] public List<Mark> Marks;
    }
#pragma warning restore CS0649

    /// <summary>A machine's copies sit within 0.6 m (AtmFinder.TwinDistance); the server matches at the same distance.</summary>
    private const float MatchDistance = 0.75f;

    private const float PollSeconds = 3f;

    // Fika's own raid code, read by name: Akula keeps no hard dependency on Fika.
    private static readonly PropertyInfo RaidCode =
        AccessTools.TypeByName("Fika.Core.Main.Utils.FikaBackendUtils") is Type t ? AccessTools.Property(t, "RaidCode") : null;

    private static readonly List<Mark> Pending = new List<Mark>();
    private static float _next;
    private static bool _busy;
    private static int _raid;

    /// <summary>"location|raid code" while in a Fika raid, null otherwise.</summary>
    public static string Raid { get; private set; }

    /// <summary>The key for this raid, or null outside Fika.</summary>
    public static string RaidKey(string location)
    {
        try
        {
            var code = RaidCode?.GetValue(null) as string;
            return string.IsNullOrWhiteSpace(code) ? null : $"{location}|{code}";
        }
        catch (Exception ex)
        {
            AkulaPlugin.Debug($"ATM share: no Fika raid code ({ex.Message})");
            return null;
        }
    }

    /// <summary>Raid start: forget the last raid's marks.</summary>
    public static void Begin(string raidKey)
    {
        _raid++;
        Raid = raidKey;
        lock (Pending)
        {
            Pending.Clear();
        }

        _next = 0f;
        if (raidKey != null)
        {
            AkulaPlugin.Debug($"ATM share: Fika raid {raidKey}, ATMs kept in step with the others");
        }
    }

    /// <summary>This game's roll for a machine, sent on the next poll.</summary>
    public static void Propose(AkulaAtm atm, bool on)
    {
        lock (Pending)
        {
            Pending.Add(new Mark { Pos = Pos(atm.Center), On = on });
        }

        _next = 0f; // send it now rather than in up to three seconds
    }

    public static float[] Pos(Vector3 v) => new[] { v.x, v.y, v.z };

    /// <summary>From AkulaPlugin.Update in raid.</summary>
    public static void Tick()
    {
        if (Raid == null || _busy || Time.realtimeSinceStartup < _next)
        {
            return;
        }

        _next = Time.realtimeSinceStartup + PollSeconds;
        _ = Sync();
    }

    private static async Task Sync()
    {
        _busy = true;
        var raid = _raid;
        List<Mark> sending;
        lock (Pending)
        {
            sending = Pending.ToList();
            Pending.Clear();
        }

        try
        {
            var json = await RequestHandler.PostJsonAsync("/akula/atmsync", JsonConvert.SerializeObject(new { raid = Raid, marks = sending }));
            var answer = string.IsNullOrEmpty(json) ? null : JsonConvert.DeserializeObject<SyncAnswer>(json);
            if (raid == _raid && answer?.Marks != null)
            {
                AkulaPlugin.OnMainThread(() => Apply(raid, answer.Marks));
            }
        }
        catch (Exception ex)
        {
            AkulaPlugin.Debug($"ATM share: sync failed ({ex.Message}); trying again");
            if (raid == _raid)
            {
                lock (Pending)
                {
                    Pending.InsertRange(0, sending);
                }
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private static void Apply(int raid, List<Mark> marks)
    {
        if (raid != _raid)
        {
            return;
        }

        foreach (var mark in marks)
        {
            if (mark?.Pos == null || mark.Pos.Length < 3)
            {
                continue;
            }

            // A machine that has not streamed in yet is found on a later poll (the whole list comes every time).
            var atm = Nearest(new Vector3(mark.Pos[0], mark.Pos[1], mark.Pos[2]));
            if (atm == null)
            {
                continue;
            }

            AtmPower.MarkDecided(atm);
            if (!mark.On || atm.Lit || atm.Repaired)
            {
                continue;
            }

            if (mark.Repaired && mark.By == SPT.Reflection.Utils.PatchConstants.BackEndSession?.Profile?.Id)
            {
                // This game's own repair, on another copy of the machine: lit, without a second sound.
                AtmScreen.TurnOn(atm, null);
                atm.Repaired = true;
            }
            else if (mark.Repaired)
            {
                // Someone else's repair: the screen comes on and the machine sounds, as it did for them.
                AtmScreen.TurnOn(atm, null);
                atm.Repaired = true;
                AtmSounds.Granted(AtmSwipe.SoundPoint(atm));
                AkulaPlugin.Debug($"ATM share: '{atm.Machine?.name}' at {atm.Center.ToString("F1")} repaired by another player");
            }
            else if (AtmScreen.TurnOn(atm, null))
            {
                atm.Repaired = true;
                atm.StartedWorking = true;
                AtmPower.CountStarted();
                AkulaPlugin.Debug($"ATM share: '{atm.Machine?.name}' at {atm.Center.ToString("F1")} starts working (raid's draw)");
            }
        }
    }

    private static AkulaAtm Nearest(Vector3 pos)
    {
        AkulaAtm best = null;
        var bestDistance = MatchDistance * MatchDistance;
        foreach (var atm in AtmFinder.Machines)
        {
            if (atm == null || atm.Lit)
            {
                continue; // a machine the map lights itself is never in the list
            }

            var d = (atm.Center - pos).sqrMagnitude;
            if (d <= bestDistance)
            {
                best = atm;
                bestDistance = d;
            }
        }

        return best;
    }
}
