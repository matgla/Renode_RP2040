*** Settings ***
Resource        ../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Setup      Prepare Otp
Test Teardown   Execute Command    Clear
Test Timeout    60 seconds

*** Variables ***
# "Measured" means tests/hardware/otp_questions on RP2350, everything that needs programming is from the datasheet
${OTP}                 0x40120000
${DATA}                0x40130000
${RAW}                 0x40134000
${GUARDED}             0x40138000
${RAW_GUARDED}         0x4013c000
${XOR}                 0x1000
${SET}                 0x2000
${CLEAR}               0x3000

${SBPI_INSTR}          0x100
${SBPI_STATUS}         0x124
${USR}                 0x128
${CRT_KEY_W0}          0x138
${CRITICAL}            0x148
${KEY_VALID}           0x14c
${DEBUGEN}             0x150
${DEBUGEN_LOCK}        0x154
${ARCHSEL}             0x158
${BOOTDIS}             0x160
${INTR}                0x164
${INTE}                0x168
${INTF}                0x16c
${INTS}                0x170

${WATCHDOG_BASE}       0x400d8000
${TICKS_BASE}          0x40108000

${ALL_ONES}            0xffffffff
${NOT_PERMITTED}       0xfffffffc
${UNSUPPORTED_MODIFICATION}    0xffffffee
${BUFFER}              0x20030000
${RESULT}              0x20030100
${SRAM_CODE}           0x20010000
${OTP_IRQ}             38
@{CALL_OTP_ACCESS}     0x104ff244    0x22162104    0x47908812    0x46204603    0x46324629    0x60384798    0xe7fdbf00

*** Keywords ***
Prepare Otp
    Execute Command    include @${CURDIR}/otp_rp2350_unit_tests.resc

Read
    [Arguments]        ${address}    ${width}=DoubleWord
    ${value}=          Execute Command    sysbus Read${width} ${{ hex(int(str($address), 0)) }}
    ${value}=          Convert To Integer    ${value.strip()}
    RETURN             ${value}

Write
    [Arguments]        ${address}    ${value}
    Execute Command    sysbus WriteDoubleWord ${{ hex(int(str($address), 0)) }} ${{ hex(int(str($value), 0)) }}

Should Read
    [Arguments]        ${address}    ${expected}    ${width}=DoubleWord
    ${value}=          Read    ${address}    ${width}
    Should Be Equal As Integers    ${value}    ${expected}

Register Should Be
    [Arguments]        ${offset}    ${expected}
    Should Read        ${{ ${OTP} + ${offset} }}    ${expected}

Write Register
    [Arguments]        ${offset}    ${value}    ${alias}=0
    Write              ${{ ${OTP} + ${offset} + ${alias} }}    ${value}

Ecc Row Should Be
    [Arguments]        ${row}    ${expected}
    Should Read        ${{ ${DATA} + 2 * ${row} }}    ${expected}    Word

Raw Row Should Be
    [Arguments]        ${row}    ${expected}
    Should Read        ${{ ${RAW} + 4 * ${row} }}    ${expected}

Should Be Bus Fault
    [Arguments]        ${command}
    Run Keyword And Expect Error    *Bus access failed with error: GenericError*    Execute Command    ${command}

Read Should Fault
    [Arguments]        ${address}
    Should Be Bus Fault    sysbus ReadDoubleWord ${{ hex(${address}) }}

Read As Core 0 In State
    [Arguments]        ${secure}    ${address}
    Execute Command    cpu0 SecureState ${secure}
    ${value}=          Execute Command    sysbus ReadDoubleWord ${{ hex(${address}) }} cpu0
    Execute Command    cpu0 SecureState true
    ${value}=          Convert To Integer    ${value.strip()}
    RETURN             ${value}

Load Rows
    # One "row value" per argument, as a board that is programmed before its first start
    [Arguments]        @{lines}
    ${directory}=      Evaluate    tempfile.mkdtemp()    modules=tempfile
    Evaluate           open($directory + "/rows.txt", "w").write("\\n".join($lines))
    Execute Command    sysbus.otp LoadRows @${directory}/rows.txt
    Evaluate           shutil.rmtree($directory)    modules=shutil

