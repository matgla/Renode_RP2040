*** Settings ***
Resource        boot_common.resource
Resource        ../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Timeout    60 seconds

*** Variables ***
${WATCHDOG_BASE}     0x400d8000
${PSM_BASE}          0x40018000
${PROC1}             24
${VECTOR_CODE}       0x10100000
${HELLO_SERIAL}      ${CURDIR}/../../pico-examples/build_pico2/hello_world/serial/hello_serial

*** Keywords ***
Prepare Boot
    Execute Command    include @${CURDIR}/boot_rp2350_unit_tests.resc

IDAU Of Core Should Be Configured
    [Arguments]        ${cpu}
    ${enabled}=        Execute Command    ${cpu} IDAUEnabled
    Should Be Equal    ${enabled.strip()}    True
    # Region 2 is the one the bootrom checks: 0x7e00-0x7fff, Non-secure callable
    ${region}=         Execute Command    ${cpu} GetIDAURegion 2
    Should Contain     ${region}    From: 0x7e00, To: 0x7fff
    Should Contain     ${region}    Is Non-secure Callable: True

Core 1 Should Wait In The Bootrom
    # wait_for_rcp_salt up to the end of the handshake with core 0
    ${pc}=             Get Number    cpu1 PC
    Should Be True     0x198 <= ${pc} < 0x22e    core 1 is at ${pc}
    # It has to sleep there. A busy loop makes the simulation many times slower.
    ${before}=         Get Number    cpu1 ExecutedInstructions
    Execute Command    emulation RunFor "0.001"
    ${after}=          Get Number    cpu1 ExecutedInstructions
    Should Be True     ${after} - ${before} < 1000    core 1 executed ${after} - ${before} instructions in 1 ms

*** Test Cases ***
# --- Behaviour that is already right ---

Should Load Bootrom Of Stepping A4
    Prepare Boot
    ${version}=        Get Number    sysbus ReadByte 0x13
    Should Be Equal As Integers    ${version}    4

Should Configure IDAU Of Both Cores
    Prepare Boot
    IDAU Of Core Should Be Configured    cpu0
    IDAU Of Core Should Be Configured    cpu1

Should Keep IDAU After Machine Reset
    Prepare Boot
    Execute Command    machine Reset
    IDAU Of Core Should Be Configured    cpu0
    IDAU Of Core Should Be Configured    cpu1

Core 1 Should Wait In The Bootrom For A Launch
    Prepare Boot
    Execute Command    cpu0 IsHalted true
    Execute Command    emulation RunFor "0.001"
    Core 1 Should Wait In The Bootrom
    Core 0 Should Have Received Zero

Core 1 Should Wait In The Bootrom After Machine Reset
    Prepare Boot
    Execute Command    cpu0 IsHalted true
    Execute Command    emulation RunFor "0.001"
    Execute Command    machine Reset
    Execute Command    cpu0 IsHalted true
    Execute Command    emulation RunFor "0.001"
    Core 1 Should Wait In The Bootrom

Checks Of The Bootrom Should Pass On Both Cores
    # Since stepping A3 the bootrom checks that reserved bits of the SAU and MPU read as zeros
    Prepare Boot
    Create Log Tester  0
    Execute Command    cpu0 VectorTableOffset 0x0
    Execute Command    emulation RunFor "0.001"
    Should Not Be In Log    rcp_panic

Bootrom Should Start A Watchdog Vector
    # The way out of the bootrom is a branch through the Secure gateways, it needs the IDAU
    Prepare Boot
    Execute Command    sysbus WriteDoubleWord ${VECTOR_CODE} 0xe7fee7fe
    Bootrom Should Start Watchdog Vector    ${VECTOR_CODE}

Watchdog Vector Boot Clears Scratch 4
    Prepare Boot
    Execute Command    sysbus WriteDoubleWord ${VECTOR_CODE} 0xe7fee7fe
    Write Watchdog Vector    ${VECTOR_CODE}
    Reboot By Watchdog
    Execute Command    emulation RunFor "0.005"
    Pc Should Be      cpu0    ${VECTOR_CODE}
    Register Should Be    ${WATCHDOG_BASE}    0x1c    0

Vector With Wrong Magic Is Ignored
    Prepare Boot
    Execute Command    sysbus WriteDoubleWord ${VECTOR_CODE} 0xe7fee7fe
    Write Watchdog Vector    ${VECTOR_CODE}    0xdeadbeef
    Start Core From Bootrom
    Execute Command    emulation RunFor "0.005"
    Pc Should Not Be In Flash    cpu0

Vector With Wrong Xor Is Ignored
    Prepare Boot
    Execute Command    sysbus WriteDoubleWord ${VECTOR_CODE} 0xe7fee7fe
    Write Watchdog Vector    ${VECTOR_CODE}    xor=0x12345678
    Start Core From Bootrom
    Execute Command    emulation RunFor "0.005"
    Pc Should Not Be In Flash    cpu0

Watchdog Reboot Twice Keeps Scratch 0
    Prepare Boot
    Write Register     ${WATCHDOG_BASE}    0x0c    0x11111111
    Reboot By Watchdog
    Execute Command    emulation RunFor "0.001"
    Reboot By Watchdog
    Execute Command    emulation RunFor "0.001"
    Register Should Be    ${WATCHDOG_BASE}    0x08    2
    Register Should Be    ${WATCHDOG_BASE}    0x0c    0x11111111

