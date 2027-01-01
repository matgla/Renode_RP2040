*** Settings ***

Suite Setup     Setup
Suite Teardown  Teardown
Test Teardown   Test Teardown
Test Timeout    100 seconds

Resource    ${CURDIR}/../../../../common.resource

*** Test Cases ***
Run successfully 'onboard_temperature' example on RP2350
    Execute Command             include @${CURDIR}/onboard_temperature.resc

    Create Terminal Tester      sysbus.uart0

    Execute Command           sysbus.adc SetOnboardTemperature 27.8
    ${l}     Wait For Next Line On Uart    timeout=2
    Text Numeric Value Should Be    ${l['Line']}    Onboard temperature =    27.8    0.1

    Execute Command           sysbus.adc SetOnboardTemperature 40.2
    ${l}     Wait For Next Line On Uart    timeout=2
    Text Numeric Value Should Be    ${l['Line']}    Onboard temperature =    40.2    0.1

    # Below zero, also when the integral part is 0. One step of the ADC is about 0.47 C
    Execute Command           sysbus.adc SetOnboardTemperature -5.25
    ${l}     Wait For Next Line On Uart    timeout=2
    Text Numeric Value Should Be    ${l['Line']}    Onboard temperature =    -5.25    0.5
    Should Match Regexp    ${l['Line']}    = -\\d+\\.\\d\\d C

    Execute Command           sysbus.adc SetOnboardTemperature -0.5
    ${l}     Wait For Next Line On Uart    timeout=2
    Should Match Regexp    ${l['Line']}    = -0\\.\\d\\d C