Program Row With Sbpi
    # The instructions of otp_access: address and data to the DAP, then start and stop of the PMC
    [Arguments]        ${row}    ${value}
    Write Register     ${USR}    0
    Write Register     ${SBPI_INSTR}    ${{ 0x7002fc00 | ${row} & 0xff }}
    Write Register     ${SBPI_INSTR}    ${{ 0x7002fd00 | ${row} >> 8 }}
    Write Register     ${SBPI_INSTR}    ${{ 0x7002c000 | ${value} & 0xff }}
    Write Register     ${SBPI_INSTR}    ${{ 0x7002c100 | ${value} >> 8 & 0xff }}
    Write Register     ${SBPI_INSTR}    ${{ 0x7002e000 | ${value} >> 16 }}
    Write Register     ${SBPI_INSTR}    0x603a0100
    Write Register     ${SBPI_INSTR}    0x603a0200
    Write Register     ${USR}    1

Start Core 0 In Sram
    # A watchdog vector boot, so that the bootrom has initialised its state. Core 0 waits in a loop then
    Write              ${SRAM_CODE}    0xe7fdbf00
    Write              ${{ ${WATCHDOG_BASE} + 0x1c }}    0xb007c0d3
    Write              ${{ ${WATCHDOG_BASE} + 0x20 }}    ${{ (${SRAM_CODE} | 1) ^ 0x4ff83f2d }}
    Write              ${{ ${WATCHDOG_BASE} + 0x24 }}    0x20040000
    Write              ${{ ${WATCHDOG_BASE} + 0x28 }}    ${{ ${SRAM_CODE} | 1 }}
    Execute Command    cpu0 VectorTableOffset 0x0
    Execute Command    cpu0 IsHalted false
    Execute Command    emulation RunFor "0.005"
    ${pc}=             Execute Command    cpu0 PC
    Should Be True     ${SRAM_CODE} <= ${pc.strip()} <= ${SRAM_CODE} + 2    core 0 is at ${pc}
    # rom_func_lookup('O', 'A'), then otp_access(r4, r5, r6), the result to the address in r7
    ${offset}=         Set Variable    ${0x100}
    FOR    ${word}    IN    @{CALL_OTP_ACCESS}
        Write          ${{ ${SRAM_CODE} + ${offset} }}    ${word}
        ${offset}=     Evaluate    ${offset} + 4
    END

Otp Access
    [Arguments]        ${row}    ${length}    ${flags}=0
    Write              ${RESULT}    0x12345678
    Execute Command    cpu0 SetRegister 4 ${BUFFER}
    Execute Command    cpu0 SetRegister 5 ${length}
    Execute Command    cpu0 SetRegister 6 ${{ hex(${row} | ${flags}) }}
    Execute Command    cpu0 SetRegister 7 ${RESULT}
    Execute Command    cpu0 PC ${{ hex(${SRAM_CODE} + 0x100) }}
    Execute Command    emulation RunFor "0.002"
    ${result}=         Read    ${RESULT}
    RETURN             ${result}

Otp Access Should Return
    [Arguments]        ${expected}    ${row}    ${length}    ${flags}=0
    ${result}=         Otp Access    ${row}    ${length}    ${flags}
    Should Be Equal As Integers    ${result}    ${expected}

*** Test Cases ***
# --- Reads ---

Blank Row Reads Zero Through All Windows
    # Measured, Q2
    Should Read        ${{ ${DATA} + 2 * 0xf00 }}    0
    Should Read        ${{ ${RAW} + 4 * 0xf00 }}    0
    Should Read        ${{ ${GUARDED} + 2 * 0xf00 }}    0
    Should Read        ${{ ${RAW_GUARDED} + 4 * 0xf00 }}    0

Number Of Gpios Row
    Ecc Row Should Be    0x18    30

Ecc Window Has Two Rows In A Word
    # Row 0 in bits 15:0. Default chipId of the model
    Should Read        ${DATA}    0x23456789
    Should Read        ${{ ${DATA} + 4 }}    0x2350a4c1
    Should Read        ${GUARDED}    0x23456789

Raw Row Has The Ecc Bits
    # Measured, Q4: 48 is stored as 0x030030
    Load Rows          0x18 ecc 48
    Raw Row Should Be    0x18    0x030030
    Should Read        ${{ ${RAW_GUARDED} + 4 * 0x18 }}    0x030030

Narrow Reads Return Their Bytes
    # Measured, Q2
    Load Rows          0x18 ecc 48
    Should Read        ${{ ${DATA} + 0x30 }}    0x30    Word
    Should Read        ${{ ${DATA} + 0x32 }}    0    Word
    Should Read        ${{ ${DATA} + 0x31 }}    0    Byte
    Should Read        ${{ ${RAW} + 0x62 }}    0x3    Word
    Should Read        ${{ ${RAW} + 0x62 }}    0x3    Byte

