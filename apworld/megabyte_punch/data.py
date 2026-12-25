"""Static game data shared by the world and the client. Keep ID assignments stable."""
import json
import pkgutil
import re
from typing import Dict, List, NamedTuple, Optional, Tuple

from .game_data import CAPSULE_SCENES, CHESTS, DRILL_PARTS, PAINT_NAMES, PART_NAMES, PART_SOURCES, TRIGGER_SCENES

GAME_NAME = "Megabyte Punch"
BASE_ID = 7_350_000
BRIDGE_PORT = 47123
MOD_PROTOCOL = 3    # raise when a seed needs a newer client and mod
# the only place the version is written; build.ps1 checks that the mod carries the same one
WORLD_VERSION: str = json.loads(pkgutil.get_data(__package__, "archipelago.json").decode("utf-8"))["world_version"]


class Level(NamedTuple):
    index: int      # GameHandler.atLevel
    name: str
    boss: str


LEVELS: List[Level] = [
    Level(0, "Electro Caves", "Warlord Bouldar"),
    Level(1, "Lost Megaclopolis", "General HB-02"),
    Level(2, "Ancient Tech Ruins", "Grand Khotep Scarb"),
    Level(3, "Subprogram Deadlands", "Grand Khotep Muer"),
    Level(4, "Frostbyte Deep", "Ice-Beak Assassins"),
    Level(5, "Steampump", "General HB-03"),
    Level(6, "Final Showdown", "Final Boss"),
]

TOURNAMENT_ACCESS = 3   # the tournament is always open, but logic expects a few levels' worth of parts first
GOAL_KEY = "clear:Lvl6Fight1"
NUM_COLORS = 30
MAX_TOURNAMENT_WINS = 25    # one check per whole tournament won (8 rounds); 25 tournament prizes


def scene_access(scene: str) -> int:
    """Progressive Level Access items needed to reach a scene. Mirrors the hub door layout in the game data
    (Hub N opens levels <= N; the mod refuses to start a level above the player's access)."""
    m = re.match(r"Lvl(\d)", scene)
    if m:
        return int(m.group(1))
    m = re.match(r"Hub(\d)$", scene)
    if m:
        return int(m.group(1))
    if scene == "SubHubTreasureChamber":
        return 2
    if scene == "SubHubTreasureFrostTower":
        return 5
    if scene in ("SubHubCredits", "Hub7"):
        return 6
    if scene == "Tournament":
        return TOURNAMENT_ACCESS
    if scene.startswith("Shop:"):
        return int(scene[5:])   # shop stock unlocked by that many Level Access items (see the mod's shop hook)
    return 0   # houses and the shop are reachable from the first hub


def scene_label(scene: str) -> str:
    m = re.match(r"Lvl(\d)(Stage|Fight)(\d?)", scene)
    if m:
        lvl = LEVELS[int(m.group(1))].name
        if m.group(2) == "Stage":
            return f"{lvl} Stage {int(m.group(3)) + 1}"
        return f"{lvl} Boss Arena" + (f" {int(m.group(3)) + 1}" if m.group(3) else "")
    return {
        "SubHubTreasureChamber": "Treasure Chamber", "SubHubTreasureFrostTower": "Frost Tower",
        "SubHubHouse": "Your House", "SubHubShop": "Shop", "SubHubCredits": "Credits Room",
        "SubHubHouse7": "Hermit's Hideout", "Hub0": "Hub", "Hub2": "Hub (Ruins Gate)", "Hub4": "Hub (Frost Gate)",
    }.get(scene, scene)


class Loc(NamedTuple):
    name: str
    key: str            # what the mod reports
    access: int         # Progressive Level Access needed
    excluded: bool = False   # filler only (grindy, or only reachable after the goal)


