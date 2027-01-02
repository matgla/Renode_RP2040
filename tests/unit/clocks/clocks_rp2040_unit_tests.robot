*** Settings ***
Resource        clocks_common.resource
Resource        ../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Timeout    120 seconds

*** Variables ***
${CLOCKS_BASE}       0x40008000
${XOSC_BASE}         0x40024000
${PLL_BASE}          0x40028000
${PLLUSB_BASE}       0x4002c000
${ROSC_BASE}         0x40060000
${ADC_BASE}          0x4004c000
${TIMER_BASE}        0x40054000
${WATCHDOG_BASE}     0x40058000
${GPIO_BASE}         0x40014000
${PADS_BASE}        0x4001c000
${CLOCKS_IRQ}        17
${XOSC_HZ}           12000000
${ROSC_HZ}           0x5fbe9b

# clocks offsets (datasheet 2.15)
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
${PERI_SELECTED}     0x50
${USB_CTRL}          0x54
${USB_DIV}           0x58
${USB_SELECTED}      0x5c
${ADC_CTRL}          0x60
${ADC_DIV}           0x64
${ADC_SELECTED}      0x68
${RTC_CTRL}          0x6c
${RTC_DIV}           0x70
${RTC_SELECTED}      0x74
${RESUS_CTRL}        0x78
${RESUS_STATUS}      0x7c
${FC0_REF}           0x80
${FC0_MIN}           0x84
${FC0_MAX}           0x88
${FC0_DELAY}         0x8c
${FC0_INTERVAL}      0x90
${FC0_SRC}           0x94
${FC0_STATUS}        0x98
${FC0_RESULT}        0x9c
${WAKE_EN0}          0xa0
${WAKE_EN1}          0xa4
${SLEEP_EN0}         0xa8
${SLEEP_EN1}         0xac
${ENABLED0}          0xb0
${ENABLED1}          0xb4
${INTR}              0xb8
${INTE}              0xbc
${INTF}              0xc0
${INTS}              0xc4

${DIV_ONE}           0x100

*** Keywords ***
All Registers Should Have Reset Values
    # RESET of clocks.h, except: ENABLED0/1 follow WAKE_EN0/1.
    Registers Should Be
    ...    0x00    0x00000000      0x04    0x00000100      0x08    0x00000001
    ...    0x0c    0x00000000      0x10    0x00000100      0x14    0x00000001
    ...    0x18    0x00000000      0x1c    0x00000100      0x20    0x00000001
    ...    0x24    0x00000000      0x28    0x00000100      0x2c    0x00000001
    ...    0x30    0x00000000      0x34    0x00000100      0x38    0x00000001
    ...    0x3c    0x00000000      0x40    0x00000100      0x44    0x00000001
    ...    0x48    0x00000000      0x50    0x00000001      0x54    0x00000000
    ...    0x58    0x00000100      0x5c    0x00000001      0x60    0x00000000
    ...    0x64    0x00000100      0x68    0x00000001      0x6c    0x00000000
    ...    0x70    0x00000100      0x74    0x00000001      0x78    0x000000ff
    ...    0x7c    0x00000000      0x80    0x00000000      0x84    0x00000000
    ...    0x88    0x01ffffff      0x8c    0x00000001      0x90    0x00000008
    ...    0x94    0x00000000      0x98    0x00000000      0x9c    0x00000000
    ...    0xa0    0xffffffff      0xa4    0x00007fff      0xa8    0xffffffff
    ...    0xac    0x00007fff      0xb0    0xffffffff      0xb4    0x00007fff
    ...    0xb8    0x00000000      0xbc    0x00000000      0xc0    0x00000000
    ...    0xc4    0x00000000

Prepare Clocks
    Execute Command    include @${CURDIR}/clocks_rp2040_unit_tests.resc

Start Adc With Divider
    # Free running from clk_adc = 48 MHz, results go to the FIFO
    [Arguments]    ${div}
    Set Pll 48MHz    ${PLLUSB_BASE}
    Write Register    ${CLOCKS_BASE}    ${ADC_CTRL}    0x800
    Write Register    ${ADC_BASE}    0x10    ${div}
    Write Register    ${ADC_BASE}    0x08    0x01
    Write Register    ${ADC_BASE}    0x00    0x09

Adc Fifo Level
    ${fcs}=    Read Register    ${ADC_BASE}    0x08
    ${level}=    Evaluate    (int("${fcs}", 0) >> 16) & 0xf
    RETURN    ${level}

Drain Adc Fifo
    FOR    ${i}    IN RANGE    8
        Read Register    ${ADC_BASE}    0x0c
    END

Adc With Divider Should Survive Frequency Change
    [Arguments]    ${div}
    Prepare Clocks
    Start Adc With Divider    ${div}
    Execute Command    emulation RunFor "0.001"
    Write Register    ${CLOCKS_BASE}    ${ADC_DIV}    0x200
    Drain Adc Fifo
    Execute Command    emulation RunFor "0.001"
    ${level}=    Adc Fifo Level
    Should Be True    ${level} > 0

Register Keeps Only
    [Arguments]    ${offset}    ${mask}
    Execute Command    Clear
    Prepare Clocks
    Write Register    ${CLOCKS_BASE}    ${offset}    0xffffffff
    Register Should Be    ${CLOCKS_BASE}    ${offset}    ${mask}

Watchdog Time
    ${ctrl}=    Read Register    ${WATCHDOG_BASE}    0x00
    ${time}=    Evaluate    int("${ctrl}", 0) & 0xffffff
    RETURN    ${time}

Configure Clocks For Sources
    Registers Are Written    0x34    0x200    0x30    2    0x40    0x500    0x3c    1    0x58    0x300    0x54    0x860    0x64    0x200    0x60    0x880    0x70    0x200    0x6c    0x8a0

Set Dividers To One
    Registers Are Written    0x34    0x100    0x58    0x100    0x64    0x100    0x70    0x100

*** Test Cases ***
# --- Behaviour that is already right ---

Reset Values That Are Correct
    Prepare Clocks
    Register Should Be    ${CLOCKS_BASE}    ${GPOUT0_CTRL}    0
    Register Should Be    ${CLOCKS_BASE}    ${GPOUT0_DIV}    0x100
    Register Should Be    ${CLOCKS_BASE}    ${GPOUT0_SELECTED}    1
    Register Should Be    ${CLOCKS_BASE}    ${REF_CTRL}    0
    Register Should Be    ${CLOCKS_BASE}    ${SYS_CTRL}    0
    Register Should Be    ${CLOCKS_BASE}    ${FC0_MIN}    0
    Register Should Be    ${CLOCKS_BASE}    ${FC0_MAX}    0x1ffffff
    Register Should Be    ${CLOCKS_BASE}    ${FC0_REF}    0
    Register Should Be    ${CLOCKS_BASE}    ${FC0_SRC}    0
    Register Should Be    ${CLOCKS_BASE}    ${RESUS_STATUS}    0
    Register Should Be    ${CLOCKS_BASE}    ${INTR}    0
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
    Write Register    ${CLOCKS_BASE}    ${SYS_CTRL}    1
    Register Should Be    ${CLOCKS_BASE}    ${SYS_SELECTED}    0x2
    Write Register    ${CLOCKS_BASE}    ${SYS_CTRL}    0
    Register Should Be    ${CLOCKS_BASE}    ${SYS_SELECTED}    0x1
    Write Register    ${CLOCKS_BASE}    ${PERI_CTRL}    0x800
    Register Should Be    ${CLOCKS_BASE}    ${PERI_SELECTED}    1
    Register Should Be    ${CLOCKS_BASE}    ${USB_SELECTED}    1
    Register Should Be    ${CLOCKS_BASE}    ${ADC_SELECTED}    1
    Register Should Be    ${CLOCKS_BASE}    ${RTC_SELECTED}    1

