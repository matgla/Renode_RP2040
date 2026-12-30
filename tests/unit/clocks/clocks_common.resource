*** Keywords ***

# Shared helpers for the clocks suites. The chip-specific .robot file defines
# ${CLOCKS_BASE}, ${XOSC_BASE}, ${PLL_BASE}, ${PLLUSB_BASE}, ${CLOCKS_IRQ}
# and the register offsets; RP2040 also defines ${ROSC_BASE} and ${ADC_BASE}.

Read Register
    [Arguments]    ${base}    ${offset}
    ${address}=    Evaluate    hex(int("${base}", 0) + int("${offset}", 0))
    ${value}=      Execute Command    sysbus ReadDoubleWord ${address}
    RETURN    ${value.strip()}

Write Register
    [Arguments]    ${base}    ${offset}    ${value}
    ${address}=    Evaluate    hex(int("${base}", 0) + int("${offset}", 0))
    Execute Command    sysbus WriteDoubleWord ${address} ${value}

Register Should Be
    [Arguments]    ${base}    ${offset}    ${expected}
    ${value}=    Read Register    ${base}    ${offset}
    Should Be Equal As Integers    ${value}    ${expected}

Register Bits Should Be
    [Arguments]    ${base}    ${offset}    ${mask}    ${expected}
    ${value}=    Read Register    ${base}    ${offset}
    ${bits}=    Evaluate    int("${value}", 0) & int("${mask}", 0)
    Should Be Equal As Integers    ${bits}    ${expected}

Clock Frequency Should Be
    [Arguments]    ${property}    ${expected}
    ${value}=    Execute Command    sysbus.clocks ${property}
    Should Be Equal As Integers    ${value.strip()}    ${expected}

Clock Frequency Is
    [Arguments]    ${property}
    ${value}=    Execute Command    sysbus.clocks ${property}
    RETURN    ${value.strip()}

Gpout Frequency Should Be
    [Arguments]    ${id}    ${expected}
    ${value}=    Execute Command    sysbus.clocks GpoutClockFrequency ${id}
    Should Be Equal As Integers    ${value.strip()}    ${expected}

Set Gpin Frequency
    [Arguments]    ${id}    ${frequency}
    Execute Command    sysbus.clocks Gpin${id}Frequency ${frequency}

Nvic Frequency Should Be
    [Arguments]    ${core}    ${expected}
    ${value}=    Execute Command    sysbus.nvic${core} Frequency
    Should Be Equal As Integers    ${value.strip()}    ${expected}

Clocks IRQ Should Be
    [Arguments]    ${expected}
    ${state}=    Execute Command    sysbus.clocks IRQ IsSet
    Should Contain    ${state}    ${expected}

