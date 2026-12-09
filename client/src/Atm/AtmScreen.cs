using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace Akula.Client.Atm;

/// <summary>
/// Lights a repaired ATM's screen with the game's own TARBANK menu
/// (Interchange's "terminal_emissive_menu"). Placements are the ones the game
/// itself uses for lit screens, read from the scene files:
/// <list type="bullet">
/// <item>"atm" model (atm, atm_update): Streets' lit ATMs, terminal_screen under atm (1).</item>
/// <item>"terminal" model (terminal_bank, terminal_bank_Update): Interchange's terminal_emissive+.</item>
/// <item>"big" model (Terminal_bank_01, atm_big_Update: same mesh, Ground Zero and Streets):
/// the "JustPlane" screen on Ground Zero's lit Terminal_bank_01 (3) (Sandbox_Area_01_Light).</item>
/// </list>
/// Any other model falls back to the map's old screen quad, then to where the player was
/// looking when the repair finished (logged so it can be fixed in code later).
/// </summary>
public static class AtmScreen
{
    private enum Model
    {
        Unknown,
        Atm,
        Terminal,
        Big,
        Tarbank
    }

    private static readonly Vector3 AtmPos = new Vector3(0.0043f, 1.0792f, 0.3033f);
    private static readonly Quaternion AtmRot = new Quaternion(0f, -0.9917f, 0.1287f, 0f);
    private static readonly Vector3 AtmScale = new Vector3(0.2910f, 0.1934f, 0.3420f);

    private static readonly Vector3 TerminalPos = new Vector3(-0.0169f, 1.2036f, 0.0030f);
    private static readonly Quaternion TerminalRot = new Quaternion(0.1976f, 0.6789f, -0.1976f, 0.6789f);
    private static readonly Vector3 TerminalScale = new Vector3(0.3749f, 0.3218f, 0.3420f);

    // JustPlane: pos (0.0707, -0.3838, 1.0598), rot (0.5583, 0, 0, 0.8296), a 0.1 m Plane001
    // scaled (2.6856, 1.6826). Its face points along its +Z; a Quad faces along -Z, so the
    // rotation gets a half turn about Y, and the size is 0.1 x the plane's scale. Nudged
    // 2 mm out of the glass so it never flickers against the map's own glitch plane.
    private static readonly Vector3 BigPos = new Vector3(0.0707f, -0.3838f - 0.0019f, 1.0598f + 0.0008f);
    private static readonly Quaternion BigRot = new Quaternion(0f, 0.8296f, 0.5583f, 0f);
    private static readonly Vector3 BigScale = new Vector3(0.2686f, 0.1683f, 1f);

    private static Material _material;

    /// <summary>Lights the machine's screen. False when there was nowhere to put it.</summary>
    public static bool TurnOn(AkulaAtm atm, EFT.Player player)
    {
        try
        {
            var placed = Light(atm.Machine, atm, player);
            foreach (var twin in atm.Twins)
            {
                // A copy of the same machine: hide its dead or crashed screen too.
                HideOldScreens(twin);
            }

            if (!placed)
            {
                AkulaPlugin.Debug($"ATM screen: no placement for '{atm.Machine?.name}'");
            }

            return placed;
        }
        catch (Exception ex)
        {
            AkulaPlugin.Log.LogWarning($"ATM screen: {ex.Message}");
            return false;
        }
    }

    /// <summary>A copy of a lit machine that streamed in later: hide its dead screen.</summary>
    public static void HideTwin(Transform twin)
    {
        try
        {
            HideOldScreens(twin);
        }
        catch (Exception ex)
        {
            AkulaPlugin.Debug($"ATM twin screen: {ex.Message}");
        }
    }

    /// <summary>
    /// True when the screen can be lit without a player looking at the machine (a known
    /// model, or the map's own screen quad to copy). Machines that start the raid working
    /// are picked from these only, so none of them works without showing it.
    /// </summary>
    public static bool CanLightUnattended(Transform machine) =>
        machine != null && (ModelOf(machine) != Model.Unknown || OldQuad(machine) != null);

