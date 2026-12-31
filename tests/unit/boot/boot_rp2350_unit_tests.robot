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

QMI Reset Values
    Prepare Boot
    # TXEMPTY and RXEMPTY are set: both FIFOs are empty
    Register Should Be    0x400d0000    0x00    0x01810800
    Register Should Be    0x400d0000    0x0c    0x40000004
    Register Should Be    0x400d0000    0x14    0x0000a003
    Register Should Be    0x400d0000    0x1c    0x0000a002
    Register Should Be    0x400d0000    0x34    0x04000000
    Register Should Be    0x400d0000    0x40    0x04000c00
    Register Should Be    0x400d0000    0x50    0x04000c00

QMI Jedec Id
    # As W25Q32 on Pico 2, 4 MB: EF 40 16
    Prepare Boot
    Write Register    0x400d0000    0x00    0x01800005
    Write Register    0x400d0000    0x04    0x0010009f
    Write Register    0x400d0000    0x04    0x00000000
    Write Register    0x400d0000    0x04    0x00000000
    Write Register    0x400d0000    0x04    0x00000000
    Register Should Be    0x400d0000    0x08    0x000000ef
    Register Should Be    0x400d0000    0x08    0x00000040
    Register Should Be    0x400d0000    0x08    0x00000016
    Write Register    0x400d0000    0x00    0x01800000

QMI 16-Bit Frame And NoPush
    Prepare Boot
    Write Register    0x400d0000    0x00    0x01800005
    # command byte with NOPUSH: no answer is pushed
    Write Register    0x400d0000    0x04    0x0010009f
    ${value}=         Read Register    0x400d0000    0x00
    Should Be True    int("${value}", 0) & 0x00010000 == 0x00010000    RXEMPTY is set after NOPUSH
    # 16-bit frame: low byte first, EF then 40
    Write Register    0x400d0000    0x04    0x00040000
    Register Should Be    0x400d0000    0x08    0x000040ef
    Write Register    0x400d0000    0x00    0x01800000

QMI Erase And Program Sector
    Prepare Boot
    # write enable, then 4K sector erase at address 0
    Write Register    0x400d0000    0x00    0x01800005
    Write Register    0x400d0000    0x04    0x00100006
    Write Register    0x400d0000    0x00    0x01800000
    Write Register    0x400d0000    0x00    0x01800005
    Write Register    0x400d0000    0x04    0x00100020
    Write Register    0x400d0000    0x04    0x00100000
    Write Register    0x400d0000    0x04    0x00100000
    Write Register    0x400d0000    0x04    0x00100000
    Write Register    0x400d0000    0x00    0x01800000
    Register Should Be    0x10000000    0x00000    0xffffffff
    # write enable, then page program 0x11223344 at address 0
    Write Register    0x400d0000    0x00    0x01800005
    Write Register    0x400d0000    0x04    0x00100006
    Write Register    0x400d0000    0x00    0x01800000
    Write Register    0x400d0000    0x00    0x01800005
    Write Register    0x400d0000    0x04    0x00100002
    Write Register    0x400d0000    0x04    0x00100000
    Write Register    0x400d0000    0x04    0x00100000
    Write Register    0x400d0000    0x04    0x00100000
    Write Register    0x400d0000    0x04    0x00000044
    Write Register    0x400d0000    0x04    0x00000033
    Write Register    0x400d0000    0x04    0x00000022
    Write Register    0x400d0000    0x04    0x00000011
    Write Register    0x400d0000    0x00    0x01800000
    Register Should Be    0x10000000    0x00000    0x11223344

QMI CS1 Reads 0xff
    Prepare Boot
    Write Register    0x400d0000    0x00    0x01800009
    Write Register    0x400d0000    0x04    0x0010009f
    Write Register    0x400d0000    0x04    0x00000000
    Register Should Be    0x400d0000    0x08    0x000000ff
    Write Register    0x400d0000    0x00    0x01800000

QMI Aliases
    Prepare Boot
    # SET alias of DIRECT_CSR: set EN, read back
    Execute Command    sysbus WriteDoubleWord 0x400d2000 1
    Register Should Be    0x400d0000    0x00    0x01810801
    # CLEAR alias: clear EN
    Execute Command    sysbus WriteDoubleWord 0x400d3000 1
    Register Should Be    0x400d0000    0x00    0x01810800

