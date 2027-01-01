*** Settings ***
Resource        boot_common.resource
Resource        ../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Timeout    60 seconds

*** Variables ***
${WATCHDOG_BASE}     0x400d8000
${PSM_BASE}          0x40018000
${POWMAN_BASE}       0x40100000
# Everything except ROSC and XOSC
${PSM_WDSEL_OF_SDK}  0x01fffff3
${PROC1}             24
${PSM_DONE}          0x01ffffff
${TICKS_BASE}       0x40108000
${OTP_BASE}          0x40120000
${VECTOR_CODE}       0x10100000
${SRAM_CODE}         0x20010000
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

Reboot With Type
    # The reboot() function of the bootrom: scratch 2 and 3 are parameters, scratch 6 is the type
    [Arguments]        ${type}    ${parameter0}=0    ${parameter1}=0
    Write Register     ${WATCHDOG_BASE}    0x14    ${parameter0}
    Write Register     ${WATCHDOG_BASE}    0x18    ${parameter1}
    Write Register     ${WATCHDOG_BASE}    0x1c    0xb007c0d3
    Write Register     ${WATCHDOG_BASE}    0x20    0xfffffffe
    Write Register     ${WATCHDOG_BASE}    0x24    ${type}
    Write Register     ${WATCHDOG_BASE}    0x28    0xb007c0d3
    Reboot By Watchdog

Write Powman Vector
    # BOOT0: magic, BOOT1: (handler | 1) ^ 0x4ff83f2d, BOOT2: SP, BOOT3: handler
    [Arguments]        ${address}    ${magic}=0xb007c0d3    ${xor}=${{ (${address} | 1) ^ 0x4ff83f2d }}
    Write Register     ${POWMAN_BASE}    0xd0    ${magic}
    Write Register     ${POWMAN_BASE}    0xd4    ${xor}
    Write Register     ${POWMAN_BASE}    0xd8    0x20040000
    Write Register     ${POWMAN_BASE}    0xdc    ${{ ${address} | 1 }}

Write Flash Image Reporting Chip Reset
    # A vector table, a block with IMAGE_DEF and code that copies CHIP_RESET to 0x20040000:
    # ldr r0, [pc, #8]; ldr r1, [r0]; ldr r2, [pc, #8]; str r1, [r2]; nop; b to the nop
    ${offset}=         Set Variable    ${0}
    FOR    ${word}    IN    0x20042000    0x10000041    0xffffded3    0x10210142    0x000001ff    0    0xab123579
        Write Register     0x10000000    ${offset}    ${word}
        ${offset}=         Evaluate    ${offset} + 4
    END
    Write Register     0x10000000    0x40    0x68014802
    Write Register     0x10000000    0x44    0x60114a02
    Write Register     0x10000000    0x48    0xe7fdbf00
    Write Register     0x10000000    0x4c    0x4010002c
    Write Register     0x10000000    0x50    0x20040000

Firmware Should Report Chip Reset
    [Arguments]        ${expected}
    Execute Command    emulation RunFor "0.005"
    Pc Should Be In Flash    cpu0
    Register Should Be    0x20040000    0x0    ${expected}
    Write Register     0x20040000    0x0    0

Write Ram Image
    # Vector table, a block with IMAGE_DEF (Secure Arm executable), the code (b .) at 0x40
    [Arguments]        ${image_type}=0x10210142
    Write Register     ${SRAM_CODE}    0x00    0x20042000
    Write Register     ${SRAM_CODE}    0x04    0x20010041
    Write Register     ${SRAM_CODE}    0x08    0xffffded3
    Write Register     ${SRAM_CODE}    0x0c    ${image_type}
    Write Register     ${SRAM_CODE}    0x10    0x000001ff
    Write Register     ${SRAM_CODE}    0x14    0x00000000
    Write Register     ${SRAM_CODE}    0x18    0xab123579
    Write Register     ${SRAM_CODE}    0x40    0xe7fee7fe

Load Hello Serial
    Execute Command    include @${CURDIR}/../../../cores/load_firmware.py
    Execute Command    loadFirmware @${HELLO_SERIAL}.elf

