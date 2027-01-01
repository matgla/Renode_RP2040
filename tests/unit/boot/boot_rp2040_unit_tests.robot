*** Settings ***
Resource        boot_common.resource
Resource        ../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Timeout    60 seconds

*** Variables ***
${WATCHDOG_BASE}     0x40058000
${PSM_BASE}          0x40010000
${PROC1}             16
${PSM_DONE}          0x0001ffff
${PSM_WDSEL_OF_SDK}  0x0001fff3
${TICKS_BASE}        0
${VECTOR_CODE}       0x10100000
${HELLO_SERIAL}      ${CURDIR}/../../pico-examples/build/hello_world/serial/hello_serial
# Wait loop of the USB boot code
${USB_BOOT_PC}       0x2140

*** Keywords ***
Prepare Boot
    Execute Command    include @${CURDIR}/boot_rp2040_unit_tests.resc

Hold Csn Low
    # QSPI pin 1 (CSn) with the SIO function, OE set and OUT clear
    Execute Command    sysbus WriteDoubleWord 0x4001800c 5
    Execute Command    sysbus WriteDoubleWord 0xd0000040 0x2 sysbus.cpu0
    Execute Command    sysbus WriteDoubleWord 0xd0000030 0 sysbus.cpu0

*** Test Cases ***
# --- Behaviour that is already right ---

Flash Boot Through Bootrom
    Prepare Boot
    Execute Command    sysbus LoadELF @${HELLO_SERIAL}.elf
    Execute Command    cpu0 VectorTableOffset 0x0
    Execute Command    cpu1 VectorTableOffset 0x0
    Execute Command    emulation RunFor "0.02"
    Pc Should Be In Flash    cpu0

Csn Held Low Reaches Usb Code
    Prepare Boot
    Hold Csn Low
    Execute Command    emulation RunFor "0.01"
    Pc Should Be      cpu0    ${USB_BOOT_PC}

Blank Flash Reaches Usb Code
    # The bootrom tries to read boot2 for about 0.5 s before it gives up
    Prepare Boot
    Execute Command    emulation RunFor "0.7"
    Pc Should Be      cpu0    ${USB_BOOT_PC}

Vector Boot To Flash
    Prepare Boot
    Execute Command    sysbus WriteDoubleWord ${VECTOR_CODE} 0xe7fee7fe
    Bootrom Should Start Watchdog Vector    ${VECTOR_CODE}

Vector Boot To Sram
    Prepare Boot
    Execute Command    sysbus WriteDoubleWord 0x20010000 0xe7fee7fe
    Bootrom Should Start Watchdog Vector    0x20010000

Watchdog Vector Boot To Flash
    Prepare Boot
    Execute Command    sysbus WriteDoubleWord ${VECTOR_CODE} 0xe7fee7fe
    Write Watchdog Vector    ${VECTOR_CODE}
    Reboot By Watchdog
    Execute Command    emulation RunFor "0.005"
    Pc Should Be      cpu0    ${VECTOR_CODE}
    Register Should Be    0x10000000    0x100000    0xe7fee7fe

Watchdog Vector Boot Clears Scratch 4 And Keeps Scratch 0 To 3
    Prepare Boot
    Execute Command    sysbus WriteDoubleWord ${VECTOR_CODE} 0xe7fee7fe
    Write Register     ${WATCHDOG_BASE}    0x0c    0x11111111
    Write Register     ${WATCHDOG_BASE}    0x10    0x22222222
    Write Register     ${WATCHDOG_BASE}    0x14    0x33333333
    Write Register     ${WATCHDOG_BASE}    0x18    0x44444444
    Write Watchdog Vector    ${VECTOR_CODE}
    Reboot By Watchdog
    Execute Command    emulation RunFor "0.005"
    Pc Should Be      cpu0    ${VECTOR_CODE}
    Register Should Be    ${WATCHDOG_BASE}    0x0c    0x11111111
    Register Should Be    ${WATCHDOG_BASE}    0x10    0x22222222
    Register Should Be    ${WATCHDOG_BASE}    0x14    0x33333333
    Register Should Be    ${WATCHDOG_BASE}    0x18    0x44444444
    Register Should Be    ${WATCHDOG_BASE}    0x1c    0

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

Core 1 Waits In The Bootrom
    Prepare Boot
    Execute Command    cpu0 IsHalted true
    Execute Command    emulation RunFor "0.001"
    Pc Should Be      cpu1    0x182
    Core 0 Should Have Received Zero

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

Damaged Boot2 Does Not Boot
    Prepare Boot
    Execute Command    sysbus LoadELF @${HELLO_SERIAL}.elf
    Execute Command    sysbus WriteByte 0x10000000 0xff
    Execute Command    cpu0 VectorTableOffset 0x0
    Execute Command    cpu1 VectorTableOffset 0x0
    Execute Command    emulation RunFor "0.7"
    Pc Should Be      cpu0    ${USB_BOOT_PC}

