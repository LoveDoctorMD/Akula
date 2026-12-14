"""
Akula content definition: the single source of truth for every item, quest,
trader setting and line of text the mod ships.

Edit this file, then run:  python tools/generate.py
The generator writes the server mod's db/ JSON files and the shared C# id
constants. Never hand-edit the generated files; they are overwritten.

Numbers marked LOCKED come from Akula's Ledger (lovedoctor, 2026-12-03/04)
and must not change without his sign-off. Numbers marked SUGGESTED are the
version 1 playtest values the Ledger leaves open.
"""

# ---------------------------------------------------------------------------
# Vanilla template ids used by the content
# ---------------------------------------------------------------------------
ROUBLES = "5449016a4bdc2d6f028b456f"
INFO_NODE = "5448ecbe4bdc2d60728b4568"          # parent node for cards (info item)
CLONE_BASE = "590c621186f774138d11ea29"         # Secure Flash drive: an info item to clone
HANDBOOK_ELECTRONIC_KEYS = "5c518ed586f774119a772aee"

# Keycard models reused for the cards. Paths are vanilla bundles.
PREFAB = {
    "white":   "assets/content/items/spec/item_keycard_lab/item_keycard_lab_white.bundle",
    "blue":    "assets/content/items/spec/item_keycard_lab/item_keycard_lab_blue.bundle",
    "yellow":  "assets/content/items/spec/item_keycard_lab/item_keycard_lab_yellow.bundle",
    "green":   "assets/content/items/spec/item_keycard_lab/item_keycard_lab_green.bundle",
    "red":     "assets/content/items/spec/item_keycard_lab/item_keycard_lab_red.bundle",
    "black":   "assets/content/items/spec/item_keycard_lab/item_keycard_lab_black.bundle",
    "violet":  "assets/content/items/spec/item_keycard_lab/item_keycard_lab_violet.bundle",
    "orange":  "assets/content/items/spec/item_keycard_lab/item_keycard_lab_orange.bundle",
    "plain":   "assets/content/items/spec/key_card/key_card_black.bundle",
    "store1":  "assets/content/items/spec/item_keycard_lab/item_keycard_interchange_store_1.bundle",
    "store2":  "assets/content/items/spec/item_keycard_lab/item_keycard_interchange_store_2.bundle",
    "sanitar": "assets/content/items/spec/item_keycard_lab/item_keycard_lab_white_sanitar.bundle",
    "labrys":  "assets/content/items/spec/item_keycard_lab/item_keycard_event_labyrinth_access.bundle",
    "storage": "assets/content/items/spec/item_keycard_lab/item_keycard_factory_stock.bundle",
}

# ---------------------------------------------------------------------------
# Trader
# ---------------------------------------------------------------------------
TRADER = {
    "nickname": "Akula",
    "first_name": "Akula",
    "full_name": "Akula",
    "location": "AKULA FINANCIAL",
    "description": (
        "Nobody knows what Akula did before the conflict, and nobody asks twice. "
        "He wears a pressed suit in a city without laundries, keeps his voice low and his "
        "numbers high, and runs AKULA FINANCIAL, the only bank left in Tarkov that still "
        "answers the phone. Every card in the city passes through his network sooner or later. "
        "So does everyone who owes him."
    ),
    # Loyalty levels gate his barters (1.2.0). Standings are what the task line has paid by the
    # end of each band: Minnow 0.80, Hammerhead +0.40, Tiger +1.40. Losing standing can drop a
    # level and its barters.
    # 1.2.33 (lovedoctor): like other traders, a trade requirement as well. Akula's sales sum is the
    # card value you trade with him: cards sold to him, cards paid into his barters (at what he
    # pays for the plastic) and interest paid on his loans.
    "loyalty": [
        {"minLevel": 1,  "minStanding": 0.0,  "minSalesSum": 0,         "buy_price_coef": 45},
        {"minLevel": 9,  "minStanding": 0.80, "minSalesSum": 300_000,   "buy_price_coef": 42},
        {"minLevel": 17, "minStanding": 1.20, "minSalesSum": 1_200_000, "buy_price_coef": 38},
        {"minLevel": 33, "minStanding": 2.60, "minSalesSum": 3_500_000, "buy_price_coef": 35},
    ],
    # Stand-in portrait: the Arena trader's face (vanilla art), per Harry's call.
    # Replace server/db/res/akula.png with commissioned art when it exists.
    "avatar_source": "SPT_Data/images/trader/avatar/6617beeaa9cfa777ca915b7c.png",
}

# ---------------------------------------------------------------------------
# Card tiers
# ---------------------------------------------------------------------------
TIERS = [
    # tier, key, name, w, h, slots, loan_cap, cut, interest, level, rep, price, prefab
    # Every card is 1x2 in the inventory (lovedoctor, 1.1.10). "slots" x the rouble stack is the
    # capacity. Doubled in 1.1.20. 1.2.0 (lovedoctor, 2026-12-05): cards are earned by the quest that
    # ends the band before them, no longer bought, so "rep" is only the standing Akula expects of
    # the tier (his loyalty levels use the same numbers) and "price" is unused. Megalodon is the
    # Kappa of the line: 100M on the card, 100M of credit, the best rates in Tarkov.
    # 1.2.37 (lovedoctor: swiped cards pay well, loans should bite): interest per raid x1.5.
    dict(tier=1, key="minnow",     name="Minnow",      w=1, h=2, slots=4,   loan_cap=200_000,     cut=0.30, interest=0.12, level=1,  rep=0.00, price=0, prefab="white"),
    dict(tier=2, key="hammerhead", name="Hammerhead",  w=1, h=2, slots=8,   loan_cap=700_000,     cut=0.25, interest=0.105, level=9,  rep=0.80, price=0, prefab="blue"),
    dict(tier=3, key="tiger",      name="Tiger",       w=1, h=2, slots=12,  loan_cap=2_000_000,   cut=0.20, interest=0.09, level=16, rep=1.20, price=0, prefab="yellow"),
    dict(tier=4, key="greatwhite", name="Great White", w=1, h=2, slots=18,  loan_cap=7_000_000,   cut=0.15, interest=0.075, level=32, rep=2.60, price=0, prefab="sanitar"),
    dict(tier=5, key="megalodon",  name="Megalodon",   w=1, h=2, slots=100, loan_cap=100_000_000, cut=0.05, interest=0.03, level=48, rep=5.15, price=0, prefab="black"),
]
# Capacity = slots x the rouble stack maximum, read at runtime from the
# rouble template (so SVM changes are respected). Not stored here on purpose.

# Looted card tiers. Handbook prices are what Akula pays for the plastic (SUGGESTED).
LOOTED = [
    dict(tier=1, prefab="white",   sell=12_000),
    dict(tier=2, prefab="blue",    sell=30_000),
    dict(tier=3, prefab="yellow",  sell=70_000),
    dict(tier=4, prefab="sanitar", sell=140_000),
]

# ---------------------------------------------------------------------------
# Card spawns. Roles are lowercase bot roles.
# ---------------------------------------------------------------------------
SCAV_ROLES = ["assault", "cursedassault", "marksman", "crazyassaultevent"]
RAIDER_GUARD_ROLES = [
    "pmcbot", "exusec",
    "followerbully", "followerkojaniy", "followergluharassault", "followergluharscout",
    "followergluharsecurity", "followersanitar", "followerboar",
    "followerboarclose1", "followerboarclose2", "followerkolontayassault",
    "followerkolontaysecurity", "tagillahelperagro",
    "followerscourgeeventlab", "sectantwarrior",
    # 1.2.20 (lovedoctor): Kaban's sniper follows the same rules as his guards.
    "bossboarsniper",
]
GUARD_ROLES = [r for r in RAIDER_GUARD_ROLES if r.startswith("follower") or r in ("tagillahelperagro", "bossboarsniper")]
# 1.2.43 (lovedoctor: Bodyguard Detail must track every boss's followers): the quest counts every
# follower role EFT has (EFT.WildSpawnType), not only the card carriers above. Added: Glukhar's
# sniper, Tagilla's follower, and Big Pipe and Birdeye (Knight's Goons). Zryachiy's followers stay
# out (Lighthouse rules), followerTest is a developer role. Card spawns are unchanged.
# 1.2.44 (lovedoctor): Scourge's guards (followerscourgeeventlab, already a card carrier) now reach the
# quest too. Black Division never counts, Wedge's squad included: his escorts are the ordinary
# blackdiv roles. Big Pipe and Birdeye carry the Goons card (NAMED "goons"); they are the only
# followers that can carry a named card. Every other guard rolls the raider_guard row.
# 1.2.46 (lovedoctor): Big Pipe and Birdeye are bosses (the Goons are three bosses in one squad), not
# guards: Bodyguard Detail no longer counts them. generate.py's GOONS exempts them from its check.
BODYGUARD_ROLES = GUARD_ROLES + ["followergluharsnipe", "followertagilla"]
# 1.2.0 (lovedoctor, 2026-12-05): the task line now asks for roughly 22 Tiger and 15 Great White
# cards, three found-in-raid hand-ins and many swipes, plus dailies and weeklies, so cards turn
# up about half as often again on every carrier, and higher tiers more often on veterans:
#   scav 10 -> 15%, PMC 12 -> 18-25% by level, raiders and guards 10 -> 18%,
#   bosses: ordinary card 27 -> 40%, named card 3 -> 5%.
# 1.2.33 (lovedoctor's third playtest, 2026-12-06): 40 kills and an hour of raid gave 4-5 cards and
# about 100k a raid, far short of what the task line asks. Carriers are about half as likely
# again to have a card, and the money on every card roughly doubles:
#   scav 15 -> 22%, PMC 20-28 -> 30-38% by level, raiders and guards 20 -> 28%.
SPAWNS = {
    "scav":   dict(chance=0.22, tiers=[1], weights=[1], min=15_000, max=80_000),
    "pmc": [
        # 1.2.1: PMC cards run a tier ahead of their level bracket, so each band's own tier
        # turns up on the PMCs it fights (lovedoctor: a band's hand-ins in about 40 raids).
        # 1.2.24 (lovedoctor, 2026-12-05): the row is picked by the PLAYER's level, and every row
        # favours its lowest tier, so lower cards are always the commoner find.
        # 1.2.26 (lovedoctor): these brackets give the chance, the balance and the split of the tiers
        # ABOVE Minnow. Minnow is added to every level by MINNOW_CURVE (generate.py writes one
        # row per level), so it never vanishes; the rest share what Minnow leaves, in these ratios.
        dict(min_level=1,  max_level=14,  chance=0.30, tiers=[2],       weights=[25],         min=30_000,  max=200_000),
        dict(min_level=15, max_level=29,  chance=0.32, tiers=[2, 3],    weights=[35, 15],     min=100_000, max=500_000),
        dict(min_level=30, max_level=44,  chance=0.35, tiers=[2, 3, 4], weights=[45, 35, 20], min=300_000, max=1_200_000),
        dict(min_level=45, max_level=999, chance=0.38, tiers=[2, 3, 4], weights=[40, 35, 25], min=500_000, max=2_500_000),
    ],
    # 1.2.26 (lovedoctor): Minnow's share of PMC cards falls in a straight line from 75% at level 1
    # to 6% at level 79 (and stays 6% beyond), so it keeps turning up among the high tiers.
    "minnow_curve": dict(start=75.0, end=6.0, end_level=79),
    # 1.2.26: a Minnow holds Minnow money wherever it drops: a PMC, cache or safe never puts more
    # than this on one (scavs, jackets and bodies already stay below it).
    "minnow_balance": dict(min=20_000, max=150_000),
    "raider_guard": dict(chance=0.28, tiers=[2, 3, 4], weights=[40, 40, 20], min=200_000, max=1_200_000),
    # Boss: one roll per kill: no card, an ordinary card, or the named card.
    "boss": dict(none=0.55, ordinary=0.40, named=0.05,
                 ordinary_tiers=[3, 4], ordinary_weights=[50, 50],
                 ordinary_min=500_000, ordinary_max=2_500_000,
                 named_min=800_000, named_max=3_000_000,
                 # 1.2.27 (lovedoctor): pity counter. The named card is guaranteed by this kill of its
                 # carrier (counted since the card last came out of a raid).
                 pity_boss=5, pity_rank_and_file=30),
}

# 1.2.24 (lovedoctor, 2026-12-05): task-line quests pay account XP. It grows with the unlock level,
# about 200 x level^1.5 rounded to 100, close to vanilla quests at the same level. The level-1
# tutorial quests step up 200, 300, ... 700, and each band's card quest pays half as much again.
QUEST_XP = dict(per_level=200, power=1.5, card_mult=1.5, tutorial_start=200, tutorial_step=100)
# 1.2.25 (lovedoctor): dailies and weeklies pay XP too; Proof of Loyalty does not (it is punishment).
# A repeatable's XP uses the same curve at a typical level for its lowest card tier
# (Minnow 5, Hammerhead 12, Tiger 24, Great White 40): a daily pays a quarter of it, a weekly all of it.
# 1.2.42: weeklies are about 2.5x the work they were (a week's, not an evening's). XP x1.5, not
# x2.5, so the Great White weekly stays under the main line's largest quest (99,800).
REPEATABLE_XP = dict(tier_level={1: 5, 2: 12, 3: 24, 4: 40}, daily=0.25, weekly=1.5)

