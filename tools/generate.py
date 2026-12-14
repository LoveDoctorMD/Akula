"""
Generates the Akula server mod's data files from tools/akula_content.py.

    python tools/generate.py [--spt "D:/SPT Tarkov/SPT 4.1"]

Writes:
  server/db/base.json, server/db/assort.json
  server/db/CustomItems/akula_cards.json
  server/db/CustomQuests/<trader>/Quests|Locales|QuestAssort
  server/db/CustomLocales/en.json
  server/db/akula_data.json            (runtime tables the server mod reads)
  server/db/res/akula.png              (portrait, copied from the SPT install)
  shared/AkulaIds.g.cs                 (ids shared by server and client)

All ids are derived deterministically from names, so regenerating never
changes an id that already exists in a player's profile.
"""
import argparse
import hashlib
import json
import os
import shutil
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import akula_content as C  # noqa: E402

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SERVER_DB = os.path.join(ROOT, "server", "db")


def mid(name: str) -> str:
    """Deterministic 24-hex MongoId for a content name."""
    return hashlib.md5(("akula:" + name).encode("utf-8")).hexdigest()[:24]


TRADER_ID = mid("trader")


def fmt(n) -> str:
    return f"{int(n):,}"


def write_json(path, data):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(data, f, indent=2, ensure_ascii=False)
        f.write("\n")


# ---------------------------------------------------------------------------
# Ids
# ---------------------------------------------------------------------------
def personal_id(t):
    return mid(f"personal:{t}")


def looted_id(t):
    return mid(f"looted:{t}")


def named_id(k):
    return mid(f"named:{k}")


def drained_id(k):
    return mid(f"drained:{k}")


def seal_id():
    """1.2.34: the tribute seal."""
    return mid("seal")


def quest_id(k):
    return mid(f"quest:{k}")


def cond_id(qk, i):
    return mid(f"quest:{qk}:cond:{i}")


def reward_id(qk, i):
    return mid(f"quest:{qk}:reward:{i}")


def reward_item_id(qk, i):
    return mid(f"quest:{qk}:reward:{i}:item")


def assort_id(k):
    return mid(f"assort:{k}")


TIER_BY_NUM = {t["tier"]: t for t in C.TIERS}


def card_model(kind, tier_num, fallback):
    """The card's own model (tools/cards/build_cards.ps1) if its bundle has been built,
    otherwise the vanilla keycard model it used before."""
    return bundle_or(f"akula/card_{kind}_{TIER_BY_NUM[tier_num]['key']}.bundle", fallback)


def named_model(kind, n):
    """A named boss card's own model (kind "named" or "drained") once its art has been built
    (art/cards/named_<key>_front/back.jpg), otherwise its vanilla keycard."""
    return bundle_or(f"akula/card_{kind}_{n['key']}.bundle", n["prefab"])


def bundle_or(key, fallback):
    return key if os.path.exists(os.path.join(ROOT, "server", "bundles", key)) else fallback


# ---------------------------------------------------------------------------
# Items
# ---------------------------------------------------------------------------
def base_props(name, short, w, h, prefab, bg, examined, unsaleable, insurable=False):
    return {
        "Name": name,
        "ShortName": short,
        "Description": name,
        "Width": w,
        "Height": h,
        "Weight": 0.01,
        "BackgroundColor": bg,
        # A bundle key ("akula/....bundle") or a vanilla keycard model from C.PREFAB.
        "Prefab": {"path": prefab if prefab.endswith(".bundle") else C.PREFAB[prefab], "rcid": ""},
        "UsePrefab": {"path": "", "rcid": ""},
        "ItemSound": "item_plastic_generic",
        "DropSoundType": "None",
        "StackMaxSize": 1,
        "StackObjectsCount": 1,
        "CanSellOnRagfair": False,
        "CanRequireOnRagfair": False,
        "InsuranceDisabled": not insurable,
        "IsAlwaysAvailableForInsurance": False,
        "IsUnsaleable": unsaleable,
        "IsUnbuyable": False,
        "QuestItem": False,
        "ExaminedByDefault": examined,
        "ExamineTime": 1,
        "ExamineExperience": 10,
        "LootExperience": 20,
        "DiscardLimit": -1,
        "MergesWithChildren": False,
    }


def item_entry(props, en_name, en_short, en_desc, price):
    return {
        "itemTplToClone": C.CLONE_BASE,
        "parentId": C.INFO_NODE,
        "handbookParentId": C.HANDBOOK_ELECTRONIC_KEYS,
        "registerInHandbook": True,
        "handbookPriceRoubles": price,
        # No flea price: no card of any kind is ever traded on the flea market.
        "registerInFleaPrices": False,
        "overrideProperties": props,
        "locales": {"en": {"name": en_name, "shortName": en_short, "description": en_desc}},
        "addtoInventorySlots": [],
        "addtoModSlots": False,
        "modSlot": [],
        "addtoSpecialSlots": False,
        "addtoSecureFilters": False,
        "addtoTraders": False,
        # Intentionally off. CommonLib's addtoBots drops the item into the bots'
        # generic loot pools, which would skip the Ledger's per-carrier chances,
        # tiers and balances (a card spawned that way would carry no balance).
        # CardSpawner places every card itself: on bots, and (1.2.22) in jackets, bodies,
        # caches and safes after the map's loot is made, so each card gets a balance.
        "addtoBots": False,
        "addtoStaticLootContainers": False,
        "masteries": False,
        "addWeaponPreset": False,
    }


def personal_name(t):
    return f"AKULA FINANCIAL account card ({t['name']})"


def looted_name(t):
    return f"AKULA FINANCIAL debit card ({TIER_BY_NUM[t]['name']})"


def named_name(n):
    return f"AKULA FINANCIAL card \"{n['name']}\""


def drained_name(n):
    return f"AKULA FINANCIAL card \"{n['name']}\" (swiped)"


def build_items():
    items = {}
    for t in C.TIERS:
        desc = (
            f"Your personal account with AKULA FINANCIAL, {t['name']} tier. The strip holds dirty money "
            "swiped from other cards at Akula's ATMs; it cannot hold cash. The card answers to you alone. "
            "If it does not come home from a raid, neither does the balance. At Akula's counter, open "
            "the card's menu to wash the balance, take a loan or pay one back. "
            "Cannot be insured or kept in a secure container or case.")
        props = base_props(personal_name(t), "Account", t["w"], t["h"], card_model("personal", t["tier"], t["prefab"]), "orange",
                           examined=True, unsaleable=True)
        items[personal_id(t["tier"])] = item_entry(props, personal_name(t), "Account", desc, max(t["price"], 50_000))
    for lt in C.LOOTED:
        tn = TIER_BY_NUM[lt["tier"]]["name"]
        desc = (
            f"An AKULA FINANCIAL {tn} card, issued to someone who will not be needing it anymore. The strip "
            "still carries their balance. Swipe it at an ATM during a raid with your own account card on you, "
            "or hand it to Akula. He buys the plastic, balance and all.")
        short = {1: "Minnow", 2: "Hammer", 3: "Tiger", 4: "G.White"}[lt["tier"]]
        props = base_props(looted_name(lt["tier"]), short, 1, 1, card_model("looted", lt["tier"], lt["prefab"]), "blue",
                           examined=False, unsaleable=False)
        items[looted_id(lt["tier"])] = item_entry(props, looted_name(lt["tier"]), short, desc, lt["sell"])
    for n in C.NAMED:
        desc = (f"A card Akula issued personally to {n['who']}. {n['flavour']} "
                "It carries a heavy balance. Swipe it, or take it to Akula intact for his Collection. "
                "Not both.")
        props = base_props(named_name(n), n["short"], 1, 1, named_model("named", n), "violet",
                           examined=False, unsaleable=False)
        items[named_id(n["key"])] = item_entry(props, named_name(n), n["short"], desc, 250_000)
        ddesc = (f"The card Akula issued to {n['who']}. Someone has swiped it, so the balance is no longer "
                 "intact and it will never hang on Akula's wall. He will still buy the plastic.")
        dprops = base_props(drained_name(n), n["short"], 1, 1, named_model("drained", n), "grey",
                            examined=True, unsaleable=False)
        items[drained_id(n["key"])] = item_entry(dprops, drained_name(n), n["short"], ddesc, 60_000)
    s = C.SEAL
    # 1.2.38: the seal's own coin model (art/seal, tools/cards/build_cards.ps1) once built.
    sprops = base_props(s["name"], s["short"], 1, 1, bundle_or("akula/item_tribute_seal.bundle", s["prefab"]), "violet",
                        examined=True, unsaleable=True)
    sprops["ItemSound"] = "jewelry"  # the Bitcoin's: a metal coin, not plastic
    items[seal_id()] = item_entry(sprops, s["name"], s["short"], s["description"], s["price"])
    return items


