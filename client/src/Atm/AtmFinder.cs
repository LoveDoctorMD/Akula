using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Akula.Client.Atm;

/// <summary>
/// Finds the ATMs that already stand in the map (the mod places nothing new
/// except an interaction box) and gives each one an interaction surface.
/// <list type="bullet">
/// <item>Lit: Interchange's "atm_emissive_menu+" and "terminal_emissive+" under
/// New_mechanics/Toggleable/Power_ON. They exist only while the mall power is
/// on and take cards without a repair.</item>
/// <item>Broken: every other ATM model (atm, atm_update, atm_big_Update,
/// terminal_bank, terminal_bank_Update, Terminal_bank_01/02) and the crashed
/// "..._emissive_bsod+" / "..._emissive_broken+" ones. A Toolset and a D Size
/// battery bring them back until the end of the raid.</item>
/// </list>
/// Names come from the 1.0.3/1.0.4 playtests (Interchange, Streets, Ground Zero).
/// </summary>
public static class AtmFinder
{
    private static readonly Regex LitAtmName = new Regex(
        @"^(atm|terminal)_emissive(?!_bsod|_broken)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex BrokenAtmName = new Regex(
        @"^(atm|atm_update|atm_big_update|terminal_bank|terminal_bank_update|terminal_bank_\d+|(atm|terminal)_emissive_(bsod|broken)\+?)( \(\d+\))?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Two hooks closer than this are the same machine (Streets keeps a lit copy in its light scenes).</summary>
    private const float TwinDistance = 0.6f;

    private static readonly List<AkulaAtm> Hooked = new List<AkulaAtm>();

    /// <summary>Every hooked machine this raid.</summary>
    public static IReadOnlyList<AkulaAtm> Machines => Hooked;

    public static int Found { get; private set; }

    public static int FoundLit { get; private set; }

    /// <summary>True when an object is a lit ATM that works without a repair.</summary>
    public static bool IsLitAtmName(string name) => LitAtmName.IsMatch(name);

    /// <summary>True when an object is an ATM that needs a repair.</summary>
    public static bool IsBrokenAtmName(string name) => BrokenAtmName.IsMatch(name);

    /// <summary>Walks the loaded scenes over several frames so raid start does not hitch.</summary>
    public static IEnumerator Scan()
    {
        if (!_listening)
        {
            _listening = true;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        Found = 0;
        FoundLit = 0;
        Hooked.Clear();
        _world = Comfort.Common.Singleton<EFT.GameWorld>.Instance;
        // 1.2.42 (lovedoctor's sixth playtest: a hitch at spawn): one scene per frame was still a whole
        // map's tree in one frame on Streets. The walk now stops for a frame every 3 ms of work.
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var frames = 1;
        var nodes = 0;
        var roots = new List<GameObject>();
        var stack = new Stack<Transform>();
        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            if (!scene.isLoaded)
            {
                continue;
            }

            scene.GetRootGameObjects(roots);
            foreach (var root in roots)
            {
                stack.Push(root.transform);
            }

            var slice = System.Diagnostics.Stopwatch.StartNew();
            while (stack.Count > 0)
            {
                var t = stack.Pop();
                if (t == null)
                {
                    continue; // unloaded while we waited a frame
                }

                nodes++;
                if (!Inspect(t))
                {
                    for (var c = 0; c < t.childCount; c++)
                    {
                        stack.Push(t.GetChild(c));
                    }
                }

                if ((nodes & 255) == 0 && slice.ElapsedMilliseconds >= 3)
                {
                    yield return null;
                    frames++;
                    slice.Restart();
                }
            }
        }

        AkulaPlugin.Debug($"ATMs found: {Found} ({FoundLit} lit, {Found - FoundLit} broken); {nodes} objects in {frames} frames, {clock.ElapsedMilliseconds} ms");
    }

    private static bool _listening;

    /// <summary>The raid world the last scan ran in.</summary>
    private static EFT.GameWorld _world;

    /// <summary>
    /// Maps stream parts of themselves in as the player moves (Streets' light scenes carry the
    /// glowing screens). A scene that arrives mid-raid is walked too, so its copies join their
    /// machine as twins and a glowing screen counts.
    /// </summary>
    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        try
        {
            // 1.3.1 (lovedoctor, Fika: after a transit to Streets no repair was shared): the next map
            // streams in before its raid starts, while the last raid's world is still up. Hooked then,
            // its machines were lit by the last raid's draw and skipped by the new raid's scan, which
            // left this raid with none. Only scenes of the world that was scanned are walked now.
            if (_world == null || !Comfort.Common.Singleton<EFT.GameWorld>.Instantiated
                || Comfort.Common.Singleton<EFT.GameWorld>.Instance != _world)
            {
                return;
            }

            // 1.2.47 (lovedoctor, Test 7: hitches on Streets): a streamed scene used to be walked
            // whole, in the frame it arrived. Its roots now join a queue walked 2 ms a frame.
            var roots = new List<GameObject>();
            scene.GetRootGameObjects(roots);
            foreach (var root in roots)
            {
                Streamed.Enqueue(root.transform);
            }

            if (!_walkingStreamed)
            {
                _walkingStreamed = true;
                AkulaPlugin.Instance.StartCoroutine(WalkStreamed());
            }
        }
        catch (System.Exception ex)
        {
            AkulaPlugin.Debug($"ATMs: streamed scene '{scene.name}': {ex.Message}");
        }
    }

    private static readonly Queue<Transform> Streamed = new Queue<Transform>();
    private static bool _walkingStreamed;