# 1.2.22 (lovedoctor, 2026-12-05): cards in static loot too, so they turn up on more than kills.
# One roll per container when the map's loot is generated; a hit puts one card in a free cell.
CONTAINER_SPAWNS = [
    # Jackets, brown and blue (one template, two looks), plus the Labyrinth's and the two key jackets.
    # 1.2.33 (lovedoctor): jackets 4 -> 8%, bodies 6 -> 10%, money doubled; new low roll (3%) in
    # drawers, cash registers, duffle bags, plastic suitcases and the common fund stash.
    # 1.2.34 (lovedoctor: a looter and a reaper should both reach Megalodon, the looter slower): a
    # container-heavy player found a quarter of a hunter's cards, almost all Minnows. Containers
    # roll more often, carry more, and the rarer ones carry the higher tiers a hunter takes off
    # PMCs. "named_chance": share of this container's cards that are a named boss card (any boss
    # with a card in quests, picked evenly): a boss's stash. It spawns found in raid and untouched,
    # so it counts for The Wall like one taken off the boss. lovedoctor: The Wall stays prestigious,
    # found-in-raid untampered cards only; this is a slim road to it, not a shortcut.
    # 1.2.37 (lovedoctor's fifth playtest: ~200 containers, 4 cards): Looting Bots was emptying them
    # (the client now keeps bots off Akula's cards). SPT also fills only some of a map's containers
    # (40-60% of drawers and registers on most maps; the rest are empty in raid) and the roll is per
    # filled container, so jackets 12 -> 16%, bodies 15 -> 18%, everyday places 7 -> 10%.
    dict(key="jacket", chance=0.16, tiers=[1, 2, 3], weights=[65, 28, 7], min=20_000, max=250_000,
         containers=["578f8778245977358849a9b5", "67adf4a95247ac91530fcec7",
                     "59387ac686f77401442ddd61", "5914944186f774189e5e76c2"]),
    # Static bodies: dead scavs, PMC bodies, the flare-gun scav, lab technicians, civilians, Labyrinth scavs,
    # and (1.2.23) the Lighthouse rework's "USEC body" (Manimal Lighthouse, lc_corpse_pmc_usec).
    dict(key="body", chance=0.18, tiers=[1, 2, 3, 4], weights=[53, 32, 11, 4], min=30_000, max=350_000,
         containers=["5909e4b686f7747f5b744fa4", "6582e6d7b14c3f72eb071420", "6582e6bb0c3b9823fe6d1840",
                     "6582e6c6edf14c4c6023adf2", "658420d8085fea07e674cdb6", "67adf5752fc5ee84020a9940",
                     "6a8d8368ac12ffbbc201438d"]),
    # Secret stashes: ground caches and buried barrel caches.
    dict(key="cache", chance=0.18, tiers=[1, 2, 3, 4], weights=[25, 30, 28, 17], min=80_000, max=1_500_000,
         named_chance=0.20,
         containers=["5d6d2b5486f774785c2ba8ea", "5d6d2bb386f774785b07a77a"]),
    # Safes of any kind: the office safe and both bank safes.
    dict(key="safe", chance=0.20, tiers=[2, 3, 4], weights=[40, 38, 22], min=300_000, max=1_500_000,
         named_chance=0.25,
         containers=["578f8782245977354405a1e3", "64d11702dd0cd96ab82c3280", "66acff0a1d8e1083b303f5af"]),
    # Everyday places people leave a card: drawers, cash registers (shop, TAR2-2, bank), duffle
    # bags (both), plastic suitcases and the common fund stash.
    dict(key="misc", chance=0.10, tiers=[1, 2, 3, 4], weights=[60, 29, 8, 3], min=25_000, max=300_000,
         containers=["578f87b7245977356274f2cd", "578f879c24597735401e6bc6", "5ad74cf586f774391278f6f0",
                     "64d116f41a9c6143a956127d", "578f87a3245977356274f2cb", "61aa1e9a32a4743c3453d2cf",
                     "5c052cea86f7746b2101e8d8", "5d07b91b86f7745a077a9432"]),
]

# ---------------------------------------------------------------------------
# Named boss cards. payout = what Akula pays for the plastic at his counter.
# "chance" marks rank-and-file carriers (every cultist), who roll for the card on their own.
# stash_maps (1.2.34): maps where a safe or cache can hold this boss's stash (CONTAINER_SPAWNS
# named_chance). An empty list means any map. Location ids as the server names them.
# ---------------------------------------------------------------------------
NAMED = [
    dict(key="killa",     name="Interchange Express", short="Express",  stash_maps=["Interchange"], roles=["bosskilla", "bosskillaagro"],                      payout=450_000, prefab="store1",
         who="Killa", flavour="Issued to a man who treats the mall as his living room and a machine gun as a conversation."),
    dict(key="tagilla",   name="Factory Floor",       short="Floor",    stash_maps=["factory4_day", "factory4_night"], roles=["bosstagilla", "infectedtagilla"],                  payout=400_000, prefab="storage",
         who="Tagilla", flavour="The account holder signs with a sledgehammer. Akula accepted the signature."),
    dict(key="reshala",   name="Customs House",       short="Customs",  stash_maps=["bigmap"], roles=["bossbully"],                                       payout=350_000, prefab="plain",
         who="Reshala", flavour="Reshala's protection money had to sit somewhere. It sat here."),
    dict(key="glukhar",   name="Reserve Account",     short="Reserve",  stash_maps=["RezervBase"], roles=["bossgluhar"],                                      payout=550_000, prefab="green",
         who="Glukhar", flavour="Opened in Glukhar's name at the base. Most of the deposits were stolen from the military first."),
    dict(key="sanitar",   name="Private Practice",    short="Practice", stash_maps=["Shoreline"], roles=["bosssanitar"],                                     payout=500_000, prefab="sanitar",
         who="Sanitar", flavour="Fees for discreet medicine on the shoreline. The patients never complained, or never could."),
    dict(key="shturman",  name="Timberline",          short="Timber",   stash_maps=["Woods"], roles=["bosskojaniy"],                                     payout=400_000, prefab="orange",
         who="Shturman", flavour="Lumber money from the woods. Akula never asked where the lumber went."),
    dict(key="goons",     name="Contractor Black",    short="Contract", stash_maps=["bigmap", "Woods", "Shoreline", "Lighthouse"], roles=["bossknight", "followerbigpipe", "followerbirdeye"], payout=650_000, prefab="black",
         who="the Goons", flavour="A shared account for a team that settles invoices with rifles. One card, three signatures."),
    # lovedoctor, 1.2.3/1.2.4: killing Zryachiy or his followers breaks the Lightkeeper, so no quest asks for
    # his card and nothing carries it (no roles). The item stays so copies already looted remain valid.
    # His followers are out of RAIDER_GUARD_ROLES too: no cards on them, no Bodyguard Detail credit.
    dict(key="zryachiy",  name="Long Watch",          short="L.Watch",  stash_maps=[], roles=[],                                                  payout=600_000, prefab="violet", in_quests=False,
         who="Zryachiy", flavour="Lighthouse tithes from the faithful. The account has never once been seen."),
    dict(key="shadow",    name="Factory Ghost",       short="Ghost",    stash_maps=["Labyrinth", "factory4_night"], roles=["bosstagillaagro"],                                 payout=700_000, prefab="labrys",
         who="Shadow of Tagilla", flavour="Opened for something that lives under the ground. Akula opened it himself, then washed his hands twice."),
    dict(key="scourge",   name="Whip Hand",           short="Whip",     stash_maps=["laboratory"], roles=["bossscourgeeventlab"],                             payout=750_000, prefab="red",
         who="Scourge", flavour="Paid out of the Labs. TerraGroup never noticed the leak; Scourge was the leak."),
    dict(key="wedge",     name="Night Ledger",        short="Ledger",   stash_maps=[], roles=["bosswedge"],                                       payout=700_000, prefab="plain",
         who="Wedge", flavour="Black Division's commander keeps a private book. Akula keeps the copy."),
    dict(key="blackdiv",  name="Division Issue",      short="Division", stash_maps=[], roles=["blackdivassault", "blackdivbreacher", "blackdivsupport", "blackdivlead", "blackdivib"],
         payout=300_000, prefab="store2", squad=True,
         who="Black Division", flavour="Standard issue to Black Division operators. One account for the unit, paid out of somebody's war chest."),
    # 1.2.0 (lovedoctor, 2026-12-05). Names are placeholders until lovedoctor names them with the textures.
    # 1.2.10: lovedoctor's texture names Kolontay's card "Klimov Beat".
    dict(key="kolontay",  name="Klimov Beat",         short="Klimov",   stash_maps=["TarkovStreets", "Sandbox", "Sandbox_high"], roles=["bosskolontay"],                                    payout=550_000, prefab="green",
         who="Kolontay", flavour="Opened in his patrol days on Klimov Street. The fines he collected on the beat never reached the station."),
    # 1.2.9: lovedoctor's texture names Kaban's card "Motor Pool".
    dict(key="kaban",     name="Motor Pool",          short="M.Pool",   stash_maps=["TarkovStreets"], roles=["bossboar"],                                        payout=600_000, prefab="orange",
         who="Kaban", flavour="Opened at the dealership on the Streets to keep the motor pool running: fuel, tyres and belt-fed ammunition, all paid for in cash nobody could trace."),
    # 1.2.18: lovedoctor's texture names the cultists' card "Night Flock".
    dict(key="cultists",  name="Night Flock",         short="Flock",    stash_maps=["bigmap", "Woods", "Shoreline", "factory4_night", "Lighthouse"], roles=["sectantwarrior"], chance=0.02,                     payout=400_000, prefab="violet",
         who="the Cultists", flavour="One account for a flock that gathers after dark. The tithes arrive in envelopes, still warm, and nobody signs for them."),
    # 1.2.19: lovedoctor's texture names the Priest's card "Marked Rite".
    # 1.2.20 (lovedoctor): the event cultists (Oni, Harbinger, Ghost) carry it too, for now: too rare
    # a spawn for cards of their own.
    dict(key="priest",    name="Marked Rite",         short="Rite",     stash_maps=["bigmap", "Woods", "Shoreline"], roles=["sectantpriest", "sectantoni", "sectantpredvestnik", "sectantprizrak"], payout=650_000, prefab="red",
         who="the Priest", flavour="The Priest's own account, marked for the rites alone. Akula does not ask what the faithful are paying for. He suspects he knows."),
]
# Bosses that are bosses but have no named card: they roll ordinary cards only.
UNNAMED_BOSS_ROLES = ["bosspartisan"]  # bossboarsniper moved to the guards in 1.2.20

# ---------------------------------------------------------------------------
# Loans, washing, standing (1.2.0, lovedoctor 2026-12-05)
# ---------------------------------------------------------------------------
ECONOMY = {
    # The debt clock, counted in completed raids:
    #   1 reminder, 2 warning (due), 3 standing -0.10 and the rate doubles,
    #   4 standing -0.15 and the boys get ready, 5 and on: the boys hunt you every PMC raid and
    #   the rate climbs one step a raid (x3, x4, ...) with no ceiling.
    "due_raids": 2,
    "rep_hit_due": -0.10,           # after raid 3
    "rep_hit_after": -0.15,         # after raid 4
    "collector_start_raid": 4,      # raids already in debt when a raid starts: 4 = the 5th raid
    "collector_base_chance": 1.0,
    "collector_step_chance": 0.0,
    "collector_max_chance": 1.0,
    "lock_raid": 0,                 # debt no longer locks the account (1.2.0)
    "on_time_bonus": 0.03,          # only for loans >= half cap, held >= 1 raid
    # 1.2.33 (lovedoctor: a reason to borrow besides quests): while a loan is open, laundering costs
    # this much less (Minnow 30% -> 25%, Great White 15% -> 10%).
    "loan_wash_discount": 0.05,
    "wash_drip_step": 500_000,
    "wash_drip_rep": 0.01,
    "replacement_fraction": 0.05,   # of capacity: a Minnow replacement, or buying back a lost tier
    "underTierMultiplier": 5,       # buying back a lost tier while under Akula's line
    "card_loss_rep": -0.10,         # losing or destroying a personal card
    # Akula's line: the standing earned from his task line, less a grace margin. Below it a lost
    # tier costs 5x to buy back. Goodwill (washing, on-time repayment, dailies and weeklies) can
    # lift standing back up, but never more than goodwill_buffer above the earned standing, so
    # one lost card and one late loan can always put a player under the line.
    "rep_grace": 0.20,
    "goodwill_buffer": 0.10,
    # 1.2.47 (lovedoctor, Test 7: a daily took him from 1.66 to 1.68): dailies pay no standing either.
    "daily_rep": 0.0,
    # 1.2.42 (lovedoctor): weeklies exist for item rewards and experience only, no standing either way.
    "weekly_rep": 0.0,
    "daily_count": 1,                # 1.2.31 (lovedoctor): one daily and one weekly at a time
    "weekly_count": 1,
    "collection_card_rep": 0.0,
    "collection_set_rep": 0.0,
    "collection_cap_bonus": 0.0,
    "pol_rep_hit_on_fail": 0.0,
    "pol_restore": 0.0,
    "pol_deadline_raids": 0,        # Proof of Loyalty has no deadline any more
    "swipe_seconds": 1.1,
    "repair_seconds": 10.0,
}

# ---------------------------------------------------------------------------
# ATM repair (lovedoctor, 2026-12-04). A Toolset (kept) and a D Size battery (spent).
# ---------------------------------------------------------------------------
ATM_REPAIR = {
    "tool": "590c2e1186f77425357b6124",   # Toolset
    "part": "5672cb304bdc2dc2088b456a",   # D Size battery
}

ATM_MAPS = ["Interchange", "TarkovStreets", "Sandbox", "Sandbox_high", "Shoreline"]
DOGTAGS = ["59f32bb586f774757e1e8442", "6662e9cda7e0b43baa3d5f76", "6662e9aca7e0b43baa3d5f74",
           "675dc9d37ae1a8792107ca96", "675dcb0545b1a2d108011b2b", "684181208d035f60230f63f9",
           "684180bc51bf8645f7067bc8"]

# ---------------------------------------------------------------------------
# Quest icons: vanilla quest artwork reused by path.
# ---------------------------------------------------------------------------
ICON = {
    "business":  "/files/quest/icon/5ae4a74386f7744748710d72.jpg",
    "shady":     "/files/quest/icon/5979ed4c86f7742f55674442.jpg",
    "payback":   "/files/quest/icon/63a90fd7c31b00242d28a92e.jpg",
    "debtor":    "/files/quest/icon/63a90faa64b9631d9178271e.jpg",
    "small":     "/files/quest/icon/6682a78f75d2dfc8330a07e2.png",
    "easy1":     "/files/quest/icon/66562a95dadbac1a541f638f.png",
    "easy2":     "/files/quest/icon/66562aa2119b2147a07d0b35.png",
    "blood":     "/files/quest/icon/671f89bfab3a1278b204cc33.png",
}

