*** Settings ***

Suite Setup     Setup
Suite Teardown  Teardown
Test Teardown   Test Teardown
Test Timeout    60 seconds

*** Test Cases ***
Run successfully 'unique_board_id' example
    # The ID of the flash, read by the SSI before main
    Execute Command             include @${CURDIR}/unique_board_id.resc
    Create Terminal Tester      sysbus.uart0

    Wait For Line On Uart       Unique identifier: e6 61 a4 c1 23 45 67 15    timeout=1

Use the configured ID
    Execute Command             include @${CURDIR}/unique_board_id.resc
    Execute Command             sysbus.xip_ssi.xip_flash UniqueId 0xfedcba9876543210
    Create Terminal Tester      sysbus.uart0

    Wait For Line On Uart       Unique identifier: fe dc ba 98 76 54 32 10    timeout=1