QMI Full RX Fifo Stalls The Interface
    # Answers are never dropped: records wait in the TX FIFO until DIRECT_RX is read
    Prepare Boot
    Write Register    0x10000000    0x0    0x44332211
    Write Register    0x10000000    0x4    0x88776655
    Write Register    0x400d0000    0x00    0x01800005
    Write Register    0x400d0000    0x04    0x00100003
    Write Register    0x400d0000    0x04    0x00140000
    Write Register    0x400d0000    0x04    0x00100000
    FOR    ${_}    IN RANGE    6
        Write Register    0x400d0000    0x04    0x00000000
    END
    # 2 records in the TX FIFO, BUSY, 4 answers in the RX FIFO, RXFULL
    Register Should Be    0x400d0000    0x00    0x01922007
    FOR    ${expected}    IN    0x11    0x22    0x33    0x44    0x55    0x66
        Register Should Be    0x400d0000    0x08    ${expected}
    END
    Register Should Be    0x400d0000    0x00    0x01810805

QMI Preloaded Command Runs When Enabled
    # The bootrom writes a command to the TX FIFO first and sets EN with the chip select later
    Prepare Boot
    Write Register    0x400d0000    0x04    0x0010009f
    Write Register    0x400d0000    0x04    0x00000000
    # TXLEVEL 2, not BUSY
    Register Should Be    0x400d0000    0x00    0x01812000
    Write Register    0x400d0000    0x00    0x01800005
    Register Should Be    0x400d0000    0x00    0x01840805
    Register Should Be    0x400d0000    0x08    0x000000ef

QMI Without Chip Select Reads 0xff
    Prepare Boot
    Write Register    0x400d0000    0x00    0x01800001
    Write Register    0x400d0000    0x04    0x0000009f
    Register Should Be    0x400d0000    0x08    0x000000ff

QMI Machine Reset Restores Registers
    Prepare Boot
    Write Register    0x400d0000    0x00    0x3fc00005
    Write Register    0x400d0000    0x04    0x00000005
    Write Register    0x400d0000    0x34    0x00000001
    Execute Command    machine Reset
    Register Should Be    0x400d0000    0x00    0x01810800
    Register Should Be    0x400d0000    0x34    0x04000000

BT5 Core 0 From Address 0 Boots Flash
    # The .bin file, because LoadELF damages the image (BT9)
    Prepare Boot
    Create Log Tester  0
    Create Terminal Tester    sysbus.uart0
    Execute Command    sysbus LoadBinary @${HELLO_SERIAL}.bin 0x10000000
    Start Core From Bootrom
    Execute Command    emulation RunFor "0.001"
    Pc Should Be In Flash    cpu0
    Wait For Line On Uart    Hello, world!    timeout=1
    Should Not Be In Log    rcp_panic
    # boot_diagnostic of the bootrom: image launched, the block loop is valid
    ${diagnostic}=     Get Number    sysbus ReadWord 0x400e035c
    Should Be Equal As Integers    ${diagnostic}    0x500d

LoadFirmware Image Boots Through The Bootrom
    Prepare Boot
    Execute Command    include @${CURDIR}/../../../cores/load_firmware.py
    Execute Command    loadFirmware @${HELLO_SERIAL}.elf
    Execute Command    emulation RunFor "0.001"
    Pc Should Be In Flash    cpu0

BT6 Gpio Hi In Reads Released Bootsel
    Prepare Boot
    ${value}=          Get Number    sysbus ReadDoubleWord 0xd0000008 sysbus.cpu0
    Should Be Equal As Integers    ${value}    0xc8000000

BT7 Windows Of The XIP Address Space
    Prepare Boot
    Create Log Tester  0
    # Flash without cache and translation
    Write Register     0x10000000    0x0    0x12345678
    Register Should Be    0x1c000000    0x0    0x12345678
    # Cache used as SRAM
    Write Register     0x13ffc000    0x3ffc    0x87654321
    Register Should Be    0x13ffc000    0x3ffc    0x87654321
    # Cache maintenance
    Execute Command    sysbus WriteByte 0x1bffc000 3
    Register Should Be    0x18000000    0x3ffc000    0
    Should Not Be In Log    non existing peripheral

BT8 Bootram Aliases
    Prepare Boot
    # 32 bits: XOR, SET, CLEAR
    Write Register     0x400e0000    0x100    0xff00ff00
    Write Register     0x400e1000    0x100    0x0ff00ff0
    Register Should Be    0x400e0000    0x100    0xf0f0f0f0
    Write Register     0x400e2000    0x100    0x0000000f
    Register Should Be    0x400e0000    0x100    0xf0f0f0ff
    Write Register     0x400e3000    0x100    0xf0000000
    Register Should Be    0x400e0000    0x100    0x00f0f0ff
    # 16 and 8 bits change only their bytes, the bootrom writes its diagnostics so
    Execute Command    sysbus WriteWord 0x400e2102 0x0f00
    Register Should Be    0x400e0000    0x100    0x0ff0f0ff
    Execute Command    sysbus WriteByte 0x400e3101 0xf0
    Register Should Be    0x400e0000    0x100    0x0ff000ff
    Execute Command    sysbus WriteByte 0x400e1103 0xff
    Register Should Be    0x400e0000    0x100    0xf0f000ff
    # Reads through an alias
    Register Should Be    0x400e2000    0x100    0xf0f000ff

