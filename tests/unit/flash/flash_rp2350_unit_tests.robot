*** Settings ***
Resource        flash_common.resource
Resource        ../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Setup      Prepare Flash
Test Teardown   Execute Command    Clear
Test Timeout    60 seconds

*** Variables ***
${SETUP}            flash_rp2350_unit_tests.resc
# `uniqueId` of xip_flash is not set in the .repl, this is the default
${UNIQUE_ID}        e6 61 a4 c1 23 45 67 16
${CAPACITY}         16
${DENSITY}          ff ff ff 01

*** Keywords ***
Flash Command
    [Arguments]    ${bytes}
    ${answer}=    Execute Command    qmi_command "${bytes}"
    RETURN    ${answer.strip()}

*** Test Cases ***
Flash Returns Its Unique Id
    [Tags]    F1    robot:skip-on-failure
    Flash Returns Its Unique Id

Flash Returns The SFDP Signature
    [Tags]    F2    robot:skip-on-failure
    Flash Returns The SFDP Signature

Flash Returns The SFDP Parameters
    [Tags]    F2    robot:skip-on-failure
    Flash Returns The SFDP Parameters

Status Register 2 Is Separate
    [Tags]    F3    robot:skip-on-failure
    Status Register 2 Is Separate

Manufacturer And Device Id
    [Tags]    F5    robot:skip-on-failure
    Manufacturer And Device Id

JEDEC Id
    JEDEC Id

Write Enable Is Visible In Status Register 1
    [Tags]    F3
    Write Enable Is Visible In Status Register 1

Status Registers Are Written After Write Enable
    [Tags]    F3    robot:skip-on-failure
    Status Registers Are Written After Write Enable

Status Register 1 With Two Bytes Writes Register 2
    [Tags]    F3    robot:skip-on-failure
    Status Register 1 With Two Bytes Writes Register 2

Volatile Write Of A Status Register
    [Tags]    F3    robot:skip-on-failure
    Volatile Write Of A Status Register

Status Registers Survive A Reset Of The Chip
    [Tags]    F3
    Status Registers Survive A Reset Of The Chip

OTP Data Has The Chip Id
    [Tags]    F6    robot:skip-on-failure
    # Q5: rows 0-3, the low half of CHIPID first. Raw rows have 6 bits of ECC above the data
    OTP Word Should Be    0x40130000    0x89abcdef
    OTP Word Should Be    0x40130004    0x01234567
    OTP Word Should Be    0x40138000    0x89abcdef
    ${half}=    Execute Command    sysbus ReadWord 0x40130002
    Should Be Equal As Integers    ${half.strip()}    0x89ab
    OTP Word Should Be    0x40134000    0x18cdef
    OTP Word Should Be    0x4013c00c    0x210123

OTP ECC Is The One Of The Chip
    [Tags]    F6    robot:skip-on-failure
    # Calculated with otp_calculate_ecc of picotool, which gives the ECC of all 8 measured rows (Q5)
    Execute Command    sysbus.otp ChipId 0x5aa51234
    OTP Word Should Be    0x40134000    0x191234
    OTP Word Should Be    0x40134004    0x3a5aa5

Other OTP Rows Are Blank
    FOR    ${address}    IN    0x40130018    0x40130020    0x40131ffc    0x40134030    0x40137ffc    0x40138090    0x4013fffc
        OTP Word Should Be    ${address}    0
    END

*** Keywords ***
OTP Word Should Be
    [Arguments]    ${address}    ${expected}
    ${value}=    Execute Command    sysbus ReadDoubleWord ${address}
    Should Be Equal As Integers    ${value.strip()}    ${expected}