Bootrom Should Wait For Usb
    # The code of BOOTSEL (NSBOOT) is Non-secure. There is no USB device, it waits forever
    [Arguments]        ${time}=0.03
    Execute Command    emulation RunFor "${time}"
    FOR    ${_}    IN RANGE    3
        ${pc}=         Get Number    cpu0 PC
        Should Be True     0x4780 <= ${pc} < 0x7e00    core 0 is at ${pc}
        Execute Command    emulation RunFor "0.005"
    END
    # CFSR and SFSR
    FOR    ${register}    IN    0xe000ed28    0xe000ede4
        ${faults}=     Get Number    sysbus ReadDoubleWord ${register} sysbus.cpu0
        Should Be Equal As Integers    ${faults}    0    fault in ${register}: ${faults}
    END
    # The bootrom counts pages whose lock reads back as written, hardware stops if it is not 64
    Register Should Be    ${OTP_BASE}    0x00    0xc
    Register Should Be    ${OTP_BASE}    0xfc    0xc
    Should Not Be In Log    rcp_panic

Start Loop In Sram
    # nop and a branch to it, so a test can move PC. Renode puts a core in "b ." to sleep
    Execute Command    sysbus WriteDoubleWord ${SRAM_CODE} 0xe7fdbf00
    Write Watchdog Vector    ${SRAM_CODE}
    Start Core From Bootrom
    Execute Command    emulation RunFor "0.005"
    ${pc}=             Get Number    cpu0 PC
    Should Be True     ${SRAM_CODE} <= ${pc} <= ${SRAM_CODE} + 2    core 0 is at ${pc}

Save And Load Emulation
    ${path}=           Evaluate    tempfile.mkdtemp() + "/boot.save"    modules=tempfile
    Execute Command    Save @${path}
    Execute Command    Clear
    Execute Command    Load @${path}
    Execute Command    mach set 0
    Evaluate           shutil.rmtree(os.path.dirname($path))    modules=shutil,os

Firmware Should Report A Written Coprocessor Instruction
    # Memories are scanned at every start of the machine, so the core itself has to write
    # mrc p7, #1, r0, c0, c0, #0 to 0x20030000: str r0, [r1], then bx r2
    Create Log Tester  0
    Execute Command    cpu0 SetRegister 0 0x0710ee30
    Execute Command    cpu0 SetRegister 1 0x20030000
    Execute Command    cpu0 SetRegister 2 0x20030001
    Execute Command    cpu0 PC 0x20030100
    Execute Command    emulation RunFor "0.0001"
    Wait For Log Entry    at 0x20030000 was not found by memory scan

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
    # Short, the bootrom clears a part of the boot RAM later
    Execute Command    emulation RunFor "0.000001"
    Register Should Be    ${WATCHDOG_BASE}    0x08    2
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

Watchdog Vector Boots Sram
    Prepare Boot
    Create Log Tester  0
    Write Register     ${SRAM_CODE}    0x0    0xe7fee7fe
    Write Watchdog Vector    ${SRAM_CODE}
    Reboot By Watchdog
    Execute Command    emulation RunFor "0.005"
    Pc Should Be      cpu0    ${SRAM_CODE}
    Register Should Be    ${WATCHDOG_BASE}    0x1c    0
    Should Not Be In Log    rcp_panic

Ram Image Boots
    Prepare Boot
    Create Log Tester  0
    Write Ram Image
    Reboot With Type   3    ${SRAM_CODE}    0x1000
    Execute Command    emulation RunFor "0.005"
    Pc Should Be      cpu0    0x20010040
    Vector Table Should Be    cpu0    ${SRAM_CODE}
    Should Not Be In Log    rcp_panic

Ram Image Of Risc-V Does Not Boot
    Prepare Boot
    Create Log Tester  0
    Write Ram Image    0x11010142
    Reboot With Type   3    ${SRAM_CODE}    0x1000
    Execute Command    emulation RunFor "0.02"
    Pc Should Be In Bootrom    cpu0

Blank Flash Reaches Usb Code
    # An empty flash, the bootrom tries to boot it for about 0.5 s
    Prepare Boot
    Create Log Tester  0
    Start Core From Bootrom
    Bootrom Should Wait For Usb    0.7

Flash Without Image Def Reaches Usb Code
    Prepare Boot
    Create Log Tester  0
    Execute Command    sysbus LoadBinary @${HELLO_SERIAL}.bin 0x10000000
    ${image}=          Evaluate    open($HELLO_SERIAL + ".bin", "rb").read()
    ${block}=          Evaluate    hex($image.index(bytes.fromhex("d3deffff")))
    Write Register     0x10000000    ${block}    0
    Start Core From Bootrom
    Bootrom Should Wait For Usb    0.7

