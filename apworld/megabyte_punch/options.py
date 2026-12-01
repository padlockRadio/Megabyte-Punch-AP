from dataclasses import dataclass

from Options import Choice, DeathLink, DefaultOnToggle, PerGameCommonOptions, Range, Toggle

# Docstrings go through inspect.cleandoc: each keeps one line at the base indentation so the "Choices:" lines
# stay indented in the YAML template.


class Goal(Choice):
    """What completes your game.
    Choices:
        Final Boss: Defeat the Emperor
        Tournament: Finish X number of 8 round Tournaments (X = Tournament Wins, must be 1 or more if enabled)
        Both: Both goals (with Tournament Wins 0, only the final boss)"""
    display_name = "Goal"
    option_final_boss = 0
    option_tournament = 1
    option_both = 2
    default = 0


class TournamentWins(Range):
    """The number of tournament wins to achieve. A tournament win is finishing all 8 rounds in a row. 
    Every tournament win is a check, and the Tournament goal needs X many wins. Minimum 1 if Tournament goal 
    is enabled"""
    display_name = "Tournament Wins"
    range_start = 0
    range_end = 25
    default = 1


class Colorsanity(DefaultOnToggle):
    """Shuffles colors into the multiworld. Color Capsules become locations."""
    display_name = "Colorsanity"


class Chestsanity(Choice):
    """Which treasure chests are checks. Parts dropped by part chests will always be checks.
    Enabling this grants an additional check for breaking the chest itself.
    Choices:
        Off: Breaking a chest gives no check. Parts dropped by part chests are still checks.
        Part Chests: The 61 golden part chests are checks.
        All: All 299 chests are checks (the 61 part chests and the 238 bit chests)."""
    display_name = "Chestsanity"
    option_off = 0
    option_part_chests = 1
    option_all = 2
    default = 0


class Achievements(Toggle):
    """Earning one of the 18 regular achievements sends a check: bosses, secrets, a tournament win, the Electro Caves
    speed run, and moderate kill/bit counts."""
    display_name = "Achievements"


class HardAchievements(Toggle):
    """Earning one of the 12 hard achievements sends a check: skill, grind and random ones (no-death and no-ability
    tournament wins, every tournament prize, big kill counts, ...)"""
    display_name = "Hard Achievements"


class AchievementItemPool(Choice):
    """Decides what item types can land behind achievements.
    Choices:
        Filler and Useful: Only filler and useful items (no progression, no traps).
        Any: Any item. Hard achievements still never hold progression items."""
    display_name = "Achievement Item Pool"
    option_filler_and_useful = 0
    option_any = 1
    default = 0


class NewPartBoost(Toggle):
    """Parts you have not sent the location check for become 10x more likely to drop from part chests and random
    enemy drops. Heavily reduces grind."""
    display_name = "New Part Drop Boost"


class BitsPerBundle(Range):
    """How many bits each Bit Bundle filler item gives."""
    display_name = "Bits per Bundle"
    range_start = 10
    range_end = 500
    default = 50


class OverclockChance(Range):
    """Percentage of the filler items replaced with Overclocks. An Overclock makes your
    hits do 1.5x damage for 30 seconds, as soon as you are in control of your fighter in the adventure mode"""
    display_name = "Overclock Chance"
    range_start = 0
    range_end = 20
    default = 3


class Traps(DefaultOnToggle):
    """Put traps in the item pool. When off, there are no traps."""
    display_name = "Traps"


class TrapChance(Range):
    """Percentage of the filler items (Bit Bundles) that are replaced with traps (when Traps is on). Traps go off
    as soon as you are in control of your fighter in the adventure; until then they wait."""
    display_name = "Trap Chance"
    range_start = 0
    range_end = 100
    default = 20


class TrapWeight(Range):
    range_start = 0
    range_end = 10
    default = 5


class DamageTrapWeight(TrapWeight):
    """How often Damage Trap is picked, relative to the other traps (0 = never). Adds 45% damage."""
    display_name = "Damage Trap Weight"


class EnemyTrapWeight(TrapWeight):
    """How often Enemy Trap is picked, relative to the other traps (0 = never). Enemies of the current level drop in
    next to you."""
    display_name = "Enemy Trap Weight"


class PartShuffleTrapWeight(TrapWeight):
    """How often Part Shuffle Trap is picked, relative to the other traps (0 = never). Your equipped parts are
    swapped for random ones from your collection."""
    display_name = "Part Shuffle Trap Weight"


class GravityTrapWeight(TrapWeight):
    """How often Gravity Trap is picked, relative to the other traps (0 = never). Heavy gravity for 15 seconds."""
    display_name = "Gravity Trap Weight"


class ReverseTrapWeight(TrapWeight):
    """How often Reverse Trap is picked, relative to the other traps (0 = never). Left and right swap for 15
    seconds."""
    display_name = "Reverse Trap Weight"


class DeathLinkTrigger(Choice):
    """What sends a death to everyone else on DeathLink (when Death Link is on).
    Choices:
        Game Over: Only losing your last life in the adventure.
        Death: Every life you lose in the adventure.
    Deaths you receive always cost you one life in the adventure."""
    display_name = "Death Link Trigger"
    option_game_over = 0
    option_death = 1
    default = 0


@dataclass
class MegabytePunchOptions(PerGameCommonOptions):
    goal: Goal
    tournament_wins: TournamentWins
    color_sanity: Colorsanity
    chest_sanity: Chestsanity
    achievements: Achievements
    hard_achievements: HardAchievements
    achievement_item_pool: AchievementItemPool
    new_part_boost: NewPartBoost
    bits_per_bundle: BitsPerBundle
    overclock_chance: OverclockChance
    traps: Traps
    trap_chance: TrapChance
    damage_trap_weight: DamageTrapWeight
    enemy_trap_weight: EnemyTrapWeight
    part_shuffle_trap_weight: PartShuffleTrapWeight
    gravity_trap_weight: GravityTrapWeight
    reverse_trap_weight: ReverseTrapWeight
    death_link: DeathLink
    death_link_trigger: DeathLinkTrigger
