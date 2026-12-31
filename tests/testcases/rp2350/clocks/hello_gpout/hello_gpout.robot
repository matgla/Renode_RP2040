*** Settings ***

Resource        ${CURDIR}/../../../../common.resource

Suite Setup     Setup
Suite Teardown  Teardown
Test Teardown   Test Teardown
Test Timeout    180 seconds

*** Test Cases ***
Run successfully 'hello_gpout' example on RP2350
    Execute Command             include @${CURDIR}/hello_gpout.resc


    Create Terminal Tester      sysbus.uart0
    Wait For Line On Uart           Hello gpout           timeout=1
    ${led1}=     Create LED Tester     sysbus.gpio.led0
    ${led2}=     Create LED Tester     sysbus.gpio.led1
    ${led3}=     Create LED Tester     sysbus.gpio.led2
    ${led4}=     Create LED Tester     sysbus.gpio.led3
    # clk_sys 150 MHz / 1000, clk_usb and clk_adc 48 MHz / 1000. clk_peri / 10
    # is 15 MHz, a half period of 33 ns, below the 0.5 us quantum, so led3
    # (GPOUT3) is created but its timing is not asserted.
    Assert LED Is Blinking    testDuration=0.001    onDuration=0.00000333    offDuration=0.00000333    tolerance=0.35    testerId=${led1}
    Assert LED Is Blinking    testDuration=0.001    onDuration=0.00001042    offDuration=0.00001042    tolerance=0.1    testerId=${led2}
    Assert LED Is Blinking    testDuration=0.001    onDuration=0.00001042    offDuration=0.00001042    tolerance=0.1    testerId=${led3}
