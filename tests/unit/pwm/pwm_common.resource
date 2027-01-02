*** Variables ***

# Registers of slice 0, the next slice is at +0x14
${CSR}              0x00
${DIV}              0x04
${CTR}              0x08
${CC}               0x0c
${TOP}              0x10

*** Keywords ***

# Shared keywords and test bodies for the PWM suites. The chip-specific .robot file defines ${SETUP}, ${SLICES},
# ${PWM_IRQ}, ${PWM_BASE}, ${XOSC_BASE}, ${CLOCKS_BASE}, ${GPIO_BASE}, ${SYS_DIV_TWO} and the offsets of the
# global registers ${EN}, ${INTR}, ${INTE}, ${INTF}, ${INTS}.
#
# clk_sys is the 12 MHz crystal: 1 ms is 12000 cycles.

Prepare PWM
    Execute Command    include @${CURDIR}/${SETUP}
    Write    ${XOSC_BASE}    0x00    0xfabaa0
    # clk_ref from XOSC, clk_sys from clk_ref
    Write    ${CLOCKS_BASE}    0x30    2
    Write    ${CLOCKS_BASE}    0x3c    0
    ${frequency}=    Execute Command    sysbus.clocks SystemClockFrequency
    Should Be Equal As Integers    ${frequency.strip()}    12000000

Write
    [Arguments]    ${base}    ${offset}    ${value}
    ${address}=    Evaluate    hex(${base} + ${offset})
    Execute Command    sysbus WriteDoubleWord ${address} ${value}

Read PWM
    [Arguments]    ${offset}
    ${address}=    Evaluate    hex(${PWM_BASE} + ${offset})
    ${value}=    Execute Command    sysbus ReadDoubleWord ${address}
    ${number}=    Evaluate    int("${value.strip()}", 0)
    RETURN    ${number}

Write PWM
    [Arguments]    ${offset}    ${value}
    Write    ${PWM_BASE}    ${offset}    ${value}

PWM Should Be
    [Arguments]    ${offset}    ${expected}
    ${value}=    Read PWM    ${offset}
    Should Be Equal As Integers    ${value}    ${expected}

Slice Register
    [Arguments]    ${slice}    ${register}
    ${offset}=    Evaluate    hex(${slice} * 0x14 + ${register})
    RETURN    ${offset}

Write Slice
    [Arguments]    ${slice}    ${register}    ${value}
    ${offset}=    Slice Register    ${slice}    ${register}
    Write PWM    ${offset}    ${value}

Slice Should Be
    [Arguments]    ${slice}    ${register}    ${expected}
    ${offset}=    Slice Register    ${slice}    ${register}
    PWM Should Be    ${offset}    ${expected}

Counter Should Be Near
    [Arguments]    ${slice}    ${expected}    ${tolerance}=2
    ${offset}=    Slice Register    ${slice}    ${CTR}
    ${value}=    Read PWM    ${offset}
    Should Be True    abs(${value} - ${expected}) <= ${tolerance}    counter ${value}, expected ${expected}

Run For
    [Arguments]    ${seconds}
    Execute Command    emulation RunFor "${seconds}"

Set Quantum
    [Arguments]    ${seconds}
    Execute Command    emulation SetGlobalQuantum "${seconds}"

Select PWM On Pin
    [Arguments]    ${pin}
    # Like gpio_set_function: IE = 1, ISO = 0, keeping the pulls, before the function
    ${pad_offset}=    Evaluate    4 * ${pin} + 4
    ${pad_address}=    Evaluate    hex(int("${PADS_BASE}", 0) + ${pad_offset})
    ${pad_value}=    Execute Command    sysbus ReadDoubleWord ${pad_address}
    ${pad_value}=    Set Variable    ${pad_value.strip()}
    ${pad_value}=    Evaluate    hex((int("${pad_value}", 0) | 0x40) & ~0x100)
    Write    ${PADS_BASE}    ${pad_offset}    ${pad_value}
    ${offset}=    Evaluate    8 * ${pin} + 4
    Write    ${GPIO_BASE}    ${offset}    4

Pin Should Be
    [Arguments]    ${pin}    ${expected}
    ${state}=    Execute Command    sysbus.gpio GetGpioState ${pin}
    Should Be Equal    ${state.strip()}    ${expected}    pin ${pin}

Drive Pin
    [Arguments]    ${pin}    ${level}
    Execute Command    sysbus.gpio OnGPIO ${pin} ${level}

