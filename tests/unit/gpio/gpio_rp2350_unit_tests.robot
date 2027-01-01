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

${PAD0_RESET}       0x116
${PAD0_WRITE_EXPECTED}  0x1FF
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
    [Tags]    G1    robot:skip-on-failure
    Repro G1 Pad Reset Values

G2 SWCLK And SWD Reset Values
    [Tags]    G2    robot:skip-on-failure
    Repro G2 Swclk Swd Reset Values

G4 STATUS After Reset
    [Tags]    G4    robot:skip-on-failure
    Repro G4 Status After Reset

G5 SET Alias Keeps The Named Edge
    [Tags]    G5    robot:skip-on-failure
    Prepare GPIO For Tests
    Repro G5 Set Alias Keeps The Named Edge

G6 Both Pulls Keep The Level
    [Tags]    G6    robot:skip-on-failure
    Prepare GPIO For Tests
    Repro G6 Both Pulls Keep The Level

G7 Pull Transition Is Applied
    [Tags]    G7    robot:skip-on-failure
    Prepare GPIO For Tests
    Repro G7 Pull Transition Is Applied

G10 Input Enable Has Effect
    [Tags]    G10    robot:skip-on-failure
    Prepare GPIO For Tests
    Repro G10 Input Enable Has Effect

G11 Input Override Has Effect
    [Tags]    G11    robot:skip-on-failure
    Prepare GPIO For Tests
    Repro G11 Input Override Has Effect

G12 IRQ Override Forces An Interrupt
    [Tags]    G12    robot:skip-on-failure
    Prepare GPIO For Tests
    Repro G12 IRQ Override Forces An Interrupt

G13 Dormant Wake Interrupt Status
    [Tags]    G13    robot:skip-on-failure
    Repro G13 Dormant Wake Interrupt Status

G14 Isolation Has Effect
    [Tags]    G14    robot:skip-on-failure
    Repro G14 Isolation Has Effect

G16 QSPI Registers Exist
    [Tags]    G16    robot:skip-on-failure
    Repro G16 Qspi Registers Exist

Bootsel Changes Hi Input
    Repro G16 Bootsel Changes Hi Input
