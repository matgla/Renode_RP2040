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
    # Like gpio_set_function: IE = 1, ISO = 0, keeping the pulls, before the function
    ${pad_address}=    Evaluate    hex(int("${PADS_BASE}", 0) + 4 + 4 * ${pin})
    ${pad_value}=    Execute Command    sysbus ReadDoubleWord ${pad_address}
    ${pad_value}=    Set Variable    ${pad_value.strip()}
    ${pad_value}=    Evaluate    hex((int("${pad_value}", 0) | 0x40) & ~0x100)
    Execute Command    sysbus WriteDoubleWord ${pad_address} ${pad_value}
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

Make Rosc Valid
    # The reset values of CTRL, FREQA, FREQB and PHASE are not valid
    [Arguments]    ${status}
    ${dormant}=    Evaluate    hex(${status} - 0x0c)
    ${div}=    Evaluate    hex(${status} - 0x08)
    ${phase}=    Evaluate    hex(${status} - 0x04)
    ${div_value}=    Evaluate    0xaa08 if ${status} == 0x1c else 0xab0
    Write Register    ${ROSC_BASE}    0x00    0xfabfa4
    Write Register    ${ROSC_BASE}    0x04    0x96960000
    Write Register    ${ROSC_BASE}    0x08    0x96960000
    Write Register    ${ROSC_BASE}    ${dormant}    0x77616b65
    Write Register    ${ROSC_BASE}    ${div}    ${div_value}
    Write Register    ${ROSC_BASE}    ${phase}    0xaa8

Aliases Should Clear Badwrite Only When They Name It
    # Measured on RP2350: the SET alias never clears it
    [Arguments]    ${base}    ${status}    ${valid}
    FOR    ${alias}    ${cleared}    IN    0x0000    0    0x1000    0    0x2000    0x01000000    0x3000    0
        ${address}=    Evaluate    hex(${alias} + ${status})
        Write Register    ${base}    0x00    ${valid}
        Write Register    ${base}    ${status}    0x01000000
        Badwrite Should Be    ${base}    ${status}    0
        Write Register    ${base}    0x00    0x123aa0
        Badwrite Should Be    ${base}    ${status}    0x01000000
        Write Register    ${base}    ${address}    0
        Badwrite Should Be    ${base}    ${status}    0x01000000
        Write Register    ${base}    ${address}    0x00000001
        Badwrite Should Be    ${base}    ${status}    0x01000000
        Write Register    ${base}    ${address}    0x01000000
        Badwrite Should Be    ${base}    ${status}    ${cleared}
    END

Rosc Should Report Badwrite
    # Every invalid value sets it, also the reset value of FREQ_RANGE, which
    # rosc_disable() of the SDK writes back
    [Arguments]    ${status}
    ${dormant}=    Evaluate    hex(${status} - 0x0c)
    ${div}=    Evaluate    hex(${status} - 0x08)
    ${phase}=    Evaluate    hex(${status} - 0x04)
    FOR    ${offset}    ${value}    IN    0x00    0xfabaa0    0x00    0xfab123    0x00    0x123fa4    0x04    0x12340000    0x08    0x12340000
    ...    ${dormant}    0x1234    ${div}    0    ${phase}    0x128
        Make Rosc Valid    ${status}
        Write Register    ${ROSC_BASE}    ${status}    0x01000000
        Badwrite Should Be    ${ROSC_BASE}    ${status}    0
        Write Register    ${ROSC_BASE}    ${offset}    ${value}
        Badwrite Should Be    ${ROSC_BASE}    ${status}    0x01000000
        # a valid value does not clear it
        Make Rosc Valid    ${status}
        Badwrite Should Be    ${ROSC_BASE}    ${status}    0x01000000
    END

Badwrite Should Need A Valid Value First
    [Arguments]    ${status}
    # ROSC holds invalid values after a reset
    Badwrite Should Be    ${ROSC_BASE}    ${status}    0x01000000
    Write Register    ${ROSC_BASE}    ${status}    0x01000000
    Write Register    ${ROSC_BASE}    0x04    0x12340000
    Badwrite Should Be    ${ROSC_BASE}    ${status}    0
    Make Rosc Valid    ${status}
    Badwrite Should Be    ${ROSC_BASE}    ${status}    0
    Write Register    ${ROSC_BASE}    0x04    0x12340000
    Badwrite Should Be    ${ROSC_BASE}    ${status}    0x01000000
    Write Register    ${ROSC_BASE}    ${status}    0x01000000
    # FREQA is still invalid
    Write Register    ${ROSC_BASE}    0x08    0x12340000
    Badwrite Should Be    ${ROSC_BASE}    ${status}    0
    # XOSC holds valid values after a reset
    Badwrite Should Be    ${XOSC_BASE}    0x04    0
    Write Register    ${XOSC_BASE}    0x08    0
    Badwrite Should Be    ${XOSC_BASE}    0x04    0x01000000
    Write Register    ${XOSC_BASE}    0x04    0x01000000
    Write Register    ${XOSC_BASE}    0x00    0x123aa0
    Badwrite Should Be    ${XOSC_BASE}    0x04    0
    Write Register    ${XOSC_BASE}    0x08    0x77616b65
    Write Register    ${XOSC_BASE}    0x00    0xfabaa0
    Badwrite Should Be    ${XOSC_BASE}    0x04    0
    Write Register    ${XOSC_BASE}    0x00    0xfab123
    Badwrite Should Be    ${XOSC_BASE}    0x04    0x01000000