Count Edges
    [Arguments]    ${pin}
    Execute Command    python "edges${pin} = []; monitor.Machine['sysbus.gpio'].GetGpio(${pin}).AddStateChangedHook(lambda state: edges${pin}.append(state))"

Edges Should Be Near
    [Arguments]    ${pin}    ${expected}    ${tolerance}=0
    ${count}=    Execute Command    python "print(len(edges${pin}))"
    Should Be True    abs(${count.strip()} - ${expected}) <= ${tolerance}    ${count.strip()} edges on pin ${pin}, expected ${expected}

Clear Pending Interrupt
    [Arguments]    ${irq}
    ${bit}=    Evaluate    hex(1 << ${irq})
    FOR    ${core}    IN    0    1
        Execute Command    sysbus WriteDoubleWord 0xe000e280 ${bit} sysbus.cpu${core}
    END

Interrupt Should Be Pending
    # On both cores
    [Arguments]    ${irq}    ${expected}
    FOR    ${core}    IN    0    1
        ${value}=    Execute Command    sysbus ReadDoubleWord 0xe000e200 sysbus.cpu${core}
        ${bit}=    Evaluate    (int("${value.strip()}", 0) >> ${irq}) & 1
        Should Be Equal As Integers    ${bit}    ${expected}    IRQ ${irq} on core ${core}
    END

Latch Wrap
    # Leaves the slice stopped with its flag in INTR set
    [Arguments]    ${slice}
    Write Slice    ${slice}    ${TOP}    0
    Write Slice    ${slice}    ${CSR}    1
    Run For    0.0001
    Write Slice    ${slice}    ${CSR}    0

# --- Test bodies ---

Registers Should Keep Written Values And Reset
    # CSR without EN and the self-clearing PH_ADV and PH_RET
    @{table}=    Create List    ${CSR}    0xffffff3e    0x3e    0    ${DIV}    0xffffffff    0xfff    0x10
    ...    ${CTR}    0xffffffff    0xffff    0    ${CC}    0xffffffff    0xffffffff    0    ${TOP}    0xffff1234    0x1234    0xffff
    FOR    ${slice}    IN RANGE    ${SLICES}
        FOR    ${register}    ${written}    ${kept}    ${reset}    IN    @{table}
            Write Slice    ${slice}    ${register}    ${written}
            Slice Should Be    ${slice}    ${register}    ${kept}
        END
    END
    Execute Command    sysbus.pwm Reset
    FOR    ${slice}    IN RANGE    ${SLICES}
        FOR    ${register}    ${written}    ${kept}    ${reset}    IN    @{table}
            Slice Should Be    ${slice}    ${register}    ${reset}
        END
    END

Global Registers Should Have One Bit Per Slice
    [Arguments]    @{registers}
    ${mask}=    Evaluate    hex((1 << ${SLICES}) - 1)
    FOR    ${register}    IN    @{registers}
        Write PWM    ${register}    0xffffffff
        PWM Should Be    ${register}    ${mask}
        Write PWM    ${register}    0
        PWM Should Be    ${register}    0
    END

En Should Alias Csr
    ${last}=    Evaluate    ${SLICES} - 1
    ${bit}=    Evaluate    hex(1 << ${last})
    Write Slice    ${last}    ${CSR}    0x05
    PWM Should Be    ${EN}    ${bit}
    Write PWM    ${EN}    1
    Slice Should Be    ${last}    ${CSR}    0x04
    Slice Should Be    0    ${CSR}    0x01

Aliases Should Work
    Write PWM    ${CC}    0x00ff00ff
    Write PWM    0x1000 + ${CC}    0x0000ffff
    PWM Should Be    ${CC}    0x00ffff00
    Write PWM    0x2000 + ${CC}    0x10000001
    PWM Should Be    ${CC}    0x10ffff01
    Write PWM    0x3000 + ${CC}    0x00ff0001
    PWM Should Be    ${CC}    0x1000ff00

Narrow Writes Should Be Replicated
    # RP2040 datasheet 2.1.4, RP2350 2.1.5
    ${low}=    Evaluate    hex(${PWM_BASE} + ${CC})
    ${high}=    Evaluate    hex(${PWM_BASE} + ${CC} + 2)
    Write PWM    ${CC}    0
    Execute Command    sysbus WriteWord ${low} 0x1234
    PWM Should Be    ${CC}    0x12341234
    Execute Command    sysbus WriteWord ${high} 0x5678
    PWM Should Be    ${CC}    0x56785678
    Execute Command    sysbus WriteByte ${low} 0xab
    PWM Should Be    ${CC}    0xabababab

