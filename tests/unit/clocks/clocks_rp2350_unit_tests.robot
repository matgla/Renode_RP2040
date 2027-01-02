*** Settings ***
Resource        clocks_common.resource
Resource        ../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Timeout    120 seconds

*** Variables ***
${CLOCKS_BASE}       0x40010000
${XOSC_BASE}         0x40048000
${PLL_BASE}          0x40050000
${PLLUSB_BASE}       0x40058000
${WATCHDOG_BASE}     0x400d8000
${ROSC_BASE}         0x400e8000
${TIMER0_BASE}       0x400b0000
${TICKS_BASE}        0x40108000
${GPIO_BASE}         0x40028000
${PADS_BASE}        0x40038000
${CLOCKS_IRQ}        30
${XOSC_HZ}           12000000
${ROSC_HZ}           11000000

# clocks offsets (datasheet 8.1); clocks are 0xc apart: gpout0..3, ref, sys,
# peri, hstx, usb, adc
${GPOUT0_CTRL}       0x00
${GPOUT0_DIV}        0x04
${GPOUT0_SELECTED}   0x08
${REF_CTRL}          0x30
${REF_DIV}           0x34
${REF_SELECTED}      0x38
${SYS_CTRL}          0x3c
${SYS_DIV}           0x40
${SYS_SELECTED}      0x44
${PERI_CTRL}         0x48
${PERI_DIV}          0x4c
${PERI_SELECTED}     0x50
${HSTX_CTRL}         0x54
${HSTX_DIV}          0x58
${HSTX_SELECTED}     0x5c
${USB_CTRL}          0x60
${USB_DIV}           0x64
${USB_SELECTED}      0x68
${ADC_CTRL}          0x6c
${ADC_DIV}           0x70
${ADC_SELECTED}      0x74
${DFTCLK_XOSC}      0x78
${DFTCLK_ROSC}      0x7c
${DFTCLK_LPOSC}     0x80
${RESUS_CTRL}        0x84
${RESUS_STATUS}      0x88
${FC0_REF}           0x8c
${FC0_MIN}           0x90
${FC0_MAX}           0x94
${FC0_DELAY}         0x98
${FC0_INTERVAL}      0x9c
${FC0_SRC}           0xa0
${FC0_STATUS}        0xa4
${FC0_RESULT}        0xa8
${WAKE_EN0}          0xac
${WAKE_EN1}          0xb0
${SLEEP_EN0}         0xb4
${SLEEP_EN1}         0xb8
${ENABLED0}          0xbc
${ENABLED1}          0xc0
${INTR}              0xc4
${INTE}              0xc8
${INTF}              0xcc
${INTS}              0xd0

${DIV_ONE}           0x10000

*** Keywords ***
All Registers Should Have Reset Values
    # RESET of clocks.h, except: ENABLED0/1 follow WAKE_EN0/1, CLK_SYS_SELECTED follows SRC.
    Registers Should Be
    ...    0x00    0x00000000      0x04    0x00010000      0x08    0x00000001
    ...    0x0c    0x00000000      0x10    0x00010000      0x14    0x00000001
    ...    0x18    0x00000000      0x1c    0x00010000      0x20    0x00000001
    ...    0x24    0x00000000      0x28    0x00010000      0x2c    0x00000001
    ...    0x30    0x00000000      0x34    0x00010000      0x38    0x00000001
    ...    0x3c    0x00000041      0x40    0x00010000      0x44    0x00000002
    ...    0x48    0x00000000      0x4c    0x00010000      0x50    0x00000001
    ...    0x54    0x00000000      0x58    0x00010000      0x5c    0x00000001
    ...    0x60    0x00000000      0x64    0x00010000      0x68    0x00000001
    ...    0x6c    0x00000000      0x70    0x00010000      0x74    0x00000001
    ...    0x78    0x00000000      0x7c    0x00000000      0x80    0x00000000
    ...    0x84    0x000000ff      0x88    0x00000000      0x8c    0x00000000
    ...    0x90    0x00000000      0x94    0x01ffffff      0x98    0x00000001
    ...    0x9c    0x00000008      0xa0    0x00000000      0xa4    0x00000000
    ...    0xa8    0x00000000      0xac    0xffffffff      0xb0    0x7fffffff
    ...    0xb4    0xffffffff      0xb8    0x7fffffff      0xbc    0xffffffff
    ...    0xc0    0x7fffffff      0xc4    0x00000000      0xc8    0x00000000
    ...    0xcc    0x00000000      0xd0    0x00000000

Prepare Clocks
    Execute Command    include @${CURDIR}/clocks_rp2350_unit_tests.resc

Configure Clocks For Sources
    Registers Are Written    0x34    0x20000    0x30    2    0x40    0x50000    0x3c    1    0x4c    0x30000    0x48    0x840    0x58    0x20000    0x54    0x820    0x64    0x30000    0x60    0x860    0x70    0x20000    0x6c    0x880

Set Dividers To One
    Registers Are Written    0x34    0x10000    0x4c    0x10000    0x58    0x10000    0x64    0x10000    0x70    0x10000

*** Test Cases ***
# --- Behaviour that is already right ---

