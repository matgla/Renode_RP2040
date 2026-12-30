*** Settings ***

Resource        ../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Timeout    120 seconds

*** Variables ***

# PIO register offsets (RP2040 datasheet 3.7), SMx are those of state machine 0
${CTRL}             0x000
${IRQ}              0x030
${INSTR_MEM}        0x048
${CLKDIV}           0x0c8
${EXECCTRL}         0x0cc
${INSTR}            0x0d8
${PINCTRL}          0x0dc

# CTRL values
${OFF}              0x000
${ON}               0x001
${RESTART}          0x010
${ON_RESTART}       0x011
${DIV_RESTART}      0x100
${ON_DIV_RESTART}   0x101

# Clock dividers: 0.5 ms and 0.25 ms per cycle
${DIV}              0x17700000
${HALF_DIV}         0x0bb80000

# Instructions
${NOP}              0xa042
${NOP_15}           0xaf42
${JMP_1}            0x0001
${JMP_1_15}         0x0f01
${SET_PIN_LOW}      0xe000
${SET_PIN_HIGH}     0xe001
${SET_PIN_INPUT}    0xe080
${SET_PIN_OUTPUT}   0xe081

# GPIO5
${GPIO5_CTRL}       0x4001402c
${GPIO5_PAD}        0x4001c018
${PAD_PULL_UP}      0x5a
${PAD_PULL_DOWN}    0x56

*** Keywords ***

Prepare PIO
    Execute Command    Clear
    Execute Command    include @${CURDIR}/managed_pio_unit_tests.resc

Write PIO
    [Arguments]    ${offset}    ${value}
    Execute Command    sysbus.pio0 WriteDoubleWord ${offset} ${value}

Run Until Cycle
    [Arguments]    ${cycle}
    ${time}=    Evaluate    "%.6f" % ((${cycle} - ${NOW}) * 0.0005)
    Execute Command    emulation RunFor "${time}"
    Set Test Variable    ${NOW}    ${cycle}

Flags Should Be
    [Arguments]    ${expected}    ${message}
    ${flags}=    Execute Command    sysbus.pio0 ReadDoubleWord ${IRQ}
    Should Be Equal As Integers    ${flags.strip()}    ${expected}    ${message}

Delay Should Take
    [Documentation]    Runs "irq set 0 [31]" and "irq set 1", which are 32 cycles apart if nothing disturbs the delay.
    ...                Each step is "cycle register value", written shortly after that cycle has started.
    ...                The expected values were measured on a Raspberry Pi Pico H.
    [Arguments]    ${expected}    @{steps}
    Execute Command    sysbus.pio0 Reset
    Write PIO    ${INSTR_MEM}    0xdf00
    ${second}=    Evaluate    ${INSTR_MEM} + 4
    Write PIO    ${second}    0xc001
    ${third}=    Evaluate    ${INSTR_MEM} + 8
    Write PIO    ${third}    0x0002
    Write PIO    ${CLKDIV}    ${DIV}
    Set Test Variable    ${NOW}    ${0}
    Write PIO    ${CTRL}    0x111
    Run Until Cycle    ${0.1}
    Flags Should Be    0x1    the program has not started
    FOR    ${step}    IN    @{steps}
        ${cycle}    ${register}    ${value}=    Split String    ${step}
        ${cycle}=    Evaluate    ${cycle} + 0.1
        IF    ${cycle} > ${NOW}    Run Until Cycle    ${cycle}
        Write PIO    ${register}    ${value}
    END
    ${before}=    Evaluate    ${expected} - 0.2
    ${after}=    Evaluate    ${expected} + 0.2
    IF    ${before} > ${NOW}    Run Until Cycle    ${before}
    Flags Should Be    0x1    the delay is shorter than ${expected} cycles
    Run Until Cycle    ${after}
    Flags Should Be    0x3    the delay is longer than ${expected} cycles

Prepare Pin
    [Documentation]    Gives GPIO5 to PIO0 with the overrides in the given CTRL bits. SET controls the pin.
    [Arguments]    ${overrides}=0x0    ${pad}=${PAD_PULL_DOWN}
    Prepare PIO
    Execute Command    sysbus WriteDoubleWord ${GPIO5_PAD} ${pad}
    ${ctrl}=    Evaluate    hex(${overrides} | 6)
    Execute Command    sysbus WriteDoubleWord ${GPIO5_CTRL} ${ctrl}
    Write PIO    ${PINCTRL}    0x040000a0

Execute Instruction
    [Arguments]    ${instruction}
    Write PIO    ${INSTR}    ${instruction}
    Execute Command    emulation RunFor "0.00001"

Pin Should Be
    [Arguments]    ${expected}
    ${state}=    Execute Command    sysbus.gpio GetGpioState 5
    Should Be Equal    ${state.strip()}    ${expected}

*** Test Cases ***

