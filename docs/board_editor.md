# Board editor (Pico bench)
`visualization/bench` is a page on which you build a board from parts, wire it to a Pico or Pico 2, run firmware on it and talk to it over a serial terminal.
It starts Renode by itself. Renode has to be in `PATH`, or give its path with `--renode`.

![Pico bench](../images/bench.png)

```bash
pip3 install -r visualization/requirements.txt   # in a virtual environment
./scripts/build_peripherals.sh
python3 visualization/bench/server.py            # then open http://localhost:8080
python3 visualization/bench/server.py blink.uf2  # with firmware already chosen
python3 visualization/bench/server.py board.resc # with a board from a Renode script or platform (.repl)
```
- **Projects** (folder button or `P`): your projects and boards for 45 programs of pico-examples. A click on an example opens its board with its firmware, **Run** starts it. Build the firmware first with `scripts/build_pico_examples.sh` (and `scripts/build_pico_examples.sh pico2`) in this checkout or in another worktree of the repository, or point `--pico-examples` at a folder that has it. Projects are saved with their firmware as you change them, in `~/.local/share/pico-bench/projects` or in the folder given with `--projects`. An example becomes a project with its first change. Examples are listed in `visualization/bench/examples.js`.
- **Edit**: place LEDs, buttons, 7-segment displays (common cathode or anode) and text on boards and drag wires to the pins of a Pico or Pico 2. The card of the Pico adds wires between two of its pins.
- **Firmware**: choose an `.elf`, `.uf2` or `.bin` file or drop it on the page, then press **Run**. After a change of the boards the button becomes **Apply**, which restarts the simulation.
- **Parts**: the bar at the bottom has the common parts and the ones you used last. **All parts** (or `/`) opens the whole library as a tree with a search by name, purpose or I2C address.
- **Devices**: SSD1306 (64 and 32 rows), LCD1602, HT16K33, BMP280, MCP9808, MPL3115A2, LIS3DH, MMA8451, MPU6050, PA1010D, PCF8523, EEPROM and a potentiometer for the ADC. Click one in Use mode to change what it measures while the firmware runs. The mouse wheel turns a potentiometer under the pointer (Shift for fine steps). The potentiometer works on a Pico and a Pico 2; the I2C devices need a Pico, because I2C of RP2350 is not simulated yet. A new device is one entry in `visualization/bench/models.js`.
- **Serial**: a terminal with keyboard input, as a part on the bench. Its RX goes to a UART TX pin of the Pico and its TX to the RX pin, and it shows only what the firmware sends on that pin. **Enlarge** shows it over the whole page. A bare LF also returns to the first column. In Edit you choose what Enter sends and whether typed text is echoed. It can be added while the firmware runs, and shows the output from the start. Output over USB is not available, because USB is not simulated, so build firmware with `pico_enable_stdio_uart`.
- **Log** (`Log` button): the log of Renode with a filter and levels. The button counts new errors.
- **Files**: the drawn boards as a platform description (`.repl`), a script that starts them in Renode (`.resc`) and the layout (`.json`). Any of them can be opened too, also by dropping it on the page: from a `.repl` or `.resc` written by hand the page takes the parts, their connections, settings and firmware, and places them itself. Peripherals it cannot draw stay in the platform. Commands of a script other than loading and `Set...` calls are ignored.

The server listens on the loopback interface only and refuses requests of other web pages.
Tests: `python3 -m unittest discover -s visualization/bench` and `node --test visualization/bench/test_import.js`

The simulation does not need the editor. Models, platforms and scripts know nothing about it: the editor starts Renode with one more script (`visualization/bench/bridge.py`),
which only uses events and public methods of the models. So any other tool or test can watch a board in the same way, and everything drawn in the editor can be exported and run in plain Renode.
