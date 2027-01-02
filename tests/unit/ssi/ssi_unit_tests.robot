*** Comments ***
The clock of SSI is executed on the thread of any core, so one core may access the registers during a transfer.
A frame lost this way stops flash_put_get of the bootrom forever.

*** Settings ***

Resource        ../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Teardown   Test Teardown
Test Timeout    60 seconds

*** Keywords ***
Create Machine
    Execute Command    path add @${CURDIR}/../../..
    Execute Command    $machine_name="ssi_unit_tests"
    Execute Command    include @${CURDIR}/../../../boards/initialize_raspberry_pico.resc
    Execute Command    sysbus.resets ReleaseAll
    Execute Command    include @${CURDIR}/ssi_unit_tests.py

*** Test Cases ***
Write To FIFO Waits For The End Of A Transfer
    Create Machine
    ${result}=    Execute Command    ssi_write_during_transfer
    Should Be Equal    ${result.strip()}    False [17, 34]

DREQ Is Signalled Without The Lock Of SSI
    [Documentation]    DMA accesses SSI with its own lock taken, a DREQ signalled with the lock of SSI could deadlock.
    Create Machine
    ${result}=    Execute Command    ssi_access_during_dreq
    Should Be Equal    ${result.strip()}    True

Words From The Flash Have The First Byte In The Highest One
    [Documentation]    The same data and results as measured on a Pico H, in both transfer modes. XIP is swapped by the chip
    Create Machine
    Execute Command    cpu0 IsHalted true
    Execute Command    cpu1 IsHalted true
    Execute Command    sysbus WriteDoubleWord 0x10000000 0x4B32B500
    Execute Command    sysbus WriteDoubleWord 0x10000004 0x60582021
    # TMOD = EEPROM_READ: one word with the command 03h and the address, then two frames are received
    Start SSI          0x001F0300    1
    Execute Command    sysbus WriteDoubleWord 0x18000060 0x03000000
    Execute Command    emulation RunFor "0.001"
    Received Should Be    0x00B5324B    0x21205860
    # TMOD = TX_AND_RX: the first received frame belongs to the command
    Start SSI          0x001F0000    0
    Execute Command    sysbus WriteDoubleWord 0x18000060 0x03000000
    Execute Command    sysbus WriteDoubleWord 0x18000060 0
    Execute Command    sysbus WriteDoubleWord 0x18000060 0
    Execute Command    emulation RunFor "0.001"
    Execute Command    sysbus ReadDoubleWord 0x18000060
    Received Should Be    0x00B5324B    0x21205860

*** Keywords ***
Start SSI
    [Documentation]    32-bit frames, ADDR_L = 32 bits and no instruction
    [Arguments]    ${ctrlr0}    ${ctrlr1}
    Execute Command    sysbus WriteDoubleWord 0x18000008 0
    Execute Command    sysbus WriteDoubleWord 0x18000014 32
    Execute Command    sysbus WriteDoubleWord 0x18000000 ${ctrlr0}
    Execute Command    sysbus WriteDoubleWord 0x18000004 ${ctrlr1}
    Execute Command    sysbus WriteDoubleWord 0x180000F4 0x20
    Execute Command    sysbus WriteDoubleWord 0x18000010 1
    Execute Command    sysbus WriteDoubleWord 0x18000008 1

Received Should Be
    [Arguments]    @{expected}
    FOR    ${value}    IN    @{expected}
        ${word}=    Execute Command    sysbus ReadDoubleWord 0x18000060
        Should Be Equal As Integers    ${word.strip()}    ${value}
    END
