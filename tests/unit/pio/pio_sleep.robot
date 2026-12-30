*** Comments ***
A PIO that was never written doesn't take part in the synchronization of CPUs. Its first write wakes it up, nothing else may
be different than for a PIO that worked all the time.

*** Settings ***
Suite Setup     Setup
Suite Teardown  Teardown
Test Setup      Create Machine
Test Teardown   Test Teardown
Test Timeout    60 seconds

*** Keywords ***
Create Machine
    Execute Command             include @${CURDIR}/pio_edge_timing.resc
    Execute Command             emulation SetGlobalQuantum "0.0001"
    Execute Command             sysbus.piocpu0 Frequency 125000000
    Execute Command             sysbus.piocpu1 Frequency 125000000

Write Register
    [Arguments]                 ${address}  ${value}
    Execute Command             sysbus WriteDoubleWord ${address} ${value}

Read Number
    [Arguments]                 ${command}
    ${text}=                    Execute Command  ${command}
    ${number}=                  Convert To Integer  ${text.strip()}
    RETURN                      ${number}

Should Sleep
    [Arguments]                 ${pio}  ${expected}
    ${sleeping}=                Execute Command  sysbus.${pio} Sleeping
    Should Be Equal             ${sleeping.strip()}  ${expected}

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

*** Test Cases ***
Only A Written PIO Is Awake
    Execute Command             emulation RunFor "0.001"
    Should Sleep                piocpu0  True
    Should Sleep                piocpu1  True
    Execute Command             sysbus ReadDoubleWord 0x50200004
    Should Sleep                piocpu0  True
    Write Register              0x502000c8  0x00010000
    Execute Command             emulation RunFor "0.001"
    Should Sleep                piocpu0  False
    Should Sleep                piocpu1  True

Program Started After Sleeping Works From The Beginning
    Execute Command             emulation RunFor "0.01"
    Should Sleep                piocpu0  True
    Execute Command             record_pin_edges 2
    Start Square Wave
    # Exactly one quantum
    Execute Command             emulation RunFor "0.0001"
    ${count}=                   Read Number  pin_edges_count
    Should Be True              97 <= ${count} <= 101     Edges: ${count}

Sleeping PIO Counts The Same Cycles
    Execute Command             emulation RunFor "0.001"
    Execute Command             sysbus.piocpu0 Frequency 48000000
    Execute Command             sysbus.piocpu1 Frequency 48000000
    ${start}=                   Read Number  sysbus.piocpu0 Cycle
    Start Square Wave
    Execute Command             emulation RunFor "0.0025"
    ${awake}=                   Read Number  sysbus.piocpu0 Cycle
    ${asleep}=                  Read Number  sysbus.piocpu1 Cycle
    Cycles Should Be Close      ${awake}  ${asleep}
    ${elapsed}=                 Evaluate  ${awake} - ${start}
    Cycles Should Be Close      ${elapsed}  120000

Halted PIO Is Not Started By A Write
    Execute Command             emulation RunFor "0.001"
    Execute Command             sysbus.piocpu0 IsHalted true
    Execute Command             record_pin_edges 2
    Start Square Wave
    Execute Command             emulation RunFor "0.001"
    ${halted}=                  Read Number  pin_edges_count
    Should Be Equal As Integers  ${halted}  0
    Execute Command             sysbus.piocpu0 IsHalted false
    Execute Command             emulation RunFor "0.001"
    ${resumed}=                 Read Number  pin_edges_count
    Should Be True              897 <= ${resumed} <= 1010     Edges: ${resumed}

PIO Sleeps Again After A Reset
    Start Square Wave
    Execute Command             emulation RunFor "0.001"
    Should Sleep                piocpu0  False
    Execute Command             sysbus.piocpu0 Reset
    Execute Command             emulation RunFor "0.001"
    Should Sleep                piocpu0  True