Pressed Bootsel Reaches Usb Code After Machine Reset
    Prepare Boot
    Load Hello Serial
    Create Log Tester  0
    Execute Command    sysbus.sio BootselPressed true
    ${value}=          Get Number    sysbus ReadDoubleWord 0xd0000008 sysbus.cpu0
    Should Be Equal As Integers    ${value}    0xc0000000
    Execute Command    machine Reset
    Bootrom Should Wait For Usb
    # The same firmware starts when the button is released
    Execute Command    sysbus.sio BootselPressed false
    Execute Command    machine Reset
    Execute Command    emulation RunFor "0.001"
    Pc Should Be In Flash    cpu0

BT17 Pressed Bootsel Reaches Usb Code After Watchdog Reboot
    Prepare Boot
    Load Hello Serial
    Create Log Tester  0
    Execute Command    sysbus.sio BootselPressed true
    Reboot By Watchdog
    Bootrom Should Wait For Usb

BT17 Reboot To Bootsel Reaches Usb Code
    # The bootrom reboots once more with all stages in WDSEL. When WDSEL was lost, it rebooted forever
    Prepare Boot
    Load Hello Serial
    Create Log Tester  0
    Reboot With Type   2
    Bootrom Should Wait For Usb
    Register Should Be    ${PSM_BASE}    0x08    0x01fffffe

PSM Registers
    Prepare Boot
    Execute Command    cpu0 IsHalted true
    Execute Command    cpu1 IsHalted true
    Register Should Be    ${PSM_BASE}    0x00    0
    Register Should Be    ${PSM_BASE}    0x04    0
    Register Should Be    ${PSM_BASE}    0x08    0
    # Every stage is on
    Register Should Be    ${PSM_BASE}    0x0c    0x01ffffff
    # SET, CLEAR and XOR aliases of WDSEL, bits 25-31 are reserved
    Write Register     ${PSM_BASE}    0x2008    0xffffffff
    Register Should Be    ${PSM_BASE}    0x08    0x01ffffff
    Write Register     ${PSM_BASE}    0x3008    0x0000000e
    Register Should Be    ${PSM_BASE}    0x08    0x01fffff1
    Write Register     ${PSM_BASE}    0x1008    0x01fffff3
    Register Should Be    ${PSM_BASE}    0x08    0x00000002
    # A stage that is forced off is not done
    Write Register     ${PSM_BASE}    0x04    0x00000100
    Register Should Be    ${PSM_BASE}    0x0c    0x01fffeff

PSM Wdsel Survives Only A Watchdog Reboot
    Prepare Boot
    Execute Command    cpu0 IsHalted true
    Execute Command    cpu1 IsHalted true
    Write Register     ${PSM_BASE}    0x00    0x00000002
    Write Register     ${PSM_BASE}    0x08    0x00000008
    Reboot By Watchdog
    Execute Command    emulation RunFor "0.0001"
    Register Should Be    ${WATCHDOG_BASE}    0x08    2
    Register Should Be    ${PSM_BASE}    0x00    0
    Register Should Be    ${PSM_BASE}    0x08    0x00000008
    Execute Command    machine Reset
    Register Should Be    ${PSM_BASE}    0x08    0

OTP Software Locks Only Advance
    Prepare Boot
    Execute Command    cpu0 IsHalted true
    Execute Command    cpu1 IsHalted true
    Register Should Be    ${OTP_BASE}    0x04    0
    Write Register     ${OTP_BASE}    0x04    0x04040404
    Register Should Be    ${OTP_BASE}    0x04    0x4
    Write Register     ${OTP_BASE}    0x04    0x1
    Register Should Be    ${OTP_BASE}    0x04    0x5
    # The CLEAR alias can not release a lock, other pages do not change
    Write Register     ${OTP_BASE}    0x3004    0xf
    Register Should Be    ${OTP_BASE}    0x04    0x5
    Register Should Be    ${OTP_BASE}    0x08    0
    Execute Command    machine Reset
    Register Should Be    ${OTP_BASE}    0x04    0

Reset Restores The Bootrom
    Prepare Boot
    Bootrom Should Be Restored By    Execute Command    machine Reset
    Write Register    ${PSM_BASE}    0x08    ${PSM_WDSEL_OF_SDK}
    Bootrom Should Be Restored By    Reboot By Watchdog