Ref From XOSC
    Prepare Clocks
    Enable XOSC
    Write Register    ${CLOCKS_BASE}    ${REF_CTRL}    2
    Clock Frequency Should Be    ReferenceClockFrequency    ${XOSC_HZ}

Sys From XOSC And Nvic Follows
    Prepare Clocks
    Enable XOSC
    Write Register    ${CLOCKS_BASE}    ${SYS_CTRL}    0x61
    Clock Frequency Should Be    SystemClockFrequency    ${XOSC_HZ}
    Nvic Frequency Should Be    0    ${XOSC_HZ}
    Nvic Frequency Should Be    1    ${XOSC_HZ}

Sys Fractional Divider
    Prepare Clocks
    Enable XOSC
    Write Register    ${CLOCKS_BASE}    ${SYS_CTRL}    0x61
    Write Register    ${CLOCKS_BASE}    ${SYS_DIV}    0x180
    Clock Frequency Should Be    SystemClockFrequency    8000000

Sys Integer Divider Zero Means 65536
    Prepare Clocks
    Enable XOSC
    Write Register    ${CLOCKS_BASE}    ${SYS_CTRL}    0x61
    Write Register    ${CLOCKS_BASE}    ${SYS_DIV}    0
    Clock Frequency Should Be    SystemClockFrequency    183

Ref Integer Divider
    Prepare Clocks
    ${rosc}=    Execute Command    sysbus.rosc Frequency
    ${expected}=    Evaluate    int("${rosc.strip()}", 0) // 2
    Write Register    ${CLOCKS_BASE}    ${REF_DIV}    0x200
    Clock Frequency Should Be    ReferenceClockFrequency    ${expected}

Peri From Sys
    Prepare Clocks
    Enable XOSC
    Write Register    ${CLOCKS_BASE}    ${SYS_CTRL}    0x61
    Write Register    ${CLOCKS_BASE}    ${PERI_CTRL}    0x800
    Clock Frequency Should Be    PeripheralClockFrequency    ${XOSC_HZ}

Usb From XOSC And Divider
    Prepare Clocks
    Enable XOSC
    Write Register    ${CLOCKS_BASE}    ${USB_CTRL}    0x860
    Clock Frequency Should Be    UsbClockFrequency    ${XOSC_HZ}
    Write Register    ${CLOCKS_BASE}    ${USB_DIV}    0x200
    Clock Frequency Should Be    UsbClockFrequency    6000000

Adc From Pll Usb
    Prepare Clocks
    Set Pll 48MHz    ${PLLUSB_BASE}
    Write Register    ${CLOCKS_BASE}    ${ADC_CTRL}    0x800
    Clock Frequency Should Be    AdcClockFrequency    48000000

Rtc From XOSC And Fractional Divider
    Prepare Clocks
    Enable XOSC
    Write Register    ${CLOCKS_BASE}    ${RTC_CTRL}    0x860
    Clock Frequency Should Be    RtcClockFrequency    ${XOSC_HZ}
    Write Register    ${CLOCKS_BASE}    ${RTC_DIV}    0x180
    Clock Frequency Should Be    RtcClockFrequency    8000000

Pll Usb Reaches Ref Through Aux
    Prepare Clocks
    Set Pll 48MHz    ${PLLUSB_BASE}
    Write Register    ${CLOCKS_BASE}    ${REF_CTRL}    1
    Clock Frequency Should Be    ReferenceClockFrequency    48000000

Pll Sys Reaches Sys And Nvic
    Prepare Clocks
    Set Pll 125MHz    ${PLL_BASE}
    Write Register    ${CLOCKS_BASE}    ${SYS_CTRL}    0x01
    Clock Frequency Should Be    SystemClockFrequency    125000000
    Nvic Frequency Should Be    0    125000000
    Nvic Frequency Should Be    1    125000000

Fc0 Result For Sources
    Prepare Clocks
    Enable XOSC
    Write Register    ${CLOCKS_BASE}    ${FC0_SRC}    5
    Register Should Be    ${CLOCKS_BASE}    ${FC0_RESULT}    384000
    ${rosc}=    Execute Command    sysbus.rosc Frequency
    ${expected}=    Evaluate    (int("${rosc.strip()}", 0) << 5) // 1000
    Write Register    ${CLOCKS_BASE}    ${FC0_SRC}    3
    Register Should Be    ${CLOCKS_BASE}    ${FC0_RESULT}    ${expected}
    Set Pll 125MHz    ${PLL_BASE}
    Write Register    ${CLOCKS_BASE}    ${FC0_SRC}    1
    Register Should Be    ${CLOCKS_BASE}    ${FC0_RESULT}    4000000

Fc0 Status Pass With Default Range
    Prepare Clocks
    Enable XOSC
    Write Register    ${CLOCKS_BASE}    ${FC0_SRC}    5
    Register Should Be    ${CLOCKS_BASE}    ${FC0_STATUS}    0x11

Resus By Frce With Inte Set
    Prepare Clocks
    Write Register    ${CLOCKS_BASE}    ${INTE}    1
    Write Register    ${CLOCKS_BASE}    ${RESUS_CTRL}    0x1100
    Register Should Be    ${CLOCKS_BASE}    ${RESUS_STATUS}    1
    Register Should Be    ${CLOCKS_BASE}    ${INTR}    1
    Register Should Be    ${CLOCKS_BASE}    ${INTS}    1
    Clocks IRQ Should Be    True

Resus Clear Ends Resus
    Prepare Clocks
    Write Register    ${CLOCKS_BASE}    ${RESUS_CTRL}    0x1100
    Register Should Be    ${CLOCKS_BASE}    ${RESUS_STATUS}    1
    Write Register    ${CLOCKS_BASE}    ${RESUS_CTRL}    0x10100
    Register Should Be    ${CLOCKS_BASE}    ${RESUS_STATUS}    0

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
    Register Should Be    ${CLOCKS_BASE}    ${ENABLED0}    0x11
    Write Register    ${CLOCKS_BASE}    ${WAKE_EN0}    0xffffffff
    Register Should Be    ${CLOCKS_BASE}    ${ENABLED0}    0xffffffff
    Write Register    ${CLOCKS_BASE}    ${WAKE_EN1}    0
    Register Should Be    ${CLOCKS_BASE}    ${ENABLED1}    0

Xor Set Clear Aliases Of Sys Ctrl
    Prepare Clocks
    # SET alias at +0x2000, CLEAR at +0x3000, XOR at +0x1000
    Execute Command    sysbus WriteDoubleWord 0x4000a03c 0x61
    Register Should Be    ${CLOCKS_BASE}    ${SYS_CTRL}    0x61
    Execute Command    sysbus WriteDoubleWord 0x4000b03c 0x20
    Register Should Be    ${CLOCKS_BASE}    ${SYS_CTRL}    0x41
    Execute Command    sysbus WriteDoubleWord 0x4000903c 0x01
    Register Should Be    ${CLOCKS_BASE}    ${SYS_CTRL}    0x40

