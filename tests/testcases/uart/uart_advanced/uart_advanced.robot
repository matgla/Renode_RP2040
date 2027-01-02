*** Settings ***
Suite Setup                   Setup
Suite Teardown                Teardown
Test Teardown                 Test Teardown
Test Timeout                  90 seconds

*** Test Cases ***
Run successfully 'uart_advanced' example
    Execute Command             include @${CURDIR}/uart_advanced.resc
    Create Terminal Tester      sysbus.uart0    defaultPauseEmulation=true
    Wait For Line On Uart       Hello, uart interrupts    timeout=2
    # The interrupt handler sends back the next character
    Write Char On Uart          A
    Wait For Prompt On Uart     B    timeout=1
    Write Char On Uart          K
    Wait For Prompt On Uart     L    timeout=1