BT20 Loaded Emulation Boots After Machine Reset
    # A snapshot has no hooks of the cores, without them RCP instructions of the bootrom fault
    Prepare Boot
    Load Hello Serial
    Execute Command    emulation RunFor "0.01"
    Save And Load Emulation
    Create Log Tester  0
    Execute Command    machine Reset
    Create Terminal Tester    sysbus.uart0
    Execute Command    emulation RunFor "0.001"
    Pc Should Be In Flash    cpu0
    Core 1 Should Wait In The Bootrom
    Wait For Line On Uart    Hello, world!    timeout=1
    # The scan of memories found everything
    Should Not Be In Log    was not found by memory scan

BT20 Coprocessor Instruction Runs Once After Load
    # mcr p0, #1, r0, c0, c0 (gpioc_lo_out_xor) and b . in SRAM. The memories were scanned before
    # and after the snapshot, with two hooks at the address the bit would change twice
    Prepare Boot
    Start Loop In Sram
    Execute Command    sysbus WriteDoubleWord 0x20030000 0x0010ee20
    Execute Command    sysbus WriteDoubleWord 0x20030004 0xe7fee7fe
    Execute Command    emulation RunFor "0.0001"
    Save And Load Emulation
    Execute Command    sysbus WriteDoubleWord 0xd0000010 0 sysbus.cpu0
    Execute Command    cpu0 SetRegister 0 0x4
    Execute Command    cpu0 PC 0x20030000
    Execute Command    emulation RunFor "0.0001"
    Pc Should Be       cpu0    0x20030004
    ${out}=            Get Number    sysbus ReadDoubleWord 0xd0000010 sysbus.cpu0
    Should Be Equal As Integers    ${out}    0x4

BT21 Coprocessor Instruction Written By Firmware Is Reported
    Prepare Boot
    Start Loop In Sram
    Execute Command    sysbus WriteDoubleWord 0x20030100 0x47106008
    Firmware Should Report A Written Coprocessor Instruction

BT20 Coprocessor Instruction Written By Firmware Is Reported After Load
    Prepare Boot
    Start Loop In Sram
    Execute Command    sysbus WriteDoubleWord 0x20030100 0x47106008
    Save And Load Emulation
    Firmware Should Report A Written Coprocessor Instruction

POWMAN Power-On Reason
    Prepare Boot
    Execute Command    cpu0 IsHalted true
    Execute Command    cpu1 IsHalted true
    # HAD_POR, VREG_CTRL and WDSEL at their reset values
    Register Should Be    ${POWMAN_BASE}    0x2c    0x00010000
    Register Should Be    ${POWMAN_BASE}    0x04    0x00008050
    Register Should Be    ${POWMAN_BASE}    0x30    0
    Register Should Be    ${POWMAN_BASE}    0xb0    0
    Register Should Be    ${POWMAN_BASE}    0x00    0

POWMAN Machine Reset Reason Clears AON
    Prepare Boot
    Execute Command    cpu0 IsHalted true
    Execute Command    cpu1 IsHalted true
    Write Register     ${POWMAN_BASE}    0xb0    0x11111111
    Write Register     ${POWMAN_BASE}    0xd0    0xb007c0d3
    Write Register     ${POWMAN_BASE}    0x04    0x5afe8051
    Write Register     ${POWMAN_BASE}    0x2c    0x5afe0001
    Execute Command    machine Reset
    # HAD_RUN_LOW, DOUBLE_TAP survives a RUN reset
    Register Should Be    ${POWMAN_BASE}    0x2c    0x00040001
    Register Should Be    ${POWMAN_BASE}    0xb0    0
    Register Should Be    ${POWMAN_BASE}    0xd0    0
    Register Should Be    ${POWMAN_BASE}    0x04    0x00008050

POWMAN Watchdog Reboot Without A Level Changes Nothing
    # Measured with tests/hardware/reset_questions, as the other levels below
    Prepare Boot
    Execute Command    cpu0 IsHalted true
    Execute Command    cpu1 IsHalted true
    Write Register     ${POWMAN_BASE}    0xb0    0x11111111
    Write Register     ${POWMAN_BASE}    0xd0    0x22222222
    Write Register     ${POWMAN_BASE}    0x2c    0x5afe0001
    Write Register     ${POWMAN_BASE}    0xa8    0x5afe0002
    Write Register     ${PSM_BASE}    0x08    ${PSM_WDSEL_OF_SDK}
    Reboot By Watchdog
    Execute Command    emulation RunFor "0.0001"
    # The reason of the last chip-level reset (power-on) stays
    Register Should Be    ${POWMAN_BASE}    0x2c    0x00010001
    Register Should Be    ${POWMAN_BASE}    0xa8    2
    Register Should Be    ${PSM_BASE}    0x08    ${PSM_WDSEL_OF_SDK}
    Register Should Be    ${POWMAN_BASE}    0xb0    0x11111111
    Register Should Be    ${POWMAN_BASE}    0xd0    0x22222222

