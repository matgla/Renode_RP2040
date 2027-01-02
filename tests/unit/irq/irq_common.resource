*** Variables ***
${SET}              0x2000
${CLEAR}            0x3000

${ISER}             0x100
${ICER}             0x180
${ISPR}             0x200
${ICPR}             0x280
${IPR}              0x400
${ICSR}             0xd04

${COUNTERS}         0x20030000
${PRIMASK_OFF}      0x20030800
${ORDER}            0x20030804
${AWAKE}            0x20030808
${EVENT_MODE}       0x2003080c
${NMI}              2

# irq_program.S, linked to 0x20020200
${HANDLER}          0x20020241
@{PROGRAM}
...    0x4c1bb672    0x28006820    0xb662d000    0x68354e19    0xd10b2d00    0x21006860    0xd0042801    0xd1f92802
...    0xbf406061    0x6061e7f6    0xe7f36571    0x280068e0    0xbf40d0fe    0xbf20bf20    0x60a02001    0x46c0e7fe
...    0x8005f3ef    0x6809490b    0x4a0b0289    0x00811852    0x33015853    0x38105053    0x0941d309    0x231f0089
...    0x23014018    0x4a054083    0xf3bf5053    0x47708f4f    0x20030800    0xd0000000    0x20030000    0xe000e180

*** Keywords ***

# Shared helpers and test bodies. A suite defines ${SETUP}, @{LINES}, @{NOT_MODELLED}, @{SPARE}, ${LINES_COUNT}, ${PRIORITY_BITS},
# the bases of its blocks, ${TIMER_INTF} of the alarm that is IRQ 0, and the keyword "Set Nmi Mask".
#
# Expected values come from tests/hardware/irq_questions (Q1-Q8, RP2350). RP2040 follows Table 81 and chapter 2.3.2 of its datasheet
# and is assumed to be the same otherwise.

Prepare Interrupts
    Execute Command    include @${CURDIR}/${SETUP}
    Start Clocks
    Execute Command    sysbus.resets ReleaseAll
    Clear Pending

Start Clocks
    # clk_ref from the crystal, clk_peri from clk_sys, clk_adc from the crystal
    Write    ${XOSC_BASE}    0xfabaa0
    Write    ${CLOCKS_BASE} + 0x30    2
    Write    ${CLOCKS_BASE} + 0x48    0x800
    Write    ${ADC_CTRL}    0x860
    Execute Steps    ${START_TICKS}

Write
    [Arguments]    ${address}    ${value}    ${core}=${EMPTY}
    ${address}=    Evaluate    hex(${address})
    ${context}=    Set Variable If    "${core}" == "${EMPTY}"    ${EMPTY}    sysbus.cpu${core}
    Execute Command    sysbus WriteDoubleWord ${address} ${value} ${context}

Read
    [Arguments]    ${address}    ${core}=${EMPTY}
    ${address}=    Evaluate    hex(${address})
    ${context}=    Set Variable If    "${core}" == "${EMPTY}"    ${EMPTY}    sysbus.cpu${core}
    ${value}=    Execute Command    sysbus ReadDoubleWord ${address} ${context}
    ${value}=    Convert To Integer    ${value.strip()}
    RETURN    ${value}

Should Read
    [Arguments]    ${address}    ${expected}    ${core}=${EMPTY}    ${message}=${EMPTY}
    ${value}=    Read    ${address}    ${core}
    Should Be Equal As Integers    ${value}    ${expected}    ${message} ${address}

# The last argument is the security of the access
Write Nvic
    [Arguments]    ${core}    ${offset}    ${value}
    ${offset}=    Evaluate    hex(${offset})
    ${value}=    Evaluate    hex(${value})
    Execute Command    sysbus.nvic${core} WriteDoubleWord ${offset} ${value} true

Read Nvic
    [Arguments]    ${core}    ${offset}
    ${offset}=    Evaluate    hex(${offset})
    ${value}=    Execute Command    sysbus.nvic${core} ReadDoubleWord ${offset} true
    ${value}=    Convert To Integer    ${value.strip()}
    RETURN    ${value}

