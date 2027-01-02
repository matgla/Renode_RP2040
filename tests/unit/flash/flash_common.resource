*** Comments ***
Shared tests of the identification commands of W25QXX. Each suite defines ${SETUP}, ${UNIQUE_ID},
${CAPACITY}, ${DENSITY} and the keyword Flash Command, which uses the controller of its chip.
Expected values: tests/hardware/id_questions (W25Q128JV of the rig), capacities from the datasheets.

*** Keywords ***
Prepare Flash
    Execute Command    include @${CURDIR}/${SETUP}

Flash Should Answer
    [Documentation]    Sends the command and zeros, compares the bytes after the command
    [Arguments]    ${command}    ${expected}
    ${skip}=      Evaluate    len($command.split())
    ${count}=     Evaluate    len($expected.split())
    ${answer}=    Flash Command    ${command} ${{ " ".join(["00"] * ${count}) }}
    ${bytes}=     Evaluate    " ".join($answer.split()[${skip}:])
    Should Be Equal    ${bytes}    ${expected}

Device Id
    [Documentation]    One less than the capacity byte of the JEDEC ID
    ${id}=    Evaluate    "%02x" % (int("${CAPACITY}", 16) - 1)
    RETURN    ${id}

Flash Returns Its Unique Id
    # Q1: after 8 bytes the ID starts again
    Flash Should Answer    4b 00 00 00 00    ${UNIQUE_ID} ${UNIQUE_ID}

Flash Returns The SFDP Signature
    Flash Should Answer    5a 00 00 00 00    53 46 44 50 05 01 00 ff 00 05 01 10 80 00 00 ff

Flash Returns The SFDP Parameters
    # Q2: 16 words at 0x80. Only the density depends on the capacity
    Flash Should Answer    5a 00 00 80 00    e5 20 f9 ff ${DENSITY} 44 eb 08 6b 08 3b 42 bb
    Flash Should Answer    5a 00 00 90 00    fe ff ff ff ff ff 00 00 ff ff 40 eb 0c 20 0f 52
    Flash Should Answer    5a 00 00 a0 00    10 d8 00 00 36 02 a6 00 82 ea 14 c9 e9 63 76 33
    Flash Should Answer    5a 00 00 b0 00    7a 75 7a 75 f7 a2 d5 5c 19 f7 4d ff e9 30 f8 80
    # The space between and behind the tables is erased
    Flash Should Answer    5a 00 00 7e 00    ff ff e5 20
    Flash Should Answer    5a 00 00 be 00    f8 80 ff ff
    Flash Should Answer    5a 00 00 fe 00    ff ff

Status Register 2 Is Separate
    # Q3: a register is repeated as long as it is read
    Flash Should Answer    05    00 00
    Flash Should Answer    35    02 02
    Flash Should Answer    15    60 60

Manufacturer And Device Id
    # Q4: the address 1 swaps the bytes
    ${device}=    Device Id
    Flash Should Answer    90 00 00 00    ef ${device} ef ${device}
    Flash Should Answer    90 00 00 01    ${device} ef ${device} ef
    Flash Should Answer    ab 00 00 00    ${device} ${device}

JEDEC Id
    Flash Should Answer    9f    ef 40 ${CAPACITY} 00

Write Enable Is Visible In Status Register 1
    Flash Command    06
    Flash Should Answer    05    02
    Flash Should Answer    35    02
    Flash Command    04
    Flash Should Answer    05    00

Status Registers Are Written After Write Enable
    # Without a write enable the value stays
    Flash Command    31 00
    Flash Should Answer    35    02
    Flash Command    06
    Flash Command    31 00
    Flash Should Answer    35    00
    Flash Should Answer    05    00
    Flash Should Answer    15    60
    # Read-only and reserved bits stay 0: BUSY and WEL, SUS, reserved bits of register 3
    Flash Command    06
    Flash Command    01 ff
    Flash Should Answer    05    fc
    Flash Command    06
    Flash Command    31 ff
    Flash Should Answer    35    7b
    Flash Command    06
    Flash Command    11 ff
    Flash Should Answer    15    64

Status Register 1 With Two Bytes Writes Register 2
    # boot2 of RP2040 writes QE so: 01 00 02
    Flash Command    06
    Flash Command    31 00
    Flash Command    06
    Flash Command    01 00 02
    Flash Should Answer    05    00
    Flash Should Answer    35    02

Volatile Write Of A Status Register
    # 0x50 does not set WEL and is valid only for the next command
    Flash Command    50
    Flash Should Answer    05    00
    Flash Command    31 00
    Flash Should Answer    35    02
    Flash Command    50
    Flash Command    31 00
    Flash Should Answer    35    00
    Flash Command    31 02
    Flash Should Answer    35    00

Status Registers Survive A Reset Of The Chip
    # The flash keeps its supply, a reset of the microcontroller does not reach it
    Flash Command    06
    Flash Command    31 00
    Execute Command    machine Reset
    Execute Command    sysbus.resets ReleaseAll
    Flash Should Answer    35    00