POWMAN Wdsel Async Resets Powman
    Prepare Boot
    Execute Command    cpu0 IsHalted true
    Execute Command    cpu1 IsHalted true
    Write Register     ${POWMAN_BASE}    0xb0    0x22222222
    Write Register     ${POWMAN_BASE}    0x04    0x5afe8051
    Write Register     ${POWMAN_BASE}    0xdc    0x33333333
    Write Register     ${POWMAN_BASE}    0x2c    0x5afe0001
    Write Register     ${PSM_BASE}    0x08    ${PSM_WDSEL_OF_SDK}
    Write Register     ${POWMAN_BASE}    0x30    0x5afe0001
    Reboot By Watchdog
    Execute Command    emulation RunFor "0.0001"
    Register Should Be    ${POWMAN_BASE}    0x2c    0x00400001
    Register Should Be    ${POWMAN_BASE}    0x04    0x00008050
    Register Should Be    ${POWMAN_BASE}    0x30    0
    Register Should Be    ${POWMAN_BASE}    0xb0    0
    Register Should Be    ${POWMAN_BASE}    0xdc    0
    Register Should Be    ${PSM_BASE}    0x08    0

POWMAN Wdsel Powman Resets Powman
    Prepare Boot
    Execute Command    cpu0 IsHalted true
    Execute Command    cpu1 IsHalted true
    Write Register     ${POWMAN_BASE}    0xb0    0x22222222
    Write Register     ${POWMAN_BASE}    0x04    0x5afe8051
    Write Register     ${POWMAN_BASE}    0xdc    0x33333333
    Write Register     ${POWMAN_BASE}    0x2c    0x5afe0001
    Write Register     ${PSM_BASE}    0x08    ${PSM_WDSEL_OF_SDK}
    Write Register     ${POWMAN_BASE}    0x30    0x5afe0010
    Reboot By Watchdog
    Execute Command    emulation RunFor "0.0001"
    Register Should Be    ${POWMAN_BASE}    0x2c    0x00800001
    Register Should Be    ${POWMAN_BASE}    0x04    0x00008050
    Register Should Be    ${POWMAN_BASE}    0x30    0
    Register Should Be    ${POWMAN_BASE}    0xb0    0
    Register Should Be    ${POWMAN_BASE}    0xdc    0
    Register Should Be    ${PSM_BASE}    0x08    0

POWMAN Wdsel Swcore Keeps Everything
    Prepare Boot
    Execute Command    cpu0 IsHalted true
    Execute Command    cpu1 IsHalted true
    Write Register     ${POWMAN_BASE}    0x04    0x5afe8060
    Write Register     ${POWMAN_BASE}    0xb0    0x22222222
    Write Register     ${POWMAN_BASE}    0xdc    0x33333333
    Write Register     ${PSM_BASE}    0x08    ${PSM_WDSEL_OF_SDK}
    Write Register     ${POWMAN_BASE}    0x30    0x5afe0100
    Reboot By Watchdog
    Execute Command    emulation RunFor "0.0001"
    Register Should Be    ${POWMAN_BASE}    0x2c    0x01000000
    Register Should Be    ${POWMAN_BASE}    0x04    0x00008060
    Register Should Be    ${POWMAN_BASE}    0x30    0x100
    Register Should Be    ${POWMAN_BASE}    0xb0    0x22222222
    Register Should Be    ${POWMAN_BASE}    0xdc    0x33333333
    Register Should Be    ${PSM_BASE}    0x08    0

POWMAN Password
    Prepare Boot
    Execute Command    cpu0 IsHalted true
    Execute Command    cpu1 IsHalted true
    # Without the password the write is ignored and BADPASSWD is set
    Write Register     ${POWMAN_BASE}    0x04    0x00008060
    Register Should Be    ${POWMAN_BASE}    0x04    0x00008050
    Register Should Be    ${POWMAN_BASE}    0x00    1
    Write Register     ${POWMAN_BASE}    0x04    0x5afe8060
    Register Should Be    ${POWMAN_BASE}    0x04    0x00008060
    Register Should Be    ${POWMAN_BASE}    0x00    1
    Write Register     ${POWMAN_BASE}    0x00    0x5afe0001
    Register Should Be    ${POWMAN_BASE}    0x00    0
    # WDSEL without the password is ignored too
    Write Register     ${POWMAN_BASE}    0x30    0x10
    Register Should Be    ${POWMAN_BASE}    0x30    0

