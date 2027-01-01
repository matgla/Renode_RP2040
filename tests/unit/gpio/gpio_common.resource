*** Variables ***

# Four bits per pin: LEVEL_LOW, LEVEL_HIGH, EDGE_LOW, EDGE_HIGH.
${GPIO5_LEVEL_HIGH}    0x200000
${GPIO5_EDGE_LOW}      0x400000
${GPIO5_EDGE_HIGH}     0x800000
${GPIO4_EDGE_HIGH}     0x80000
${GPIO7_LEVEL_LOW}     0x10000000
${GPIO7_LEVEL_HIGH}    0x20000000
${GPIO7_EDGE_HIGH}     0x80000000

# Pad fields shared by the two chips. The suites provide ${PADS_BASE},
# ${GPIO_BASE}, ${CLOCKS_BASE}, ${PERI_CTRL} and the interrupt offsets.
${PAD_IE}              0x40
${PAD_OD}              0x80
${PAD_ISO}             0x100
${PAD_PDE}             0x4
${PAD_PUE}             0x8
${SIO_GPIO_IN}         0x04
${SIO_GPIO_OUT}        0x10
${SIO_GPIO_HI_IN}      0x08

*** Keywords ***

# Shared helpers for the GPIO suites. Each suite defines ${SETUP},
# ${GPIO_BASE}, ${PADS_BASE}, ${CLOCKS_BASE}, ${PERI_CTRL} and the chip-specific
# interrupt register offsets. Local result variables use actual_ so they cannot
# overwrite register names (Robot variable names are case-insensitive).

Prepare GPIO
    Execute Command    include @${CURDIR}/${SETUP}

Enable Peri Clock
    # clk_peri from clk_sys, ENABLE. The offset is 0x48 on both chips.
    Write Register    ${CLOCKS_BASE}    ${PERI_CTRL}    0x800

Write Register
    [Arguments]    ${base}    ${offset}    ${value}
    ${address}=    Evaluate    hex(int("${base}", 0) + int("${offset}", 0))
    Execute Command    sysbus WriteDoubleWord ${address} ${value}

Read Register
    [Arguments]    ${base}    ${offset}
    ${address}=    Evaluate    hex(int("${base}", 0) + int("${offset}", 0))
    ${value}=    Execute Command    sysbus ReadDoubleWord ${address}
    RETURN    ${value.strip()}

GPIO Register Should Be
    [Arguments]    ${offset}    ${expected}
    ${value}=    Read Register    ${GPIO_BASE}    ${offset}
    Should Be Equal As Integers    ${value}    ${expected}

GPIO Register Bits Should Be
    [Arguments]    ${offset}    ${mask}    ${expected}
    ${value}=    Read Register    ${GPIO_BASE}    ${offset}
    ${bits}=    Evaluate    int("${value}", 0) & int("${mask}", 0)
    Should Be Equal As Integers    ${bits}    ${expected}

GPIO IRQ Should Be
    [Arguments]    ${core}    ${expected}
    ${state}=    Execute Command    sysbus.gpio IRQ${core} IsSet
    Should Be Equal As Strings    ${state.strip()}    ${expected}

Drive Pin
    [Arguments]    ${pin}    ${value}
    Execute Command    sysbus.gpio OnGPIO ${pin} ${value}

Pin Should Be
    [Arguments]    ${pin}    ${expected}
    ${state}=    Execute Command    sysbus.gpio GetGpioState ${pin}
    Should Be Equal    ${state.strip()}    ${expected}

Write Pad
    [Arguments]    ${pin}    ${pulls}
    # IE, 4 mA and Schmitt trigger; ISO and OD are clear.
    ${offset}=    Evaluate    hex(4 + 4 * ${pin})
    ${value}=    Evaluate    hex(0x52 | ${pulls})
    Write Register    ${PADS_BASE}    ${offset}    ${value}

Write Pad Value
    [Arguments]    ${pin}    ${value}
    ${offset}=    Evaluate    hex(4 + 4 * ${pin})
    Write Register    ${PADS_BASE}    ${offset}    ${value}

