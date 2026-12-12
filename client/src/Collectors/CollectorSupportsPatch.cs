using System.Reflection;
using EFT;
using HarmonyLib;
using SPT.Reflection.Patching;

namespace Akula.Client.Collectors;

/// <summary>
/// 1.2.69 (lovedoctor): the game force-spawns a boss but spawns his supports normally, so when
/// their spawn point fails a check they wait in a retry queue (on Customs only Knight arrived).
/// The collector squad's supports (Big Pipe, Birdeye, the three raiders) are forced in with
/// their leader. Only the collector wave: Knight at impossible in a debt-collector raid.
/// Natural boss spawns are not touched.
/// </summary>
public sealed class CollectorSupportsPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(BotBossSpawn), nameof(BotBossSpawn.SpawnBossSupports));

    [PatchPrefix]
    public static void Prefix(BossLocationSpawn wave, ref bool forceSpawn)
    {
        if (forceSpawn || wave == null || !AkulaState.Current.Collectors)
        {
            return;
        }

        if (wave.BossType == WildSpawnType.bossKnight && wave.BossDif == BotDifficulty.impossible)
        {
            forceSpawn = true;
            AkulaPlugin.Debug("collector supports forced to spawn with Knight");
        }
    }
}