POWMAN Had Bits Are Read Only
    Prepare Boot
    Execute Command    cpu0 IsHalted true
    Execute Command    cpu1 IsHalted true
    # HAD_* sit in the password bits, so a write can only change DOUBLE_TAP
    Write Register     ${POWMAN_BASE}    0x2c    0x5afe0001
    Register Should Be    ${POWMAN_BASE}    0x2c    0x00010001
    Write Register     ${POWMAN_BASE}    0x2c    0x5afe0000
    Register Should Be    ${POWMAN_BASE}    0x2c    0x00010000
    # Without the password nothing changes and BADPASSWD is set
    Write Register     ${POWMAN_BASE}    0x2c    0x00000001
    Register Should Be    ${POWMAN_BASE}    0x2c    0x00010000
    Register Should Be    ${POWMAN_BASE}    0x00    1

POWMAN Aliases Carry Password
    Prepare Boot
    Execute Command    cpu0 IsHalted true
    Execute Command    cpu1 IsHalted true
    ${set_alias}=      Evaluate    hex(int("${POWMAN_BASE}", 0) + 0x202c)
    ${clear_alias}=    Evaluate    hex(int("${POWMAN_BASE}", 0) + 0x302c)
    Execute Command    sysbus WriteDoubleWord ${set_alias} 0x5afe0001
    Register Should Be    ${POWMAN_BASE}    0x2c    0x00010001
    Execute Command    sysbus WriteDoubleWord ${clear_alias} 0x5afe0001
    Register Should Be    ${POWMAN_BASE}    0x2c    0x00010000

POWMAN Scratch And Boot Are Unprotected
    Prepare Boot
    Execute Command    cpu0 IsHalted true
    Execute Command    cpu1 IsHalted true
    Write Register     ${POWMAN_BASE}    0xb0    0xdeadbeef
    Write Register     ${POWMAN_BASE}    0xd0    0x12345678
    Register Should Be    ${POWMAN_BASE}    0xb0    0xdeadbeef
    Register Should Be    ${POWMAN_BASE}    0xd0    0x12345678

Powman Vector Boots
    Prepare Boot
    Create Log Tester  0
    Execute Command    sysbus WriteDoubleWord ${VECTOR_CODE} 0xe7fee7fe
    Write Powman Vector    ${VECTOR_CODE}
    Start Core From Bootrom
    Execute Command    emulation RunFor "0.005"
    Pc Should Be      cpu0    ${VECTOR_CODE}
    Register Should Be    ${POWMAN_BASE}    0xd0    0
    Should Not Be In Log    rcp_panic

Powman Vector With Wrong Magic Is Ignored
    Prepare Boot
    Execute Command    sysbus WriteDoubleWord ${VECTOR_CODE} 0xe7fee7fe
    Write Powman Vector    ${VECTOR_CODE}    0xdeadbeef
    Start Core From Bootrom
    Execute Command    emulation RunFor "0.005"
    Pc Should Not Be In Flash    cpu0

Firmware Reads The Reset Reason
    # hello_reset of pico-examples does not print the reason, this image reads it after a boot
    # through the bootrom
    Prepare Boot
    Write Flash Image Reporting Chip Reset
    Start Core From Bootrom
    Firmware Should Report Chip Reset    0x00010000
    # As watchdog_reboot of the SDK, without a level in POWMAN WDSEL: the reason does not change
    Write Register     ${PSM_BASE}    0x08    ${PSM_WDSEL_OF_SDK}
    Reboot By Watchdog
    Firmware Should Report Chip Reset    0x00010000
    Execute Command    machine Reset
    Firmware Should Report Chip Reset    0x00040000
    Write Register     ${PSM_BASE}    0x08    0x01ffffff
    Write Register     ${POWMAN_BASE}    0x30    0x5afe0100
    Reboot By Watchdog
    Firmware Should Report Chip Reset    0x01000000