Counter Should Follow Divider
    FOR    ${divider}    ${expected}    IN
    ...    0x010    12000
    ...    0x020    6000
    ...    0x018    8000
    ...    0x100    750
    ...    0x000    46
        Write PWM    ${CSR}    0
        Write PWM    ${CTR}    0
        Write PWM    ${DIV}    ${divider}
        Write PWM    ${CSR}    1
        Run For    0.001
        Counter Should Be Near    0    ${expected}
    END

Counter Should Wrap After Top
    Write PWM    ${TOP}    4999
    Write PWM    ${CSR}    1
    Run For    0.0004
    Counter Should Be Near    0    4800
    PWM Should Be    ${INTR}    0
    Run For    0.0006
    Counter Should Be Near    0    2000
    PWM Should Be    ${INTR}    1

Phase Correct Should Count Down
    # The flag is set by the return to 0, not at TOP
    Write PWM    ${TOP}    4999
    Write PWM    ${CSR}    3
    Run For    0.0006
    Counter Should Be Near    0    2799
    PWM Should Be    ${INTR}    0
    Run For    0.0004
    Counter Should Be Near    0    2000
    PWM Should Be    ${INTR}    1

Phase Correct Should Stay At Both Ends
    # The period is 2 * (TOP + 1). INTR is set by the 8th count, the one that starts the next period
    Write PWM    ${TOP}    3
    Write PWM    ${DIV}    0x640
    Write PWM    ${CSR}    3
    Run For    0.00005
    PWM Should Be    ${INTR}    0
    Run For    0.00001
    PWM Should Be    ${INTR}    1
    PWM Should Be    ${CTR}    0

Phase Correct Period Should Be Exact
    [Arguments]    ${quantum}
    Set Quantum    ${quantum}
    Select PWM On Pin    0
    Count Edges    0
    Write PWM    ${TOP}    3
    Write PWM    ${CC}    2
    Write PWM    ${CSR}    3
    Run For    0.001
    # 1500 periods of 8 cycles
    Edges Should Be Near    0    3000    2

Phase Correct Should Work With Top Zero
    Write PWM    ${TOP}    0
    Write PWM    ${CSR}    3
    Run For    0.0001
    PWM Should Be    ${CTR}    0
    PWM Should Be    ${INTR}    1

First Count Should Come At Once
    # Also after a stop in the middle of a count
    Write PWM    ${DIV}    0xff0
    FOR    ${expected}    IN    1    2    3
        Write PWM    ${CSR}    1
        Run For    0.00001
        PWM Should Be    ${CTR}    ${expected}
        Write PWM    ${CSR}    0
    END

Counter Should Follow Clk Sys
    Write PWM    ${CSR}    1
    Run For    0.001
    Write    ${CLOCKS_BASE}    0x40    ${SYS_DIV_TWO}
    Run For    0.001
    Counter Should Be Near    0    18000
    Write    ${XOSC_BASE}    0x00    0xd1eaa0
    Run For    0.001
    Counter Should Be Near    0    18000
    Write    ${XOSC_BASE}    0x00    0xfabaa0
    Run For    0.001
    Counter Should Be Near    0    24000    4

Disabled Slice Should Keep Counter And Pins
    Select PWM On Pin    0
    Write PWM    ${TOP}    11999
    Write PWM    ${CC}    3000
    Write PWM    ${CSR}    1
    Run For    0.0002
    Write PWM    ${CSR}    0
    Run For    0.001
    Counter Should Be Near    0    2400
    Pin Should Be    0    True
    Write PWM    ${CSR}    1
    Run For    0.0002
    Counter Should Be Near    0    4800
    Pin Should Be    0    False

Outputs Should Follow Compare Levels
    # GPIO0 and GPIO16 are both PWM0 A, GPIO1 is PWM0 B
    [Arguments]    ${csr_value}    ${a_active}    ${b_active}
    ${a_idle}=    Evaluate    str(not ${a_active})
    ${b_idle}=    Evaluate    str(not ${b_active})
    FOR    ${pin}    IN    0    1    16
        Select PWM On Pin    ${pin}
    END
    Write PWM    ${TOP}    11999
    # B = 9000, A = 3000
    Write PWM    ${CC}    0x23280bb8
    Write PWM    ${CSR}    ${csr_value}
    FOR    ${step}    ${a}    ${b}    IN
    ...    0.0002    ${a_active}    ${b_active}
    ...    0.0003    ${a_idle}    ${b_active}
    ...    0.0003    ${a_idle}    ${b_idle}
    ...    0.0003    ${a_active}    ${b_active}
        Run For    ${step}
        Pin Should Be    0    ${a}
        Pin Should Be    16    ${a}
        Pin Should Be    1    ${b}
    END

