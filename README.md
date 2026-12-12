# Akula

A banker trader for SPT 4.1. Akula runs AKULA FINANCIAL, the last bank in Tarkov that still answers the phone. Carry his personal account card into raids, swipe the bank cards you loot at the map's ATMs, launder the dirty balance at his counter, borrow against your standing, and find out what happens when you don't pay him back.

- **Author:** lovedoctor
- **Contributors:** Harry (My Husband)
- **Requires:** SPT 4.1.x (built and tested on SPT 4.1.6)
- **License:** MIT (see `LICENSE`)
- **Mod page:** <https://sp-mod.com/mod/3578/akula>

## What it does

- **Open an account.** Akula's first task asks for a Minnow card you loot. He mails you your first personal account card.
- **Loot cards.** Bank cards turn up on scavs, PMCs, raiders, boss guards and bosses, and in jackets, bodies, caches, safes, drawers and cash registers. Each carries a balance, and they are found in raid from the moment they spawn.
- **Swipe at ATMs** on Interchange, Streets, Ground Zero and Shoreline, and repair the broken ones with a Toolset and a D Size battery.
- **Extract with your account card.** The balance is only safe once your card comes home, by extracting or through transit/BTR. Die with it and the money is gone.
- **Launder, borrow and repay** on the Services screen in Akula's trader menu. Bigger cards (Minnow, Hammerhead, Tiger, Great White, Megalodon) hold more, cost less to launder and borrow cheaper.
- **Pay on time.** A loan is due after 2 raids. Overdue, the rate doubles and your standing drops. From the fifth overdue raid, his debt collectors come for you in every PMC raid: the Goons (Knight, Big Pipe and Birdeye) with 3 hardened raiders, one squad that takes the place of the map's own Goons. With BigBrain they move as a unit and hunt you down. They carry no Akula cards, and the game's own Goons tasks still count their kills.
- **51 main tasks** in four bands, each with artwork in the task list, plus a daily and a weekly once you hold a Hammerhead card, and Proof of Loyalty when you lose a high-tier card.
- **Named boss cards** with custom art, a pity counter, and tribute seals for Akula's best barters. Zryachiy's card is never asked for.

## Requirements

Get these from the SPT Forge (<https://sp-mod.com/>). Use the SPT 4.1 builds, not 4.0.x.

| Mod | Needed? | Tested on | Why |
|---|---|---|---|
| WTT-ServerCommonLib and WTT-ClientCommonLib | Required | 3.0.7 | Registers Akula's trader, items, tasks and text, and loads the card models |
| WTT-ContentBackport | Required | 2.0.7 | Two of Akula's task and weekly rewards are items it adds |
| SCOURGE | Required | 1.0.4 | Scourge and his guards carry cards, and The Wall asks for his card |
| WTT Black Division | Required | 1.3.1 | Wedge and Black Division carry cards, and The Wall asks for their cards |
| BigBrain | Recommended | 1.5.0 | Lets the debt collectors move as a squad and hunt you down instead of patrolling |

Works alongside Fika, SAIN, QuestingBots, Looting Bots, UIFixes and large mod lists. MoreBotsAPI is not needed.

## Install

1. Close the game and the SPT server.
2. Extract the release zip into your SPT folder (the one with `EscapeFromTarkov.exe`) and allow the folders to merge. It adds exactly two folders:
   - `SPT_Runtime/user/mods/Akula`
   - `BepInEx/plugins/Akula`
3. Start the server. Its console says `Akula is open for business.`

**Updating:** if you changed `SPT_Runtime/user/mods/Akula/config.jsonc`, back it up first. Then delete both old Akula folders and extract the new zip. Your progress carries over, but the new folder brings the default settings, so put your changes back afterwards (copy them over rather than restoring the old file, in case a new version adds settings). If Akula still shows his old portrait, run "Clean temp files" in the SPT launcher's settings.

`Akula.Client.dll` belongs only in `BepInEx/plugins/Akula`. If the server says Akula "was built for a different version" or mentions `Assembly-CSharp`, a copy of `Akula.Client.dll` has ended up in `SPT_Runtime/user/mods/Akula`: delete that copy.

## Uninstall

1. Delete both Akula folders.
2. In `SPT_Runtime/SPT_Data/configs/core.json`, set `removeModItemsFromProfile` and `removeInvalidTradersFromProfile` to `true`.
3. Start the server and load each profile once. SPT removes Akula's cards, seals, tasks and trader entry.
4. Set both back to `false`.

Without step 2, SPT refuses to load a profile that still holds an Akula item. Removing the mod ends your Akula progress. If you install it again on that profile, you start over from his first task, with no penalty.

## Settings

Server: `SPT_Runtime/user/mods/Akula/config.jsonc`

| Key | Default | Meaning |
|---|---|---|
| `atmMaps` | `["*"]` | Maps whose ATMs work. `*` = every map that has ATMs. Or list location ids such as `"Interchange"`, `"TarkovStreets"` |
| `atmStartWorking` | `0.30` | Share of broken ATMs that start the raid already repaired |
| `collectorsEnabled` | `true` | Debt collectors on or off |
| `collectorScalesWithDebt` | `false` | Bigger debts raise the collector chance |
| `collectorDebtStep` | `0.05` | Added chance per full credit limit owed, when the above is on |
| `borrowBlockAfterFailedProofRaids` | `0` | Raids with no borrowing after failing Proof of Loyalty |
| `debugLogging` | `false` | Extra server log lines, for bug reports |

Client: the F12 menu has an **Akula > Advanced** section with diagnostics only (Debug logging and two tools for reporting problems), all off by default.

## Building from source

You need:

- .NET 10 SDK
- SPT 4.1 with WTT-ServerCommonLib and BigBrain installed (the build references their DLLs)
- Python 3.11 or newer, only if you change the game data

Build both projects, pointing `SptDir` at your SPT folder:

```powershell
dotnet build server/Akula.Server.csproj -c Release -p:SptDir="C:\Path\To\SPT"
```

```powershell
dotnet build client/Akula.Client.csproj -c Release -p:SptDir="C:\Path\To\SPT"
```

The build puts a ready-to-install copy in `dist/`, laid out like the release zip. The version comes from `AkulaVersion` in `Directory.Build.props`.

Game data (`server/db`, `shared/AkulaIds.g.cs`) is generated, not hand-edited. All text, tiers, tasks, prices and drop rates live in `tools/akula_content.py`. After changing it:

```powershell
python tools/generate.py --spt "C:\Path\To\SPT"
```

Then build again. The card and seal models are prebuilt Unity bundles in `server/bundles`.

## Credits

- lovedoctor: design, card and trader art
- Harry: testing
- Built on WTT-CommonLib by the WTT team.
- The keycard reader sounds and the ATM screen texture come from Escape from Tarkov's own game files. Akula ships them so they also play on maps that have no keycard doors.