Psm Reset Values
    Prepare Boot
    Register Should Be    ${PSM_BASE}    0x00    0
    Register Should Be    ${PSM_BASE}    0x04    0
    Register Should Be    ${PSM_BASE}    0x08    0

LoadFirmware Matches Bin
    Prepare Boot
    Execute Command    include @${CURDIR}/../../../cores/load_firmware.py
    Execute Command    loadFirmware @${HELLO_SERIAL}.elf
    Flash Should Match Bin
    ${offset}=        Evaluate    hex(len(open($HELLO_SERIAL + ".bin", "rb").read()) + 4096)
    Register Should Be    0x10000000    ${offset}    0xffffffff

LoadFirmware Loads A Bin File
    Prepare Boot
    Execute Command    include @${CURDIR}/../../../cores/load_firmware.py
    Execute Command    loadFirmware @${HELLO_SERIAL}.bin
    Flash Should Match Bin

LoadFirmware Starts Both Cores From The Bootrom
    Prepare Boot
    Execute Command    include @${CURDIR}/../../../cores/load_firmware.py
    Execute Command    cpu0 VectorTableOffset 0x20000000
    Execute Command    cpu1 VectorTableOffset 0x20000000
    Execute Command    loadFirmware @${HELLO_SERIAL}.elf
    Vector Table Should Be    cpu0    0
    Vector Table Should Be    cpu1    0

LoadFirmware Of A Missing File Fails And Keeps Flash
    Prepare Boot
    Execute Command    include @${CURDIR}/../../../cores/load_firmware.py
    Write Register     0x10000000    0x00000    0x12345678
    Loading Should Fail    ${CURDIR}/missing.bin
    Loading Should Fail    ${CURDIR}/missing.elf
    Register Should Be    0x10000000    0x00000    0x12345678

LoadFirmware Of A Truncated Elf Fails
    Prepare Boot
    Execute Command    include @${CURDIR}/../../../cores/load_firmware.py
    ${path}=           Evaluate    tempfile.mkstemp(suffix=".elf")[1]    tempfile
    Evaluate           open($path, "wb").write(open($HELLO_SERIAL + ".elf", "rb").read(3000))
    Loading Should Fail    ${path}
    [Teardown]         Evaluate    os.remove($path)    os

BT1 Watchdog Vector Boot To Sram
    Prepare Boot
    Execute Command    sysbus WriteDoubleWord 0x20010000 0xe7fee7fe
    Write Watchdog Vector    0x20010000
    Reboot By Watchdog
    Execute Command    emulation RunFor "0.005"
    Pc Should Be      cpu0    0x20010000
    Register Should Be    0x20000000    0x10000    0xe7fee7fe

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

BT4 Chip Erase Gives Erased Flash
    Prepare Boot
    Write Register     0x10000000    0x00000    0x12345678
    Write Register     0x10000000    0x01000    0x12345678
    # drive the W25QXX registered on xip_ssi: write enable, then chip erase
    Execute Command    python "flash = monitor.Machine['sysbus.xip_ssi.xip_flash']; flash.Transmit(0x06); flash.FinishTransmission(); flash.Transmit(0xc7); flash.FinishTransmission()"
    Register Should Be    0x10000000    0x00000    0xffffffff
    Register Should Be    0x10000000    0x01000    0xffffffff

Run Firmware Script Boots The Firmware
    Run Firmware Script Should Boot    raspberry_pico.repl    rp2040/b2.elf

Missing Bootrom Stops The Script
    Prepare Boot
    Loading Missing Bootrom Should Fail

Reset Restores The Bootrom
    Prepare Boot
    Bootrom Should Be Restored By    Execute Command    machine Reset
    Write Register    ${PSM_BASE}    0x08    ${PSM_WDSEL_OF_SDK}
    Bootrom Should Be Restored By    Reboot By Watchdog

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

BT15 Psm Done After Reset
    [Tags]    BT15
    Prepare Boot
    Register Should Be    ${PSM_BASE}    0x0c    0x0001ffff

Psm Done And Aliases
    Prepare Boot
    Register Should Be    ${PSM_BASE}    0x0c    ${PSM_DONE}
    # Reserved bits 17-31 read 0
    Write Register     ${PSM_BASE}    0x08    0xffffffff
    Register Should Be    ${PSM_BASE}    0x08    ${PSM_DONE}
    Write Register     ${PSM_BASE}    0x3008    0x0000000e
    Register Should Be    ${PSM_BASE}    0x08    0x0001fff1
    Write Register     ${PSM_BASE}    0x1008    0x0001fff3
    Register Should Be    ${PSM_BASE}    0x08    0x00000002
    # A stage forced off is not done
    Write Register     ${PSM_BASE}    0x04    0x00000100
    Register Should Be    ${PSM_BASE}    0x0c    0x0001feff
    Execute Command    machine Reset
    Register Should Be    ${PSM_BASE}    0x0c    ${PSM_DONE}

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
