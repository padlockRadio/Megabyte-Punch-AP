from typing import Any, Dict, List

from BaseClasses import Item, ItemClassification, Location, LocationProgressType, Region, Tutorial
from Options import OptionError
from worlds.AutoWorld import WebWorld, World
from worlds.LauncherComponents import Component, Type, components, launch_subprocess

from .data import (ACH_TIER, ACHIEVEMENT_LOCATIONS, BOOSTS, CHEST_KIND, CHEST_LOCATIONS, CLEAR_LOCATIONS,
                   COLOR_LOCATIONS, DRILL_ITEMS, GAME_NAME, ITEM_BITS, ITEM_IDS, ITEM_LEVEL_ACCESS, LEVELS, LOCATION_IDS,
                   MOD_PROTOCOL, NUM_COLORS, PART_ITEM_NAMES, PART_LOCATIONS, TOURNAMENT_ACCESS, TOURNAMENT_LOCATIONS, TRAPS,
                   TUTORIAL_PART_ITEM, WORLD_VERSION, Loc, color_item_name, part_source_access)
from .options import MegabytePunchOptions

EVENT_BOSS = "Final Boss Defeated"
EVENT_TOURNAMENT = "Tournaments Won"
NOT_IN_ACHIEVEMENTS = ItemClassification.progression | ItemClassification.trap


def launch_client(*args: str) -> None:
    from .client import launch
    launch_subprocess(launch, name="MegabytePunchClient", args=args)


components.append(Component("Megabyte Punch Client", func=launch_client, component_type=Type.CLIENT,
                            game_name=GAME_NAME, supports_uri=True))


class MegabytePunchWeb(WebWorld):
    theme = "partyTime"
    tutorials = [Tutorial(
        "Multiworld Setup Guide",
        "Installing the Megabyte Punch mod and connecting to Archipelago.",
        "English",
        "setup_en.md",
        "setup/en",
        ["padlockRadio"],
    )]


class MegabytePunchItem(Item):
    game = GAME_NAME


class MegabytePunchLocation(Location):
    game = GAME_NAME


