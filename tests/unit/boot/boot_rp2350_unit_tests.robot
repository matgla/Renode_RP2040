*** Settings ***
Resource        ../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Timeout    60 seconds

*** Variables ***
${WATCHDOG_BASE}     0x400d8000
${VECTOR_CODE}       0x10100000

*** Keywords ***
Prepare Boot
    Execute Command    include @${CURDIR}/boot_rp2350_unit_tests.resc

Get Number
    [Arguments]        ${command}
    ${text}=           Execute Command    ${command}
    ${value}=          Convert To Integer    ${text.strip()}
    RETURN             ${value}

IDAU Of Core Should Be Configured
    [Arguments]        ${cpu}
    ${enabled}=        Execute Command    ${cpu} IDAUEnabled
    Should Be Equal    ${enabled.strip()}    True
    # Region 2 is the one the bootrom checks: 0x7e00-0x7fff, Non-secure callable
    ${region}=         Execute Command    ${cpu} GetIDAURegion 2
    Should Contain     ${region}    From: 0x7e00, To: 0x7fff
    Should Contain     ${region}    Is Non-secure Callable: True

Core 1 Should Wait In The Bootrom
    # wait_for_rcp_salt up to the end of the handshake with core 0
    ${pc}=             Get Number    cpu1 PC
    Should Be True     0x198 <= ${pc} < 0x22e    core 1 is at ${pc}
    # It has to sleep there. A busy loop makes the simulation many times slower.
    ${before}=         Get Number    cpu1 ExecutedInstructions
    Execute Command    emulation RunFor "0.001"
    ${after}=          Get Number    cpu1 ExecutedInstructions
    Should Be True     ${after} - ${before} < 1000    core 1 executed ${after} - ${before} instructions in 1 ms

*** Test Cases ***
Should Load Bootrom Of Stepping A4
    Prepare Boot
    ${version}=        Get Number    sysbus ReadByte 0x13
    Should Be Equal As Integers    ${version}    4

Should Configure IDAU Of Both Cores
    Prepare Boot
    IDAU Of Core Should Be Configured    cpu0
    IDAU Of Core Should Be Configured    cpu1

Should Keep IDAU After Machine Reset
    Prepare Boot
    Execute Command    machine Reset
    IDAU Of Core Should Be Configured    cpu0
    IDAU Of Core Should Be Configured    cpu1

Core 1 Should Wait In The Bootrom For A Launch
    Prepare Boot
    Execute Command    cpu0 IsHalted true
    Execute Command    emulation RunFor "0.001"
    Core 1 Should Wait In The Bootrom

Core 1 Should Wait In The Bootrom After Machine Reset
    Prepare Boot
    Execute Command    cpu0 IsHalted true
    Execute Command    emulation RunFor "0.001"
    Execute Command    machine Reset
    Execute Command    cpu0 IsHalted true
    Execute Command    emulation RunFor "0.001"
    Core 1 Should Wait In The Bootrom

Checks Of The Bootrom Should Pass On Both Cores
    # Since stepping A3 the bootrom checks that reserved bits of the SAU and MPU read as zeros
    Prepare Boot
    Create Log Tester  0
    Execute Command    cpu0 VectorTableOffset 0x0
    Execute Command    emulation RunFor "0.001"
    Should Not Be In Log    rcp_panic

Bootrom Should Start A Watchdog Vector
    # The way out of the bootrom is a branch through the Secure gateways, it needs the IDAU
    Prepare Boot
    Execute Command    sysbus WriteDoubleWord ${VECTOR_CODE} 0xe7fee7fe
    Execute Command    sysbus WriteDoubleWord ${{ ${WATCHDOG_BASE} + 0x1c }} 0xb007c0d3
    Execute Command    sysbus WriteDoubleWord ${{ ${WATCHDOG_BASE} + 0x20 }} ${{ (${VECTOR_CODE} | 1) ^ 0x4ff83f2d }}
    Execute Command    sysbus WriteDoubleWord ${{ ${WATCHDOG_BASE} + 0x24 }} 0x20040000
    Execute Command    sysbus WriteDoubleWord ${{ ${WATCHDOG_BASE} + 0x28 }} ${{ ${VECTOR_CODE} | 1 }}
    Execute Command    cpu0 VectorTableOffset 0x0
    Execute Command    emulation RunFor "0.005"
    ${pc}=             Get Number    cpu0 PC
    Should Be Equal As Integers    ${pc}    ${VECTOR_CODE}