    private static Transform OldQuad(Transform machine) =>
        machine.GetComponentsInChildren<Renderer>(true)
            .Where(r => IsScreenName(r.gameObject.name))
            .Select(r => r.transform)
            .FirstOrDefault(t => t.GetComponent<MeshFilter>()?.sharedMesh?.name == "Quad");

    private static bool Light(Transform machine, AkulaAtm atm, EFT.Player player)
    {
        if (machine == null)
        {
            return false;
        }

        var oldScreen = HideOldScreens(machine);
        var model = ModelOf(machine);
        var quad = NewQuad(machine);

        // 1.2.31 (lovedoctor: Interchange's angled terminals showed our menu over their own screen):
        // the map's own screen, on this machine or drawn by a light scene right next to it, is
        // exactly where a screen belongs. Hide it and put ours in its place.
        var mapScreen = NearbyMapScreens(machine).FirstOrDefault(r => r.GetComponent<MeshFilter>()?.sharedMesh?.name == "Quad")?.transform
                        ?? (oldScreen != null && oldScreen.GetComponent<MeshFilter>()?.sharedMesh?.name == "Quad" ? oldScreen : null);
        foreach (var r in NearbyMapScreens(machine))
        {
            r.enabled = false;
        }

        var how = "";
        if (mapScreen != null)
        {
            quad.transform.SetParent(machine, true);
            // A Quad faces along -Z: 2 mm towards the viewer so the two never flicker.
            quad.transform.position = mapScreen.position - mapScreen.forward * 0.002f;
            quad.transform.rotation = mapScreen.rotation;
            SetLossyScale(quad.transform, mapScreen.lossyScale);
            how = $"on the map's own screen '{mapScreen.name}'";
        }
        else if (model != Model.Unknown)
        {
            switch (model)
            {
                case Model.Atm:
                    PlaceOnMesh(quad.transform, machine, AtmPos, AtmRot, AtmScale, TiltedMesh);
                    break;
                case Model.Terminal:
                    PlaceOnMesh(quad.transform, machine, TerminalPos, TerminalRot, TerminalScale, TiltedMesh);
                    break;
                case Model.Tarbank:
                    PlaceOnTarbank(quad.transform, machine);
                    break;
                default:
                    PlaceOnMesh(quad.transform, machine, BigPos, BigRot, BigScale, Quaternion.identity);
                    break;
            }

            how = $"from the {model} model";
        }

        if (how.Length > 0)
        {
            // A placement that lands outside the machine is wrong for this copy of the model:
            // with the player looking at the machine, put the screen where they look instead.
            if (!InsideMachine(machine, quad.transform.position) && TryPlaceFromLook(quad.transform, machine, atm, player))
            {
                how += ", outside the machine, moved to the look ray";
            }

            DumpPlacement(machine, quad.transform, how);
            return true;
        }

        if (TryPlaceFromLook(quad.transform, machine, atm, player))
        {
            var t = quad.transform;
            AkulaPlugin.Log.LogInfo($"[ATM-SCREEN] '{machine.name}' screen placed from the look ray: " +
                                    $"localPos={t.localPosition.ToString("F4")} localRot={t.localRotation.ToString("F4")} localScale={t.localScale.ToString("F4")}");
            return true;
        }

        UnityEngine.Object.Destroy(quad);
        return false;
    }