Gpout Toggles Pin
    Prepare Clocks
    Enable XOSC
    Select Pin Function    21    8
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_DIV}    0x100
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_CTRL}    0x8a0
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
    # GPIO20 select 8 is CLOCK_GPIN0 on RP2040
    Select Pin Function    20    8
    Clock Frequency Should Be    ReferenceClockFrequency    10000000
    Write Register    ${CLOCKS_BASE}    ${PERI_CTRL}    0x8a0
    Clock Frequency Should Be    PeripheralClockFrequency    10000000
    Write Register    ${CLOCKS_BASE}    ${FC0_SRC}    6
    Register Should Be    ${CLOCKS_BASE}    ${FC0_RESULT}    320000
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_DIV}    0x100
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_CTRL}    0x820
    Gpout Frequency Should Be    0    10000000
    # the pin no longer has the GPIN function: the input is gone
    Select Pin Function    20    5
    Clock Frequency Should Be    ReferenceClockFrequency    0
    Gpout Frequency Should Be    0    0

Gpout Every Aux Source
    Prepare Clocks
    Set Pll 125MHz    ${PLL_BASE}
    Set Pll 48MHz    ${PLLUSB_BASE}
    Write Register    ${CLOCKS_BASE}    ${SYS_CTRL}    0x61
    Write Register    ${CLOCKS_BASE}    ${USB_CTRL}    0x860
    Write Register    ${CLOCKS_BASE}    ${ADC_CTRL}    0x800
    Write Register    ${CLOCKS_BASE}    ${RTC_CTRL}    0x860
    Write Register    ${CLOCKS_BASE}    ${REF_CTRL}    2
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_DIV}    0x100
    # AUXSRC 0..10: PllSys, None, None, PllUsb, Rosc, Xosc, Sys, Usb, Adc, Rtc, Ref
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_CTRL}    0x800
    Gpout Frequency Should Be    0    125000000
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_CTRL}    0x820
    Gpout Frequency Should Be    0    0
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_CTRL}    0x840
    Gpout Frequency Should Be    0    0
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_CTRL}    0x860
    Gpout Frequency Should Be    0    48000000
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_CTRL}    0x880
    Gpout Frequency Should Be    0    ${ROSC_HZ}
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_CTRL}    0x8a0
    Gpout Frequency Should Be    0    ${XOSC_HZ}
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_CTRL}    0x8c0
    Gpout Frequency Should Be    0    ${XOSC_HZ}
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_CTRL}    0x8e0
    Gpout Frequency Should Be    0    ${XOSC_HZ}
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_CTRL}    0x900
    Gpout Frequency Should Be    0    48000000
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_CTRL}    0x920
    Gpout Frequency Should Be    0    ${XOSC_HZ}
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_CTRL}    0x940
    Gpout Frequency Should Be    0    ${XOSC_HZ}

# --- Reproductions: expected behaviour, tagged robot:skip-on-failure ---

C1 Peri Auxsrc 3 Is ROSC And 4 Is XOSC
    [Tags]    C1
    Prepare Clocks
    Enable XOSC
    Write Register    ${CLOCKS_BASE}    ${PERI_CTRL}    0x860
    Clock Frequency Should Be    PeripheralClockFrequency    ${ROSC_HZ}
    Write Register    ${CLOCKS_BASE}    ${PERI_CTRL}    0x880
    Clock Frequency Should Be    PeripheralClockFrequency    ${XOSC_HZ}

C2 Adc Uses Its Own Source Not Rtc
    [Tags]    C2
    Prepare Clocks
    Enable XOSC
    Write Register    ${CLOCKS_BASE}    ${RTC_CTRL}    0x840
    Write Register    ${CLOCKS_BASE}    ${ADC_CTRL}    0x860
    Clock Frequency Should Be    AdcClockFrequency    ${XOSC_HZ}

C3 Enable Zero Stops The Clock
    [Tags]    C3
    Prepare Clocks
    Enable XOSC
    Write Register    ${CLOCKS_BASE}    ${PERI_CTRL}    0x60
    Clock Frequency Should Be    PeripheralClockFrequency    0
    Write Register    ${CLOCKS_BASE}    ${USB_CTRL}    0x60
    Clock Frequency Should Be    UsbClockFrequency    0
    Write Register    ${CLOCKS_BASE}    ${ADC_CTRL}    0x60
    Clock Frequency Should Be    AdcClockFrequency    0
    Write Register    ${CLOCKS_BASE}    ${RTC_CTRL}    0x60
    Clock Frequency Should Be    RtcClockFrequency    0

C3 Kill Stops The Clock
    [Tags]    C3
    Prepare Clocks
    Enable XOSC
    # ENABLE stays set, only KILL can stop the clock
    Write Register    ${CLOCKS_BASE}    ${PERI_CTRL}    0xc60
    Clock Frequency Should Be    PeripheralClockFrequency    0
    Write Register    ${CLOCKS_BASE}    ${USB_CTRL}    0xc60
    Clock Frequency Should Be    UsbClockFrequency    0
    Write Register    ${CLOCKS_BASE}    ${ADC_CTRL}    0xc60
    Clock Frequency Should Be    AdcClockFrequency    0
    Write Register    ${CLOCKS_BASE}    ${RTC_CTRL}    0xc60
    Clock Frequency Should Be    RtcClockFrequency    0

C4 Peri Follows Pll Usb Change
    [Tags]    C4
    Prepare Clocks
    Write Register    ${CLOCKS_BASE}    ${PERI_CTRL}    0x840
    Set Pll 48MHz    ${PLLUSB_BASE}
    Clock Frequency Should Be    PeripheralClockFrequency    48000000

C5 Reset Clears Src And Auxsrc
    [Tags]    C5
    Prepare Clocks
    Write Register    ${CLOCKS_BASE}    ${REF_CTRL}    2
    Write Register    ${CLOCKS_BASE}    ${SYS_CTRL}    0x60
    Reset Clocks
    Register Should Be    ${CLOCKS_BASE}    ${REF_CTRL}    0
    Register Should Be    ${CLOCKS_BASE}    ${SYS_CTRL}    0

C6 Ctrl Write Selects New Auxsrc At Once
    [Tags]    C6
    Prepare Clocks
    Enable XOSC
    Write Register    ${CLOCKS_BASE}    ${RESUS_CTRL}    0x1ff
    Write Register    ${CLOCKS_BASE}    ${SYS_CTRL}    0x61
    Register Should Be    ${CLOCKS_BASE}    ${RESUS_STATUS}    0

C7 Resus Keeps Sys Ctrl
    [Tags]    C7
    Prepare Clocks
    Enable XOSC
    Write Register    ${CLOCKS_BASE}    ${RESUS_CTRL}    0x1ff
    Write Register    ${CLOCKS_BASE}    ${SYS_CTRL}    0x61
    Write Register    ${CLOCKS_BASE}    ${RESUS_CTRL}    0x1100
    Register Should Be    ${CLOCKS_BASE}    ${RESUS_STATUS}    1
    Register Should Be    ${CLOCKS_BASE}    ${SYS_CTRL}    0x61