Reset Values That Are Correct
    Prepare Clocks
    Register Should Be    ${CLOCKS_BASE}    ${GPOUT0_CTRL}    0
    Register Should Be    ${CLOCKS_BASE}    ${GPOUT0_DIV}    0x10000
    Register Should Be    ${CLOCKS_BASE}    ${GPOUT0_SELECTED}    1
    Register Should Be    ${CLOCKS_BASE}    ${PERI_CTRL}    0
    Register Should Be    ${CLOCKS_BASE}    ${FC0_MIN}    0
    Register Should Be    ${CLOCKS_BASE}    ${FC0_MAX}    0x1ffffff
    Register Should Be    ${CLOCKS_BASE}    ${FC0_DELAY}    1
    Register Should Be    ${CLOCKS_BASE}    ${FC0_INTERVAL}    8
    Register Should Be    ${CLOCKS_BASE}    ${FC0_SRC}    0
    Register Should Be    ${CLOCKS_BASE}    ${FC0_STATUS}    0
    Register Should Be    ${CLOCKS_BASE}    ${RESUS_CTRL}    0xff
    Register Should Be    ${CLOCKS_BASE}    ${RESUS_STATUS}    0
    Register Should Be    ${CLOCKS_BASE}    ${INTE}    0
    Register Should Be    ${CLOCKS_BASE}    ${INTF}    0
    Register Should Be    ${CLOCKS_BASE}    ${INTS}    0

Selected Follows Src Of Ref And Sys
    Prepare Clocks
    Write Register    ${CLOCKS_BASE}    ${REF_CTRL}    2
    Register Should Be    ${CLOCKS_BASE}    ${REF_SELECTED}    0x4
    Write Register    ${CLOCKS_BASE}    ${REF_CTRL}    1
    Register Should Be    ${CLOCKS_BASE}    ${REF_SELECTED}    0x2
    Write Register    ${CLOCKS_BASE}    ${REF_CTRL}    0
    Register Should Be    ${CLOCKS_BASE}    ${REF_SELECTED}    0x1
    Write Register    ${CLOCKS_BASE}    ${SYS_CTRL}    0x41
    Register Should Be    ${CLOCKS_BASE}    ${SYS_SELECTED}    0x2
    Write Register    ${CLOCKS_BASE}    ${SYS_CTRL}    0x40
    Register Should Be    ${CLOCKS_BASE}    ${SYS_SELECTED}    0x1
    Write Register    ${CLOCKS_BASE}    ${PERI_CTRL}    0x800
    Register Should Be    ${CLOCKS_BASE}    ${PERI_SELECTED}    1
    Register Should Be    ${CLOCKS_BASE}    ${HSTX_SELECTED}    1
    Register Should Be    ${CLOCKS_BASE}    ${USB_SELECTED}    1
    Register Should Be    ${CLOCKS_BASE}    ${ADC_SELECTED}    1

Ref From XOSC And Divider
    Prepare Clocks
    Enable XOSC
    Write Register    ${CLOCKS_BASE}    ${REF_CTRL}    2
    Clock Frequency Should Be    ReferenceClockFrequency    ${XOSC_HZ}
    Write Register    ${CLOCKS_BASE}    ${REF_DIV}    0x20000
    Clock Frequency Should Be    ReferenceClockFrequency    6000000

Sys From XOSC And Fractional Divider
    Prepare Clocks
    Enable XOSC
    Write Register    ${CLOCKS_BASE}    ${SYS_CTRL}    0x61
    Clock Frequency Should Be    SystemClockFrequency    ${XOSC_HZ}
    Write Register    ${CLOCKS_BASE}    ${SYS_DIV}    0x18000
    Clock Frequency Should Be    SystemClockFrequency    8000000

Peri From Sys And From XOSC
    Prepare Clocks
    Enable XOSC
    Write Register    ${CLOCKS_BASE}    ${SYS_CTRL}    0x61
    Write Register    ${CLOCKS_BASE}    ${PERI_CTRL}    0x800
    Clock Frequency Should Be    PeripheralClockFrequency    ${XOSC_HZ}
    Write Register    ${CLOCKS_BASE}    ${PERI_CTRL}    0x880
    Clock Frequency Should Be    PeripheralClockFrequency    ${XOSC_HZ}

Hstx From Sys
    Prepare Clocks
    Enable XOSC
    Write Register    ${CLOCKS_BASE}    ${SYS_CTRL}    0x61
    Write Register    ${CLOCKS_BASE}    ${HSTX_CTRL}    0x800
    Clock Frequency Should Be    HstxClockFrequency    ${XOSC_HZ}

Usb And Adc From XOSC
    Prepare Clocks
    Enable XOSC
    Write Register    ${CLOCKS_BASE}    ${USB_CTRL}    0x860
    Clock Frequency Should Be    UsbClockFrequency    ${XOSC_HZ}
    Write Register    ${CLOCKS_BASE}    ${ADC_CTRL}    0x860
    Clock Frequency Should Be    AdcClockFrequency    ${XOSC_HZ}

Pll Usb Reaches Ref Through Aux
    Prepare Clocks
    Set Pll 48MHz    ${PLLUSB_BASE}
    Write Register    ${CLOCKS_BASE}    ${REF_CTRL}    1
    Clock Frequency Should Be    ReferenceClockFrequency    48000000

Pll Sys Reaches Sys
    Prepare Clocks
    Set Pll 125MHz    ${PLL_BASE}
    Write Register    ${CLOCKS_BASE}    ${SYS_CTRL}    0x01
    Clock Frequency Should Be    SystemClockFrequency    125000000

Fc0 Result For Sources
    Prepare Clocks
    Enable XOSC
    Write Register    ${CLOCKS_BASE}    ${FC0_SRC}    5
    Register Should Be    ${CLOCKS_BASE}    ${FC0_RESULT}    384000
    Set Pll 125MHz    ${PLL_BASE}
    Write Register    ${CLOCKS_BASE}    ${FC0_SRC}    1
    Register Should Be    ${CLOCKS_BASE}    ${FC0_RESULT}    4000000

Fc0 Status Pass With Default Range
    Prepare Clocks
    Enable XOSC
    Write Register    ${CLOCKS_BASE}    ${FC0_SRC}    5
    Register Should Be    ${CLOCKS_BASE}    ${FC0_STATUS}    0x11

