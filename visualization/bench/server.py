#!/usr/bin/env python3
#
# server.py
#
# Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
#
# Distributed under the terms of the MIT License.
#

"""Board editor that runs firmware in Renode.

The page (index.html) describes the hardware. On Run it sends a platform
description (.repl) here. This server starts Renode with it and with the uploaded
firmware, and passes LEDs, displays, buttons and UARTs between Renode (bridge.py)
and the page. The page also reads .repl and .resc files (import.js), this server gives it
the files they refer to.

    python3 visualization/bench/server.py [--port 8080] [--renode PATH] [firmware, .repl or .resc]

Projects of the page are folders with board.json and the firmware (--projects). Examples
(examples.js) take firmware from a build of pico-examples: the one in tests/ of this checkout
or of another worktree of the repository, or the one given with --pico-examples.

It listens on the loopback interface only and accepts requests only from its own page,
because the page can start programs in the emulator.
"""

import argparse
import asyncio
import collections
import contextlib
import json
import os
import re
import secrets
import shutil
import signal
import struct
import subprocess
import sys
import tempfile
from pathlib import Path

from aiohttp import WSMsgType, web

HERE = Path(__file__).resolve().parent
REPO = HERE.parent.parent
sys.path.insert(0, str(REPO / "scripts"))

import renode_temp  # noqa: E402

PERIPHERALS = REPO / "emulation" / "bin" / "Release" / "Peripherals.dll"

FLASH_BASE = 0x10000000
FLASH_LIMIT = 0x11000000
MAX_FIRMWARE = 64 * 1024 * 1024
MAX_PROJECT = 1024 * 1024
UART_HISTORY = 64 * 1024
LOG_LINES = 4000
START_TIMEOUT = 60

CHIPS = {
    "rp2040": ("rp2040.repl", "initialize_custom_board.resc"),
    "rp2350": ("rp2350a.repl", "initialize_custom_rp2350_board.resc"),
}

PLATFORM_SUFFIXES = (".repl", ".resc")
FIRMWARE_SUFFIXES = (".elf", ".uf2", ".bin")
EXAMPLE_BUILDS = {"rp2040": "build", "rp2350": "build_pico2"}
# Folders without boards, and with a lot of other files
SKIPPED_FOLDERS = {".git", "pico-examples", "bin", "obj", "node_modules", "venv"}

UF2_MAGIC = (0x0A324655, 0x9E5D5157, 0x0AB16F30)
UF2_NOT_MAIN_FLASH = 0x00000001
UF2_HAS_FAMILY = 0x00002000
UF2_ABSOLUTE = 0xE48BFF57
UF2_FAMILIES = {0xE48BFF56: "rp2040", 0xE48BFF59: "rp2350", 0xE48BFF5B: "rp2350"}
UF2_RISCV = 0xE48BFF5A


class BenchError(Exception):
    """A problem the user can fix, the text is shown on the page."""