# stage / boss clears
def _clear_locations() -> List[Loc]:
    """Named "<scene> - <what>" like every other location."""
    out: List[Loc] = []
    for lvl in LEVELS[:6]:
        for stage in range(3):
            scene = f"Lvl{lvl.index}Stage{stage}"
            out.append(Loc(f"{scene_label(scene)} - Stage Clear", f"clear:{scene}", lvl.index))
        scene = f"Lvl{lvl.index}Fight"
        out.append(Loc(f"{scene_label(scene)} - Defeat {lvl.boss}", f"clear:{scene}", lvl.index))
    out.append(Loc(f"{scene_label('Lvl6Stage0')} - Stage Clear", "clear:Lvl6Stage0", 6))
    out.append(Loc(f"{scene_label('Lvl6Fight0')} - Defeat the Emperor (Phase 1)", "clear:Lvl6Fight0", 6))
    out.append(Loc(f"{scene_label('Lvl6Stage1')} - Stage Clear", "clear:Lvl6Stage1", 6))
    return out


CLEAR_LOCATIONS = _clear_locations()


# color capsules
def color_item_name(n: int) -> str:
    """The paint's name from the game's paint menu (falls back to its number)."""
    if n < len(PAINT_NAMES) and PAINT_NAMES[n] and PAINT_NAMES.count(PAINT_NAMES[n]) == 1:
        return f"Paint: {PAINT_NAMES[n]}"
    return f"Paint Color {n + 1}"


def color_location_name(n: int) -> str:
    return f"{scene_label(CAPSULE_SCENES[n])} - Color Capsule {n + 1}"


COLOR_LOCATIONS = [Loc(color_location_name(n), f"color:{n}", scene_access(CAPSULE_SCENES[n]),
                       excluded=CAPSULE_SCENES[n] == "SubHubCredits") for n in range(NUM_COLORS)]


# chests
def _chest_locations() -> List[Loc]:
    out, counters = [], {}
    for key, scene, kind in CHESTS:
        label = scene_label(scene)
        tag = (label, kind)
        counters[tag] = counters.get(tag, 0) + 1
        what = "Part Chest" if kind == "part" else "Bit Chest"
        out.append(Loc(f"{label} - {what} {counters[tag]}", key, scene_access(scene)))
    return out


CHEST_LOCATIONS = _chest_locations()
CHEST_KIND = {key: kind for key, _, kind in CHESTS}

# parts
# Internal prefab names from Resources/Parts/BodyParts (excluding defaults, unobtainable, and final-boss skeleton parts).
# Casing must match the in-game GameObject names (the save compares names case-sensitively).
PART_PREFABS: List[str] = [
    "AeroStabilizer", "BatShld", "bombHead", "boxerArm", "boxerChest", "boxerHead", "boxerHip", "boxerLeg",
    "boxerShld", "DrillBossArm", "DrillBossArmDrill", "DrillBossChest", "DrillBossHead", "DrillBossHip",
    "DrillBossLeg", "DrillBossNewHead", "DrillBossShld", "FalcionHead", "flyHead", "flyShld", "FrostSoldierHead",
    "FrostSoldierLeg", "FrostSoldierShld", "geokaArm", "geokaChest", "geokaHead", "geokaHip", "geokaLeg",
    "geokaShld", "GhostHelmetHead", "GlueGunLeg", "HoodyHead", "HoodyShld", "IceBossArmClaw",
    "IceBossArmMiniRocket", "IceBossChest", "IceBossHead", "IceBossHip", "IceBossLeg", "IceBossShld",
    "KnuckleArm", "KnuckleChest", "KnuckleHead", "KnuckleHip", "KnuckleLeg", "KnuckleShld", "KoekenpanHead",
    "LCDHead", "MBPArm", "MeteorHead", "MeteorLeg", "MineworkerHead", "MineworkerLeg", "MinigunArm",
    "MiniRocketChest", "MiniRocketHip", "miscArm_Blaster", "MPGuardArm", "MPGuardChest", "MPGuardHead",
    "MPGuardHip", "MPGuardLeg", "MPGuardShoulder", "PlateArm", "PlateChest", "PlateHip", "PlateLeg", "PlateShld",
    "PomusHead", "PomusLeg", "PraetonArm", "PraetonShld", "psychArm", "psychChest", "psychHead", "psychHip",
    "PsychicBossArm", "PsychicBossChest", "PsychicBossHead", "PsychicBossHip", "PsychicBossLeg",
    "PsychicBossShld", "psychLeg", "psychShld", "RangedBossArm", "RangedBossChest", "RangedBossHead",
    "RangedBossHead2", "RangedBossHip", "RangedBossLeg", "RangedBossShld", "ScalonHead", "SkellyArm",
    "SkellyBossArm", "SkellyBossChest", "SkellyBossHead", "SkellyBossHip", "SkellyBossLeg", "SkellyBossShld",
    "SkellyChest", "SkellyHead", "SkellyHip", "SkellyLeg", "SkellyShld", "SkellySpinLeg", "slasherArm",
    "slasherChest", "slasherHead", "slasherHip", "slasherLeg", "slasherShld", "smithArm", "smithChest",
    "smithHammerArm", "smithHead", "smithHip", "smithLeg", "smithShld", "SniperArm", "SpeakerChest",
    "SteamZombieArm", "SteamZombieChest", "SteamZombieHead", "SteamZombieHip", "SteamZombieLeg",
    "SteamZombieShld", "subArm", "subArmShield", "subChest_launch", "subHead", "subLeg", "TailHip",
    "ValkEmperorArm", "ValkEmperorChest", "ValkEmperorHead", "ValkEmperorHip", "ValkEmperorLeg",
    "ValkEmperorShld", "VeloxArm", "VeloxChest", "VeloxHead", "VeloxHip", "VeloxLeg", "wormhead",
]