class MegabytePunchWorld(World):
    """Megabyte Punch is a brawler/platformer where you build your fighter from the parts of defeated robots.
    In this randomizer, access to each level and every body part are items. Stage clears, boss kills, finding
    each body part, color capsules, chests and achievements send checks."""
    game = GAME_NAME
    web = MegabytePunchWeb()
    options_dataclass = MegabytePunchOptions
    options: MegabytePunchOptions
    topology_present = False

    item_name_to_id = ITEM_IDS
    location_name_to_id = LOCATION_IDS
    item_name_groups = {
        "Parts": set(PART_ITEM_NAMES),
        "Colors": {color_item_name(n) for n in range(NUM_COLORS)},
        "Traps": set(TRAPS),
        "Boosts": set(BOOSTS),
    }
    location_name_groups = {
        "Stage Clears": {loc.name for loc in CLEAR_LOCATIONS},
        "Color Capsules": {loc.name for loc in COLOR_LOCATIONS},
        "Chests": {loc.name for loc in CHEST_LOCATIONS},
        "Part Chests": {loc.name for loc in CHEST_LOCATIONS if CHEST_KIND[loc.key] == "part"},
        "Parts": {loc.name for loc in PART_LOCATIONS},
        "Achievements": {loc.name for loc in ACHIEVEMENT_LOCATIONS},
        "Tournament": {loc.name for loc in TOURNAMENT_LOCATIONS},
    }

    def active_locations(self) -> List[Loc]:
        o = self.options
        locs: List[Loc] = list(CLEAR_LOCATIONS)
        if o.color_sanity:
            locs += COLOR_LOCATIONS
        if o.chest_sanity == o.chest_sanity.option_all:
            locs += CHEST_LOCATIONS
        elif o.chest_sanity == o.chest_sanity.option_part_chests:
            locs += [loc for loc in CHEST_LOCATIONS if CHEST_KIND[loc.key] == "part"]
        locs += PART_LOCATIONS
        locs += TOURNAMENT_LOCATIONS[:o.tournament_wins.value]
        for loc in ACHIEVEMENT_LOCATIONS:
            if not (o.hard_achievements if ACH_TIER[loc.key] == "all" else o.achievements):
                continue
            if loc.key == "ach:Ach_GetAllColors" and o.color_sanity:
                continue   # shuffled colors never trigger the vanilla "all colors" check
            locs.append(loc)
        return locs

    def generate_early(self) -> None:
        goal, wins = self.options.goal, self.options.tournament_wins.value
        if goal == goal.option_tournament and wins == 0:
            raise OptionError(f"{GAME_NAME} ({self.player_name}): Goal Tournament needs Tournament Wins of at least 1")
        # Both with 0 Tournament Wins is the final boss alone
        self.goal_boss = goal != goal.option_tournament
        self.goal_tournament = goal == goal.option_tournament or (goal == goal.option_both and wins > 0)
        # everything past Electro Caves needs a drilling part: keep one in this world's sphere 1
        self.multiworld.local_early_items[self.player][self.random.choice(DRILL_ITEMS)] = 1

    def create_regions(self) -> None:
        player = self.player
        menu = Region("Menu", player, self.multiworld)
        self.multiworld.regions.append(menu)

        # one region per number of Progressive Level Access items held
        tiers: List[Region] = []
        for n in range(7):
            region = Region(f"Level Access {n}", player, self.multiworld)
            self.multiworld.regions.append(region)
            if n == 0:
                menu.connect(region, "Start")
            else:
                # every level past Electro Caves also needs any one drilling part
                menu.connect(region, f"Hold {n} Level Access",
                             lambda state, k=n: state.has(ITEM_LEVEL_ACCESS, player, k)
                             and state.has_any(DRILL_ITEMS, player))
            tiers.append(region)

        any_item = self.options.achievement_item_pool == self.options.achievement_item_pool.option_any
        for loc in self.active_locations():
            if loc.key.startswith("part:"):
                # in logic from its earliest source: a stage/room tier (drill needed past Electro Caves) or the shop
                # (first hub, Level Access alone)
                region = menu
                location = MegabytePunchLocation(player, loc.name, LOCATION_IDS[loc.name], region)
                tier, shop = part_source_access(loc.key[5:])
                location.access_rule = (lambda state, t=tier, s=shop:
                                        (s is not None and state.has(ITEM_LEVEL_ACCESS, player, s))
                                        or (t is not None and state.has(ITEM_LEVEL_ACCESS, player, t)
                                            and (t == 0 or state.has_any(DRILL_ITEMS, player))))
            else:
                region = tiers[loc.access]
                location = MegabytePunchLocation(player, loc.name, LOCATION_IDS[loc.name], region)
            if loc.excluded:
                location.progress_type = LocationProgressType.EXCLUDED
            if loc.key.startswith("ach:"):
                if ACH_TIER[loc.key] == "all" and any_item:
                    # hard achievements (skill, grind, "collect every part") never hold progression
                    location.item_rule = lambda item: not item.advancement
                elif not any_item:
                    # Achievement Item Pool "Filler and Useful": no progression, no traps
                    location.item_rule = lambda item: not (item.classification & NOT_IN_ACHIEVEMENTS)
            region.locations.append(location)

        # goal events
        if self.goal_boss:
            boss = MegabytePunchLocation(player, "Defeat the Final Boss", None, tiers[6])
            boss.place_locked_item(MegabytePunchItem(EVENT_BOSS, ItemClassification.progression, None, player))
            tiers[6].locations.append(boss)
        if self.goal_tournament:
            wins = self.options.tournament_wins.value
            cup = MegabytePunchLocation(player, f"Win {wins} Tournament" + ("s" if wins != 1 else ""), None,
                                        tiers[TOURNAMENT_ACCESS])
            cup.place_locked_item(MegabytePunchItem(EVENT_TOURNAMENT, ItemClassification.progression, None, player))
            tiers[TOURNAMENT_ACCESS].locations.append(cup)

    def create_item(self, name: str) -> MegabytePunchItem:
        if name == ITEM_LEVEL_ACCESS or name in DRILL_ITEMS:
            cls = ItemClassification.progression
        elif name in PART_ITEM_NAMES:
            cls = ItemClassification.useful
        elif name in TRAPS:
            cls = ItemClassification.trap
        else:
            cls = ItemClassification.filler
        return MegabytePunchItem(name, cls, ITEM_IDS[name], self.player)

    def get_filler_item_name(self) -> str:
        return ITEM_BITS

    def lock_level_access(self) -> None:
        """The Level Access that opens level k+1 always lies in level k, so level k+1 is sphere k+1."""
        unfilled = self.multiworld.get_unfilled_locations(self.player)
        for k in range(6):
            prefix = LEVELS[k].name + " "
            spots = [loc for loc in unfilled if loc.name.startswith(prefix) and loc.item is None
                     and loc.progress_type != LocationProgressType.EXCLUDED]
            if not spots:
                raise RuntimeError(f"{GAME_NAME}: no location in {LEVELS[k].name} for Level Access {k + 1}")
            self.random.choice(spots).place_locked_item(self.create_item(ITEM_LEVEL_ACCESS))

    def create_items(self) -> None:
        self.lock_level_access()
        pool: List[MegabytePunchItem] = []
        if self.options.color_sanity:
            pool += [self.create_item(color_item_name(n)) for n in range(NUM_COLORS)]

        open_slots = len(self.multiworld.get_unfilled_locations(self.player)) - len(pool)
        if open_slots < 0:
            raise RuntimeError(f"{GAME_NAME}: not enough locations for the required items")
        # the tutorial cannot be finished without equipping its part, so that one is a starting item
        self.multiworld.push_precollected(self.create_item(TUTORIAL_PART_ITEM))
        shuffled = [p for p in PART_ITEM_NAMES if p != TUTORIAL_PART_ITEM]
        pool += [self.create_item(p) for p in shuffled]
        open_slots -= len(shuffled)
        excluded = sum(1 for loc in self.multiworld.get_unfilled_locations(self.player)
                       if loc.progress_type == LocationProgressType.EXCLUDED)
        if open_slots < 0 or open_slots < excluded:
            raise RuntimeError(f"{GAME_NAME}: not enough locations for every body part")
        traps = self.trap_names(open_slots)
        pool += [self.create_item(t) for t in traps]
        boosts = (open_slots - len(traps)) * self.options.overclock_chance.value // 100
        pool += [self.create_item("Overclock") for _ in range(boosts)]
        pool += [self.create_item(ITEM_BITS) for _ in range(open_slots - len(traps) - boosts)]
        self.multiworld.itempool += pool

    def trap_weights(self) -> Dict[str, int]:
        o = self.options
        sliders = {"Damage Trap": o.damage_trap_weight, "Enemy Trap": o.enemy_trap_weight,
                   "Part Shuffle Trap": o.part_shuffle_trap_weight, "Gravity Trap": o.gravity_trap_weight,
                   "Reverse Trap": o.reverse_trap_weight}
        return {name: sliders[name].value for name in TRAPS}

    def trap_names(self, filler_slots: int) -> List[str]:
        if not self.options.traps:
            return []
        weights = self.trap_weights()
        names = [n for n, w in weights.items() if w > 0]
        count = filler_slots * self.options.trap_chance.value // 100
        if not names or count <= 0:
            return []
        return self.random.choices(names, weights=[weights[n] for n in names], k=count)

    def set_rules(self) -> None:
        player = self.player
        needed = [EVENT_BOSS] * self.goal_boss + [EVENT_TOURNAMENT] * self.goal_tournament
        self.multiworld.completion_condition[player] = lambda state: state.has_all(needed, player)

    def fill_slot_data(self) -> Dict[str, Any]:
        return {
            "color_sanity": bool(self.options.color_sanity.value),
            "chest_sanity": self.options.chest_sanity.value,
            "achievements": bool(self.options.achievements.value),
            "hard_achievements": bool(self.options.hard_achievements.value),
            "bits_per_bundle": self.options.bits_per_bundle.value,
            "tournament_wins": self.options.tournament_wins.value,
            "tournament_goal_wins": max(1, self.options.tournament_wins.value),
            # the goal the client checks: 0 final boss, 1 tournament, 2 both (Both with 0 wins is sent as 0)
            "goal": 2 if self.goal_boss and self.goal_tournament else 1 if self.goal_tournament else 0,
            "new_part_boost": bool(self.options.new_part_boost.value),
            "death_link": bool(self.options.death_link.value),
            "death_link_trigger": self.options.death_link_trigger.value,
            "mod_protocol": MOD_PROTOCOL,
            "world_version": WORLD_VERSION,
        }
