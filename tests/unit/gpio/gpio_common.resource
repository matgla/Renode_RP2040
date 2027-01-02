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

Bank0 Pads Should Have Reset Values
    FOR    ${pin}    IN RANGE    ${PAD_COUNT}
        ${offset}=    Evaluate    hex(4 + 4 * ${pin})
        ${actual}=    Read Register    ${PADS_BASE}    ${offset}
        Should Be Equal As Integers    ${actual}    ${PAD0_RESET}    pad ${pin} after reset
    END

Swd Pads Should Have Reset Values
    ${actual}=    Read Register    ${PADS_BASE}    ${SWCLK_PAD}
    Should Be Equal As Integers    ${actual}    ${SWCLK_RESET}    SWCLK after reset
    ${actual}=    Read Register    ${PADS_BASE}    ${SWD_PAD}
    Should Be Equal As Integers    ${actual}    ${SWD_RESET}    SWD after reset

Qspi Pads Should Have Reset Values
    @{offsets}=    Create List    0x04    0x08    0x0C    0x10    0x14    0x18
    @{expected}=    Create List    0x56    0x52    0x52    0x52    0x52    0x5A
    FOR    ${offset}    ${reset}    IN ZIP    ${offsets}    ${expected}
        ${actual}=    Read Register    ${QSPI_PADS_BASE}    ${offset}
        Should Be Equal As Integers    ${actual}    ${reset}    QSPI pad ${offset} after reset
    END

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
    Bank0 Pads Should Have Reset Values
    Write Register    ${PADS_BASE}    0x04    0x1FF
    ${actual}=    Read Register    ${PADS_BASE}    0x04
    Log    G1 GPIO0 pad after writing 0x1ff=${actual}; expected ${PAD0_WRITE_EXPECTED}
    Should Be Equal As Integers    ${actual}    ${PAD0_WRITE_EXPECTED}
    FOR    ${pin}    IN RANGE    ${PAD_COUNT}
        ${offset}=    Evaluate    hex(4 + 4 * ${pin})
        Write Register    ${PADS_BASE}    ${offset}    0
    END
    Execute Command    machine Reset
    Execute Command    sysbus.resets ReleaseAll
    Bank0 Pads Should Have Reset Values

Repro G2 Swclk Swd Reset Values
    Swd Pads Should Have Reset Values
    Write Register    ${PADS_BASE}    ${SWCLK_PAD}    0
    Write Register    ${PADS_BASE}    ${SWD_PAD}    0
    Execute Command    machine Reset
    Execute Command    sysbus.resets ReleaseAll
    Swd Pads Should Have Reset Values

Repro G3 Qspi Pad Reset Survives Machine Reset
    Write Register    ${QSPI_PADS_BASE}    0x04    0x76
    FOR    ${offset}    IN    0x08    0x0C    0x10    0x14    0x18
        Write Register    ${QSPI_PADS_BASE}    ${offset}    0
    END
    Execute Command    machine Reset
    Execute Command    sysbus.resets ReleaseAll
    Qspi Pads Should Have Reset Values

Repro G4 Status After Reset
    ${actual}=    Read Register    ${GPIO_BASE}    0x38
    Log    G4 GPIO7 STATUS after reset=${actual}; expected 0
    Should Be Equal As Integers    ${actual}    0

Repro G4 Status With Output Disabled By Oeover
    # The peripheral drives 1, OEOVER = 2 keeps the output off and the pin low.
    Write Register    0xd0000000    ${SIO_GPIO_OUT}    0x80
    Write Register    0xd0000000    ${SIO_GPIO_OE}    0x80
    Write Register    ${GPIO_BASE}    0x3C    ${SIO_OEOVER_DISABLE}
    GPIO Register Should Be    0x38    ${STATUS_OEOVER_DISABLE}

Repro G4 Status With Inverted Output
    Write Register    0xd0000000    ${SIO_GPIO_OUT}    0
    Write Register    0xd0000000    ${SIO_GPIO_OE}    0x80
    Write Register    ${GPIO_BASE}    0x3C    ${SIO_OUTOVER_INVERT}
    Pin Should Be    7    True
    GPIO Register Should Be    0x38    ${STATUS_OUTOVER_INVERT}