Pin Should Follow A Running Slice After Function Change
    Write PWM    ${TOP}    11999
    Write PWM    ${CC}    6000
    Write PWM    ${CSR}    1
    Run For    0.0002
    Pin Should Be    0    False
    Select PWM On Pin    0
    Run For    0.0001
    Pin Should Be    0    True
    Run For    0.0004
    Pin Should Be    0    False

Zero And Full Duty Should Have No Edges
    Select PWM On Pin    0
    Select PWM On Pin    1
    Write PWM    ${TOP}    99
    # A = 0, B = TOP + 1
    Write PWM    ${CC}    0x00640000
    Write PWM    ${CSR}    1
    Run For    0.0001
    Count Edges    0
    Count Edges    1
    Run For    0.001
    Pin Should Be    0    False
    Pin Should Be    1    True
    Edges Should Be Near    0    0
    Edges Should Be Near    1    0

Every Edge Should Reach The Pin
    # The configuration of hello_pwm: a period of 4 cycles, much shorter than the quantum
    [Arguments]    ${quantum}
    Set Quantum    ${quantum}
    Select PWM On Pin    0
    Select PWM On Pin    1
    Count Edges    0
    Count Edges    1
    Write PWM    ${TOP}    3
    Write PWM    ${CC}    0x00030001
    Write PWM    ${CSR}    1
    Run For    0.001
    Edges Should Be Near    0    6000    4
    Edges Should Be Near    1    6000    4

Compare And Top Should Change At The Wrap
    Select PWM On Pin    0
    Write PWM    ${TOP}    11999
    Write PWM    ${CC}    3000
    Write PWM    ${CSR}    1
    Run For    0.0001
    Write PWM    ${CC}    4000
    Write PWM    ${TOP}    5999
    # Cycle 3600: below the new level, above the old one
    Run For    0.0002
    Pin Should Be    0    False
    # Cycle 9600: above the new TOP
    Run For    0.0005
    Counter Should Be Near    0    9600
    # Cycle 15600, 3600 after the wrap
    Run For    0.0005
    Counter Should Be Near    0    3600
    Pin Should Be    0    True
    # Cycle 20400, 2400 after the second one
    Run For    0.0004
    Counter Should Be Near    0    2400

Stopped Slice Should Take Top But Not Compare
    # Measured on RP2350 with tests/hardware/pwm_questions: CC waits for the wrap unless the slice starts at 0
    Select PWM On Pin    0
    Write PWM    ${CC}    6000
    Write PWM    ${CSR}    1
    Run For    0.0002
    Write PWM    ${CSR}    0
    Write PWM    ${CC}    1000
    Write PWM    ${TOP}    5999
    Write PWM    ${CSR}    1
    # Cycle 4800 of the same period
    Run For    0.0002
    Counter Should Be Near    0    4800
    Pin Should Be    0    True
    # Cycle 8400, 2400 after the wrap at the new TOP
    Run For    0.0003
    Counter Should Be Near    0    2400
    Pin Should Be    0    False
    PWM Should Be    ${INTR}    1

Compare After A Start
    [Arguments]    ${start}    ${expected}
    Select PWM On Pin    0
    Write PWM    ${CC}    6000
    Write PWM    ${CTR}    ${start}
    Write PWM    ${CSR}    1
    Run For    0.0002
    ${count}=    Evaluate    ${start} + 2400
    Counter Should Be Near    0    ${count}
    Pin Should Be    0    ${expected}

Counter Above Top Should Count On
    Write PWM    ${CTR}    100
    Write PWM    ${TOP}    3
    Write PWM    ${CSR}    1
    Run For    0.001
    Counter Should Be Near    0    12100
    PWM Should Be    ${INTR}    0
    # Over 0xffff it starts from 0
    Write PWM    ${CSR}    0
    Write PWM    ${CTR}    60000
    Write PWM    ${TOP}    4999
    Write PWM    ${CSR}    1
    Run For    0.001
    Counter Should Be Near    0    1464
    PWM Should Be    ${INTR}    1

