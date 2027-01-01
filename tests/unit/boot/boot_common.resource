*** Keywords ***

# Shared helpers for the boot suites. The chip-specific .robot file defines
# ${WATCHDOG_BASE}, ${PSM_BASE} and ${PROC1} (the FRCE_OFF bit of core 1),
# and ${HELLO_SERIAL}, the path of the example without its extension. Unlike in other suites the cores run here.

Get Number
    [Arguments]        ${command}
    ${text}=           Execute Command    ${command}
    ${value}=          Convert To Integer    ${text.strip()}
    RETURN             ${value}

Read Register
    [Arguments]        ${base}    ${offset}
    ${address}=        Evaluate    hex(int("${base}", 0) + int("${offset}", 0))
    ${value}=          Execute Command    sysbus ReadDoubleWord ${address}
    RETURN             ${value.strip()}

Write Register
    [Arguments]        ${base}    ${offset}    ${value}
    ${address}=        Evaluate    hex(int("${base}", 0) + int("${offset}", 0))
    Execute Command    sysbus WriteDoubleWord ${address} ${value}

Register Should Be
    [Arguments]        ${base}    ${offset}    ${expected}
    ${value}=          Read Register    ${base}    ${offset}
    Should Be Equal As Integers    ${value}    ${expected}

Pc Should Be
    [Arguments]        ${cpu}    ${expected}
    ${pc}=             Get Number    ${cpu} PC
    Should Be Equal As Integers    ${pc}    ${expected}

Pc Should Be In Flash
    [Arguments]        ${cpu}
    ${pc}=             Get Number    ${cpu} PC
    Should Be True     0x10000000 <= ${pc} < 0x11000000    ${cpu} is at ${pc}

Pc Should Be In Bootrom
    [Arguments]        ${cpu}
    ${pc}=             Get Number    ${cpu} PC
    Should Be True     ${pc} < 0x8000    ${cpu} is at ${pc}

Pc Should Not Be In Flash
    [Arguments]        ${cpu}
    ${pc}=             Get Number    ${cpu} PC
    Should Be True     ${pc} < 0x10000000    ${cpu} is at ${pc}

Start Core From Bootrom
    Execute Command    cpu0 VectorTableOffset 0x0

Write Watchdog Vector
    # scratch 4: magic, scratch 5: (handler | 1) ^ 0x4ff83f2d,
    # scratch 6: SP, scratch 7: handler
    [Arguments]        ${address}    ${magic}=0xb007c0d3    ${xor}=${{ (${address} | 1) ^ 0x4ff83f2d }}
    Write Register     ${WATCHDOG_BASE}    0x1c    ${magic}
    Write Register     ${WATCHDOG_BASE}    0x20    ${xor}
    Write Register     ${WATCHDOG_BASE}    0x24    0x20040000
    Write Register     ${WATCHDOG_BASE}    0x28    ${{ ${address} | 1 }}

Reboot By Watchdog
    # A real reboot needs the watchdog tick on RP2350 too. Do not change
    # PSM.WDSEL here: some tests intentionally select zero or a custom level.
    IF    ${TICKS_BASE} == 0
        Write Register     ${WATCHDOG_BASE}    0x2c    0x20c
    ELSE
        Write Register     ${TICKS_BASE}    0x34    12
        Write Register     ${TICKS_BASE}    0x30    1
    END
    Write Register     ${WATCHDOG_BASE}    0x00    0x80000000

Bootrom Should Start Watchdog Vector
    [Arguments]        ${address}
    Write Watchdog Vector    ${address}
    Start Core From Bootrom
    Execute Command    emulation RunFor "0.005"
    Pc Should Be      cpu0    ${address}

Core 0 Should Have Received Zero
    # Core 1 sends 0 when it enters its wait loop in the bootrom, multicore_reset_core1 waits for it
    ${status}=         Get Number    sysbus ReadDoubleWord 0xd0000050 sysbus.cpu0
    Should Be True     ${status} & 1    FIFO of core 0 is empty
    ${value}=          Get Number    sysbus ReadDoubleWord 0xd0000058 sysbus.cpu0
    Should Be Equal As Integers    ${value}    0

