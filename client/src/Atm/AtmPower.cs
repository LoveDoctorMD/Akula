using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Newtonsoft.Json;
using SPT.Common.Http;
using UnityEngine;

namespace Akula.Client.Atm;

/// <summary>
/// Some of the map's broken ATMs start the raid already working (server config
/// "atmStartWorking", 30% by default), so finding one is not always a battery hunt.
/// <list type="bullet">
/// <item>The server hands out a seed per raid; each machine is kept or not by hashing the
/// seed with where it stands. Every player in a Fika raid gets the same seed, so they all
/// see the same machines working, and a machine that streams in late is decided the same way.</item>
/// <item>Only machines whose screen can be lit without anyone looking at them are picked
/// (a known model, or the map's own screen quad), so none works without showing it.</item>
/// <item>They count as working, not as repairs: no repair report, no quest progress.</item>
/// </list>
/// </summary>
public static class AtmPower
{
#pragma warning disable CS0649 // filled by Json.NET
    private sealed class Draw
    {
        [JsonProperty("seed")] public int Seed;
        [JsonProperty("share")] public double Share;
    }
#pragma warning restore CS0649

    private static Draw _draw;
    private static int _raid;
    private static readonly HashSet<AkulaAtm> Decided = new HashSet<AkulaAtm>();

    public static int StartedWorking { get; private set; }

    /// <summary>Raid start: forget the last raid and ask the server for this one's draw.</summary>
    public static async Task Begin(string location)
    {
        var raid = ++_raid;
        _draw = null;
        Decided.Clear();
        StartedWorking = 0;

        // 1.3.1: in a Fika raid the draw and the machines' state belong to the raid (AtmShare).
        var shared = AtmShare.RaidKey(location);
        AtmShare.Begin(shared);

        Draw draw = null;
        try
        {
            var json = await RequestHandler.PostJsonAsync("/akula/atmpower", JsonConvert.SerializeObject(new { location, raid = shared }));
            draw = string.IsNullOrEmpty(json) ? null : JsonConvert.DeserializeObject<Draw>(json);
        }
        catch (Exception ex)
        {
            AkulaPlugin.Log.LogWarning($"ATM draw request failed: {ex.Message}");
        }

        if (raid != _raid || draw == null || draw.Share <= 0)
        {
            return; // a newer raid started meanwhile, or nothing starts working
        }

        _draw = draw;
        AkulaPlugin.Debug($"ATM draw: seed {draw.Seed}, {draw.Share:P0} of broken machines start working");
        foreach (var atm in AtmFinder.Machines)
        {
            Consider(atm);
        }

        AkulaPlugin.Debug($"ATMs working from the start: {StartedWorking} of {AtmFinder.Found - AtmFinder.FoundLit} broken");
    }

    /// <summary>Decide one machine (called for every hook, also those that stream in later).</summary>
    public static void Consider(AkulaAtm atm)
    {
        if (_draw == null || atm == null || atm.Lit || atm.Repaired || !Decided.Add(atm))
        {
            return;
        }

        var on = Roll(_draw.Seed, atm.Center) < _draw.Share && AtmScreen.CanLightUnattended(atm.Machine);
        if (AtmShare.Raid != null)
        {
            // 1.3.1: in a Fika raid the roll is only this game's word; the raid's list decides (AtmShare.Apply).
            AtmShare.Propose(atm, on);
            return;
        }

        if (!on)
        {
            return;
        }

        if (AtmScreen.TurnOn(atm, null))
        {
            atm.Repaired = true;
            atm.StartedWorking = true;
            StartedWorking++;
            AkulaPlugin.Debug($"ATM '{atm.Machine.name}' at {atm.Center.ToString("F1")} starts working");
        }
    }

    /// <summary>1.3.1: the raid's list already has this machine; it is not rolled again here.</summary>
    public static void MarkDecided(AkulaAtm atm) => Decided.Add(atm);

    /// <summary>1.3.1: a machine the raid's list started working (AtmShare).</summary>
    public static void CountStarted() => StartedWorking++;

    /// <summary>0..1 from the seed and the machine's spot (to the quarter metre, so float noise never splits players).</summary>
    private static double Roll(int seed, Vector3 center)
    {
        unchecked
        {
            var h = 2166136261u;
            void Mix(int v)
            {
                for (var i = 0; i < 4; i++)
                {
                    h = (h ^ (uint)((v >> (8 * i)) & 0xff)) * 16777619u;
                }
            }

            Mix(seed);
            Mix(Mathf.RoundToInt(center.x * 4f));
            Mix(Mathf.RoundToInt(center.y * 4f));
            Mix(Mathf.RoundToInt(center.z * 4f));
            h ^= h >> 15;
            h *= 0x2c1b3c6du;
            h ^= h >> 12;
            return h / 4294967296.0;
        }
    }
}