# ---------------------------------------------------------------------------
# 1.2.69 (lovedoctor): quest thumbnails. Quest id -> image file name (no extension) in art/quests.
# generate.py copies art/quests into CustomQuests/<trader>/Images, where WTT-CommonLib serves each
# file at /files/quest/icon/<name>. A quest missing here keeps its vanilla ICON. Images are 314x177.
# ---------------------------------------------------------------------------
QUEST_IMAGE = {
    "b369d8f1832f6939a2210fd8": "akula_first_account",               # First Account
    "7c76348b5a96743bccfd889f": "akula_out_of_order",                # Out of Order
    "4d128afff48507290bd617ea": "akula_swipe_right",                 # Swipe Right
    "669b5da0a74c9e54762fb221": "akula_dirty_money",                 # Dirty Money
    "e26e941ca10a8e46d6156d57": "akula_collateral",                  # Collateral
    "18d4feccb9a97e3d6e542015": "akula_first_tab",                   # First Tab
    "2e6b050640923dafc94518a4": "akula_open_water",                  # Open Water
    "4ce0f1b465bfcb3a0d4b9dda": "akula_bigger_plastic",              # Bigger Plastic
    "fd506fb8dfbe48065638ea82": "akula_mixed_bag",                   # Mixed Bag
    "25760c6d88d78a9fb4159f0c": "akula_paper_trail",                 # Paper Trail
    "f1ea389a669b20cee93d7b78": "akula_clean_volume",                # Clean Volume
    "f98acfdc51c5ac25431624d4": "akula_working_credit",              # Working Credit
    "4edc4d7d1b5456f504807317": "akula_rolling_over",                # Rolling Over
    "359076924482f9328f7e5851": "akula_deep_pockets",                # Deep Pockets
    "ead8451cff1f300c294cb12c": "akula_two_machines",                # Two Machines
    "654f257a49f179d86bf15b7c": "akula_maintenance_route",           # Maintenance Route
    "127a87cb943e9f3a5130798f": "akula_fresh_paint",                 # Fresh Paint
    "c3e9a62fbe2dceffebafb08a": "akula_night_deposit",               # Night Deposit
    "b34eb1b61aa6750980291cdc": "akula_into_the_deep",               # Into the Deep
    "d0ec9866a9c5ef3424695782": "akula_tiger_bait",                  # Tiger Bait
    "845c0bd98be8c1d135ed76c8": "akula_spread_bet",                  # Spread Bet
    "095e7570990e804e5f1cc9a0": "akula_bodyguard_detail",            # Bodyguard Detail
    "551e0046fc20cff39c30c0af": "akula_debt_ledger",                 # Debt Ledger
    "556154d4224fcdde6e4c5801": "akula_full_hand",                   # Full Hand
    "d37a4230b5225cd65df9c9ef": "akula_wash_cycle",                  # Wash Cycle
    "699a2b15ee077d67969e356f": "akula_serious_credit",              # Serious Credit
    "bf568d63b0a4c9758fcc199c": "akula_two_raid_float",              # Two-Raid Float
    "9f734fed58ea81e36e77577f": "akula_margin_call",                 # Margin Call
    "f901105b3f42cf11364a2a54": "akula_high_roller",                 # High Roller
    "e3a62e2f0369573e53be0749": "akula_hot_plastic",                 # Hot Plastic
    "8bfa01089d138a25fdd3ed01": "akula_grid_work",                   # Grid Work
    "a06116d9cd4a54818265afcb": "akula_same_machine",                # Same Machine
    "a890e46cfce47a25536046f7": "akula_crossing",                    # Crossing
    "a0b79d1dc4cdaefd75582400": "akula_debtors_run",                 # Debtor's Run
    "5a5c4be66b2f075c0c939c77": "akula_apex",                        # Apex
    "539921d65f2e62085f9be0c9": "akula_white_water",                 # White Water
    "6ce1387216b428029666d620": "akula_shark_fin_soup",              # Shark Fin Soup
    "32e83c04c45793b5c0ee49f2": "akula_boss_accounts",               # Boss Accounts
    "50dc5c6bfb3dcbecbda28c89": "akula_debt_collection",             # Debt Collection
    "7af06be5fff733d245291227": "akula_the_last_card",               # The Last Card
    "f9243887632e26c64c9f5412": "akula_laundromat",                  # Laundromat
    "af74c8b0f41f486c7e05d9d2": "akula_whale_credit",                # Whale Credit
    "8eb9094bd50d08325b4fe377": "akula_deep_water",                  # Deep Water
    "a321228d3660a4379ca42a7d": "akula_interest_free",               # Interest Free
    "c11e3b8e74c198ca3e949b4f": "akula_heavy_pockets",               # Heavy Pockets
    "49ef2da49e6d5978ca72369a": "akula_full_swipe",                  # Full Swipe
    "083a635b0c4087e47ffe4dbb": "akula_network",                     # Network
    "fc4cd445d82d38545b8f90b3": "akula_circuit",                     # Circuit
    "5faeaf93469e1f1878c7971c": "akula_grand_tour",                  # Grand Tour
    "63b5f94eccc2654e16b8df6b": "akula_night_bank",                  # Night Bank
    "a8bad18764cec73817fb7c0e": "akula_the_wall",                    # The Wall
    "df7a97ceff06c853334a3978": "akula_statement_of_account",        # Proof of Loyalty: Statement of Account
    "a4b6d40195a8001761c430db": "akula_night_shift",                 # Proof of Loyalty: Night Shift
    "35ba5a3c63a4a8c977201a13": "akula_clean_hands",                 # Proof of Loyalty: Clean Hands
    "5fecae56c26583f90acd719c": "akula_bad_debts",                   # Proof of Loyalty: Bad Debts
    "abb0b152ff72c43f6b5bc663": "akula_restitution",                 # Proof of Loyalty: Restitution
    "0c44c887e2bc77fb260d87b3": "akula_statement_of_account",        # Proof of Loyalty: Statement of Account
    "c33281b608ab6cc769ef5610": "akula_night_shift",                 # Proof of Loyalty: Night Shift
    "be5bbcc6c0c4aecf84e2de5e": "akula_clean_hands",                 # Proof of Loyalty: Clean Hands
    "adc481cceb32901299717312": "akula_bad_debts",                   # Proof of Loyalty: Bad Debts
    "0c2c76e5044c98421a2adbab": "akula_restitution",                 # Proof of Loyalty: Restitution
    "2f86a8c9c09e9ebd98ba7f13": "akula_statement_of_account",        # Proof of Loyalty: Statement of Account
    "4c987381f82efc13968a58a0": "akula_night_shift",                 # Proof of Loyalty: Night Shift
    "e351690c9a854976e40ce9ee": "akula_clean_hands",                 # Proof of Loyalty: Clean Hands
    "53539c1d10ecb4fa32c24b15": "akula_bad_debts",                   # Proof of Loyalty: Bad Debts
    "24def482f98e164ac2394284": "akula_restitution",                 # Proof of Loyalty: Restitution
    "2904d751e6faab74b873bce7": "akula_statement_of_account",        # Proof of Loyalty: Statement of Account
    "6d00e06902651129b2480300": "akula_night_shift",                 # Proof of Loyalty: Night Shift
    "2364219244487e8195eef5be": "akula_clean_hands",                 # Proof of Loyalty: Clean Hands
    "d05e31ea23d139d095e5b145": "akula_bad_debts",                   # Proof of Loyalty: Bad Debts
    "319aca870a38bd2fb7950f1b": "akula_restitution",                 # Proof of Loyalty: Restitution
    "4d2c582c867e9652dd7126c2": "akula_swipe_twice_and_extract",     # Swipe Twice and Extract
    "d9cda620ee8384a47c740b1e": "akula_repair_two_atms",             # Repair Two ATMs
    "5263f6d2ccae57dbd6f466b7": "akula_handover_dogtags",            # Hand Over Three PMC Dog Tags
    "094266089becdf64996e92c1": "akula_launder_150k",                # Launder 150,000 Roubles
    "ffaf0e68c179adb1521e6a78": "akula_launder_500k",                # Launder 500,000 Roubles
    "97773cc41d1dd4a360efcd40": "akula_launder_1m",                  # Launder 1,000,000 Roubles
    "66c7f487cde8818a79f1ca38": "akula_handover_two_minnow",         # Hand Over Two Minnow Cards
    "16dd836b2ba75f4a9c9ddc78": "akula_handover_hammerhead",         # Hand Over a Hammerhead Card
    "fb35621db2fd5206f20a677b": "akula_handover_tiger",              # Hand Over a Tiger Card
    "0a0b0cc2975f2b433d820f20": "akula_borrow_small",                # Borrow 100,000, Raid, Repay
    "90da0200733a6ce24945103b": "akula_borrow_medium",               # Borrow 500,000, Raid, Repay
    "4c62b963c6ce4d03f14d870f": "akula_borrow_large",                # Borrow 2,000,000, Raid, Repay
    "1d6f0e0c2a38f0318be72c01": "akula_survive_borrowed",            # Survive a Raid on Borrowed Money
    "19a97c1eebdbdd7a5c26e569": "akula_survive_borrowed",            # Survive a Raid on Borrowed Money
    "9baebdf54f497d8b531ced64": "akula_survive_borrowed",            # Survive a Raid on Borrowed Money
    "189841f7dbb3f27eca526c35": "akula_keep_the_network_running",    # Keep the Network Running
    "d8c14ad06392c865c0a96c28": "akula_repair_three_maps",           # Repair 3 ATMs on Each of 3 Maps
    "acbb1e29a72cca1aba0fa610": "akula_extract_eight",               # Extract Eight Raids in a Row
    "c05d4af6aca79e37fecf2100": "akula_kill_40_pmcs",                # Kill 40 PMCs on ATM Maps
    "5e42399d42adc2fa43a801f8": "akula_launder_15m",                 # Launder 1,500,000 Roubles
    "de0760273988fb819c88fcce": "akula_launder_5m",                  # Launder 5,000,000 Roubles
    "498304a13f37705034153903": "akula_launder_12m",                 # Launder 12,000,000 Roubles
    "57bf09cc2b6fbde54bb03b90": "akula_handover_8m_3h",              # Hand Over Eight Minnow and Three Hammerhead
    "eba0718303bd7c3098b1cd9b": "akula_handover_4t_3h",              # Hand Over Four Tiger and Three Hammerhead
    "a5faf6df8ffc9a4058d7c4dc": "akula_handover_3gw_4t",             # Hand Over Three Great White and Four Tiger
}