Disabled Output Should Follow Inversion Only
    Select PWM On Pin    0
    Write PWM    ${CC}    100
    Run For    0.0001
    Pin Should Be    0    False
    Write PWM    ${CSR}    4
    Pin Should Be    0    True
    # The same after a stop with the output high. A write to CTR does not change it
    Write PWM    ${CSR}    1
    Run For    0.000002
    Write PWM    ${CSR}    0
    Pin Should Be    0    True
    Write PWM    ${CSR}    4
    Pin Should Be    0    False
    Write PWM    ${CSR}    0
    Write PWM    ${CTR}    1000
    Pin Should Be    0    True

Phase Bits Should Move The Counter By One
    # Slice 1 is compared with slice 0, which runs in lockstep
    Write Slice    0    ${DIV}    0x100
    Write Slice    1    ${DIV}    0x100
    Write PWM    ${EN}    3
    Run For    0.0001
    Slices Should Differ By    0
    Write Slice    1    ${CSR}    0x81
    Run For    0.0001
    Slices Should Differ By    1
    Slice Should Be    1    ${CSR}    0x01
    FOR    ${difference}    IN    0    -1
        Write Slice    1    ${CSR}    0x41
        Run For    0.0001
        Slices Should Differ By    ${difference}
        Slice Should Be    1    ${CSR}    0x01
    END

Slices Should Differ By
    [Arguments]    ${expected}
    ${first}=    Read PWM    ${CTR}
    ${second}=    Read PWM    0x14 + ${CTR}
    Should Be True    ${second} - ${first} == ${expected}    slices at ${first} and ${second}, expected difference ${expected}

Phase Advance Should Move A Disabled Slice
    # Described by pwm_set_enabled of the SDK
    # The output takes the level of the count that is left, measured on RP2350
    Select PWM On Pin    0
    Write PWM    ${CC}    1
    FOR    ${expected}    ${level}    IN    1    True    2    False    3    False
        Write PWM    ${CSR}    0x80
        Run For    0.0001
        PWM Should Be    ${CTR}    ${expected}
        PWM Should Be    ${CSR}    0
        Pin Should Be    0    ${level}
    END

Phase Retard Should Wait For A Running Slice
    Write PWM    ${DIV}    0x100
    Write PWM    ${CSR}    0x40
    Run For    0.0001
    PWM Should Be    ${CSR}    0x40
    PWM Should Be    ${CTR}    0
    Write PWM    ${CSR}    1
    Run For    0.0001
    PWM Should Be    ${CSR}    1
    Counter Should Be Near    0    74    1

Intr Should Be Cleared By Writing One
    Latch Wrap    0
    Latch Wrap    1
    PWM Should Be    ${INTR}    3
    Write PWM    ${INTR}    0
    PWM Should Be    ${INTR}    3
    Write PWM    0x2000 + ${INTR}    1
    PWM Should Be    ${INTR}    3
    Write PWM    ${INTR}    1
    PWM Should Be    ${INTR}    2
    Write PWM    0x3000 + ${INTR}    2
    PWM Should Be    ${INTR}    0
    Latch Wrap    0
    Write PWM    0x1000 + ${INTR}    1
    PWM Should Be    ${INTR}    0

Interrupt Should Follow All Combinations
    # INTS = (INTR & INTE) | INTF, measured on RP2350 with tests/hardware/pwm_questions
    [Arguments]    ${irq}    ${inte}    ${intf}    ${ints}
    FOR    ${latch}    IN    0    1
        IF    ${latch}    Latch Wrap    0
        FOR    ${enable}    IN    0    1
            FOR    ${force}    IN    0    1
                Write PWM    ${inte}    0
                Write PWM    ${intf}    0
                Clear Pending Interrupt    ${irq}
                Write PWM    ${inte}    ${enable}
                Write PWM    ${intf}    ${force}
                ${status}=    Evaluate    (${latch} & ${enable}) | ${force}
                PWM Should Be    ${INTR}    ${latch}
                PWM Should Be    ${ints}    ${status}
                Interrupt Should Be Pending    ${irq}    ${status}
            END
        END
    END

