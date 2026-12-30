*** Comments ***
The suites in this directory run on the default PIO model and, by scripts/run_unit_tests.py, also on piosim:
    renode-test tests/unit/pio/pio_time.robot --variable PIO_BOARD:raspberry_pico_piosim.repl

*** Variables ***
${PIO_BOARD}                    raspberry_pico.repl

*** Keywords ***
Create PIO Machine
    Execute Command             $platform_file=@${CURDIR}/../../../boards/${PIO_BOARD}
    Execute Command             include @${CURDIR}/pio_edge_timing.resc