# ---------------------------------------------------------------------------
# Quest objectives. Each entry of "objectives" is one step; a list of objectives is a group
# that must all happen in ONE raid (any order inside it, transits count as the same raid).
# With ordered=True, a step only counts once every step before it is done.
#
#   ("handover", tier, count, fir)      a looted card tier (vanilla HandoverItem)
#   ("named_any", count)                any named boss card, swiped or not
#   ("named_each",)                     every named boss card, intact (one condition each)
#   ("roubles", amount)                 hand over roubles
#   ("dogtags", count, min_level, fir)  PMC dogtags
#   ("kills", count, target, roles, maps)  vanilla elimination counter
#   ("wash", amount) ("swipe_amount", amount) ("repair", count) ("own_tier", tier)
#   ("extract_balance", amount)         extract with at least this on the card
#   ("swipe_survive", raids, per_raid)  raids with per_raid swipes, survived with the card
#   ("repair_maps", maps)               repair on this many maps in one raid
#   ("raid_repair", n) ("raid_swipe", n) ("swipe_maps", n)  counted in the step's raid
#   ("swipe_repaired", n)               swipes at ATMs you repaired that raid (distinct ATMs)
#   ("survive",)                        extract alive with your account card
#   ("survive_nocard",)                 extract alive (Proof of Loyalty: no card to carry)
#   ("loan", amount)                    borrow / hold one raid / repay in full
#   ("borrow", amount) ("loan_raids", n) ("repay",) ("repay_ontime",)  loan steps
#   ("loan_cycles", count, min)         repay this many loans of at least min, never overdue
#   ("survive_streak", n)               extract n raids in a row without new debt
# ---------------------------------------------------------------------------
G = GUARD_ROLES
TASKS = [
    # ======================= Minnow band, level 1: unchanged, pays 0.80 =======================
    dict(key="first_account", band=1, lane="root", level=1, name="First Account", rep=0.05, roubles=0, icon="business",
         objectives=[("handover", 1, 1, True)], reward_card=1,
         description=(
             "So. You found one. Somebody dropped a card on their way out of this life, and you were "
             "polite enough to pick it up. Bring it to me. I will open an account in your name, give you "
             "a card of your own, and you will learn how my city works. The balance on that first card? "
             "Consider it your opening fee. Everybody pays one."),
         started="Found in raid, if you please. I know the difference.",
         success=("Welcome to AKULA FINANCIAL. Your Minnow card. Keep it close; it is the only thing in "
                  "Tarkov that will remember your name.")),
    dict(key="out_of_order", band=1, lane="field", level=1, name="Out of Order", rep=0.05, roubles=5_000, icon="small",
         objectives=[("repair", 1)],
         started_items=[(ATM_REPAIR["tool"], 1), (ATM_REPAIR["part"], 1)],
         description=(
             "A confession. Most of my machines in this city are dead. Dark screens, cracked glass, the odd one "
             "showing a blue screen and thinking about its life. The war was not kind to them. You will fix "
             "them for me. A Toolset to open the panel, a D Size battery to wake it up. The battery is spent, "
             "the tools you keep. A machine you repair takes cards until the end of that raid, and not one "
             "minute longer. Here are the first parts. After this, bring your own."),
         started="A Toolset and a battery. Find a dark machine and stand still for ten seconds. Mind your back.",
         success=("Listen to that. A machine humming. Remember the parts: no battery, no bank. Forgetting is "
                  "expensive in my city.")),
    dict(key="swipe_right", band=1, lane="field", level=1, name="Swipe Right", rep=0.05, roubles=10_000, icon="easy1",
         objectives=[("swipe_survive", 1, 1)],
         description=(
             "A card in your stash is plastic. It does nothing. The money on it only moves at my machines, "
             "and my machines are out there, in the city, where the shooting is. Take your own card into a "
             "raid, find an ATM, swipe something you have taken from the dead, and then do the difficult "
             "part. Come home."),
         started="Swipe it, wait for the beep. Out there, even a second at a machine is a second with your back turned.",
         success="Now you understand the arrangement. The money is only real when you are."),
    dict(key="dirty_money", band=1, lane="money", level=1, name="Dirty Money", rep=0.15, roubles=15_000, icon="shady",
         objectives=[("wash", 100_000)],
         description=(
             "The balance on your card is dirty. No trader in this city will touch it, and they are right "
             "not to. I will. Bring it to me and I will make it clean, and I will keep a share for my trouble. "
             "Wash one hundred thousand through me. Feel what my share feels like."),
         started="Come to my counter and open Services. I will take care of the rest.",
         success="Seventy thousand clean from a hundred dirty. You will learn to love that thirty percent. Everybody does."),
    dict(key="collateral", band=1, lane="hunt", level=1, name="Collateral", rep=0.15, roubles=25_000, icon="small",
         objectives=[("handover", 1, 3, False)],
         description=(
             "I am building a network. Every card that crosses my desk tells me who banked with me, where "
             "they died, and who is carrying their money now. Bring me three Minnow cards. Any source. "
             "I am not particular about how they changed hands."),
         started="Three Minnow cards. Whatever is on them.",
         success="Thank you. My records are richer for it. So, in a small way, am I."),
    dict(key="first_tab", band=1, lane="money", level=1, name="First Tab", rep=0.20, roubles=40_000, icon="payback",
         objectives=[("loan", 50_000)],
         description=(
             "Everybody in this city needs money before they have earned it. That is why I exist. Borrow from "
             "me. Fifty thousand at least. Take it into the city, live through one raid with my money in your "
             "pocket, and then pay me back. In full. You will see the due date in my message. I suggest you "
             "remember it."),
         started="The clock is counted in raids, not hours. I find it keeps people honest.",
         success="Paid in full. You would be surprised how rare that is. Or perhaps you would not."),
    dict(key="open_water", band=1, lane="card", level=9, name="Open Water", rep=0.15, roubles=50_000, icon="business",
         ordered=True, reward_card=2,
         objectives=[[("raid_repair", 1), ("swipe_repaired", 1), ("survive",)], ("wash", 200_000)],
         description=(
             "You have learned the alphabet. Now a sentence. In one raid, wake one of my dead machines, swipe "
             "a card you looted at that same machine, and walk out with your account card. Then wash two hundred thousand "
             "through me. Do that and I will move you out of the shallows. Hammerhead. A real card, for a "
             "client who can find the deep end without being thrown in."),
         started="Repair it, use it, leave. In that order, in one raid.",
         success=("Your Hammerhead card. Collect it with your reward and keep the Minnow as a souvenir; I have "
                  "closed it. Out here the water is deeper. So are the teeth.")),

    # ===================== Hammerhead band, level 9 to 16: pays 0.40 =====================
    dict(key="bigger_plastic", band=2, lane="hunt", level=9, name="Bigger Plastic", rep=0.03, roubles=120_000, icon="business",
         objectives=[("handover", 2, 2, False)],
         description=(
             "Minnow cards are for scavengers and children. The people worth robbing carry Hammerhead. "
             "Experienced operators carry them, and so do the Raiders and the bodyguards who stand "
             "around men like Reshala. Bring me two."),
         started="Two Hammerhead cards. Balance is your business, the plastic is mine.",
         success="Good. You are starting to hunt the right people."),
    dict(key="mixed_bag", band=2, lane="hunt", level=11, name="Mixed Bag", rep=0.03, roubles=100_000, icon="small",
         objectives=[("handover", 1, 4, True), ("handover", 2, 1, True)],
         description=(
             "My auditors want samples. Fresh ones, from the field, not from some trader's drawer. Four "
             "Minnow cards and a Hammerhead card, every one of them found in raid. I will know."),
         started="Found in raid. All five.",
         success="Fresh plastic. My auditors are pleased. They are rarely pleased."),
    dict(key="paper_trail", band=2, lane="hunt", level=13, name="Paper Trail", rep=0.03, roubles=120_000, icon="blood",
         objectives=[("dogtags", 5, 15, False)],
         description=(
             "Half the operators in this city owe somebody money. A dog tag tells me who stopped paying "
             "forever. Bring me five, from operators of level fifteen or above. I will close their files."),
         started="Five tags. Experienced owners only.",
         success="Five files closed. My ledger is lighter. Their families are not."),
    dict(key="clean_volume", band=2, lane="money", level=9, name="Clean Volume", rep=0.03, roubles=180_000, icon="shady",
         objectives=[("wash", 1_000_000)],
         description=(
             "Small amounts are noise. I want volume. Wash a million through me and we will both be happier "
             "people. You will be cleaner, and I will be richer."),
         started="A million. Take your time. I always do.",
         success="Volume. Now we are speaking the same language."),
    dict(key="working_credit", band=2, lane="money", level=11, name="Working Credit", rep=0.03, roubles=240_000, icon="payback",
         objectives=[("own_tier", 2), ("loan", 350_000)],
         description=(
             "A Hammerhead client borrows like an adult. Hold a Hammerhead card or better, borrow at least "
             "three hundred and fifty thousand, carry my money through one raid, and repay me in full. "
             "Pay on time and I will remember it kindly. Pay late and I will remember it too."),
         started="Credit is a tool. Use it like one.",
         success="The loan is closed. My books are tidy. I like my clients when my books are tidy."),
    dict(key="rolling_over", band=2, lane="money", level=13, name="Rolling Over", rep=0.04, roubles=200_000, icon="shady",
         ordered=True, objectives=[("borrow", 300_000), ("wash", 500_000), ("repay",)],
         description=(
             "Professionals keep two plates spinning. Borrow three hundred thousand from me. While that loan "
             "is still open, wash half a million of your own dirty money through my counter. Then close the "
             "loan. Repay before the washing is done and you start again."),
         started="Borrow first. Wash second. Repay last.",
         success="Two plates, neither broken. You are learning to juggle with knives."),
    dict(key="deep_pockets", band=2, lane="money", level=15, name="Deep Pockets", rep=0.04, roubles=300_000, icon="easy1",
         objectives=[("swipe_amount", 2_000_000)],
         description=(
             "Your card has a limit. Every card does, except mine. Swipe two million roubles into your account from cards you loot. "
             "Wash as you go, or you will run out of room long before the city runs out of money."),
         started="Two million. Mind your capacity.",
         success="A full card is a happy card. A bigger card is a happier one."),
    dict(key="two_machines", band=2, lane="field", level=9, name="Two Machines", rep=0.03, roubles=150_000, icon="easy2",
         objectives=[("swipe_survive", 2, 1)],
         description=(
             "One lucky swipe is a story. Two is a habit, and habits are what I lend against. In two "
             "separate raids, swipe a card you looted at one of my machines and walk out alive with your own card "
             "on you. Which machines is your problem."),
         started="Two raids. Two machines. Two extracts.",
         success="A route. Every serious client of mine has one."),
    dict(key="maintenance_route", band=2, lane="field", level=11, name="Maintenance Route", rep=0.03, roubles=100_000, icon="small",
         objectives=[("repair", 3)],
         description=(
             "A route is only as good as the machines on it. Repair three of my ATMs. Any map, any raid, as "
             "many trips as you like. Carry spare batteries; a Toolset lasts, batteries do not."),
         started="Three machines. Three batteries. One Toolset will do.",
         success="Three more lights on in the city. My customers thank you. They do not know your name. Good."),
    dict(key="fresh_paint", band=2, lane="field", level=13, name="Fresh Paint", rep=0.03, roubles=120_000, icon="easy2",
         objectives=[[("raid_repair", 1), ("swipe_repaired", 1), ("survive",)]],
         description=(
             "A machine you repaired is a machine you trust. Prove it. In a single raid, repair one of my ATMs, "
             "swipe a card you took off someone in that same raid at that very machine, and extract with your "
             "account card. A card you brought in from your stash does not count."),
         started="Your machine, your card, your extract. One raid.",
         success="Fixed, used and walked away from. That is ownership."),
    dict(key="night_deposit", band=2, lane="field", level=15, name="Night Deposit", rep=0.04, roubles=200_000, icon="payback",
         ordered=True, objectives=[("borrow", 200_000), [("raid_repair", 2), ("survive",)], ("repay",)],
         description=(
             "Borrow two hundred thousand. With my money still on your books, go out and repair two of my "
             "machines in a single raid, then come home with your card. Only then pay me back."),
         started="Borrow, repair two, come home, repay.",
         success="My money paid for my machines and came back to me. That is a perfect loop."),
    dict(key="into_the_deep", band=2, lane="card", level=16, name="Into the Deep", rep=0.04, roubles=500_000, icon="blood",
         ordered=True, reward_card=3,
         objectives=[("borrow", 500_000),
                     [("repair_maps", 2), ("raid_swipe", 3), ("extract_balance", 1_000_000)],
                     ("handover", 2, 1, False), ("handover", 3, 1, False),
                     ("repay",)],
         description=(
             "Tiger cards are not handed out. They are taken from the water by people who can hold their "
             "breath. Borrow half a million from me. Then, in one raid, repair my machines on two different "
             "maps, swipe three cards you looted and extract with a million on your account card. What you already carry on it counts. Bring me "
             "a Hammerhead card and a Tiger card. And close the loan. Fail any part and the deep keeps you."),
         started="Borrow first. Then the raid. Then the plastic. Then my money back.",
         success=("You surfaced. Your Tiger card. Collect it with your reward; your Hammerhead account is "
                  "closed and its balance moves to the new card the moment it is in your stash.")),

    # ======================= Tiger band, level 17 to 32: pays 1.40 =======================
    dict(key="tiger_bait", band=3, lane="hunt", level=17, name="Tiger Bait", rep=0.06, roubles=400_000, icon="blood",
         objectives=[("handover", 3, 2, False)],
         description=(
             "Tiger cards. Veterans carry them, so do Raiders, bodyguards, and now and then a boss who left "
             "his own card at home. They are not given away. Bring me two."),
         started="Two Tiger cards. I hope their owners did not suffer. Too much.",
         success="Now you are in the part of my ledger with the larger numbers."),
    dict(key="spread_bet", band=3, lane="hunt", level=20, name="Spread Bet", rep=0.07, roubles=350_000, icon="business",
         objectives=[("handover", 1, 3, False), ("handover", 2, 2, False), ("handover", 3, 1, False)],
         description=(
             "A good banker spreads his risk. Three Minnow cards, two Hammerhead cards and one Tiger. Low, "
             "middle and high. I want to see that you can hunt at every depth."),
         started="Three, two, one.",
         success="A balanced portfolio. Bloody, but balanced."),
    dict(key="bodyguard_detail", band=3, lane="hunt", level=23, name="Bodyguard Detail", rep=0.07, roubles=300_000, icon="blood",
         objectives=[("kills", 8, "Savage", BODYGUARD_ROLES, [])],
         description=(
             "The men who stand around bosses carry the best plastic and the worst manners. Kill eight boss "
             "guards. Whose guards is your choice. Their cards are your bonus."),
         started="Eight guards. Their bosses will notice. Let them.",
         success="Eight vacancies. The bosses will be hiring. I hope they ask me for a loan."),
    dict(key="debt_ledger", band=3, lane="hunt", level=26, name="Debt Ledger", rep=0.08, roubles=350_000, icon="debtor",
         objectives=[("dogtags", 8, 30, False)],
         description=(
             "Veterans borrow big and die bigger. Eight dog tags, from operators of level thirty or above. "
             "Their debts die with them. Their files die with you."),
         started="Eight tags. Veterans only.",
         success="Eight closed accounts. My auditors call it write-offs. I call it Tuesday."),
    dict(key="full_hand", band=3, lane="hunt", level=29, name="Full Hand", rep=0.09, roubles=1_000_000, icon="blood",
         objectives=[("handover", 3, 4, False), ("handover", 4, 1, False)],
         description=(
             "My network needs Tiger accounts the way a body needs blood. Bring me four Tiger cards and a "
             "Great White to top the hand. Hunt people who are worth something; you are one of them now."),
         started="Four Tiger cards and a Great White.",
         success="A full hand. My ledger is grateful. My ledger does not usually feel anything."),
    dict(key="wash_cycle", band=3, lane="money", level=17, name="Wash Cycle", rep=0.06, roubles=600_000, icon="shady",
         objectives=[("wash", 3_000_000)],
         description=(
             "At Tiger, my share is twenty percent. At Minnow it was thirty. Wash three million through me and "
             "do the arithmetic yourself. The ladder pays for itself. I designed it that way."),
         started="Three million. Watch my share shrink. Enjoy it.",
         success="Cleaner. Cheaper. And still profitable for me. Everyone wins."),
    dict(key="serious_credit", band=3, lane="money", level=20, name="Serious Credit", rep=0.07, roubles=800_000, icon="payback",
         objectives=[("own_tier", 3), ("loan", 1_000_000)],
         description=(
             "At this tier, a late payment stops being an inconvenience. Hold a Tiger card or better, borrow "
             "at least a million, carry it through a raid, and repay me in full."),
         started="A million. My courtesy has a due date.",
         success="Repaid. You are becoming the kind of client I can lend real money to."),
    dict(key="two_raid_float", band=3, lane="money", level=23, name="Two-Raid Float", rep=0.07, roubles=600_000, icon="payback",
         ordered=True, objectives=[("borrow", 1_500_000), ("loan_raids", 2), ("repay",)],
         description=(
             "Borrow a million and a half. Carry it through two raids, and survive both of them. Then repay. "
             "Mind the calendar: my patience runs out after the second raid, and my interest does not."),
         started="Two raids alive with my money. Then pay.",
         success="Two raids, one loan, no funeral. Impressive."),
    dict(key="margin_call", band=3, lane="money", level=26, name="Margin Call", rep=0.08, roubles=700_000, icon="shady",
         ordered=True, objectives=[("borrow", 1_000_000), [("extract_balance", 2_000_000)], ("wash", 2_000_000), ("repay_ontime",)],
         description=(
             "Borrowed money should make money. Borrow a million. Then extract from a raid with two million "
             "on your card, wash two million through me, and repay before the loan comes due. Late is a "
             "failure, and a failure starts over."),
         started="Borrow, earn, wash, repay. Before the due date.",
         success="You made money with my money and gave mine back on time. Bankers have been knighted for less."),
    dict(key="high_roller", band=3, lane="money", level=29, name="High Roller", rep=0.09, roubles=1_000_000, icon="easy1",
         objectives=[("extract_balance", 4_000_000)],
         description=(
             "Dirty money on a card is a promise, not a fortune. Walk out of a raid with at least four million "
             "on your account card. Not in the stash. On you, through the extract."),
         started="Four million on the card when you extract.",
         success="Four million, alive, at my counter. Now wash it before something happens to it."),
    dict(key="hot_plastic", band=3, lane="field", level=17, name="Hot Plastic", rep=0.06, roubles=250_000, icon="easy2",
         objectives=[("swipe_survive", 1, 3)],
         description=(
             "Every swipe means walking up to a lit machine in the open, with your back to the street. In a "
             "single raid, swipe three cards you looted. Then leave with your account card on you."),
         started="Three cards, one raid. Count the machines you walk up to.",
         success="You lived. Most people think the money is the hard part."),
    dict(key="grid_work", band=3, lane="field", level=20, name="Grid Work", rep=0.07, roubles=300_000, icon="small",
         # 1.2.33 (lovedoctor): a reason to visit Shoreline's only ATM (scene Shoreline_East,
         # SBG_Shoreline_East/OO/AGRO_TARK_ZONE/atm_update, world about -654, -27, -222).
         objectives=[("repair_maps", 2), ("repair_shoreline",)],
         description=(
             "My network does not stop at the edge of a map, and neither should you. In a single raid, repair "
             "one ATM on each of two different maps. The transit is your friend. Pack three batteries. "
             "And Shoreline: one machine of mine stands on that whole coast, nowhere near the resort. The "
             "people who worked the land were paid there once. Find it and wake it up, any raid you like."),
         started="Two maps, one raid, one repaired ATM on each. And the lonely one on the coast.",
         success="Two maps lit in one trip. That is how a network is built: one tired courier at a time."),
    dict(key="same_machine", band=3, lane="field", level=23, name="Same Machine", rep=0.07, roubles=400_000, icon="easy2",
         objectives=[[("raid_repair", 2), ("swipe_repaired", 2), ("survive",)]],
         description=(
             "In one raid, repair two of my machines and swipe a card you looted at each of them. The machine you woke "
             "is the machine you use. Then extract with your card."),
         started="Two machines. Wake them, use them, leave.",
         success="Two machines that know your face. Do not let that go to your head."),
    dict(key="crossing", band=3, lane="field", level=26, name="Crossing", rep=0.08, roubles=400_000, icon="easy1",
         objectives=[[("swipe_maps", 2), ("survive",)]],
         description=(
             "Swipe a looted card on one map, take a transit, and swipe another on the next. One raid, two maps, "
             "and your card through the final extract."),
         started="Swipe, transit, swipe, extract.",
         success="The border between two maps means nothing to my network. Now it means nothing to you."),
    dict(key="debtors_run", band=3, lane="field", level=29, name="Debtor's Run", rep=0.09, roubles=600_000, icon="debtor",
         ordered=True, objectives=[("borrow", 300_000), [("raid_repair", 3), ("raid_swipe", 3), ("survive",)], ("repay",)],
         description=(
             "Borrow at least three hundred thousand. With that debt over your head, repair three of my "
             "machines and swipe three cards you looted, all in a single raid, and extract with your card. Then repay."),
         started="Debt first. Then work. Then pay.",
         success="You worked off a debt in the field. My father would have liked you. He did not like anyone."),
    dict(key="apex", band=3, lane="card", level=32, name="Apex", rep=0.29, roubles=1_500_000, icon="blood",
         ordered=True, reward_card=4,
         objectives=[("borrow", 1_500_000),
                     [("repair_maps", 3), ("raid_swipe", 5), ("extract_balance", 4_500_000)],
                     ("handover", 3, 2, False), ("handover", 4, 1, False),
                     ("repay_ontime",)],
         description=(
             "Great White is not a card. It is a reputation. Borrow a million and a half. In one raid, repair "
             "my machines on three maps, swipe five cards you looted and extract with four and a half million on your account card. "
             "Bring me two Tiger cards and a Great White. Then repay before the loan comes due. All of it."),
         started="One loan, one raid, three cards, one deadline.",
         success=("The apex. Your Great White card. Collect it with your reward; your Tiger account is closed "
                  "and its balance follows you to the new card.")),

    # =================== Great White band, level 33 to 48: pays 2.55 ===================
    dict(key="white_water", band=4, lane="hunt", level=33, name="White Water", rep=0.11, roubles=1_600_000, icon="blood",
         objectives=[("handover", 4, 4, False)],
         description=(
             "Great White cards. Only the city's most dangerous operators carry them, and the bosses who "
             "keep ordinary accounts alongside their own. Bring me four."),
         started="Four Great White cards. Dangerous owners. Careful.",
         success="Great White plastic on my desk. That is a good day."),
    dict(key="shark_fin_soup", band=4, lane="hunt", level=36, name="Shark Fin Soup", rep=0.12, roubles=1_200_000, icon="business",
         objectives=[("handover", 2, 2, True), ("handover", 3, 2, True), ("handover", 4, 2, True)],
         description=(
             "A delicacy. Two Hammerhead cards, two Tiger cards, two Great White cards. All found in raid, all "
             "fresh off their owners. Nothing from a trader's drawer."),
         started="Six cards, three tiers, all found in raid.",
         success="Exquisite. I will have it framed. Then I will have it washed."),
    dict(key="boss_accounts", band=4, lane="hunt", level=39, name="Boss Accounts", rep=0.13, roubles=1_000_000, icon="blood",
         objectives=[("named_any", 2)],
         description=(
             "The cards I issued personally. You know the ones. Bring me any two of them, intact or swiped, "
             "I do not care today. I want to know you can take them at all."),
         started="Two named cards. Any two.",
         success="Two bosses who will be opening new accounts. Not with me."),
    dict(key="debt_collection", band=4, lane="hunt", level=42, name="Debt Collection", rep=0.13, roubles=800_000, icon="debtor",
         objectives=[("kills", 20, "AnyPmc", [], ATM_MAPS)],
         description=(
             "Operators keep robbing my machines. Kill twenty of them on the maps where my ATMs stand: "
             "Interchange, the Streets, Ground Zero and the Shoreline."),
         started="Twenty operators, on my turf.",
         success="My machines will be safer for a week. A week is a long time in Tarkov."),
    dict(key="last_card", band=4, lane="hunt", level=45, name="The Last Card", rep=0.15, roubles=3_000_000, icon="business",
         objectives=[("handover", 4, 3, False), ("handover", 3, 3, False)],
         description=(
             "Nothing new to teach you. Bring me three Great White cards and three Tiger cards, and show me "
             "the whole thing is a reflex now."),
         started="Three Great White, three Tiger. Show me.",
         success="Six. You do this in your sleep now. Do not do it in your sleep."),
    dict(key="laundromat", band=4, lane="money", level=33, name="Laundromat", rep=0.11, roubles=2_500_000, icon="shady",
         objectives=[("wash", 8_000_000)],
         description=(
             "Industrial washing. Eight million through my hands. At Great White my share is fifteen percent, "
             "which I consider generous. Nobody else in Tarkov considers it anything, because nobody else "
             "will do it."),
         started="Eight million.",
         success="My machines are humming. That is the sound of a well run city."),
    dict(key="whale_credit", band=4, lane="money", level=36, name="Whale Credit", rep=0.12, roubles=3_000_000, icon="payback",
         objectives=[("own_tier", 4), ("loan", 3_500_000)],
         description=(
             "Hold a Great White card or better, borrow at least three and a half million, carry it through "
             "a raid, and repay in full. Whales are not afraid of water. They respect it."),
         started="Three and a half million. Respect the water.",
         success="Repaid. In this city, that makes you a whale."),
    dict(key="deep_water", band=4, lane="money", level=39, name="Deep Water", rep=0.13, roubles=2_000_000, icon="payback",
         ordered=True, objectives=[("borrow", 6_000_000), ("loan_raids", 2), ("repay",)],
         description=(
             "Borrow six million. Survive two raids with it on my books, then repay. Six million is enough "
             "to buy a small war. Do not start one."),
         started="Six million, two raids, then pay.",
         success="Six million out and six million back, plus my interest. You have my respect. Partly."),
    dict(key="interest_free", band=4, lane="money", level=42, name="Interest Free", rep=0.13, roubles=2_000_000, icon="business",
         objectives=[("loan_cycles", 3, 5_000_000)],
         description=(
             "Punctuality at scale. Take three separate loans of at least five million and repay each of them "
             "before it comes due. One late payment and that loan does not count."),
         started="Three loans of five million. Three on-time repayments.",
         success="Three for three. My accountants are suspicious. I told them to stop."),
    dict(key="heavy_pockets", band=4, lane="money", level=45, name="Heavy Pockets", rep=0.15, roubles=3_500_000, icon="easy1",
         objectives=[("extract_balance", 8_000_000)],
         description=(
             "Eight million on your card when you extract. A Great White card barely holds it. "
             "Carry it out."),
         started="Eight million on the card at the extract.",
         success="Eight million, carried out by hand. You are a walking bank now. Walk carefully."),
    dict(key="full_swipe", band=4, lane="field", level=33, name="Full Swipe", rep=0.11, roubles=1_000_000, icon="easy2",
         objectives=[("swipe_survive", 1, 4)],
         description=(
             "Four swipes of cards you looted. One raid. Four trips to my machines with endgame money on your card while it "
             "happens. Then extract with the card on you. This is not a lesson. It is an exam."),
         started="Four cards, one raid, one extract.",
         success="Four machines in the open and you still came home. I am almost impressed."),
    dict(key="network", band=4, lane="field", level=36, name="Network", rep=0.12, roubles=600_000, icon="small",
         objectives=[("repair_maps", 3)],
         description=(
             "In one raid, repair one of my ATMs on each of three different maps. Transit from one to the next "
             "and do not go home in between."),
         started="Three maps, one raid, one repaired ATM on each.",
         success="Half the city lit in a single trip. You are not a client any more. You are infrastructure."),
    dict(key="circuit", band=4, lane="field", level=39, name="Circuit", rep=0.13, roubles=1_200_000, icon="easy2",
         objectives=[[("repair_maps", 3), ("swipe_repaired", 3), ("survive",)]],
         description=(
             "Three maps, one raid. On each map, repair one of my machines and swipe a card you looted at it. Then extract "
             "with your card from the last of them."),
         started="Repair and swipe on three maps. One raid.",
         success="A closed circuit. Current flows. Money flows. You flow."),
    dict(key="grand_tour", band=4, lane="field", level=42, name="Grand Tour", rep=0.13, roubles=1_200_000, icon="easy1",
         objectives=[[("swipe_maps", 4), ("survive",)]],
         description=(
             "Every map where I keep machines: Interchange, the Streets, Ground Zero and the Shoreline. Swipe "
             "a looted card on each of them in a single raid, using transits, and extract with your card."),
         started="Four maps, four swipes, one raid.",
         success="The grand tour. Few have taken it. Fewer have come back to tell me about it."),
    dict(key="night_bank", band=4, lane="field", level=45, name="Night Bank", rep=0.15, roubles=2_000_000, icon="debtor",
         ordered=True, objectives=[("borrow", 3_000_000), [("raid_repair", 3), ("raid_swipe", 4), ("extract_balance", 6_000_000)], ("repay",)],
         description=(
             "Borrow three million. Then, in one raid, repair three machines, swipe four cards you looted and extract with "
             "six million on your card. Then repay. A bank that never closes needs a client who never sleeps."),
         started="Borrow, then the night shift, then pay.",
         success="The night bank is open, and you are its best customer."),
    # 1.2.65 (lovedoctor: offered at 3.91 standing): locked until the standing the rest of the band pays
    # (2.60 + 1.92), shown in the game's "Task unlock requirements" like a vanilla standing gate.
    dict(key="the_wall", band=4, lane="card", level=48, name="The Wall", rep=0.63, roubles=5_000_000, icon="business",
         standing=4.52, reward_card=5, objectives=[("named_each",)],
         description=(
             "I keep a wall in my office. One frame for every card I ever issued personally, and I issued "
             "those to the most dangerous people in this city. Fill it. Every one of them, intact: if a single "
             "rouble has been swiped off a card, it is only plastic, and I do not frame plastic. All but one: the "
             "Lighthouse frame stays empty. I have an arrangement with the man on the island. Do this, and "
             "I will give you the card nobody gets. Megalodon."),
         started="Every frame. Every name. Intact, and taken out there by your own hand: I do not frame what was bought.",
         success=("The wall is complete. Your Megalodon card. A hundred million on the card, a hundred million "
                  "of credit, and my lowest rates. There is nothing above you now. Not even me.")),
]

