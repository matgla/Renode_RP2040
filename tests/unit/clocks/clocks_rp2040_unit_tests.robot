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
${GPIO_BASE}         0x40014000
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

*** Keywords ***
Prepare Clocks
    Execute Command    include @${CURDIR}/clocks_rp2040_unit_tests.resc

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
    Write Register    ${CLOCKS_BASE}    ${RESUS_CTRL}    0x1000
    Register Should Be    ${CLOCKS_BASE}    ${RESUS_STATUS}    1
    Register Should Be    ${CLOCKS_BASE}    ${INTR}    1
    Register Should Be    ${CLOCKS_BASE}    ${INTS}    1
    Clocks IRQ Should Be    True

Resus Clear Ends Resus
    Prepare Clocks
    Write Register    ${CLOCKS_BASE}    ${RESUS_CTRL}    0x1000
    Register Should Be    ${CLOCKS_BASE}    ${RESUS_STATUS}    1
    Write Register    ${CLOCKS_BASE}    ${RESUS_CTRL}    0x10000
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

Xosc Count Write Reads Back
    Prepare Clocks
    Write Register    ${XOSC_BASE}    0x1c    100
    Register Should Be    ${XOSC_BASE}    0x1c    100
