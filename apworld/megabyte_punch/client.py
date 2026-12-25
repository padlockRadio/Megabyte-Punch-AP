"""Megabyte Punch Client: bridges the Archipelago server and the in-game mod (MegabytePunchAP.dll).

The mod connects to 127.0.0.1:BRIDGE_PORT and exchanges TAB-separated text lines (see ApMod.cs).
"""
import asyncio
import copy
from typing import Dict, List, Optional, Set

import Utils
from CommonClient import (ClientCommandProcessor, CommonContext, get_base_parser, gui_enabled, handle_url_arg,
                          logger, server_loop)
from NetUtils import ClientStatus

from .data import (BRIDGE_PORT, GAME_NAME, ITEM_BITS, ITEM_IDS, ITEM_LEVEL_ACCESS, KEY_TO_LOCATION, LOCATION_IDS,
                   LOCATION_TO_KEY, MOD_PROTOCOL, NUM_COLORS, PART_ITEM_NAMES, EFFECTS, WORLD_VERSION, color_item_name)

ID_TO_ITEM = {v: k for k, v in ITEM_IDS.items()}
ID_TO_LOCATION = {v: k for k, v in LOCATION_IDS.items()}
COLOR_ITEM_TO_INDEX = {color_item_name(n): n for n in range(NUM_COLORS)}


def _clean(text: str) -> str:
    return text.replace("\t", " ").replace("\r", " ").replace("\n", " ")


class MegabytePunchCommandProcessor(ClientCommandProcessor):
    def _cmd_game(self) -> bool:
        """Show the state of the link to the game."""
        ctx: MegabytePunchContext = self.ctx  # type: ignore
        if ctx.game_writer is None:
            logger.info(f"Game not connected. Start Megabyte Punch with the mod installed (listening on port {BRIDGE_PORT}).")
        else:
            logger.info(f"Game connected (mod version {ctx.mod_version or '?'}). Parts discovered: {ctx.parts_found}")
        return True