Invalid Values Should Read Back
    [Arguments]    ${status}
    ${dormant}=    Evaluate    hex(${status} - 0x0c)
    ${div}=    Evaluate    hex(${status} - 0x08)
    FOR    ${base}    ${offset}    ${value}    IN
    ...    ${ROSC_BASE}    0x00    0x123fa4
    ...    ${ROSC_BASE}    0x00    0xfab123
    ...    ${ROSC_BASE}    ${dormant}    0
    ...    ${ROSC_BASE}    ${div}    0
    ...    ${XOSC_BASE}    0x00    0xfab123
    ...    ${XOSC_BASE}    0x00    0x123aa0
    ...    ${XOSC_BASE}    0x08    0
        Write Register    ${base}    ${offset}    ${value}
        Register Should Be    ${base}    ${offset}    ${value}
    END
    # XOSC was running, FREQ_RANGE of STATUS shows the used one
    Register Should Be    ${XOSC_BASE}    0x04    0x81001000

Resus Should Follow Enable And Frce
    # The sequence measured on RP2350
    FOR    ${value}    ${resussed}    IN
    ...    0x000ff    0
    ...    0x010ff    0
    ...    0x011ff    1
    ...    0x010ff    0
    ...    0x000ff    0
    ...    0x100ff    0
    ...    0x011ff    1
    ...    0x111ff    1
    ...    0x011ff    1
    ...    0x001ff    1
    ...    0x101ff    0
        Write Register    ${CLOCKS_BASE}    ${RESUS_CTRL}    ${value}
        Register Should Be    ${CLOCKS_BASE}    ${RESUS_STATUS}    ${resussed}
    END

Gpin Stops With Gpio Reset
    [Arguments]    ${select}
    Set Gpin Frequency    0    10000000
    Write Register    ${CLOCKS_BASE}    ${REF_CTRL}    0x21
    Select Pin Function    20    ${select}
    Clock Frequency Should Be    ReferenceClockFrequency    10000000
    Execute Command    sysbus.gpio Reset
    Clock Frequency Should Be    ReferenceClockFrequency    0

# Tables of offset and value pairs, the values come from clocks.h of the SDK
Registers Should Be
    [Arguments]    @{table}
    FOR    ${offset}    ${value}    IN    @{table}
        Register Should Be    ${CLOCKS_BASE}    ${offset}    ${value}
    END

Registers Should Keep Only
    [Arguments]    @{table}
    FOR    ${offset}    ${mask}    IN    @{table}
        Write Register    ${CLOCKS_BASE}    ${offset}    0xffffffff
        Register Should Be    ${CLOCKS_BASE}    ${offset}    ${mask}
    END

# Every source gets another frequency, so a swapped entry of a table is seen:
# PLL SYS 125 MHz, PLL USB 48 MHz, XOSC 12 MHz, GPIN0 10 MHz, GPIN1 7 MHz
Start All Sources
    [Arguments]    ${gpin_function}
    Set Pll 125MHz    ${PLL_BASE}
    Set Pll 48MHz    ${PLLUSB_BASE}
    Set Gpin Frequency    0    10000000
    Set Gpin Frequency    1    7000000
    Select Pin Function    20    ${gpin_function}
    Select Pin Function    22    ${gpin_function}

# Sources in the order of AUXSRC, the values above the last one give 0
Aux Sources Should Give
    [Arguments]    ${property}    ${ctrl}    ${ctrl_value}    ${width}    @{expected}
    ${count}=    Get Length    ${expected}
    FOR    ${aux}    IN RANGE    2 ** ${width}
        ${value}=    Evaluate    hex(${ctrl_value} | (${aux} << 5))
        ${frequency}=    Evaluate    $expected[${aux}] if ${aux} < ${count} else 0
        Write Register    ${CLOCKS_BASE}    ${ctrl}    ${value}
        Clock Frequency Should Be    ${property}    ${frequency}
    END