Info Crc Matches
    # Measured, Q3: not reflected, over the bytes 0x00-0x6b of OTP_DATA
    ${words}=          Evaluate    []
    FOR    ${offset}    IN RANGE    0    0x6c    4
        ${word}=       Read    ${{ ${DATA} + ${offset} }}
        ${words}=      Evaluate    $words + [$word]
    END
    ${bytes}=          Evaluate    b"".join(x.to_bytes(4, "little") for x in $words)
    ${crc}=            Evaluate    functools.reduce(lambda crc, byte: functools.reduce(lambda c, _: (c << 1 ^ (0x04c11db7 if c >> 31 else 0)) & 0xffffffff, range(8), crc ^ byte << 24), $bytes, 0xffffffff) ^ 0xffffffff    modules=functools
    Should Read        ${{ ${DATA} + 0x6c }}    ${crc}

Lock Rows Of A New Chip
    # Measured, Q1
    Raw Row Should Be    0xf80    0x3f3f3f
    Raw Row Should Be    0xf81    0x151515
    Raw Row Should Be    0xf83    0x040404
    Raw Row Should Be    0xf85    0x040404
    Raw Row Should Be    0xf87    0
    Raw Row Should Be    0xffd    0x040404
    Raw Row Should Be    0xfff    0x141414

Row With One Error Is Corrected
    # Measured, Q4: row 0xf83 is 0x040404
    Should Read        ${{ ${DATA} + 2 * 0xf82 }}    0x05040000
    Should Read        ${{ ${GUARDED} + 2 * 0xf82 }}    0x05040000

Row With Two Errors Faults Only Through The Guarded Window
    # Measured, Q4: row 0xf80 is 0x3f3f3f
    Should Read        ${{ ${DATA} + 2 * 0xf80 }}    0x15053f37
    Read Should Fault    ${GUARDED} + 2 * 0xf80

Inverted Row Is Read Inverted
    # Bit repair by polarity: ~0x030030
    Load Rows          0x400 0xfcffcf
    Ecc Row Should Be    0x400    0x30

Read Beyond The Populated Data Faults
    # Measured, Q5
    Read Should Fault    ${DATA} + 0x2000
    Read Should Fault    ${DATA} + 0x2030
    Read Should Fault    ${GUARDED} + 0x2030

Write To The Data Faults
    Should Be Bus Fault    sysbus WriteDoubleWord ${DATA} 0
    Should Be Bus Fault    sysbus WriteWord ${RAW} 0
    Should Be Bus Fault    sysbus WriteByte ${GUARDED} 0

Read Without Dctrl Faults
    Write Register     ${USR}    0
    Read Should Fault    ${DATA}
    Read Should Fault    ${RAW}
    Register Should Be    ${INTR}    0x4
    Write Register     ${USR}    1
    Should Read        ${DATA}    0x23456789

# --- Registers ---

Registers After Reset
    # Measured, Q7. 0x130 and 0x174 have no name in the datasheet
    Register Should Be    ${USR}    0x1
    Register Should Be    0x12c    0xf7
    Register Should Be    0x130    0x3000
    Register Should Be    0x134    0x0fff0000
    Register Should Be    ${SBPI_STATUS}    0x801000
    Register Should Be    ${CRITICAL}    0
    Register Should Be    ${KEY_VALID}    0x1
    FOR    ${offset}    IN    ${DEBUGEN}    ${DEBUGEN_LOCK}    ${ARCHSEL}    0x15c    ${BOOTDIS}    ${INTR}    ${INTE}    ${INTF}    ${INTS}
        Register Should Be    ${offset}    0
    END
    Register Should Be    0x174    0x4f545043

Registers Repeat Every 16 KB
    # Measured, Q5
    Should Read        0x40124000    0x5
    Should Read        0x40124128    0x1
    Should Read        0x40128128    0x1
    Should Read        0x4012c128    0x1

Debug Enable Can Be Locked
    Write Register     ${DEBUGEN}    0x1
    Write Register     ${DEBUGEN_LOCK}    0x3
    Write Register     ${DEBUGEN}    0xffffffff
    Register Should Be    ${DEBUGEN}    0x10d
    Write Register     ${DEBUGEN_LOCK}    0
    Register Should Be    ${DEBUGEN_LOCK}    0x3

# --- Locks ---

