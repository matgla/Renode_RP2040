*** Settings ***
Resource        gpio_common.resource
Resource        ../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Setup      Prepare GPIO
Test Teardown   Execute Command    Clear
Test Timeout    120 seconds

*** Variables ***
${SETUP}            gpio_rp2040_unit_tests.resc
${GPIO_BASE}        0x40014000
${PADS_BASE}        0x4001c000
${QSPI_PADS_BASE}   0x40020000
${QSPI_GPIO_BASE}   0x40018000
${CLOCKS_BASE}      0x40008000
${PERI_CTRL}        0x48

${INTR0}            0xF0
${PROC0_INTE0}      0x100
${PROC0_INTF0}      0x110
${PROC0_INTS0}      0x120
${PROC1_INTE0}      0x130
${PROC1_INTF0}      0x140
${PROC1_INTS0}      0x150
${DORMANT_INTF0}    0x170
${DORMANT_INTS0}    0x180
${QSPI_INTR}        0x30
${QSPI_PROC0_INTE}  0x34
${QSPI_PROC1_INTE}  0x40
${QSPI_IRQ}         14
${SIO_GPIO_OE}      0x20
${OUTOVER_LOW}      0x200
${OEOVER_ENABLE}     0x3000

# FUNCSEL = SIO with an override, and STATUS of the pin. RP2040 is not measured: bits 24 and 26
# (IRQFROMPAD, IRQTOPROC) are assumed to follow the level, as bit 26 does on RP2350.
${SIO_OEOVER_DISABLE}     0x2005
${STATUS_OEOVER_DISABLE}  0x1300
${SIO_OUTOVER_INVERT}     0x105
${STATUS_OUTOVER_INVERT}  0x050A3200

${PAD_COUNT}       30
${PAD0_RESET}       0x56
${PAD0_WRITE_EXPECTED}  0xFF
${SWCLK_PAD}       0x7C
${SWD_PAD}         0x80
${SWCLK_RESET}      0xDA
${SWD_RESET}        0x5A
${FUNC_SPI}         0x1

*** Test Cases ***

FUNCSEL Resets To NULL
    Shared Funcsel Resets To Null

SPI0 Function Lands On The Datasheet Pins
    [Documentation]    GPIO18 is SPI0 SCK and GPIO19 is SPI0 TX. Sending 0x00 toggles only the clock, so only the
    ...                pin looped back from SCK (GPIO5) may see a rising edge, the one from TX (GPIO4) stays low.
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
        ${edges}=    Set Variable If    ${outover} < 2    ${GPIO5_EDGE_LOW}    0
        GPIO Register Bits Should Be    ${INTR0}    ${GPIO5_EDGE_LOW}    ${edges}
    END

INTR Shows Raw Events And Clears Only Edges
    Shared Intr Shows Raw Events And Clears Only Edges

PROC1 Interrupt Registers Are At Datasheet Offsets
    Shared Proc1 Interrupt Registers Are At Datasheet Offsets

INTF Forces An Interrupt
    Shared Intf Forces An Interrupt

Level Interrupt Stays Asserted While The Level Holds
    Shared Level Interrupt Stays Asserted While The Level Holds

QSPI Pad Pulls Belong To Their Own Pin
    # SCLK, SD0-SD3, SS. Bit 2 is PDE, bit 3 is PUE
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

Pulls Do Not Change A Driven Output
    Shared Pulls Do Not Change A Driven Output

Pulls Do Not Change A Level Forced By OUTOVER
    Shared Pulls Do Not Change A Level Forced By Outover

Released Output Follows Its Pull
    Shared Released Output Follows Its Pull

Released Output Without Pulls Keeps Its Level
    Shared Released Output Without Pulls Keeps Its Level

Released Output Keeps The Level Of A Device
    Shared Released Output Keeps The Level Of A Device

G1 Pad Reset Values
    [Tags]    G1
    Repro G1 Pad Reset Values

G2 SWCLK And SWD Reset Values
    [Tags]    G2
    Repro G2 Swclk Swd Reset Values

G3 QSPI Pad Reset Values
    [Tags]    G3
    Repro G3 Qspi Pad Reset Values

G3 QSPI Pad Reset Survives Machine Reset
    [Tags]    G3
    Repro G3 Qspi Pad Reset Survives Machine Reset

G4 STATUS After Reset
    [Tags]    G4
    Repro G4 Status After Reset