Bootram Survives A Reboot
    Prepare Boot
    Execute Command    cpu0 IsHalted true
    Execute Command    cpu1 IsHalted true
    Write Register     0x400e0000    0x100    0x12345678
    Reboot By Watchdog
    Register Should Be    0x400e0000    0x100    0x12345678

BT16 Mpu Aliases Select The Region By MPU_RNR
    # MPU_RBAR_An and MPU_RLAR_An belong to region (MPU_RNR & ~3) + n. The bootrom uses them
    # with MPU_RNR = 3. Renode writes them to the right region only when MPU_RNR is 0.
    Prepare Boot
    FOR    ${selected}    ${first}    IN    0    0    3    0    4    4    6    4
        Execute Command    sysbus WriteDoubleWord 0xe000ed98 ${selected} sysbus.cpu0
        FOR    ${alias}    IN RANGE    1    4
            ${rbar}=       Evaluate    hex(0xe000ed9c + 8 * ${alias})
            ${rlar}=       Evaluate    hex(0xe000eda0 + 8 * ${alias})
            ${value}=      Evaluate    hex(0x10000001 + 0x100000 * ${selected} + 0x1000 * ${alias})
            Execute Command    sysbus WriteDoubleWord ${rbar} ${value} sysbus.cpu0
            Execute Command    sysbus WriteDoubleWord ${rlar} ${value} sysbus.cpu0
            ${read}=       Get Number    sysbus ReadDoubleWord ${rbar} sysbus.cpu0
            Should Be Equal As Integers    ${read}    ${value}
            # The alias does not change MPU_RNR
            ${rnr}=        Get Number    sysbus ReadDoubleWord 0xe000ed98 sysbus.cpu0
            Should Be Equal As Integers    ${rnr}    ${selected}
            Execute Command    sysbus WriteDoubleWord 0xe000ed98 ${{ ${first} + ${alias} }} sysbus.cpu0
            ${read}=       Get Number    sysbus ReadDoubleWord 0xe000ed9c sysbus.cpu0
            Should Be Equal As Integers    ${read}    ${value}
            ${read}=       Get Number    sysbus ReadDoubleWord 0xe000eda0 sysbus.cpu0
            Should Be Equal As Integers    ${read}    ${value}
            Execute Command    sysbus WriteDoubleWord 0xe000ed98 ${selected} sysbus.cpu0
        END
    END

BT11 Watchdog Vector Is Used With The Test Scripts
    # A reboot has to go through the bootrom, prepare_rp2350.resc must not skip it
    Execute Command    $global.TEST_FILE=@${HELLO_SERIAL}.elf
    Execute Command    include @${CURDIR}/../../prepare_rp2350.resc
    Execute Command    sysbus WriteDoubleWord ${VECTOR_CODE} 0xe7fee7fe
    Write Watchdog Vector    ${VECTOR_CODE}
    Reboot By Watchdog
    Execute Command    emulation RunFor "0.005"
    Register Should Be    ${WATCHDOG_BASE}    0x1c    0
    Pc Should Be      cpu0    ${VECTOR_CODE}

Test Scripts Can Start Core 0 From Flash
    # With $boot_from_flash the vector is ignored, a reset starts from flash, too
    Execute Command    $global.TEST_FILE=@${HELLO_SERIAL}.elf
    Execute Command    $boot_from_flash=true
    Execute Command    include @${CURDIR}/../../prepare_rp2350.resc
    Vector Table Should Be    cpu0    0x10000000
    Vector Table Should Be    cpu1    0
    Execute Command    machine Reset
    Execute Command    emulation RunFor "0.00001"
    Pc Should Be In Flash    cpu0

Run Firmware Script Boots The Firmware
    Run Firmware Script Should Boot    raspberry_pico2.repl    rp2350/bootrom-combined.bin

Missing Bootrom Stops The Script
    Prepare Boot
    Loading Missing Bootrom Should Fail

# --- Reproductions: expected behaviour, tagged robot:skip-on-failure ---

BT14 Psm Reset Of Core 1
    [Tags]    BT14    robot:skip-on-failure
    Prepare Boot
    Set Core 1 Loop In Sram
    Reset Core 1 By Psm
    Pc Should Be In Bootrom    cpu1
    Core 0 Should Have Received Zero