Software Locks Of A New Chip
    # Measured, Q1
    Register Should Be    ${{ 4 * 0 }}    0x5
    Register Should Be    ${{ 4 * 1 }}    0x4
    Register Should Be    ${{ 4 * 2 }}    0x4
    Register Should Be    ${{ 4 * 3 }}    0
    Register Should Be    ${{ 4 * 61 }}    0
    Register Should Be    ${{ 4 * 62 }}    0x4
    Register Should Be    ${{ 4 * 63 }}    0x4

Software Lock Can Only Advance
    # Measured, Q6: the written value is ORed also through the aliases
    Write Register     ${{ 4 * 60 }}    0x1
    Write Register     ${{ 4 * 60 }}    0
    Register Should Be    ${{ 4 * 60 }}    0x1
    # The bootrom writes the value to all bytes
    Write Register     ${{ 4 * 58 }}    0x01010101
    Register Should Be    ${{ 4 * 58 }}    0x1
    Write Register     ${{ 4 * 58 }}    0x5    ${XOR}
    Register Should Be    ${{ 4 * 58 }}    0x5
    Write Register     ${{ 4 * 58 }}    0xf    ${CLEAR}
    Register Should Be    ${{ 4 * 58 }}    0xf

Read Only Page Can Be Read
    Write Register     ${{ 4 * 60 }}    0x1
    Should Read        ${{ ${DATA} + 2 * 60 * 64 }}    0

Software Lock Hides A Page
    # Measured, Q6
    Write Register     0    0x3
    Should Read        ${{ ${DATA} + 0x30 }}    ${ALL_ONES}
    Register Should Be    ${INTR}    0x8
    Write Register     ${INTR}    0x1e
    Register Should Be    ${INTR}    0
    Should Read        ${{ ${RAW} + 0x60 }}    ${ALL_ONES}
    Should Read        ${{ ${DATA} + 2 * 0x40 }}    0

Lock Value 2 Hides A Page
    # Measured, Q6
    Write Register     ${{ 4 * 59 }}    0x2
    Register Should Be    ${{ 4 * 59 }}    0x2
    Should Read        ${{ ${RAW} + 4 * 59 * 64 }}    ${ALL_ONES}

Guarded Read Of A Locked Page Faults
    # Measured, Q6
    Write Register     0    0x3
    Read Should Fault    ${GUARDED} + 0x30
    Read Should Fault    ${RAW_GUARDED} + 0x60

Lock Words Can Always Be Read
    # Measured, Q6
    Write Register     ${{ 4 * 62 }}    0x3
    Write Register     ${{ 4 * 63 }}    0x3
    Raw Row Should Be    0xf83    0x040404

Non-secure Code Has Its Own Lock
    Write Register     ${{ 4 * 0 }}    0xc
    ${value}=          Read As Core 0 In State    true    ${DATA}
    Should Be Equal As Integers    ${value}    0x23456789
    ${value}=          Read As Core 0 In State    false    ${DATA}
    Should Be Equal As Integers    ${value}    ${ALL_ONES}
    Register Should Be    ${INTR}    0x10

Non-secure Code Can Not Change The Secure Lock
    Execute Command    cpu0 SecureState false
    Execute Command    sysbus WriteDoubleWord ${{ hex(${OTP} + 4 * 5) }} 0xf cpu0
    Should Be Bus Fault    sysbus WriteDoubleWord ${{ hex(${OTP} + ${SBPI_INSTR}) }} 0 cpu0
    Should Be Bus Fault    sysbus ReadDoubleWord ${{ hex(${OTP} + ${INTR}) }} cpu0
    Execute Command    cpu0 SecureState true
    Register Should Be    ${{ 4 * 5 }}    0xc

Hard Lock Is Read At Reset
    # PAGE5_LOCK1: LOCK_S = 3 in two of three copies, LOCK_NS = 1 in one of them
    Program Row With Sbpi    ${{ 0xf80 + 2 * 5 + 1 }}    0x000703
    Register Should Be    ${{ 4 * 5 }}    0
    Execute Command    machine Reset
    Register Should Be    ${{ 4 * 5 }}    0x3
    Should Read        ${{ ${RAW} + 4 * 5 * 64 }}    ${ALL_ONES}

Reset Clears Software Locks And Keeps The Rows
    Program Row With Sbpi    0x400    0x123456
    Write Register     ${{ 4 * 16 }}    0xf
    Execute Command    machine Reset
    Register Should Be    ${{ 4 * 16 }}    0
    Raw Row Should Be    0x400    0x123456

