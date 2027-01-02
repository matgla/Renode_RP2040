*** Variables ***
${XOR}              0x1000
${SET}              0x2000
${CLEAR}            0x3000

${DMA_BASE}         0x50000000
${SYSINFO_BASE}     0x40000000
${BUS_PRIORITY}     0x0
${BUS_ACK}          0x4

*** Keywords ***

# Shared helpers and test bodies. A suite defines ${SETUP}, the bases of its blocks, the offsets of its registers and the numbers
# of its events. Expected values of RP2350 come from tests/hardware/sysblocks_questions (Q1-Q8), RP2040 is assumed to be the same.

Prepare System
    Execute Command    include @${CURDIR}/${SETUP}
    Execute Command    sysbus.resets ReleaseAll

Address
    [Arguments]    ${base}    ${offset}=0
    ${address}=    Evaluate    hex(int("${base}", 0) + int("${offset}", 0))
    RETURN    ${address}

Write
    [Arguments]    ${base}    ${offset}    ${value}
    ${address}=    Address    ${base}    ${offset}
    Execute Command    sysbus WriteDoubleWord ${address} ${value}

Read
    [Arguments]    ${base}    ${offset}
    ${address}=    Address    ${base}    ${offset}
    ${value}=    Execute Command    sysbus ReadDoubleWord ${address}
    RETURN    ${value.strip()}

Should Read
    [Arguments]    ${base}    ${offset}    ${expected}
    ${value}=    Read    ${base}    ${offset}
    Should Be Equal As Integers    ${value}    ${expected}    ${base} + ${offset}

Write Alias
    [Arguments]    ${base}    ${offset}    ${alias}    ${value}
    ${address}=    Evaluate    hex(int("${offset}", 0) + int("${alias}", 0))
    Write    ${base}    ${address}    ${value}

# Aliases and narrow writes of a register whose bits 0-15 can be written
Register Should Have Aliases And Replicate Narrow Writes
    [Arguments]    ${base}    ${offset}    ${mask}
    Write    ${base}    ${offset}    0xffffffff
    Should Read    ${base}    ${offset}    ${mask}
    Write    ${base}    ${offset}    0
    Write Alias    ${base}    ${offset}    ${SET}    0x1
    Should Read    ${base}    ${offset}    0x1
    Write Alias    ${base}    ${offset}    ${XOR}    0x11
    Should Read    ${base}    ${offset}    0x10
    Write Alias    ${base}    ${offset}    ${CLEAR}    0x10
    Should Read    ${base}    ${offset}    0
    ${address}=    Evaluate    hex(int("${base}", 0) + int("${offset}", 0) + 1)
    Execute Command    sysbus WriteByte ${address} 0x5a
    Should Read    ${base}    ${offset}    ${{ 0x5a5a5a5a & ${mask} }}
    ${address}=    Evaluate    hex(int("${base}", 0) + int("${offset}", 0) + 2)
    Execute Command    sysbus WriteWord ${address} 0xa55a
    Should Read    ${base}    ${offset}    ${{ 0xa55aa55a & ${mask} }}
    Write    ${base}    ${offset}    0

Reset Block
    [Arguments]    ${bit}
    Write    ${RESETS_BASE}    ${SET}    ${{ hex(1 << ${bit}) }}

Release Block
    [Arguments]    ${bit}
    Write    ${RESETS_BASE}    ${CLEAR}    ${{ hex(1 << ${bit}) }}

Copy By DMA
    [Arguments]    ${source}    ${destination}    ${count}    ${control}=${DMA_WORDS}
    Write    ${DMA_BASE}    0x0    ${source}
    Write    ${DMA_BASE}    0x4    ${destination}
    Write    ${DMA_BASE}    0x8    ${count}
    Write    ${DMA_BASE}    0xc    ${control}
    Execute Command    emulation RunFor "0.0001"

Select Event
    [Arguments]    ${counter}    ${event}
    Write    ${BUSCTRL_BASE}    ${{ hex(${PERFSEL0} + 8 * ${counter}) }}    ${event}
    Write    ${BUSCTRL_BASE}    ${{ hex(${PERFCTR0} + 8 * ${counter}) }}    0

Counter Should Be
    [Arguments]    ${counter}    ${expected}
    Should Read    ${BUSCTRL_BASE}    ${{ hex(${PERFCTR0} + 8 * ${counter}) }}    ${expected}

# The code is at 0x20000000. Runs until the branch to itself at its end
Run On Core 0
    [Arguments]    @{words}
    ${offset}=    Set Variable    ${0}
    FOR    ${word}    IN    @{words}
        Write    0x20000000    ${offset}    ${word}
        ${offset}=    Evaluate    ${offset} + 4
    END
    Execute Command    cpu0 PC 0x20000000
    Execute Command    cpu0 IsHalted false
    Execute Command    emulation RunFor "0.0001"
    Execute Command    cpu0 IsHalted true

Halted Flags Should Follow The Cores
    [Arguments]    ${base}    ${offset}    ${others}=0
    Should Read    ${base}    ${offset}    ${{ ${others} | 3 }}
    # Not a core: a branch to itself, so that it can run
    Write    0x20000000    0    0xe7fee7fe
    Execute Command    cpu1 PC 0x20000000
    Execute Command    cpu1 IsHalted false
    Should Read    ${base}    ${offset}    ${{ ${others} | 1 }}
    # A core that the PSM holds in reset is not halted, Q3
    Write    ${PSM_BASE}    0x4    ${{ hex(1 << ${PSM_PROC1}) }}
    Should Read    ${base}    ${offset}    ${{ ${others} | 1 }}
    Write    ${PSM_BASE}    0x4    0
    Should Read    ${base}    ${offset}    ${{ ${others} | 1 }}
    Execute Command    emulation RunFor "0.00001"
    Should Read    ${base}    ${offset}    ${{ ${others} | 1 }}

# loop: ldr r6, [r2]; b loop. Counting is switched while the core runs
Core Should Be Counted Only When It Is Switched On
    Select Event    0    ${APB_ACCESS}
    Execute Command    sysbus.busctrl CountCoreAccesses false
    Execute Command    cpu0 SetRegister 2 ${SYSINFO_BASE}
    Write    0x20000000    0    0xe7fd6816
    Execute Command    cpu0 PC 0x20000000
    Execute Command    cpu0 IsHalted false
    Execute Command    emulation RunFor "0.0001"
    Counter Should Be    0    0
    # The DMA is counted all the same
    Copy By DMA    0x20001000    ${SYSINFO_BASE}    4
    Counter Should Be    0    4
    Execute Command    sysbus.busctrl CountCoreAccesses true
    Execute Command    emulation RunFor "0.0001"
    ${counted}=    Read    ${BUSCTRL_BASE}    ${{ hex(${PERFCTR0}) }}
    Should Be True    ${counted} > 1000
    Execute Command    sysbus.busctrl CountCoreAccesses false
    Execute Command    emulation RunFor "0.0001"
    Counter Should Be    0    ${counted}

Startup Script Should Switch Core Counting
    [Arguments]    ${board}
    Execute Command    Clear
    Execute Command    include @${CURDIR}/../../../boards/${board}
    ${counted}=    Execute Command    sysbus.busctrl CountCoreAccesses
    Should Be Equal    ${counted.strip()}    False
    Execute Command    Clear
    Execute Command    $count_core_accesses=true
    Execute Command    include @${CURDIR}/../../../boards/${board}
    ${counted}=    Execute Command    sysbus.busctrl CountCoreAccesses
    Should Be Equal    ${counted.strip()}    True
    [Teardown]    Execute Command    $count_core_accesses=false