Intf With Inte Sets Ints And Irq
    Prepare Clocks
    Write Register    ${CLOCKS_BASE}    ${INTE}    1
    Write Register    ${CLOCKS_BASE}    ${INTF}    1
    Register Should Be    ${CLOCKS_BASE}    ${INTS}    1
    Clocks IRQ Should Be    True

Ints Zero When Inte And Intf Clear
    Prepare Clocks
    Register Should Be    ${CLOCKS_BASE}    ${INTS}    0
    Clocks IRQ Should Be    False

Enabled Follows Wake En
    Prepare Clocks
    Write Register    ${CLOCKS_BASE}    ${WAKE_EN0}    0
    Register Should Be    ${CLOCKS_BASE}    ${ENABLED0}    0x41
    Write Register    ${CLOCKS_BASE}    ${WAKE_EN1}    0
    Register Should Be    ${CLOCKS_BASE}    ${ENABLED1}    0

Xor Set Clear Aliases Of Sys Ctrl
    Prepare Clocks
    # SET alias at +0x2000, CLEAR at +0x3000, XOR at +0x1000
    Execute Command    sysbus WriteDoubleWord 0x4001203c 0x41
    Register Bits Should Be    ${CLOCKS_BASE}    ${SYS_CTRL}    0x41    0x41
    Execute Command    sysbus WriteDoubleWord 0x4001303c 0x40
    Register Bits Should Be    ${CLOCKS_BASE}    ${SYS_CTRL}    0x41    0x01
    Execute Command    sysbus WriteDoubleWord 0x4001103c 0x01
    Register Bits Should Be    ${CLOCKS_BASE}    ${SYS_CTRL}    0x41    0x00

Gpout Toggles Pin
    Prepare Clocks
    Enable XOSC
    # On RP2350 GPIO21 select 9 is CLOCK_GPOUT0, AUXSRC 6 is XOSC
    Select Pin Function    21    9
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_DIV}    0x10000
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_CTRL}    0x8c0
    Start Pin Change Count    21
    Execute Command    emulation RunFor "0.01"
    ${count}=    Execute Command    python "print(len(levels))"
    Should Be True    int("${count.strip()}") > 0

Gpin0 Reaches Ref Peri Fc0 And Gpout
    Prepare Clocks
    Set Gpin Frequency    0    10000000
    # SRC = Aux, AUXSRC = 1 (GPIN0)
    Write Register    ${CLOCKS_BASE}    ${REF_CTRL}    0x21
    Clock Frequency Should Be    ReferenceClockFrequency    0
    # GPIO20 select 9 is CLOCK_GPIN0 on RP2350
    Select Pin Function    20    9
    Clock Frequency Should Be    ReferenceClockFrequency    10000000
    Write Register    ${CLOCKS_BASE}    ${PERI_CTRL}    0x8a0
    Clock Frequency Should Be    PeripheralClockFrequency    10000000
    Write Register    ${CLOCKS_BASE}    ${FC0_SRC}    6
    Register Should Be    ${CLOCKS_BASE}    ${FC0_RESULT}    320000
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_DIV}    0x10000
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_CTRL}    0x820
    Gpout Frequency Should Be    0    10000000
    Select Pin Function    20    5
    Clock Frequency Should Be    ReferenceClockFrequency    0
    Gpout Frequency Should Be    0    0

Gpout Every Aux Source
    Prepare Clocks
    Set Pll 125MHz    ${PLL_BASE}
    Set Pll 48MHz    ${PLLUSB_BASE}
    Write Register    ${CLOCKS_BASE}    ${SYS_CTRL}    0x61
    Write Register    ${CLOCKS_BASE}    ${PERI_CTRL}    0x800
    Write Register    ${CLOCKS_BASE}    ${HSTX_CTRL}    0x800
    Write Register    ${CLOCKS_BASE}    ${USB_CTRL}    0x860
    Write Register    ${CLOCKS_BASE}    ${ADC_CTRL}    0x860
    Write Register    ${CLOCKS_BASE}    ${REF_CTRL}    2
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_DIV}    0x10000
    # AUXSRC 0..13: PllSys, None, None, PllUsb, PllUsb, Rosc, Xosc, Lposc, Sys, Usb, Adc, Ref, Peri, Hstx
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_CTRL}    0x800
    Gpout Frequency Should Be    0    125000000
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_CTRL}    0x820
    Gpout Frequency Should Be    0    0
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_CTRL}    0x840
    Gpout Frequency Should Be    0    0
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_CTRL}    0x860
    Gpout Frequency Should Be    0    48000000
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_CTRL}    0x880
    Gpout Frequency Should Be    0    48000000
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_CTRL}    0x8a0
    Gpout Frequency Should Be    0    ${ROSC_HZ}
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_CTRL}    0x8c0
    Gpout Frequency Should Be    0    ${XOSC_HZ}
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_CTRL}    0x8e0
    Gpout Frequency Should Be    0    32768
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_CTRL}    0x900
    Gpout Frequency Should Be    0    ${XOSC_HZ}
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_CTRL}    0x920
    Gpout Frequency Should Be    0    ${XOSC_HZ}
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_CTRL}    0x940
    Gpout Frequency Should Be    0    ${XOSC_HZ}
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_CTRL}    0x960
    Gpout Frequency Should Be    0    ${XOSC_HZ}
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_CTRL}    0x980
    Gpout Frequency Should Be    0    ${XOSC_HZ}
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_CTRL}    0x9a0
    Gpout Frequency Should Be    0    ${XOSC_HZ}