Nvic Pending Bit Should Be
    [Arguments]    ${core}    ${irq}    ${expected}
    # IPR registers are 32 bits each: IRQ 42 is bit 10 of IPR1, not bit 42 of IPR0
    ${address}=    Evaluate    hex(0xe000e200 + 4 * (int(${irq}) // 32))
    ${value}=    Execute Command    sysbus ReadDoubleWord ${address} sysbus.cpu${core}
    ${bit}=     Evaluate    (int("${value.strip()}", 0) >> (int(${irq}) % 32)) & 1
    Should Be Equal As Integers    ${bit}    ${expected}

Reset Clocks
    Execute Command    sysbus.clocks Reset

Enable XOSC
    Write Register    ${XOSC_BASE}    0x00    0xfabaa0

Disable XOSC
    Write Register    ${XOSC_BASE}    0x00    0xd1eaa0

Enable ROSC
    Write Register    ${ROSC_BASE}    0x00    0xfabaa0

Disable ROSC
    Write Register    ${ROSC_BASE}    0x00    0xd1eaa0

Set Pll
    # The PLL takes its input from the XOSC, so enable it first, as firmware does.
    # CS = REFDIV, FBDIV_INT, PRIM = POSTDIV1:POSTDIV2, then PWR with PD and
    # VCOPD/POSTDIVPD cleared (DSMPD stays set). PWR writes notify the clocks.
    [Arguments]    ${base}    ${refdiv}    ${fbdiv}    ${postdiv1}    ${postdiv2}
    Enable XOSC
    Write Register    ${base}    0x00    ${refdiv}
    Write Register    ${base}    0x08    ${fbdiv}
    ${prim}=    Evaluate    hex((${postdiv1} << 16) | (${postdiv2} << 12))
    Write Register    ${base}    0x0c    ${prim}
    Write Register    ${base}    0x04    0x04

Set Pll 48MHz
    [Arguments]    ${base}
    Set Pll    ${base}    1    100    5    5

Set Pll 125MHz
    [Arguments]    ${base}
    Set Pll    ${base}    1    125    6    2

Select Pin Function
    [Arguments]    ${pin}    ${funcsel}
    ${address}=    Evaluate    hex(int("${GPIO_BASE}", 0) + 4 + 8 * ${pin})
    Execute Command    sysbus WriteDoubleWord ${address} ${funcsel}

Gpio In Bits Should Be
    [Arguments]    ${mask}    ${expected}
    ${value}=    Execute Command    sysbus ReadDoubleWord 0xd0000004 sysbus.cpu0
    ${bits}=    Evaluate    int("${value.strip()}", 0) & ${mask}
    Should Be Equal As Integers    ${bits}    ${expected}

# Counts pin state changes reported by the GPIO model while emulation runs.
Start Pin Change Count
    [Arguments]    ${pin}
    Execute Command    python "levels = []; monitor.Machine['sysbus.gpio'].GetGpio(${pin}).AddStateChangedHook(lambda state: levels.append(state))"

Pin Change Count Is
    [Arguments]    ${expected}
    ${count}=    Execute Command    python "print(len(levels))"
    Should Be Equal As Integers    ${count.strip()}    ${expected}

Clear Pin Change Count
    Execute Command    python "del levels[:]"

Timer Alarm Should Fire Once
    # The tick changes after the alarm fired: it must stay disarmed
    [Arguments]    ${timer}    ${base}    ${intr}    ${tick_base}    ${tick_offset}    ${tick}
    ${inte}=    Evaluate    hex(${intr} + 4)
    Write Register    ${base}    ${inte}    1
    Write Register    ${base}    0x10    1000
    Execute Command    emulation RunFor "0.002"
    ${irq}=    Execute Command    sysbus.${timer} IRQ0 IsSet
    Should Contain    ${irq}    True
    Write Register    ${base}    ${intr}    1
    Write Register    ${tick_base}    ${tick_offset}    ${tick}
    Execute Command    emulation RunFor "0.005"
    ${irq}=    Execute Command    sysbus.${timer} IRQ0 IsSet
    Should Contain    ${irq}    False

Timer Reset Should Restart Count
    # Only the timer is reset, its tick generator still runs
    [Arguments]    ${timer}    ${base}
    Execute Command    emulation RunFor "0.002"
    Execute Command    sysbus.${timer} Reset
    Register Should Be    ${base}    0x28    0
    Execute Command    emulation RunFor "0.001"
    ${value}=    Read Register    ${base}    0x28
    Should Be True    800 < int("${value}", 0) < 1200

Badwrite Should Be
    [Arguments]    ${base}    ${status}    ${expected}
    Register Bits Should Be    ${base}    ${status}    0x01000000    ${expected}

Aliases Should Clear Badwrite Only When They Name It
    [Arguments]    ${base}    ${status}
    FOR    ${alias}    IN    0x1000    0x2000    0x3000
        ${address}=    Evaluate    hex(${alias} + ${status})
        Write Register    ${base}    0x00    0x123aa0
        Badwrite Should Be    ${base}    ${status}    0x01000000
        Write Register    ${base}    ${address}    0
        Badwrite Should Be    ${base}    ${status}    0x01000000
        Write Register    ${base}    ${address}    0x01000000
        Badwrite Should Be    ${base}    ${status}    0
    END

Rosc Should Report Badwrite
    [Arguments]    ${status}    ${phase}
    # rosc_disable() of the SDK writes the reset value of FREQ_RANGE back
    Write Register    ${ROSC_BASE}    0x00    0xfabaa0
    Badwrite Should Be    ${ROSC_BASE}    ${status}    0
    FOR    ${offset}    ${value}    IN    0x00    0xfab123    0x04    0x12340000    0x08    0x12340000    ${phase}    0x128
        Write Register    ${ROSC_BASE}    ${offset}    ${value}
        Badwrite Should Be    ${ROSC_BASE}    ${status}    0x01000000
        Write Register    ${ROSC_BASE}    ${status}    0x01000000
    END
    Write Register    ${ROSC_BASE}    0x04    0x96960000
    Write Register    ${ROSC_BASE}    0x08    0x96960000
    Write Register    ${ROSC_BASE}    ${phase}    0xaa8
    Badwrite Should Be    ${ROSC_BASE}    ${status}    0

Gpin Stops With Gpio Reset
    [Arguments]    ${select}
    Set Gpin Frequency    0    10000000
    Write Register    ${CLOCKS_BASE}    ${REF_CTRL}    0x21
    Select Pin Function    20    ${select}
    Clock Frequency Should Be    ReferenceClockFrequency    10000000
    Execute Command    sysbus.gpio Reset
    Clock Frequency Should Be    ReferenceClockFrequency    0