# ---------------------------------------------------------------------------
# Proof of Loyalty: five quests in order, offered when a Hammerhead or better account card is
# lost or destroyed. No card is needed for any of them. The last one returns a card one tier
# below the lost one; the lost tier can then be bought back (Ledger 1.2.0, lovedoctor 2026-12-05).
# ---------------------------------------------------------------------------
PROOF_ICON = "debtor"

# 1.2.1 (lovedoctor): the chain scales with the card that was lost. One chain per tier that can
# start it (Hammerhead and up); the server shows only the chain for the player's lost tier.
# Its hand-ins are looted cards one tier below the lost card ("high") and one below that ("mid").
PROOF_TIERS = [2, 3, 4, 5]
_TIER_WORD = {1: "Minnow", 2: "Hammerhead", 3: "Tiger", 4: "Great White"}
_COUNT_WORD = {1: "one", 2: "two", 3: "three", 4: "four", 5: "five"}
_ROUBLES_WORD = {250_000: "a quarter of a million", 500_000: "half a million", 1_000_000: "a million",
                 2_000_000: "two million", 4_000_000: "four million"}


def _cards(spec):
    """[(tier, count)] merged by tier -> (objectives, text)."""
    merged = {}
    for tier, count in spec:
        merged[tier] = merged.get(tier, 0) + count
    parts = sorted(merged.items(), key=lambda kv: -kv[0])
    objectives = [("handover", t, n, False) for t, n in parts]
    words = [f"{'a' if n == 1 else _COUNT_WORD[n]} {_TIER_WORD[t]} card{'s' if n > 1 else ''}" for t, n in parts]
    # The roubles follow with "and", so the cards are a comma list.
    return objectives, ", ".join(words)


