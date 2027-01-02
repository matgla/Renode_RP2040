*** Settings ***
Resource        ../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Teardown   Execute Command    Clear
Test Timeout    60 seconds

*** Keywords ***
Prepare Flash
    [Arguments]    ${size}    ${parameters}=${EMPTY}
    Execute Command    include @${CURDIR}/flash_rp2040_unit_tests.resc
    Execute Command    machine LoadPlatformDescriptionFromString "other_memory: Memory.MappedMemory @ sysbus 0x60000000 { size: ${size} }"
    Execute Command    machine LoadPlatformDescriptionFromString "other_flash: SPI.W25QXX @ spi0 { underlyingMemory: other_memory ${parameters} }"

Flash Command
    [Arguments]    ${bytes}
    ${answer}=    Execute Command    model_command "sysbus.spi0.other_flash" "${bytes}"
    RETURN    ${answer.strip()}

*** Test Cases ***
SFDP Of Each Capacity
    [Tags]    F2    robot:skip-on-failure
    [Template]    Density And Erase Types Should Be
    0x200000     ff ff ff 00
    0x400000     ff ff ff 01
    0x1000000    ff ff ff 07

Unique Id Is A Parameter
    [Tags]    F1    robot:skip-on-failure
    Prepare Flash    0x1000000    ; uniqueId: 0xfedcba9876543210
    ${answer}=    Flash Command    4b 00 00 00 00 00 00 00 00 00 00 00 00
    Should End With    ${answer}    fe dc ba 98 76 54 32 10

Default Unique Id Depends On The Capacity
    [Tags]    F1    robot:skip-on-failure
    Prepare Flash    0x1000000
    ${answer}=    Flash Command    4b 00 00 00 00 00 00 00 00 00 00 00 00
    Should End With    ${answer}    e6 61 a4 c1 23 45 67 18

*** Keywords ***
Density And Erase Types Should Be
    [Arguments]    ${size}    ${density}
    Prepare Flash    ${size}
    ${answer}=    Flash Command    5a 00 00 84 00 00 00 00 00
    Should End With    ${answer}    ${density}
    # Erase of 4, 32 and 64 kB with 0x20, 0x52 and 0xd8
    ${answer}=    Flash Command    5a 00 00 9c 00 00 00 00 00 00 00
    Should End With    ${answer}    0c 20 0f 52 10 d8
    Execute Command    Clear
