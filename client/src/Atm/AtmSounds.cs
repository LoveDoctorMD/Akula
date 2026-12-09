using System;
using System.Linq;
using Comfort.Common;
using EFT.Interactive;
using EFT.UI;
using HarmonyLib;
using UnityEngine;

namespace Akula.Client.Atm;

/// <summary>
/// The Labs keycard reader's own sounds, borrowed from the keycard doors on the
/// map (Interchange: entity_cardlock_swipe / _granted / _denied). Played once,
/// at the ATM, through the game's 3D audio. Maps without the clips fall back to
/// the interface sounds.
/// </summary>
public static class AtmSounds
{
    private static AudioClip _swipe;
    private static AudioClip _granted;
    private static AudioClip _denied;
    private static bool _searched;

    /// <summary>The reader beeps' loudness (0..1); outside the game's mixer, so not on its sliders.</summary>
    private const float Volume = 0.7f;

    /// <summary>Forget the clips: each raid loads its own.</summary>
    public static void Reset()
    {
        _swipe = _granted = _denied = null;
        _searched = false;

        // 1.2.59 (lovedoctor, final test: silent ATMs on every map but Interchange, after the first
        // raid of a session): the shipped clips were built once per game session, and only the
        // first raid could play them; later raids got a dead clip (playing=False, virtual=True with
        // 8 of 196 voices busy). Build them fresh for each raid, like the map's own clips.
        foreach (var clip in EmbeddedCache.Values)
        {
            if (clip != null)
            {
                UnityEngine.Object.Destroy(clip);
            }
        }

        EmbeddedCache.Clear();
    }

    public static void Swipe(Vector3 at) => Play(at, Clip(ref _swipe), null);

    public static void Granted(Vector3 at) => Play(at, Clip(ref _granted), EUISoundType.TradeOperationComplete);

    public static void Denied(Vector3 at) => Play(at, Clip(ref _denied), EUISoundType.ErrorMessage);

    private static AudioClip Clip(ref AudioClip clip)
    {
        // A destroyed clip compares equal to null in Unity, so a new raid searches again.
        if (clip == null && !_searched)
        {
            Find();
        }

        return clip;
    }

    private static void Find()
    {
        _searched = true;
        try
        {
            var door = UnityEngine.Object.FindObjectsOfType<KeycardDoor>(true)
                .FirstOrDefault(d => Field(d, "GrantedBeep") != null && Field(d, "DeniedBeep") != null);
            if (door != null)
            {
                _granted = Field(door, "GrantedBeep");
                _denied = Field(door, "DeniedBeep");
            }

            var clips = Resources.FindObjectsOfTypeAll<AudioClip>();
            _swipe = clips.FirstOrDefault(c => c != null && c.name == "entity_cardlock_swipe");
            _granted ??= clips.FirstOrDefault(c => c != null && c.name == "entity_cardlock_granted");
            _denied ??= clips.FirstOrDefault(c => c != null && c.name == "entity_cardlock_denied");

            // Maps without keycard doors (Streets, Ground Zero) never load the reader's sounds:
            // use the copies shipped inside the plugin so every ATM sounds the same.
            _swipe ??= Embedded("entity_cardlock_swipe");
            _granted ??= Embedded("entity_cardlock_granted");
            _denied ??= Embedded("entity_cardlock_denied");

            AkulaPlugin.Debug($"ATM sounds: swipe={Describe(_swipe)} granted={Describe(_granted)} denied={Describe(_denied)}");
        }
        catch (Exception ex)
        {
            AkulaPlugin.Debug($"ATM sounds: lookup failed: {ex.Message}");
        }
    }

    private static readonly System.Collections.Generic.Dictionary<string, AudioClip> EmbeddedCache =
        new System.Collections.Generic.Dictionary<string, AudioClip>();

    private static string Describe(AudioClip clip) =>
        clip == null ? "none" : EmbeddedCache.ContainsValue(clip) ? $"{clip.name} (shipped)" : $"{clip.name} (map)";