def proof_chain(lost):
    high = min(4, lost - 1)
    mid = max(1, high - 1)
    stmt_rub = {2: 250_000, 3: 500_000, 4: 1_000_000, 5: 2_000_000}[lost]
    rest_rub = {2: 500_000, 3: 1_000_000, 4: 2_000_000, 5: 4_000_000}[lost]
    tag_level = {2: 10, 3: 20, 4: 30, 5: 40}[lost]
    stmt_obj, stmt_text = _cards([(mid, 3), (high, 2)])
    rest_obj, rest_text = _cards([(high, 1), (mid, 2)])
    chain = [dict(base, key=f"pol{lost}_{base['key'][4:]}") for base in PROOF_COMMON]
    chain[0].update(
        objectives=stmt_obj + [("roubles", stmt_rub)],
        description=(
            "You lost my card. Cards do not get lost; they get taken, and whoever took it now knows my "
            f"account numbers. Before we speak of a new one, settle the statement: {stmt_text} and "
            f"{_ROUBLES_WORD[stmt_rub]} roubles. Clean ones."),
        started=f"{stmt_text[0].upper()}{stmt_text[1:]}, {_ROUBLES_WORD[stmt_rub]} roubles. Then we talk.")
    chain[3].update(
        objectives=[("dogtags", 8, tag_level, False)],
        description=(
            "Somebody out there has my card numbers. I will never know who. So I will settle for everyone "
            f"likely. Eight dog tags from operators of level {tag_level} or above."),
        started=f"Eight tags. Level {tag_level} or above.")
    chain[4].update(
        objectives=rest_obj + [("roubles", rest_rub)],
        description=(
            f"The last payment. {rest_text[0].upper()}{rest_text[1:]} and {_ROUBLES_WORD[rest_rub]} roubles. "
            "Then I will issue you a card again. Not the one you lost; you have not earned that back yet. "
            "One step below it."),
        started=f"{rest_text[0].upper()}{rest_text[1:]}, {_ROUBLES_WORD[rest_rub]} roubles. Then your card.")
    return chain


# Keys of the 1.2.0 chain (one for every tier), retired in 1.2.1.
PROOF_RETIRED = ["pol_statement", "pol_night_shift", "pol_clean_hands", "pol_bad_debts", "pol_restitution"]

PROOF_COMMON = [
    dict(key="pol_statement", name="Proof of Loyalty: Statement of Account", roubles=0,
         objectives=[], description="", started="",
         success="The statement is settled. The conversation is not."),
    dict(key="pol_night_shift", name="Proof of Loyalty: Night Shift", roubles=0,
         objectives=[[("raid_repair", 6), ("repair_maps", 3), ("survive_nocard",)]],
         description=(
             "No card, no swipes. You can still work. In a single raid, repair six of my machines across three "
             "different maps, and come home alive. Bring a bag of batteries."),
         started="Six machines, three maps, one raid.",
         success="Six machines lit by a man without an account. Remarkable. Humbling, I hope."),
    dict(key="pol_clean_hands", name="Proof of Loyalty: Clean Hands", roubles=0,
         objectives=[("survive_streak", 5)],
         description=(
             "Five raids in a row. Extract from every one of them. Die once and you start again. I want to "
             "see that the next card I give you will come home."),
         started="Five extracts in a row.",
         success="Five times out, five times back. Perhaps you can keep something after all."),
    dict(key="pol_bad_debts", name="Proof of Loyalty: Bad Debts", roubles=0,
         objectives=[], description="", started="",
         success="Eight suspects. One of them was probably guilty. Statistically."),
    dict(key="pol_restitution", name="Proof of Loyalty: Restitution", roubles=0,
         objectives=[], description="", started="",
         success=("Restitution accepted. Your new card is with your reward, one tier below the one you lost. "
                  "If you want your old tier back, my counter sells it. The price depends on how you "
                  "stand with me.")),
]

# ---------------------------------------------------------------------------
# Dailies and weeklies (1.2.0). Each period a player is offered daily_count dailies and
# weekly_count weeklies, drawn from the ones that fit their account tier. Standing from them is
# goodwill: it only counts up to the earned standing plus goodwill_buffer (see ECONOMY).
# min/max: the account tiers the task is offered at.
# ---------------------------------------------------------------------------
REPEATABLE_ICON = {"daily": "small", "weekly": "business"}
# 1.2.31 (lovedoctor): one daily and one weekly at a time, each on its own timer (24 hours, 7 days)
# from when it was handed out. "cat" is the kind of job: the next task on a board is never the
# same kind as the one before it, so the board rotates through repairs, laundering, loans,
# swipes... The longer, multi-raid jobs are weeklies only. Names say what the task asks for.
REPEATABLES = [
    dict(key="d_small_change", kind="daily", cat="swipe", min=1, max=5, name="Swipe Twice and Extract", roubles=60_000,
         objectives=[[("raid_swipe", 2), ("survive",)]],
         description="Two swipes in one raid, cards you took in that raid, and your card home. A small favour for a small fee."),
    dict(key="d_lights_on", kind="daily", cat="repair", min=1, max=5, name="Repair Two ATMs", roubles=50_000,
         objectives=[("repair", 2)],
         description="Two of my machines went dark again overnight. Repair two ATMs."),
    dict(key="d_tags", kind="daily", cat="tags", min=1, max=5, name="Hand Over Three PMC Dog Tags", roubles=60_000,
         objectives=[("dogtags", 3, 1, False)],
         description="Three PMC dog tags. Any level. I have files to close."),
    dict(key="d_wash_1", kind="daily", cat="wash", min=1, max=2, name="Launder 150,000 Roubles", roubles=40_000,
         objectives=[("wash", 150_000)], description="Take cards off the dead, swipe them, and wash a hundred and fifty thousand of it through me today. Money already on your card does not count."),
    dict(key="d_wash_3", kind="daily", cat="wash", min=3, max=3, name="Launder 500,000 Roubles", roubles=120_000,
         objectives=[("wash", 500_000)], description="Take cards off the dead, swipe them, and wash half a million of it through me today. Money already on your card does not count."),
    dict(key="d_wash_4", kind="daily", cat="wash", min=4, max=5, name="Launder 1,000,000 Roubles", roubles=300_000,
         objectives=[("wash", 1_000_000)], description="Take cards off the dead, swipe them, and wash a million of it through me today. Money already on your card does not count."),
    dict(key="d_cards_1", kind="daily", cat="cards", min=1, max=2, name="Hand Over Two Minnow Cards", roubles=40_000,
         objectives=[("handover", 1, 2, False)], description="Two Minnow cards for my records."),
    dict(key="d_cards_3", kind="daily", cat="cards", min=3, max=3, name="Hand Over a Hammerhead Card", roubles=100_000,
         objectives=[("handover", 2, 1, False)], description="A Hammerhead card for my records."),
    dict(key="d_cards_4", kind="daily", cat="cards", min=4, max=5, name="Hand Over a Tiger Card", roubles=250_000,
         objectives=[("handover", 3, 1, False)], description="A Tiger card for my records."),
    dict(key="d_loan_1", kind="daily", cat="loan", min=1, max=2, name="Borrow 100,000, Raid, Repay", roubles=40_000,
         objectives=[("loan", 100_000)], description="Borrow a hundred thousand, carry it through a raid, repay it."),
    dict(key="d_loan_3", kind="daily", cat="loan", min=3, max=3, name="Borrow 500,000, Raid, Repay", roubles=120_000,
         objectives=[("loan", 500_000)], description="Borrow half a million, carry it through a raid, repay it."),
    dict(key="d_loan_4", kind="daily", cat="loan", min=4, max=5, name="Borrow 2,000,000, Raid, Repay", roubles=350_000,
         objectives=[("loan", 2_000_000)], description="Borrow two million, carry it through a raid, repay it."),
    dict(key="d_borrowed_time_1", kind="daily", cat="loan", min=1, max=2, name="Survive a Raid on Borrowed Money", roubles=50_000,
         ordered=True, objectives=[("borrow", 100_000), ("loan_raids", 1), ("repay",)],
         description="Borrow a hundred thousand, take it into a raid and come back out alive, then repay it."),
    dict(key="d_borrowed_time_3", kind="daily", cat="loan", min=3, max=3, name="Survive a Raid on Borrowed Money", roubles=150_000,
         ordered=True, objectives=[("borrow", 500_000), ("loan_raids", 1), ("repay",)],
         description="Borrow half a million, take it into a raid and come back out alive, then repay it."),
    dict(key="d_borrowed_time_4", kind="daily", cat="loan", min=4, max=5, name="Survive a Raid on Borrowed Money", roubles=400_000,
         ordered=True, objectives=[("borrow", 2_000_000), ("loan_raids", 1), ("repay",)],
         description="Borrow two million, take it into a raid and come back out alive, then repay it."),
    # 1.2.42 (lovedoctor's sixth playtest: a weekly was done in one evening): weeklies are a week's
    # work, never fail, and pay items and XP only (no standing). Roughly two to three times the
    # 1.2.31 sizes; the repair weekly wants 3 repairs on each of 3 maps.
    dict(key="w_route", kind="weekly", cat="route", min=1, max=5, name="Keep the Network Running", roubles=250_000,
         objectives=[("repair_maps", 2), ("swipe_maps", 2), ("repair", 6)],
         description=("Use the transits: in one raid, repair an ATM on each of two maps; in one raid, swipe looted cards "
                      "at ATMs on two maps. Over the week, six repairs in all.")),
    dict(key="w_field_service", kind="weekly", cat="field", min=1, max=5, name="Repair 3 ATMs on Each of 3 Maps", roubles=200_000,
         objectives=[("repair_maps_total", 3, 3)],
         description=("Three of my machines on each of three different maps, repaired this week. Shoreline has only "
                      "the one, so look elsewhere. Take as many raids as you need.")),
    dict(key="w_streak", kind="weekly", cat="streak", min=1, max=5, name="Extract Eight Raids in a Row", roubles=250_000,
         objectives=[("survive_streak", 8)], description="Extract from eight raids in a row without taking on new debt. A death starts the count again."),
    dict(key="w_bounty", kind="weekly", cat="kills", min=1, max=5, name="Kill 40 PMCs on ATM Maps", roubles=400_000,
         objectives=[("kills", 40, "AnyPmc", [], ATM_MAPS)], description="Kill forty operators on the maps where my ATMs stand."),
    dict(key="w_wash_1", kind="weekly", cat="wash", min=1, max=2, name="Launder 1,500,000 Roubles", roubles=150_000,
         objectives=[("wash", 1_500_000)], description="Take cards off the dead, swipe them, and wash a million and a half of it through me this week. Money already on your card does not count."),
    dict(key="w_wash_3", kind="weekly", cat="wash", min=3, max=3, name="Launder 5,000,000 Roubles", roubles=500_000,
         objectives=[("wash", 5_000_000)], description="Take cards off the dead, swipe them, and wash five million of it through me this week. Money already on your card does not count."),
    dict(key="w_wash_4", kind="weekly", cat="wash", min=4, max=5, name="Launder 12,000,000 Roubles", roubles=1_200_000,
         objectives=[("wash", 12_000_000)], description="Take cards off the dead, swipe them, and wash twelve million of it through me this week. Money already on your card does not count."),
    dict(key="w_cards_1", kind="weekly", cat="cards", min=1, max=2, name="Hand Over Eight Minnow and Three Hammerhead", roubles=200_000,
         objectives=[("handover", 1, 8, False), ("handover", 2, 3, False)], description="Eight Minnow cards and three Hammerhead cards this week."),
    dict(key="w_cards_3", kind="weekly", cat="cards", min=3, max=3, name="Hand Over Four Tiger and Three Hammerhead", roubles=600_000,
         objectives=[("handover", 3, 4, False), ("handover", 2, 3, False)], description="Four Tiger cards and three Hammerhead cards this week."),
    dict(key="w_cards_4", kind="weekly", cat="cards", min=4, max=5, name="Hand Over Three Great White and Four Tiger", roubles=1_500_000,
         objectives=[("handover", 4, 3, False), ("handover", 3, 4, False)], description="Three Great White cards and four Tiger cards this week."),
]

# 1.2.42 (lovedoctor's sixth playtest): item rewards for dailies and weeklies, on top of their XP, like
# the main line's (REWARD_ITEMS below). Dailies pay a small kit by the tier they are offered at;
# weeklies pay what a week's work is worth. Names are keys of _I. No roubles.
REPEATABLE_REWARDS = {
    "d_small_change": [("ifak", 1), ("bt30", 1)],
    "d_lights_on": [("ifak", 1), ("bs30", 1)],
    "d_tags": [("afak", 1)],
    "d_wash_1": [("ifak", 1)], "d_wash_3": [("surv12", 1)], "d_wash_4": [("sj6", 2)],
    "d_cards_1": [("morphine", 1), ("ifak", 1)], "d_cards_3": [("zagustin", 1)], "d_cards_4": [("sj6", 1), ("zagustin", 1)],
    "d_loan_1": [("ifak", 1)], "d_loan_3": [("cms", 1), ("afak", 1)], "d_loan_4": [("zagustin", 2)],
    "d_borrowed_time_1": [("bs30", 1)], "d_borrowed_time_3": [("m855a1_50", 1)], "d_borrowed_time_4": [("m995_50", 1)],
    "w_route": [("tetriz", 1), ("m855a1_50", 2)],
    "w_field_service": [("gpu", 1), ("defib", 1)],
    "w_streak": [("surv12", 1), ("trimadol", 2)],
    "w_bounty": [("m995_100", 1), ("igolnik30", 2)],
    "w_wash_1": [("roler", 1), ("afak", 2)], "w_wash_3": [("intel", 1), ("milflash", 1)], "w_wash_4": [("moonshine", 1), ("water", 1), ("gigabeef", 1), ("baguette", 1)],
    "w_cards_1": [("ssd", 1), ("afak", 2)], "w_cards_3": [("virtex", 1), ("zagustin", 2)], "w_cards_4": [("ledx", 1), ("gpu", 1)],
}
# ---------------------------------------------------------------------------
# Barters (1.2.0). Akula pays for gear in looted cards. Loyalty level = his standing gate.
# cost: [(card tier, count)]; "min" = the balance each of those cards must still carry
# (the server picks qualifying cards from the stash). limit = per restock, None = unlimited.
# Items with a default preset (weapons, armour) are sold assembled.
# ---------------------------------------------------------------------------
# 1.2.33 (lovedoctor's third playtest): with cards far commoner, the big items cost more and mix tiers
# (several Minnows with Hammerheads, Great Whites at loyalty 3). The best few also take a
# "boss tribute": the spent plastic of one named boss card (("named", key) = its swiped version),
# so boss hunting is the way to them. 1.2.34 (lovedoctor: any boss): ("seal", n) = n tribute seals,
# which Akula strikes from any boss's swiped card (SEAL), so the barter screen can take any boss.
# 1.2.34 (lovedoctor): the tribute seal. Akula takes one swiped (drained) named boss card at his
# counter and stamps the dead account closed; the big barters ask for seals. One barter per boss
# turns its drained card into a seal, so any boss pays. Zryachiy's card stays out.
SEAL = dict(
    name="AKULA FINANCIAL tribute seal", short="Seal", price=150_000, ll=1,
    prefab="assets/content/items/barter/item_barter_valuable_elibadge/item_barter_valuable_elibadge.bundle",
    description=("Akula's closing seal, struck when one of his personal accounts dies with its holder. He trades "
                 "it for the spent plastic of any boss card, and asks for it back when he sells the things he "
                 "does not show to everyone. It proves you were there when the account closed."))