Wrap Should Raise The Interrupt
    [Arguments]    ${slice}    ${irq}    ${inte}
    ${bit}=    Evaluate    hex(1 << ${slice})
    Write Slice    ${slice}    ${TOP}    5999
    Write PWM    ${inte}    ${bit}
    Write Slice    ${slice}    ${CSR}    1
    Run For    0.0004
    Interrupt Should Be Pending    ${irq}    0
    Run For    0.0002
    Interrupt Should Be Pending    ${irq}    1
    Write PWM    ${INTR}    ${bit}
    Clear Pending Interrupt    ${irq}
    Run For    0.0002
    Interrupt Should Be Pending    ${irq}    0

Every Wrap Should Raise The Interrupt
    # A period of 10 us, 10 of them in a quantum. The hook clears INTR as a handler does
    [Arguments]    ${line}    ${inte}    ${csr_value}=1
    Set Quantum    0.0001
    ${address}=    Evaluate    hex(${PWM_BASE} + ${INTR})
    Execute Command    python "wraps = []; bus = monitor.Machine.SystemBus; monitor.Machine['sysbus.pwm'].${line}.AddStateChangedHook(lambda state: (wraps.append(1), bus.WriteDoubleWord(${address}, 1)) if state else None)"
    Write PWM    ${TOP}    119
    Write PWM    ${inte}    1
    Write PWM    ${CSR}    ${csr_value}
    Run For    0.001
    ${count}=    Execute Command    python "print(len(wraps))"
    Should Be True    99 <= ${count.strip()} <= 101    ${count.strip()} interrupts, expected 100

Level Mode Should Count While B Is High
    Select PWM On Pin    1
    Write PWM    ${CC}    0xffff0000
    Write PWM    ${CSR}    0x11
    Run For    0.0005
    PWM Should Be    ${CTR}    0
    # B is an input, CC_B does not drive it
    Pin Should Be    1    False
    Drive Pin    1    true
    Run For    0.0005
    Counter Should Be Near    0    6000
    Drive Pin    1    false
    Run For    0.0005
    Counter Should Be Near    0    6000

Edge Mode Should Count Edges Of B
    [Arguments]    ${csr_value}    ${after_rise}
    Select PWM On Pin    1
    Write PWM    ${CSR}    ${csr_value}
    FOR    ${count}    IN RANGE    5
        Drive Pin    1    true
        Run For    0.00001
        ${expected}=    Evaluate    ${count} + ${after_rise}
        PWM Should Be    ${CTR}    ${expected}
        Drive Pin    1    false
        Run For    0.00001
        ${expected}=    Evaluate    ${count} + 1
        PWM Should Be    ${CTR}    ${expected}
    END

B Input Should Be The Or Of Its Pins
    # GPIO1 and GPIO17 are both PWM0 B
    Select PWM On Pin    1
    Select PWM On Pin    17
    Write PWM    ${CSR}    0x21
    Drive Pin    17    true
    Run For    0.00001
    PWM Should Be    ${CTR}    1
    Drive Pin    1    true
    Run For    0.00001
    Drive Pin    17    false
    Run For    0.00001
    PWM Should Be    ${CTR}    1
    Drive Pin    1    false
    Run For    0.00001
    Drive Pin    1    true
    Run For    0.00001
    PWM Should Be    ${CTR}    2

B Input Follows Inover
    # Q3: INOVER reaches the B input without a change in pwm/. Rise mode (0x21),
    # the pad stays low, INOVER = 1 inverts it: one rising edge.
    Select PWM On Pin    1
    Write PWM    ${CSR}    0x21
    Drive Pin    1    false
    Run For    0.00001
    PWM Should Be    ${CTR}    0
    # FUNCSEL = 4, INOVER = 1 (bit 16), pad low: the input goes high
    Write    ${GPIO_BASE}    0x0c    0x10004
    Run For    0.00001
    PWM Should Be    ${CTR}    1
    # INOVER = 2 forces the input low, then 3 forces it high again
    Write    ${GPIO_BASE}    0x0c    0x20004
    Run For    0.00001
    PWM Should Be    ${CTR}    1
    Write    ${GPIO_BASE}    0x0c    0x30004
    Run For    0.00001
    PWM Should Be    ${CTR}    2

Connect Pins
    [Arguments]    ${from}    ${to}
    Execute Command    machine LoadPlatformDescriptionFromString "gpio: { ${from} -> gpio@${to} }"
    Select PWM On Pin    ${from}
    Select PWM On Pin    ${to}

