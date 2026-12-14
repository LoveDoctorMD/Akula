using System;
using System.IO;
using Akula.Shared;

namespace Akula.Client.Ui;

/// <summary>
/// 1.3.1 (lovedoctor): the game keeps every trader portrait it downloads in its cache folder
/// (Application.temporaryCachePath + /files/trader/avatar/, on SPT: SPT_Runtime/user/sptappdata) and
/// never asks the server again. So a new Akula portrait stayed hidden until the player cleaned temp files.
/// At plugin start, before any portrait loads, this removes the cached Akula portrait once whenever the
/// mod's portrait changes (AkulaIds.PortraitHash). A small stamp in BepInEx/config remembers the last one,
/// so on ordinary starts nothing is touched. Other traders' portraits are never touched.
/// </summary>
internal static class PortraitCache
{
    internal enum Outcome
    {
        UpToDate,
        Cleared,
        NothingCached,
        Failed,
    }

    internal const string StampName = "com.lovedoctor.akula.portrait.txt";

    /// <summary>No Unity or BepInEx types in here, so the sandbox test can call it outside the game.</summary>
    internal static Outcome Refresh(string cacheRoot, string configDir, out string detail)
    {
        detail = null;
        try
        {
            if (string.IsNullOrEmpty(AkulaIds.PortraitHash) || string.IsNullOrEmpty(cacheRoot) || string.IsNullOrEmpty(configDir))
            {
                return Outcome.UpToDate;
            }

            var stamp = Path.Combine(configDir, StampName);
            if (File.Exists(stamp) && File.ReadAllText(stamp).Trim() == AkulaIds.PortraitHash)
            {
                return Outcome.UpToDate;
            }

            var outcome = Outcome.NothingCached;
            var avatarDir = Path.Combine(Path.Combine(Path.Combine(cacheRoot, "files"), "trader"), "avatar");
            foreach (var ext in new[] { ".png", ".jpg" })
            {
                var cached = Path.Combine(avatarDir, AkulaIds.Trader + ext);
                if (File.Exists(cached))
                {
                    File.Delete(cached);
                    detail = cached;
                    outcome = Outcome.Cleared;
                }
            }

            Directory.CreateDirectory(configDir);
            File.WriteAllText(stamp, AkulaIds.PortraitHash);
            return outcome;
        }
        catch (Exception ex)
        {
            detail = ex.Message;
            return Outcome.Failed;
        }
    }
}
