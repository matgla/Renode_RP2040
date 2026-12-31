#
# test_server.py
#
# Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
#
# Distributed under the terms of the MIT License.
#

# python3 -m unittest discover -s visualization/bench

import asyncio
import struct
import tempfile
import unittest
from pathlib import Path

from aiohttp.test_utils import AioHTTPTestCase

import server
from server import FLASH_BASE, UF2_MAGIC, BenchError, check_settings, prepare_firmware, uf2_to_bin


def block(address, data, family=0xE48BFF56, flags=0x2000):
    head = struct.pack("<8I", UF2_MAGIC[0], UF2_MAGIC[1], flags, address, len(data), 0, 1, family)
    return head + data.ljust(476, b"\0") + struct.pack("<I", UF2_MAGIC[2])


def elf(machine=40, bits=1):
    return (b"\x7fELF" + bytes([bits])).ljust(18, b"\0") + struct.pack("<H", machine) + bytes(40)


class FirmwareTest(unittest.TestCase):
    def test_uf2_blocks_are_placed_by_address_and_gaps_are_erased(self):
        image, chip = uf2_to_bin(block(FLASH_BASE + 8, b"BBBB") + block(FLASH_BASE, b"AAAA"))
        self.assertEqual(image, b"AAAA\xff\xff\xff\xffBBBB")
        self.assertEqual(chip, "rp2040")

    def test_uf2_absolute_block_is_skipped(self):
        data = block(0x10FFFF00, b"\xef" * 256, 0xE48BFF57) + block(FLASH_BASE, b"AAAA", 0xE48BFF59)
        self.assertEqual(uf2_to_bin(data), (b"AAAA", "rp2350"))

    def test_wrong_files_are_refused(self):
        for name, data in (
            ("a.uf2", b"UF2\n"), ("a.uf2", bytes(512)), ("a.uf2", block(0x20000000, b"RAM!")),
            ("a.uf2", block(FLASH_BASE, b"RISC", 0xE48BFF5A)), ("a.elf", b"text"), ("a.txt", b"text"),
            ("a.elf", elf(machine=62)), ("a.elf", elf(bits=2)), ("a.bin", b""),
        ):
            with self.subTest(name=name, data=data[:8]), self.assertRaises(BenchError):
                prepare_firmware(name, data)

    def test_elf_and_bin_are_passed_on(self):
        self.assertEqual(prepare_firmware("a.axf", elf()), (".elf", elf(), None))
        self.assertEqual(prepare_firmware("a.BIN", b"x"), (".bin", b"x", None))


class SettingsTest(unittest.TestCase):
    def test_only_setters_with_plain_values_are_accepted(self):
        check_settings([["bmp280_1", "SetPressureHpa", [1013.5]], ["gps", "SetLatitude", ["5003.720"]], ["gps", "SetDataValid", []]])
        for call in (["a", "Reset", []], ["a.b", "SetX", []], ["a", "SetX()", []], ["a", "__class__", []], ["a", "SetX", [[1]]]):
            with self.subTest(call=call), self.assertRaises(BenchError):
                check_settings([call])


