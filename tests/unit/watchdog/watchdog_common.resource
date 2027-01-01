*** Variables ***

# Watchdog register offsets shared by RP2040 and RP2350.
${CTRL}             0x00
${LOAD}             0x04
${REASON}           0x08
${SCRATCH0}         0x0c
${SCRATCH1}         0x10
${SCRATCH2}         0x14
${SCRATCH3}         0x18
${SCRATCH4}         0x1c
${SCRATCH5}         0x20
${SCRATCH6}         0x24
${SCRATCH7}         0x28
${TICK}             0x2c

# Register aliases of the watchdog block.
${XOR}              0x1000
${SET}              0x2000
${CLEAR}            0x3000

${TIME_MASK}        0xffffff
${TRIGGER}          0x80000000
${ENABLE}           0x40000000

*** Keywords ***

# Shared helpers for the watchdog suites. Each suite defines ${SETUP},
# ${WATCHDOG_BASE}, ${WATCHDOG}, ${PSM_BASE}, ${XOSC_BASE}, ${CLOCKS_BASE},
# ${REF_CTRL} and, on RP2350, ${TICKS_BASE}. Configure Watchdog Tick is
# chip-specific.

Prepare Watchdog
    Execute Command    include @${CURDIR}/${SETUP}
    Execute Command    sysbus.${WATCHDOG} Reset
    Configure Watchdog Tick

Read Register
    [Arguments]    ${base}    ${offset}
    ${address}=    Evaluate    hex(int("${base}", 0) + int("${offset}", 0))
    ${value}=    Execute Command    sysbus ReadDoubleWord ${address}
    RETURN    ${value.strip()}

Write Register
    [Arguments]    ${base}    ${offset}    ${value}
    ${address}=    Evaluate    hex(int("${base}", 0) + int("${offset}", 0))
    Execute Command    sysbus WriteDoubleWord ${address} ${value}

Write Watchdog
    [Arguments]    ${offset}    ${value}
    Write Register    ${WATCHDOG_BASE}    ${offset}    ${value}

Read Watchdog
    [Arguments]    ${offset}
    ${value}=    Read Register    ${WATCHDOG_BASE}    ${offset}
    RETURN    ${value}

Write Watchdog Alias
    [Arguments]    ${alias}    ${offset}    ${value}
    ${address}=    Evaluate    int("${alias}", 0) + int("${offset}", 0)
    Write Watchdog    ${address}    ${value}

Watchdog Should Be
    [Arguments]    ${offset}    ${expected}
    ${value}=    Read Watchdog    ${offset}
    Should Be Equal As Integers    ${value}    ${expected}

Watchdog Bits Should Be
    [Arguments]    ${offset}    ${mask}    ${expected}
    ${value}=    Read Watchdog    ${offset}
    ${bits}=    Evaluate    int("${value}", 0) & int("${mask}", 0)
    Should Be Equal As Integers    ${bits}    ${expected}

Reset Watchdog
    Execute Command    sysbus.${WATCHDOG} Reset

Run For
    [Arguments]    ${seconds}
    Execute Command    emulation RunFor "${seconds}"

Watchdog Time
    ${ctrl}=    Read Watchdog    ${CTRL}
    ${time}=    Evaluate    int("${ctrl}", 0) & ${TIME_MASK}
    RETURN    ${time}

Set Debug State
    [Arguments]    ${core}    ${connected}    ${halted}
    Execute Command    sysbus.cpu${core} DebuggerConnected ${connected}
    Execute Command    sysbus.cpu${core} HaltedByDebugger ${halted}

Core Is Halted
    [Arguments]    ${core}    ${expected}
    ${state}=    Execute Command    sysbus.cpu${core} IsHalted
    Should Be Equal As Strings    ${state.strip()}    ${expected}

Load Alias Should Fault
    [Arguments]    ${alias}
    Run Keyword And Expect Error    *Bus access failed with error: GenericError*    Write Watchdog Alias    ${alias}    ${LOAD}    0x000f000

# Renode reports a stop by the debugger only for a core that runs
Run Cores In A Loop
    Execute Command    sysbus WriteDoubleWord 0x20010000 0xe7fee7fe
    FOR    ${core}    IN    0    1
        Execute Command    cpu${core} PC 0x20010000
        Execute Command    cpu${core} IsHalted false
    END

# The state of a core stopped by GDB. HaltedByDebugger stays false, and the
# time of the machine runs on only without blocking
Stop Core Like Gdb
    [Arguments]    ${core}
    Execute Command    emulation SingleStepBlocking false
    Execute Command    sysbus.cpu${core} DebuggerConnected True
    Execute Command    sysbus.cpu${core} ExecutionMode SingleStep

Continue Core Like Gdb
    [Arguments]    ${core}
    Execute Command    sysbus.cpu${core} ExecutionMode Continuous
