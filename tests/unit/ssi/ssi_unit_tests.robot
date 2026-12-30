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