# ---------------------------------------------------------------------------
# Trader
# ---------------------------------------------------------------------------
def build_base():
    ll = []
    for lvl in C.TRADER["loyalty"]:
        ll.append({
            "minLevel": lvl["minLevel"],
            "minSalesSum": lvl["minSalesSum"],
            "minStanding": lvl["minStanding"],
            "buy_price_coef": lvl["buy_price_coef"],
            "exchange_price_coef": 0,
            "heal_price_coef": 0,
            "insurance_price_coef": 0,
            "repair_price_coef": 0,
        })
    buy_ids = [looted_id(t["tier"]) for t in C.LOOTED]
    buy_ids += [named_id(n["key"]) for n in C.NAMED] + [drained_id(n["key"]) for n in C.NAMED]
    return {
        "_id": TRADER_ID,
        "availableInRaid": False,
        "avatar": f"/files/trader/avatar/{TRADER_ID}.png",
        "balance_dol": 0,
        "balance_eur": 0,
        "balance_rub": 250_000_000,
        "buyer_up": False,
        "currency": "RUB",
        "customization_seller": False,
        "discount": 0,
        "discount_end": 0,
        "gridHeight": 100,
        "insurance": {"availability": False, "excluded_category": [], "max_return_hour": 0,
                      "max_storage_time": 0, "min_payment": 0, "min_return_hour": 0},
        "isAvailableInPVE": True,
        "isCanTransferItems": False,
        "items_buy": {
            # Akula buys valuables (jewellery node) as a loan shark would, plus every looted card.
            "category": ["57864a3d24597754843f8721"],
            "id_list": buy_ids,
        },
        "items_buy_prohibited": {"category": [], "id_list": [personal_id(t["tier"]) for t in C.TIERS]},
        "location": C.TRADER["location"],
        "loyaltyLevels": ll,
        "medic": False,
        "name": C.TRADER["full_name"],
        "nextResupply": 1631486713,
        "nickname": C.TRADER["nickname"],
        "repair": {"availability": False, "currency": C.ROUBLES, "currency_coefficient": 1,
                   "excluded_category": [], "excluded_id_list": [], "price_rate": 0, "quality": "0"},
        "sell_category": [],
        "surname": "",
        "unlockedByDefault": True,
        "working": True,
    }


def load_presets(spt):
    """Default presets (weapon or armour assembled with its parts), by root template."""
    path = os.path.join(spt, "SPT_Runtime", "SPT_Data", "database", "globals.json")
    if not os.path.exists(path):
        print(f"warning: {path} not found; preset items are sold bare")
        return {}
    with open(path, encoding="utf-8") as f:
        presets = json.load(f).get("ItemPresets", {})
    out = {}
    for p in presets.values():
        if p.get("_encyclopedia") and p["_encyclopedia"] not in out:
            out[p["_encyclopedia"]] = p
    return out


def build_assort(presets):
    items, barter, ll = [], {}, {}

    def add(key, tpl, cost, level, limit=None):
        aid = assort_id(key)
        upd = {"UnlimitedCount": limit is None, "StackObjectsCount": 999999 if limit is None else limit}
        if limit:
            upd["BuyRestrictionMax"] = limit
            upd["BuyRestrictionCurrent"] = 0
        preset = presets.get(tpl)
        if preset:
            # The preset's items, ids made unique to this offer, root on the counter.
            ids = {p["_id"]: (aid if p["_id"] == preset["_parent"] else mid(f"assort:{key}:{p['_id']}"))
                   for p in preset["_items"]}
            for p in preset["_items"]:
                it = {"_id": ids[p["_id"]], "_tpl": p["_tpl"]}
                if p["_id"] == preset["_parent"]:
                    it.update({"parentId": "hideout", "slotId": "hideout", "upd": upd})
                else:
                    it.update({"parentId": ids[p["parentId"]], "slotId": p["slotId"]})
                    if "upd" in p:
                        it["upd"] = p["upd"]
                items.append(it)
        else:
            items.append({"_id": aid, "_tpl": tpl, "parentId": "hideout", "slotId": "hideout", "upd": upd})
        barter[aid] = [cost]
        ll[aid] = level

    # Buying back a lost tier (1.2.0): shown only to a player who holds a lower card than the
    # tier they earned; the price is set per player (normal, or 5x under Akula's line).
    # 1.2.63 (lovedoctor: a second buyback in one restock was refused): no stock limit. The server
    # refuses a buyback the player is not offered right now (BuyPatch), so it cannot be bought twice.
    for t in C.TIERS[1:]:
        add(f"upgrade:{t['tier']}", personal_id(t["tier"]), [{"count": 10 ** 5, "_tpl": C.ROUBLES}], 1)
    # Minnow replacement (and, for old saves, the other tiers; only Minnow is ever offered now).
    for t in C.TIERS:
        add(f"replace:{t['tier']}", personal_id(t["tier"]), [{"count": 10 ** 5, "_tpl": C.ROUBLES}], 1)
    for b in C.BARTERS + C.UNLOCK_BARTERS:
        add(f"barter:{b['key']}", b["tpl"], barter_cost(b["cost"]), b.get("ll", 1), b.get("limit"))
    # 1.2.34: a tribute seal for the swiped card of any boss a quest asks for.
    for n in C.NAMED:
        if n.get("in_quests", True):
            add(f"seal:{n['key']}", seal_id(), [{"count": 1, "_tpl": drained_id(n["key"])}], C.SEAL["ll"])
    return {"items": items, "barter_scheme": barter, "loyal_level_items": ll, "nextResupply": 0}


def barter_cost(spec):
    """(tier, n) looted cards; ("named", key) one swiped boss card (1.2.33); ("seal", n) tribute
    seals (1.2.34); ("item", tpl, n) any other item (1.2.34 unlock barters)."""
    out = []
    for c in spec:
        if c[0] == "named":
            out.append({"count": 1, "_tpl": drained_id(c[1])})
        elif c[0] == "seal":
            out.append({"count": c[1], "_tpl": seal_id()})
        elif c[0] == "item":
            out.append({"count": c[2], "_tpl": c[1]})
        else:
            out.append({"count": c[1], "_tpl": looted_id(c[0])})
    return out


