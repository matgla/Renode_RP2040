# Board visualization

![gui](../images/gui_example.png)

LEDs, buttons and 7-segment displays of a board based on Raspberry Pico can be shown in a web browser. Other boards are not supported yet.

Install the dependencies in the Python environment Renode is started from:

```bash
pip3 install -r visualization/requirements.txt
```

[boards/raspberry_clock.repl](../boards/raspberry_clock.repl) is an example of a board with a LED, a button and a 4-digit 7-segment display. In the Renode console:

```
$platform_file=@boards/raspberry_clock.repl
$global.FIRMWARE=@my_firmware.elf
include @run_firmware.resc
startVisualization 8080
start
```

Open http://localhost:8080. The devices are found by their type, nothing has to be registered.

A 7-segment display is drawn as one with a common cathode: a segment is lit by the high level. Set `commonAnode: true` in its description if the low level lights it, as in [raspberry_7segment.repl](../tests/testcases/gpio/hello_7segment/raspberry_7segment.repl).

| Command | Use |
| :--- | :--- |
| `startVisualization <port>` | starts the server |
| `stopVisualization` | closes the server |
| `visualizationLoadLayout @file` | loads the positions of the devices from a JSON file |
| `visualizationSetBoardElement <name>` | marks a device as a part of the board. It is not drawn yet |

A layout (positions and colors of the devices) is saved with the `save` button in the `layout` section of the page, and it can be loaded there, too. Chromium based browsers ask for the directory and the name of the file. Others, e.g. Firefox, ask only for the name and save the file according to their download settings.