    private static IEnumerator WalkStreamed()
    {
        var before = Found;
        var stack = new Stack<Transform>();
        var slice = System.Diagnostics.Stopwatch.StartNew();
        var nodes = 0;
        try
        {
            while (Streamed.Count > 0 || stack.Count > 0)
            {
                if (stack.Count == 0)
                {
                    stack.Push(Streamed.Dequeue());
                }

                var t = stack.Pop();
                if (t == null)
                {
                    continue;
                }

                nodes++;
                if (!Inspect(t))
                {
                    for (var c = 0; c < t.childCount; c++)
                    {
                        stack.Push(t.GetChild(c));
                    }
                }

                if ((nodes & 127) == 0 && slice.ElapsedMilliseconds >= 2)
                {
                    yield return null;
                    slice.Restart();
                }
            }
        }
        finally
        {
            _walkingStreamed = false;
        }

        AkulaPlugin.Debug($"ATMs: streamed scenes walked, {nodes} objects, {Found - before} new machine(s)");
    }

    private static void Visit(Transform t)
    {
        if (Inspect(t))
        {
            return;
        }

        for (var i = 0; i < t.childCount; i++)
        {
            Visit(t.GetChild(i));
        }
    }

    /// <summary>Hooks the object if it is an ATM. True when it was one (its insides are not walked).</summary>
    private static bool Inspect(Transform t)
    {
        var name = t.name;
        // Every ATM name starts with "atm" or "terminal"; skip the regexes for everything else.
        if (name.Length < 3 || (char.ToLowerInvariant(name[0]) != 'a' && char.ToLowerInvariant(name[0]) != 't'))
        {
            return false;
        }

        var lit = LitAtmName.IsMatch(name);
        if (!lit && !BrokenAtmName.IsMatch(name))
        {
            return false;
        }

        if (t.GetComponentInChildren<AkulaAtm>(true) == null && Attach(t, lit))
        {
            Found++;
            if (lit)
            {
                FoundLit++;
            }
        }

        return true; // the whole machine is handled; do not look inside it
    }

    private static bool Attach(Transform machine, bool lit)
    {
        if (!TryGetLocalBounds(machine, out var bounds) || bounds.size.sqrMagnitude < 0.05f)
        {
            return false;
        }

        // The same machine twice (base scene and light scene): one hook, both get the screen.
        if (!lit)
        {
            var center = machine.TransformPoint(bounds.center);
            foreach (var other in Hooked)
            {
                if (other != null && !other.Lit && (other.Center - center).sqrMagnitude < TwinDistance * TwinDistance)
                {
                    other.Twins.Add(machine);
                    if (other.Repaired)
                    {
                        AtmScreen.HideTwin(machine); // streamed in after the screen went on
                    }

                    return false;
                }
            }
        }

        var go = new GameObject("akula_atm_interaction")
        {
            layer = LayerMask.NameToLayer("Interactive")
        };
        go.transform.SetParent(machine, false);
        go.transform.localPosition = Vector3.zero;
        go.transform.localRotation = Quaternion.identity;
        go.transform.localScale = Vector3.one;

        var box = go.AddComponent<BoxCollider>();
        box.center = bounds.center;
        // A hair larger than the machine so the look ray meets this surface first.
        box.size = bounds.size + Vector3.one * 0.04f;

        var atm = go.AddComponent<AkulaAtm>();
        atm.Machine = machine;
        atm.Lit = lit;
        atm.Center = machine.TransformPoint(bounds.center);
        Hooked.Add(atm);
        AtmPower.Consider(atm); // no-op until the raid's draw has arrived
        return true;
    }

    /// <summary>The machine's extent in its own space, from its colliders, falling back to renderers.</summary>
    private static bool TryGetLocalBounds(Transform machine, out Bounds bounds)
    {
        bounds = default;
        var any = false;

        foreach (var collider in machine.GetComponentsInChildren<Collider>(true))
        {
            if (collider is BoxCollider bc)
            {
                any |= Encapsulate(machine, bc.transform, new Bounds(bc.center, bc.size), ref bounds, any);
            }
            else if (collider is MeshCollider mc && mc.sharedMesh != null)
            {
                any |= Encapsulate(machine, mc.transform, mc.sharedMesh.bounds, ref bounds, any);
            }
        }

        if (any)
        {
            return true;
        }

        foreach (var renderer in machine.GetComponentsInChildren<Renderer>(true))
        {
            var world = renderer.bounds;
            var local = new Bounds(machine.InverseTransformPoint(world.center), Vector3.zero);
            foreach (var corner in Corners(world))
            {
                local.Encapsulate(machine.InverseTransformPoint(corner));
            }

            if (!any)
            {
                bounds = local;
                any = true;
            }
            else
            {
                bounds.Encapsulate(local);
            }
        }

        return any;
    }

    private static bool Encapsulate(Transform machine, Transform owner, Bounds ownerLocal, ref Bounds bounds, bool hasBounds)
    {
        var first = !hasBounds;
        foreach (var corner in Corners(ownerLocal))
        {
            var p = machine.InverseTransformPoint(owner.TransformPoint(corner));
            if (first)
            {
                bounds = new Bounds(p, Vector3.zero);
                first = false;
            }
            else
            {
                bounds.Encapsulate(p);
            }
        }

        return true;
    }

    private static IEnumerable<Vector3> Corners(Bounds b)
    {
        var min = b.min;
        var max = b.max;
        yield return new Vector3(min.x, min.y, min.z);
        yield return new Vector3(min.x, min.y, max.z);
        yield return new Vector3(min.x, max.y, min.z);
        yield return new Vector3(min.x, max.y, max.z);
        yield return new Vector3(max.x, min.y, min.z);
        yield return new Vector3(max.x, min.y, max.z);
        yield return new Vector3(max.x, max.y, min.z);
        yield return new Vector3(max.x, max.y, max.z);
    }
}