# ---------------------------------------------------------------------------
# Quests
# ---------------------------------------------------------------------------
def cond_handover(cid, idx, tpls, count, fir, dogtag_level=0):
    return {
        "conditionType": "HandoverItem", "dogtagLevel": dogtag_level, "dynamicLocale": False,
        "globalQuestCounterId": "", "id": cid, "index": idx, "isEncoded": False,
        "maxDurability": 100, "minDurability": 0, "onlyFoundInRaid": fir, "parentId": "",
        "target": tpls if isinstance(tpls, list) else [tpls], "value": count, "visibilityConditions": [],
    }


# 1.2.35 (lovedoctor: symbols, not step numbers): the vanilla quest type whose task-screen icon each
# Akula objective wears. Merchant = sell, Completion = survival, Exploration = magnifier,
# Discover = map, Loyalty = LL crown, Standing = standing.
OBJECTIVE_ICON = {
    "wash": "Merchant", "swipe_amount": "Merchant", "raid_swipe": "Merchant", "swipe_repaired": "Merchant",
    "swipe_survive": "Completion", "survive": "Completion", "survive_nocard": "Completion",
    "survive_streak": "Completion", "extract_balance": "Completion", "loan_raids": "Completion",
    "repair": "Exploration", "raid_repair": "Exploration",
    "repair_maps": "Discover", "repair_maps_total": "Discover", "repair_shoreline": "Discover", "swipe_maps": "Discover",
    "borrow": "Loyalty", "repay": "Loyalty", "repay_ontime": "Loyalty", "loan_cycles": "Loyalty",
    "own_tier": "Standing",
}


def cond_custom(cid, idx, kind, value, param=0):
    assert kind in OBJECTIVE_ICON, f"no icon for objective {kind}"
    return {
        "compareMethod": ">=", "conditionType": "AkulaObjective", "dynamicLocale": False, "globalQuestCounterId": "",
        "id": cid, "index": idx, "parentId": "", "value": value,
        "akulaType": kind, "akulaParam": param, "akulaIcon": OBJECTIVE_ICON[kind], "visibilityConditions": [],
    }


# 1.2.42 (lovedoctor's sixth playtest: Sanitar's guards did not count for Bodyguard Detail): the
# client compares savageRole with the bot's WildSpawnType name case-sensitively, so the lowercase
# role names the card spawner uses never matched. Spelled as EFT.WildSpawnType spells them.
ROLE_CASE = {r.lower(): r for r in [
    "pmcBot", "exUsec", "sectantWarrior", "bossBoarSniper", "tagillaHelperAgro",
    "followerBully", "followerKojaniy", "followerGluharAssault", "followerGluharScout",
    "followerGluharSecurity", "followerSanitar", "followerBoar", "followerBoarClose1",
    "followerBoarClose2", "followerKolontayAssault", "followerKolontaySecurity",
    # 1.2.43: the rest of EFT's followers (Zryachiy's and the developer test role excepted).
    "followerGluharSnipe", "followerTagilla", "followerBigPipe", "followerBirdEye",
    # 1.2.44: Scourge's guards (Manimal-Scourge adds the role; spelled as its own quests spell it).
    "followerScourgeEventLab",
]}
# Follower roles that mods add. Bodyguard Detail counts these too. Black Division is not here:
# Wedge's squad is made of the ordinary blackDiv roles, and those are rank and file, not guards.
MODDED_FOLLOWERS = ["followerScourgeEventLab"]
# 1.2.46 (lovedoctor): follower roles that are bosses in their own right. Knight's Goons are three
# bosses in one squad, so killing Big Pipe or Birdeye is not a guard kill.
GOONS = ["followerBigPipe", "followerBirdEye"]
# Every follower role in EFT.WildSpawnType (EFT 0.16.9, read by reflection). Bodyguard Detail must
# count each of them except Zryachiy's (Lighthouse rules) and the developer test role.
EFT_FOLLOWERS = [
    "followerBully", "followerKojaniy", "followerGluharAssault", "followerGluharSecurity",
    "followerGluharScout", "followerGluharSnipe", "followerSanitar", "followerTagilla",
    "followerBigPipe", "followerBirdEye", "followerBoar", "followerBoarClose1", "followerBoarClose2",
    "followerKolontayAssault", "followerKolontaySecurity",
]


def cond_kills(cid, idx, count, target, roles, maps):
    unknown = [r for r in roles if r.lower() not in ROLE_CASE]
    if unknown:
        print(f"  note: kill roles not in EFT's WildSpawnType, left out: {', '.join(unknown)}")
    roles = [ROLE_CASE[r.lower()] for r in roles if r.lower() in ROLE_CASE]
    if target == "Savage" and any(r.startswith("follower") for r in roles):
        missing = [f for f in EFT_FOLLOWERS + MODDED_FOLLOWERS if f not in roles and f not in GOONS]
        assert not missing, f"{cid}: boss-guard kills miss {missing}"
        assert not [r for r in roles if r in GOONS], f"{cid}: boss-guard kills count a Goon (they are bosses)"
        assert not [r for r in roles if r.lower().startswith("blackdiv") or r.lower().startswith("boss")
                    and r != "bossBoarSniper"], f"{cid}: boss-guard kills count a boss or Black Division"
    conds = [{
        "bodyPart": [], "compareMethod": ">=", "conditionType": "Kills", "daytime": {"from": 0, "to": 0},
        "distance": {"compareMethod": ">=", "value": 0}, "dynamicLocale": False,
        "enemyEquipmentExclusive": [], "enemyEquipmentInclusive": [], "enemyHealthEffects": [],
        "id": mid(cid + ":kills"), "resetOnSessionEnd": False, "savageRole": roles, "target": target,
        "value": 1, "weapon": [], "weaponCaliber": [], "weaponModsExclusive": [], "weaponModsInclusive": [],
    }]
    if maps:
        conds.append({"conditionType": "Location", "dynamicLocale": False, "id": mid(cid + ":loc"), "target": maps})
    return {
        "completeInSeconds": 0, "conditionType": "CounterCreator",
        "counter": {"conditions": conds, "id": mid(cid + ":counter")},
        "doNotResetIfCounterCompleted": False, "dynamicLocale": False, "globalQuestCounterId": "",
        "id": cid, "index": idx, "isNecessary": False, "isResetOnConditionFailed": False,
        "oneSessionOnly": False, "parentId": "", "type": "Elimination", "value": count,
        "visibilityConditions": [],
    }


def cond_level(cid, idx, level):
    return {
        "compareMethod": ">=", "conditionType": "Level", "dynamicLocale": False,
        "globalQuestCounterId": "", "id": cid, "index": idx, "parentId": "", "value": level,
        "visibilityConditions": [],
    }


def cond_quest(cid, idx, target_qid):
    return {
        "availableAfter": 0, "conditionType": "Quest", "dispersion": 0, "dynamicLocale": False,
        "globalQuestCounterId": "", "id": cid, "index": idx, "parentId": "",
        "status": [4], "target": target_qid, "visibilityConditions": [],
    }


def cond_standing(cid, idx, value):
    """1.2.65: a standing gate on taking a task (vanilla TraderStanding start condition)."""
    return {
        "compareMethod": ">=", "conditionType": "TraderStanding", "dynamicLocale": False,
        "globalQuestCounterId": "", "id": cid, "index": idx, "parentId": "", "target": TRADER_ID,
        "value": value, "visibilityConditions": [],
    }


def reward_standing(rid, idx, value):
    return {"availableInGameEditions": [], "id": rid, "index": idx, "target": TRADER_ID,
            "type": "TraderStanding", "unknown": False, "value": f"{value:.2f}"}


def reward_item(rid, iid, idx, tpl, count):
    return {
        "availableInGameEditions": [], "findInRaid": False, "id": rid, "index": idx,
        "isEncoded": False, "isHidden": False,
        "items": [{"_id": iid, "_tpl": tpl, "upd": {"StackObjectsCount": count}}],
        "target": iid, "type": "Item", "unknown": False, "value": count,
    }