C8 Only Clear Clears Resussed
    [Tags]    C8
    Prepare Clocks
    Write Register    ${CLOCKS_BASE}    ${RESUS_CTRL}    0x1100
    Write Register    ${CLOCKS_BASE}    ${RESUS_CTRL}    0x1fe
    Register Should Be    ${CLOCKS_BASE}    ${RESUS_STATUS}    1

C9 Frce Does Not Raise Irq Without Inte And Ints Ignores Inte
    [Tags]    C9
    Prepare Clocks
    Write Register    ${CLOCKS_BASE}    ${RESUS_CTRL}    0x11ff
    Clocks IRQ Should Be    False
    Register Should Be    ${CLOCKS_BASE}    ${INTS}    0

C10 Irq Drops When Intf Cleared
    [Tags]    C10
    Prepare Clocks
    Write Register    ${CLOCKS_BASE}    ${INTF}    1
    Write Register    ${CLOCKS_BASE}    ${INTF}    0
    Clocks IRQ Should Be    False

C11 Fc0 Compares Khz And Reset Status Is Zero
    [Tags]    C11
    Prepare Clocks
    Register Should Be    ${CLOCKS_BASE}    ${FC0_STATUS}    0
    Enable XOSC
    Write Register    ${CLOCKS_BASE}    ${FC0_MIN}    11000
    Write Register    ${CLOCKS_BASE}    ${FC0_MAX}    13000
    Write Register    ${CLOCKS_BASE}    ${FC0_SRC}    5
    Register Should Be    ${CLOCKS_BASE}    ${FC0_STATUS}    0x11

C12 Wake And Sleep En Are Writable
    [Tags]    C12
    Prepare Clocks
    Write Register    ${CLOCKS_BASE}    ${WAKE_EN0}    0
    Register Should Be    ${CLOCKS_BASE}    ${WAKE_EN0}    0
    Write Register    ${CLOCKS_BASE}    ${WAKE_EN1}    0
    Register Should Be    ${CLOCKS_BASE}    ${WAKE_EN1}    0
    Write Register    ${CLOCKS_BASE}    ${SLEEP_EN0}    0
    Register Should Be    ${CLOCKS_BASE}    ${SLEEP_EN0}    0
    Write Register    ${CLOCKS_BASE}    ${SLEEP_EN1}    0
    Register Should Be    ${CLOCKS_BASE}    ${SLEEP_EN1}    0

C13 Reset Values Of Resus And Fc0
    [Tags]    C13
    Prepare Clocks
    Register Should Be    ${CLOCKS_BASE}    ${RESUS_CTRL}    0xff
    Register Should Be    ${CLOCKS_BASE}    ${FC0_DELAY}    1
    Register Should Be    ${CLOCKS_BASE}    ${FC0_INTERVAL}    8
    Register Should Be    ${CLOCKS_BASE}    ${WAKE_EN1}    0x7fff
    Register Should Be    ${CLOCKS_BASE}    ${SLEEP_EN1}    0x7fff

C14 Gpout Enable Zero Stops Output
    [Tags]    C14
    Prepare Clocks
    Enable XOSC
    Select Pin Function    21    8
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_DIV}    0x300
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_CTRL}    0x8a0
    Start Pin Change Count    21
    Execute Command    emulation RunFor "0.01"
    Clear Pin Change Count
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_CTRL}    0xa0
    Execute Command    emulation RunFor "0.01"
    Pin Change Count Is    0

C15 Gpout Fractional Divider Changes Frequency
    [Tags]    C15
    Prepare Clocks
    Enable XOSC
    Select Pin Function    21    8
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_CTRL}    0x8a0
    Start Pin Change Count    21
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_DIV}    0x200
    Execute Command    emulation RunFor "0.005"
    ${int_count}=    Execute Command    python "print(len(levels))"
    Clear Pin Change Count
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_DIV}    0x280
    Execute Command    emulation RunFor "0.005"
    ${frac_count}=    Execute Command    python "print(len(levels))"
    # 2.5 against 2.0
    Should Be True    1.23 < int("${int_count.strip()}") / int("${frac_count.strip()}") < 1.27

C16 Gpout Does Not Drive Pin Of Other Function
    [Tags]    C16
    Prepare Clocks
    Enable XOSC
    Select Pin Function    21    8
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_DIV}    0x100
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_CTRL}    0x8a0
    Execute Command    emulation RunFor "0.01"
    # pin 21 is now SIO with OE set and OUT clear: GPOUT must not move it
    Select Pin Function    21    5
    Execute Command    sysbus WriteDoubleWord 0xd0000010 0 sysbus.cpu0
    Execute Command    sysbus WriteDoubleWord 0xd0000020 0x200000 sysbus.cpu0
    Start Pin Change Count    21
    Execute Command    emulation RunFor "0.01"
    Pin Change Count Is    0
    Gpio In Bits Should Be    0x200000    0

C25 Pll Powered Down Stops Sys
    [Tags]    C25
    Prepare Clocks
    Set Pll 125MHz    ${PLL_BASE}
    Write Register    ${CLOCKS_BASE}    ${SYS_CTRL}    0x01
    Clock Frequency Should Be    SystemClockFrequency    125000000
    Write Register    ${PLL_BASE}    0x04    0x2d
    Clock Frequency Should Be    SystemClockFrequency    0

C25 Pll Lock Needs Vco
    [Tags]    C25
    Prepare Clocks
    Write Register    ${PLL_BASE}    0x04    0x20
    Register Bits Should Be    ${PLL_BASE}    0x00    0x80000000    0

C25 Pll Bypass Gives XOSC
    [Tags]    C25
    Prepare Clocks
    Enable XOSC
    Write Register    ${PLL_BASE}    0x00    0x101
    Write Register    ${PLL_BASE}    0x04    0x2c
    Write Register    ${CLOCKS_BASE}    ${SYS_CTRL}    0x01
    Clock Frequency Should Be    SystemClockFrequency    ${XOSC_HZ}

C27 Pll Prim Change Reaches Sys
    [Tags]    C27
    Prepare Clocks
    Set Pll 125MHz    ${PLL_BASE}
    Write Register    ${CLOCKS_BASE}    ${SYS_CTRL}    0x01
    Clock Frequency Should Be    SystemClockFrequency    125000000
    Write Register    ${PLL_BASE}    0x0c    0x52000
    Clock Frequency Should Be    SystemClockFrequency    150000000

C28 Xosc Stop Starts Resus
    [Tags]    C28
    Prepare Clocks
    Enable XOSC
    Write Register    ${CLOCKS_BASE}    ${SYS_CTRL}    0x60
    Write Register    ${CLOCKS_BASE}    ${SYS_CTRL}    0x61
    Write Register    ${CLOCKS_BASE}    ${RESUS_CTRL}    0x1ff
    Disable XOSC
    Register Should Be    ${CLOCKS_BASE}    ${RESUS_STATUS}    1

C29 Rosc Div Recalculates Frequency
    [Tags]    C29
    Prepare Clocks
    ${before}=    Clock Frequency Is    ReferenceClockFrequency
    Write Register    ${ROSC_BASE}    0x10    0xaa8
    ${after}=    Clock Frequency Is    ReferenceClockFrequency
    Should Be True    int("${after}", 0) > int("${before}", 0) * 1.9 and int("${after}", 0) < int("${before}", 0) * 2.1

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
    Clock Frequency Should Be    SystemClockFrequency    0

