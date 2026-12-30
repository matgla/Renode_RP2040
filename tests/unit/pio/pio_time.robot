*** Comments ***
PIO blocks are executed when somebody accesses them and at the end of every quantum. They have to count the same cycles and
a core has to see the PIO at its own time, also in the middle of a quantum.

*** Settings ***
Resource        pio.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Setup      Create Machine
Test Teardown   Test Teardown
Test Timeout    60 seconds

*** Keywords ***
Create Machine
    Create PIO Machine
    Execute Command             emulation SetGlobalQuantum "0.0001"
    Execute Command             sysbus.pio0 Frequency 125000000
    Execute Command             sysbus.pio1 Frequency 125000000

Write Register
    [Arguments]                 ${address}  ${value}
    Execute Command             sysbus WriteDoubleWord ${address} ${value}

Read Number
    [Arguments]                 ${command}
    ${text}=                    Execute Command  ${command}
    ${number}=                  Convert To Integer  ${text.strip()}
    RETURN                      ${number}

Start Square Wave
    [Documentation]             PIO0 changes GPIO2 every 1 us
    Write Register              0x40014014  6
    Write Register              0x50200048  0xe081        # set pindirs, 1
    Write Register              0x5020004c  0xe001        # set pins, 1
    Write Register              0x50200050  0xe000        # set pins, 0
    Write Register              0x502000c8  0x007d0000    # clock divider 125
    Write Register              0x502000cc  0x00002080    # wrap 2 -> 1
    Write Register              0x502000dc  0x04000040    # one SET pin, GPIO2
    Write Register              0x50200000  1

Cycles Should Be Close
    [Arguments]                 ${first}  ${second}
    ${difference}=              Evaluate  abs(${first} - ${second})
    Should Be True              ${difference} <= 2  ${first} and ${second} cycles

Core Reads FIFO Level After 35 us
    [Arguments]                 ${delay}
    Reset Emulation
    Create Machine
    Execute Command             emulation RunFor "0.001"
    Write Register              0x50200048  0x8000        # push noblock
    Write Register              0x502000c8  0x04e20000    # clock divider 1250
    Write Register              0x502000cc  0x00000000    # wrap 0 -> 0
    Write Register              0x20000000  0x2a004a07
    Write Register              0x20000004  0x3a01d001
    Write Register              0x20000008  0x4806d1fd
    Write Register              0x2000000c  0x60012101
    Write Register              0x20000010  0x3a014a05
    Write Register              0x20000014  0x68c3d1fd
    Write Register              0x20000018  0x60234c04
    Write Register              0x2000001c  0x0000e7fe
    Write Register              0x20000020  0x00000000
    Write Register              0x20000024  0x50200000
    Write Register              0x20000028  0x0000088b
    Write Register              0x2000002c  0x20001000
    Write Register              0x20000020  ${delay}
    Execute Command             sysbus.cpu0 PerformanceInMips 125
    Execute Command             sysbus.cpu0 PC 0x20000000
    Execute Command             sysbus.cpu0 SP 0x20040000
    Execute Command             sysbus.cpu0 IsHalted false
    # Renode starts the core in the second quantum
    Execute Command             emulation RunFor "0.0002"
    ${level}=                   Read Number  sysbus ReadDoubleWord 0x20001000
    ${level}=                   Evaluate  ${level} >> 4 & 15
    Should Be True              3 <= ${level} <= 4     FIFO level: ${level}

*** Test Cases ***
Program Started Later Works From The Beginning
    Execute Command             emulation RunFor "0.01"
    Execute Command             record_pin_edges 2
    Start Square Wave
    # Exactly one quantum
    Execute Command             emulation RunFor "0.0001"
    ${count}=                   Read Number  pin_edges_count
    Should Be True              97 <= ${count} <= 101     Edges: ${count}

Unused PIO Counts The Same Cycles
    Execute Command             emulation RunFor "0.001"
    Execute Command             sysbus.pio0 Frequency 48000000
    Execute Command             sysbus.pio1 Frequency 48000000
    ${start}=                   Read Number  sysbus.pio0 Cycle
    Start Square Wave
    Execute Command             emulation RunFor "0.0025"
    ${awake}=                   Read Number  sysbus.pio0 Cycle
    ${asleep}=                  Read Number  sysbus.pio1 Cycle
    Cycles Should Be Close      ${awake}  ${asleep}
    ${elapsed}=                 Evaluate  ${awake} - ${start}
    Cycles Should Be Close      ${elapsed}  120000

Halted PIO Is Not Started By A Write
    Skip If                     "piosim" not in "${PIO_BOARD}"  Only piosim is a CPU that can be halted
    Execute Command             emulation RunFor "0.001"
    Execute Command             sysbus.pio0 IsHalted true
    Execute Command             record_pin_edges 2
    Start Square Wave
    Execute Command             emulation RunFor "0.001"
    ${halted}=                  Read Number  pin_edges_count
    Should Be Equal As Integers  ${halted}  0
    Execute Command             sysbus.pio0 IsHalted false
    Execute Command             emulation RunFor "0.001"
    ${resumed}=                 Read Number  pin_edges_count
    Should Be True              897 <= ${resumed} <= 1010     Edges: ${resumed}


Core Sees The PIO At Its Own Time
    [Documentation]             A state machine pushes one word every 10 us. The core starts it after a delay, waits 35 us and
    ...                         reads FLEVEL, all within one quantum
    [Template]                  Core Reads FIFO Level After 35 us
    0
    1000
    3500