def reward_gear(qk, idx, tpl, count, presets):
    """1.2.34: an item reward; a weapon or armour comes as its default preset (assembled)."""
    rid, root = reward_id(qk, idx), reward_item_id(qk, idx)
    preset = presets.get(tpl)
    if not preset:
        return reward_item(rid, root, idx, tpl, count)
    assert count == 1, f"{qk}: assembled rewards come one at a time"
    ids = {p["_id"]: (root if p["_id"] == preset["_parent"] else mid(f"quest:{qk}:reward:{idx}:{p['_id']}"))
           for p in preset["_items"]}
    items = []
    for p in preset["_items"]:
        it = {"_id": ids[p["_id"]], "_tpl": p["_tpl"]}
        if p["_id"] == preset["_parent"]:
            it["upd"] = {"StackObjectsCount": 1}
        else:
            it.update({"parentId": ids[p["parentId"]], "slotId": p["slotId"]})
            if "upd" in p:
                it["upd"] = p["upd"]
        items.append(it)
    r = reward_item(rid, root, idx, tpl, 1)
    r["items"] = items
    return r



QUEST_TYPE = {
    "handover": "PickUp", "named_any": "PickUp", "named_each": "PickUp", "roubles": "PickUp", "dogtags": "PickUp",
    "kills": "Elimination", "swipe_survive": "Completion", "wash": "Merchant", "swipe_amount": "Completion",
    "loan": "Loyalty", "borrow": "Loyalty", "loan_cycles": "Loyalty", "extract_balance": "Exploration",
    "own_tier": "Standing", "repair": "Completion", "repair_maps": "Exploration", "repair_maps_total": "Exploration", "raid_repair": "Completion",
    "raid_swipe": "Completion", "swipe_maps": "Exploration", "swipe_repaired": "Completion",
    "survive": "Exploration", "survive_nocard": "Exploration", "survive_streak": "Completion",
}


def quest_shell(qk, name, icon, qtype):
    qid = quest_id(qk)
    # 1.2.69 (lovedoctor): Akula's own thumbnail when the quest has one (art/quests, see copy_quest_images).
    image = f"/files/quest/icon/{C.QUEST_IMAGE[qid]}" if qid in C.QUEST_IMAGE else C.ICON[icon]
    return qid, {
        "QuestName": name, "_id": qid, "traderId": TRADER_ID, "type": qtype, "location": "any",
        "image": image, "instantComplete": False, "isKey": False, "secretQuest": False,
        "side": "Pmc", "sideExclusive": "Pmc",
        "description": f"{qid} description", "startedMessageText": f"{qid} startedMessageText",
        "successMessageText": f"{qid} successMessageText", "failMessageText": f"{qid} failMessageText",
        "acceptPlayerMessage": f"{qid} acceptPlayerMessage", "declinePlayerMessage": f"{qid} declinePlayerMessage",
        "completePlayerMessage": f"{qid} completePlayerMessage",
        "changeQuestMessageText": f"{qid} changeQuestMessageText",
        "name": f"{qid} name", "note": f"{qid} note",
        "restartable": False, "canShowNotificationsInGame": True,
        "conditions": {"AvailableForFinish": [], "AvailableForStart": [], "Fail": []},
        "rewards": {"Fail": [], "Started": [], "Success": []},
    }


def quest_locale(loc, qid, name, desc, started, success, fail=""):
    loc[f"{qid} name"] = name
    loc[f"{qid} description"] = desc
    loc[f"{qid} startedMessageText"] = started
    loc[f"{qid} acceptPlayerMessage"] = started
    loc[f"{qid} successMessageText"] = success
    loc[f"{qid} completePlayerMessage"] = success
    loc[f"{qid} failMessageText"] = fail or success
    loc[f"{qid} declinePlayerMessage"] = ""
    loc[f"{qid} changeQuestMessageText"] = ""
    loc[f"{qid} note"] = ""


T = C.CONDITION_TEXT


def emit_objectives(qk, qid, objectives, ordered, fin, loc, objective_index, wall):
    """Adds the quest's conditions; custom ones are also listed for the server with their step and group."""
    idx = 0
    for step, entry in enumerate(objectives):
        group_list = entry if isinstance(entry, list) else [entry]
        group = f"{qk}:g{step}" if isinstance(entry, list) else ""
        # 1.2.35 (lovedoctor): no "1." / "2." in front of the steps; the icons carry the kind of job.
        step_prefix = ""
        group_start = idx

        def label(text, one_raid=False):
            # 1.2.33 (lovedoctor): "In one raid, repair 1 ATM on 2 different maps", not "In one raid: In a
            # single raid, ...". In a one-raid group only the first line says so; the rest say "Same raid,".
            if group or one_raid:
                lead = T["raid_prefix"] if not group or idx == group_start else T["same_raid_prefix"]
                return step_prefix + lead + text[0].lower() + text[1:]
            return step_prefix + text

        def custom(kind, value, param, text):
            nonlocal idx
            cid = cond_id(qk, idx)
            fin.append(cond_custom(cid, idx, kind, value, param))
            loc[cid] = label(text, kind == "repair_maps")
            objective_index[cid] = dict(quest=qid, type=kind, value=value, param=param,
                                        step=step, group=group, ordered=bool(ordered))
            idx += 1

        def vanilla(cond, text):
            nonlocal idx
            fin.append(cond)
            loc[cond["id"]] = label(text)
            idx += 1

        for o in group_list:
            kind = o[0]
            if kind == "handover":
                _, tier, count, fir = o
                vanilla(cond_handover(cond_id(qk, idx), idx, looted_id(tier), count, fir),
                        T["handover_fir" if fir else "handover"].format(count=count, item=looted_name(tier)))
            elif kind == "named_any":
                quest_named = [n for n in C.NAMED if n.get("in_quests", True)]
                tpls = [named_id(n["key"]) for n in quest_named] + [drained_id(n["key"]) for n in quest_named]
                vanilla(cond_handover(cond_id(qk, idx), idx, tpls, o[1], False), T["named_any"].format(count=o[1]))
            elif kind == "named_each":
                for n in (n for n in C.NAMED if n.get("in_quests", True)):
                    cid = cond_id(qk, idx)
                    # 1.2.34 (lovedoctor): The Wall takes found-in-raid, untampered cards only.
                    vanilla(cond_handover(cid, idx, named_id(n["key"]), 1, True), T["collection"].format(name=n["name"]))
                    wall[cid] = n["key"]
            elif kind == "roubles":
                vanilla(cond_handover(cond_id(qk, idx), idx, C.ROUBLES, o[1], False), T["roubles"].format(n=fmt(o[1])))
            elif kind == "dogtags":
                _, count, level, fir = o
                vanilla(cond_handover(cond_id(qk, idx), idx, C.DOGTAGS, count, fir, level),
                        T["dogtags_fir" if fir else "dogtags"].format(count=count, level=level))
            elif kind == "kills":
                _, count, target, roles, maps = o
                text = (T["kills_guards"] if roles else T["kills_pmc_maps"] if maps else T["kills_pmc"]).format(count=count)
                vanilla(cond_kills(cond_id(qk, idx), idx, count, target, roles, maps), text)
            elif kind == "swipe_survive":
                _, raids, per_raid = o
                text = (T["swipe_survive_many"].format(per_raid=per_raid) if per_raid > 1
                        else T["swipe_survive_n"].format(raids=raids) if raids > 1 else T["swipe_survive_1"])
                custom("swipe_survive", raids, per_raid, text)
            elif kind in ("wash", "swipe_amount"):
                custom(kind, o[1], 0, T[kind].format(n=fmt(o[1])))
            elif kind == "extract_balance":
                custom(kind, 1, o[1], T[kind].format(n=fmt(o[1])))
            elif kind == "repair":
                custom("repair", o[1], 0, T["repair_n"].format(count=o[1]) if o[1] > 1 else T["repair_1"])
            elif kind == "repair_maps":
                custom("repair_maps", o[1], 0, T["repair_maps"].format(maps=o[1]))
            elif kind == "repair_shoreline":
                custom("repair_shoreline", 1, 0, T["repair_shoreline"])
            elif kind == "repair_maps_total":
                # 1.2.42: ("repair_maps_total", maps, per_map): per_map repairs on each of the maps.
                per = o[2] if len(o) > 2 else 1
                if per > 1:
                    custom("repair_maps_total", o[1] * per, per, T["repair_maps_each"].format(maps=o[1], per=per))
                else:
                    custom("repair_maps_total", o[1], 0, T["repair_maps_total"].format(maps=o[1]))
            elif kind == "raid_repair":
                custom("raid_repair", o[1], 0, T["raid_repair"].format(n=o[1]) if o[1] > 1 else T["raid_repair_1"])
            elif kind == "raid_swipe":
                custom("raid_swipe", o[1], 0, T["raid_swipe"].format(n=o[1]))
            elif kind == "swipe_maps":
                custom("swipe_maps", o[1], 0, T["swipe_maps"].format(n=o[1]))
            elif kind == "swipe_repaired":
                custom("swipe_repaired", o[1], 0, T["swipe_repaired"].format(n=o[1]) if o[1] > 1 else T["swipe_repaired_1"])
            elif kind in ("survive", "survive_nocard"):
                custom(kind, 1, 0, T[kind])
            elif kind == "own_tier":
                custom("own_tier", 1, o[1], T["own_tier"].format(tier=TIER_BY_NUM[o[1]]["name"]))
            elif kind == "survive_streak":
                custom("survive_streak", o[1], 0, T["streak"].format(n=o[1]))
            elif kind == "borrow":
                custom("borrow", 1, o[1], T["borrow"].format(n=fmt(o[1])))
            elif kind == "loan_raids":
                custom("loan_raids", o[1], 1, T["loan_raids_1"] if o[1] == 1 else T["loan_raids"].format(n=o[1]))
            elif kind in ("repay", "repay_ontime"):
                custom(kind, 1, 0, T[kind])
            elif kind == "loan_cycles":
                custom("loan_cycles", o[1], o[2], T["loan_cycles"].format(count=o[1], n=fmt(o[2])))
            elif kind == "loan":
                # Borrow / carry it through one raid (dead or alive) / repay: three steps in order.
                amount = o[1]
                for sub, value, param, text in (("borrow", 1, amount, T["loan_borrow"].format(n=fmt(amount))),
                                                ("loan_raids", 1, 0, T["loan_raid"]),
                                                ("repay", 1, 0, T["loan_repaid"])):
                    cid = cond_id(qk, idx)
                    fin.append(cond_custom(cid, idx, sub, value, param))
                    loc[cid] = label(text)
                    objective_index[cid] = dict(quest=qid, type=sub, value=value, param=param,
                                                step=step * 10 + {"borrow": 0, "loan_raids": 1, "repay": 2}[sub],
                                                group="", ordered=True, local=True)
                    idx += 1
            else:
                raise ValueError(f"{qk}: unknown objective {kind}")


