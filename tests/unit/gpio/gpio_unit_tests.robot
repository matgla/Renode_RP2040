*** Settings ***

Resource        ../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Timeout    120 seconds

*** Variables ***

${INTR0}            0xF0
${PROC0_INTE0}      0x100
${PROC0_INTF0}      0x110
${PROC0_INTS0}      0x120
${PROC1_INTE0}      0x130
${PROC1_INTS0}      0x150
${FUNC_SPI}         0x1
# 4 bits per pin: LEVEL_LOW, LEVEL_HIGH, EDGE_LOW, EDGE_HIGH; GPIO5 is bits 20-23
${GPIO5_LEVEL_HIGH}    0x200000
${GPIO5_EDGE_LOW}      0x400000
${GPIO5_EDGE_HIGH}     0x800000
${GPIO4_EDGE_HIGH}     0x80000

*** Keywords ***

Prepare GPIO
    Execute Command    include @${CURDIR}/gpio_unit_tests.resc

Enable Peri Clock
    # clk_peri from clk_sys, ENABLE (0x40008048)
    Execute Command    sysbus WriteDoubleWord 0x40008048 0x800

GPIO Register Should Be
    [Arguments]    ${offset}    ${expected}
    ${value}=    Execute Command    sysbus.gpio ReadDoubleWord ${offset}
    Should Be Equal As Integers    ${value.strip()}    ${expected}

GPIO Register Bits Should Be
    [Arguments]    ${offset}    ${mask}    ${expected}
    ${value}=    Execute Command    sysbus.gpio ReadDoubleWord ${offset}
    ${bits}=    Evaluate    int(${value.strip()}) & int(${mask})
    Should Be Equal As Integers    ${bits}    ${expected}

GPIO IRQ Should Be
    [Arguments]    ${core}    ${expected}
    ${state}=    Execute Command    sysbus.gpio IRQ${core} IsSet
    Should Contain    ${state}    ${expected}

Drive Pin
    [Arguments]    ${pin}    ${value}
    Execute Command    sysbus.gpio OnGPIO ${pin} ${value}

*** Test Cases ***

FUNCSEL Resets To NULL
    Prepare GPIO
    GPIO Register Should Be    0x04    0x1F
    GPIO Register Should Be    0xEC    0x1F

SPI0 Function Lands On The Datasheet Pins
    [Documentation]    GPIO18 is SPI0 SCK and GPIO19 is SPI0 TX. Sending 0x00 toggles only the clock, so only the
    ...                pin looped back from SCK (GPIO5) may see a rising edge, the one from TX (GPIO4) stays low.
    Prepare GPIO
    Enable Peri Clock
    Execute Command    sysbus.gpio WriteDoubleWord 0x94 ${FUNC_SPI}
    Execute Command    sysbus.gpio WriteDoubleWord 0x9C ${FUNC_SPI}
    Execute Command    sysbus.gpio WriteDoubleWord ${INTR0} 0xFFFFFFFF

    Execute Command    sysbus.spi0 WriteDoubleWord 0x10 0x2
    Execute Command    sysbus.spi0 WriteDoubleWord 0x00 0x7
    Execute Command    sysbus.spi0 WriteDoubleWord 0x04 0x2
    Execute Command    sysbus.spi0 WriteDoubleWord 0x08 0x00
    Execute Command    emulation RunFor "0.001"

    GPIO Register Bits Should Be    ${INTR0}    ${GPIO5_EDGE_HIGH}    ${GPIO5_EDGE_HIGH}
    GPIO Register Bits Should Be    ${INTR0}    ${GPIO4_EDGE_HIGH}    0

SPI0 Transfer Completes With Overridden Clock Pin
    [Documentation]    OUTOVER of GPIO18 (SPI0 SCK): 1 inverts, 2 and 3 force the pin. The transfer does not depend on it.
    FOR    ${outover}    IN    0    1    2    3
        Execute Command    Clear
        Prepare GPIO
        Enable Peri Clock
        ${ctrl}=    Evaluate    hex(${FUNC_SPI} | (${outover} << 8))
        Execute Command    sysbus.gpio WriteDoubleWord 0x94 ${ctrl}
        Execute Command    sysbus.gpio WriteDoubleWord ${INTR0} 0xFFFFFFFF
        # loopback mode, 8 bits
        Execute Command    sysbus.spi0 WriteDoubleWord 0x10 0x2
        Execute Command    sysbus.spi0 WriteDoubleWord 0x00 0x7
        Execute Command    sysbus.spi0 WriteDoubleWord 0x04 0x3
        Execute Command    sysbus.spi0 WriteDoubleWord 0x08 0xA5
        Execute Command    emulation RunFor "0.001"
        ${received}=    Execute Command    sysbus.spi0 ReadDoubleWord 0x08
        Should Be Equal As Integers    ${received.strip()}    0xA5    OUTOVER ${outover}
        # GPIO5 is looped back from SCK, it sees edges only if the pin is not forced
        ${edges}=    Set Variable If    ${outover} < 2    ${GPIO5_EDGE_LOW}    0
        GPIO Register Bits Should Be    ${INTR0}    ${GPIO5_EDGE_LOW}    ${edges}
    END