Nvic Should Read
    [Arguments]    ${core}    ${offset}    ${expected}
    ${value}=    Read Nvic    ${core}    ${offset}
    Should Be Equal    ${{ hex($value) }}    ${{ hex(${expected}) }}    NVIC of core ${core}, ${offset}

Set Pending
    [Arguments]    ${core}    ${irq}
    Write Nvic    ${core}    ${ISPR} + ${irq} // 32 * 4    1 << ${irq} % 32

Enable Interrupt
    [Arguments]    ${core}    ${irq}
    Write Nvic    ${core}    ${ISER} + ${irq} // 32 * 4    1 << ${irq} % 32

Clear Pending
    FOR    ${core}    IN    0    1
        Write Nvic    ${core}    ${ICPR}    0xffffffff
        Write Nvic    ${core}    ${ICPR} + 4    0xffffffff
    END

# All pending interrupts of both cores are compared, so a line that reaches a second input is found, too
Pending Should Be
    [Arguments]    ${irq}    ${cores}    ${message}
    FOR    ${core}    IN    0    1
        ${low}=    Read Nvic    ${core}    ${ISPR}
        ${high}=    Read Nvic    ${core}    ${ISPR} + 4
        ${expected}=    Evaluate    hex(1 << ${irq}) if "${core}" in "${cores}" else "0x0"
        Should Be Equal    ${{ hex($low | $high << 32) }}    ${expected}    ${message}, core ${core}
    END

Hold
    [Arguments]    ${bit}
    Write    ${RESETS_BASE} + ${SET}    ${{ hex(1 << int($bit)) }}

Release
    [Arguments]    ${bit}
    Write    ${RESETS_BASE} + ${CLEAR}    ${{ hex(1 << int($bit)) }}

Run For
    [Arguments]    ${seconds}
    Execute Command    emulation RunFor "${seconds}"

# "address=value" separated by spaces. "0:" or "1:" before the address is the core that writes, "?" instead of a value is a read
Execute Steps
    [Arguments]    ${steps}
    @{steps}=    Evaluate    $steps.split()
    FOR    ${step}    IN    @{steps}
        ${core}    ${address}    ${value}=    Evaluate    re.match(r"(?:([01]):)?(.*)=(.*)", $step).groups("")    re
        IF    "${value}" == "?"
            Read    ${address}    ${core}
        ELSE
            Write    ${address}    ${value}    ${core}
        END
    END

Line Should Reach Its Cores
    [Arguments]    ${name}    ${irq}    ${cores}    ${reset}    ${force}    ${clear}
    Log    ${name}
    Pending Should Be    ${irq}    none    ${name} before
    Execute Steps    ${force}
    Run For    0.0002
    Pending Should Be    ${irq}    ${cores}    ${name} forced
    # A level: it can not be cleared while the source is active (Q4)
    Clear Pending
    Pending Should Be    ${irq}    ${cores}    ${name} forced, after ICPR
    Execute Steps    ${clear}
    Pending Should Be    ${irq}    ${cores}    ${name} cleared, before ICPR
    Clear Pending
    Pending Should Be    ${irq}    none    ${name} cleared
    IF    "${reset}" != "-"
        Execute Steps    ${force}
        Run For    0.0002
        Pending Should Be    ${irq}    ${cores}    ${name} forced again
        Hold    ${reset}
        Clear Pending
        Pending Should Be    ${irq}    none    ${name} in reset
        Release    ${reset}
        Pending Should Be    ${irq}    none    ${name} after the reset
    END

Every Line Should Reach Its Cores
    Prepare Interrupts
    FOR    ${line}    IN    @{LINES}
        ${fields}=    Evaluate    [field.strip() for field in $line.split("|")]
        ${status}    ${message}=    Run Keyword And Ignore Error    Line Should Reach Its Cores    @{fields}
        IF    "${status}" == "FAIL"
            # It must not disturb the next one
            Execute Steps    ${fields}[5]
            Run Keyword And Continue On Failure    Fail    ${message}
        END
        Clear Pending
    END