    /// <summary>A reader sound shipped in the plugin (16-bit PCM WAV), built once and kept for the session.</summary>
    private static AudioClip Embedded(string name)
    {
        if (EmbeddedCache.TryGetValue(name, out var cached) && cached != null)
        {
            return cached;
        }

        try
        {
            using var stream = typeof(AtmSounds).Assembly.GetManifestResourceStream($"Akula.Client.{name}.wav");
            if (stream == null)
            {
                return null;
            }

            using var memory = new System.IO.MemoryStream();
            stream.CopyTo(memory);
            var clip = FromWav(name, memory.ToArray());
            if (clip != null)
            {
                UnityEngine.Object.DontDestroyOnLoad(clip);
                clip.hideFlags = HideFlags.DontUnloadUnusedAsset;
                EmbeddedCache[name] = clip;
            }

            return clip;
        }
        catch (Exception ex)
        {
            AkulaPlugin.Debug($"ATM sound '{name}': {ex.Message}");
            return null;
        }
    }

    /// <summary>Minimal RIFF/WAVE reader: 16-bit PCM, any channel count and rate.</summary>
    private static AudioClip FromWav(string name, byte[] wav)
    {
        if (wav.Length < 12 || System.Text.Encoding.ASCII.GetString(wav, 0, 4) != "RIFF" || System.Text.Encoding.ASCII.GetString(wav, 8, 4) != "WAVE")
        {
            return null;
        }

        int channels = 0, rate = 0, bits = 0, dataStart = -1, dataLength = 0;
        var pos = 12;
        while (pos + 8 <= wav.Length)
        {
            var id = System.Text.Encoding.ASCII.GetString(wav, pos, 4);
            var size = BitConverter.ToInt32(wav, pos + 4);
            var body = pos + 8;
            if (id == "fmt ")
            {
                channels = BitConverter.ToInt16(wav, body + 2);
                rate = BitConverter.ToInt32(wav, body + 4);
                bits = BitConverter.ToInt16(wav, body + 14);
            }
            else if (id == "data")
            {
                dataStart = body;
                dataLength = Math.Min(size, wav.Length - body);
                break;
            }

            pos = body + size + (size & 1);
        }

        if (dataStart < 0 || bits != 16 || channels < 1 || rate < 1)
        {
            return null;
        }

        var samples = new float[dataLength / 2];
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = BitConverter.ToInt16(wav, dataStart + i * 2) / 32768f;
        }