def _prefab_words(prefab: str) -> str:
    s = prefab.replace("_", " ")
    s = re.sub(r"Shld\b", "Shoulder", s)
    s = re.sub(r"([a-z0-9])([A-Z])", r"\1 \2", s)
    s = re.sub(r"([A-Z]+)([A-Z][a-z])", r"\1 \2", s)
    s = s.replace("head", " Head") if s.islower() else s
    s = " ".join(w[:1].upper() + w[1:] for w in s.split())
    return s


def _part_display_names() -> Dict[str, str]:
    """prefab -> the name the game shows in its collection screen. Parts that share an in-game name get the
    prefab spelled out in brackets so every item stays unique."""
    shown = {p: PART_NAMES.get(p) or _prefab_words(p) for p in PART_PREFABS}
    counts: Dict[str, int] = {}
    for n in shown.values():
        counts[n] = counts.get(n, 0) + 1
    return {p: (n if counts[n] == 1 else f"{n} ({_prefab_words(p)})") for p, n in shown.items()}


PART_DISPLAY = _part_display_names()


def pretty_part(prefab: str) -> str:
    return PART_DISPLAY[prefab]


PART_ITEM_NAMES: Dict[str, str] = {f"Part: {pretty_part(p)}": p for p in PART_PREFABS}
assert len(PART_ITEM_NAMES) == len(PART_PREFABS), "part display names must be unique"
# a tutorial NPC in the intro hub drops this part and the tutorial needs it equipped: always a starting item
TUTORIAL_PART = "subChest_launch"
# any one drilling part (Drill Arm, Drill Leg, Velox Chest) is needed to get past Electro Caves
DRILL_ITEMS = [f"Part: {pretty_part(p)}" for p in DRILL_PARTS]
TUTORIAL_PART_ITEM = f"Part: {pretty_part(TUTORIAL_PART)}"


def part_access(prefab: str) -> Optional[int]:
    scenes = PART_SOURCES.get(prefab)
    return min(scene_access(s) for s in scenes) if scenes else None


def part_source_access(prefab: str) -> Tuple[Optional[int], Optional[int]]:
    """(Level Access tier of the earliest stage / room / tournament source, Level Access that puts the part in the
    shop's stock); either is None when the part has no such source. Stage tiers past Electro Caves also need a
    drilling part; the shop (in the first hub) does not."""
    tiers = [scene_access(s) for s in PART_SOURCES.get(prefab, []) if not s.startswith("Shop:")]
    shop = [scene_access(s) for s in PART_SOURCES.get(prefab, []) if s.startswith("Shop:")]
    return (min(tiers) if tiers else None), (min(shop) if shop else None)


PART_LOCATIONS = [Loc(f"Find {pretty_part(p)}", f"part:{p}", part_access(p))
                  for p in PART_PREFABS if part_access(p) is not None]


# achievements
class Ach(NamedTuple):
    enum: str
    title: str
    access: int
    tier: str       # "standard" or "all" (hard: grindy / skill / random; never progression)