Drive Pin With SIO
    [Arguments]    ${pin}    ${value}
    ${out}=    Evaluate    hex(${value} << ${pin})
    ${oe}=    Evaluate    hex(1 << ${pin})
    ${ctrl}=    Evaluate    hex(4 + 8 * ${pin})
    Write Register    0xd0000000    ${SIO_GPIO_OUT}    ${out}
    Write Register    0xd0000000    ${SIO_GPIO_OE}    ${oe}
    Write Register    ${GPIO_BASE}    ${ctrl}    0x5

Sio Input Bit Should Be
    [Arguments]    ${pin}    ${expected}
    ${value}=    Read Register    0xd0000000    ${SIO_GPIO_IN}
    ${bit}=    Evaluate    (int("${value}", 0) >> ${pin}) & 1
    Should Be Equal As Integers    ${bit}    ${expected}    GPIO_IN pin ${pin}

Nvic Pending Bit Should Be
    [Arguments]    ${core}    ${irq}    ${expected}
    ${address}=    Evaluate    hex(0xe000e200 + 4 * (int(${irq}) // 32))
    ${value}=    Execute Command    sysbus ReadDoubleWord ${address} sysbus.cpu${core}
    ${bit}=    Evaluate    (int("${value.strip()}", 0) >> (int(${irq}) % 32)) & 1
    Should Be Equal As Integers    ${bit}    ${expected}    IRQ ${irq} on core ${core}

# --- Existing regression tests, shared by both chips ---

Shared Funcsel Resets To Null
    GPIO Register Should Be    0x04    0x1F
    GPIO Register Should Be    0xEC    0x1F

Shared Intr Shows Raw Events And Clears Only Edges
    Write Register    ${GPIO_BASE}    ${INTR0}    0xFFFFFFFF
    # Every pin is low after reset: LEVEL_LOW reads 1 without any INTE bit set.
    GPIO Register Should Be    ${INTR0}    0x11111111
    Drive Pin    5    true
    GPIO Register Bits Should Be    ${INTR0}    0xF00000    0xA00000
    Write Register    ${GPIO_BASE}    ${INTR0}    0xFFFFFFFF
    GPIO Register Bits Should Be    ${INTR0}    0xF00000    ${GPIO5_LEVEL_HIGH}

Shared Proc1 Interrupt Registers Are At Datasheet Offsets
    Drive Pin    5    true
    Write Register    ${GPIO_BASE}    ${PROC1_INTE0}    ${GPIO5_EDGE_LOW}
    GPIO Register Should Be    ${PROC1_INTE0}    ${GPIO5_EDGE_LOW}
    GPIO Register Bits Should Be    ${INTR0}    ${GPIO5_EDGE_HIGH}    ${GPIO5_EDGE_HIGH}
    Write Register    ${GPIO_BASE}    ${INTR0}    0xFFFFFFFF
    Drive Pin    5    false
    GPIO Register Should Be    ${PROC1_INTS0}    ${GPIO5_EDGE_LOW}
    GPIO Register Should Be    ${PROC0_INTS0}    0x0
    GPIO IRQ Should Be    1    True
    GPIO IRQ Should Be    0    False
    Write Register    ${GPIO_BASE}    ${INTR0}    ${GPIO5_EDGE_LOW}
    GPIO Register Should Be    ${PROC1_INTS0}    0x0
    GPIO IRQ Should Be    1    False

Shared Intf Forces An Interrupt
    Write Register    ${GPIO_BASE}    ${PROC0_INTF0}    ${GPIO5_EDGE_HIGH}
    GPIO Register Should Be    ${PROC0_INTS0}    ${GPIO5_EDGE_HIGH}
    GPIO IRQ Should Be    0    True
    Write Register    ${GPIO_BASE}    ${PROC0_INTF0}    0x0
    GPIO IRQ Should Be    0    False

Shared Level Interrupt Stays Asserted While The Level Holds
    Write Register    ${GPIO_BASE}    ${PROC0_INTE0}    ${GPIO5_LEVEL_HIGH}
    GPIO IRQ Should Be    0    False
    Drive Pin    5    true
    GPIO IRQ Should Be    0    True
    Write Register    ${GPIO_BASE}    ${INTR0}    0xFFFFFFFF
    GPIO IRQ Should Be    0    True
    Drive Pin    5    false
    GPIO IRQ Should Be    0    False

Shared Pulls Do Not Change A Driven Output
    Drive Pin With SIO    7    0
    Write Register    ${GPIO_BASE}    ${INTR0}    0xFFFFFFFF
    Write Pad    7    0x8
    Pin Should Be    7    False
    Drive Pin With SIO    7    1
    Write Pad    7    0x4
    Pin Should Be    7    True
    GPIO Register Bits Should Be    ${INTR0}    0xC0000000    0x80000000

Shared Pulls Do Not Change A Level Forced By Outover
    Drive Pin With SIO    7    1
    # OUTOVER = 2, low; its bit position is chip-specific.
    ${ctrl}=    Evaluate    hex(0x5 | ${OUTOVER_LOW})
    Write Register    ${GPIO_BASE}    0x3C    ${ctrl}
    Write Pad    7    0x8
    Pin Should Be    7    False

Shared Released Output Follows Its Pull
    Drive Pin With SIO    7    0
    Write Pad    7    0x8
    Write Register    0xd0000000    ${SIO_GPIO_OE}    0
    Pin Should Be    7    True
    Write Pad    7    0x4
    Pin Should Be    7    False
    Drive Pin With SIO    7    1
    Pin Should Be    7    True
    Write Register    0xd0000000    ${SIO_GPIO_OE}    0
    Pin Should Be    7    False

Shared Released Output Without Pulls Keeps Its Level
    Drive Pin With SIO    7    1
    Write Pad    7    0
    Write Register    0xd0000000    ${SIO_GPIO_OE}    0
    Pin Should Be    7    True

Shared Released Output Keeps The Level Of A Device
    Drive Pin    7    true
    Drive Pin With SIO    7    1
    Write Register    0xd0000000    ${SIO_GPIO_OE}    0
    Pin Should Be    7    True

# --- Reproductions from PLAN_gpio.txt section 5.1 ---
# Expected values are the datasheet/Q answers, not values of the old model.
# G8 needs the new ReleasePin command and G9 needs the lock rework; both are
# deliberately left for step 3. G17 is a documentation change.

Repro G1 Pad Reset Values
    ${actual}=    Read Register    ${PADS_BASE}    0x04
    Log    G1 GPIO0 pad after reset=${actual}; expected ${PAD0_RESET}
    Should Be Equal As Integers    ${actual}    ${PAD0_RESET}
    Write Register    ${PADS_BASE}    0x04    0x1FF
    ${actual}=    Read Register    ${PADS_BASE}    0x04
    Log    G1 GPIO0 pad after writing 0x1ff=${actual}; expected ${PAD0_WRITE_EXPECTED}
    Should Be Equal As Integers    ${actual}    ${PAD0_WRITE_EXPECTED}

Repro G2 Swclk Swd Reset Values
    ${actual}=    Read Register    ${PADS_BASE}    0xC4
    Log    G2 SWCLK after reset=${actual}; expected ${SWCLK_RESET}
    Should Be Equal As Integers    ${actual}    ${SWCLK_RESET}
    ${actual}=    Read Register    ${PADS_BASE}    0xC8
    Log    G2 SWD after reset=${actual}; expected ${SWD_RESET}
    Should Be Equal As Integers    ${actual}    ${SWD_RESET}

Repro G3 Qspi Pad Reset Survives Machine Reset
    Write Register    ${QSPI_PADS_BASE}    0x04    0x76
    Execute Command    machine Reset
    ${actual}=    Read Register    ${QSPI_PADS_BASE}    0x04
    Log    G3 QSPI SCLK after machine Reset=${actual}; expected 0x56
    Should Be Equal As Integers    ${actual}    0x56

Repro G4 Status After Reset
    ${actual}=    Read Register    ${GPIO_BASE}    0x38
    Log    G4 GPIO7 STATUS after reset=${actual}; expected 0
    Should Be Equal As Integers    ${actual}    0

Repro G5 Set Alias Keeps The Named Edge
    Drive Pin    7    true
    Write Register    ${GPIO_BASE}    ${INTR0}    0xFFFFFFFF
    Drive Pin    7    false
    Drive Pin    7    true
    ${offset}=    Evaluate    hex(${INTR0} + 0x2000)
    Write Register    ${GPIO_BASE}    ${offset}    ${GPIO7_EDGE_HIGH}
    GPIO Register Bits Should Be    ${INTR0}    ${GPIO7_EDGE_HIGH}    ${GPIO7_EDGE_HIGH}

Repro G6 Both Pulls Keep The Level
    Drive Pin With SIO    7    0
    Write Pad    7    0xC
    Write Register    0xd0000000    ${SIO_GPIO_OE}    0
    Pin Should Be    7    False
    GPIO Register Bits Should Be    ${INTR0}    0xF0000000    ${GPIO7_LEVEL_LOW}

Repro G7 Pull Transition Is Applied
    Write Pad    7    0xC
    Write Pad    7    0x4
    Pin Should Be    7    False

Repro G10 Input Enable Has Effect
    Drive Pin With SIO    7    1
    Write Pad Value    7    0
    Sio Input Bit Should Be    7    0

Repro G11 Input Override Has Effect
    Drive Pin With SIO    7    1
    Write Register    ${GPIO_BASE}    0x3C    0x10005
    Sio Input Bit Should Be    7    0

Repro G12 IRQ Override Forces An Interrupt
    Drive Pin With SIO    7    0
    Write Register    ${GPIO_BASE}    0x3C    0x30000005
    Write Register    ${GPIO_BASE}    ${PROC0_INTE0}    ${GPIO7_LEVEL_HIGH}
    GPIO IRQ Should Be    0    True

Repro G13 Dormant Wake Interrupt Status
    Write Register    ${GPIO_BASE}    ${DORMANT_INTF0}    ${GPIO5_EDGE_HIGH}
    GPIO Register Should Be    ${DORMANT_INTS0}    ${GPIO5_EDGE_HIGH}

Repro G3 Qspi Pad Reset Values
    ${actual}=    Read Register    ${QSPI_PADS_BASE}    0x04
    Log    G3 QSPI SCLK after reset=${actual}; expected 0x56
    Should Be Equal As Integers    ${actual}    0x56
    ${actual}=    Read Register    ${QSPI_PADS_BASE}    0x08
    Log    G3 QSPI SD0 after reset=${actual}; expected 0x52
    Should Be Equal As Integers    ${actual}    0x52
    ${actual}=    Read Register    ${QSPI_PADS_BASE}    0x18
    Log    G3 QSPI SS after reset=${actual}; expected 0x5a
    Should Be Equal As Integers    ${actual}    0x5a

Repro G14 Isolation Has Effect
    # Do not write the pad: its RP2350 reset value has ISO = 1 and IE = 0.
    Drive Pin With SIO    7    1
    Pin Should Be    7    False

Repro G15 Qspi Interrupt Is Connected
    # SS is QSPI pin 3; EDGE_HIGH is bit 15 of the QSPI interrupt registers.
    Write Register    ${QSPI_GPIO_BASE}    ${QSPI_PROC0_INTF}    0x8000
    Nvic Pending Bit Should Be    0    ${QSPI_IRQ}    1
    Nvic Pending Bit Should Be    1    ${QSPI_IRQ}    1

Repro G16 Qspi Registers Exist
    ${actual}=    Read Register    ${QSPI_GPIO_BASE}    0x14
    Log    G16 RP2350 QSPI SCLK CTRL=${actual}; expected ${QSPI_SCLK_CTRL_RESET}
    Should Be Equal As Integers    ${actual}    ${QSPI_SCLK_CTRL_RESET}

Repro G16 Bootsel Changes Hi Input
    Execute Command    sysbus.sio BootselPressed true
    ${actual}=    Read Register    0xd0000000    ${SIO_GPIO_HI_IN}
    Log    G16 GPIO_HI_IN with BOOTSEL=${actual}; expected 0xc0000000
    Should Be Equal As Integers    ${actual}    0xc0000000