# The tables of the suite are also the list of what is missing
Every Input Should Be In The Tables
    ${inputs}=    Evaluate    {int(line.split("|")[1]) for line in $LINES}
    ${missing}=    Evaluate    {int(line.split("|")[1]) for line in $NOT_MODELLED}
    ${spare}=    Evaluate    {int(irq) for irq in $SPARE}
    Should Be Equal    ${{ sorted($inputs | $missing | $spare) }}    ${{ list(range(${LINES_COUNT})) }}
    Should Be Empty    ${{ $inputs & $missing | $inputs & $spare | $missing & $spare }}

# --- Programs ---

Load Program
    # The initial SP, the reset vector and the handler for everything else
    ${words}=    Evaluate    [0x20040000, 0x20020201] + [${HANDLER}] * 66
    ${words}=    Evaluate    $words + [0] * (128 - len($words)) + [int(word, 0) for word in $PROGRAM]
    ${path}=    Allocate Temporary File
    Evaluate    pathlib.Path($path).write_bytes(struct.pack("<%dI" % len($words), *$words))    pathlib, struct
    Execute Command    sysbus LoadBinary @${path} 0x20020000
    Execute Command    sysbus ZeroRange 0x20030000 0x1000

Start Program
    [Arguments]    ${interrupts}=1    ${wait_for_event}=0
    Load Program
    Write    ${PRIMASK_OFF}    ${interrupts}
    Write    ${EVENT_MODE}        ${wait_for_event}
    FOR    ${core}    IN    0    1
        Execute Command    cpu${core} VectorTableOffset 0x20020000
        Execute Command    cpu${core} SP ${{ hex(0x20040000 - 0x1000 * ${core}) }}
        Execute Command    cpu${core} PC 0x20020200
        Execute Command    cpu${core} IsHalted false
    END
    Run For    0.0001

Entries
    [Arguments]    ${core}    ${exception}
    ${value}=    Read    ${COUNTERS} + 0x400 * ${core} + 4 * (${exception})
    RETURN    ${value}

Entries Should Be
    [Arguments]    ${core}    ${exception}    ${expected}
    ${value}=    Entries    ${core}    ${exception}
    Should Be Equal As Integers    ${value}    ${expected}    entries of exception ${exception} on core ${core}

Alarm Should Enter Only The Core That Enables It
    FOR    ${core}    IN    1    0
        Execute Command    Clear
        Prepare Interrupts
        Start Program
        Enable Interrupt    ${core}    0
        Write    ${TIMER_INTE}    1
        ${now}=    Read    ${TIMER_BASE} + 0x28
        Write    ${TIMER_BASE} + 0x10    ${{ $now + 200 }}
        Entries Should Be    ${core}    16    0
        Run For    0.0005
        Entries Should Be    ${core}    16    1
        Entries Should Be    ${{ 1 - ${core} }}    16    0
    END

Spare Interrupts Should Enter Their Handler
    Prepare Interrupts
    Start Program
    FOR    ${irq}    IN    @{SPARE}
        FOR    ${core}    IN    0    1
            Enable Interrupt    ${core}    ${irq}
            Entries Should Be    ${core}    16 + ${irq}    0
            Set Pending    ${core}    ${irq}
            Run For    0.00005
            Entries Should Be    ${core}    16 + ${irq}    1
        END
    END

# --- Registers of the NVIC ---

Priorities Should Have The Bits Of The Chip
    Prepare Interrupts
    ${expected}=    Evaluate    ${PRIORITY_BITS} * 0x01010101
    FOR    ${core}    IN    0    1
        Write Nvic    ${core}    ${IPR}    0xffffffff
        Nvic Should Read    ${core}    ${IPR}    ${expected}
        Write Nvic    ${core}    ${IPR} + ${LINES_COUNT} - 4    0xffffffff
        Nvic Should Read    ${core}    ${IPR} + ${LINES_COUNT} - 4    ${expected}
        # SVCall in SHPR2, PendSV and SysTick in SHPR3
        Write Nvic    ${core}    0xd1c    0xff000000
        Nvic Should Read    ${core}    0xd1c    ${PRIORITY_BITS} << 24
        Write Nvic    ${core}    0xd20    0xffff0000
        Nvic Should Read    ${core}    0xd20    ${PRIORITY_BITS} * 0x01010000
    END
    # As the cores and FreeRTOS do it, one byte
    Write    0xe000e400    0    0
    Execute Command    sysbus WriteByte 0xe000e401 0xff sysbus.cpu0
    Nvic Should Read    0    ${IPR}    ${PRIORITY_BITS} << 8