_A = TRIGGER_SCENES
ACHIEVEMENTS: List[Ach] = [
    Ach("Ach_Defeat_Bouldar", "Defeat Warlord Bouldar", 0, "standard"),
    Ach("Ach_Defeat_HB02", "Defeat General HB-02", 1, "standard"),
    Ach("Ach_Defeat_Scarb", "Defeat Grand Khotep Scarb", 2, "standard"),
    Ach("Ach_Defeat_Muer", "Defeat Grand Khotep Muer", 3, "standard"),
    Ach("Ach_Defeat_IceBeak", "Defeat the Ice-Beak Assassins", 4, "standard"),
    Ach("Ach_Defeat_HB03", "Defeat General HB-03", 5, "standard"),
    Ach("Ach_Defeat_EmperorP1", "Defeat the Emperor (Phase 1)", 6, "standard"),
    Ach("Ach_Defeat_EmperorP2", "Defeat the Emperor (Phase 2)", 6, "standard"),
    Ach("Ach_Complete_Adventure", "Complete the Adventure", 6, "standard"),
    Ach("Ach_Get_MBPArm", "Find the Megabyte Punch Arm", scene_access("SubHubTreasureChamber"), "standard"),
    Ach("Ach_Find_FlyingRuins", "Find the Flying Ruins", scene_access(_A["AchievementTriggerScript_ruins"]), "standard"),
    Ach("Ach_Find_Hidden_Level", "Find the Hidden Level", scene_access(_A["AchievementTriggerScript_HiddenLevel"]), "standard"),
    Ach("Ach_Complete_ChallengeLevel", "Complete the Challenge Level",
        scene_access(_A["AchievementTriggerScript_challengelevel"]), "standard"),
    Ach("Ach_Win_Tournament", "Win a Tournament", TOURNAMENT_ACCESS, "standard"),
    Ach("Ach_Speed_Run_Level1", "Clear Electro Caves Stage 1 in 30 Seconds", 0, "standard"),
    Ach("Ach_Destroy_100_enemies", "Destroy 100 Enemies", 1, "standard"),
    Ach("Ach_Destroy_500_enemies", "Destroy 500 Enemies", 3, "standard"),
    Ach("Ach_Kilobyte", "Collect 1024 Bits", 3, "standard"),
    Ach("Ach_DefeatBoss_NoDeath", "Defeat the Emperor Without Losing a Life", 6, "all"),
    Ach("Ach_Win_Tournament_NoDeath", "Win a Tournament Without Losing a Life", TOURNAMENT_ACCESS, "all"),
    Ach("Ach_Win_Tournament_NoAbility", "Win a Tournament Without Abilities", TOURNAMENT_ACCESS, "all"),
    Ach("Ach_All_Tournament_Parts", "Win Every Tournament Prize", TOURNAMENT_ACCESS, "all"),
    Ach("Ach_Destroy_1000_enemies", "Destroy 1000 Enemies", 3, "all"),
    Ach("Ach_BigSpender", "Spend 2000 Bits in the Shop", 2, "all"),
    Ach("Ach_Shield_Breaker", "Break 20 Enemy Shields", 2, "all"),
    Ach("Ach_Bouncy_Bounce", "Bounce 10 Times in a Row", 6, "all"),
    Ach("Ach_Air_Jumps", "Use 4 Air Jumps in a Row", 6, "all"),
    Ach("Ach_Lethal_League", "Reflect a Projectile 10 Times", 6, "all"),
    Ach("Ach_GetAllParts", "Collect 150 Parts", 6, "all"),
    Ach("Ach_GetAllColors", "Collect All 30 Colors", 6, "all"),   # only when color capsules are not shuffled
]
# Enum order in AchievementHandler.Achievement (ids are stable per enum value). Ach_Bomb_Shovel is never awarded.
ACH_ENUM = ["Ach_Kilobyte", "Ach_Defeat_Bouldar", "Ach_Defeat_HB02", "Ach_Defeat_Scarb", "Ach_Defeat_Muer",
            "Ach_Defeat_IceBeak", "Ach_Defeat_HB03", "Ach_Defeat_EmperorP1", "Ach_Defeat_EmperorP2",
            "Ach_Win_Tournament", "Ach_Win_Tournament_NoDeath", "Ach_Complete_Adventure", "Ach_DefeatBoss_NoDeath",
            "Ach_GetAllParts", "Ach_GetAllColors", "Ach_Get_MBPArm", "Ach_Find_FlyingRuins",
            "Ach_Complete_ChallengeLevel", "Ach_BigSpender", "Ach_Destroy_1000_enemies", "Ach_Destroy_500_enemies",
            "Ach_Destroy_100_enemies", "Ach_Win_Tournament_NoAbility", "Ach_Shield_Breaker", "Ach_Bouncy_Bounce",
            "Ach_Bomb_Shovel", "Ach_Air_Jumps", "Ach_Speed_Run_Level1", "Ach_Lethal_League", "Ach_Find_Hidden_Level",
            "Ach_All_Tournament_Parts"]