class MegabytePunchContext(CommonContext):
    game = GAME_NAME
    items_handling = 0b111
    want_slot_data = True
    command_processor = MegabytePunchCommandProcessor

    def __init__(self, server_address: Optional[str], password: Optional[str]) -> None:
        super().__init__(server_address, password)
        self.game_writer: Optional[asyncio.StreamWriter] = None
        self.game_server: Optional[asyncio.AbstractServer] = None
        self.mod_version: str = ""
        self.slot_data: Dict = {}
        self.parts_found = 0
        self.pending_keys: Set[str] = set()
        self.goals_done: Set[str] = set()   # "boss" (reported by the mod), "tournament" (enough tournament wins)
        # LOC/PARTS/GOAL only count after SLOTOK confirms the mod loaded the slot we sent; before that they
        # belong to whatever seed the mod had loaded (e.g. the previous room's)
        self.mod_synced = False
        self.expected_seed = ""
        self.room_identity: Optional[tuple] = None

    # AP side
    async def server_auth(self, password_requested: bool = False) -> None:
        if password_requested and not self.password:
            await super().server_auth(password_requested)
        await self.get_username()
        await self.send_connect()

    def on_package(self, cmd: str, args: dict) -> None:
        if cmd == "Connected":
            self.slot_data = args.get("slot_data", {}) or {}
            identity = (getattr(self, "server_seed_name", None) or self.seed_name, self.slot)
            if identity != self.room_identity:
                # a different seed or slot: nothing from the previous room may carry over
                self.room_identity = identity
                self.goals_done.clear()
                self.pending_keys.clear()
                self.parts_found = 0
                self.finished_game = False
            if bool(self.slot_data.get("death_link", False)) != ("DeathLink" in self.tags):
                Utils.async_start(self.update_death_link(bool(self.slot_data.get("death_link", False))))
            self.send_slot()
            self.flush_pending()
            self.check_seed_version()
        elif cmd == "ReceivedItems":
            self.send_state()
        elif cmd == "RoomUpdate":
            if "checked_locations" in args:
                self.send_checked()

    def on_print_json(self, args: dict) -> None:
        super().on_print_json(args)
        if self.game_writer is None or self.slot is None:
            return
        relevant = False
        if args.get("type") == "ItemSend":
            item = args.get("item")
            relevant = args.get("receiving") == self.slot or (item is not None and item.player == self.slot)
        elif args.get("type") in ("Chat", "Goal", "Countdown"):
            relevant = True
        if relevant:
            try:
                text = self.rawjsontotextparser(copy.deepcopy(args["data"]))
                self.send_game("MSG", _clean(text)[:200])
            except Exception:
                pass

    def on_deathlink(self, data: dict) -> None:
        super().on_deathlink(data)
        source = str(data.get("source", "someone"))
        cause = str(data.get("cause") or f"{source} died.")
        self.send_game("DEATH", _clean(source), _clean(cause)[:200])

    async def connection_closed(self) -> None:
        """Every way a connection ends: a lost server as well as the player's own disconnect."""
        self.send_game("APDOWN")
        await super().connection_closed()

    async def shutdown(self) -> None:
        if self.game_server:
            self.game_server.close()
        await super().shutdown()

    @property
    def ap_ready(self) -> bool:
        return self.slot is not None and self.server is not None

    # versions
    def warn(self, text: str) -> None:
        logger.warning(text)
        self.send_game("MSG", _clean(text))

    def check_mod_version(self) -> None:
        if self.mod_version != WORLD_VERSION:
            self.warn(f"Version mismatch: the game has mod {self.mod_version}, Archipelago has world {WORLD_VERSION}. "
                      f"Install both from the same release.")

    def check_seed_version(self) -> None:
        """Seeds up to 0.9.0 carry no world_version, only mod_protocol."""
        made_with = str(self.slot_data.get("world_version", ""))
        if (self.slot_data.get("mod_protocol", MOD_PROTOCOL) != MOD_PROTOCOL
                or made_with and made_with.split(".")[:2] != WORLD_VERSION.split(".")[:2]):
            self.warn(f"Version mismatch: this seed was made with world {made_with or 'of another version'}, "
                      f"you have {WORLD_VERSION}. Some checks or items may not work.")

    # game -> AP
    def flush_pending(self) -> None:
        if not self.ap_ready:
            return
        ids: List[int] = []
        for key in self.pending_keys:
            name = KEY_TO_LOCATION.get(key)
            if name and LOCATION_IDS[name] in self.server_locations:
                ids.append(LOCATION_IDS[name])
        new_ids = [i for i in ids if i not in self.checked_locations]
        if new_ids:
            Utils.async_start(self.check_locations(new_ids), name="send checks")
        self.pending_keys.clear()
        goal = int(self.slot_data.get("goal", 0))
        needed = {0: {"boss"}, 1: {"tournament"}, 2: {"boss", "tournament"}}.get(goal, {"boss"})
        if self.goals_done and needed <= self.goals_done and not self.finished_game:
            Utils.async_start(self.send_msgs([{"cmd": "StatusUpdate", "status": ClientStatus.CLIENT_GOAL}]))
            self.finished_game = True
            logger.info("Goal complete!")

    def handle_game_line(self, line: str) -> None:
        fields = line.split("\t")
        cmd = fields[0]
        if cmd == "HELLO":
            self.mod_version = fields[1] if len(fields) > 1 else "?"
            logger.info(f"Megabyte Punch connected (mod {self.mod_version}).")
            self.check_mod_version()
            if self.slot is not None:
                self.send_slot()
        elif cmd == "SLOTOK":
            # the mod loaded the slot from our latest SLOT and is about to resend its checks and goals
            self.mod_synced = len(fields) > 1 and fields[1] == self.expected_seed
        elif cmd in ("LOC", "PARTS", "GOAL") and not self.mod_synced:
            return   # from a seed we are not connected to; the mod resends everything after SLOTOK
        elif cmd == "LOC" and len(fields) > 1:
            self.pending_keys.add(fields[1])
            self.note_tournament_win(fields[1])
            self.flush_pending()
        elif cmd == "PARTS" and len(fields) > 1:
            self.parts_found = max(self.parts_found, int(fields[1]))
            self.flush_pending()
        elif cmd == "GOAL":
            which = fields[1] if len(fields) > 1 and fields[1] else "boss"
            if which == "boss":   # the tournament goal is counted from the tournament wins (LOC tourney:N)
                self.goals_done.add(which)
                self.flush_pending()
        elif cmd == "DEATH":
            if "DeathLink" in self.tags and self.slot is not None:
                cause = fields[1] if len(fields) > 1 and fields[1] else f"{self.player_names.get(self.slot, 'Megabyte')} was scrapped."
                Utils.async_start(self.send_death(cause))

    def note_tournament_win(self, key: str) -> None:
        """"tourney:N" = the Nth whole tournament won in this slot; the goal needs tournament_goal_wins of them"""
        if not key.startswith("tourney:"):
            return
        try:
            wins = int(key[len("tourney:"):])
        except ValueError:
            return
        if wins >= int(self.slot_data.get("tournament_goal_wins", 1)):
            self.goals_done.add("tournament")

    # AP -> game
    def send_game(self, *fields: str) -> None:
        if self.game_writer is None:
            return
        try:
            self.game_writer.write(("\t".join(fields) + "\n").encode("utf-8"))
        except Exception as e:
            logger.debug(f"game write failed: {e}")

    def send_slot(self) -> None:
        if not self.ap_ready or self.game_writer is None:
            return
        color_sanity = "1" if self.slot_data.get("color_sanity", True) else "0"
        # mod: 0 = achievements are not checks, else they are (2 = hard ones too)
        hard = bool(self.slot_data.get("hard_achievements", False))
        achievements = "2" if hard else "1" if self.slot_data.get("achievements", False) else "0"
        part_sanity = "1"   # finding a part is always a check
        seed = getattr(self, "server_seed_name", None) or self.seed_name or "seed"
        death_link = "1" if self.slot_data.get("death_link", False) else "0"
        # 1 = every life lost sends a death, 0 = only a game over
        every_death = "1" if int(self.slot_data.get("death_link_trigger", 0)) == 1 else "0"
        boost = "1" if self.slot_data.get("new_part_boost", False) else "0"
        self.mod_synced = False
        self.expected_seed = _clean(seed)
        self.send_game("SLOT", _clean(seed), _clean(self.auth or f"P{self.slot}"), color_sanity, achievements, part_sanity,
                       death_link, boost, every_death)
        self.send_state()
        self.send_checked()

    def send_state(self) -> None:
        if self.slot is None or self.game_writer is None:
            return
        if not self.items_received:
            return   # right after a connect: not known yet, not "nothing" (every slot starts with an item)
        access = bits = 0
        colors: List[str] = []
        parts: List[str] = []
        traps: List[str] = []
        for net_item in self.items_received:
            name = ID_TO_ITEM.get(net_item.item)
            if name == ITEM_LEVEL_ACCESS:
                access += 1
            elif name == ITEM_BITS:
                bits += 1
            elif name in COLOR_ITEM_TO_INDEX:
                colors.append(str(COLOR_ITEM_TO_INDEX[name]))
            elif name in PART_ITEM_NAMES:
                parts.append(PART_ITEM_NAMES[name])
            elif name in EFFECTS:
                traps.append(EFFECTS[name])   # traps and boosts, in receive order; the mod counts how many it fired
        per_bundle = str(self.slot_data.get("bits_per_bundle", 50))
        self.send_game("STATE", str(access), str(bits), per_bundle, ",".join(colors), ",".join(parts), ",".join(traps))

    def send_checked(self) -> None:
        if self.game_writer is None:
            return
        keys = [LOCATION_TO_KEY[ID_TO_LOCATION[i]] for i in self.checked_locations
                if i in ID_TO_LOCATION and ID_TO_LOCATION[i] in LOCATION_TO_KEY]
        if self.finished_game:
            keys.append("clear:Lvl6Fight1")
        self.send_game("CHECKED", ",".join(keys))

    # socket server for the mod
    async def handle_game(self, reader: asyncio.StreamReader, writer: asyncio.StreamWriter) -> None:
        if self.game_writer is not None:
            try:
                self.game_writer.close()
            except Exception:
                pass
        self.game_writer = writer
        try:
            while not self.exit_event.is_set():
                raw = await reader.readline()
                if not raw:
                    break
                line = raw.decode("utf-8", "replace").strip()
                if line:
                    try:
                        self.handle_game_line(line)
                    except Exception as e:
                        logger.exception(f"Error handling game message {line!r}: {e}")
                await writer.drain()
        except (ConnectionError, asyncio.IncompleteReadError):
            pass
        finally:
            if self.game_writer is writer:
                self.game_writer = None
                logger.info("Megabyte Punch disconnected.")

    def make_gui(self):
        ui = super().make_gui()
        ui.base_title = "Archipelago Megabyte Punch Client"
        return ui


def launch(*launch_args: str) -> None:
    import colorama

    async def main(args) -> None:
        ctx = MegabytePunchContext(args.connect, args.password)
        ctx.server_task = asyncio.create_task(server_loop(ctx), name="ServerLoop")
        try:
            ctx.game_server = await asyncio.start_server(ctx.handle_game, "127.0.0.1", BRIDGE_PORT)
            logger.info(f"Waiting for Megabyte Punch on port {BRIDGE_PORT}.")
        except OSError as e:
            logger.error(f"Could not listen on port {BRIDGE_PORT} ({e}). Is another Megabyte Punch Client open?")
        if gui_enabled:
            ctx.run_gui()
        ctx.run_cli()
        await ctx.exit_event.wait()
        ctx.server_address = None
        await ctx.shutdown()

    parser = get_base_parser(description="Megabyte Punch Archipelago client.")
    parser.add_argument("url", default="", type=str, nargs="?", help="Archipelago connection url")
    args = parser.parse_args(launch_args)
    args = handle_url_arg(args, parser=parser)
    colorama.just_fix_windows_console()
    asyncio.run(main(args))
    colorama.deinit()