POWMAN Aliases Of Unprotected Registers Have 32 Bits
    Prepare Boot
    Execute Command    cpu0 IsHalted true
    Execute Command    cpu1 IsHalted true
    FOR    ${offset}    IN    0xb0    0xcc    0xd0    0xdc
        ${xor}=            Evaluate    hex(${offset} + 0x1000)
        ${set}=            Evaluate    hex(${offset} + 0x2000)
        ${clear}=          Evaluate    hex(${offset} + 0x3000)
        Write Register     ${POWMAN_BASE}    ${set}    0x12345678
        Register Should Be    ${POWMAN_BASE}    ${offset}    0x12345678
        Write Register     ${POWMAN_BASE}    ${xor}    0xff0000ff
        Register Should Be    ${POWMAN_BASE}    ${offset}    0xed345687
        Write Register     ${POWMAN_BASE}    ${clear}    0x0f00000f
        Register Should Be    ${POWMAN_BASE}    ${offset}    0xe0345680
    END
    Register Should Be    ${POWMAN_BASE}    0x00    0

POWMAN Aliases Of Protected Registers
    Prepare Boot
    Execute Command    cpu0 IsHalted true
    Execute Command    cpu1 IsHalted true
    # VREG_CTRL, reset value 0x8050
    Write Register     ${POWMAN_BASE}    0x2004    0x5afe0020
    Register Should Be    ${POWMAN_BASE}    0x04    0x8070
    Write Register     ${POWMAN_BASE}    0x1004    0x5afe0030
    Register Should Be    ${POWMAN_BASE}    0x04    0x8040
    Write Register     ${POWMAN_BASE}    0x3004    0x5afe0040
    Register Should Be    ${POWMAN_BASE}    0x04    0x8000
    Register Should Be    ${POWMAN_BASE}    0x00    0
    # Without the password
    Write Register     ${POWMAN_BASE}    0x2004    0x00000020
    Register Should Be    ${POWMAN_BASE}    0x04    0x8000
    Register Should Be    ${POWMAN_BASE}    0x00    1
    # BADPASSWD is write-one-to-clear: SET leaves it, CLEAR and XOR clear it
    Write Register     ${POWMAN_BASE}    0x2000    0x5afe0001
    Register Should Be    ${POWMAN_BASE}    0x00    1
    Write Register     ${POWMAN_BASE}    0x3000    0x5afe0001
    Register Should Be    ${POWMAN_BASE}    0x00    0
    Write Register     ${POWMAN_BASE}    0x04    0
    Write Register     ${POWMAN_BASE}    0x1000    0x5afe0001
    Register Should Be    ${POWMAN_BASE}    0x00    0

POWMAN Timer Self-Clearing Bits Read Zero
    # RUN and ALARM_ENAB stay, CLEAR, USE_LPOSC, USE_XOSC and USE_GPIO_1KHZ do not
    Prepare Boot
    Execute Command    cpu0 IsHalted true
    Execute Command    cpu1 IsHalted true
    Write Register     ${POWMAN_BASE}    0x88    0x5afe0716
    Register Should Be    ${POWMAN_BASE}    0x88    0x12

POWMAN Bootdis Next Blocks The Vector After A Chip Level Reset
    Prepare Boot
    Write Register     ${POWMAN_BASE}    0xa8    0x5afe0002
    # Software can not clear NEXT, the bootrom clears NOW with such a write
    Write Register     ${POWMAN_BASE}    0xa8    0x5afe0001
    Register Should Be    ${POWMAN_BASE}    0xa8    2
    Write Register     ${POWMAN_BASE}    0x30a8    0x5afe0002
    Register Should Be    ${POWMAN_BASE}    0xa8    2
    Execute Command    sysbus WriteDoubleWord ${SRAM_CODE} 0xe7fee7fe
    Write Powman Vector    ${SRAM_CODE}
    Write Register     ${PSM_BASE}    0x08    0x01ffffff
    Write Register     ${POWMAN_BASE}    0x30    0x5afe0100
    Reboot By Watchdog
    # NEXT has moved to NOW
    Execute Command    emulation RunFor "0.000001"
    Register Should Be    ${POWMAN_BASE}    0xa8    1
    # The bootrom ignores the vector and clears NOW
    Execute Command    emulation RunFor "0.005"
    Pc Should Be In Bootrom    cpu0
    Register Should Be    ${POWMAN_BASE}    0xa8    0