def reward_xp(rid, value):
    """Account experience, in the vanilla shape (Experience rewards carry no index)."""
    return {"availableInGameEditions": [], "gameMode": ["regular", "pve"], "id": rid,
            "isHidden": False, "type": "Experience", "unknown": False, "value": value}


def quest_xp(task, tutorial_index):
    """1.2.24 (lovedoctor): XP grows with the quest's unlock level; the band's card quest pays more."""
    x = C.QUEST_XP
    if task["level"] <= 1:
        xp = x["tutorial_start"] + x["tutorial_step"] * tutorial_index
    else:
        xp = x["per_level"] * task["level"] ** x["power"]
    if task["lane"] == "card":
        xp *= x["card_mult"]
    return int(round(xp / 100.0)) * 100


def repeatable_xp(r):
    """1.2.25 (lovedoctor): a daily or weekly pays XP by its lowest tier's typical level."""
    x, rx = C.QUEST_XP, C.REPEATABLE_XP
    level = rx["tier_level"][min(r["min"], 4)]
    xp = x["per_level"] * level ** x["power"] * rx[r["kind"]]
    return max(100, int(round(xp / 100.0)) * 100)


def reward_unlock(qk, idx, assort, aid, ll):
    """1.2.35 (lovedoctor): the vanilla "unlocked for purchase" reward, drawn with the shopping cart.
    Its items are the offer's own item tree, root id = the offer id (as in the game's quests)."""
    tree, wanted = [], {aid}
    for it in assort["items"]:
        if it["_id"] in wanted or it.get("parentId") in wanted:
            wanted.add(it["_id"])
            it = dict(it)
            if it["_id"] == aid:
                it.pop("parentId", None)
                it.pop("slotId", None)
                it["upd"] = {"StackObjectsCount": 1}
            tree.append(it)
    assert tree and tree[0]["_id"] == aid, f"{qk}: unlock for an unknown offer"
    return {"availableInGameEditions": [], "id": reward_id(qk, idx), "index": idx, "isHidden": False,
            "items": tree, "loyaltyLevel": ll, "target": aid, "traderId": TRADER_ID,
            "type": "AssortmentUnlock", "unknown": False}


def add_rewards(q, qk, rep, roubles, card=None, started_items=(), xp=0):
    rw = q["rewards"]["Success"]
    if xp:
        rw.append(reward_xp(reward_id(qk, 50), xp))
    ridx = 0
    if rep:
        rw.append(reward_standing(reward_id(qk, 0), 0, rep))
    ridx = 1
    if card:
        rw.append(reward_item(reward_id(qk, ridx), reward_item_id(qk, ridx), ridx, personal_id(card), 1))
        ridx += 1
    # 1.2.35 (lovedoctor): no task pays roubles any more (main, Proof of Loyalty, dailies, weeklies);
    # the "roubles" figures in the content stay only as a record of the old payouts.
    for sidx, (tpl, count) in enumerate(started_items, start=100):
        q["rewards"]["Started"].append(reward_item(reward_id(qk, sidx), reward_item_id(qk, sidx), sidx - 100, tpl, count))


def task_chain():
    """The task line in play order (1.2.28): First Account, then each band's quests by unlock
    level (lanes interleaved, content order within a level), then the band's card quest."""
    out = ["first_account"]
    for band in sorted({t["band"] for t in C.TASKS}):
        body = [t for t in C.TASKS if t["band"] == band and t["lane"] not in ("card", "root")]
        out += [t["key"] for t in sorted(body, key=lambda t: t["level"])]
        out += [t["key"] for t in C.TASKS if t["band"] == band and t["lane"] == "card"]
    assert sorted(out) == sorted(t["key"] for t in C.TASKS), "task chain misses a quest"
    return out


