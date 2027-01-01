*** Settings ***

Resource        ${CURDIR}/../../../../common.resource

Suite Setup     Setup
Suite Teardown  Teardown
Test Teardown   Test Teardown
Test Timeout    300 seconds

*** Test Cases ***
Run successfully 'periodic_sampler' example on RP2350
    Execute Command             include @${CURDIR}/periodic_sampler.resc

    Create Terminal Tester      sysbus.uart0

    # The callback adds 100, 200, ... every 40 ms; main takes the first ten in
    # order. Any other line between them (e.g. "FIFO was full") fails the test.
    Wait For Line On Uart       Got 0: 100    timeout=5
    FOR    ${i}    IN RANGE    1    10
        ${value}=    Evaluate    100 * (${i} + 1)
        ${line}=    Wait For Next Line On Uart    timeout=1
        Should Be Equal As Strings    Got ${i}: ${value}    ${line['Line'].strip()}
    END
    # Polling continues with the next sample, no sample is lost.
    Wait For Line On Uart       Getting \\d+, \\d+:    timeout=1    treatAsRegex=true
    ${line}=    Wait For Next Line On Uart    timeout=1
    Should Be Equal As Strings    got 1100    ${line['Line'].strip()}
    Wait For Line On Uart       Done    timeout=30