Delay Is Paused While The State Machine Is Disabled
    Prepare PIO
    Delay Should Take    32
    Delay Should Take    40    8 ${CTRL} ${OFF}    16 ${CTRL} ${ON}
    Delay Should Take    96    8 ${CTRL} ${OFF}    72 ${CTRL} ${ON}
    Delay Should Take    36    8 ${CTRL} ${OFF}    10 ${CTRL} ${ON}    12 ${CTRL} ${OFF}    14 ${CTRL} ${ON}
    Delay Should Take    41    31 ${CTRL} ${OFF}    40 ${CTRL} ${ON}
    Delay Should Take    42    0 ${CTRL} ${OFF}    10 ${CTRL} ${ON}
    Delay Should Take    32    8 ${CTRL} ${OFF}    8 ${CTRL} ${ON}

SM_RESTART Clears The Delay
    Prepare PIO
    Delay Should Take    9     8 ${CTRL} ${ON_RESTART}
    Delay Should Take    17    8 ${CTRL} ${RESTART}    16 ${CTRL} ${ON}
    Delay Should Take    17    8 ${CTRL} ${OFF}    12 ${CTRL} ${RESTART}    16 ${CTRL} ${ON}
    Delay Should Take    17    8 ${CTRL} ${OFF}    16 ${CTRL} ${ON_RESTART}

CLKDIV_RESTART Keeps The Delay
    [Documentation]    The restarted divider begins a new cycle at the write, 0.1 cycles after the old one. So the flag comes
    ...                0.9 cycles earlier than the 32 and 40 whole cycles counted on the Pico H.
    Prepare PIO
    Delay Should Take    31.1    8 ${CTRL} ${ON_DIV_RESTART}
    Delay Should Take    39.1    8 ${CTRL} ${OFF}    12 ${CTRL} ${DIV_RESTART}    16 ${CTRL} ${ON}
    Delay Should Take    39.1    8 ${CTRL} ${OFF}    16 ${CTRL} ${ON_DIV_RESTART}

Divider Change Applies To The Rest Of The Delay
    [Documentation]    Counted in cycles of the old length on the Pico H: 21 and 28.
    Prepare PIO
    # The current cycle ends at 9, the other 23 have half the length
    Delay Should Take    20.5    8 ${CLKDIV} ${HALF_DIV}
    Delay Should Take    28    8 ${CTRL} ${OFF}    12 ${CLKDIV} ${HALF_DIV}    16 ${CTRL} ${ON}

Forced Instruction Keeps Or Replaces The Delay
    Prepare PIO
    FOR    ${instruction}    IN    ${NOP}    ${NOP_15}    ${JMP_1}    ${JMP_1_15}
        Delay Should Take    32    8 ${INSTR} ${instruction}
    END
    FOR    ${instruction}    IN    ${NOP}    ${NOP_15}    ${JMP_1}
        Delay Should Take    40    8 ${CTRL} ${OFF}    12 ${INSTR} ${instruction}    16 ${CTRL} ${ON}
    END
    Delay Should Take    17    8 ${CTRL} ${RESTART}    12 ${INSTR} ${NOP_15}    16 ${CTRL} ${ON}

Pin Follows Level And Direction
    Prepare Pin
    Execute Instruction    ${SET_PIN_HIGH}
    Pin Should Be    False
    Execute Instruction    ${SET_PIN_OUTPUT}
    Pin Should Be    True
    Execute Instruction    ${SET_PIN_LOW}
    Pin Should Be    False
    Execute Instruction    ${SET_PIN_HIGH}
    Pin Should Be    True
    # Released, the pull-down takes over
    Execute Instruction    ${SET_PIN_INPUT}
    Pin Should Be    False

Pin Level Set Before The Function Is Selected Reaches The Pin
    Prepare Pin
    Execute Command    sysbus WriteDoubleWord ${GPIO5_CTRL} 0x1f
    Execute Instruction    ${SET_PIN_HIGH}
    Execute Instruction    ${SET_PIN_OUTPUT}
    Pin Should Be    False
    Execute Command    sysbus WriteDoubleWord ${GPIO5_CTRL} 0x6
    Pin Should Be    True

Pin Driven From Outside Is Left Alone
    Prepare Pin
    Execute Command    sysbus.gpio OnGPIO 5 true
    Execute Command    sysbus WriteDoubleWord ${GPIO5_CTRL} 0x1f
    Execute Command    sysbus WriteDoubleWord ${GPIO5_CTRL} 0x6
    Execute Instruction    ${SET_PIN_LOW}
    Pin Should Be    True

OUTOVER Applies To The Pin
    # 1 inverts, 2 and 3 force the level
    Prepare Pin    0x100
    Execute Instruction    ${SET_PIN_OUTPUT}
    Execute Instruction    ${SET_PIN_HIGH}
    Pin Should Be    False
    Execute Instruction    ${SET_PIN_LOW}
    Pin Should Be    True
    Prepare Pin    0x300
    Execute Instruction    ${SET_PIN_OUTPUT}
    Pin Should Be    True

Inverted OEOVER Makes An Open Drain Pin
    [Documentation]    pio/i2c uses this: the level is always low, and direction 1 releases the pin to its pull-up.
    Prepare Pin    0x1000    ${PAD_PULL_UP}
    Execute Instruction    ${SET_PIN_LOW}
    Execute Instruction    ${SET_PIN_OUTPUT}
    Pin Should Be    True
    Execute Instruction    ${SET_PIN_INPUT}
    Pin Should Be    False
    Execute Instruction    ${SET_PIN_OUTPUT}
    Pin Should Be    True