Registers Should End At The Last Line
    Prepare Interrupts
    ${lines}=    Evaluate    (1 << ${LINES_COUNT}) - 1
    FOR    ${core}    IN    0    1
        FOR    ${word}    IN RANGE    3
            ${expected}=    Evaluate    ${lines} >> 32 * ${word} & 0xffffffff
            Write Nvic    ${core}    ${ISER} + 4 * ${word}    0xffffffff
            Nvic Should Read    ${core}    ${ISER} + 4 * ${word}    ${expected}
            Nvic Should Read    ${core}    ${ICER} + 4 * ${word}    ${expected}
            Write Nvic    ${core}    ${ICER} + 4 * ${word}    0xffffffff
            Nvic Should Read    ${core}    ${ISER} + 4 * ${word}    0
            Write Nvic    ${core}    ${ISPR} + 4 * ${word}    0xffffffff
            Nvic Should Read    ${core}    ${ISPR} + 4 * ${word}    ${expected}
            Write Nvic    ${core}    ${ICPR} + 4 * ${word}    0xffffffff
            Nvic Should Read    ${core}    ${ISPR} + 4 * ${word}    0
        END
        FOR    ${line}    IN RANGE    ${LINES_COUNT}    64    4
            Write Nvic    ${core}    ${IPR} + ${line}    0xffffffff
            Nvic Should Read    ${core}    ${IPR} + ${line}    0
        END
        Nvic Should Read    ${core}    0x4    (${LINES_COUNT} - 1) // 32
    END

# --- NMI ---

Nmi Should Be Pending
    [Arguments]    ${core}    ${expected}
    ${icsr}=    Read Nvic    ${core}    ${ICSR}
    Should Be Equal As Integers    ${{ $icsr >> 31 }}    ${expected}    NMI of core ${core}

Clear Nmi
    FOR    ${core}    IN    0    1
        Write Nvic    ${core}    ${ICSR}    1 << 30
    END

Masked Line Should Raise The Nmi Until It Drops
    # Q5: also with PRIMASK set and with the interrupt disabled, which stays pending
    Prepare Interrupts
    Start Program    interrupts=0
    Set Nmi Mask    0    1
    Write    ${TIMER_INTF}    1
    Run For    0.0001
    ${first}=    Entries    0    ${NMI}
    Should Be True    ${first} > 3    ${first} entries of the NMI
    Pending Should Be    0    0 1    NMI
    Run For    0.0001
    ${second}=    Entries    0    ${NMI}
    Should Be True    ${second} > ${first} + 3
    Write    ${TIMER_INTF}    0
    Run For    0.0001
    ${last}=    Entries    0    ${NMI}
    Run For    0.0001
    Entries Should Be    0    ${NMI}    ${last}
    Entries Should Be    1    ${NMI}    0
    Entries Should Be    0    16    0

Mask Should Raise The Nmi When The Line Is Already High
    Prepare Interrupts
    Write    ${TIMER_INTF}    1
    Nmi Should Be Pending    0    0
    Set Nmi Mask    0    1
    Nmi Should Be Pending    0    1
    Nmi Should Be Pending    1    0
    Set Nmi Mask    0    0
    Clear Nmi
    Nmi Should Be Pending    0    0

Nmi Should Follow Only Its Lines
    Prepare Interrupts
    # Another line
    Set Nmi Mask    0    2
    Write    ${TIMER_INTF}    1
    Nmi Should Be Pending    0    0
    Write    ${TIMER_INTF}    0
    # Set by software
    Set Pending    0    1
    Nmi Should Be Pending    0    0
    # One of two lines drops
    Set Nmi Mask    0    3
    Write    ${TIMER_INTF}    3
    Write    ${TIMER_INTF}    1
    Clear Nmi
    Nmi Should Be Pending    0    1
    Write    ${TIMER_INTF}    0
    Clear Nmi
    Nmi Should Be Pending    0    0