def build_quests(runtime, presets, assort):
    assert set(C.REWARD_ITEMS) <= {t["key"] for t in C.TASKS}, "reward for an unknown quest"
    # 1.2.47 (lovedoctor, Test 7): an item Akula sells as a barter is never also a plain quest reward
    # (a quest that opens a barter shows it with the cart icon instead), and no item has two barters.
    barter_tpls = [b["tpl"] for b in C.BARTERS + C.UNLOCK_BARTERS]
    twice = sorted({t for t in barter_tpls if barter_tpls.count(t) > 1})
    assert not twice, f"items with two barters: {twice}"
    for table in (C.REWARD_ITEMS, C.REPEATABLE_REWARDS):
        for qk, items in table.items():
            clash = [n for n, _ in items if C._I[n] in barter_tpls]
            assert not clash, f"{qk}: rewards {clash}, which Akula also sells as a barter"
    # 1.2.47 (lovedoctor): the top of the counter (loyalty 3 and 4, consumables and the Labs card aside)
    # takes a tribute seal and at least two cards carrying a large balance.
    for b in C.BARTERS:
        if b["ll"] >= 3 and b["key"] not in ("etg", "labs"):
            first = b["cost"][0]
            # 1.2.60 (lovedoctor): the money case, injector case and ASh-12 take more Tigers instead of a seal.
            sealed = b["key"] in ("money_case", "injector_case", "ash12") or any(c[0] == "seal" for c in b["cost"])
            assert sealed and b.get("min", 0) >= 400_000 and first[1] >= 2, \
                f"top barter {b['key']} needs a seal and 2+ cards with 400k+"
    assert {b["quest"] for b in C.UNLOCK_BARTERS} <= {t["key"] for t in C.TASKS}, "unlock for an unknown quest"
    quests, loc = {}, {}
    objective_index, wall = {}, {}
    band_totals = {}
    by_key = {t["key"]: t for t in C.TASKS}

    # Prerequisites (1.2.28, lovedoctor): one chain. Each quest unlocks only once the one before it
    # is done, and the band's card quest closes the band.
    chain = task_chain()
    prereq = {k: ([chain[i - 1]] if i else []) for i, k in enumerate(chain)}
    # 1.2.33 (lovedoctor's third playtest): from Hammerhead up, a band's three lanes (hunt, money,
    # field) run side by side, so up to three of its quests are open at once. Each quest waits
    # for the one before it in its lane; a lane's first quest waits for the card quest that
    # closed the band before. The Minnow band stays one chain (it teaches the basics in order).
    card_quest = {t["band"]: t["key"] for t in C.TASKS if t["lane"] == "card"}
    for band in sorted({t["band"] for t in C.TASKS if t["band"] >= 2}):
        for lane in ("hunt", "money", "field"):
            keys = [t["key"] for t in sorted((t for t in C.TASKS if t["band"] == band and t["lane"] == lane),
                                             key=lambda t: t["level"])]
            for i, k in enumerate(keys):
                prereq[k] = [keys[i - 1]] if i else [card_quest[band - 1]]
    # 1.2.29 (lovedoctor): a band's card quest also names every other quest of its band, so it can
    # never open before the whole band is done, whatever order the band's quests run in.
    for t in C.TASKS:
        if t["lane"] == "card":
            band = [b["key"] for b in C.TASKS if b["band"] == t["band"] and b["lane"] != "card"]
            prereq[t["key"]] += [k for k in band if k not in prereq[t["key"]]]

    main_rep, card_quests, quest_xp_table = {}, {}, {}
    for t in C.TASKS:
        qk = t["key"]
        first = t["objectives"][0]
        kind = (first[0] if isinstance(first, list) else first)[0]
        if kind == "own_tier":
            kind = t["objectives"][1][0]
        qid, q = quest_shell(qk, t["name"], t["icon"], QUEST_TYPE[kind])
        start = q["conditions"]["AvailableForStart"]
        start.append(cond_level(cond_id(qk, "lvl"), 0, t["level"]))
        for i, pk in enumerate(prereq[qk]):
            start.append(cond_quest(cond_id(qk, "prev" if i == 0 else f"prev{i}"), 1 + i, quest_id(pk)))
        if t.get("standing"):
            # The gate is what every earlier task of the line pays, with no cushion (lovedoctor's rule).
            earlier = round(sum(k["rep"] for k in C.TASKS if k["band"] < t["band"])
                            + sum(k["rep"] for k in C.TASKS if k["band"] == t["band"] and k["key"] != qk), 2)
            assert t["standing"] == earlier, (qk, t["standing"], earlier)
            start.append(cond_standing(cond_id(qk, "standing"), len(start), t["standing"]))
        emit_objectives(qk, qid, t["objectives"], t.get("ordered", False), q["conditions"]["AvailableForFinish"],
                        loc, objective_index, wall)
        tutorial_index = [k["key"] for k in C.TASKS if k["level"] <= 1].index(qk) if t["level"] <= 1 else 0
        xp = quest_xp(t, tutorial_index)
        quest_xp_table[qk] = xp
        add_rewards(q, qk, t["rep"], t["roubles"], t.get("reward_card"), t.get("started_items", []), xp)
        for ridx, (name, count) in enumerate(C.REWARD_ITEMS.get(qk, []), start=200):
            q["rewards"]["Success"].append(reward_gear(qk, ridx, C._I[name], count, presets))
        # 1.2.35: the cart next to what the quest makes buyable: the earned card (bought back
        # at the counter if it is ever lost) and the private-stock barter a hard quest opens.
        if t.get("reward_card", 0) > 1:
            q["rewards"]["Success"].append(reward_unlock(qk, 300, assort, assort_id(f"upgrade:{t['reward_card']}"), 1))
        for uidx, b in enumerate((b for b in C.UNLOCK_BARTERS if b["quest"] == qk), start=301):
            q["rewards"]["Success"].append(reward_unlock(qk, uidx, assort, assort_id(f"barter:{b['key']}"), b.get("ll", 1)))
        success = t["success"]
        if any(b["quest"] == qk for b in C.UNLOCK_BARTERS):
            success += " " + C.CONDITION_TEXT["unlock_barter"]
        quest_locale(loc, qid, t["name"], t["description"], t["started"], success)
        quests[qid] = q
        band_totals[t["band"]] = round(band_totals.get(t["band"], 0) + t["rep"], 2)
        main_rep[qid] = t["rep"]
        if t.get("reward_card"):
            card_quests[qid] = t["reward_card"]

    print(f"quest XP: {len(quest_xp_table)} quests, {min(quest_xp_table.values()):,} to "
          f"{max(quest_xp_table.values()):,}, {sum(quest_xp_table.values()):,} in all")

    # Rep budget (1.2.0, lovedoctor): Minnow unchanged, the other bands a quarter of the old totals.
    assert band_totals == {1: 0.80, 2: 0.40, 3: 1.40, 4: 2.55}, band_totals
    assert all(by_key[k] for k in prereq)

    # Proof of Loyalty: one five-quest chain per tier that can be lost (1.2.1), hidden until a
    # card of that tier is lost.
    proof = {}
    for lost in C.PROOF_TIERS:
        chain = []
        prev = None
        for p in C.proof_chain(lost):
            qk = p["key"]
            first = p["objectives"][0]
            kind = (first[0] if isinstance(first, list) else first)[0]
            qid, q = quest_shell(qk, p["name"], C.PROOF_ICON, QUEST_TYPE[kind])
            q["conditions"]["AvailableForStart"].append(cond_level(cond_id(qk, "lvl"), 0, 1))
            if prev:
                q["conditions"]["AvailableForStart"].append(cond_quest(cond_id(qk, "prev"), 1, prev))
            emit_objectives(qk, qid, p["objectives"], p.get("ordered", False), q["conditions"]["AvailableForFinish"],
                            loc, objective_index, wall)
            add_rewards(q, qk, 0, p["roubles"])
            quest_locale(loc, qid, p["name"], p["description"], p["started"], p["success"])
            quests[qid] = q
            chain.append(qid)
            prev = qid
        proof[str(lost)] = chain

    # Dailies and weeklies: ordinary quests the server shows, hides and resets by period.
    # 1.2.28 (lovedoctor): they open once the Minnow band is done (its card quest pays the Hammerhead).
    minnow_card = next(t["key"] for t in C.TASKS if t["band"] == 1 and t["lane"] == "card")
    repeatables = []
    repeatable_xp_table = {}
    assert set(C.REPEATABLE_REWARDS) == {r["key"] for r in C.REPEATABLES}, "every daily and weekly needs item rewards"
    for r in C.REPEATABLES:
        qk = r["key"]
        first = r["objectives"][0]
        kind = (first[0] if isinstance(first, list) else first)[0]
        qid, q = quest_shell(qk, r["name"], C.REPEATABLE_ICON[r["kind"]], QUEST_TYPE[kind])
        q["conditions"]["AvailableForStart"] += [cond_level(cond_id(qk, "lvl"), 0, 1),
                                                 cond_quest(cond_id(qk, "prev"), 1, quest_id(minnow_card))]
        emit_objectives(qk, qid, r["objectives"], r.get("ordered", False), q["conditions"]["AvailableForFinish"],
                        loc, objective_index, wall)
        xp = repeatable_xp(r)
        repeatable_xp_table[qk] = xp
        add_rewards(q, qk, 0, r["roubles"], xp=xp)
        # 1.2.42 (lovedoctor's sixth playtest): dailies and weeklies pay items on top of XP, like the
        # main line since 1.2.34. No roubles.
        for ridx, (name, count) in enumerate(C.REPEATABLE_REWARDS[qk], start=200):
            q["rewards"]["Success"].append(reward_gear(qk, ridx, C._I[name], count, presets))
        rep = C.ECONOMY["daily_rep" if r["kind"] == "daily" else "weekly_rep"]
        period = "24 hours" if r["kind"] == "daily" else "7 days"
        goodwill = "\n\n" + C.CONDITION_TEXT["goodwill"].format(rep=f"{rep:.2f}") if rep > 0 else ""
        quest_locale(loc, qid, r["name"], r["description"] + goodwill,
                     f"You have {period}.", "Done. The next job comes when this one's time runs out." if r["kind"] == "daily"
                     else "Done. Next week's job comes when this one's time runs out.")
        quests[qid] = q
        repeatables.append(dict(quest=qid, kind=r["kind"], cat=r["cat"], min=r["min"], max=r["max"]))

    print("repeatable XP: " + ", ".join(f"{k} {v:,}" for k, v in repeatable_xp_table.items()))

    runtime["quests"] = {
        "main": [quest_id(t["key"]) for t in C.TASKS],
        "mainRep": main_rep,
        "cardQuests": card_quests,
        "proof": proof,
        "repeatables": repeatables,
        "wall": wall,
        # Quests that existed before 1.2.0: removed from profiles.
        "retired": [quest_id(f"collection_{n['key']}") for n in C.NAMED] + [quest_id("proof_of_loyalty")]
                   + [quest_id(k) for k in C.PROOF_RETIRED],
        "objectives": objective_index,
    }
    return quests, loc