Timer Stands Still Without Tick
    Prepare Clocks
    ${before}=    Read Register    ${TIMER0_BASE}    0x28
    Execute Command    emulation RunFor "0.001"
    ${after}=    Read Register    ${TIMER0_BASE}    0x28
    Should Be Equal As Integers    ${before}    ${after}

Timer Follows Ticks Timer0 Cycles
    Prepare Clocks
    # clk_ref from XOSC, TICKS Timer0: ENABLE, CYCLES = 12, so 1 MHz
    Enable XOSC
    Write Register    ${CLOCKS_BASE}    ${REF_CTRL}    2
    Write Register    ${TICKS_BASE}    0x18    1
    Write Register    ${TICKS_BASE}    0x1c    12
    ${before}=    Read Register    ${TIMER0_BASE}    0x28
    Execute Command    emulation RunFor "0.001"
    ${after}=    Read Register    ${TIMER0_BASE}    0x28
    Should Be True    800 < int("${after}", 0) - int("${before}", 0) < 1200
    # CYCLES = 24: half the rate
    Write Register    ${TICKS_BASE}    0x1c    24
    ${before}=    Read Register    ${TIMER0_BASE}    0x28
    Execute Command    emulation RunFor "0.001"
    ${after}=    Read Register    ${TIMER0_BASE}    0x28
    Should Be True    300 < int("${after}", 0) - int("${before}", 0) < 700

Watchdog Stands Still Without Tick
    Prepare Clocks
    FOR    ${reset}    IN    ${False}    ${True}
        IF    ${reset}    Execute Command    sysbus.watchdog Reset
        Write Register    ${WATCHDOG_BASE}    0x04    0x100000
        Write Register    ${WATCHDOG_BASE}    0x00    0x40000000
        Execute Command    emulation RunFor "0.001"
        Register Bits Should Be    ${WATCHDOG_BASE}    0x00    0xffffff    0x100000
    END

# --- Reproductions: expected behaviour, tagged robot:skip-on-failure ---

C17 Nvic Follows Sys
    [Tags]    C17
    Prepare Clocks
    Enable XOSC
    Write Register    ${CLOCKS_BASE}    ${SYS_CTRL}    0x61
    Clock Frequency Should Be    SystemClockFrequency    ${XOSC_HZ}
    Nvic Frequency Should Be    0    ${XOSC_HZ}
    Nvic Frequency Should Be    1    ${XOSC_HZ}

C18 Divider Zero Depends On Width
    [Tags]    C18
    Prepare Clocks
    Enable XOSC
    Write Register    ${CLOCKS_BASE}    ${PERI_CTRL}    0x880
    Write Register    ${CLOCKS_BASE}    ${PERI_DIV}    0
    Clock Frequency Should Be    PeripheralClockFrequency    3000000
    Write Register    ${CLOCKS_BASE}    ${REF_CTRL}    2
    Write Register    ${CLOCKS_BASE}    ${REF_DIV}    0
    Clock Frequency Should Be    ReferenceClockFrequency    46875
    Write Register    ${CLOCKS_BASE}    ${USB_CTRL}    0x860
    Write Register    ${CLOCKS_BASE}    ${USB_DIV}    0
    Clock Frequency Should Be    UsbClockFrequency    750000
    Write Register    ${CLOCKS_BASE}    ${ADC_CTRL}    0x860
    Write Register    ${CLOCKS_BASE}    ${ADC_DIV}    0
    Clock Frequency Should Be    AdcClockFrequency    750000
    Write Register    ${CLOCKS_BASE}    ${SYS_CTRL}    0x61
    Write Register    ${CLOCKS_BASE}    ${HSTX_CTRL}    0x800
    Write Register    ${CLOCKS_BASE}    ${HSTX_DIV}    0
    Clock Frequency Should Be    HstxClockFrequency    3000000

C19 Reserved Bits Of Ctrl And Div Read Zero
    [Tags]    C19
    Prepare Clocks
    Write Register    ${CLOCKS_BASE}    ${PERI_DIV}    0xffffffff
    Register Should Be    ${CLOCKS_BASE}    ${PERI_DIV}    0x30000
    Write Register    ${CLOCKS_BASE}    ${USB_DIV}    0xffffffff
    Register Should Be    ${CLOCKS_BASE}    ${USB_DIV}    0xf0000
    # KILL and ENABLE are both set. The datasheet does not say what ENABLED (bit 28) shows
    # then. If the model shows 0, expect 0xce0 here.
    Write Register    ${CLOCKS_BASE}    ${PERI_CTRL}    0xffffffff
    Register Should Be    ${CLOCKS_BASE}    ${PERI_CTRL}    0x10000ce0
    Write Register    ${CLOCKS_BASE}    ${SYS_CTRL}    0xffffffff
    Register Should Be    ${CLOCKS_BASE}    ${SYS_CTRL}    0xe1
    Write Register    ${CLOCKS_BASE}    ${USB_CTRL}    0xffffffff
    Register Should Be    ${CLOCKS_BASE}    ${USB_CTRL}    0x10130ce0

C19 Ref Ctrl Has No Enabled Bit
    [Tags]    C19
    Prepare Clocks
    Register Should Be    ${CLOCKS_BASE}    ${REF_CTRL}    0
    Write Register    ${CLOCKS_BASE}    ${REF_CTRL}    0xffffffff
    Register Should Be    ${CLOCKS_BASE}    ${REF_CTRL}    0x63

C20 Sys Ctrl Resets To 0x41
    [Tags]    C20
    Prepare Clocks
    Register Should Be    ${CLOCKS_BASE}    ${SYS_CTRL}    0x41

C21 Kill Stops The Clock
    [Tags]    C21
    Prepare Clocks
    Enable XOSC
    Write Register    ${CLOCKS_BASE}    ${PERI_CTRL}    0xc80
    Clock Frequency Should Be    PeripheralClockFrequency    0