Flash Should Match Bin
    # The flash image after loadFirmware must be byte-for-byte the .bin file
    Execute Command    python "bin = [ord(c) for c in open('${HELLO_SERIAL}.bin', 'rb').read()]; flash = list(monitor.Machine['sysbus'].ReadBytes(0x10000000, len(bin))); assert flash == bin, 'flash differs from .bin'"

Vector Table Should Be
    [Arguments]        ${cpu}    ${expected}
    ${value}=          Get Number    ${cpu} VectorTableOffset
    Should Be Equal As Integers    ${value}    ${expected}

Loading Should Fail
    # The command itself has to fail, a printed error does not stop a script in the console
    [Arguments]        ${path}
    Run Keyword And Expect Error    *Command 'loadFirmware*failed*    Execute Command    loadFirmware @${path}

Run Firmware Script Should Boot
    # run_firmware.resc is for both chips, two variables select one
    [Arguments]        ${platform_file}    ${bootrom_file}
    Execute Command    $platform_file=@${CURDIR}/../../../boards/${platform_file}
    Execute Command    $bootrom_file=@${CURDIR}/../../../bootroms/${bootrom_file}
    Execute Command    $global.FIRMWARE=@${HELLO_SERIAL}.elf
    Execute Command    include @${CURDIR}/../../../run_firmware.resc
    Create Terminal Tester    sysbus.uart0
    Wait For Line On Uart    Hello, world!    timeout=1

Bootrom Should Be Restored By
    # Hardware ignores writes to the ROM. A core writes directly to the memory of the model,
    # the damage has to disappear with a reset. Words 0 and 4: SP and the reset handler
    [Arguments]        ${reset_keyword}    @{arguments}
    Execute Command    cpu0 IsHalted true
    Execute Command    cpu1 IsHalted true
    @{expected}=       Create List
    FOR    ${offset}    IN    0x0    0x4    0x14
        ${value}=      Read Register    0x0    ${offset}
        @{expected}=    Create List    @{expected}    ${value}
        Write Register    0x0    ${offset}    0x20000004
    END
    Run Keyword        ${reset_keyword}    @{arguments}
    Execute Command    emulation RunFor "0.0001"
    FOR    ${offset}    ${value}    IN ZIP    ${{ ["0x0", "0x4", "0x14"] }}    ${expected}
        Register Should Be    0x0    ${offset}    ${value}
    END
    Pc Should Be In Bootrom    cpu0
    Pc Should Be In Bootrom    cpu1

Loading Missing Bootrom Should Fail
    Run Keyword And Expect Error    *Command 'loadBootrom*failed*    Execute Command    loadBootrom @${CURDIR}/missing.bin
    Run Keyword And Expect Error    *Command 'loadBootrom*failed*    Execute Command    loadBootrom @${CURDIR}/missing.elf

Set Core 1 Loop In Sram
    # vector table at 0x20010000: SP, then the loop at 0x20010010 (b .)
    Execute Command    sysbus WriteDoubleWord 0x20010000 0x20042000
    Execute Command    sysbus WriteDoubleWord 0x20010004 0x20010011
    Execute Command    sysbus WriteDoubleWord 0x20010010 0xe7fe
    Execute Command    sysbus.cpu1 VectorTableOffset 0x20010000
    Execute Command    cpu0 IsHalted true
    Execute Command    emulation RunFor "0.001"
    Pc Should Be      cpu1    0x20010010

Reset Core 1 By Psm
    # FRCE_OFF PROC1: set through the SET alias, then clear through the
    # CLEAR alias, which resets the core and starts it from the bootrom
    ${bit}=           Evaluate    1 << int("${PROC1}", 0)
    ${set_alias}=     Evaluate    hex(int("${PSM_BASE}", 0) + 0x2004)
    ${clear_alias}=   Evaluate    hex(int("${PSM_BASE}", 0) + 0x3004)
    Execute Command   sysbus WriteDoubleWord ${set_alias} ${bit}
    Execute Command   sysbus WriteDoubleWord ${clear_alias} ${bit}
    Execute Command   emulation RunFor "0.001"