C47 Pll Change In One Write Does Not Start Resus
    [Tags]    C47
    # REFDIV = 0 and BYPASS = 1 in one write: the PLL runs before and after it
    Prepare Clocks
    Set Pll 125MHz    ${PLL_BASE}
    Write Register    ${CLOCKS_BASE}    ${SYS_CTRL}    0x01
    Write Register    ${CLOCKS_BASE}    ${RESUS_CTRL}    0x1ff
    Write Register    ${PLL_BASE}    0x00    0x100
    Register Should Be    ${CLOCKS_BASE}    ${RESUS_STATUS}    0
    Clock Frequency Should Be    SystemClockFrequency    ${XOSC_HZ}

C28 Disabled Xosc Gives No Clock
    [Tags]    C28
    Prepare Clocks
    Write Register    ${CLOCKS_BASE}    ${SYS_CTRL}    0x61
    Clock Frequency Should Be    SystemClockFrequency    0
    Enable XOSC
    Clock Frequency Should Be    SystemClockFrequency    ${XOSC_HZ}
    Disable XOSC
    Clock Frequency Should Be    SystemClockFrequency    0

C30 Count Resets To Zero
    [Tags]    C30
    Prepare Clocks
    Register Should Be    ${XOSC_BASE}    0x1c    0
    Register Should Be    ${ROSC_BASE}    0x20    0

C30 Xosc Count Reads One While Running
    [Tags]    C30
    Prepare Clocks
    Write Register    ${XOSC_BASE}    0x1c    100
    Register Should Be    ${XOSC_BASE}    0x1c    1

C31 Xosc Badwrite Clears Only On Writing One
    [Tags]    C31
    Prepare Clocks
    Write Register    ${XOSC_BASE}    0x00    0x123aa0
    Write Register    ${XOSC_BASE}    0x04    0
    Register Bits Should Be    ${XOSC_BASE}    0x04    0x1000000    0x1000000

C31 Rosc Badwrite Clears Only On Writing One
    [Tags]    C31
    Prepare Clocks
    Write Register    ${ROSC_BASE}    0x00    0x123aa0
    Write Register    ${ROSC_BASE}    0x18    0
    Register Bits Should Be    ${ROSC_BASE}    0x18    0x1000000    0x1000000

C32 Invalid Enable Code Enables Xosc
    [Tags]    C32
    Prepare Clocks
    Write Register    ${XOSC_BASE}    0x00    0x123aa0
    Register Bits Should Be    ${XOSC_BASE}    0x04    0x01001000    0x01001000

C32 Invalid Enable Code Enables Rosc
    [Tags]    C32
    Prepare Clocks
    # ROSC runs after reset, stop it first
    Disable ROSC
    Write Register    ${ROSC_BASE}    0x00    0x123aa0
    Register Bits Should Be    ${ROSC_BASE}    0x18    0x01001000    0x01001000

C33 Invalid Dormant Sets Badwrite
    [Tags]    C33
    Prepare Clocks
    Write Register    ${XOSC_BASE}    0x08    0x1234
    Badwrite Should Be    ${XOSC_BASE}    0x04    0x01000000

C35 Rosc Freq Range Scales Frequency
    [Tags]    C35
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

C36 Rosc Div Outside Range Gives 31
    [Tags]    C36
    Prepare Clocks
    # The FREQA writes recalculate the frequency, so that C29 does not hide this bug
    Write Register    ${ROSC_BASE}    0x10    0xaa0
    Write Register    ${ROSC_BASE}    0x04    0x96960000
    ${low}=    Execute Command    sysbus.rosc Frequency
    Write Register    ${ROSC_BASE}    0x10    0xac8
    Write Register    ${ROSC_BASE}    0x04    0x96960000
    ${div31}=    Execute Command    sysbus.rosc Frequency
    # LOW / 31 against LOW / 32
    Should Be True    1.03 < int("${div31.strip()}", 0) / int("${low.strip()}", 0) < 1.035

C37 Rosc Drive Strength Is Popcount
    [Tags]    C37
    Prepare Clocks
    Write Register    ${ROSC_BASE}    0x04    0x96960001
    ${first}=    Execute Command    sysbus.rosc Frequency
    Write Register    ${ROSC_BASE}    0x04    0x96960002
    ${second}=    Execute Command    sysbus.rosc Frequency
    Should Be Equal As Integers    ${first.strip()}    ${second.strip()}

C38 Rosc Status Stable And Div Running Only When On
    [Tags]    C38
    Prepare Clocks
    Register Should Be    ${ROSC_BASE}    0x18    0x81011000
    Write Register    ${ROSC_BASE}    0x18    0x01000000
    Write Register    ${ROSC_BASE}    0x00    0xd1efa4
    Register Should Be    ${ROSC_BASE}    0x18    0

C39 Resus Irq Reaches Both Cores
    [Tags]    C39
    Prepare Clocks
    Write Register    ${CLOCKS_BASE}    ${INTE}    1
    Write Register    ${CLOCKS_BASE}    ${RESUS_CTRL}    0x11ff
    Nvic Pending Bit Should Be    1    ${CLOCKS_IRQ}    1

C40 Adc Keeps Converting After Frequency Change
    [Tags]    C40
    Prepare Clocks
    Set Pll 48MHz    ${PLLUSB_BASE}
    Write Register    ${CLOCKS_BASE}    ${ADC_CTRL}    0x800
    Write Register    ${ADC_BASE}    0x00    0x09
    Write Register    ${ADC_BASE}    0x08    0x01
    Execute Command    emulation RunFor "0.05"
    ${before}=    Execute Command    sysbus ReadDoubleWord 0x4004c008
    ${before_level}=    Evaluate    (int("${before.strip()}", 0) >> 16) & 0xf
    Should Be True    ${before_level} > 0
    # drain the FIFO, then the level must rise again after the frequency change
    FOR    ${i}    IN RANGE    8
        Execute Command    sysbus ReadDoubleWord 0x4004c00c
    END
    Write Register    ${CLOCKS_BASE}    ${ADC_DIV}    0x200
    Execute Command    emulation RunFor "0.05"
    ${after}=    Execute Command    sysbus ReadDoubleWord 0x4004c008
    ${after_level}=    Evaluate    (int("${after.strip()}", 0) >> 16) & 0xf
    Should Be True    ${after_level} > 0

