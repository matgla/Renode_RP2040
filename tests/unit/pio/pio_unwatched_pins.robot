*** Comments ***
piosim doesn't report every edge of pins that nobody listens to. These tests check that it isn't visible.
GPIO2 is a clock, GPIO3 is data that changes on its falling edge: 1, 0, 1, 0... One instruction takes 1 us.

*** Settings ***
Suite Setup     Setup
Suite Teardown  Teardown
Test Setup      Start Clock And Data
Test Teardown   Test Teardown
Test Timeout    60 seconds

*** Keywords ***
Write Register
    [Arguments]                 ${address}  ${value}
    Execute Command             sysbus WriteDoubleWord ${address} ${value}

Read Number
    [Arguments]                 ${command}
    ${text}=                    Execute Command  ${command}
    ${number}=                  Convert To Integer  ${text.strip()}
    RETURN                      ${number}

Start Clock And Data
    Execute Command             include @${CURDIR}/pio_edge_timing.resc
    Execute Command             emulation SetGlobalQuantum "0.0001"
    Execute Command             sysbus.piocpu0 Frequency 125000000
    Execute Command             emulation RunFor "0.0002"
    Write Register              0x40014014  6             # GPIO2, GPIO3: PIO0
    Write Register              0x4001401c  6
    Write Register              0x50200048  0xe083        # set pindirs, 3
    Write Register              0x5020004c  0xe002        # set pins, 2: clock 0, data 1
    Write Register              0x50200050  0xe003        # set pins, 3: clock 1
    Write Register              0x50200054  0xe000        # set pins, 0: clock 0, data 0
    Write Register              0x50200058  0xe001        # set pins, 1: clock 1
    Write Register              0x502000c8  0x007d0000    # clock divider 125: 1 us per instruction
    Write Register              0x502000cc  0x00004080    # wrap 4 -> 1
    Write Register              0x502000dc  0x08000040    # two SET pins, from GPIO2
    Write Register              0x50200000  1
    Execute Command             emulation RunFor "0.001"

*** Test Cases ***
Pin Is Watched Only When Somebody Listens
    ${before}=                  Read Number  pin_is_watched 2
    Should Be Equal As Integers  ${before}  0
    Execute Command             record_pin_edges 2
    ${hook}=                    Read Number  pin_is_watched 2
    Should Be Equal As Integers  ${hook}  1
    # GPIO25 is connected to the LED in the platform file
    ${led}=                     Read Number  pin_is_watched 25
    Should Be Equal As Integers  ${led}  1
    Write Register              0x40014100  0x00004000    # PROC0_INTE0: edge low of GPIO3
    ${interrupt}=               Read Number  pin_is_watched 3
    Should Be Equal As Integers  ${interrupt}  1

Hook Added While The PIO Works Gets Every Edge
    Execute Command             record_pin_edges 2
    Execute Command             emulation RunFor "0.001"
    ${count}=                   Read Number  pin_edges_count
    Should Be True              990 <= ${count} <= 1010     Edges: ${count}

Device That Listens To The Clock Reads Current Data
    Execute Command             sample_pin_on_clock 2 3
    Execute Command             emulation RunFor "0.001"
    ${count}=                   Read Number  sampled_bits_count
    ${repeated}=                Read Number  sampled_bits_repeated
    ${data_watched}=            Read Number  pin_is_watched 3
    Should Be Equal As Integers  ${data_watched}  0
    Should Be True              495 <= ${count} <= 505     Bits: ${count}
    Should Be Equal As Integers  ${repeated}  0

Edges Of Unwatched Pins Are Latched
    Write Register              0x400140f0  0xffffffff    # INTR0
    Execute Command             emulation RunFor "0.0002"
    ${raw}=                     Read Number  sysbus ReadDoubleWord 0x400140f0
    # EDGE_LOW and EDGE_HIGH of GPIO2 and GPIO3
    Should Be Equal As Integers  ${{(${raw} >> 8) & 0xcc}}  ${{0xcc}}
