*** Settings ***
Resource        gpio_common.resource
Resource        ../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Setup      Prepare GPIO
Test Teardown   Execute Command    Clear
Test Timeout    120 seconds

*** Variables ***
${SETUP}            gpio_rp2350_unit_tests.resc
${GPIO_BASE}        0x40028000
${PADS_BASE}        0x40038000
${QSPI_GPIO_BASE}   0x40030000
${CLOCKS_BASE}      0x40010000
${PERI_CTRL}        0x48

# RP2350 IO_BANK0 has 48 pins and its interrupt block starts at 0x230.
${INTR0}            0x230
${PROC0_INTE0}      0x248
${PROC0_INTF0}      0x260
${PROC0_INTS0}      0x278
${PROC1_INTE0}      0x290
${PROC1_INTF0}      0x2A8
${PROC1_INTS0}      0x2C0
${DORMANT_INTF0}    0x2F0
${DORMANT_INTS0}    0x308
${QSPI_IRQ}         23
${SIO_GPIO_OE}      0x30
${OUTOVER_LOW}      0x2000
${OEOVER_ENABLE}     0xC000

# FUNCSEL = SIO with an override, and STATUS of the pin (Q10)
${SIO_OEOVER_DISABLE}     0x8005
${STATUS_OEOVER_DISABLE}  0x200
${SIO_OUTOVER_INVERT}     0x1005
${STATUS_OUTOVER_INVERT}  0x04022200

${PAD_COUNT}       48
${PAD0_RESET}       0x116
${PAD0_WRITE_EXPECTED}  0x1FF
${SWCLK_PAD}       0xC4
${SWD_PAD}         0xC8
${SWCLK_RESET}      0x5A
${SWD_RESET}        0x5A
${QSPI_SCLK_CTRL_RESET}  0x1F

*** Keywords ***

Prepare GPIO For Tests
    # The SDK enables the input and clears isolation when it sets a function.
    # Reproductions of reset values deliberately do not call this keyword.
    FOR    ${pin}    IN RANGE    8
        Write Pad Value    ${pin}    0x52
    END

*** Test Cases ***

FUNCSEL Resets To NULL
    Shared Funcsel Resets To Null

INTR Shows Raw Events And Clears Only Edges
    Prepare GPIO For Tests
    Shared Intr Shows Raw Events And Clears Only Edges

PROC1 Interrupt Registers Are At Datasheet Offsets
    Prepare GPIO For Tests
    Shared Proc1 Interrupt Registers Are At Datasheet Offsets

INTF Forces An Interrupt
    Shared Intf Forces An Interrupt

Level Interrupt Stays Asserted While The Level Holds
    Prepare GPIO For Tests
    Shared Level Interrupt Stays Asserted While The Level Holds

Pulls Do Not Change A Driven Output
    Prepare GPIO For Tests
    Shared Pulls Do Not Change A Driven Output

Pulls Do Not Change A Level Forced By OUTOVER
    Prepare GPIO For Tests
    Shared Pulls Do Not Change A Level Forced By Outover

Released Output Follows Its Pull
    Prepare GPIO For Tests
    Shared Released Output Follows Its Pull

Released Output Without Pulls Keeps Its Level
    Prepare GPIO For Tests
    Shared Released Output Without Pulls Keeps Its Level

Released Output Keeps The Level Of A Device
    Prepare GPIO For Tests
    Shared Released Output Keeps The Level Of A Device

G1 Pad Reset Values
    [Tags]    G1
    Repro G1 Pad Reset Values

G2 SWCLK And SWD Reset Values
    [Tags]    G2
    Repro G2 Swclk Swd Reset Values

G4 STATUS After Reset
    [Tags]    G4
    Repro G4 Status After Reset

G4 STATUS With Output Disabled By OEOVER
    [Tags]    G4
    Prepare GPIO For Tests
    Repro G4 Status With Output Disabled By Oeover

G4 STATUS With Inverted Output
    [Tags]    G4
    Prepare GPIO For Tests
    Repro G4 Status With Inverted Output

G5 CLEAR Alias Clears Only The Named Edge
    [Tags]    G5
    Prepare GPIO For Tests
    Repro G5 Alias Clears Only The Named Edge    0x3000

G5 XOR Alias Clears Only The Named Edge
    [Tags]    G5
    Prepare GPIO For Tests
    Repro G5 Alias Clears Only The Named Edge    0x1000

G5 SET Alias Keeps The Named Edge
    [Tags]    G5
    Prepare GPIO For Tests
    Repro G5 Set Alias Keeps The Named Edge

G6 Both Pulls Keep The Level
    [Tags]    G6
    Prepare GPIO For Tests
    Repro G6 Both Pulls Keep The Level

G6 Both Pulls Keep A High Level
    [Tags]    G6
    Prepare GPIO For Tests
    Repro G6 Both Pulls Keep A High Level

G7 Pull Transition Is Applied
    [Tags]    G7
    Prepare GPIO For Tests
    Repro G7 Pull Transition Is Applied

G8 Release Pin Follows Its Pulls
    [Tags]    G8
    Prepare GPIO For Tests
    Repro G8 Release Pin Follows Its Pulls

G9 Interrupt Register Aliases Are Atomic
    [Tags]    G9
    Prepare GPIO For Tests
    Repro G9 Interrupt Register Aliases Are Atomic

Step 3 Control Aliases Are Atomic
    Prepare GPIO For Tests
    Repro Step 3 Control Aliases Are Atomic