C40 Adc Pauses At Zero Frequency And Resumes
    [Tags]    C40
    Prepare Clocks
    Set Pll 48MHz    ${PLLUSB_BASE}
    Write Register    ${CLOCKS_BASE}    ${ADC_CTRL}    0x800
    Write Register    ${ADC_BASE}    0x00    0x09
    Write Register    ${ADC_BASE}    0x08    0x01
    Execute Command    emulation RunFor "0.05"
    ${before}=    Execute Command    sysbus ReadDoubleWord 0x4004c008
    ${before_level}=    Evaluate    (int("${before.strip()}", 0) >> 16) & 0xf
    Should Be True    ${before_level} > 0
    # drain the FIFO, then clk_adc to 0 (PLL USB FBDIV_INT = 0) must pause it
    FOR    ${i}    IN RANGE    8
        Execute Command    sysbus ReadDoubleWord 0x4004c00c
    END
    Write Register    ${PLLUSB_BASE}    0x08    0
    Write Register    ${PLLUSB_BASE}    0x04    0x04
    Write Register    ${CLOCKS_BASE}    ${ADC_CTRL}    0x800
    Execute Command    emulation RunFor "0.05"
    ${paused}=    Execute Command    sysbus ReadDoubleWord 0x4004c008
    ${paused_level}=    Evaluate    (int("${paused.strip()}", 0) >> 16) & 0xf
    Should Be Equal As Integers    ${paused_level}    0
    # restoring the frequency must resume conversions
    Write Register    ${PLLUSB_BASE}    0x08    100
    Write Register    ${PLLUSB_BASE}    0x04    0x04
    Write Register    ${CLOCKS_BASE}    ${ADC_CTRL}    0x800
    Execute Command    emulation RunFor "0.05"
    ${after}=    Execute Command    sysbus ReadDoubleWord 0x4004c008
    ${after_level}=    Evaluate    (int("${after.strip()}", 0) >> 16) & 0xf
    Should Be True    ${after_level} > 0

C41 Watchdog Pauses When Ref Is Stopped And Resumes
    [Tags]    C41
    Prepare Clocks
    # TICK: ENABLE, CYCLES = 12
    Write Register    ${WATCHDOG_BASE}    0x2c    0x20c
    Write Register    ${WATCHDOG_BASE}    0x04    0x100000
    Write Register    ${WATCHDOG_BASE}    0x00    0x40000000
    Execute Command    emulation RunFor "0.001"
    ${running}=    Watchdog Time
    Should Be True    0 < ${running} < 0x100000
    # clk_ref from PLL USB, which is off. The TICK write makes the watchdog read clk_ref.
    Write Register    ${CLOCKS_BASE}    ${REF_CTRL}    1
    Clock Frequency Should Be    ReferenceClockFrequency    0
    Write Register    ${WATCHDOG_BASE}    0x2c    0x20c
    ${stopped}=    Watchdog Time
    Execute Command    emulation RunFor "0.001"
    ${still_stopped}=    Watchdog Time
    Should Be Equal As Integers    ${still_stopped}    ${stopped}
    Write Register    ${CLOCKS_BASE}    ${REF_CTRL}    0
    Write Register    ${WATCHDOG_BASE}    0x2c    0x20c
    Execute Command    emulation RunFor "0.001"
    ${resumed}=    Watchdog Time
    Should Be True    0 < ${resumed} < ${stopped}

C42 Adc With Divider 10 Survives Frequency Change
    [Tags]    C42
    Adc With Divider Should Survive Frequency Change    0xa00

C42 Adc With Divider 95 Survives Frequency Change
    [Tags]    C42
    Adc With Divider Should Survive Frequency Change    0x5f00

C42 Adc With Divider 256 Survives Frequency Change
    [Tags]    C42
    Adc With Divider Should Survive Frequency Change    0x10000

C42 Adc Is Not Faster Than 96 Cycles
    [Tags]    C42
    Prepare Clocks
    Start Adc With Divider    0x5f00
    # DIV=95 has an effective period of 192 cycles (Q2): two samples finish in 480 cycles.
    Execute Command    emulation RunFor "0.00001"
    ${level}=    Adc Fifo Level
    Should Be Equal As Integers    ${level}    2

C41 Watchdog Follows Ref Without Tick Write
    [Tags]    C41
    Prepare Clocks
    Write Register    ${WATCHDOG_BASE}    0x2c    0x20c
    Write Register    ${WATCHDOG_BASE}    0x04    0x100000
    Write Register    ${WATCHDOG_BASE}    0x00    0x40000000
    Write Register    ${CLOCKS_BASE}    ${REF_CTRL}    1
    ${stopped}=    Watchdog Time
    Execute Command    emulation RunFor "0.001"
    ${still_stopped}=    Watchdog Time
    Should Be Equal As Integers    ${still_stopped}    ${stopped}
    Write Register    ${CLOCKS_BASE}    ${REF_CTRL}    0
    Execute Command    emulation RunFor "0.001"
    ${resumed}=    Watchdog Time
    Should Be True    0 < ${resumed} < ${stopped}

C43 Reserved Src Of Ref Gives No Clock
    [Tags]    C43
    Prepare Clocks
    Write Register    ${CLOCKS_BASE}    ${REF_CTRL}    3
    Clock Frequency Should Be    ReferenceClockFrequency    0
    Clock Frequency Should Be    SystemClockFrequency    0
    Write Register    ${CLOCKS_BASE}    ${REF_CTRL}    0
    Clock Frequency Should Be    ReferenceClockFrequency    ${ROSC_HZ}

C44 Gpout Follows Source That Stops And Starts
    [Tags]    C44
    Prepare Clocks
    Enable XOSC
    Select Pin Function    21    8
    # GPOUT0 from clk_usb, which is disabled
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_CTRL}    0x8e0
    Start Pin Change Count    21
    Execute Command    emulation RunFor "0.0001"
    Pin Change Count Is    0
    Write Register    ${CLOCKS_BASE}    ${USB_CTRL}    0x860
    Execute Command    emulation RunFor "0.0001"
    ${count}=    Execute Command    python "print(len(levels))"
    Should Be True    int("${count.strip()}") > 0
    Write Register    ${CLOCKS_BASE}    ${USB_CTRL}    0
    Clear Pin Change Count
    Execute Command    emulation RunFor "0.0001"
    Pin Change Count Is    0

C44 Gpout Kill And Reset Stop Output
    [Tags]    C44
    Prepare Clocks
    Enable XOSC
    Select Pin Function    21    8
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_CTRL}    0x8a0
    Start Pin Change Count    21
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_CTRL}    0xca0
    Execute Command    emulation RunFor "0.0001"
    Pin Change Count Is    0
    Write Register    ${CLOCKS_BASE}    ${GPOUT0_CTRL}    0x8a0
    Reset Clocks
    Clear Pin Change Count
    Execute Command    emulation RunFor "0.0001"
    Pin Change Count Is    0

C45 Reserved Bits Of Ctrl And Div Read Zero
    [Tags]    C45
    [Template]    Register Keeps Only
    ${GPOUT0_CTRL}    0x131de0
    ${GPOUT0_DIV}     0xffffffff
    ${REF_CTRL}       0x63
    ${REF_DIV}        0x300
    ${SYS_CTRL}       0xe1
    ${SYS_DIV}        0xffffffff
    ${PERI_CTRL}      0xce0
    ${USB_CTRL}       0x130ce0
    ${USB_DIV}        0x300
    ${ADC_CTRL}       0x130ce0
    ${ADC_DIV}        0x300
    ${RTC_CTRL}       0x130ce0
    ${RTC_DIV}        0xffffffff

C46 Fc0 Status Is Zero Without Measurement
    [Tags]    C46
    Prepare Clocks
    Write Register    ${CLOCKS_BASE}    ${FC0_MIN}    1000
    Register Should Be    ${CLOCKS_BASE}    ${FC0_STATUS}    0