C22 Fc0 Compares Min And Max
    [Tags]    C22
    Prepare Clocks
    Enable XOSC
    Write Register    ${CLOCKS_BASE}    ${FC0_MIN}    1
    Write Register    ${CLOCKS_BASE}    ${FC0_MAX}    2
    Write Register    ${CLOCKS_BASE}    ${FC0_SRC}    5
    Register Should Be    ${CLOCKS_BASE}    ${FC0_STATUS}    0x01010010

C22 Fc0 Result Keeps Fraction
    [Tags]    C22
    Prepare Clocks
    Enable XOSC
    Write Register    ${CLOCKS_BASE}    ${REF_CTRL}    2
    Write Register    ${CLOCKS_BASE}    ${REF_DIV}    0x70000
    Write Register    ${CLOCKS_BASE}    ${FC0_SRC}    8
    Register Bits Should Be    ${CLOCKS_BASE}    ${FC0_RESULT}    0x1f    9
    # LPOSC: (32768 << 5) / 1000
    Write Register    ${CLOCKS_BASE}    ${FC0_SRC}    0x0e
    Register Should Be    ${CLOCKS_BASE}    ${FC0_RESULT}    1048

C23 Resus By Frce
    [Tags]    C23
    Prepare Clocks
    Write Register    ${CLOCKS_BASE}    ${INTE}    1
    Write Register    ${CLOCKS_BASE}    ${RESUS_CTRL}    0x11ff
    Register Should Be    ${CLOCKS_BASE}    ${RESUS_STATUS}    1
    Clocks IRQ Should Be    True

C24 Intf Raises Irq Without Inte
    [Tags]    C24
    Prepare Clocks
    Write Register    ${CLOCKS_BASE}    ${INTF}    1
    Register Should Be    ${CLOCKS_BASE}    ${INTS}    1
    Clocks IRQ Should Be    True

C26 Pll Refdiv Zero Gives No Clock
    [Tags]    C26
    Prepare Clocks
    Enable XOSC
    Write Register    ${PLL_BASE}    0x08    125
    Write Register    ${PLL_BASE}    0x0c    0x52000
    Write Register    ${PLL_BASE}    0x04    0
    Write Register    ${PLL_BASE}    0x00    0
    Write Register    ${CLOCKS_BASE}    ${SYS_CTRL}    0x01
    Clock Frequency Should Be    SystemClockFrequency    0

C27 Pll Reset Restores Defaults
    [Tags]    C27
    Prepare Clocks
    Set Pll 125MHz    ${PLL_BASE}
    Write Register    ${CLOCKS_BASE}    ${SYS_CTRL}    0x01
    Clock Frequency Should Be    SystemClockFrequency    125000000
    Execute Command    sysbus.pll Reset
    Register Should Be    ${PLL_BASE}    0x00    1
    Register Should Be    ${PLL_BASE}    0x04    0x2d
    Register Should Be    ${PLL_BASE}    0x08    0
    Register Should Be    ${PLL_BASE}    0x0c    0x77000
    Register Should Be    ${PLL_BASE}    0x10    0
    Clock Frequency Should Be    SystemClockFrequency    0

Pll Lock N Set When Lock Falls
    Prepare Clocks
    Set Pll 125MHz    ${PLL_BASE}
    Register Bits Should Be    ${PLL_BASE}    0x00    0x80000000    0x80000000
    Register Bits Should Be    ${PLL_BASE}    0x00    0x40000000    0
    Register Should Be    ${PLL_BASE}    0x10    0
    Write Register    ${PLL_BASE}    0x04    0x2d
    Register Bits Should Be    ${PLL_BASE}    0x00    0x80000000    0
    Register Bits Should Be    ${PLL_BASE}    0x00    0x40000000    0x40000000
    Register Should Be    ${PLL_BASE}    0x10    1
    # WC: writing 1 to INTR clears it
    Write Register    ${PLL_BASE}    0x10    1
    Register Should Be    ${PLL_BASE}    0x10    0
    Register Bits Should Be    ${PLL_BASE}    0x00    0x40000000    0
    # lock again, fall again, clear via CS LOCK_N
    Write Register    ${PLL_BASE}    0x04    0x04
    Write Register    ${PLL_BASE}    0x04    0x2d
    Register Should Be    ${PLL_BASE}    0x10    1
    Write Register    ${PLL_BASE}    0x00    0x40000000
    Register Should Be    ${PLL_BASE}    0x10    0

Pll Interrupt Follows Inte Intf And Ints
    Prepare Clocks
    Set Pll 125MHz    ${PLL_BASE}
    Write Register    ${PLL_BASE}    0x14    1
    Write Register    ${PLL_BASE}    0x04    0x2d
    Register Should Be    ${PLL_BASE}    0x1c    1
    Nvic Pending Bit Should Be    0    42    1
    Nvic Pending Bit Should Be    1    42    1
    Write Register    ${PLL_BASE}    0x10    1
    Register Should Be    ${PLL_BASE}    0x1c    0
    ${irq}=    Execute Command    sysbus.pll IRQ IsSet
    Should Contain    ${irq}    False
    # INTF raises without INTE
    Write Register    ${PLL_BASE}    0x14    0
    Write Register    ${PLL_BASE}    0x18    1
    Register Should Be    ${PLL_BASE}    0x1c    1
    Nvic Pending Bit Should Be    1    42    1

C47 Pll Lock N Ignores State Between Fields
    [Tags]    C47
    # PD falls and VCOPD rises in one write: the PLL is never locked
    Prepare Clocks
    Write Register    ${PLL_BASE}    0x04    0x01
    Write Register    ${PLL_BASE}    0x14    1
    Write Register    ${PLL_BASE}    0x04    0x20
    Register Bits Should Be    ${PLL_BASE}    0x00    0xc0000000    0
    Register Should Be    ${PLL_BASE}    0x1c    0