    private static Model ModelOf(Transform machine)
    {
        var names = Enumerable.Range(0, machine.childCount).Select(i => machine.GetChild(i).name).ToList();
        if (names.Any(n => n.StartsWith("Terminal_bank_01", StringComparison.OrdinalIgnoreCase)))
        {
            return Model.Big; // Terminal_bank_01 and atm_big_Update carry the same mesh
        }

        if (names.Any(n => n.StartsWith("Terminal_bank_0", StringComparison.OrdinalIgnoreCase)))
        {
            return Model.Tarbank; // Terminal_bank_02, Interchange's blue TARBANK: no lit version in the game
        }

        if (names.Any(n => n.StartsWith("atm_", StringComparison.OrdinalIgnoreCase)))
        {
            return Model.Atm;
        }

        if (names.Any(n => n.StartsWith("terminal", StringComparison.OrdinalIgnoreCase)
                           && !n.StartsWith("terminal_screen", StringComparison.OrdinalIgnoreCase)))
        {
            return Model.Terminal;
        }

        return Model.Unknown;
    }

    private static bool IsScreenName(string n) =>
        n.StartsWith("terminal_screen", StringComparison.OrdinalIgnoreCase)
        || n.StartsWith("TV_screen", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// True when the map itself shows a glowing screen on this machine right now (Streets keeps
    /// these in its light scenes, which stream in as you get close). Checked when the player
    /// looks at the machine, so what they see is what they get: a glowing screen takes cards.
    /// </summary>
    public static bool HasLiveScreen(Transform machine, out string seen)
    {
        seen = "";
        if (machine == null || !machine.gameObject.activeInHierarchy)
        {
            return false;
        }

        foreach (var r in machine.GetComponentsInChildren<Renderer>(false))
        {
            if (!IsScreenName(r.gameObject.name))
            {
                continue;
            }

            var material = r.sharedMaterial != null ? r.sharedMaterial.name : "none";
            seen += $"{r.gameObject.name}:{material}:{(r.enabled ? "on" : "off")} ";
            var m = material.ToLowerInvariant();
            if (r.enabled && m.Contains("emissive") && !m.Contains("broken") && !m.Contains("_off"))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Turns off the map's own crashed or glitching screen. Returns it, for its placement.</summary>
    private static Transform HideOldScreens(Transform machine)
    {
        Transform found = null;
        foreach (var r in machine.GetComponentsInChildren<Renderer>(true))
        {
            var n = r.gameObject.name;
            if (IsScreenName(n))
            {
                r.enabled = false;
                found ??= r.transform;
            }
            else if (n == "JustPlane")
            {
                r.enabled = false; // Ground Zero's glitching screen, where ours goes
            }
        }

        return found;
    }

    private static GameObject NewQuad(Transform machine)
    {
        var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        quad.name = "akula_atm_screen";
        UnityEngine.Object.DestroyImmediate(quad.GetComponent<Collider>());
        var renderer = quad.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = Material();
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        quad.layer = machine.gameObject.layer;
        return quad;
    }

    /// <summary>
    /// How the mesh sat inside the machine the placement was read from. Maps tilt the same
    /// model two ways: Streets' atm and Interchange's terminal turn the mesh children -90° on X
    /// under an upright root, while Ground Zero's terminal_bank_Update and atm_big_Update turn
    /// the root instead and leave the children straight (1.1.16 put those screens on the floor).
    /// </summary>
    private static readonly Quaternion TiltedMesh = new Quaternion(-0.7071068f, 0f, 0f, 0.7071068f);

    /// <summary>
    /// Places the screen relative to the machine's mesh rather than its root: the placement is
    /// taken back into the mesh's own frame (undoing the reference's mesh tilt) and then put
    /// through this machine's mesh child.
    /// </summary>
    private static void PlaceOnMesh(Transform screen, Transform machine, Vector3 pos, Quaternion rot, Vector3 scale, Quaternion referenceMesh)
    {
        var mesh = MeshChild(machine);
        var meshRot = mesh != null ? mesh.localRotation : referenceMesh;
        var meshPos = mesh != null ? mesh.localPosition : Vector3.zero;
        var undo = Quaternion.Inverse(referenceMesh);
        Place(screen, machine, meshPos + meshRot * (undo * pos), meshRot * undo * rot, scale);
        AkulaPlugin.Debug($"ATM screen on '{machine.name}' via mesh '{mesh?.name ?? "none"}' (rot {meshRot.ToString("F3")})");
    }

    /// <summary>The machine's visible mesh: its LOD0 child, else any child with a mesh that is not a screen.</summary>
    private static Transform MeshChild(Transform machine)
    {
        Transform any = null;
        for (var i = 0; i < machine.childCount; i++)
        {
            var c = machine.GetChild(i);
            if (c.GetComponent<MeshFilter>() == null || IsScreenName(c.name) || c.name == "JustPlane"
                || c.name.StartsWith("akula_", StringComparison.Ordinal))
            {
                continue;
            }

            if (c.name.IndexOf("LOD0", StringComparison.OrdinalIgnoreCase) >= 0 && c.name.IndexOf("SHADOW", StringComparison.OrdinalIgnoreCase) < 0)
            {
                return c;
            }

            any ??= c;
        }

        return any;
    }

    // ---------------------------------------------------------------------------------------
    // 1.2.33 (lovedoctor: on Interchange the screen went wherever the cursor was): the blue TARBANK
    // (Terminal_bank_02) has no lit version to copy. In its root's frame (read from the 1.2.31
    // look-ray logs) the front faces local -Y with its face at y = -0.465, local +Z is up and
    // local X runs across. The screen is a recess in that face: rays are cast at the machine's
    // own collision mesh, top to bottom and side to side, to find where the face steps back,
    // and the screen goes there. If the mesh shows no recess, a fixed spot is used.
    // ---------------------------------------------------------------------------------------

    private const float TarbankFront = -0.4647f;
    private static readonly Vector3 TarbankFallbackPos = new Vector3(0.02f, TarbankFront - 0.004f, 1.30f);
    private static readonly Vector2 TarbankFallbackSize = new Vector2(0.28f, 0.22f);

    /// <summary>Local y of the first point of the machine's own mesh hit from the front at (x, z), or null.</summary>
    private static float? TarbankDepth(Transform machine, float x, float z)
    {
        var origin = machine.TransformPoint(new Vector3(x, -1.2f, z));
        var direction = machine.TransformDirection(Vector3.up).normalized;
        var best = float.MaxValue;
        float? depth = null;
        foreach (var h in Physics.RaycastAll(origin, direction, 2.5f, ~0, QueryTriggerInteraction.Ignore))
        {
            if (h.collider is MeshCollider && h.collider.transform.IsChildOf(machine) && h.distance < best)
            {
                best = h.distance;
                depth = machine.InverseTransformPoint(h.point).y;
            }
        }

        return depth;
    }

    /// <summary>The longest run of samples that step back from the face by more than 1 cm.</summary>
    private static (int start, int end) LongestRecess(float?[] depths, float front)
    {
        int bestStart = -1, bestEnd = -1, start = -1;
        for (var i = 0; i <= depths.Length; i++)
        {
            var recessed = i < depths.Length && depths[i].HasValue && depths[i].Value > front + 0.01f;
            if (recessed && start < 0)
            {
                start = i;
            }
            else if (!recessed && start >= 0)
            {
                if (i - 1 - start > bestEnd - bestStart)
                {
                    bestStart = start;
                    bestEnd = i - 1;
                }

                start = -1;
            }
        }

        return (bestStart, bestEnd);
    }

    // 1.2.35 (lovedoctor: on Interchange the screen still did not line up with the machine's own):
    // read from the map's model (Terminal_bank_02_LOD0, 1.64 m tall, front face at y = -0.472).
    // Its screen sits in a hood 17 cm behind the front face, leaning back 15.35°: the glass
    // (Terminal_bank_02_BALLISTIC_glass) runs from (y -0.3247, z 0.9841) to (y -0.2735, z 1.1708)
    // and 0.293 m across. The collision meshes the probe below casts at have no hood, so the
    // probe never found it and every machine got the flat fixed spot 20 cm too high.
    private static readonly Vector3 TarbankGlassPos = new Vector3(0.0043f, -0.2991f - 0.003f, 1.0775f);
    private static readonly Vector2 TarbankGlassSize = new Vector2(0.293f, 0.1936f);
    private const float TarbankGlassTilt = 15.35f;

    private static void PlaceOnTarbank(Transform screen, Transform machine)
    {
        const float step = 0.01f;
        var pos = TarbankFallbackPos;
        var size = TarbankFallbackSize;
        var tilt = 0f;
        var how = "fixed spot";
        try
        {
            // The face itself, measured low on the machine where the look rays hit it.
            var face = Enumerable.Range(0, 31).Select(i => TarbankDepth(machine, 0.02f, 0.85f + i * step))
                .Where(d => d.HasValue).Select(d => d.Value).OrderBy(d => d).ToList();
            var front = face.Count > 5 ? face[face.Count / 2] : TarbankFront;

            // The tall TARBANK (front face about 0.46 m out): the screen is in its hood, known from the model.
            if (front < -0.40f)
            {
                pos = TarbankGlassPos;
                size = TarbankGlassSize;
                tilt = TarbankGlassTilt;
                AkulaPlugin.Log.LogInfo($"[ATM-SCREEN] Tarbank '{machine.name}' at {machine.position.ToString("F1")}: model glass, face y {front:F3}, " +
                                        $"screen local {pos.ToString("F3")} size {size.ToString("F3")} tilt {tilt:F1}");
                Orient(screen, machine, pos, size, tilt);
                return;
            }

            // Top to bottom down the middle, then across at the recess's middle height.
            var zs = Enumerable.Range(0, 101).Select(i => 0.9f + i * step).ToArray();
            var column = zs.Select(z => TarbankDepth(machine, 0.02f, z)).ToArray();
            var (z0, z1) = LongestRecess(column, front);
            if (z0 >= 0 && zs[z1] - zs[z0] >= 0.12f && zs[z1] - zs[z0] <= 0.5f)
            {
                var zMid = (zs[z0] + zs[z1]) / 2f;
                var xs = Enumerable.Range(0, 71).Select(i => -0.35f + i * step).ToArray();
                var row = xs.Select(x => TarbankDepth(machine, x, zMid)).ToArray();
                var (x0, x1) = LongestRecess(row, front);
                if (x0 >= 0 && xs[x1] - xs[x0] >= 0.12f && xs[x1] - xs[x0] <= 0.6f)
                {
                    // A straight line through the recess's depths: the glass may lean back.
                    var pts = Enumerable.Range(z0, z1 - z0 + 1).Select(i => (z: zs[i], y: column[i].Value)).ToList();
                    var mz = pts.Average(p => p.z);
                    var my = pts.Average(p => p.y);
                    var sxx = pts.Sum(p => (p.z - mz) * (p.z - mz));
                    var slope = sxx > 1e-6f ? pts.Sum(p => (p.z - mz) * (p.y - my)) / sxx : 0f;
                    tilt = Mathf.Atan(slope) * Mathf.Rad2Deg;
                    pos = new Vector3((xs[x0] + xs[x1]) / 2f, my + slope * (zMid - mz) - 0.003f, zMid);
                    size = new Vector2((xs[x1] - xs[x0]) * 0.94f, (zs[z1] - zs[z0]) / Mathf.Cos(Mathf.Atan(slope)) * 0.94f);
                    how = "mesh probe";
                }
            }

            AkulaPlugin.Log.LogInfo($"[ATM-SCREEN] Tarbank '{machine.name}' at {machine.position.ToString("F1")}: {how}, face y {front:F3}, " +
                                    $"screen local {pos.ToString("F3")} size {size.ToString("F3")} tilt {tilt:F1}");
        }
        catch (Exception ex)
        {
            AkulaPlugin.Log.LogWarning($"ATM screen: Tarbank probe failed ({ex.Message}), using the fixed spot");
        }

        Orient(screen, machine, pos, size, tilt);
    }

    private static void Orient(Transform screen, Transform machine, Vector3 pos, Vector2 size, float tilt)
    {
        // A Quad faces along -Z: forward = into the machine (local +Y), up = local +Z, leaning back by the tilt.
        var rot = Quaternion.AngleAxis(-tilt, Vector3.right) * Quaternion.LookRotation(Vector3.up, Vector3.forward);
        screen.SetParent(machine, false);
        screen.localPosition = pos;
        screen.localRotation = rot;
        SetLossyScale(screen, new Vector3(size.x, size.y, 1f));
    }

    private static void Place(Transform screen, Transform machine, Vector3 pos, Quaternion rot, Vector3 scale)
    {
        screen.SetParent(machine, false);
        screen.localPosition = pos;
        screen.localRotation = rot;
        screen.localScale = scale;
    }

    // ---------------------------------------------------------------------------------------
    // 1.2.31: the map's own screens near a machine, the machine's extent, and a placement dump.
    // ---------------------------------------------------------------------------------------

    private static System.Collections.Generic.List<Renderer> _mapScreens;
    private static float _mapScreensAt = -1000f;

    private static bool IsMapScreen(Renderer r)
    {
        if (r == null || r.gameObject.name.StartsWith("akula_", StringComparison.Ordinal))
        {
            return false;
        }

        // Screens are mesh quads: skip particles, skinned meshes and the rest before reading names.
        if (!(r is MeshRenderer))
        {
            return false;
        }

        if (IsScreenName(r.gameObject.name))
        {
            return true;
        }

        var shared = r.sharedMaterial;
        var material = shared != null ? shared.name : "";
        return material.IndexOf("terminal_emissive", StringComparison.OrdinalIgnoreCase) >= 0
               || material.IndexOf("bsod", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    /// <summary>Visible screens of the map within a metre of the machine (light scenes keep theirs apart).</summary>
    private static System.Collections.Generic.List<Renderer> NearbyMapScreens(Transform machine)
    {
        // 1.2.42 (lovedoctor's sixth playtest: Streets froze about 2 s as an ATM came on): this walks
        // every renderer on the map, over 100,000 on Streets. It ran again whenever the list was
        // 30 s old, so most repairs paid for it. Now once per raid, and again only after ten
        // minutes, for parts of the map that streamed in since.
        // 1.2.47 (lovedoctor, Test 7: Streets froze about a second at the first repair; the log shows
        // the scan took 724 ms): PrimeMapScreens builds the list in the background after spawn and
        // refreshes it every ten minutes. Only a repair in the first seconds still scans here.
        if (_mapScreens == null)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            _mapScreens = UnityEngine.Object.FindObjectsOfType<Renderer>().Where(IsMapScreen).ToList();
            _mapScreensAt = Time.time;
            AkulaPlugin.Debug($"ATM screen: map screens scanned, {_mapScreens.Count} found in {clock.ElapsedMilliseconds} ms");
        }

        var bounds = MachineBounds(machine);
        if (!bounds.HasValue)
        {
            return new System.Collections.Generic.List<Renderer>();
        }

        var box = bounds.Value;
        box.Expand(0.15f);
        return _mapScreens
            .Where(r => r != null && r.enabled && r.gameObject.activeInHierarchy && box.Contains(r.bounds.center))
            .OrderBy(r => (r.bounds.center - box.center).sqrMagnitude)
            .ToList();
    }

    private static Bounds? MachineBounds(Transform machine)
    {
        Bounds? bounds = null;
        foreach (var r in machine.GetComponentsInChildren<Renderer>(false))
        {
            if (r.gameObject.name.StartsWith("akula_", StringComparison.Ordinal) || !(r is MeshRenderer || r is SkinnedMeshRenderer))
            {
                continue;
            }

            if (bounds.HasValue)
            {
                var b = bounds.Value;
                b.Encapsulate(r.bounds);
                bounds = b;
            }
            else
            {
                bounds = r.bounds;
            }
        }

        return bounds;
    }

    private static bool InsideMachine(Transform machine, Vector3 point)
    {
        var bounds = MachineBounds(machine);
        if (!bounds.HasValue)
        {
            return true;
        }

        var box = bounds.Value;
        box.Expand(0.1f);
        return box.Contains(point);
    }

    private static void SetLossyScale(Transform t, Vector3 lossy)
    {
        var parent = t.parent != null ? t.parent.lossyScale : Vector3.one;
        t.localScale = new Vector3(
            parent.x != 0 ? lossy.x / parent.x : lossy.x,
            parent.y != 0 ? lossy.y / parent.y : lossy.y,
            parent.z != 0 ? lossy.z / parent.z : lossy.z);
    }

    /// <summary>Debug log: where the screen went and the machine's make-up, to fix a model in code.</summary>
    private static void DumpPlacement(Transform machine, Transform screen, string how)
    {
        if (!AkulaPlugin.DebugOn)
        {
            return;
        }

        var bounds = MachineBounds(machine);
        var lines = new System.Text.StringBuilder();
        lines.Append($"[ATM-SCREEN] '{machine.name}' {how}: screen world {screen.position.ToString("F3")} rot {screen.rotation.eulerAngles.ToString("F0")}, " +
                     $"machine {machine.position.ToString("F3")} rot {machine.rotation.eulerAngles.ToString("F0")} scale {machine.lossyScale.ToString("F2")}, " +
                     $"bounds {(bounds.HasValue ? bounds.Value.center.ToString("F2") + " size " + bounds.Value.size.ToString("F2") : "none")}");
        foreach (var t in machine.GetComponentsInChildren<Transform>(true))
        {
            if (t == machine || t == screen)
            {
                continue;
            }

            var mesh = t.GetComponent<MeshFilter>()?.sharedMesh?.name ?? "-";
            var material = t.GetComponent<Renderer>()?.sharedMaterial?.name ?? "-";
            lines.Append($"\n    {t.name}: local {t.localPosition.ToString("F3")} rot {t.localRotation.ToString("F3")} scale {t.localScale.ToString("F2")} mesh {mesh} mat {material}");
        }

        AkulaPlugin.Log.LogInfo(lines.ToString());
    }

    private static bool TryPlaceFromLook(Transform screen, Transform machine, AkulaAtm atm, EFT.Player player)
    {
        if (player == null)
        {
            return false;
        }

        var ray = player.InteractionRay;
        var hit = Physics.RaycastAll(ray, 4f, ~0, QueryTriggerInteraction.Ignore)
            .Where(h => h.collider != null && h.collider.transform.IsChildOf(machine) && h.collider.gameObject != atm.gameObject)
            .OrderBy(h => h.distance)
            .FirstOrDefault();
        if (hit.collider == null)
        {
            return false;
        }

        // A Quad shows its face along -Z, so it looks back along the surface normal.
        screen.position = hit.point + hit.normal * 0.006f;
        screen.rotation = Quaternion.LookRotation(-hit.normal, Vector3.up);
        screen.localScale = new Vector3(0.30f, 0.22f, 1f);
        screen.SetParent(machine, true);
        return true;
    }

    // ---------------------------------------------------------------------------------------
    // Material: the map's own TARBANK screen if it is loaded (Interchange), otherwise a copy of
    // the crashed-screen material (Streets) or the game's emissive shader with the menu texture.
    // ---------------------------------------------------------------------------------------

    private static Material Material()
    {
        if (_material != null)
        {
            return _material;
        }

        var loaded = Resources.FindObjectsOfTypeAll<Material>();
        var menu = loaded.FirstOrDefault(m => m != null && m.name == "terminal_emissive_menu");
        if (menu != null)
        {
            _material = menu;
            AkulaPlugin.Debug("ATM screen: using the map's terminal_emissive_menu");
            return _material;
        }

        var texture = MenuTexture();
        var template = loaded.FirstOrDefault(m => m != null && m.name == "terminal_emissive_bsod");
        if (template != null)
        {
            _material = new Material(template) { name = "akula_atm_menu" };
            SetTexture(_material, texture);
            AkulaPlugin.Debug("ATM screen: menu texture on a copy of terminal_emissive_bsod");
            return _material;
        }

        var shader = Shader.Find("p0/Reflective/Bumped Emissive Specular SMap")
                     ?? loaded.Select(m => m?.shader).FirstOrDefault(s => s != null && s.name == "p0/Reflective/Bumped Emissive Specular SMap")
                     ?? Shader.Find("Unlit/Texture")
                     ?? Shader.Find("Sprites/Default");
        _material = new Material(shader) { name = "akula_atm_menu" };
        _material.SetColor("_Color", Color.white);
        _material.SetColor("_EmissiveColor", Color.white);
        _material.SetFloat("_EmissionPower", 0.31f);
        _material.SetFloat("_EmissionVisibility", 1f);
        SetTexture(_material, texture);
        AkulaPlugin.Debug($"ATM screen: built material on shader '{shader?.name}'");
        return _material;
    }

    private static void SetTexture(Material material, Texture2D texture)
    {
        if (texture == null)
        {
            return;
        }

        material.SetTexture("_EmissionMap", texture);
        material.SetTexture("_MainTex", texture);
        material.EnableKeyword("_EMISSION");
    }

    private static Texture2D MenuTexture()
    {
        try
        {
            using var stream = typeof(AtmScreen).Assembly.GetManifestResourceStream("Akula.Client.tarbank_terminal.png");
            if (stream == null)
            {
                return null;
            }

            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true) { name = "akula_tarbank_terminal" };
            texture.LoadImage(memory.ToArray());
            return texture;
        }
        catch (Exception ex)
        {
            AkulaPlugin.Debug($"ATM screen texture: {ex.Message}");
            return null;
        }
    }

    /// <summary>Raid over: the scene and its materials are gone; build again next raid.</summary>
    public static void Reset()
    {
        _material = null;
        _mapScreens = null;
        _primeGeneration++;
    }

    private static int _primeGeneration;

    /// <summary>
    /// 1.2.47: finds the map's own screens a little at a time (2 ms a frame), 15 s after spawn
    /// and every ten minutes after, so a repair never has to walk every renderer on the map.
    /// </summary>
    public static System.Collections.IEnumerator PrimeMapScreens()
    {
        var generation = _primeGeneration;
        yield return new WaitForSeconds(15f);
        while (generation == _primeGeneration && Comfort.Common.Singleton<EFT.GameWorld>.Instantiated)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var all = UnityEngine.Object.FindObjectsOfType<MeshRenderer>();
            var grab = clock.ElapsedMilliseconds;
            yield return null;
            var found = new System.Collections.Generic.List<Renderer>();
            var slice = System.Diagnostics.Stopwatch.StartNew();
            var frames = 1;
            for (var i = 0; i < all.Length; i++)
            {
                if (generation != _primeGeneration)
                {
                    yield break;
                }

                if (all[i] != null && IsMapScreen(all[i]))
                {
                    found.Add(all[i]);
                }

                if ((i & 127) == 0 && slice.ElapsedMilliseconds >= 2)
                {
                    yield return null;
                    frames++;
                    slice.Restart();
                }
            }

            _mapScreens = found;
            _mapScreensAt = Time.time;
            AkulaPlugin.Debug($"ATM screen: map screens primed, {found.Count} of {all.Length} renderers in {frames} frames ({grab} ms to list them, {clock.ElapsedMilliseconds} ms in all)");

            // 1.2.52 (Test 8.5: the game crashed unloading Interchange for a transit): the list of
            // every renderer on the map (182,121 there) lived on in this coroutine through the ten
            // minute wait, and so through the map's unload. Let it go now.
            all = null;
            found = null;
            yield return new WaitForSeconds(600f);
        }
    }
}