Timer Stands Still Without Tick
    Prepare Clocks
    # clk_ref from XOSC, tick generator of the watchdog disabled
    Enable XOSC
    Write Register    ${CLOCKS_BASE}    ${REF_CTRL}    2
    ${before}=    Read Register    ${TIMER_BASE}    0x28
    Execute Command    emulation RunFor "0.001"
    ${after}=    Read Register    ${TIMER_BASE}    0x28
    Should Be Equal As Integers    ${before}    ${after}

Timer Follows Watchdog Tick Cycles
    Prepare Clocks
    Enable XOSC
    Write Register    ${CLOCKS_BASE}    ${REF_CTRL}    2
    # tick: ENABLE, CYCLES = 12, so 12 MHz / 12 = 1 MHz
    Write Register    ${WATCHDOG_BASE}    0x2c    0x20c
    ${before}=    Read Register    ${TIMER_BASE}    0x28
    Execute Command    emulation RunFor "0.001"
    ${after}=    Read Register    ${TIMER_BASE}    0x28
    Should Be True    800 < int("${after}", 0) - int("${before}", 0) < 1200
    # CYCLES = 24: half the rate
    Write Register    ${WATCHDOG_BASE}    0x2c    0x218
    ${before}=    Read Register    ${TIMER_BASE}    0x28
    Execute Command    emulation RunFor "0.001"
    ${after}=    Read Register    ${TIMER_BASE}    0x28
    Should Be True    300 < int("${after}", 0) - int("${before}", 0) < 700

Resus By Stopped Pll Until Source Is Changed
    Prepare Clocks
    Set Pll 125MHz    ${PLL_BASE}
    Write Register    ${CLOCKS_BASE}    ${SYS_CTRL}    1
    Write Register    ${CLOCKS_BASE}    ${INTE}    1
    Write Register    ${CLOCKS_BASE}    ${RESUS_CTRL}    0x1ff
    Register Should Be    ${CLOCKS_BASE}    ${RESUS_STATUS}    0
    Write Register    ${PLL_BASE}    0x04    0x2d
    Register Should Be    ${CLOCKS_BASE}    ${RESUS_STATUS}    1
    Register Should Be    ${CLOCKS_BASE}    ${SYS_SELECTED}    1
    Clock Frequency Should Be    SystemClockFrequency    ${ROSC_HZ}
    Nvic Frequency Should Be    1    ${ROSC_HZ}
    Clocks IRQ Should Be    True
    # CLEAR with the PLL still off starts resus again
    Write Register    ${CLOCKS_BASE}    ${RESUS_CTRL}    0x101ff
    Register Should Be    ${CLOCKS_BASE}    ${RESUS_STATUS}    1
    Write Register    ${CLOCKS_BASE}    ${SYS_CTRL}    0
    Write Register    ${CLOCKS_BASE}    ${RESUS_CTRL}    0x101ff
    Register Should Be    ${CLOCKS_BASE}    ${RESUS_STATUS}    0
    Clocks IRQ Should Be    False

C49 Timer Alarm Fires Once When Tick Changes
    [Tags]    C49
    Prepare Clocks
    Enable XOSC
    Write Register    ${CLOCKS_BASE}    ${REF_CTRL}    2
    Write Register    ${WATCHDOG_BASE}    0x2c    0x20c
    Timer Alarm Should Fire Once    timer    ${TIMER_BASE}    0x34    ${WATCHDOG_BASE}    0x2c    0x218

C50 Timer Reset Keeps Its Tick
    [Tags]    C50
    Prepare Clocks
    Enable XOSC
    Write Register    ${CLOCKS_BASE}    ${REF_CTRL}    2
    Write Register    ${WATCHDOG_BASE}    0x2c    0x20c
    Timer Reset Should Restart Count    timer    ${TIMER_BASE}

C51 Machine Reset Clears Tick
    [Tags]    C51
    Prepare Clocks
    Register Should Be    ${WATCHDOG_BASE}    0x2c    0x200
    Enable XOSC
    Write Register    ${CLOCKS_BASE}    ${REF_CTRL}    2
    Write Register    ${WATCHDOG_BASE}    0x2c    0x20c
    Execute Command    emulation RunFor "0.001"
    Execute Command    machine Reset
    Execute Command    cpu0 IsHalted true
    Execute Command    cpu1 IsHalted true
    Register Should Be    ${WATCHDOG_BASE}    0x2c    0x200
    Execute Command    emulation RunFor "0.001"
    Register Should Be    ${TIMER_BASE}    0x28    0

C52 Badwrite Is Cleared Through Aliases
    [Tags]    C52
    Prepare Clocks
    Make Rosc Valid    0x18
    Aliases Should Clear Badwrite Only When They Name It    ${ROSC_BASE}    0x18    0xfabfa4
    Aliases Should Clear Badwrite Only When They Name It    ${XOSC_BASE}    0x04    0xfabaa0

C53 Rosc Badwrite Sources
    [Tags]    C53
    Prepare Clocks
    Rosc Should Report Badwrite    0x18

C61 Resus Needs Enable
    [Tags]    C61
    Prepare Clocks
    Resus Should Follow Enable And Frce

C63 Badwrite Needs A Valid Value First
    [Tags]    C63
    Prepare Clocks
    Badwrite Should Need A Valid Value First    0x18

C64 Invalid Values Read Back
    [Tags]    C64
    Prepare Clocks
    Invalid Values Should Read Back    0x18

C55 Gpin Stops With Gpio Reset
    [Tags]    C55
    Prepare Clocks
    Gpin Stops With Gpio Reset    8

C56 Rosc Count Runs At Rosc Frequency
    [Tags]    C56
    Prepare Clocks
    # DIV = 1 gives about 100 MHz: 200 cycles take 2 us
    Write Register    ${ROSC_BASE}    0x10    0xaa1
    Write Register    ${ROSC_BASE}    0x20    200
    Execute Command    emulation RunFor "0.00001"
    Register Should Be    ${ROSC_BASE}    0x20    0

Reset Value Of Every Register
    Prepare Clocks
    All Registers Should Have Reset Values

Reserved Bits Of Every Register And Reset
    # BITS of clocks.h
    Prepare Clocks
    Registers Should Keep Only
    ...    0x00    0x00131de0      0x04    0xffffffff      0x0c    0x00131de0
    ...    0x10    0xffffffff      0x18    0x00131de0      0x1c    0xffffffff
    ...    0x24    0x00131de0      0x28    0xffffffff      0x30    0x00000063
    ...    0x34    0x00000300      0x3c    0x000000e1      0x40    0xffffffff
    ...    0x48    0x00000ce0      0x54    0x00130ce0      0x58    0x00000300
    ...    0x60    0x00130ce0      0x64    0x00000300      0x6c    0x00130ce0
    ...    0x70    0xffffffff      0x78    0x000111ff      0x80    0x000fffff
    ...    0x84    0x01ffffff      0x88    0x01ffffff      0x8c    0x00000007
    ...    0x90    0x0000000f      0x94    0x000000ff      0xa0    0xffffffff
    ...    0xa4    0x00007fff      0xa8    0xffffffff      0xac    0x00007fff
    ...    0xbc    0x00000001      0xc0    0x00000001
    Execute Command    sysbus.clocks Reset
    All Registers Should Have Reset Values
    Clocks IRQ Should Be    False

