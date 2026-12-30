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