# 1.2.47 (lovedoctor, Test 7): the top of the counter (Altyn, FLIR, GPNVG, the big cases, the LL4 guns
# and armour: things the other traders sell only at LL4 or never) always asks for a tribute seal and
# several cards that still carry a large balance (the first cost entry: Tiger 400k+, Great White
# 800k-1M). generate.py checks it. The LL2 magazine case and the LL4 bitcoin went: the quest-unlocked
# versions (Into the Deep, Laundromat) are the only ones now.
BARTERS = [
    # ---- loyalty 1: Minnow cards ----
    dict(key="key_tool",  tpl="59fafd4b86f7745ca07e1232", ll=1, cost=[(1, 5)], limit=2),
    dict(key="salewa",    tpl="544fb45d4bdc2dee738b4568", ll=1, cost=[(1, 1)], limit=5),
    dict(key="propital",  tpl="5c0e530286f7747fa1419862", ll=1, cost=[(1, 2)], min=30_000, limit=3),
    dict(key="ak74n",     tpl="5644bd2b4bdc2d3b4c8b4572", ll=1, cost=[(1, 3)], limit=2),
    dict(key="docs_case", tpl="590c60fc86f77412b13fddcf", ll=1, cost=[(1, 6)], limit=1),
    # ---- loyalty 2: Hammerhead cards ----
    dict(key="grizzly",   tpl="590c657e86f77412b013051d", ll=2, cost=[(2, 1), (1, 2)], limit=3),
    dict(key="ammo_case", tpl="5aafbde786f774389d0cbc0f", ll=2, cost=[(2, 3), (1, 4)], limit=1),
    dict(key="mcx",       tpl="5fbcc1d9016cce60e8341ab3", ll=2, cost=[(2, 3), (1, 3)], limit=2),
    dict(key="med_case",  tpl="5aafbcd986f7745e590fff23", ll=2, cost=[(2, 4), (1, 4)], limit=1),
    # ---- loyalty 3: Tiger cards ----
    dict(key="etg",       tpl="5c0e534186f7747fa1419867", ll=3, cost=[(3, 1), (2, 1)], limit=3),
    dict(key="labs",      tpl="5c94bbff86f7747ee735c08f", ll=3, cost=[(3, 2)], min=400_000, limit=2),
    # 1.2.60 (lovedoctor, final test): Altyn's Tigers 400k+ -> 800k+; the money case, injector case and
    # ASh-12 drop their seals (more Tigers instead); Spear 1 seal and 4 Tigers; Mk-18 2 seals and a
    # Great White 2M+; Zabralo 2 seals and a Great White 1.5M+. "min" is the first cost entry's floor.
    dict(key="altyn",     tpl="5aa7e276e5b5b000171d0647", ll=3, cost=[(3, 2), (2, 2), ("seal", 1)], min=800_000, limit=1),
    dict(key="gpnvg",     tpl="5c0558060db834001b735271", ll=3, cost=[(3, 2), (2, 3), (1, 4), ("seal", 1)], min=400_000, limit=1),
    dict(key="flir",      tpl="5d1b5e94d7ad1a2b865a96b0", ll=3, cost=[(3, 3), (4, 1), ("seal", 1)], min=400_000, limit=1),
    dict(key="money_case", tpl="59fb016586f7746d0d4b423a", ll=3, cost=[(3, 3), (2, 3), (1, 5)], min=400_000, limit=1),
    dict(key="weapon_case", tpl="59fb023c86f7746d0d4b423c", ll=3, cost=[(3, 3), (4, 1), (2, 3), ("seal", 1)], min=400_000, limit=1),
    dict(key="item_case", tpl="59fb042886f7746c5005a7b2", ll=3, cost=[(3, 4), (4, 1), ("seal", 1)], min=400_000, limit=1),
    # ---- loyalty 4: Great White cards ----
    dict(key="injector_case", tpl="619cbf7d23893217ec30b689", ll=4, cost=[(4, 2), (3, 3)], min=800_000, limit=1),
    dict(key="ash12",     tpl="5cadfbf7ae92152ac412eeef", ll=4, cost=[(4, 2), (3, 3)], min=800_000, limit=1),
    dict(key="zabralo",   tpl="545cdb794bdc2d3a198b456a", ll=4, cost=[(4, 2), (3, 2), ("seal", 2)], min=1_500_000, limit=1),
    dict(key="spear",     tpl="65290f395ae2ae97b80fdf2d", ll=4, cost=[(4, 2), (3, 4), ("seal", 1)], min=800_000, limit=1),
    dict(key="mk18",      tpl="5fc22d7c187fea44d52eda44", ll=4, cost=[(4, 3), ("seal", 2)], min=2_000_000, limit=1),
    dict(key="thicc_weapon", tpl="5b6d9ce188a4501afc1b2b25", ll=4, cost=[(4, 3), (3, 2), ("seal", 3)], min=1_000_000, limit=1),
    dict(key="thicc_item", tpl="5c0a840b86f7742ffa4f2482", ll=4, cost=[(4, 3), (3, 2), ("seal", 2)], min=1_000_000, limit=1),
]

# ---------------------------------------------------------------------------
# 1.2.34 (lovedoctor): barters a hard quest opens for good, at ANY loyalty level. Akula's private
# stock, for clients who did him a hard favour. Expensive on purpose: a loyalty-1 client sees
# them too, so the price is the gate. One per restock. ("item", tpl, n) = n of a vanilla item.
# "min" is the balance each card of the FIRST cost entry must still carry.
# ---------------------------------------------------------------------------
LEDX = "5c0530ee86f774697952d952"
GPU = "57347ca924597744596b4e71"
VIRTEX = "5c05308086f7746b2101e90b"
UNLOCK_BARTERS = [
    # Into the Deep: "my courier's spare case".
    dict(key="u_mag_case",   quest="into_the_deep", tpl="5c127c4486f7745625356c13",
         cost=[(3, 2), (2, 4), (1, 6)], min=400_000, limit=1),
    # High Roller: "a holder for the cards that open doors".
    dict(key="u_keycard_holder", quest="high_roller", tpl="619cbf9e0a7c3a1a2731940a",
         cost=[(3, 4), (2, 4)], min=600_000, limit=1),
    # Apex: "Labs access, by arrangement": the blue keycard.
    dict(key="u_blue_keycard", quest="apex", tpl="5c1d0c5f86f7744bb2683cf0",
         cost=[(4, 2), (3, 3), ("item", GPU, 2)], min=800_000, limit=1),
    # Laundromat: "clean money that never touches a bank".
    dict(key="u_bitcoin",    quest="laundromat", tpl="59faff1d86f7746c51718c9c",
         cost=[(4, 2), (3, 2)], min=1_500_000, limit=1),
    # Heavy Pockets: "armoured transport": IOTV Gen4, full protection kit.
    dict(key="u_iotv",       quest="heavy_pockets", tpl="5b44cd8b86f774503d30cba2",
         cost=[(4, 3), (3, 3), ("seal", 1)], min=800_000, limit=1),
    # Full Swipe: "night work": T-7 thermal goggles.
    dict(key="u_t7",         quest="full_swipe", tpl="5c110624d174af029e69734c",
         cost=[(4, 4), ("seal", 2), ("item", VIRTEX, 2)], min=1_000_000, limit=1),
    # Grand Tour: "a room nobody rents": the Dorm 314 marked key.
    dict(key="u_dorm314",    quest="grand_tour", tpl="5780cf7f2459777de4559322",
         cost=[(4, 3), (3, 4), ("seal", 2)], min=1_000_000, limit=1),
    # The Last Card: "what the Scavs never found".
    dict(key="u_lucky_box",  quest="last_card", tpl="5b7c710788a4506dec015957",
         cost=[(4, 3), (3, 3), (2, 4)], min=800_000, limit=1),
    # Night Bank: "the vault key": the red Labs keycard.
    dict(key="u_red_keycard", quest="night_bank", tpl="5c1d0efb86f7744baf2e7b7b",
         cost=[(4, 4), ("seal", 3), ("item", LEDX, 1)], min=1_000_000, limit=1),
    # The Wall: "the room behind the wall": the Mysterious room marked key.
    dict(key="u_mystery_key", quest="the_wall", tpl="64ccc25f95763a1ae376e447",
         cost=[(4, 4), ("seal", 4)], min=1_500_000, limit=1),
]

# ---------------------------------------------------------------------------
# 1.2.34 (lovedoctor): item rewards, like other traders' quests. They grow with the band and with how
# hard the quest is (tools/balance_sim.py: one-raid odds, kill and card counts). Weapons and armour
# come assembled (their default preset, plates included). (tpl, count) per quest.
# ---------------------------------------------------------------------------
_I = dict(
    salewa="544fb45d4bdc2dee738b4568", ifak="590c678286f77426c9660122", afak="60098ad7c2240c0fe85c570a",
    grizzly="590c657e86f77412b013051d", surv12="5d02797c86f774203f38e30a", cms="5d02778e86f774203e7dedbe",
    propital="5c0e530286f7747fa1419862", etg="5c0e534186f7747fa1419867", sj6="5c0e531d86f7747fa23f4d42",
    zagustin="5c0e533786f7747fa23f4d47", morphine="544fb3f34bdc2d03748b456a", trimadol="637b620db7afa97bfc3d7009",
    obdolbos2="637b60c3b7afa97bfc3d7001",
    bt30="57372c89245977685d4159b1", bs30="57372bd3245977670b7cd243", m855a1_50="657024e3c5d7d4cb4d07856a",
    m995_50="657024f01419851aef03e715", m995_100="6570265f1419851aef03e739", m61_20="6570254fcfc010a0f5006a22",
    igolnik30="5c1262a286f7743f8a69aab2",
    ledx=LEDX, gpu=GPU, bitcoin="59faff1d86f7746c51718c9c", redrebel="5c0126f40db834002a125382",
    tetriz="5c12620d86f7743f8b198b72", roler="59faf7ca86f7740dbe19f6c2", intel="5c12613b86f7743bbe2c3f76",
    virtex=VIRTEX, defib="5c052e6986f7746b207bc3c9", ophth="5af0534a86f7743b6f354284",
    moonshine="5d1b376e86f774252519444e", ssd="590c392f86f77444754deb29", milflash="62a0a16d0b9d3c46de5b6e97",
    powerfilter="5d0378d486f77420421a5ff4",
    # 1.2.60 (lovedoctor): high-tier food in place of some LEDX.
    water="5d1b33a686f7742523398398", beef_large="57347da92459774491567cf5",
    # 1.2.61 (lovedoctor): WTT-ContentBackport's GigaBeef and French bakery baguette; Akula now requires
    # that mod (ModMetadata.ModDependencies, com.wtt.contentbackport ~2.0.0).
    gigabeef="6a3532423ec9d7082a05d430", baguette="6a35322b81d315afe1018ef3",
    red="5c1d0efb86f7744baf2e7b7b", blue="5c1d0c5f86f7744bb2683cf0", labs="5c94bbff86f7747ee735c08f",
    dorm314="5780cf7f2459777de4559322", kiba="5ad5d7d286f77450166e0a89", tarbank="64ccc2111779ad6ba200a139",
    resort_blue="5eff09cd30a7dc22fd1ddfed", rbbk="5d80c60f86f77440373c4ece",
    ammo_case="5aafbde786f774389d0cbc0f", mag_case="5c127c4486f7745625356c13", keycard_holder="619cbf9e0a7c3a1a2731940a",
    holodilnick="5c093db286f7740a1b2617e3", lucky="5b7c710788a4506dec015957", medcase="5aafbcd986f7745e590fff23",
    # assembled (default preset)
    korund="5f5f41476bdad616ad46d631", rsass="5a367e5dc4a282000e49738f", sr25="5df8ce05b11454561e39243b",
    val="57c44b372459772d2b39b8ce", redut="5ca21c6986f77479963115a7", slick="5e4abb5086f77406975c9342",
    altyn="5aa7e276e5b5b000171d0647", killa_armor="5c0e541586f7747fa54205c9",
    comtac6="66b5f6985891c84aab75ca76",
)
REWARD_ITEMS = {
    # Minnow: the basics.
    "first_account": [("ifak", 1)], "out_of_order": [("bt30", 1)], "swipe_right": [("ifak", 1)],
    "dirty_money": [("morphine", 1)], "collateral": [("bt30", 2)], "first_tab": [("afak", 1)],
    "open_water": [("surv12", 1), ("zagustin", 1)],
    # Hammerhead.
    "bigger_plastic": [("bs30", 2)], "mixed_bag": [("sj6", 1), ("afak", 2)],
    "paper_trail": [("igolnik30", 2), ("zagustin", 2)], "clean_volume": [("roler", 1)],
    "working_credit": [("cms", 1), ("zagustin", 1)], "rolling_over": [("ssd", 1)],
    "deep_pockets": [("tarbank", 1), ("m855a1_50", 2)], "two_machines": [("powerfilter", 1)],
    "maintenance_route": [("bs30", 3)], "fresh_paint": [("surv12", 1)], "night_deposit": [("kiba", 1)],
    "into_the_deep": [("holodilnick", 1), ("sj6", 2), ("slick", 1)],
    # Tiger.
    "tiger_bait": [("m995_50", 2)], "spread_bet": [("tetriz", 1), ("sj6", 2)],
    "bodyguard_detail": [("korund", 1), ("igolnik30", 4)], "debt_ledger": [("val", 1), ("trimadol", 2)],
    "full_hand": [("gpu", 1), ("intel", 1)], "wash_cycle": [("milflash", 2), ("roler", 1)],
    "serious_credit": [("surv12", 2)], "two_raid_float": [("intel", 1)], "margin_call": [("gpu", 1), ("milflash", 1)],
    "high_roller": [("gpu", 2)], "hot_plastic": [("m995_100", 1), ("obdolbos2", 2)],
    "grid_work": [("defib", 1), ("virtex", 1)], "same_machine": [("resort_blue", 1), ("m61_20", 3)],
    "crossing": [("slick", 1)], "debtors_run": [("sr25", 1), ("m61_20", 3)],
    "apex": [("ledx", 1), ("virtex", 1), ("redut", 1)],
    # Great White.
    "white_water": [("m995_100", 2), ("sj6", 3)], "shark_fin_soup": [("ledx", 1), ("gpu", 2)],
    "boss_accounts": [("killa_armor", 1), ("holodilnick", 1)], "debt_collection": [("rsass", 1), ("m61_20", 5)],
    # 1.2.60 (lovedoctor: about 25% fewer LEDX): 12 LEDX across the line and the weeklies -> 9; Last
    # Card, Night Bank and the big laundering weekly pay food instead.
    "last_card": [("ledx", 1), ("moonshine", 1), ("baguette", 2)], "laundromat": [("ledx", 1)], "whale_credit": [("moonshine", 2)],
    "deep_water": [("surv12", 2), ("defib", 1)], "interest_free": [("gpu", 2)],
    "heavy_pockets": [("redrebel", 1), ("gpu", 2)], "full_swipe": [("comtac6", 1), ("ledx", 1)],
    "network": [("virtex", 2)], "circuit": [("ophth", 1), ("defib", 1)], "grand_tour": [("rbbk", 1)],
    "night_bank": [("ledx", 1), ("gigabeef", 2), ("water", 1)],
    "the_wall": [("redrebel", 1), ("ledx", 2)],
}