        var clip = AudioClip.Create(name, samples.Length / channels, channels, rate, false);
        clip.SetData(samples, 0);
        return clip;
    }

    private static AudioClip Field(KeycardDoor door, string name) =>
        AccessTools.Field(typeof(KeycardDoor), name)?.GetValue(door) as AudioClip;

    private static void Play(Vector3 at, AudioClip clip, EUISoundType? fallback)
    {
        try
        {
            // 1.2.30 (lovedoctor: silent at every ATM, Ground Zero and Shoreline): BetterAudio's
            // InteractiveObjects group feeds a mixer that SoundEngineBackport replaces, and the
            // clip went nowhere. A plain 3D source with no mixer group reaches the listener
            // whatever mixer is loaded.
            if (clip != null)
            {
                var go = new GameObject("AkulaAtmSound");
                go.transform.position = at;
                var source = go.AddComponent<AudioSource>();
                source.clip = clip;
                // 1.2.31 (lovedoctor: silent swipe on Streets): Streets plays so many sounds that a
                // default-priority source can be culled before it is heard. The reader beep is
                // top priority, and half 2D, since the player is always standing at the machine.
                source.priority = 0;
                source.spatialBlend = 0.5f;
                source.dopplerLevel = 0f;
                source.rolloffMode = AudioRolloffMode.Linear;
                source.minDistance = 1f;
                source.maxDistance = 15f;
                source.volume = Volume;
                source.Play();
                AkulaPlugin.Debug($"ATM sound '{clip.name}' at {at.ToString("F1")}, playing={source.isPlaying}, virtual={source.isVirtual}");
                if (source.isPlaying)
                {
                    UnityEngine.Object.Destroy(go, clip.length + 0.25f);
                    return;
                }

                // 1.2.47 (Test 7, Streets) and 1.2.50 (Test 8, Shoreline: still silent, and the
                // interface fallback was silent too): no voice was free at that instant. Voices free
                // up all the time, so keep asking for a moment before falling back, and log the
                // audio budget so the next silent map tells us what is using it.
                AkulaPlugin.Instance.StartCoroutine(Retry(go, source, clip, fallback));
                return;
            }
        }
        catch (Exception ex)
        {
            AkulaPlugin.Debug($"ATM sound '{clip?.name}' failed: {ex.Message}");
        }

        if (fallback.HasValue)
        {
            Singleton<GUISounds>.Instance?.PlayUISound(fallback.Value);
        }
    }

    /// <summary>Where the audio listeners are, against the machine's sound (1.2.55 diagnostics).</summary>
    private static string ListenerReport(GameObject go)
    {
        try
        {
            var at = go != null ? go.transform.position : Vector3.zero;
            var listeners = UnityEngine.Object.FindObjectsOfType<AudioListener>();
            var parts = listeners.Select(l => $"{l.name} enabled={l.enabled && l.gameObject.activeInHierarchy} at {l.transform.position.ToString("F0")} ({Vector3.Distance(l.transform.position, at):F0} m)");
            return $"listeners {listeners.Length}: {string.Join("; ", parts)}; paused={AudioListener.pause}, volume={AudioListener.volume:F2}";
        }
        catch (Exception ex)
        {
            return $"listeners: {ex.Message}";
        }
    }

    /// <summary>How long a reader sound may wait for a free voice before it is late enough to skip.</summary>
    private const float RetryFor = 0.6f;

    private static System.Collections.IEnumerator Retry(GameObject go, AudioSource source, AudioClip clip, EUISoundType? fallback)
    {
        var config = AudioSettings.GetConfiguration();
        var busy = UnityEngine.Object.FindObjectsOfType<AudioSource>().Count(s => s != null && s.isPlaying);
        AkulaPlugin.Debug($"ATM sound '{clip.name}': no free voice (real voices {config.numRealVoices}, virtual {config.numVirtualVoices}, sources playing {busy}); retrying. {ListenerReport(go)}");

        // 1.2.55 (lovedoctor, Test 9.5: on Ground Zero after a transit every reader sound came back
        // virtual with 8 of 196 voices busy, so the source was muted by distance, not starved): a
        // listener left where the last map's camera was hears nothing within 15 m of the machine.
        // Played flat (2D) the reader sound cannot be muted by distance.
        if (source != null)
        {
            source.spatialBlend = 0f;
        }

        var until = Time.realtimeSinceStartup + RetryFor;
        var tries = 0;
        while (Time.realtimeSinceStartup < until && go != null && source != null)
        {
            yield return null;
            tries++;
            source.Play();
            if (source.isPlaying && !source.isVirtual)
            {
                AkulaPlugin.Debug($"ATM sound '{clip.name}': played flat after {tries} frame(s)");
                UnityEngine.Object.Destroy(go, clip.length + 0.25f);
                yield break;
            }
        }

        if (go != null)
        {
            UnityEngine.Object.Destroy(go);
        }

        // The reader's own sound through the interface. The trader screen's purchase and error
        // sounds are not ATM sounds (lovedoctor: Ground Zero's machines sounded like Ragman), so they
        // stand in only when there is no clip at all.
        Singleton<GUISounds>.Instance?.PlaySound(clip, false, true, Volume);
        AkulaPlugin.Debug($"ATM sound '{clip.name}': still muted after {tries} frame(s), played through the interface");
    }
}