# ---------------------------------------------------------------------------
# Runtime tables and shared ids
# ---------------------------------------------------------------------------
def build_runtime():
    return {
        "traderId": TRADER_ID,
        "tiers": [dict(tier=t["tier"], name=t["name"], slots=t["slots"], loanCap=t["loan_cap"],
                       cut=t["cut"], interest=t["interest"], level=t["level"], rep=t["rep"],
                       upgradePrice=t["price"], personalTpl=personal_id(t["tier"]),
                       upgradeAssortId=assort_id(f"upgrade:{t['tier']}") if t["tier"] > 1 else None,
                       replaceAssortId=assort_id(f"replace:{t['tier']}"))
                  for t in C.TIERS],
        "looted": {str(t["tier"]): looted_id(t["tier"]) for t in C.LOOTED},
        "named": [dict(key=n["key"], name=n["name"], tpl=named_id(n["key"]), drainedTpl=drained_id(n["key"]),
                       roles=n["roles"], chance=n.get("chance"),
                       # 1.2.60: a squad of one role (Black Division): pity gives one carrier, not every copy
                       squad=n.get("squad", False),
                       # 1.2.34: a boss stash in a safe or cache (only bosses whose card quests ask for)
                       stash=n.get("in_quests", True), stashMaps=n.get("stash_maps", [])) for n in C.NAMED],
        "spawns": {
            "scavRoles": C.SCAV_ROLES,
            "raiderGuardRoles": C.RAIDER_GUARD_ROLES,
            "unnamedBossRoles": C.UNNAMED_BOSS_ROLES,
            "scav": C.SPAWNS["scav"],
            "pmc": pmc_rows_by_level(),
            "minnowBalance": C.SPAWNS["minnow_balance"],
            "raiderGuard": C.SPAWNS["raider_guard"],
            "boss": C.SPAWNS["boss"],
            "containers": C.CONTAINER_SPAWNS,
        },
        "barters": {assort_id(f"barter:{b['key']}"): dict(tier=b["cost"][0][0], min=b["min"])
                    for b in C.BARTERS + C.UNLOCK_BARTERS if b.get("min")},
        # 1.2.34 (lovedoctor): barters a hard quest opens for good, at any loyalty level (assort -> quest).
        "questUnlocks": {assort_id(f"barter:{b['key']}"): quest_id(b["quest"]) for b in C.UNLOCK_BARTERS},
        "seal": seal_id(),
        # 1.2.33 (lovedoctor): cards traded into barters count toward Akula's loyalty sales sum.
        "tradeValues": {**{looted_id(t["tier"]): t["sell"] for t in C.LOOTED},
                        **{named_id(n["key"]): n["payout"] for n in C.NAMED},
                        **{drained_id(n["key"]): n["payout"] for n in C.NAMED}},
        "economy": C.ECONOMY,
        "messages": C.MESSAGES,
    }


def minnow_share(level):
    """1.2.26 (lovedoctor): Minnow's share of PMC cards, a straight line from start to end."""
    mc = C.SPAWNS["minnow_curve"]
    span = mc["end_level"] - 1
    t = min(max(level - 1, 0), span) / span
    return mc["start"] + (mc["end"] - mc["start"]) * t


def pmc_rows_by_level():
    """One PMC row per player level up to the curve's end, plus one for every level beyond.
    Each takes chance, balance and the higher tiers' ratio from its bracket and adds Minnow."""
    end = C.SPAWNS["minnow_curve"]["end_level"]
    rows = []
    for level in range(1, end + 1):
        b = next(r for r in C.SPAWNS["pmc"] if r["min_level"] <= level <= r["max_level"])
        m = minnow_share(level)
        total = sum(b["weights"])
        weights = [round(m, 3)] + [round((100 - m) * w / total, 3) for w in b["weights"]]
        rows.append(dict(min_level=level, max_level=level if level < end else 999, chance=b["chance"],
                         tiers=[1] + b["tiers"], weights=weights, min=b["min"], max=b["max"]))
    return rows


def barter_minimums():
    """(assort id, looted card tpl, minimum balance) for every barter whose cards must carry money.
    The minimum applies to the first card tier in the cost, as the server checks (PickBarterCards)."""
    return [(assort_id(f"barter:{b['key']}"), looted_id(b["cost"][0][0]), b["min"])
            for b in C.BARTERS + C.UNLOCK_BARTERS if b.get("min")]


