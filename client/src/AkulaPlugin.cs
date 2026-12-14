using System;
using System.Collections.Concurrent;
using Akula.Client.Atm;
using Akula.Client.Quests;
using Akula.Client.Ui;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using BepInEx.Logging;
using UnityEngine;

namespace Akula.Client;

[BepInPlugin("com.lovedoctor.akula", "lovedoctor-Akula", "1.3.1")]
[BepInDependency("com.SPT.core", "4.1.0")]
[BepInDependency("me.skwizzy.lootingbots", BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency("xyz.drakia.bigbrain", BepInDependency.DependencyFlags.SoftDependency)]
public sealed class AkulaPlugin : BaseUnityPlugin
{
    private static readonly ConcurrentQueue<Action> MainThread = new ConcurrentQueue<Action>();
    private static ConfigEntry<bool> _debug;
    private static ConfigEntry<KeyboardShortcut> _lookAtKey;

    public static ManualLogSource Log { get; private set; }

    public static bool DebugOn => _debug != null && _debug.Value;

    private static ConfigEntry<bool> _atmDump;

    /// <summary>1.2.47: the heavy raid-start ATM dump, separate from ordinary debug logging.</summary>
    public static bool AtmDumpOn => _atmDump != null && _atmDump.Value;

    public static AkulaPlugin Instance { get; private set; }

    /// <summary>Diagnostics only when the player turns them on in the config. Silent otherwise.</summary>
    public static void Debug(string message)
    {
        if (_debug != null && _debug.Value)
        {
            Log?.LogInfo(message);
        }
    }

    /// <summary>Run on Unity's thread: the ledger answers on a worker thread, the UI must not.</summary>
    public static void OnMainThread(Action action) => MainThread.Enqueue(action);

    private void Awake()
    {
        Instance = this;
        Log = Logger;
        _debug = Config.Bind("Advanced", "Debug logging", false,
            new ConfigDescription("Write Akula diagnostics to the BepInEx log.", null, new ConfigurationManagerAttributes { IsAdvanced = true }));
        _atmDump = Config.Bind("Advanced", "ATM raid-start dump", false,
            new ConfigDescription("With Debug logging on: at raid start, writes every ATM-like object and card-like sound on the map " +
                                  "to the BepInEx log. Heavy: it walks the whole map in one go and causes a hitch. Only for finding " +
                                  "ATMs on a new map.", null, new ConfigurationManagerAttributes { IsAdvanced = true }));
        _lookAtKey = Config.Bind("Advanced", "Diagnostics: log what I am looking at", new KeyboardShortcut(KeyCode.K, KeyCode.LeftControl, KeyCode.LeftAlt),
            new ConfigDescription("In raid, with Debug logging on: writes every object under the crosshair to the BepInEx log.", null, new ConfigurationManagerAttributes { IsAdvanced = true }));

        // 1.3.1 (lovedoctor): drop the game's cached Akula portrait once after the portrait changes.
        var portrait = PortraitCache.Refresh(Application.temporaryCachePath, BepInEx.Paths.ConfigPath, out var portraitDetail);
        if (portrait == PortraitCache.Outcome.Cleared)
        {
            Log.LogInfo($"New Akula portrait: removed the cached old one ({portraitDetail}); the game downloads the new one.");
        }
        else if (portrait == PortraitCache.Outcome.Failed)
        {
            Log.LogWarning($"Could not refresh the cached Akula portrait: {portraitDetail}");
        }

        // 1.2.68 (lovedoctor, release): the playtesting cheats (Invulnerable, Fast movement,
        // All bosses spawn) are removed from the public build.
        Enable(new AtmActionsPatch());
        Enable(new ConditionTypePatch());
        Enable(new ConditionCheckerPatch());
        Enable(new ConditionConnectorPatch());
        Enable(new Quests.ProofResetPatch());
        Enable(new CardMenuPatch());
        Enable(new ServicesAvailablePatch());
        Enable(new ServicesShowPatch());
        Enable(new ServicesClosePatch());
        Enable(new CardAttributesPatch());
        Enable(new CardCellPatch());
        Enable(new TradingCardCellPatch());
        Enable(new BotCardFirPatch());
        if (FikaHumanSpawnPatch.Available)
        {
            Enable(new FikaHumanSpawnPatch());
        }
        Enable(new Collectors.CollectorSupportsPatch());
        Enable(new RaidStartedPatch());
        Enable(new MenuShownPatch());
        Enable(new BoardNamePatch());
        Enable(new ObjectiveCounterPatch());
        Enable(new ObjectiveIconPatch());
        Enable(new RaidResultPatch());
        Enable(new BarterRequirementShowPatch());
        Enable(new BarterRequirementUpdatePatch());
        Enable(new BarterPreparePatch());
        Enable(new TraderGridBuildPatch());
        Enable(new TraderSortPatch());
        Enable(new TraderGridFilterPatch());
        Enable(new TransitBoxKeepPatch());
        Enable(new TransitBoxNoWipePatch());
        Enable(new TransitEnterLogPatch());
        Enable(new TransitExitLogPatch());
        if (TransitSentItemsLogPatch.Available)
        {
            Enable(new TransitSentItemsLogPatch());
        }

        AkulaState.Changed += () => OnMainThread(AkulaObjectiveChecker.RetestAll);

        if (Chainloader.PluginInfos.ContainsKey(Compat.LootingBotsCompat.Guid))
        {
            Compat.LootingBotsCompat.Enable();
        }

        if (Chainloader.PluginInfos.ContainsKey("xyz.drakia.bigbrain"))
        {
            try
            {
                Collectors.CollectorBrains.Register();
            }
            catch (Exception ex)
            {
                Log.LogWarning($"Collectors will use the default raider brain: {ex.Message}");
            }
        }
    }

    private static void Enable(SPT.Reflection.Patching.ModulePatch patch)
    {
        try
        {
            patch.Enable();
        }
        catch (Exception ex)
        {
            Log.LogError($"{patch.GetType().Name} could not be applied: {ex.Message}");
        }
    }

    private void Update()
    {
        if (!AkulaState.InRaid)
        {
            try
            {
                CardBalances.Tick();
            }
            catch (Exception ex)
            {
                Debug($"card bind watch: {ex.Message}");
            }
        }
        else
        {
            try
            {
                TransitBoxEnsure.Tick();
            }
            catch (Exception ex)
            {
                Debug($"transit box ensure: {ex.Message}");
            }

            try
            {
                AtmShare.Tick(); // 1.3.1: a Fika raid's ATMs in step with the other players
            }
            catch (Exception ex)
            {
                Debug($"ATM share: {ex.Message}");
            }
        }

        if (DebugOn && AkulaState.InRaid)
        {
            try
            {
                TransitBoxWatch.Tick();
            }
            catch (Exception ex)
            {
                Debug($"transit box watch: {ex.Message}");
            }

            try
            {
                if (_lookAtKey.Value.IsDown())
                {
                    Diagnostics.AtmDiagnostics.LookAt();
                }
            }
            catch (Exception ex)
            {
                Log.LogWarning($"[ATM-DIAG] hotkey failed: {ex.Message}");
            }
        }

        while (MainThread.TryDequeue(out var action))
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                Debug($"main thread action: {ex.Message}");
            }
        }
    }
}

/// <summary>Picked up by the Configuration Manager plugin by shape, so no reference is needed.</summary>
internal sealed class ConfigurationManagerAttributes
{
    public bool? IsAdvanced;
}