Repro G5 Alias Clears Only The Named Edge
    [Arguments]    ${alias}
    FOR    ${pin}    IN    0    7
        Drive Pin    ${pin}    true
    END
    Write Register    ${GPIO_BASE}    ${INTR0}    0xFFFFFFFF
    FOR    ${pin}    IN    0    7
        Drive Pin    ${pin}    false
        Drive Pin    ${pin}    true
    END
    GPIO Register Bits Should Be    ${INTR0}    0xF000000F    0xE000000E
    ${offset}=    Evaluate    hex(${INTR0} + ${alias})
    Write Register    ${GPIO_BASE}    ${offset}    ${GPIO7_EDGE_HIGH}
    GPIO Register Bits Should Be    ${INTR0}    0xF000000F    0x6000000E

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

Repro G6 Both Pulls Keep A High Level
    Drive Pin With SIO    7    1
    Write Pad    7    0xC
    Write Register    ${GPIO_BASE}    ${INTR0}    0xFFFFFFFF
    Write Register    0xd0000000    ${SIO_GPIO_OE}    0
    Pin Should Be    7    True
    GPIO Register Bits Should Be    ${INTR0}    0xF0000000    ${GPIO7_LEVEL_HIGH}

Repro G7 Pull Transition Is Applied
    Write Pad    7    0xC
    Write Pad    7    0x4
    Pin Should Be    7    False

Repro G8 Release Pin Follows Its Pulls
    Drive Pin    7    true
    Write Pad    7    0x4
    Execute Command    sysbus.gpio ReleasePin 7
    Pin Should Be    7    False
    Drive Pin    7    true
    Pin Should Be    7    True

Repro G9 Interrupt Register Aliases Are Atomic
    Execute Command    include @${CURDIR}/gpio_irq_race.py
    ${result}=    Execute Command    gpio_irq_race ${PROC0_INTE0}
    Should Be Equal    ${result.strip()}    lost 0

Repro Step 3 Control Aliases Are Atomic
    Execute Command    include @${CURDIR}/gpio_irq_race.py
    ${result}=    Execute Command    gpio_ctrl_race 0x2C
    Should Be Equal    ${result.strip()}    lost 0

Repro Step 3 Pad Metadata Does Not Apply Pulls
    Execute Command    sysbus.gpio ReleasePin 5
    Write Pad Value    5    0x5A
    Write Register    ${GPIO_BASE}    0x2C    6
    Execute Command    python "gpio = monitor.Machine['sysbus.gpio']; gpio.SetPinOutput(5, True); gpio.WritePin(5, False)"
    Write Register    ${GPIO_BASE}    0x2C    2
    Write Register    ${GPIO_BASE}    ${INTR0}    0xFFFFFFFF
    Pin Should Be    5    False
    # Only IE changes. PDE, PUE and OD stay unchanged.
    Write Pad Value    5    0x1A
    Pin Should Be    5    False
    GPIO Register Bits Should Be    ${INTR0}    0xC00000    0

Repro Step 3 Od Pin Is Watched And Does Not Latch Raw Edges
    Write Register    ${GPIO_BASE}    0x2C    6
    Write Register    ${PADS_BASE}    0x18    0xD6
    Write Register    ${GPIO_BASE}    ${INTR0}    0xFFFFFFFF
    Execute Command    include @${CURDIR}/gpio_od_edges.py
    ${result}=    Execute Command    gpio_od_edges ${INTR0}
    Should Be Equal    ${result.strip()}    watched 1 edges 0

Repro Step 3 Null Function Does Not Drive After Reset
    # Q10: with the NULL function OETOPAD is 0, so OUTOVER alone does not drive the pad. The state after reset
    # must be the same as after a write of FUNCSEL = 0x1f.
    Write Pad    7    0x8
    Pin Should Be    7    True
    ${ctrl}=    Evaluate    hex(0x1F | ${OUTOVER_LOW})
    Write Register    ${GPIO_BASE}    0x3C    ${ctrl}
    Pin Should Be    7    True
    GPIO Register Bits Should Be    0x38    0x2000    0
    # OEOVER = 3 enables the stored level 0 of NULL, back to OEOVER = 0 the pull-up takes over again.
    ${ctrl}=    Evaluate    hex(0x1F | ${OEOVER_ENABLE})
    Write Register    ${GPIO_BASE}    0x3C    ${ctrl}
    Pin Should Be    7    False
    GPIO Register Bits Should Be    0x38    0x2000    0x2000
    Write Register    ${GPIO_BASE}    0x3C    0x1F
    Pin Should Be    7    True

