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

Use the configured ID on RP2350
    Execute Command             include @${CURDIR}/unique_board_id.resc
    Execute Command             sysbus.otp ChipId 0xfedcba9876543210
    Create Terminal Tester      sysbus.uart0

    Wait For Line On Uart       Unique identifier: fe dc ba 98 76 54 32 10    timeout=1
