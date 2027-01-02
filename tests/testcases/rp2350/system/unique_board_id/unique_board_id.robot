*** Settings ***

Suite Setup     Setup
Suite Teardown  Teardown
Test Teardown   Test Teardown
Test Timeout    60 seconds

*** Test Cases ***
Run successfully 'unique_board_id' example on RP2350
    # The rows CHIPID0-3, chipId of the OTP in the .repl file
    Execute Command             include @${CURDIR}/unique_board_id.resc

    Create Terminal Tester      sysbus.uart0

    Wait For Line On Uart       Unique identifier: 23 50 a4 c1 23 45 67 89    timeout=1
