*** Comments ***
A PIO program toggles GPIO2 every 4 us, the global quantum is 1 us. Other peripherals have to see the edges
4 us apart, not grouped at the moments when the PIO model catches up with the virtual time.

To run it on another platform:
    renode-test tests/unit/pio/pio_edge_timing.robot --variable PLATFORM:/absolute/path/to/platform.repl

*** Settings ***
Suite Setup     Setup
Suite Teardown  Teardown
Test Teardown   Test Teardown
Test Timeout    60 seconds

*** Variables ***
${PLATFORM}     ${CURDIR}/../../../boards/raspberry_pico.repl

*** Keywords ***
Write Register
    [Arguments]                 ${address}  ${value}
    Execute Command             sysbus WriteDoubleWord ${address} ${value}

Read Number
    [Arguments]                 ${command}
    ${text}=                    Execute Command  ${command}
    ${number}=                  Convert To Integer  ${text.strip()}
    RETURN                      ${number}

*** Test Cases ***
Edges Driven By PIO Keep Their Distance In Virtual Time
    Execute Command             $platform_file=@${PLATFORM}
    Execute Command             include @${CURDIR}/pio_edge_timing.resc
    # piosim is a CPU that starts at 1 MIPS, without firmware nothing sets it to the 125 MHz system clock
    Run Keyword And Ignore Error    Execute Command  sysbus.piocpu0 PerformanceInMips 125
    # piosim resets its state when the emulation starts
    Execute Command             emulation RunFor "0.0001"

    Write Register              0x40014014  6             # GPIO2: PIO0
    Write Register              0x50200048  0xe081        # set pindirs, 1
    Write Register              0x5020004c  0xe001        # set pins, 1
    Write Register              0x50200050  0xe000        # set pins, 0
    Write Register              0x502000c8  0x01f40000    # clock divider 500: 4 us per instruction
    Write Register              0x502000cc  0x00002080    # wrap 2 -> 1
    Write Register              0x502000dc  0x04000040    # one SET pin, GPIO2
    Execute Command             record_pin_edges 2
    Write Register              0x50200000  1
    Execute Command             emulation RunFor "0.002"

    ${count}=                   Read Number  pin_edges_count
    ${shortest}=                Read Number  pin_edges_shortest_gap_ns
    ${longest}=                 Read Number  pin_edges_longest_gap_ns
    Should Be True              495 <= ${count} <= 500     Edges: ${count}
    Should Be True              3000 <= ${shortest} and ${longest} <= 5000
    ...                         Edges every 4000 ns expected, gaps from ${shortest} to ${longest} ns