C48 Pll Aliases Keep Lock N
    [Tags]    C48
    Prepare Clocks
    # Measured: the XOR and CLEAR aliases clear the bit, SET does not
    FOR    ${alias}    ${kept}    IN    0x1000    0    0x2000    1    0x3000    0
        ${intr_alias}=    Evaluate    hex(${alias} + 0x10)
        ${cs_alias}=    Evaluate    hex(${alias})
        Write Register    ${PLL_BASE}    0x04    0
        Write Register    ${PLL_BASE}    0x04    0x01
        Register Should Be    ${PLL_BASE}    0x10    1
        # another bit of CS is written: LOCK_N stays
        Write Register    ${PLL_BASE}    ${cs_alias}    0x100
        Register Should Be    ${PLL_BASE}    0x10    1
        # the bit itself is written
        Write Register    ${PLL_BASE}    ${intr_alias}    1
        Register Should Be    ${PLL_BASE}    0x10    ${kept}
        Write Register    ${PLL_BASE}    0x04    0
        Write Register    ${PLL_BASE}    0x04    0x01
        Write Register    ${PLL_BASE}    ${cs_alias}    0x40000000
        Register Should Be    ${PLL_BASE}    0x10    ${kept}
        Write Register    ${PLL_BASE}    0x10    1
        Register Should Be    ${PLL_BASE}    0x10    0
    END

Pll Usb Interrupt Reaches Both Cores
    Prepare Clocks
    Set Pll 48MHz    ${PLLUSB_BASE}
    Write Register    ${PLLUSB_BASE}    0x14    1
    Write Register    ${PLLUSB_BASE}    0x04    0x2d
    Register Should Be    ${PLLUSB_BASE}    0x1c    1
    Nvic Pending Bit Should Be    0    43    1
    Nvic Pending Bit Should Be    1    43    1

C30 Xosc Count Resets To Zero
    [Tags]    C30
    Prepare Clocks
    Register Should Be    ${XOSC_BASE}    0x10    0

C30 Xosc Count Reads One While Running
    [Tags]    C30
    Prepare Clocks
    Write Register    ${XOSC_BASE}    0x10    100
    Register Should Be    ${XOSC_BASE}    0x10    1

Rosc Reset Values And Fields
    Prepare Clocks
    Register Should Be    ${ROSC_BASE}    0x00    0xfabaa0
    Register Should Be    ${ROSC_BASE}    0x04    0x88
    Register Should Be    ${ROSC_BASE}    0x08    0
    Register Should Be    ${ROSC_BASE}    0x0c    0x3f04b16d
    Register Should Be    ${ROSC_BASE}    0x10    0x77616b65
    Register Should Be    ${ROSC_BASE}    0x14    0xaa08
    Register Should Be    ${ROSC_BASE}    0x18    8
    Register Should Be    ${ROSC_BASE}    0x1c    0x81011000
    Register Should Be    ${ROSC_BASE}    0x24    0
    Clock Frequency Should Be    ReferenceClockFrequency    ${ROSC_HZ}

Rosc Freq Range Scales Frequency
    Prepare Clocks
    Write Register    ${ROSC_BASE}    0x00    0xfabfa4
    ${low}=    Execute Command    sysbus.rosc Frequency
    Write Register    ${ROSC_BASE}    0x00    0xfabfa5
    ${medium}=    Execute Command    sysbus.rosc Frequency
    Write Register    ${ROSC_BASE}    0x00    0xfabfa7
    ${high}=    Execute Command    sysbus.rosc Frequency
    Write Register    ${ROSC_BASE}    0x00    0xfabfa6
    ${toohigh}=    Execute Command    sysbus.rosc Frequency
    Should Be True    1.2 < int("${medium.strip()}", 0) / int("${low.strip()}", 0) < 1.45
    Should Be True    1.8 < int("${high.strip()}", 0) / int("${low.strip()}", 0) < 2.2
    Should Be True    3.6 < int("${toohigh.strip()}", 0) / int("${low.strip()}", 0) < 4.4

C34 Xosc Freq Range Is Stored
    [Tags]    C34
    Prepare Clocks
    Write Register    ${XOSC_BASE}    0x00    0xfabaa1
    Register Should Be    ${XOSC_BASE}    0x00    0xfabaa1
    Register Bits Should Be    ${XOSC_BASE}    0x04    0x3    1

C39 Clocks Irq Reaches Both Cores
    [Tags]    C39
    Prepare Clocks
    Write Register    ${CLOCKS_BASE}    ${INTE}    1
    Write Register    ${CLOCKS_BASE}    ${INTF}    1
    Nvic Pending Bit Should Be    1    ${CLOCKS_IRQ}    1

Dftclk Registers Are Stored
    Prepare Clocks
    Register Should Be    ${CLOCKS_BASE}    ${DFTCLK_XOSC}    0
    Register Should Be    ${CLOCKS_BASE}    ${DFTCLK_ROSC}    0
    Register Should Be    ${CLOCKS_BASE}    ${DFTCLK_LPOSC}    0
    Write Register    ${CLOCKS_BASE}    ${DFTCLK_XOSC}    0xffffffff
    Register Should Be    ${CLOCKS_BASE}    ${DFTCLK_XOSC}    3
    Write Register    ${CLOCKS_BASE}    ${DFTCLK_ROSC}    2
    Register Should Be    ${CLOCKS_BASE}    ${DFTCLK_ROSC}    2
    Write Register    ${CLOCKS_BASE}    ${DFTCLK_LPOSC}    1
    Register Should Be    ${CLOCKS_BASE}    ${DFTCLK_LPOSC}    1