POWMAN Chip Level Reset Clears The Watchdog
    # Datasheet 7.3.3: such a reset resets the watchdog with its scratch registers
    FOR    ${level}    IN    0x0001    0x0010    0x0100    0x1000
        Prepare Boot
        Execute Command    cpu0 IsHalted true
        Execute Command    cpu1 IsHalted true
        Write Register     ${WATCHDOG_BASE}    0x0c    0x77777777
        Write Register     ${PSM_BASE}    0x08    0x01ffffff
        Write Register     ${POWMAN_BASE}    0x30    ${{ 0x5afe0000 | ${level} }}
        Reboot By Watchdog
        Execute Command    emulation RunFor "0.000001"
        Register Should Be    ${WATCHDOG_BASE}    0x0c    0
        Register Should Be    ${WATCHDOG_BASE}    0x08    0
        Execute Command    Clear
    END

POWMAN Wdsel Needs Clocks In Psm Wdsel
    # Without CLOCKS or an earlier stage in PSM WDSEL a level in POWMAN has no effect
    FOR    ${stages}    ${reason}    ${scratch}    IN
    ...    0x00000000    0x00010000    0x77777777
    ...    0x01ffffc0    0x00010000    0x77777777
    ...    0x00000020    0x00800000    0
    ...    0x00000001    0x00800000    0
        Prepare Boot
        Execute Command    cpu0 IsHalted true
        Execute Command    cpu1 IsHalted true
        Write Register     ${WATCHDOG_BASE}    0x0c    0x77777777
        Write Register     ${PSM_BASE}    0x08    ${stages}
        Write Register     ${POWMAN_BASE}    0x30    0x5afe0010
        Reboot By Watchdog
        Execute Command    emulation RunFor "0.000001"
        Register Should Be    ${POWMAN_BASE}    0x2c    ${reason}
        Register Should Be    ${WATCHDOG_BASE}    0x0c    ${scratch}
        Execute Command    Clear
    END

Powman Vector Boots After Watchdog Reboot
    Prepare Boot
    Create Log Tester  0
    Execute Command    sysbus WriteDoubleWord ${SRAM_CODE} 0xe7fee7fe
    Write Powman Vector    ${SRAM_CODE}
    Write Register     ${PSM_BASE}    0x08    ${PSM_WDSEL_OF_SDK}
    Reboot By Watchdog
    Execute Command    emulation RunFor "0.005"
    Pc Should Be      cpu0    ${SRAM_CODE}
    Register Should Be    ${POWMAN_BASE}    0xd0    0
    Should Not Be In Log    rcp_panic

BT14 Psm Reset Of Core 1
    [Tags]    BT14
    Prepare Boot
    Set Core 1 Loop In Sram
    Reset Core 1 By Psm
    Pc Should Be In Bootrom    cpu1
    Core 0 Should Have Received Zero
    # Reset again: core 1 waits in the bootrom and can be launched again
    Reset Core 1 By Psm
    Pc Should Be In Bootrom    cpu1
    Core 0 Should Have Received Zero

Psm Keeps Core 1 Off
    Prepare Boot
    Set Core 1 Loop In Sram
    ${bit}=           Evaluate    1 << int("${PROC1}", 0)
    ${expected}=     Evaluate    int("${PSM_DONE}", 0) & ~${bit}
    ${set_alias}=    Evaluate    hex(int("${PSM_BASE}", 0) + 0x2004)
    Execute Command  sysbus WriteDoubleWord ${set_alias} ${bit}
    Core Is Halted   cpu1
    Pc Should Be     cpu1    0x20010010
    Register Should Be    ${PSM_BASE}    0x04    ${bit}
    Register Should Be    ${PSM_BASE}    0x0c    ${expected}
    Execute Command  emulation RunFor "0.001"
    Pc Should Be     cpu1    0x20010010
    Core Is Halted   cpu1

Psm Reset Of Core 1 Does Not Disturb Core 0
    Prepare Boot
    Execute Command    sysbus WriteDoubleWord 0x20020000 0x20042000
    Execute Command    sysbus WriteDoubleWord 0x20020004 0x20020011
    Execute Command    sysbus WriteDoubleWord 0x20020010 0xe7fe
    Execute Command    sysbus.cpu0 VectorTableOffset 0x20020000
    Set Core 1 Loop In Sram Running Core 0
    Pc Should Be      cpu0    0x20020010
    Reset Core 1 By Psm
    Pc Should Be      cpu0    0x20020010
    Pc Should Be In Bootrom    cpu1

Firmware Resets And Launches Core 1
    Prepare Boot
    Firmware Should Reset And Launch Core 1

Psm Second Force Off Before The Reset
    Prepare Boot
    Psm Should Keep Core 1 Off After A Second Force Off

Psm Machine Reset With Core 1 Off
    Prepare Boot
    Machine Reset Should Start Core 1 Forced Off