Set Core 1 Loop In Sram Running Core 0
    # Like Set Core 1 Loop In Sram, but core 0 keeps running
    Execute Command    sysbus WriteDoubleWord 0x20010000 0x20042000
    Execute Command    sysbus WriteDoubleWord 0x20010004 0x20010011
    Execute Command    sysbus WriteDoubleWord 0x20010010 0xe7fe
    Execute Command    sysbus.cpu1 VectorTableOffset 0x20010000
    Execute Command    emulation RunFor "0.001"
    Pc Should Be      cpu1    0x20010010

Core Is Halted
    [Arguments]        ${cpu}
    ${halted}=        Execute Command    ${cpu} IsHalted
    Should Be Equal    ${halted.strip()}    True

Set Reset Core 1 Program
    # reset_core1.S, core 0 starts it from its vector table at 0x20020000
    @{words}=          Create List
    ...    0x20042000    0x20020029    0x00000000    0x00000000    0x00000000    0x00000000
    ...    0x00000001    0x20020000    0x20041000    0x2002009d    0x6804481f    0x4e1f6845
    ...    0x481f2700    0x68205025    0xd0fc4228    0x5025481d    0xf825f000    0xd11e2800
    ...    0x4b1b2200    0x2b00589b    0x6d30d105    0xd3010840    0xe7fa6db0    0x6d30bf40
    ...    0xd3fc0880    0xbf406573    0xf811f000    0xd1eb4298    0x2a183204    0x3701d1e9
    ...    0x68084910    0xd1fc42b8    0xd1d62f03    0x4f0ee001    0x604f490c    0x6d30e7fe
    ...    0xd2010840    0xe7fabf20    0x47706db0    0x68084907    0x60083001    0x0000e7fe
    ...    0x20020008    0xd0000000    0x00002000    0x00003000    0x20020010    0x20030000
    ...    0x00000bad
    FOR    ${index}    ${word}    IN ENUMERATE    @{words}
        Write Register    0x20020000    ${{ hex(4 * ${index}) }}    ${word}
    END
    Write Register     0x20020000    0x08    ${{ hex(${PSM_BASE} + 4) }}
    Write Register     0x20020000    0x0c    ${{ hex(1 << ${PROC1}) }}
    Execute Command    sysbus.cpu0 VectorTableOffset 0x20020000

Firmware Should Reset And Launch Core 1
    Set Reset Core 1 Program
    Execute Command    emulation RunFor "0.01"
    Register Should Be    0x20030000    0x4    3
    Register Should Be    0x20030000    0x0    3
    # Core 1 runs the code of the last launch
    Pc Should Be In Sram    cpu1

Psm Should Keep Core 1 Off After A Second Force Off
    # The reset started by clearing FRCE_OFF is executed at the next synchronisation, core 1 may
    # not run when the bit is set again before it
    Set Core 1 Loop In Sram
    Execute Command    sysbus WriteDoubleWord ${{ hex(${PSM_BASE} + 0x2004) }} ${{ 1 << ${PROC1} }}
    Execute Command    sysbus WriteDoubleWord ${{ hex(${PSM_BASE} + 0x3004) }} ${{ 1 << ${PROC1} }}
    Execute Command    sysbus WriteDoubleWord ${{ hex(${PSM_BASE} + 0x2004) }} ${{ 1 << ${PROC1} }}
    Execute Command    emulation RunFor "0.001"
    Core Is Halted     cpu1
    Execute Command    sysbus WriteDoubleWord ${{ hex(${PSM_BASE} + 0x3004) }} ${{ 1 << ${PROC1} }}
    Execute Command    emulation RunFor "0.001"
    Core 0 Should Have Received Zero

Machine Reset Should Start Core 1 Forced Off
    Set Core 1 Loop In Sram
    Execute Command    sysbus WriteDoubleWord ${{ hex(${PSM_BASE} + 0x2004) }} ${{ 1 << ${PROC1} }}
    Execute Command    machine Reset
    Execute Command    cpu0 IsHalted true
    Execute Command    emulation RunFor "0.001"
    Register Should Be    ${PSM_BASE}    0x04    0
    Pc Should Be In Bootrom    cpu1
    Core 0 Should Have Received Zero

Pc Should Be In Sram
    [Arguments]        ${cpu}
    ${pc}=             Get Number    ${cpu} PC
    Should Be True     0x20000000 <= ${pc} < 0x20082000    ${cpu} is at ${pc}