# ---------------------------------------------------------------------------
# Akula's messages (trader chat). {placeholders} are filled server side.
# ---------------------------------------------------------------------------
MESSAGES = {
    "loan_taken": ("Your loan of {amount} roubles is on my books at {rate}% per raid. It is due after raid "
                   "{due}. That is {due} raids from now, survived or not. I trust that will not be a problem."),
    "loan_reminder": ("A reminder, between friends. Your loan is due after your next raid. Interest is already "
                      "running. Outstanding: {owed} roubles."),
    "loan_warning": "Your loan is due now. Outstanding: {owed} roubles. Pay before your next raid.",
    "loan_overdue": ("You missed the due date. My standing with you has dropped, and your rate is now "
                     "{rate}% per raid. Outstanding: {owed} roubles. Pay at least the interest and we can "
                     "talk again."),
    "loan_collectors": ("Another raid, another missed payment. Your standing has dropped again. I am preparing "
                        "the boys. Outstanding: {owed} roubles."),
    "loan_boys": ("I am done waiting. The boys are hunting you, and they will keep hunting you every raid until "
                  "I am paid. The interest no longer stops climbing. Outstanding: {owed} roubles."),
    "card_lost_pol": ("Your {tier} card did not come home. Neither did the {balance} roubles on it. My standing "
                      "with you has dropped. There will be no replacement until you prove yourself again; my "
                      "terms are with my other tasks."),
    "card_lost_pol_empty": ("Your {tier} card did not come home. My standing with you has dropped. There will be "
                            "no replacement until you prove yourself again; my terms are with my other tasks."),
    # 1.2.54: the transit's delivery lost the personal card; Akula sends the account a new one.
    "transit_card": ("The courier lost your {tier} card between maps. Not your fault, and not your money: the "
                     "account is intact. A new card, with this message."),
    "pol_card": ("As promised. A {tier} card, with this message. When you want your {owned} account back, my "
                 "counter will sell it to you."),
    "loan_locked": ("Your account is locked. Every one of my machines will decline you. I have sent you "
                    "something to read. Outstanding: {owed} roubles."),
    "loan_repaid": "Your loan is closed. My books are tidy again.",
    "loan_repaid_bonus": "Your loan is closed, and before the due date. I notice these things.",
    "good_faith": ("Payment received. It covers what you owed in interest, so I have reset your clock to the "
                   "due date and restored the normal rate. Outstanding: {owed} roubles. Do not make me regret it."),
    "unlocked": "Your account is unlocked. Use it more carefully than last time.",
    "pol_offered": ("There is one way back. I have written it down for you. You will find it with my other "
                    "tasks. It expires in {deadline} raids."),
    "pol_failed": ("Your time is up. I have seized your card and the balance on it as settlement. The debt is "
                   "written off. Your standing is not."),
    "card_lost": ("Your account card did not come home. Neither did the {balance} roubles on it, nor a little "
                  "of my good opinion of you. I am delighted to sell you a replacement."),
    "card_lost_empty": ("Your account card did not come home, and a little of my good opinion of you went with it. "
                        "I am delighted to sell you a replacement."),
    "collection_set": ("The wall is complete. Every frame, every name. For this, my gratitude, and the "
                       "next wall is already empty. Bring me another set."),
    "collection_set_first": ("The wall is complete. Every frame, every name. For this, my gratitude and a "
                             "permanent increase to your credit limit. The next wall is already empty."),
    "tier_upgraded": "Your account has been moved to {tier}. Your balance moved with it. Everything does, eventually.",
    # 1.2.36: a band's card quest takes the old cards back in the same hand-in.
    "tier_issued": ("Your account has been moved to {tier}. Your old card is mine again; the new one comes with "
                    "the job's pay, and your balance moves onto it the moment it is in your hands."),
}

# ---------------------------------------------------------------------------
# UI strings (client), localized through the game's own locale tables.
# ---------------------------------------------------------------------------
UI = {
    # world interaction
    "akula_atm_header": "AKULA FINANCIAL",
    "akula_atm_swipe": "Swipe {0}",
    "akula_atm_no_cards": "Use ATM",
    "akula_atm_swiping": "Swiping card {0:F1}",
    "akula_atm_no_personal": "Declined: your account card is not on you",
    "akula_atm_not_yours": "Declined: this account card is not yours",
    "akula_atm_locked": "Declined: account locked",
    "akula_atm_empty": "Declined: this card has no balance",
    "akula_atm_full": "Declined: your account card is full",
    "akula_atm_nothing": "You have no cards to swipe",
    "akula_atm_offline": "The machine does not respond",
    "akula_atm_success": "{0} transferred to your account",
    "akula_atm_partial": "{0} transferred. Card full: {1} left on the swiped card",
    "akula_atm_moving": "Stand still to swipe",
    "akula_atm_repair": "Repair ATM",
    "akula_atm_repairing": "Repairing ATM {0:F1}",
    "akula_atm_need_parts": "Out of order. Repair needs a Toolset and a D Size battery",
    "akula_atm_repaired": "ATM repaired. It takes cards until the end of the raid",
    "akula_objective_done": "Akula objective complete: {0}",
    "akula_atm_repair_moving": "Stand still to repair",
    # context menu
    "akula_ctx_launder": "Launder",
    "akula_ctx_borrow": "Borrow",
    "akula_ctx_repay": "Repay loan",
    # dialogs
    "akula_dlg_launder_title": "LAUNDER DIRTY MONEY",
    "akula_dlg_borrow_title": "BORROW",
    "akula_dlg_repay_title": "REPAY LOAN",
    "akula_dlg_launder_confirm": "Launder {0} dirty roubles?\nAkula keeps {1}% ({2}).\nYou receive {3} clean.",
    "akula_dlg_borrow_confirm": "Borrow {0} from Akula at {1}% per raid?\nDue after {2} raids. Past the due date the rate doubles.",
    "akula_dlg_repay_confirm": "Pay Akula {0}?\nOutstanding after payment: {1}.",
    "akula_amount": "Amount",
    # Services tab on Akula's trader screen
    "akula_svc_title": "ACCOUNT SERVICES",
    "akula_svc_account": "{0} account   ·   Dirty balance: {1} of {2}   ·   Status: {3}",
    "akula_svc_no_account": "You have no account with Akula yet. Finish his first task to open one.",
    "akula_svc_no_card": "Your account card is not in your stash. Bring it here, or buy a replacement under Trade.",
    "akula_svc_launder": "LAUNDER",
    "akula_svc_launder_text": "Turn the dirty balance on your card into clean roubles.\n\nOn card: {0}\nAkula's cut: {1}%\nYou would receive: {2}",
    "akula_svc_launder_button": "Launder",
    "akula_svc_borrow": "BORROW",
    "akula_svc_borrow_text": "Take roubles now, pay them back with interest.\n\nCredit limit: {0}\nInterest: {1}% per raid\nDue after {2} raids. Past that, the rate doubles.",
    "akula_svc_borrow_button": "Borrow",
    "akula_svc_repay": "REPAY",
    "akula_svc_repay_text": "Outstanding: {0}\nBorrowed: {1}\nDue: {2}",
    "akula_svc_repay_none": "You have no open loan.",
    "akula_svc_repay_button": "Repay",
    "akula_svc_launder_info": "Turn the dirty balance on your card into clean roubles.\n\nOn card: {0}\nAkula's cut: {1}%",
    "akula_svc_clean": "clean",
    "akula_svc_hint": "Dirty money reaches your card when you swipe looted cards at ATMs in raid.",
    # notifications and errors
    "akula_laundered": "{0} laundered. {1} clean roubles received",
    "akula_borrowed": "{0} borrowed",
    "akula_repaid": "{0} repaid",
    "akula_err_locked": "Your account is locked",
    "akula_err_no_card": "You need your account card",
    "akula_err_no_balance": "There is nothing to launder",
    "akula_err_loan_active": "You already have an open loan",
    "akula_err_over_cap": "That is more than Akula will lend you",
    "akula_err_no_loan": "You have no open loan",
    "akula_err_no_money": "You do not have enough roubles",
    "akula_err_no_space": "Not enough space in your stash",
    "akula_err_generic": "Akula declines",
    "akula_err_flea": "Akula's cards cannot be listed on the flea market",
    "akula_err_card_container": "Your account card stays where it can be taken from you: not in a secure container, wallet or case",
    "akula_err_barter_balance": "Akula wants {0} cards carrying at least {1} each. Your stash holds {2} of them",
    "akula_err_pol": "Akula will not issue you a card until you finish his Proof of Loyalty",
    # inspect attributes
    "akula_attr_balance": "Balance",
    "akula_attr_capacity": "Capacity",
    "akula_attr_tier": "Tier",
    "akula_attr_cut": "Laundering cut",
    "akula_attr_interest": "Interest per raid",
    "akula_attr_loan_cap": "Credit limit",
    "akula_attr_owed": "Loan outstanding",
    "akula_attr_due": "Due",
    "akula_attr_due_in": "after {0} raids",
    "akula_attr_due_now": "after this raid",
    "akula_attr_overdue": "overdue",
    "akula_attr_status": "Status",
    "akula_status_active": "Active",
    "akula_status_locked": "Locked",
    "akula_status_foreign": "Not your account",
    "akula_attr_card_balance": "Balance on card",
    "akula_attr_card_drained": "Swiped",
    # 1.2.47 (lovedoctor, Test 7): a card shown as a barter requirement on the deal screen is not a
    # real card; its row says what the barter wants instead of a balance.
    "akula_attr_card_required": "Balance required",
    "akula_attr_card_required_any": "Any balance",
}

# Condition texts. {n} is the objective's number formatted with thousands separators.
CONDITION_TEXT = {
    "handover_fir":  "Hand over {count} found in raid {item}",
    "handover":      "Hand over {count} {item}",
    "swipe_survive_1":  "In one raid, loot a card, swipe it and extract with your account card. Stash cards don't count",
    "swipe_survive_n":  "Do this in {raids} separate raids: loot a card, swipe it and extract with your account card. Stash cards don't count",
    "swipe_survive_many": "In one raid, loot {per_raid} cards, swipe them and extract with your account card. Stash cards don't count",
    "wash":          "Launder {n} roubles swiped from cards looted in the same raid while this task is active. Stash cards don't count",
    "swipe_amount":  "Swipe {n} roubles at ATMs from cards looted in the same raid. Stash cards don't count",
    "loan_borrow":   "Borrow at least {n} roubles from Akula",
    "loan_raid":     "Complete a raid with that loan outstanding",
    "loan_repaid":   "Repay the loan in full",
    "extract_balance": "Extract with {n}+ roubles on your account card (old balance counts)",
    "own_tier":      "Hold a {tier} account card or better",
    "repair_1":      "Repair 1 broken ATM",
    "repair_n":      "Repair {count} broken ATMs",
    "repair_maps":   "Repair 1 ATM on {maps} different maps (use transits)",
    "repair_maps_total": "Repair an ATM on {maps} different maps (any number of raids)",
    "repair_maps_each": "Repair {per} ATMs on each of {maps} different maps (any number of raids)",
    "repair_shoreline": "Repair the only ATM on Shoreline",
    "raid_repair":   "Repair {n} broken ATMs",
    "raid_repair_1": "Repair 1 broken ATM",
    "raid_swipe":    "Swipe {n} cards looted in the raid. Stash cards don't count",
    "swipe_maps":    "Swipe looted cards at ATMs on {n} different maps. Use transits. Stash cards don't count",
    "swipe_repaired": "Swipe looted cards at {n} ATMs you repaired. Stash cards don't count",
    "swipe_repaired_1": "Swipe a looted card at the ATM you repaired. Stash cards don't count",
    "survive":       "Extract with your account card",
    "survive_nocard": "Survive and extract",
    "raid_prefix":   "In one raid, ",
    "same_raid_prefix": "Same raid, ",
    "step_prefix":   "{n}. ",
    "borrow":        "Borrow at least {n} roubles from Akula",
    "loan_raids":    "Survive {n} separate raids with that loan outstanding",
    "loan_raids_1":  "Survive and extract from a raid with that loan outstanding",
    "repay":         "Repay the loan in full",
    "repay_ontime":  "Repay the loan in full before it comes due",
    "loan_cycles":   "Repay {count} loans of {n}+ roubles, each before it comes due",
    "named_any":     "Hand over {count} named boss cards (swiped or not)",
    "dogtags":       "Hand over {count} PMC dogtags of level {level} or above",
    "dogtags_fir":   "Hand over {count} found in raid PMC dogtags of level {level} or above",
    "kills_pmc":     "Eliminate {count} PMC operators",
    "kills_pmc_maps": "Eliminate {count} PMC operators on Interchange, Streets, Ground Zero or Shoreline",
    "kills_guards":  "Eliminate {count} boss guards",
    "roubles":       "Hand over {n} roubles",
    "streak":        "Survive {n} raids in a row without taking on new debt",
    "goodwill":      "Standing reward: +{rep} (goodwill: counts only up to the standing you have earned)",
    "collection":    "Hand over the \"{name}\" card, found in raid, balance intact",
    # 1.2.34: appended to the success text of a quest that opens a barter for good.
    "unlock_barter": "And one more thing: my private stock is open to you now. Look at my counter. It is not cheap.",
    "pol_cards":     "Hand over {count} {item}",
    "pol_streak":    "Survive {n} raids in a row without taking on new debt",
    "pol_payment":   "Hand over {n} roubles",
}
