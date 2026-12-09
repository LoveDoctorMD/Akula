using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Akula.Client.Atm;
using Comfort.Common;
using EFT;
using EFT.Communications;
using EFT.Interactive;
using EFT.UI;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Akula.Client.Diagnostics;

/// <summary>
/// Playtest diagnostics for the ATM swipe (1.0.3). Only active while the client's
/// "Debug logging" setting is on; every line is tagged [ATM-DIAG] in the BepInEx log.
/// <list type="bullet">
/// <item>Raid start: every object that looks like an ATM, whether the hook attached to it,
/// the keycard doors on the map and the beep sounds that are loaded.</item>
/// <item>Look-at key: every collider under the crosshair, nearest first.</item>
/// </list>
/// </summary>
public static class AtmDiagnostics
{
    private const string Tag = "[ATM-DIAG]";
    private const int MaxObjects = 1500;

    // Narrower than 1.0.3 (which hit its cap on Interchange): ATM roots only, not their parts.
    private static readonly Regex LooksLikeAtm = new Regex(
        @"^(atm|terminal_bank|bank_terminal|cash|bankomat|sber)|emissive|_atm|atm_",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex AtmPart = new Regex(
        @"_(COLLIDER|BALLISTIC|LOD\d|SHADOW)|^(Collider|Metal|Glass)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex InterestingClip = new Regex(
        @"beep|card|access|denied|granted|reader|atm|terminal|keypad|unlock",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static void Log(string message) => AkulaPlugin.Log.LogInfo($"{Tag} {message}");

    // -----------------------------------------------------------------------------------
    // Raid start dump
    // -----------------------------------------------------------------------------------

    public static IEnumerator DumpOnRaidStart(GameWorld world)
    {
        // 1.2.47 (lovedoctor, Test 7: hitches after spawn with debug logging on): this dump walks the
        // whole map and every loaded sound in one frame. It now has its own switch, off by default.
        if (!AkulaPlugin.DebugOn || !AkulaPlugin.AtmDumpOn)
        {
            yield break;
        }

        // Let AtmFinder.Scan (which spreads over a few frames) finish first.
        yield return new WaitForSeconds(5f);

        string location = "?";
        try
        {
            location = world?.LocationId ?? "?";
        }
        catch
        {
            // ignore
        }

        Log($"===== raid start: location '{location}', {SceneManager.sceneCount} scenes loaded, ATM hooks attached: {AtmFinder.Found} ({AtmFinder.FoundLit} lit) =====");
        try
        {
            DumpCandidates();
        }
        catch (Exception ex)
        {
            Log($"object scan failed: {ex}");
        }

        yield return null;
        try
        {
            DumpKeycardDoors();
            DumpClips();
        }
        catch (Exception ex)
        {
            Log($"door/sound scan failed: {ex}");
        }

        Log("===== end of raid start dump =====");
    }

    private static void DumpCandidates()
    {
        var count = 0;
        var roots = new List<GameObject>();
        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            if (!scene.isLoaded)
            {
                continue;
            }

            roots.Clear();
            scene.GetRootGameObjects(roots);
            foreach (var root in roots)
            {
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                {
                    if (!LooksLikeAtm.IsMatch(t.name) || AtmPart.IsMatch(t.name)
                        || t.name == "akula_atm_interaction" || t.name.StartsWith("Atmosphere", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (++count > MaxObjects)
                    {
                        Log($"... more than {MaxObjects} matches, stopping here");
                        return;
                    }

                    Log($"object #{count} scene '{scene.name}': {Describe(t)}");
                }
            }
        }

        Log($"{count} ATM-like objects found by name");
    }

    private static string Describe(Transform t)
    {
        var sb = new StringBuilder();
        sb.Append('"').Append(Path(t)).Append('"');
        sb.Append(" active=").Append(t.gameObject.activeInHierarchy);
        sb.Append(" layer=").Append(LayerMask.LayerToName(t.gameObject.layer));
        sb.Append(" lit=").Append(AtmFinder.IsLitAtmName(t.name));
        sb.Append(" broken=").Append(AtmFinder.IsBrokenAtmName(t.name));
        sb.Append(" hooked=").Append(t.GetComponentInChildren<AkulaAtm>(true) != null);
        sb.Append(" pos=").Append(t.position.ToString("F1"));

        var colliders = t.GetComponentsInChildren<Collider>(true);
        sb.Append(" colliders=").Append(colliders.Length);
        if (colliders.Length > 0)
        {
            sb.Append(" [")
              .Append(string.Join(", ", colliders.Take(4).Select(c =>
                  $"{c.GetType().Name}@{LayerMask.LayerToName(c.gameObject.layer)}{(c.enabled ? "" : "(off)")}{(c.isTrigger ? "(trigger)" : "")}")))
              .Append(colliders.Length > 4 ? ", ..." : "")
              .Append(']');
        }

        var renderers = t.GetComponentsInChildren<Renderer>(true);
        sb.Append(" renderers=").Append(renderers.Length);

        // Materials that glow: tells lit ATMs from dark ones on maps we have not seen yet.
        var glowing = renderers.SelectMany(r => r.sharedMaterials)
            .Where(m => m != null && (m.IsKeywordEnabled("_EMISSION")
                                      || m.name.IndexOf("emis", StringComparison.OrdinalIgnoreCase) >= 0
                                      || m.shader != null && m.shader.name.IndexOf("emis", StringComparison.OrdinalIgnoreCase) >= 0))
            .Select(m => $"{m.name}<{m.shader?.name}>")
            .Distinct().Take(3).ToList();
        if (glowing.Count > 0)
        {
            sb.Append(" glow=[").Append(string.Join(", ", glowing)).Append(']');
        }
        var interactive = t.GetComponentInParent<InteractableObject>();
        if (interactive != null)
        {
            sb.Append(" interactable=").Append(interactive.GetType().Name);
        }

        return sb.ToString();
    }

    private static void DumpKeycardDoors()
    {
        var doors = UnityEngine.Object.FindObjectsOfType<KeycardDoor>(true);
        Log($"{doors.Length} keycard doors on this map");
        foreach (var door in doors.Take(10))
        {
            Log($"  keycard door \"{Path(door.transform)}\": granted={ClipName(door, "GrantedBeep")} denied={ClipName(door, "DeniedBeep")} unlock={ClipName(door, "UnlockSound")}");
        }
    }

    private static string ClipName(KeycardDoor door, string field)
    {
        var clip = AccessTools.Field(typeof(KeycardDoor), field)?.GetValue(door) as AudioClip;
        return clip == null ? "none" : $"'{clip.name}' ({clip.length:F2}s)";
    }

    private static void DumpClips()
    {
        var all = Resources.FindObjectsOfTypeAll<AudioClip>();
        var interesting = all.Where(c => c != null && InterestingClip.IsMatch(c.name)).Select(c => c.name).Distinct().OrderBy(n => n).ToList();
        Log($"{all.Length} audio clips loaded, {interesting.Count} with card/beep-like names");
        foreach (var chunk in interesting.Select((n, i) => (n, i)).GroupBy(x => x.i / 8))
        {
            Log("  clips: " + string.Join(" | ", chunk.Select(x => x.n)));
        }
    }

    // -----------------------------------------------------------------------------------
    // Hotkeys
    // -----------------------------------------------------------------------------------

    /// <summary>Everything under the crosshair within 5 m, nearest first.</summary>
    public static void LookAt()
    {
        var player = Singleton<GameWorld>.Instance?.MainPlayer;
        if (player == null)
        {
            return;
        }

        var ray = player.InteractionRay;
        var hits = Physics.RaycastAll(ray, 5f, ~0, QueryTriggerInteraction.Collide).OrderBy(h => h.distance).ToList();
        Log($"----- look-at at {player.Position.ToString("F1")} on '{Singleton<GameWorld>.Instance.LocationId}': {hits.Count} hits; game's current interactable: {player.InteractableObject?.GetType().Name ?? "none"} -----");
        foreach (var hit in hits.Take(12))
        {
            var c = hit.collider;
            Log($"  {hit.distance:F2} m: {c.GetType().Name}@{LayerMask.LayerToName(c.gameObject.layer)}{(c.isTrigger ? "(trigger)" : "")} on {Describe(c.transform)}");
        }

        NotificationManager.DisplayMessageNotification($"Akula diagnostics: logged {hits.Count} objects under the crosshair",
            ENotificationDurationType.Default, ENotificationIconType.Default);
    }

    private static string Path(Transform t)
    {
        var parts = new List<string>();
        for (var cur = t; cur != null && parts.Count < 12; cur = cur.parent)
        {
            parts.Add(cur.name);
        }

        parts.Reverse();
        return string.Join("/", parts);
    }
}
