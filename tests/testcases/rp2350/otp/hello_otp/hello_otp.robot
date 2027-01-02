*** Settings ***

Suite Setup     Setup
Suite Teardown  Teardown
Test Teardown   Test Teardown
Test Timeout    60 seconds

*** Test Cases ***
Run successfully 'hello_otp' example on RP2350
    # The OTP is blank at every start, so the example can program it each time
    Execute Command             include @${CURDIR}/hello_otp.resc

    Create Terminal Tester      sysbus.uart0

    Wait For Line On Uart       ECC Write succeeded    timeout=1
    Wait For Line On Uart       ECC Data read is "Hello from OTP"    timeout=1
    Wait For Line On Uart       Raw overwrite of ECC data succeeded    timeout=1
    # Two wrong bits in 'H' make 'x'. The unguarded read inverts bit 0 as well, as measured for other rows with two
    # errors. The single error in 'T' is corrected
    Wait For Line On Uart       ECC Data read is now "yello from OTP"    timeout=1
    Wait For Line On Uart       Overwrite of ECC data failed as expected    timeout=1
    Wait For Line On Uart       Raw Write succeeded    timeout=1
    Wait For Line On Uart       Raw Data read is "Hello from OTP"    timeout=1
    Wait For Line On Uart       Raw Overwrite succeeded    timeout=1
    Wait For Line On Uart       Raw Data read is now "~o~~o    timeout=1
    Wait For Line On Uart       OTP Software Lock Done    timeout=1
    Wait For Line On Uart       Locked read failed as expected    timeout=1