G4 STATUS With Output Disabled By OEOVER
    [Tags]    G4
    Repro G4 Status With Output Disabled By Oeover

G4 STATUS With Inverted Output
    [Tags]    G4
    Repro G4 Status With Inverted Output

G5 CLEAR Alias Clears Only The Named Edge
    [Tags]    G5
    Repro G5 Alias Clears Only The Named Edge    0x3000

G5 XOR Alias Clears Only The Named Edge
    [Tags]    G5
    Repro G5 Alias Clears Only The Named Edge    0x1000

G5 SET Alias Keeps The Named Edge
    [Tags]    G5
    Repro G5 Set Alias Keeps The Named Edge

G6 Both Pulls Keep The Level
    [Tags]    G6
    Repro G6 Both Pulls Keep The Level

G6 Both Pulls Keep A High Level
    [Tags]    G6
    Repro G6 Both Pulls Keep A High Level

G7 Pull Transition Is Applied
    [Tags]    G7
    Repro G7 Pull Transition Is Applied

G8 Release Pin Follows Its Pulls
    [Tags]    G8
    Repro G8 Release Pin Follows Its Pulls

G9 Interrupt Register Aliases Are Atomic
    [Tags]    G9
    Repro G9 Interrupt Register Aliases Are Atomic

Step 3 Control Aliases Are Atomic
    Repro Step 3 Control Aliases Are Atomic

Step 3 Pad Metadata Does Not Apply Pulls
    Repro Step 3 Pad Metadata Does Not Apply Pulls

Step 3 Od Pin Is Watched And Does Not Latch Raw Edges
    Repro Step 3 Od Pin Is Watched And Does Not Latch Raw Edges

Step 3 Null Function Does Not Drive After Reset
    Repro Step 3 Null Function Does Not Drive After Reset

Step 3 Pio Edge Is Latched When Inte Was Enabled During The Batch
    Repro Step 3 Pio Edge Is Latched When Inte Was Enabled During The Batch

Step 3 Reset Does Not Latch Qspi Pull Up Edge
    Write Register    ${QSPI_GPIO_BASE}    ${QSPI_INTR}    0xFFFFFFFF
    Execute Command    machine Reset
    Execute Command    sysbus.resets ReleaseAll
    ${value}=    Read Register    ${QSPI_GPIO_BASE}    ${QSPI_INTR}
    ${bits}=    Evaluate    int("${value}", 0) & 0x80
    Should Be Equal As Integers    ${bits}    0

G10 Input Enable Has Effect
    [Tags]    G10
    Repro G10 Input Enable Has Effect

G11 Input Override Has Effect
    [Tags]    G11
    Repro G11 Input Override Has Effect

G11 Input Override Forces High
    [Tags]    G11
    Repro G11 Input Override Forces High

INOVER Does Not Change INTR
    Shared Input Override Does Not Change Intr

G12 IRQ Override Changes INTR
    [Tags]    G12
    Repro G12 IRQ Override Changes Intr

G12 IRQ Override Forces An Interrupt
    [Tags]    G12
    Repro G12 IRQ Override Forces An Interrupt

G13 Dormant Wake Interrupt Status
    [Tags]    G13
    Repro G13 Dormant Wake Interrupt Status

G15 QSPI Interrupt Reaches Core 0
    [Tags]    G15
    Repro G15 Qspi Interrupt Reaches Its Core    0    ${QSPI_PROC0_INTE}

G15 QSPI Interrupt Reaches Core 1
    [Tags]    G15
    Repro G15 Qspi Interrupt Reaches Its Core    1    ${QSPI_PROC1_INTE}

Output Path Of All Settings
    Table Should Match    gpio_output_table    512

Input And Interrupt Path Of All Settings
    Table Should Match    gpio_input_table    128

Edges Of All Changes Of The Input Path
    Table Should Match    gpio_edge_table    768

All Changes Of The Pulls
    Table Should Match    gpio_pull_table    64

Output Takes A Pin Over From A Device
    Table Should Match    gpio_output_over_device    2

PIO Edges Are Latched While INTE Changes
    Table Should Match    gpio_pio_race    302

PIO Sees An Inverted Pin Of Another Block In The Right Cycle
    Table Should Match    gpio_pio_reads_inverted_pin    16

Reset Restores All Registers And Levels
    Table Reset Restores All Registers And Levels

Snapshot Keeps All Stages Of The Pins
    Table Keeps State Over Snapshot