Watchdog Reboot With Unnamed Peripheral
    # SilenceRange registers a peripheral without a name; the reboot used to
    # throw KeyNotFoundException on it (BT2)
    Prepare Boot
    Execute Command    sysbus SilenceRange <0x30000000 0x1000>
    Write Register     ${WATCHDOG_BASE}    0x0c    0x11111111
    Reboot By Watchdog
    Execute Command    emulation RunFor "0.001"
    Register Should Be    ${WATCHDOG_BASE}    0x08    2
    Register Should Be    ${WATCHDOG_BASE}    0x0c    0x11111111

LoadFirmware Matches Bin
    Prepare Boot
    Execute Command    include @${CURDIR}/../../../cores/load_firmware.py
    Execute Command    loadFirmware @${HELLO_SERIAL}.elf
    Flash Should Match Bin
    ${offset}=        Evaluate    hex(len(open($HELLO_SERIAL + ".bin", "rb").read()) + 4096)
    Register Should Be    0x10000000    ${offset}    0xffffffff

BT3 Machine Reset Clears Scratch
    Prepare Boot
    Write Register     ${WATCHDOG_BASE}    0x18    0x20040000
    Execute Command    machine Reset
    Register Should Be    ${WATCHDOG_BASE}    0x18    0

BT3 Machine Reset After Watchdog Reboot Clears Reason And Scratch
    Prepare Boot
    Write Register     ${WATCHDOG_BASE}    0x18    0x20040000
    Reboot By Watchdog
    Execute Command    emulation RunFor "0.001"
    Register Should Be    ${WATCHDOG_BASE}    0x08    2
    Execute Command    machine Reset
    Register Should Be    ${WATCHDOG_BASE}    0x08    0
    Register Should Be    ${WATCHDOG_BASE}    0x18    0

BT9 LoadFirmware Keeps Flash End
    Prepare Boot
    Execute Command    include @${CURDIR}/../../../cores/load_firmware.py
    Execute Command    loadFirmware @${HELLO_SERIAL}.elf
    # .flash_end, the last IMAGE_DEF, is the last 20 bytes of the .bin file. The .bss
    # segment has the same physical address and file size 0
    ${image}=          Evaluate    open($HELLO_SERIAL + ".bin", "rb").read()
    ${offset}=         Evaluate    hex(len($image) - 20)
    ${expected}=       Evaluate    int.from_bytes($image[-20:-16], "little")
    Should Be Equal As Integers    ${expected}    0xffffded3
    Register Should Be    0x10000000    ${offset}    ${expected}

# --- Reproductions: expected behaviour, tagged robot:skip-on-failure ---

BT5 Core 0 From Address 0 Boots Flash
    [Tags]    BT5    robot:skip-on-failure
    # The .bin file, because LoadELF damages the image (BT9)
    Prepare Boot
    Execute Command    sysbus LoadBinary @${HELLO_SERIAL}.bin 0x10000000
    Start Core From Bootrom
    Execute Command    emulation RunFor "0.005"
    Pc Should Be In Flash    cpu0

BT6 Gpio Hi In Bit 27 Is Set
    [Tags]    BT6    robot:skip-on-failure
    Prepare Boot
    ${value}=          Execute Command    sysbus ReadDoubleWord 0xd0000008 sysbus.cpu0
    ${bit}=            Evaluate    (int("${value.strip()}", 0) >> 27) & 1
    Should Be Equal As Integers    ${bit}    1

BT7 Untranslated Flash Window Matches Flash
    [Tags]    BT7    robot:skip-on-failure
    Prepare Boot
    Write Register     0x10000000    0x00000    0x12345678
    ${value}=          Execute Command    sysbus ReadDoubleWord 0x1c000000
    Should Be Equal As Integers    ${value.strip()}    0x12345678

BT8 Bootram Aliases
    [Tags]    BT8    robot:skip-on-failure
    Prepare Boot
    # write 1 as a halfword to the XOR alias of 0x400e035c, read it back
    Execute Command    sysbus WriteWord 0x400e235c 1
    ${value}=          Execute Command    sysbus ReadDoubleWord 0x400e035c
    Should Be Equal As Integers    ${value.strip()}    1

BT11 Watchdog Vector Is Used With The Test Scripts
    # prepare_rp2350.resc starts core 0 from flash, so a reboot skips the bootrom
    [Tags]    BT11    robot:skip-on-failure
    Execute Command    $global.TEST_FILE=@${HELLO_SERIAL}.elf
    Execute Command    include @${CURDIR}/../../prepare_rp2350.resc
    Execute Command    sysbus WriteDoubleWord ${VECTOR_CODE} 0xe7fee7fe
    Write Watchdog Vector    ${VECTOR_CODE}
    Reboot By Watchdog
    Execute Command    emulation RunFor "0.005"
    Register Should Be    ${WATCHDOG_BASE}    0x1c    0
    Pc Should Be      cpu0    ${VECTOR_CODE}

BT14 Psm Reset Of Core 1
    [Tags]    BT14    robot:skip-on-failure
    Prepare Boot
    Set Core 1 Loop In Sram
    Reset Core 1 By Psm
    Pc Should Be In Bootrom    cpu1
    Core 0 Should Have Received Zero