Page With A Key Opens After The Key Is Written
    # Key 2 is 0x00000004000000030000000200000001. Page 20: write key 2, no read key, inaccessible without the key. Page 21: read key 2
    Load Rows          0xf50 ecc 1    0xf52 ecc 2    0xf54 ecc 3    0xf56 ecc 4    0xf7a 0x010101
    ...                ${{ 0xf80 + 2 * 20 }} 0x424242    ${{ 0xf80 + 2 * 21 }} 0x505050    0x500 0x111111    0x540 0x222222
    Register Should Be    ${KEY_VALID}    0x5
    Raw Row Should Be    0x500    ${ALL_ONES}
    Raw Row Should Be    0x540    ${ALL_ONES}
    FOR    ${word}    IN RANGE    4
        Write Register    ${{ ${CRT_KEY_W0} + 4 * ${word} }}    ${{ ${word} + 1 }}
    END
    Register Should Be    ${CRT_KEY_W0}    0
    Raw Row Should Be    0x500    0x111111
    Raw Row Should Be    0x540    0x222222
    Program Row With Sbpi    0x500    0x222222
    Raw Row Should Be    0x500    0x333333
    # The read key does not allow programming
    Program Row With Sbpi    0x540    0x111111
    Raw Row Should Be    0x540    0x222222
    Write Register     ${CRT_KEY_W0}    0
    Raw Row Should Be    0x500    ${ALL_ONES}

Valid Key Can Not Be Read
    Load Rows          0xf50 ecc 1    0xf58 ecc 1    0xf7a 0x010101
    Raw Row Should Be    0xf50    ${ALL_ONES}
    Raw Row Should Be    0xf7a    ${ALL_ONES}
    Ecc Row Should Be    0xf58    1

Rma Flag Hides User Pages
    Load Rows          0xffe 0x808080
    Raw Row Should Be    0x400    ${ALL_ONES}
    Raw Row Should Be    0x080    0
    Ecc Row Should Be    0x18    30

Critical Flags Need Three Of Eight Rows
    Load Rows          0x40 0x6    0x43 0x4    0x47 0x4    0x38 0x2    0x39 0x2    0x3f 0x2
    Register Should Be    ${CRITICAL}    0x20004

Architecture Follows The Critical Flags
    Load Rows          0x40 0x8    0x41 0x8    0x42 0x8
    Register Should Be    ${ARCHSEL}    0x3
    Load Rows          0x40 0x9    0x41 0x9    0x42 0x9
    Register Should Be    ${ARCHSEL}    0
    Write Register     ${ARCHSEL}    0x3
    Register Should Be    ${ARCHSEL}    0

# --- Programming ---

Programmed Bits Can Not Be Cleared
    Program Row With Sbpi    0x400    0x00ff00
    Program Row With Sbpi    0x400    0x0f000f
    Raw Row Should Be    0x400    0x0fff0f

Locked Page Can Not Be Programmed
    Write Register     ${{ 4 * 16 }}    0x1
    Program Row With Sbpi    0x400    0x1
    Raw Row Should Be    0x400    0
    Register Should Be    ${INTR}    0x2
    # Page 0 is read only on every chip
    Program Row With Sbpi    0x20    0x1
    Raw Row Should Be    0x20    0

Lock Word Is Protected By Its Own Lock
    Write Register     ${{ 4 * 5 }}    0x1
    Program Row With Sbpi    ${{ 0xf80 + 2 * 5 + 1 }}    0x010101
    Raw Row Should Be    ${{ 0xf80 + 2 * 5 + 1 }}    0
    Program Row With Sbpi    ${{ 0xf80 + 2 * 6 + 1 }}    0x010101
    Raw Row Should Be    ${{ 0xf80 + 2 * 6 + 1 }}    0x010101

Interrupt Reaches Both Cores
    Execute Command    sysbus WriteDoubleWord 0xe000e104 ${{ hex(1 << (${OTP_IRQ} - 32)) }} cpu0
    Write Register     0    0x3
    Should Read        ${DATA}    ${ALL_ONES}
    Register Should Be    ${INTS}    0
    Write Register     ${INTE}    0x8
    Register Should Be    ${INTS}    0x8
    FOR    ${core}    IN    0    1
        ${pending}=    Execute Command    sysbus ReadDoubleWord 0xe000e204 cpu${core}
        Should Be Equal As Integers    ${{ int($pending.strip(), 0) >> (${OTP_IRQ} - 32) & 1 }}    1
    END
    Write Register     ${INTR}    0x8
    Register Should Be    ${INTS}    0
    Write Register     ${INTF}    0x2
    Register Should Be    ${INTS}    0x2
    Register Should Be    ${INTR}    0