ACHIEVEMENT_LOCATIONS = [Loc(f"Achievement: {a.title}", f"ach:{a.enum}", a.access)
                         for a in ACHIEVEMENTS]
ACH_TIER = {f"ach:{a.enum}": a.tier for a in ACHIEVEMENTS}

# tournament: whole tournaments (all 8 rounds) won in this slot
TOURNAMENT_LOCATIONS = [Loc(f"Tournament Win {n}", f"tourney:{n}", TOURNAMENT_ACCESS)
                        for n in range(1, MAX_TOURNAMENT_WINS + 1)]

# id tables
ITEM_LEVEL_ACCESS = "Progressive Level Access"
ITEM_BITS = "Bit Bundle"

# item name -> effect key the mod understands. Item ids follow this order: only append.
TRAPS: Dict[str, str] = {
    "Damage Trap": "damage",
    "Enemy Trap": "enemy",
    "Part Shuffle Trap": "shuffle",
    "Gravity Trap": "gravity",
    "Reverse Trap": "reverse",
}
BOOSTS: Dict[str, str] = {
    "Overclock": "overclock",
}
EFFECTS: Dict[str, str] = {**TRAPS, **BOOSTS}

ITEM_IDS: Dict[str, int] = {ITEM_LEVEL_ACCESS: BASE_ID, ITEM_BITS: BASE_ID + 1}
ITEM_IDS.update({name: BASE_ID + 50 + i for i, name in enumerate(TRAPS)})
ITEM_IDS.update({name: BASE_ID + 70 + i for i, name in enumerate(BOOSTS)})
ITEM_IDS.update({color_item_name(n): BASE_ID + 100 + n for n in range(NUM_COLORS)})
ITEM_IDS.update({name: BASE_ID + 200 + i for i, name in enumerate(PART_ITEM_NAMES)})

LOCATION_IDS: Dict[str, int] = {}
LOCATION_IDS.update({loc.name: BASE_ID + i for i, loc in enumerate(CLEAR_LOCATIONS)})
LOCATION_IDS.update({loc.name: BASE_ID + 100 + n for n, loc in enumerate(COLOR_LOCATIONS)})
LOCATION_IDS.update({loc.name: BASE_ID + 400 + n for n, loc in enumerate(TOURNAMENT_LOCATIONS, start=1)})
LOCATION_IDS.update({loc.name: BASE_ID + 1000 + i for i, loc in enumerate(CHEST_LOCATIONS)})
LOCATION_IDS.update({loc.name: BASE_ID + 2000 + PART_PREFABS.index(loc.key[5:]) for loc in PART_LOCATIONS})
LOCATION_IDS.update({loc.name: BASE_ID + 3000 + ACH_ENUM.index(loc.key[4:]) for loc in ACHIEVEMENT_LOCATIONS})

ALL_KEYED_LOCATIONS: List[Loc] = (CLEAR_LOCATIONS + COLOR_LOCATIONS + CHEST_LOCATIONS + PART_LOCATIONS + ACHIEVEMENT_LOCATIONS
                                  + TOURNAMENT_LOCATIONS)
# mod key -> location name
KEY_TO_LOCATION: Dict[str, str] = {loc.key: loc.name for loc in ALL_KEYED_LOCATIONS}
LOCATION_TO_KEY: Dict[str, str] = {v: k for k, v in KEY_TO_LOCATION.items()}
assert len(KEY_TO_LOCATION) == len(ALL_KEYED_LOCATIONS), "duplicate location keys"
assert len(set(LOCATION_IDS.values())) == len(LOCATION_IDS), "duplicate location ids"