INTR Shows Raw Events And Clears Only Edges
    Prepare GPIO
    Execute Command    sysbus.gpio WriteDoubleWord ${INTR0} 0xFFFFFFFF
    # every pin is low after reset: LEVEL_LOW reads 1 without any INTE bit set
    GPIO Register Should Be    ${INTR0}    0x11111111

    Drive Pin    5    true
    GPIO Register Bits Should Be    ${INTR0}    0xF00000    0xA00000
    # level bits follow the pin and are not cleared by writing INTR
    Execute Command    sysbus.gpio WriteDoubleWord ${INTR0} 0xFFFFFFFF
    GPIO Register Bits Should Be    ${INTR0}    0xF00000    ${GPIO5_LEVEL_HIGH}

PROC1 Interrupt Registers Are At Datasheet Offsets
    [Documentation]    PROC1_INTE0 is at 0x130 and PROC1_INTS0 at 0x150; enabling an interrupt for core 1 must not
    ...                touch core 0 or clear edges already latched.
    Prepare GPIO
    Drive Pin    5    true
    Execute Command    sysbus.gpio WriteDoubleWord ${PROC1_INTE0} ${GPIO5_EDGE_LOW}
    GPIO Register Should Be    ${PROC1_INTE0}    ${GPIO5_EDGE_LOW}
    GPIO Register Bits Should Be    ${INTR0}    ${GPIO5_EDGE_HIGH}    ${GPIO5_EDGE_HIGH}

    Execute Command    sysbus.gpio WriteDoubleWord ${INTR0} 0xFFFFFFFF
    Drive Pin    5    false
    GPIO Register Should Be    ${PROC1_INTS0}    ${GPIO5_EDGE_LOW}
    GPIO Register Should Be    ${PROC0_INTS0}    0x0
    GPIO IRQ Should Be    1    True
    GPIO IRQ Should Be    0    False

    Execute Command    sysbus.gpio WriteDoubleWord ${INTR0} ${GPIO5_EDGE_LOW}
    GPIO Register Should Be    ${PROC1_INTS0}    0x0
    GPIO IRQ Should Be    1    False

INTF Forces An Interrupt
    Prepare GPIO
    Execute Command    sysbus.gpio WriteDoubleWord ${PROC0_INTF0} ${GPIO5_EDGE_HIGH}
    GPIO Register Should Be    ${PROC0_INTS0}    ${GPIO5_EDGE_HIGH}
    GPIO IRQ Should Be    0    True
    Execute Command    sysbus.gpio WriteDoubleWord ${PROC0_INTF0} 0x0
    GPIO IRQ Should Be    0    False

Level Interrupt Stays Asserted While The Level Holds
    Prepare GPIO
    Execute Command    sysbus.gpio WriteDoubleWord ${PROC0_INTE0} ${GPIO5_LEVEL_HIGH}
    GPIO IRQ Should Be    0    False
    Drive Pin    5    true
    GPIO IRQ Should Be    0    True
    # acknowledging INTR cannot clear a level interrupt
    Execute Command    sysbus.gpio WriteDoubleWord ${INTR0} 0xFFFFFFFF
    GPIO IRQ Should Be    0    True
    Drive Pin    5    false
    GPIO IRQ Should Be    0    False

QSPI Pad Pulls Belong To Their Own Pin
    # SCLK, SD0-SD3, SS. Bit 2 is PDE, bit 3 is PUE
    Prepare GPIO
    @{pads}=    Create List    0x04    0x08    0x0C    0x10    0x14    0x18
    FOR    ${pad}    IN    @{pads}
        Execute Command    sysbus.qspi_pads WriteDoubleWord ${pad} 0x0
    END
    FOR    ${written}    IN    @{pads}
        FOR    ${pulls}    IN    0x4    0x8    0x0
            Execute Command    sysbus.qspi_pads WriteDoubleWord ${written} ${pulls}
            FOR    ${pad}    IN    @{pads}
                ${expected}=    Set Variable If    '${pad}' == '${written}'    ${pulls}    0x0
                ${value}=    Execute Command    sysbus.qspi_pads ReadDoubleWord ${pad}
                ${bits}=    Evaluate    int(${value.strip()}) & 0xC
                Should Be Equal As Integers    ${bits}    ${expected}    pad ${pad} after a write to ${written}
            END
        END
    END