Otp Access Programs A Row
    Start Core 0 In Sram
    Write              ${BUFFER}    0x6f6c6c65
    Otp Access Should Return    0    0x400    4    0x30000
    Should Read        ${{ ${DATA} + 2 * 0x400 }}    0x6f6c6c65
    Write              ${BUFFER}    0
    Otp Access Should Return    0    0x400    4    0x20000
    Should Read        ${BUFFER}    0x6f6c6c65

Otp Access Refuses To Clear Bits
    Start Core 0 In Sram
    Write              ${BUFFER}    0x0000ff
    Otp Access Should Return    0    0x410    4    0x10000
    Write              ${BUFFER}    0x0000fe
    Otp Access Should Return    ${UNSUPPORTED_MODIFICATION}    0x410    4    0x10000
    Raw Row Should Be    0x410    0xff

Otp Access Inverts A Row With A Wrong Bit
    # Bit repair by polarity of the bootrom: bit 0 is set already, 0x30 has it clear
    Load Rows          0x410 0x000001
    Start Core 0 In Sram
    Write              ${BUFFER}    0x30
    Otp Access Should Return    0    0x410    2    0x30000
    Raw Row Should Be    0x410    0xfcffcf
    Ecc Row Should Be    0x410    0x30

Otp Access Respects A Lock
    # Measured, Q8
    Start Core 0 In Sram
    Write Register     ${{ 4 * 59 }}    0x3
    Otp Access Should Return    ${NOT_PERMITTED}    ${{ 59 * 64 }}    4    0x20000
    Write Register     ${{ 4 * 16 }}    0x1
    Otp Access Should Return    ${NOT_PERMITTED}    0x400    4    0x30000

Boot Ignores The Vector After Bootdis Next
    Write Register     ${BOOTDIS}    0x2
    Execute Command    machine Reset
    Register Should Be    ${BOOTDIS}    0x1
    Run Keyword And Expect Error    core 0 is at*    Start Core 0 In Sram
    # The bootrom clears it, so the next vector works
    Register Should Be    ${BOOTDIS}    0

# --- Content ---

Saved Rows Can Be Loaded
    ${directory}=      Evaluate    tempfile.mkdtemp()    modules=tempfile
    Program Row With Sbpi    0x400    0x123456
    Execute Command    sysbus.otp SaveRows @${directory}/otp.txt
    Execute Command    Clear
    Prepare Otp
    Raw Row Should Be    0x400    0
    Execute Command    sysbus.otp LoadRows @${directory}/otp.txt
    Raw Row Should Be    0x400    0x123456
    Should Read        ${DATA}    0x23456789
    Evaluate           shutil.rmtree($directory)    modules=shutil

File With An Error Changes Nothing
    FOR    ${line}    IN    0x1000 0    0x400 0x1000000    0x400 ecc 0x10000    0x400    0x400 x    0x400 raw 1
        Run Keyword And Expect Error    *line 2: expected*    Load Rows    0x401 0x1    ${line}
        Raw Row Should Be    0x401    0
    END

Persistent File Survives A Restart
    ${directory}=      Evaluate    tempfile.mkdtemp()    modules=tempfile
    ${platform}=       Set Variable    otp: Miscellaneous.RP2350OTP @ sysbus ${OTP} { address: ${OTP}; chipId: 0x1122334455667788; numGpios: 48; persistentFile: \\"${directory}/otp.txt\\" }
    Execute Command    mach create "first"
    Execute Command    machine LoadPlatformDescriptionFromString "${platform}"
    Should Read        ${DATA}    0x55667788
    Raw Row Should Be    0x18    0x030030
    Program Row With Sbpi    0x400    0x123456
    Execute Command    mach create "second"
    Execute Command    machine LoadPlatformDescriptionFromString "${platform}"
    Raw Row Should Be    0x400    0x123456
    Evaluate           shutil.rmtree($directory)    modules=shutil

Snapshot Keeps Rows And Locks
    Program Row With Sbpi    0x400    0x123456
    Write Register     ${{ 4 * 17 }}    0x3
    ${directory}=      Evaluate    tempfile.mkdtemp()    modules=tempfile
    Execute Command    Save @${directory}/otp.save
    Execute Command    Clear
    Execute Command    Load @${directory}/otp.save
    Execute Command    mach set 0
    Evaluate           shutil.rmtree($directory)    modules=shutil
    Raw Row Should Be    0x400    0x123456
    Raw Row Should Be    0x440    ${ALL_ONES}