def uf2_to_bin(data):
    """Returns the flash image of a UF2 file and its chip (None if not stated)."""
    if not data or len(data) % 512:
        raise BenchError("This UF2 file is damaged: its size is not a multiple of 512 bytes.")
    blocks, chip = {}, None
    for offset in range(0, len(data), 512):
        block = data[offset:offset + 512]
        magic0, magic1, flags, address, size, _, _, family = struct.unpack("<8I", block[:32])
        if (magic0, magic1, struct.unpack("<I", block[508:])[0]) != UF2_MAGIC or size > 476:
            raise BenchError("This UF2 file is damaged at block %d." % (offset // 512))
        if flags & UF2_NOT_MAIN_FLASH:
            continue
        if flags & UF2_HAS_FAMILY:
            if family == UF2_ABSOLUTE:
                continue  # the block for erratum RP2350-E10, not a part of the program
            if family == UF2_RISCV:
                raise BenchError("This firmware is for the RISC-V cores, only Arm cores are simulated.")
            chip = UF2_FAMILIES.get(family, chip)
        if not FLASH_BASE <= address <= FLASH_LIMIT - size:
            raise BenchError("This UF2 file does not load to flash (address 0x%08x)." % address)
        blocks[address] = block[32:32 + size]
    if not blocks:
        raise BenchError("This UF2 file has no data for flash.")
    image = bytearray(b"\xff" * (max(a + len(b) for a, b in blocks.items()) - FLASH_BASE))
    for address, content in blocks.items():
        image[address - FLASH_BASE:address - FLASH_BASE + len(content)] = content
    return bytes(image), chip


def prepare_firmware(name, data):
    """Returns the suffix and content of a file for Renode, and the chip if known."""
    suffix = Path(name).suffix.lower()
    if data[:4] == b"\x7fELF":
        if data[4:5] != b"\x01":
            raise BenchError("This is a 64-bit ELF file, not firmware for a Pico.")
        if len(data) < 52 or struct.unpack("<H", data[18:20])[0] != 40:
            raise BenchError("This ELF file is not for an Arm core.")
        return ".elf", data, None
    if suffix == ".uf2" or data[:4] == struct.pack("<I", UF2_MAGIC[0]):
        image, chip = uf2_to_bin(data)
        return ".bin", image, chip
    if suffix == ".bin" and data:
        return ".bin", data, None
    raise BenchError("Use an .elf, .uf2 or .bin file.")


def check_settings(calls):
    """Accepts only calls of setters: [name, "Set...", [numbers and texts]]."""
    for name, method, arguments in calls:
        if not (re.fullmatch(r"[A-Za-z_]\w*", name, re.ASCII) and re.fullmatch(r"Set[A-Z]\w*", method, re.ASCII)
                and all(isinstance(a, (int, float, str)) for a in arguments)):
            raise BenchError("Wrong setting of a part.")


def monitor_path(path):
    return "@" + str(path).replace(" ", "\\ ")


def default_projects():
    # outside of the repository, so that all its copies see the same projects
    return Path(os.environ.get("XDG_DATA_HOME") or Path.home() / ".local" / "share") / "pico-bench" / "projects"


def example_folders():
    """tests/pico-examples of this checkout, then of the other worktrees, where it may be built already."""
    roots = [REPO]
    with contextlib.suppress(OSError, subprocess.SubprocessError):
        text = subprocess.run(["git", "-C", str(REPO), "worktree", "list", "--porcelain"],
                              capture_output=True, text=True, timeout=5, check=True).stdout
        roots += [Path(l.removeprefix("worktree ")) for l in text.splitlines() if l.startswith("worktree ")]
    return [r / "tests" / "pico-examples" for r in dict.fromkeys(roots)]


class Bench:
    def __init__(self, renode, projects=None, examples=None):
        self.renode = renode
        self.projects = projects or default_projects()
        self.examples = [Path(examples).resolve()] if examples else example_folders()
        self.roots = [REPO]
        self.platform = None
        self.log_waiting = []
        self.log_skipped = 0
        self.clients = set()
        self.dir = Path(tempfile.mkdtemp(prefix="pico-bench-"))
        self.firmware = None
        self.state = "stopped"
        self.error = None
        self.hardware = None
        self.process = None
        self.bridge = None
        self.token = None
        self.port = None
        self.log = collections.deque(maxlen=LOG_LINES)
        self.tasks = set()
        self.lock = asyncio.Lock()
        self.forget()

    def forget(self):
        self.leds, self.displays, self.faces, self.uarts, self.history, self.pins = {}, {}, {}, [], {}, None

    def spawn(self, coroutine):
        task = asyncio.create_task(coroutine)
        self.tasks.add(task)
        task.add_done_callback(self.tasks.discard)
        return task

    # ---- page
    def status(self):
        firmware = self.firmware and {k: self.firmware[k] for k in ("name", "size", "chip", "owner")}
        return {"t": "state", "state": self.state, "error": self.error, "firmware": firmware,
                "uarts": self.uarts, "hardware": self.hardware}

    async def broadcast(self, message):
        text = json.dumps(message)
        for ws in list(self.clients):
            with contextlib.suppress(ConnectionError, RuntimeError):
                await ws.send_str(text)

    async def set_state(self, state, error=None):
        self.state, self.error = state, error
        await self.broadcast(self.status())

    def add_log(self, line):
        self.log.append(line)
        if not self.log_waiting:
            asyncio.get_running_loop().call_later(0.1, lambda: self.spawn(self.send_log()))
        self.log_waiting.append(line)
        if len(self.log_waiting) > 500:
            # the page cannot follow, and nobody reads that fast
            del self.log_waiting[1]
            self.log_skipped += 1

    async def send_log(self):
        lines, self.log_waiting = self.log_waiting, []
        skipped, self.log_skipped = self.log_skipped, 0
        if lines:
            await self.broadcast({"t": "log", "lines": lines, "skipped": skipped})

    # ---- files named by .repl and .resc
    def allowed(self, path, suffixes):
        path = Path(os.path.normpath(path))
        usual = REPO / "tests" / "pico-examples"
        if path.is_relative_to(usual) and not path.is_file():  # scripts name this folder, the build may be in another
            path = self.find_example(path.relative_to(usual)) or path
        if path.suffix.lower() not in suffixes or not any(path.is_relative_to(r) for r in [*self.roots, *self.examples]):
            raise BenchError("%s is not in the folder of the project." % path.name)
        if not path.is_file():
            raise BenchError("There is no file %s" % path)
        return path

    def locate(self, name, text):
        """Path of a file opened in the page, which does not know it. Needed to follow its references."""
        for root in self.roots:
            for folder, folders, names in os.walk(root):
                folders[:] = [f for f in folders if f not in SKIPPED_FOLDERS]
                if name in names:
                    path = Path(folder) / name
                    if path.read_text(errors="replace").replace("\r\n", "\n") == text.replace("\r\n", "\n"):
                        return str(path)
        return None

    def snapshot(self):
        yield self.status()
        yield {"t": "log", "lines": list(self.log), "skipped": 0, "all": True}
        if self.platform:
            yield self.platform
        if self.pins is not None:
            yield {"t": "pins", "pins": self.pins}
        yield from self.faces.values()
        for name, on in self.leds.items():
            yield {"t": "led", "name": name, "on": on}
        for name, digits in self.displays.items():
            yield {"t": "seg", "name": name, "digits": digits}
        for name, data in self.history.items():
            yield {"t": "uart", "name": name, "data": list(data)}

    # ---- projects and examples
    def project_dir(self, project):
        if not re.fullmatch(r"[a-z0-9][a-z0-9_-]{0,59}", project, re.ASCII):
            raise BenchError("Wrong name of a project.")
        return self.projects / project

    @staticmethod
    def own_firmware(folder):
        return next((p for p in sorted(folder.glob("*")) if p.suffix.lower() in FIRMWARE_SUFFIXES), None)

    def read_project(self, project):
        try:
            data = json.loads((self.project_dir(project) / "board.json").read_text())
        except FileNotFoundError:
            raise BenchError("There is no such project.") from None
        except ValueError:
            raise BenchError("The file of the project is damaged: %s" % (self.project_dir(project) / "board.json")) from None
        if not isinstance(data, dict) or not isinstance(data.get("board"), dict):
            raise BenchError("The file of the project is damaged: %s" % (self.project_dir(project) / "board.json"))
        return data

    def list_projects(self):
        found = []
        for path in self.projects.glob("*/board.json"):
            try:
                data = self.read_project(path.parent.name)
            except (BenchError, OSError):
                continue  # one damaged project must not hide the others
            firmware = self.own_firmware(path.parent)
            found.append({"id": path.parent.name, "name": data["board"].get("name"), "chip": data.get("chip"),
                          "example": data.get("example"), "firmware": firmware and firmware.name,
                          "time": path.stat().st_mtime})
        return found

    def list_examples(self):
        # looked up each time, so a build made while the server runs is found
        return {chip: sorted({p.relative_to(root / build).with_suffix("").as_posix() for root in self.examples
                              for p in (root / build).glob("*/**/*.elf") if "_deps" not in p.parts})
                for chip, build in EXAMPLE_BUILDS.items()}

    def find_example(self, name):
        """Path of build/.../name.elf in the first folder that has it."""
        for root in self.examples:
            path = Path(os.path.normpath(root / name))
            if path.is_relative_to(root / Path(name).parts[0]) and path.is_file():
                return path
        return None

    def write_project(self, project, data):
        folder = self.project_dir(project)
        if not isinstance(data, dict) or not isinstance(data.get("board"), dict):
            raise BenchError("Wrong content of a project.")
        folder.mkdir(parents=True, exist_ok=True)
        # through a second file, so that a crash never leaves half of a project
        temporary = folder / "board.json.new"
        temporary.write_text(json.dumps(data, indent=1))
        temporary.replace(folder / "board.json")

    def delete_project(self, project):
        folder = self.project_dir(project)
        self.read_project(project)
        shutil.rmtree(folder)

    def keep_firmware(self, project, name, data):
        """Stores firmware in the folder of a project, in place of the previous one."""
        folder = self.project_dir(project)
        folder.mkdir(parents=True, exist_ok=True)
        while (old := self.own_firmware(folder)):
            old.unlink()
        if Path(name).suffix.lower() not in FIRMWARE_SUFFIXES:
            name += prepare_firmware(name, data)[0]
        (folder / name).write_bytes(data)

    async def select(self, project, example, chip, owner):
        """Loads the firmware of a project, or else the one of the example it was made from."""
        path = self.own_firmware(self.project_dir(project)) if project else None
        if path is None and example:
            if chip not in EXAMPLE_BUILDS:
                raise BenchError("Unknown chip.")
            path = self.find_example(Path(EXAMPLE_BUILDS[chip]) / (example + ".elf"))
            if path is None:
                self.firmware = None
                await self.broadcast(self.status())
                raise BenchError("%s.elf is not built. Build the examples: ./scripts/build_pico_examples.sh%s"
                                 % (example.split("/")[-1], " pico2" if chip == "rp2350" else ""))
        async with self.lock:  # after the end of a stop that the page has just asked for
            if path is None:
                self.firmware = None
                await self.broadcast(self.status())
            else:
                await self.set_firmware(path.name, path.read_bytes(), owner)

    async def set_firmware(self, name, data, owner=None):
        suffix, content, chip = prepare_firmware(name, data)
        path = self.dir / ("firmware" + suffix)
        path.write_bytes(content)
        self.firmware = {"name": name, "size": len(data), "chip": chip, "path": path, "owner": owner}
        await self.broadcast(self.status())

    # ---- Renode
    async def run(self, chip, repl, settings=()):
        async with self.lock:
            if self.firmware is None:
                raise BenchError("Choose a firmware file first.")
            if chip not in CHIPS:
                raise BenchError("Unknown chip.")
            wanted = self.firmware["chip"]
            if wanted and wanted != chip:
                raise BenchError("This firmware is for %s, but the board has %s." % (wanted.upper(), chip.upper()))
            if not PERIPHERALS.exists():
                raise BenchError("Build the peripherals first: scripts/build_peripherals.sh")
            check_settings(settings)
            await self.kill()
            self.hardware = {"chip": chip, "repl": repl}
            self.forget()
            self.log.clear()
            self.log_waiting = []
            await self.set_state("starting")
            core, init = CHIPS[chip]
            repl = re.sub(r'^using "[^"\n]*"', lambda _: 'using "%s"' % (REPO / "cores" / core), repl, count=1)
            (self.dir / "board.repl").write_text(repl)
            self.token = secrets.token_hex(16)
            path = monitor_path(self.firmware["path"])
            load = "sysbus LoadBinary %s 0x%x" % (path, FLASH_BASE) if self.firmware["path"].suffix == ".bin" else "sysbus LoadELF " + path
            lines = [
                '$machine_name="pico_bench"',
                "$platform_file=" + monitor_path(self.dir / "board.repl"),
                "include " + monitor_path(REPO / "boards" / init),
                'emulation SetGlobalQuantum "0.0001"',
                load,
                "sysbus.cpu0 VectorTableOffset 0x00000000",
                "sysbus.cpu1 VectorTableOffset 0x00000000",
            ]
            if chip == "rp2350":
                # as in tests/prepare_rp2350.resc, the bootrom flash boot is not modelled
                lines += [
                    "sysbus.cpu0 InitVectorTableOffset 0x10000000",
                    "sysbus.cpu0 VectorTableOffset 0x10000000",
                ]
            lines.append("include " + monitor_path(HERE / "bridge.py"))
            (self.dir / "settings.json").write_text(json.dumps(settings))
            lines.append('benchSettings "%s"' % (self.dir / "settings.json"))
            lines += ['benchConnect %d "%s"' % (self.port, self.token), "start"]
            script = self.dir / "bench.resc"
            script.write_text("\n".join(lines) + "\n")
            self.process = await asyncio.create_subprocess_exec(
                self.renode, "--disable-xwt", "--console", "--plain", str(script),
                stdin=asyncio.subprocess.PIPE, stdout=asyncio.subprocess.PIPE, stderr=asyncio.subprocess.STDOUT,
                cwd=self.dir, env=renode_temp.environment(), start_new_session=True, limit=1 << 20,
            )
            self.spawn(self.watch(self.process))

    async def watch(self, process):
        """Follows the output of one Renode process until it ends."""
        failed = None

        async def read():
            nonlocal failed
            async for raw in process.stdout:
                line = raw.decode(errors="replace").rstrip()
                self.add_log(line)
                if failed is None and self.state == "starting" and "There was an error executing command" in line:
                    failed = len(self.log)
                    asyncio.get_running_loop().call_later(0.5, self.signal, process, signal.SIGKILL)

        reader = self.spawn(read())
        loop = asyncio.get_running_loop()
        deadline = loop.time() + START_TIMEOUT
        while process.returncode is None:
            with contextlib.suppress(asyncio.TimeoutError):
                await asyncio.wait_for(asyncio.shield(process.wait()), 1)
            if process is self.process and self.state == "starting" and loop.time() > deadline:
                self.signal(process, signal.SIGKILL)
        # children may keep the pipe open
        await asyncio.wait([reader], timeout=2)
        if process is not self.process:
            return
        self.process = self.bridge = None
        text = [l for l in self.log if l.strip()]
        start = next((i for i, l in enumerate(text) if re.search(r"There was an error|\w+Exception\b", l)), max(0, len(text) - 6))
        await self.set_state("stopped", "Renode stopped.\n" + "\n".join(text[start:start + 6]))

    @staticmethod
    def signal(process, number):
        # Renode runs in a session of its own, so this reaches only what this server started
        if process.returncode is None:
            with contextlib.suppress(ProcessLookupError):
                os.killpg(process.pid, number)

    async def kill(self):
        process, self.process, self.bridge = self.process, None, None
        if process is None:
            return
        self.signal(process, signal.SIGTERM)
        try:
            await asyncio.wait_for(asyncio.shield(process.wait()), 2)
        except asyncio.TimeoutError:
            self.signal(process, signal.SIGKILL)
            await process.wait()

    async def stop(self):
        async with self.lock:
            await self.kill()
            await self.set_state("stopped")

    async def bridge_connected(self, reader, writer):
        try:
            hello = json.loads(await asyncio.wait_for(reader.readline(), 5))
            if not self.token or not secrets.compare_digest(str(hello.get("token")), self.token):
                return
            self.token = None
            self.bridge = writer
            self.uarts = hello["uarts"]
            await self.set_state("running")
            while line := await reader.readline():
                if self.bridge is not writer:
                    return
                message = json.loads(line)
                kind = message["t"]
                if kind == "led":
                    self.leds[message["name"]] = message["on"]
                elif kind == "seg":
                    self.displays[message["name"]] = message["digits"]
                elif kind == "face":
                    self.faces[message["name"]] = message
                elif kind == "pins":
                    self.pins = message["pins"]
                elif kind == "uart":
                    history = self.history.setdefault(message["name"], bytearray())
                    history += bytes(message["data"])
                    del history[:-UART_HISTORY]
                await self.broadcast(message)
        except (ValueError, KeyError, AttributeError, OSError, asyncio.TimeoutError):
            pass
        finally:
            writer.close()

    async def command(self, message):
        kind = message["t"]
        if kind == "run":
            await self.run(message["chip"], message["repl"], message.get("set", []))
        elif kind == "stop":
            await self.stop()
        elif self.bridge is None:
            return
        else:
            if kind not in ("button", "uart", "set", "reset", "pause"):
                return
            if kind == "set":
                check_settings(message["calls"])
            self.bridge.write((json.dumps(message) + "\n").encode())
            await self.bridge.drain()
            if kind == "pause":
                await self.set_state("paused" if message["on"] else "running")

    async def close(self):
        await self.kill()
        for ws in list(self.clients):
            await ws.close()
        shutil.rmtree(self.dir, ignore_errors=True)


def own_page_only(port):
    hosts = {"localhost:%d" % port, "127.0.0.1:%d" % port}

    @web.middleware
    async def check(request, handler):
        # Host stops DNS rebinding, Origin stops requests of other web pages
        origin = request.headers.get("Origin")
        if request.host not in hosts or (origin and origin.removeprefix("http://") not in hosts):
            raise web.HTTPForbidden(text="Only the page of this server may do that.")
        response = await handler(request)
        if not response.prepared:
            response.headers["Cache-Control"] = "no-cache"
        return response

    return check


def make_app(bench, port):
    async def index(_):
        return web.FileResponse(HERE / "index.html")

    async def models(_):
        return web.FileResponse(HERE / "models.js")

    async def importer(_):
        return web.FileResponse(HERE / "import.js")

    async def examples(_):
        return web.FileResponse(HERE / "examples.js")

    async def firmware(request):
        name = Path(request.query.get("name", "firmware")).name[:120]
        try:
            data, project = await request.read(), request.query.get("project")
            await bench.set_firmware(name, data, request.query.get("owner"))
            if project:
                bench.keep_firmware(project, name, data)
        except BenchError as e:
            return web.json_response({"error": str(e)}, status=400)
        return web.json_response({})

    async def log(_):
        return web.Response(text="\n".join(bench.log))

    def answer(action):
        async def handler(request):
            try:
                return web.json_response(await action(request))
            except (BenchError, OSError) as e:
                return web.json_response({"error": str(e)}, status=400)
        return handler

    async def platform(request):
        path = bench.allowed(request.query.get("path", ""), PLATFORM_SUFFIXES)
        return {"text": path.read_text(errors="replace")}

    async def locate(request):
        name = Path(request.query.get("name", "")).name
        return {"path": bench.locate(name, (await request.read()).decode(errors="replace"))}

    async def firmware_from(request):
        path, project = bench.allowed(request.query.get("path", ""), FIRMWARE_SUFFIXES), request.query.get("project")
        await bench.set_firmware(path.name, path.read_bytes(), request.query.get("owner"))
        if project:
            bench.keep_firmware(project, path.name, path.read_bytes())
        return {}

    async def projects(_):
        return {"projects": bench.list_projects(), "built": bench.list_examples()}

    async def project_read(request):
        return bench.read_project(request.match_info["id"])

    async def project_write(request):
        data = await request.read()
        if len(data) > MAX_PROJECT:
            raise BenchError("This project is too big.")
        try:
            bench.write_project(request.match_info["id"], json.loads(data))
        except ValueError:
            raise BenchError("Wrong content of a project.") from None
        return {}

    async def project_delete(request):
        bench.delete_project(request.match_info["id"])
        return {}

    async def select(request):
        q = request.query
        await bench.select(q.get("project"), q.get("example"), q.get("chip"), q.get("owner"))
        return {"firmware": bench.firmware and bench.firmware["name"]}

    async def websocket(request):
        ws = web.WebSocketResponse(heartbeat=30, max_msg_size=1 << 20)
        await ws.prepare(request)
        for message in bench.snapshot():
            await ws.send_str(json.dumps(message))
        bench.clients.add(ws)
        try:
            async for raw in ws:
                if raw.type != WSMsgType.TEXT:
                    continue
                try:
                    await bench.command(json.loads(raw.data))
                except BenchError as e:
                    await ws.send_str(json.dumps({"t": "error", "text": str(e)}))
                except (ValueError, KeyError, TypeError, OSError) as e:
                    print("Wrong message from the page: %r" % e, file=sys.stderr)
        finally:
            bench.clients.discard(ws)
        return ws

    app = web.Application(middlewares=[own_page_only(port)], client_max_size=MAX_FIRMWARE)
    app.add_routes([
        web.get("/", index), web.get("/models.js", models), web.get("/ws", websocket), web.get("/api/log", log),
        web.get("/import.js", importer), web.get("/api/platform", answer(platform)),
        web.post("/api/locate", answer(locate)), web.post("/api/firmware-from", answer(firmware_from)),
        web.get("/examples.js", examples), web.get("/api/projects", answer(projects)),
        web.get("/api/projects/{id}", answer(project_read)), web.put("/api/projects/{id}", answer(project_write)),
        web.delete("/api/projects/{id}", answer(project_delete)), web.post("/api/select", answer(select)),
        web.post("/api/firmware", firmware), web.static("/vendor", HERE / "vendor"),
    ])
    return app


async def serve(args):
    bench = Bench(args.renode, args.projects, args.pico_examples)
    bridge = runner = None
    try:
        if args.file and args.file.suffix.lower() in PLATFORM_SUFFIXES:
            path = args.file.resolve()
            bench.roots.append(path.parent)
            # the id tells the page if it has opened this already, so a reload keeps later changes
            bench.platform = {"t": "open", "path": str(path), "text": path.read_text(errors="replace"),
                              "id": secrets.token_hex(4)}
        elif args.file:
            await bench.set_firmware(args.file.name, args.file.read_bytes())
        bridge = await asyncio.start_server(bench.bridge_connected, "127.0.0.1", 0, limit=1 << 22)
        bench.port = bridge.sockets[0].getsockname()[1]
        runner = web.AppRunner(make_app(bench, args.port), access_log=None)
        await runner.setup()
        stop = asyncio.Event()
        for number in (signal.SIGINT, signal.SIGTERM):
            asyncio.get_running_loop().add_signal_handler(number, stop.set)
        await web.TCPSite(runner, "127.0.0.1", args.port).start()
        print("Pico bench: http://localhost:%d (Ctrl+C stops it)" % args.port, flush=True)
        await stop.wait()
    finally:
        await bench.close()
        if bridge:
            bridge.close()
        if runner:
            await runner.cleanup()


def main():
    parser = argparse.ArgumentParser(description="Board editor that runs firmware in Renode")
    parser.add_argument("file", nargs="?", type=Path, help="firmware (.elf, .uf2, .bin) or a board (.repl, .resc)")
    parser.add_argument("--port", type=int, default=8080)
    parser.add_argument("--renode", default=shutil.which("renode"), help="default: renode from PATH")
    parser.add_argument("--projects", type=Path, default=default_projects(), help="folder of projects, default: %(default)s")
    parser.add_argument("--pico-examples", type=Path,
                        help="pico-examples with folders build and build_pico2, default: tests/pico-examples of any worktree")
    args = parser.parse_args()
    if not args.renode:
        parser.error("renode is not on PATH, use --renode")
    try:
        asyncio.run(serve(args))
    except (BenchError, OSError) as e:
        sys.exit(str(e))


if __name__ == "__main__":
    main()