Repro Step 3 Pio Edge Is Latched When Inte Was Enabled During The Batch
    # The PIO found GPIO5 unwatched when its batch started and reports its edge with LatchEdges. Another core has enabled
    # EDGE_HIGH in the meantime: the edge must still be latched and reach the interrupt of the core (G9).
    Write Register    ${GPIO_BASE}    ${INTR0}    0xFFFFFFFF
    Write Register    ${GPIO_BASE}    ${PROC0_INTE0}    0x800000
    Execute Command    sysbus.gpio LatchEdges 0x20 0
    GPIO Register Bits Should Be    ${INTR0}    0x800000    0x800000
    GPIO IRQ Should Be    0    True

Repro G10 Input Enable Has Effect
    Drive Pin With SIO    7    1
    Write Pad Value    7    0
    Sio Input Bit Should Be    7    0

Repro G11 Input Override Has Effect
    Drive Pin With SIO    7    1
    Write Register    ${GPIO_BASE}    0x3C    0x10005
    Sio Input Bit Should Be    7    0

Repro G11 Input Override Forces High
    Drive Pin With SIO    7    0
    Write Register    ${GPIO_BASE}    0x3C    0x30005
    Sio Input Bit Should Be    7    1

Shared Input Override Does Not Change Intr
    # Q3, Q5: INTR is taken before INOVER, a change of it makes no edge.
    Drive Pin With SIO    7    0
    Write Register    ${GPIO_BASE}    ${INTR0}    0xFFFFFFFF
    FOR    ${inover}    IN    0x10005    0x30005    0x20005
        Write Register    ${GPIO_BASE}    0x3C    ${inover}
        GPIO Register Bits Should Be    ${INTR0}    0xF0000000    ${GPIO7_LEVEL_LOW}
    END

Repro G12 IRQ Override Changes Intr
    # Q6: IRQOVER comes before INTR: the level follows it and its change makes an edge.
    Drive Pin With SIO    7    0
    Write Register    ${GPIO_BASE}    0x3C    0x20000005
    Write Register    ${GPIO_BASE}    ${INTR0}    0xFFFFFFFF
    Write Register    ${GPIO_BASE}    0x3C    0x30000005
    GPIO Register Bits Should Be    ${INTR0}    0xF0000000    0xA0000000
    Write Register    ${GPIO_BASE}    ${INTR0}    0xFFFFFFFF
    Write Register    ${GPIO_BASE}    0x3C    0x20000005
    GPIO Register Bits Should Be    ${INTR0}    0xF0000000    0x50000000

Repro G12 IRQ Override Forces An Interrupt
    Drive Pin With SIO    7    0
    Write Register    ${GPIO_BASE}    0x3C    0x30000005
    Write Register    ${GPIO_BASE}    ${PROC0_INTE0}    ${GPIO7_LEVEL_HIGH}
    GPIO IRQ Should Be    0    True

Repro G13 Dormant Wake Interrupt Status
    Write Register    ${GPIO_BASE}    ${DORMANT_INTF0}    ${GPIO5_EDGE_HIGH}
    GPIO Register Should Be    ${DORMANT_INTS0}    ${GPIO5_EDGE_HIGH}

Repro G3 Qspi Pad Reset Values
    Qspi Pads Should Have Reset Values

Repro G14 Isolation Has Effect
    # Do not write the pad: its RP2350 reset value has ISO = 1 and IE = 0.
    Drive Pin With SIO    7    1
    Pin Should Be    7    False

Repro G13 Interrupt Summary
    # GPIO2 LEVEL_LOW forced for core 0, bit 2 of IRQSUMMARY_PROC0_SECURE0.
    Write Register    ${GPIO_BASE}    ${PROC0_INTF0}    0x100
    GPIO Register Should Be    0x200    0x4

Repro G14 Isolation Keeps The Output
    Write Pad Value    7    0x52
    Drive Pin With SIO    7    0
    Write Pad Value    7    0x152
    Write Register    0xd0000000    ${SIO_GPIO_OUT}    0x80
    Pin Should Be    7    False
    Write Pad Value    7    0x52
    Pin Should Be    7    True