Every Aux Source Of Every Clock
    Prepare Clocks
    Start All Sources    8
    # ref 6 MHz, sys 25 MHz, usb 4 MHz, adc 5 MHz, rtc 3.5 MHz
    Configure Clocks For Sources
    Aux Sources Should Give    GpoutClockFrequency 0    0x00    0x800    4
    ...    125000000    10000000    7000000    48000000    ${ROSC_HZ}    12000000    25000000    4000000    5000000    3500000    6000000
    Aux Sources Should Give    GpoutClockFrequency 1    0x0c    0x800    4
    ...    125000000    10000000    7000000    48000000    ${ROSC_HZ}    12000000    25000000    4000000    5000000    3500000    6000000
    Aux Sources Should Give    GpoutClockFrequency 2    0x18    0x800    4
    ...    125000000    10000000    7000000    48000000    ${ROSC_HZ}    12000000    25000000    4000000    5000000    3500000    6000000
    Aux Sources Should Give    GpoutClockFrequency 3    0x24    0x800    4
    ...    125000000    10000000    7000000    48000000    ${ROSC_HZ}    12000000    25000000    4000000    5000000    3500000    6000000
    Aux Sources Should Give    PeripheralClockFrequency    ${PERI_CTRL}    0x800    3
    ...    25000000    125000000    48000000    ${ROSC_HZ}    12000000    10000000    7000000
    Set Dividers To One
    Aux Sources Should Give    UsbClockFrequency    ${USB_CTRL}    0x800    3
    ...    48000000    125000000    ${ROSC_HZ}    12000000    10000000    7000000
    Aux Sources Should Give    AdcClockFrequency    ${ADC_CTRL}    0x800    3
    ...    48000000    125000000    ${ROSC_HZ}    12000000    10000000    7000000
    Aux Sources Should Give    RtcClockFrequency    ${RTC_CTRL}    0x800    3
    ...    48000000    125000000    ${ROSC_HZ}    12000000    10000000    7000000
    Aux Sources Should Give    ReferenceClockFrequency    ${REF_CTRL}    1    2
    ...    48000000    10000000    7000000
    Write Register    ${CLOCKS_BASE}    ${SYS_DIV}    ${DIV_ONE}
    Aux Sources Should Give    SystemClockFrequency    ${SYS_CTRL}    1    3
    ...    125000000    48000000    ${ROSC_HZ}    12000000    10000000    7000000

Fc0 Of Every Source
    Prepare Clocks
    Start All Sources    8
    Configure Clocks For Sources
    Write Register    ${CLOCKS_BASE}    ${PERI_CTRL}    0x840
    Fc0 Sources Should Give    0    125000000    48000000    ${ROSC_HZ}    ${ROSC_HZ}    12000000    10000000    7000000
    ...    6000000    25000000    48000000    4000000    5000000    3500000    0

Every Divider
    # clk_xosc through every divider: integer, fraction and 0
    Prepare Clocks
    Enable XOSC
    Dividers Should Give    GpoutClockFrequency 0    0x00    0x8a0    0x04
    ...    0x300    4000000    0x280    4800000    0    183
    Dividers Should Give    GpoutClockFrequency 1    0x0c    0x8a0    0x10
    ...    0x300    4000000    0x280    4800000    0    183
    Dividers Should Give    GpoutClockFrequency 2    0x18    0x8a0    0x1c
    ...    0x300    4000000    0x280    4800000    0    183
    Dividers Should Give    GpoutClockFrequency 3    0x24    0x8a0    0x28
    ...    0x300    4000000    0x280    4800000    0    183
    Dividers Should Give    SystemClockFrequency    ${SYS_CTRL}    0x61    ${SYS_DIV}
    ...    0x300    4000000    0x280    4800000    0    183
    Dividers Should Give    RtcClockFrequency    ${RTC_CTRL}    0x860    ${RTC_DIV}
    ...    0x300    4000000    0x280    4800000    0    183
    Dividers Should Give    ReferenceClockFrequency    ${REF_CTRL}    2    ${REF_DIV}    0x300    4000000    0    183
    Dividers Should Give    UsbClockFrequency    ${USB_CTRL}    0x860    ${USB_DIV}    0x300    4000000    0    183
    Dividers Should Give    AdcClockFrequency    ${ADC_CTRL}    0x860    ${ADC_DIV}    0x300    4000000    0    183

Pll Change Reaches Every Clock
    Prepare Clocks
    Set Pll 125MHz    ${PLL_BASE}
    Set Pll 48MHz    ${PLLUSB_BASE}
    # ref, usb, adc, rtc and gpout1 on PLL USB; sys and gpout0 on PLL SYS; peri on sys
    Registers Are Written    0x30    0x01    0x3c    0x01    0x48    0x800    0x54    0x800    0x60    0x800    0x6c    0x800    0x00    0x800    0x0c    0x860
    # POSTDIV2 * 2 and FBDIV / 2 halve the outputs
    Write Register    ${PLL_BASE}    0x0c    0x64000
    Write Register    ${PLLUSB_BASE}    0x08    50
    Clocks Should Run At    62500000    SystemClockFrequency    PeripheralClockFrequency    GpoutClockFrequency 0
    Clocks Should Run At    24000000    ReferenceClockFrequency    UsbClockFrequency    AdcClockFrequency    RtcClockFrequency    GpoutClockFrequency 1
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

C57 Tick Enable Stops Watchdog And Timer
    [Tags]    C57
    Prepare Clocks
    Enable XOSC
    Write Register    ${CLOCKS_BASE}    ${REF_CTRL}    2
    Write Register    ${WATCHDOG_BASE}    0x04    0x100000
    Write Register    ${WATCHDOG_BASE}    0x00    0x40000000
    # CYCLES = 12 without ENABLE
    Write Register    ${WATCHDOG_BASE}    0x2c    0x00c
    Execute Command    emulation RunFor "0.001"
    ${time}=    Watchdog Time
    Should Be Equal As Integers    ${time}    0x100000
    Register Should Be    ${TIMER_BASE}    0x28    0
    # with ENABLE: two counts per tick of 1 us (RP2040-E1)
    Write Register    ${WATCHDOG_BASE}    0x2c    0x20c
    Execute Command    emulation RunFor "0.001"
    ${time}=    Watchdog Time
    Should Be True    1800 < 0x100000 - ${time} < 2200
    Write Register    ${WATCHDOG_BASE}    0x2c    0x00c
    ${stopped}=    Watchdog Time
    Execute Command    emulation RunFor "0.001"
    ${time}=    Watchdog Time
    Should Be Equal As Integers    ${time}    ${stopped}

C57 Tick Running Shows Tick Generator
    [Tags]    C57
    # the watchdog itself stays disabled
    Prepare Clocks
    Enable XOSC
    Write Register    ${CLOCKS_BASE}    ${REF_CTRL}    2
    Write Register    ${WATCHDOG_BASE}    0x2c    0x00c
    Register Bits Should Be    ${WATCHDOG_BASE}    0x2c    0x400    0
    Write Register    ${WATCHDOG_BASE}    0x2c    0x20c
    Register Bits Should Be    ${WATCHDOG_BASE}    0x2c    0x400    0x400
    Disable XOSC
    Register Bits Should Be    ${WATCHDOG_BASE}    0x2c    0x400    0