Slice Should Measure Another Slice
    # The wiring of measure_duty_cycle: channel A of a slice to GPIO5 (PWM2 B). Period of 100 cycles, 25% high
    [Arguments]    ${csr_value}    ${expected}    ${quantum}    ${source}=1
    Set Quantum    ${quantum}
    ${pin}=    Evaluate    2 * ${source}
    Connect Pins    ${pin}    5
    Write Slice    ${source}    ${TOP}    99
    Write Slice    ${source}    ${CC}    25
    Write Slice    2    ${CSR}    ${csr_value}
    Write Slice    ${source}    ${CSR}    1
    Run For    0.001
    Counter Should Be Near    2    ${expected}    30

Edge Mode Should Use The Divider
    # Bit n of ${counted} is set when edge n moves the counter, measured on RP2350 with tests/hardware/pwm_questions
    [Arguments]    ${csr_value}    ${divider}    ${counted}
    Select PWM On Pin    1
    Write PWM    ${CSR}    0
    Write PWM    ${CTR}    0
    Write PWM    ${DIV}    ${divider}
    ${expected}=    Set Variable    0
    Write PWM    ${CSR}    ${csr_value}
    FOR    ${edge}    IN RANGE    16
        Drive Pin    1    true
        Run For    0.00001
        Drive Pin    1    false
        Run For    0.00001
        ${expected}=    Evaluate    ${expected} + (${counted} >> ${edge} & 1)
        PWM Should Be    ${CTR}    ${expected}
    END

Slice Should Measure The Or Of Two Slices
    # Slices 1 and 4 to GPIO5 and GPIO21, both PWM2 B. Slice 4 rises in the cycle in which slice 1 falls:
    # together one pulse of 50 cycles in 100
    [Arguments]    ${csr_value}    ${expected}
    Set Quantum    0.0001
    Connect Pins    2    5
    Connect Pins    8    21
    FOR    ${source}    IN    1    4
        Write Slice    ${source}    ${TOP}    99
        Write Slice    ${source}    ${CC}    25
    END
    Write Slice    4    ${CTR}    75
    Write Slice    2    ${CSR}    ${csr_value}
    Write PWM    ${EN}    0x16
    Run For    0.001
    Counter Should Be Near    2    ${expected}    60

Level Mode Should Raise The Interrupt At Every Wrap
    # 10 wraps in a quantum
    [Arguments]    ${line}    ${inte}
    Select PWM On Pin    1
    Drive Pin    1    true
    Every Wrap Should Raise The Interrupt    ${line}    ${inte}    0x11

Slice Should Measure Another Slice Updated By DMA
    # The DMA writes the same CC at every wrap of the measured slice, nothing may change
    [Arguments]    ${quantum}
    Write    0x20010000    0x00    25
    ${offset}=    Slice Register    1    ${CC}
    ${address}=    Evaluate    hex(${PWM_BASE} + ${offset})
    Start Paced DMA    1    0x20010000    ${address}    1000
    Slice Should Measure Another Slice    0x11    3000    ${quantum}
    Transfers Should Be Near    1000    120

Top Should Follow The DMA
    # TOP is 299 and 99 in turns: a wrap in 200 cycles on average
    [Arguments]    ${quantum}
    Set Quantum    ${quantum}
    FOR    ${index}    IN RANGE    0    100    2
        ${offset}=    Evaluate    hex(4 * ${index})
        Write    0x20010000    ${offset}    299
        ${offset}=    Evaluate    hex(4 * ${index} + 4)
        Write    0x20010000    ${offset}    99
    END
    ${address}=    Evaluate    hex(${PWM_BASE} + ${TOP})
    Start Paced DMA    0    0x20010000    ${address}    100    0x10
    Write PWM    ${TOP}    99
    Write PWM    ${CSR}    1
    Run For    0.001
    Transfers Should Be Near    100    60

Start Paced DMA
    # Channel 0, 32 bits, paced by the wraps of a slice. ${increment} is 0 or 0x10 (INCR_READ)
    [Arguments]    ${slice}    ${from}    ${to}    ${count}    ${increment}=0
    ${control}=    Evaluate    hex(((${DREQ_WRAP} + ${slice}) << ${TREQ_SHIFT}) | ${increment} | 9)
    Write    0x50000000    0x00    ${from}
    Write    0x50000000    0x04    ${to}
    Write    0x50000000    0x08    ${count}
    Write    0x50000000    0x0c    ${control}

Transfers Should Be Near
    [Arguments]    ${count}    ${expected}
    ${remaining}=    Execute Command    sysbus ReadDoubleWord 0x50000008
    ${done}=    Evaluate    ${count} - (${remaining.strip()} & 0x0fffffff)
    Should Be True    abs(${done} - ${expected}) <= 1    ${done} transfers, expected ${expected}