C49 Timer Alarm Fires Once When Tick Changes
    [Tags]    C49
    Prepare Clocks
    Enable XOSC
    Write Register    ${CLOCKS_BASE}    ${REF_CTRL}    2
    Write Register    ${TICKS_BASE}    0x1c    12
    Write Register    ${TICKS_BASE}    0x18    1
    Timer Alarm Should Fire Once    timer0    ${TIMER0_BASE}    0x3c    ${TICKS_BASE}    0x1c    24

C50 Timer Reset Keeps Its Tick
    [Tags]    C50
    Prepare Clocks
    Enable XOSC
    Write Register    ${CLOCKS_BASE}    ${REF_CTRL}    2
    Write Register    ${TICKS_BASE}    0x1c    12
    Write Register    ${TICKS_BASE}    0x18    1
    Timer Reset Should Restart Count    timer0    ${TIMER0_BASE}

Ticks Count Shows Remaining Cycles
    Prepare Clocks
    Enable XOSC
    Write Register    ${CLOCKS_BASE}    ${REF_CTRL}    2
    Register Should Be    ${TICKS_BASE}    0x20    0
    # 12 MHz, CYCLES = 480: 120 cycles pass in 10 us
    Write Register    ${TICKS_BASE}    0x1c    480
    Write Register    ${TICKS_BASE}    0x18    1
    ${before}=    Read Register    ${TICKS_BASE}    0x20
    Execute Command    emulation RunFor "0.00001"
    ${after}=    Read Register    ${TICKS_BASE}    0x20
    Should Be Equal As Integers    ${before}    480
    Should Be Equal As Integers    ${after}    360
    # 480 cycles pass in 40 us, the value is the same again
    Execute Command    emulation RunFor "0.00004"
    Register Should Be    ${TICKS_BASE}    0x20    360
    Write Register    ${TICKS_BASE}    0x18    0
    Register Should Be    ${TICKS_BASE}    0x20    0

C52 Badwrite Is Cleared Through Aliases
    [Tags]    C52
    Prepare Clocks
    Make Rosc Valid    0x1c
    Aliases Should Clear Badwrite Only When They Name It    ${ROSC_BASE}    0x1c    0xfabfa4
    Aliases Should Clear Badwrite Only When They Name It    ${XOSC_BASE}    0x04    0xfabaa0

C53 Rosc Badwrite Sources
    [Tags]    C53
    Prepare Clocks
    Rosc Should Report Badwrite    0x1c

C54 Rosc Div Outside Range Gives 256
    [Tags]    C54
    Prepare Clocks
    Write Register    ${ROSC_BASE}    0x14    0xaa00
    ${expected}=    Clock Frequency Is    ReferenceClockFrequency
    Write Register    ${ROSC_BASE}    0x14    0xaa08
    Write Register    ${ROSC_BASE}    0x14    0x1234
    Clock Frequency Should Be    ReferenceClockFrequency    ${expected}
    Badwrite Should Be    ${ROSC_BASE}    0x1c    0x01000000

C61 Resus Needs Enable
    [Tags]    C61
    Prepare Clocks
    Resus Should Follow Enable And Frce

C63 Badwrite Needs A Valid Value First
    [Tags]    C63
    Prepare Clocks
    Badwrite Should Need A Valid Value First    0x1c

C64 Invalid Values Read Back
    [Tags]    C64
    Prepare Clocks
    Invalid Values Should Read Back    0x1c

C55 Gpin Stops With Gpio Reset
    [Tags]    C55
    Prepare Clocks
    Gpin Stops With Gpio Reset    9

Reset Value Of Every Register
    Prepare Clocks
    All Registers Should Have Reset Values

Reserved Bits Of Every Register And Reset
    # BITS of clocks.h
    Prepare Clocks
    Registers Should Keep Only
    ...    0x00    0x10131de0      0x04    0xffffffff      0x0c    0x10131de0
    ...    0x10    0xffffffff      0x18    0x10131de0      0x1c    0xffffffff
    ...    0x24    0x10131de0      0x28    0xffffffff      0x30    0x00000063
    ...    0x34    0x00ff0000      0x3c    0x000000e1      0x40    0xffffffff
    ...    0x48    0x10000ce0      0x4c    0x00030000      0x54    0x10130ce0
    ...    0x58    0x00030000      0x60    0x10130ce0      0x64    0x000f0000
    ...    0x6c    0x10130ce0      0x70    0x000f0000      0x78    0x00000003
    ...    0x7c    0x00000003      0x80    0x00000003      0x84    0x000111ff
    ...    0x8c    0x000fffff      0x90    0x01ffffff      0x94    0x01ffffff
    ...    0x98    0x00000007      0x9c    0x0000000f      0xa0    0x000000ff
    ...    0xac    0xffffffff      0xb0    0x7fffffff      0xb4    0xffffffff
    ...    0xb8    0x7fffffff      0xc8    0x00000001      0xcc    0x00000001
    Execute Command    sysbus.clocks Reset
    All Registers Should Have Reset Values
    Clocks IRQ Should Be    False