Dividers Should Give
    [Arguments]    ${property}    ${ctrl}    ${ctrl_value}    ${div}    @{table}
    Write Register    ${CLOCKS_BASE}    ${ctrl}    ${ctrl_value}
    FOR    ${value}    ${frequency}    IN    @{table}
        Write Register    ${CLOCKS_BASE}    ${div}    ${value}
        Clock Frequency Should Be    ${property}    ${frequency}
    END
    Write Register    ${CLOCKS_BASE}    ${div}    ${DIV_ONE}

Fc0 Sources Should Give
    [Arguments]    @{expected}
    ${source}=    Set Variable    0
    FOR    ${frequency}    IN    @{expected}
        ${result}=    Evaluate    (${frequency} << 5) // 1000
        Write Register    ${CLOCKS_BASE}    ${FC0_SRC}    ${source}
        Register Should Be    ${CLOCKS_BASE}    ${FC0_RESULT}    ${result}
        ${source}=    Evaluate    ${source} + 1
    END

Fc0 Status Should Compare Limits
    # XOSC is 12000 kHz
    Enable XOSC
    Write Register    ${CLOCKS_BASE}    ${FC0_SRC}    5
    FOR    ${min}    ${max}    ${status}    IN
    ...    12000    12000    0x00000011
    ...    12001    13000    0x00110010
    ...    11000    11999    0x01010010
        Write Register    ${CLOCKS_BASE}    ${FC0_MIN}    ${min}
        Write Register    ${CLOCKS_BASE}    ${FC0_MAX}    ${max}
        Register Should Be    ${CLOCKS_BASE}    ${FC0_STATUS}    ${status}
    END

Interrupt Should Follow All Combinations
    FOR    ${latch}    IN    0    1
        # FRCE sets INTR, CLEAR clears it
        ${resus}=    Set Variable If    ${latch}    0x1100    0x10000
        Write Register    ${CLOCKS_BASE}    ${RESUS_CTRL}    ${resus}
        FOR    ${enable}    IN    0    1
            FOR    ${force}    IN    0    1
                Write Register    ${CLOCKS_BASE}    ${INTE}    ${enable}
                Write Register    ${CLOCKS_BASE}    ${INTF}    ${force}
                ${status}=    Evaluate    (${latch} & ${enable}) | ${force}
                ${irq}=    Evaluate    str(bool(${status}))
                Register Should Be    ${CLOCKS_BASE}    ${INTR}    ${latch}
                Register Should Be    ${CLOCKS_BASE}    ${INTS}    ${status}
                Clocks IRQ Should Be    ${irq}
            END
        END
    END

SysTick Counts In One Millisecond
    [Arguments]    ${core}    ${expected}
    Execute Command    sysbus WriteDoubleWord 0xe000e014 0xffffff sysbus.cpu${core}
    Execute Command    sysbus WriteDoubleWord 0xe000e018 0 sysbus.cpu${core}
    # ENABLE and CLKSOURCE = processor clock
    Execute Command    sysbus WriteDoubleWord 0xe000e010 5 sysbus.cpu${core}
    Execute Command    emulation RunFor "0.0001"
    ${before}=    Execute Command    sysbus ReadDoubleWord 0xe000e018 sysbus.cpu${core}
    Execute Command    emulation RunFor "0.001"
    ${after}=    Execute Command    sysbus ReadDoubleWord 0xe000e018 sysbus.cpu${core}
    ${count}=    Evaluate    int("${before.strip()}", 0) - int("${after.strip()}", 0)
    Should Be True    ${expected} * 0.98 < ${count} < ${expected} * 1.02

SysTick Should Follow Sys
    Enable XOSC
    Write Register    ${CLOCKS_BASE}    ${SYS_CTRL}    0x61
    FOR    ${core}    IN    0    1
        SysTick Counts In One Millisecond    ${core}    12000
    END
    # the running SysTick follows a change of clk_sys
    ${half}=    Evaluate    hex(${DIV_ONE} * 2)
    Write Register    ${CLOCKS_BASE}    ${SYS_DIV}    ${half}
    FOR    ${core}    IN    0    1
        SysTick Counts In One Millisecond    ${core}    6000
    END

Registers Are Written
    [Arguments]    @{table}
    FOR    ${offset}    ${value}    IN    @{table}
        Write Register    ${CLOCKS_BASE}    ${offset}    ${value}
    END

Clocks Should Run At
    [Arguments]    ${frequency}    @{properties}
    FOR    ${property}    IN    @{properties}
        Clock Frequency Should Be    ${property}    ${frequency}
    END
