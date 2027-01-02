*** Settings ***
Resource        flash_common.resource
Resource        ../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Setup      Prepare Flash
Test Teardown   Execute Command    Clear
Test Timeout    60 seconds

*** Variables ***
${SETUP}            flash_rp2040_unit_tests.resc
# `uniqueId` of xip_flash is not set in the .repl, this is the default
${UNIQUE_ID}        e6 61 a4 c1 23 45 67 15
${CAPACITY}         15
${DENSITY}          ff ff ff 00

*** Keywords ***
Flash Command
    [Arguments]    ${bytes}
    Execute Command    ssi_start
    ${answer}=    Set Variable    ${EMPTY}
    @{data}=    Evaluate    $bytes.split()
    FOR    ${start}    IN RANGE    0    ${{ len($data) }}    8
        Execute Command    ssi_put "${{ " ".join($data[${start}:${start} + 8]) }}"
        Execute Command    emulation RunFor "0.0001"
        ${part}=    Execute Command    ssi_get
        ${answer}=    Set Variable    ${answer} ${part.strip()}
    END
    Execute Command    ssi_select 1
    RETURN    ${answer}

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