Every Aux Source Of Every Clock
    Prepare Clocks
    Start All Sources    9
    # ref 6 MHz, sys 25 MHz, peri 16 MHz, hstx 62.5 MHz, usb 4 MHz, adc 5 MHz
    Configure Clocks For Sources
    Aux Sources Should Give    GpoutClockFrequency 0    0x00    0x800    4
    ...    125000000    10000000    7000000    48000000    48000000    ${ROSC_HZ}    12000000    32768    25000000    4000000    5000000    6000000    16000000    62500000
    Aux Sources Should Give    GpoutClockFrequency 1    0x0c    0x800    4
    ...    125000000    10000000    7000000    48000000    48000000    ${ROSC_HZ}    12000000    32768    25000000    4000000    5000000    6000000    16000000    62500000
    Aux Sources Should Give    GpoutClockFrequency 2    0x18    0x800    4
    ...    125000000    10000000    7000000    48000000    48000000    ${ROSC_HZ}    12000000    32768    25000000    4000000    5000000    6000000    16000000    62500000
    Aux Sources Should Give    GpoutClockFrequency 3    0x24    0x800    4
    ...    125000000    10000000    7000000    48000000    48000000    ${ROSC_HZ}    12000000    32768    25000000    4000000    5000000    6000000    16000000    62500000
    Set Dividers To One
    Aux Sources Should Give    PeripheralClockFrequency    ${PERI_CTRL}    0x800    3
    ...    25000000    125000000    48000000    ${ROSC_HZ}    12000000    10000000    7000000
    Aux Sources Should Give    HstxClockFrequency    ${HSTX_CTRL}    0x800    3
    ...    25000000    125000000    48000000    10000000    7000000
    Aux Sources Should Give    UsbClockFrequency    ${USB_CTRL}    0x800    3
    ...    48000000    125000000    ${ROSC_HZ}    12000000    10000000    7000000
    Aux Sources Should Give    AdcClockFrequency    ${ADC_CTRL}    0x800    3
    ...    48000000    125000000    ${ROSC_HZ}    12000000    10000000    7000000
    Aux Sources Should Give    ReferenceClockFrequency    ${REF_CTRL}    1    2
    ...    48000000    10000000    7000000    48000000
    Write Register    ${CLOCKS_BASE}    ${SYS_DIV}    ${DIV_ONE}
    Aux Sources Should Give    SystemClockFrequency    ${SYS_CTRL}    1    3
    ...    125000000    48000000    ${ROSC_HZ}    12000000    10000000    7000000
    Write Register    ${CLOCKS_BASE}    ${REF_CTRL}    3
    Clock Frequency Should Be    ReferenceClockFrequency    32768

C58 Fc0 Of Every Source
    [Tags]    C58
    Prepare Clocks
    Start All Sources    9
    Configure Clocks For Sources
    # 0x0f is OTP_CLK2FC, not modelled, 0x10 is PLL USB again
    Fc0 Sources Should Give    0    125000000    48000000    ${ROSC_HZ}    ${ROSC_HZ}    12000000    10000000    7000000
    ...    6000000    25000000    16000000    4000000    5000000    62500000    32768    0    48000000    0

Every Divider
    # clk_xosc through every divider: integer, fraction and 0
    Prepare Clocks
    Enable XOSC
    Dividers Should Give    GpoutClockFrequency 0    0x00    0x8c0    0x04
    ...    0x30000    4000000    0x28000    4800000    0    183
    Dividers Should Give    GpoutClockFrequency 1    0x0c    0x8c0    0x10
    ...    0x30000    4000000    0x28000    4800000    0    183
    Dividers Should Give    GpoutClockFrequency 2    0x18    0x8c0    0x1c
    ...    0x30000    4000000    0x28000    4800000    0    183
    Dividers Should Give    GpoutClockFrequency 3    0x24    0x8c0    0x28
    ...    0x30000    4000000    0x28000    4800000    0    183
    Dividers Should Give    SystemClockFrequency    ${SYS_CTRL}    0x61    ${SYS_DIV}
    ...    0x30000    4000000    0x28000    4800000    0    183
    Dividers Should Give    ReferenceClockFrequency    ${REF_CTRL}    2    ${REF_DIV}    0xc80000    60000    0    46875
    Dividers Should Give    PeripheralClockFrequency    ${PERI_CTRL}    0x880    ${PERI_DIV}    0x30000    4000000    0    3000000
    Dividers Should Give    HstxClockFrequency    ${HSTX_CTRL}    0x800    ${HSTX_DIV}    0x30000    4000000    0    3000000
    Dividers Should Give    UsbClockFrequency    ${USB_CTRL}    0x860    ${USB_DIV}    0xf0000    800000    0    750000
    Dividers Should Give    AdcClockFrequency    ${ADC_CTRL}    0x860    ${ADC_DIV}    0xf0000    800000    0    750000

Pll Change Reaches Every Clock
    Prepare Clocks
    Set Pll 125MHz    ${PLL_BASE}
    Set Pll 48MHz    ${PLLUSB_BASE}
    # ref, usb, adc and gpout1 on PLL USB; sys, hstx and gpout0 on PLL SYS; peri on sys
    Registers Are Written    0x30    0x01    0x3c    0x01    0x48    0x800    0x54    0x820    0x60    0x800    0x6c    0x800    0x00    0x800    0x0c    0x860
    # POSTDIV2 * 2 and FBDIV / 2 halve the outputs
    Write Register    ${PLL_BASE}    0x0c    0x64000
    Write Register    ${PLLUSB_BASE}    0x08    50
    Clocks Should Run At    62500000    SystemClockFrequency    PeripheralClockFrequency    HstxClockFrequency    GpoutClockFrequency 0
    Clocks Should Run At    24000000    ReferenceClockFrequency    UsbClockFrequency    AdcClockFrequency    GpoutClockFrequency 1
    Nvic Frequency Should Be    0    62500000
    Nvic Frequency Should Be    1    62500000

Fc0 Status For Every Result
    Prepare Clocks
    Fc0 Status Should Compare Limits

Interrupt Of Every Combination
    Prepare Clocks
    Interrupt Should Follow All Combinations

Started SysTick Follows Sys
    Prepare Clocks
    SysTick Should Follow Sys