Core Local Line Should Raise The Nmi Of Core 1
    Prepare Interrupts
    Start Program
    Set Nmi Mask    1    ${{ hex(1 << ${GPIO_IRQ}) }}
    Write    ${GPIO_INTF_CORE1}    1
    Run For    0.00005
    Write    ${GPIO_INTF_CORE1}    0
    ${entries}=    Entries    1    ${NMI}
    Should Be True    ${entries} > 0
    Entries Should Be    0    ${NMI}    0
    # The same interrupt of core 0
    Write    ${GPIO_INTF_CORE0}    1
    Run For    0.00005
    Entries Should Be    0    ${NMI}    0
    Run For    0.00005
    ${later}=    Entries    1    ${NMI}
    Run For    0.00005
    Entries Should Be    1    ${NMI}    ${later}

Reset Core 1
    Write    ${PSM_BASE} + 4 + ${SET}    ${{ hex(1 << ${PROC1}) }}
    Write    ${PSM_BASE} + 4 + ${CLEAR}    ${{ hex(1 << ${PROC1}) }}
    Run For    0.00001
    # It runs the bootrom now
    Execute Command    cpu1 IsHalted true

Irq 0 Of Core 1 Should Be Pending
    [Arguments]    ${expected}
    ${value}=    Read Nvic    1    ${ISPR}
    Should Be Equal As Integers    ${{ $value & 1 }}    ${expected}    IRQ 0 of core 1

Active Line Should Be Pending After A Reset Of The Core
    # Q6
    Prepare Interrupts
    Write    ${TIMER_INTF}    1
    Enable Interrupt    1    0
    Reset Core 1
    # The bootrom of core 1 writes to the FIFO, so other interrupts can be pending, too
    Irq 0 Of Core 1 Should Be Pending    1
    Nvic Should Read    1    ${ISER}    0
    Clear Pending
    Irq 0 Of Core 1 Should Be Pending    1
    Write    ${TIMER_INTF}    0
    Clear Pending
    Irq 0 Of Core 1 Should Be Pending    0

Machine Reset Should Clear The Nmi
    Prepare Interrupts
    Set Nmi Mask    0    1
    Set Nmi Mask    1    1
    Write    ${TIMER_INTF}    1
    Nmi Should Be Pending    1    1
    Execute Command    machine Reset
    Execute Command    cpu0 IsHalted true
    Execute Command    cpu1 IsHalted true
    Execute Command    sysbus.resets ReleaseAll
    FOR    ${core}    IN    0    1
        Nmi Should Be Pending    ${core}    0
        Nmi Mask Should Be    ${core}    0
        Nvic Should Read    ${core}    ${ISPR}    0
        Nvic Should Read    ${core}    ${ISPR} + 4    0
    END
    Write    ${TIMER_INTF}    1
    Nmi Should Be Pending    0    0
    Pending Should Be    0    0 1    IRQ 0 after the reset

Snapshot Should Keep Masks And Lines
    Prepare Interrupts
    Set Nmi Mask    1    1
    Write    ${TIMER_INTF}    1
    ${path}=    Allocate Temporary File
    Execute Command    Save @${path}
    Execute Command    Clear
    Execute Command    Load @${path}
    Execute Command    mach set 0
    Nmi Mask Should Be    0    0
    Nmi Mask Should Be    1    1
    Clear Nmi
    Nmi Should Be Pending    1    1
    Clear Pending
    Pending Should Be    0    0 1    IRQ 0 after Load
    Write    ${TIMER_INTF}    0
    Clear Nmi
    Clear Pending
    Nmi Should Be Pending    1    0
    Pending Should Be    0    none    IRQ 0 cleared
    Reset Core 1
    Irq 0 Of Core 1 Should Be Pending    0

# --- Events ---

Sev Should Wake The Other Core
    # Q8: a write to the FIFO alone does not
    Prepare Interrupts
    Start Program    wait_for_event=1
    Should Read    ${AWAKE}    0
    Write    ${ORDER}    1
    Run For    0.0001
    Should Read    ${ORDER}    0
    Should Read    ${AWAKE}    0
    Write    ${ORDER}    2
    Run For    0.0001
    Should Read    ${AWAKE}    1