Step 3 Pad Metadata Does Not Apply Pulls
    Prepare GPIO For Tests
    Repro Step 3 Pad Metadata Does Not Apply Pulls

Step 3 Od Pin Is Watched And Does Not Latch Raw Edges
    Prepare GPIO For Tests
    Repro Step 3 Od Pin Is Watched And Does Not Latch Raw Edges

Step 3 Null Function Does Not Drive After Reset
    Prepare GPIO For Tests
    Repro Step 3 Null Function Does Not Drive After Reset

Step 3 Pio Edge Is Latched When Inte Was Enabled During The Batch
    Prepare GPIO For Tests
    Repro Step 3 Pio Edge Is Latched When Inte Was Enabled During The Batch

G10 Input Enable Has Effect
    [Tags]    G10
    Prepare GPIO For Tests
    Repro G10 Input Enable Has Effect

G11 Input Override Has Effect
    [Tags]    G11
    Prepare GPIO For Tests
    Repro G11 Input Override Has Effect

G11 Input Override Forces High
    [Tags]    G11
    Prepare GPIO For Tests
    Repro G11 Input Override Forces High

INOVER Does Not Change INTR
    Prepare GPIO For Tests
    Shared Input Override Does Not Change Intr

G12 IRQ Override Changes INTR
    [Tags]    G12
    Prepare GPIO For Tests
    Repro G12 IRQ Override Changes Intr

G12 IRQ Override Forces An Interrupt
    [Tags]    G12
    Prepare GPIO For Tests
    Repro G12 IRQ Override Forces An Interrupt

G13 Dormant Wake Interrupt Status
    [Tags]    G13
    Repro G13 Dormant Wake Interrupt Status

G14 Isolation Has Effect
    [Tags]    G14
    Repro G14 Isolation Has Effect

G13 Interrupt Summary
    [Tags]    G13
    Repro G13 Interrupt Summary

G14 Isolation Keeps The Output
    [Tags]    G14
    Repro G14 Isolation Keeps The Output

G14 Isolation Keeps The Input Enable
    [Tags]    G14
    Repro G14 Isolation Keeps The Input Enable

G16 QSPI Registers Exist
    [Tags]    G16
    Repro G16 Qspi Registers Exist

Bootsel Changes Hi Input
    Repro G16 Bootsel Changes Hi Input

Isolation Latches The Output After The Overrides
    # Path of 1.1 [DS 9.7]: OUTOVER and OEOVER come before the ISO latch. STATUS shows the output before ISO (Q10).
    Write Pad Value    7    0x52
    Drive Pin With SIO    7    0
    Pin Should Be    7    False
    Write Pad Value    7    0x152
    Write Register    ${GPIO_BASE}    0x3C    0x3005
    Pin Should Be    7    False
    GPIO Register Bits Should Be    0x38    0x200    0x200
    Write Pad Value    7    0x52
    Pin Should Be    7    True

Isolation Latches The Output Enable After The Overrides
    # Pull-down on the pad, SIO drives 1; OEOVER = 2 while isolated keeps the output until ISO = 0
    Write Pad Value    7    0x56
    Drive Pin With SIO    7    1
    Pin Should Be    7    True
    Write Pad Value    7    0x156
    Write Register    ${GPIO_BASE}    0x3C    0x8005
    Pin Should Be    7    True
    Write Pad Value    7    0x56
    Pin Should Be    7    False

Bootsel Pulls The SS Pad Low
    # The button pulls the pad itself: STATUS INFROMPAD of SS is 0, and INOVER = 3 comes after the pad (Q14)
    Execute Command    sysbus.sio BootselPressed true
    ${state}=    Execute Command    sysbus.gpio_qspi GetGpioState 3
    Should Be Equal    ${state.strip()}    False
    ${status}=    Read Register    ${QSPI_GPIO_BASE}    0x18
    ${bit}=    Evaluate    (int("${status}", 0) >> 17) & 1
    Should Be Equal As Integers    ${bit}    0
    Write Register    ${QSPI_GPIO_BASE}    0x1C    0x3001F
    ${value}=    Read Register    0xd0000000    ${SIO_GPIO_HI_IN}
    Should Be Equal As Integers    ${value}    0xc8000000
    Write Register    ${QSPI_GPIO_BASE}    0x1C    0x1F
    Execute Command    sysbus.sio BootselPressed false
    ${value}=    Read Register    0xd0000000    ${SIO_GPIO_HI_IN}
    Should Be Equal As Integers    ${value}    0xc8000000

Output Path Of All Settings
    Table Should Match    gpio_output_table    512

Input And Interrupt Path Of All Settings
    Table Should Match    gpio_input_table    128

Edges Of All Changes Of The Input Path
    Table Should Match    gpio_edge_table    768

All Changes Of The Pulls
    Table Should Match    gpio_pull_table    64

Output Takes A Pin Over From A Device
    Table Should Match    gpio_output_over_device    3

PIO Edges Are Latched While INTE Changes
    Table Should Match    gpio_pio_race    302

PIO Sees An Inverted Pin Of Another Block In The Right Cycle
    Table Should Match    gpio_pio_reads_inverted_pin    16

Reset Restores All Registers And Levels
    Table Reset Restores All Registers And Levels

Snapshot Keeps All Stages Of The Pins
    Table Keeps State Over Snapshot

Isolation Holds All Settings And Releases Them At Once
    Table Should Match    gpio_isolation_table    4096