def portrait_hash():
    path = os.path.join(SERVER_DB, "res", "akula.png")
    if not os.path.exists(path):
        return ""
    with open(path, "rb") as f:
        return hashlib.sha256(f.read()).hexdigest()[:16]


def build_ids_cs(runtime):
    lines = [
        "// <auto-generated> by tools/generate.py. Do not edit. </auto-generated>",
        "namespace Akula.Shared;",
        "",
        "public static class AkulaIds",
        "{",
        f"    public const string Trader = \"{TRADER_ID}\";",
        f"    public const string Roubles = \"{C.ROUBLES}\";",
        f"    public static readonly string[] PersonalCards = {{ {', '.join(chr(34) + personal_id(t['tier']) + chr(34) for t in C.TIERS)} }};",
        f"    public static readonly string[] LootedCards = {{ {', '.join(chr(34) + looted_id(t['tier']) + chr(34) for t in C.LOOTED)} }};",
        f"    public static readonly string[] NamedCards = {{ {', '.join(chr(34) + named_id(n['key']) + chr(34) for n in C.NAMED)} }};",
        f"    public static readonly string[] DrainedCards = {{ {', '.join(chr(34) + drained_id(n['key']) + chr(34) for n in C.NAMED)} }};",
        f"    public static readonly string[] TierNames = {{ {', '.join(chr(34) + t['name'] + chr(34) for t in C.TIERS)} }};",
        f"    public static readonly int[] TierSlots = {{ {', '.join(str(t['slots']) for t in C.TIERS)} }};",
        f"    public static readonly double[] TierCut = {{ {', '.join(str(t['cut']) for t in C.TIERS)} }};",
        f"    public static readonly double[] TierInterest = {{ {', '.join(str(t['interest']) for t in C.TIERS)} }};",
        f"    public static readonly long[] TierLoanCap = {{ {', '.join(str(t['loan_cap']) for t in C.TIERS)} }};",
        f"    public const float SwipeSeconds = {C.ECONOMY['swipe_seconds']}f;",
        f"    public const int DueRaids = {C.ECONOMY['due_raids']};",
        f"    public const float RepairSeconds = {C.ECONOMY['repair_seconds']}f;",
        f"    public const string RepairTool = \"{C.ATM_REPAIR['tool']}\";",
        f"    public const string RepairPart = \"{C.ATM_REPAIR['part']}\";",
        "    public const string ConditionType = \"AkulaObjective\";",
        # 1.2.49 (lovedoctor): the tribute seal, shown first on Akula's trader screen.
        f"    public const string Seal = \"{seal_id()}\";",
        # 1.2.37 (lovedoctor): barters that want cards still carrying a balance show it on the deal screen.
        f"    public static readonly string[] BarterAssorts = {{ {', '.join(chr(34) + a + chr(34) for a, _, _ in barter_minimums())} }};",
        f"    public static readonly string[] BarterCardTpls = {{ {', '.join(chr(34) + t + chr(34) for _, t, _ in barter_minimums())} }};",
        f"    public static readonly long[] BarterMins = {{ {', '.join(str(m) for _, _, m in barter_minimums())} }};",
        # 1.3.1 (lovedoctor): fingerprint of server/db/res/akula.png. The client clears the game's cached
        # portrait once whenever this changes, so a new portrait shows without cleaning temp files by hand.
        f"    public const string PortraitHash = \"{portrait_hash()}\";",
        "}",
        "",
    ]
    return "\n".join(lines)


def copy_quest_images(quests, qdir):
    """1.2.69 (lovedoctor): art/quests -> CustomQuests/<trader>/Images. WTT-CommonLib serves each file
    there at /files/quest/icon/<name>. The folder is rebuilt every run, so a removed image does not linger."""
    src = os.path.join(ROOT, "art", "quests")
    dst = os.path.join(qdir, "Images")
    if os.path.isdir(dst):
        shutil.rmtree(dst)
    os.makedirs(dst)
    have = {}
    for fn in sorted(os.listdir(src)) if os.path.isdir(src) else []:
        stem, ext = os.path.splitext(fn)
        if ext.lower() in (".png", ".jpg", ".jpeg", ".bmp"):
            have[stem] = fn
    used = set(C.QUEST_IMAGE.values())
    missing = sorted(used - set(have))
    if missing:
        raise SystemExit(f"art/quests is missing quest images: {', '.join(missing)}")
    for stem in sorted(used):
        shutil.copyfile(os.path.join(src, have[stem]), os.path.join(dst, have[stem]))
    unknown = sorted(set(C.QUEST_IMAGE) - set(quests))
    if unknown:
        raise SystemExit(f"QUEST_IMAGE names quests that do not exist: {', '.join(unknown)}")
    plain = [q["QuestName"] for qid, q in quests.items() if qid not in C.QUEST_IMAGE]
    if plain:
        print(f"note: {len(plain)} quest(s) keep a vanilla icon: {', '.join(plain)}")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--spt", default=r"C:/SPTarkov/SPT 4.1", help="SPT install, for copying the portrait")
    args = ap.parse_args()

    runtime = build_runtime()
    write_json(os.path.join(SERVER_DB, "CustomItems", "akula_cards.json"), build_items())
    write_json(os.path.join(SERVER_DB, "base.json"), build_base())
    presets = load_presets(args.spt)
    assort = build_assort(presets)
    write_json(os.path.join(SERVER_DB, "assort.json"), assort)
    quests, qloc = build_quests(runtime, presets, assort)
    qdir = os.path.join(SERVER_DB, "CustomQuests", TRADER_ID)
    write_json(os.path.join(qdir, "Quests", "akula_quests.json"), quests)
    write_json(os.path.join(qdir, "Locales", "en.json"), qloc)
    write_json(os.path.join(qdir, "QuestAssort", "akula_questassort.json"),
               {"started": {}, "success": {}, "fail": {}})
    copy_quest_images(quests, qdir)

    ui = dict(C.UI)
    ui[f"{TRADER_ID} FullName"] = C.TRADER["full_name"]
    ui[f"{TRADER_ID} FirstName"] = C.TRADER["first_name"]
    ui[f"{TRADER_ID} Nickname"] = C.TRADER["nickname"]
    ui[f"{TRADER_ID} Location"] = C.TRADER["location"]
    ui[f"{TRADER_ID} Description"] = C.TRADER["description"]
    # Akula's mail goes through the locale tables too, so it can be translated.
    for key, text in C.MESSAGES.items():
        ui[f"akula_msg_{key}"] = text
    for i, tier in enumerate(C.TIERS, start=1):
        ui[f"akula_tier_{i}"] = tier["name"]
    write_json(os.path.join(SERVER_DB, "CustomLocales", "en.json"), ui)
    write_json(os.path.join(SERVER_DB, "akula_data.json"), runtime)

    # The portrait is only seeded with the stand-in when none exists: a custom
    # server/db/res/akula.png is never overwritten.
    src = os.path.join(args.spt, "SPT_Runtime", C.TRADER["avatar_source"])
    dst = os.path.join(SERVER_DB, "res", "akula.png")
    if not os.path.exists(dst):
        if os.path.exists(src):
            os.makedirs(os.path.dirname(dst), exist_ok=True)
            shutil.copyfile(src, dst)
        else:
            print(f"warning: portrait not found at {src}; add server/db/res/akula.png by hand")

    shared = os.path.join(ROOT, "shared", "AkulaIds.g.cs")
    os.makedirs(os.path.dirname(shared), exist_ok=True)
    with open(shared, "w", encoding="utf-8", newline="\n") as f:
        f.write(build_ids_cs(runtime))

    print(f"trader {TRADER_ID}: {len(quests)} quests, {len(build_items())} items generated")


if __name__ == "__main__":
    main()