DREQ Should Pace The DMA
    # 10 periods in a quantum
    [Arguments]    ${slice}
    Set Quantum    0.0001
    Execute Command    sysbus.dma Reset
    Start Paced DMA    ${slice}    0x20010000    0x20011000    40
    Write Slice    ${slice}    ${TOP}    119
    Write Slice    ${slice}    ${CSR}    1
    Run For    0.0003
    Transfers Should Be Near    40    30
    Write Slice    ${slice}    ${CSR}    0
    Run For    0.0001
    Transfers Should Be Near    40    30

Every Slice Should Drive Its Pins
    # GPIO0-29: slice (pin / 2) % 8, channel A on even pins and B on odd ones. The compare levels of all channels
    # are different, a stopped counter at the level of a channel separates it from the next one
    ${mask}=    Evaluate    hex((1 << ${SLICES}) - 1)
    FOR    ${pin}    IN RANGE    30
        Select PWM On Pin    ${pin}
    END
    FOR    ${slice}    IN RANGE    8
        ${levels}=    Evaluate    hex((1000 * (2 * ${slice} + 2)) << 16 | (1000 * (2 * ${slice} + 1)))
        Write Slice    ${slice}    ${CC}    ${levels}
    END
    Write PWM    ${EN}    ${mask}
    # Cycles 600, 1600, ... 15600
    Run For    0.00005
    FOR    ${passed}    IN RANGE    16
        FOR    ${pin}    IN RANGE    30
            ${expected}=    Evaluate    str(${pin} % 16 >= ${passed})
            Pin Should Be    ${pin}    ${expected}
        END
        Execute Command    emulation RunFor "0.000083333"
    END

Every Slice Should Wrap
    # Also the width of EN and INTR
    ${mask}=    Evaluate    hex((1 << ${SLICES}) - 1)
    Write PWM    ${EN}    0xffffffff
    PWM Should Be    ${EN}    ${mask}
    PWM Should Be    ${INTR}    0
    # 65536 cycles are 5.5 ms
    Run For    0.006
    PWM Should Be    ${INTR}    ${mask}
    FOR    ${slice}    IN RANGE    ${SLICES}
        ${bit}=    Evaluate    hex(1 << ${slice})
        ${mask}=    Evaluate    hex(${mask} & ~${bit})
        Write PWM    ${INTR}    ${bit}
        PWM Should Be    ${INTR}    ${mask}
    END

Record Waveform
    # All edges of an output, of an input slice that divides them and of a phase-correct slice, with their cycles
    # counted from the first one
    [Arguments]    ${quantum}    ${list}
    Execute Command    Clear
    Execute Command    include @${CURDIR}/${SETUP}
    Write    ${XOSC_BASE}    0x00    0xfabaa0
    Write    ${CLOCKS_BASE}    0x30    2
    Write    ${CLOCKS_BASE}    0x3c    0
    Set Quantum    ${quantum}
    Connect Pins    8    5
    Select PWM On Pin    4
    Select PWM On Pin    12
    Write Slice    4    ${TOP}    36
    Write Slice    4    ${CC}    11
    Write Slice    4    ${DIV}    0x1b
    Write Slice    2    ${TOP}    4
    Write Slice    2    ${CC}    2
    Write Slice    2    ${DIV}    0x18
    Write Slice    2    ${CSR}    0x20
    Write Slice    6    ${TOP}    50
    Write Slice    6    ${CC}    20
    Write Slice    6    ${CSR}    0x02
    Execute Command    python "${list} = []; monitor.Machine['sysbus.pwm'].Driven += lambda pin, level, cycle: ${list}.append((int(cycle), int(pin), bool(level)))"
    Write PWM    ${EN}    0x54
    Run For    0.002
    Write PWM    ${EN}    0

Waveforms Should Not Depend On The Quantum
    Record Waveform    0.000001    short
    Record Waveform    0.0001    long
    # Slices are reported one after another, only the order in time matters
    ${result}=    Execute Command    python "a, b = [[(c - w[0][0], p, l) for c, p, l in sorted(w)] for w in (short, long)]; print(len(a), len(set(p for _, p, _ in a)), a == b, [x for x in zip(a, b) if x[0] != x[1]][:3])"
    Log    ${result}
    Should Contain    ${result}    3, True, []
