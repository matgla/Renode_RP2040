*** Settings ***
Resource        ../../../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Teardown   Test Teardown
Test Timeout    120 seconds

*** Test Cases ***
Run successfully 'spi_master_slave' example
    Execute Command             include @${CURDIR}/spi_master_slave.resc

    ${master}=    Create Terminal Tester    sysbus.uart0    machine=master    defaultPauseEmulation=true
    ${slave}=     Create Terminal Tester    sysbus.uart0    machine=slave    defaultPauseEmulation=true

    Wait For Line On Uart       SPI slave says: read page 0 from the MOSI line:    timeout=10    testerId=${slave}
    FOR    ${row}    IN RANGE    16
        ${expected}=    Evaluate    " ".join("%02x" % (16 * ${row} + i) for i in range(16))
        ${line}=    Wait For Next Line On Uart    timeout=10    testerId=${slave}
        Should Be Equal    ${line['Line'].strip()}    ${expected}
    END
    Wait For Line On Uart       SPI master says: read page 0 from the MISO line:    timeout=10    testerId=${master}
    FOR    ${row}    IN RANGE    16
        ${expected}=    Evaluate    " ".join("%02x" % (255 - 16 * ${row} - i) for i in range(16))
        ${line}=    Wait For Next Line On Uart    timeout=10    testerId=${master}
        Should Be Equal    ${line['Line'].strip()}    ${expected}
    END