class RequestTest(AioHTTPTestCase):
    async def get_application(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.folder = Path(folder.name)
        self.bench = server.Bench("renode-is-not-started", self.folder / "projects", self.folder / "examples")
        return server.make_app(self.bench, 8080)

    async def tearDownAsync(self):
        await super().tearDownAsync()
        await self.bench.close()

    async def status(self, path, **headers):
        async with self.client.get(path, headers={"Host": "localhost:8080", **headers}) as response:
            return response.status

    async def test_only_own_page_is_served(self):
        self.assertEqual(await self.status("/"), 200)
        self.assertEqual(await self.status("/models.js"), 200)
        self.assertEqual(await self.status("/vendor/xterm.js", Origin="http://localhost:8080"), 200)
        for path in ("/", "/ws", "/api/log"):
            self.assertEqual(await self.status(path, Host="evil.example:8080"), 403)
            self.assertEqual(await self.status(path, Origin="http://evil.example"), 403)
            self.assertEqual(await self.status(path, Origin="null"), 403)

    async def test_run_without_firmware_is_explained(self):
        ws = await self.client.ws_connect("/ws", headers={"Host": "localhost:8080"})
        self.assertEqual((await ws.receive_json())["state"], "stopped")
        self.assertEqual((await ws.receive_json())["t"], "log")
        await ws.send_json({"t": "run", "chip": "rp2040", "repl": ""})
        self.assertIn("firmware", (await ws.receive_json())["text"])
        await ws.close()

    async def ask(self, method, path, **options):
        async with self.client.request(method, path, headers={"Host": "localhost:8080"}, **options) as response:
            return response.status, await response.json()

    async def test_project_is_kept_with_its_firmware(self):
        board = {"board": {"name": "One"}, "chip": "rp2040", "example": None}
        self.assertEqual(await self.ask("PUT", "/api/projects/one-1", json=board), (200, {}))
        self.assertEqual(await self.ask("GET", "/api/projects/one-1"), (200, board))
        for name in ("old.elf", "new.elf"):
            await self.ask("POST", "/api/firmware?project=one-1&owner=x&name=" + name, data=elf())
        _, found = await self.ask("GET", "/api/projects")
        self.assertEqual([(p["id"], p["name"], p["firmware"]) for p in found["projects"]], [("one-1", "One", "new.elf")])
        self.bench.firmware = None
        self.assertEqual(await self.ask("POST", "/api/select?project=one-1&chip=rp2040"), (200, {"firmware": "new.elf"}))
        self.assertEqual(await self.ask("DELETE", "/api/projects/one-1"), (200, {}))
        self.assertEqual(list(self.bench.projects.iterdir()), [])

    async def test_wrong_projects_are_refused(self):
        for name in ("..", "%2e%2e", "a%2f..%2fb", "A", ".x", "a" * 61):
            with self.subTest(name=name):
                async with self.client.put("/api/projects/" + name, json={"board": {}}, headers={"Host": "localhost:8080"}) as response:
                    self.assertGreaterEqual(response.status, 400)
        for content in (b"", b"[]", b'{"board": 1}'):
            self.assertEqual((await self.ask("PUT", "/api/projects/a", data=content))[0], 400)
        self.assertFalse(self.bench.projects.exists())
        self.assertEqual((await self.ask("DELETE", "/api/projects/none"))[0], 400)

    async def test_damaged_project_does_not_hide_the_others(self):
        self.bench.write_project("good", {"board": {"name": "Good"}})
        (self.bench.projects / "bad").mkdir()
        (self.bench.projects / "bad" / "board.json").write_text("{")
        self.assertEqual([p["id"] for p in self.bench.list_projects()], ["good"])

    async def test_example_firmware_depends_on_the_chip(self):
        path = self.folder / "examples" / "build" / "blink" / "blink.elf"
        path.parent.mkdir(parents=True)
        path.write_bytes(elf())
        _, found = await self.ask("GET", "/api/projects")
        self.assertEqual(found["built"], {"rp2040": ["blink/blink"], "rp2350": []})
        self.assertEqual((await self.ask("POST", "/api/select?example=blink/blink&chip=rp2040"))[1], {"firmware": "blink.elf"})
        status, answer = await self.ask("POST", "/api/select?example=blink/blink&chip=rp2350")
        self.assertEqual(status, 400)
        self.assertIn("build_pico_examples.sh pico2", answer["error"])
        self.assertIsNone(self.bench.firmware)
        (self.folder / "examples" / "secret.elf").write_bytes(elf())
        self.assertEqual((await self.ask("POST", "/api/select?example=../secret&chip=rp2040"))[0], 400)

    async def test_example_is_found_in_the_next_folder(self):
        other = self.folder / "other"
        path = other / "build" / "blink" / "blink.elf"
        path.parent.mkdir(parents=True)
        path.write_bytes(elf())
        self.bench.examples.append(other)  # the first folder has no build
        self.assertEqual(self.bench.list_examples()["rp2040"], ["blink/blink"])
        self.assertEqual((await self.ask("POST", "/api/select?example=blink/blink&chip=rp2040"))[0], 200)
        script = server.REPO / "tests" / "pico-examples" / "build" / "blink" / "blink.elf"
        if not script.exists():
            self.assertEqual(self.bench.allowed(script, server.FIRMWARE_SUFFIXES), path)

    async def test_only_boards_of_the_repository_are_read(self):
        board = server.REPO / "boards" / "raspberry_pico.repl"
        self.assertIn("gpio", (await self.ask("GET", "/api/platform?path=%s" % board))[1]["text"])
        outside = self.folder / "a.repl"
        outside.write_text("secret")
        for path in (outside, board.parent / ".." / ".." / ".." / "a.repl", server.HERE / "server.py", "/etc/passwd"):
            self.assertEqual((await self.ask("GET", "/api/platform?path=%s" % path))[0], 400)
        self.assertEqual((await self.ask("POST", "/api/locate?name=raspberry_pico.repl", data=board.read_bytes()))[1], {"path": str(board)})
        self.assertEqual((await self.ask("POST", "/api/locate?name=raspberry_pico.repl", data=b"other"))[1], {"path": None})

    async def test_log_is_sent_in_groups(self):
        ws = await self.client.ws_connect("/ws", headers={"Host": "localhost:8080"})
        for _ in range(2):
            await ws.receive_json()
        for i in range(600):
            self.bench.add_log(str(i))
        message = await asyncio.wait_for(ws.receive_json(), 2)
        self.assertEqual((len(message["lines"]), message["skipped"], message["lines"][-1]), (500, 100, "599"))
        await ws.close()


class DependencyTest(unittest.TestCase):
    def test_the_simulation_does_not_know_the_page(self):
        files = [server.REPO / "run_firmware.resc"]
        for folder in ("emulation", "cores", "boards", "tests"):
            files += [f for f in (server.REPO / folder).rglob("*") if f.suffix in (".cs", ".csproj", ".repl", ".resc", ".robot", ".resource", ".py")
                      and not {"bin", "obj", "pico-examples"} & set(f.relative_to(server.REPO).parts)]
        self.assertGreater(len(files), 100)
        for path in files:
            with self.subTest(path=str(path.relative_to(server.REPO))):
                self.assertNotRegex(path.read_text(errors="replace"), r"(?i)visuali[sz]ation|pico.?bench")


if __name__ == "__main__":
    unittest.main()