Repro G14 Isolation Keeps The Input Enable
    # Q11: IE is latched too. GPIO_IN follows a change of it only after ISO = 0.
    Write Pad Value    7    0x52
    Drive Pin    7    true
    Write Pad Value    7    0x152
    Write Pad Value    7    0x112
    Sio Input Bit Should Be    7    1
    Write Pad Value    7    0x12
    Sio Input Bit Should Be    7    0
    Write Pad Value    7    0x112
    Write Pad Value    7    0x152
    Sio Input Bit Should Be    7    0
    Write Pad Value    7    0x52
    Sio Input Bit Should Be    7    1

Repro G15 Qspi Interrupt Reaches Its Core
    # RP2040: SS is pin 1 of IO_QSPI, its EDGE_HIGH is bit 7.
    [Arguments]    ${core}    ${inte}
    ${other}=    Evaluate    1 - ${core}
    Execute Command    sysbus.gpio_qspi OnGPIO 1 false
    Write Register    ${QSPI_GPIO_BASE}    ${QSPI_INTR}    0xFFFFFFFF
    Write Register    ${QSPI_GPIO_BASE}    ${inte}    0x80
    Nvic Pending Bit Should Be    ${core}    ${QSPI_IRQ}    0
    Execute Command    sysbus.gpio_qspi OnGPIO 1 true
    Nvic Pending Bit Should Be    ${core}    ${QSPI_IRQ}    1
    Nvic Pending Bit Should Be    ${other}    ${QSPI_IRQ}    0

Repro G16 Qspi Registers Exist
    ${actual}=    Read Register    ${QSPI_GPIO_BASE}    0x14
    Log    G16 RP2350 QSPI SCLK CTRL=${actual}; expected ${QSPI_SCLK_CTRL_RESET}
    Should Be Equal As Integers    ${actual}    ${QSPI_SCLK_CTRL_RESET}

Repro G16 Bootsel Changes Hi Input
    Execute Command    sysbus.sio BootselPressed true
    ${actual}=    Read Register    0xd0000000    ${SIO_GPIO_HI_IN}
    Log    G16 GPIO_HI_IN with BOOTSEL=${actual}; expected 0xc0000000
    Should Be Equal As Integers    ${actual}    0xc0000000

# --- Tables of settings, PLAN_gpio.txt section 5.2 ---
# gpio_paths.py has the path of a pin written down independently of the model and compares every case.

Table Should Match
    [Arguments]    ${command}    ${cases}
    Execute Command    include @${CURDIR}/gpio_paths.py
    ${result}=    Execute Command    ${command}
    Should Be Equal    ${result.strip()}    ${cases} cases, 0 different

Table Keeps State Over Snapshot
    Execute Command    include @${CURDIR}/gpio_paths.py
    ${levels}=    Execute Command    gpio_use_all_stages
    Should Be Equal    ${levels.strip()}    1 1 1 1 0 1 1 1
    Execute Command    gpio_store
    ${path}=    Evaluate    tempfile.mkdtemp() + "/gpio.save"    modules=tempfile
    Execute Command    Save @${path}
    Execute Command    Clear
    Execute Command    Load @${path}
    Execute Command    mach set 0
    Evaluate    shutil.rmtree(os.path.dirname($path))    modules=shutil,os
    ${result}=    Execute Command    gpio_compare
    Should End With    ${result.strip()}    cases, 0 different
    Should Not Be Equal    ${result.strip()}    0 cases, 0 different
    ${result}=    Execute Command    gpio_continue
    Should End With    ${result.strip()}    cases, 0 different

Table Reset Restores All Registers And Levels
    Execute Command    include @${CURDIR}/gpio_paths.py
    Execute Command    gpio_store
    ${levels}=    Execute Command    gpio_use_all_stages
    Should Be Equal    ${levels.strip()}    1 1 1 1 0 1 1 1
    # The state differs from the one after loading
    ${result}=    Execute Command    gpio_compare
    Should Not End With    ${result.strip()}    ${SPACE}0 different
    Execute Command    machine Reset
    Execute Command    sysbus.resets ReleaseAll
    ${result}=    Execute Command    gpio_compare
    Should End With    ${result.strip()}    ${SPACE}0 different
    # The latches and overrides are gone, the pins work
    Execute Command    gpio_use_all_stages
    ${result}=    Execute Command    gpio_continue
    Should End With    ${result.strip()}    cases, 0 different
