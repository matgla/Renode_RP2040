*** Settings ***

Resource        ../../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Teardown   Test Teardown
Test Timeout    60 seconds

*** Test Cases ***
Run successfully 'lcd_1602_i2c' example
    Execute Command             include @${CURDIR}/lcd_1602_i2c.resc
    Execute Python              mc_RegisterLCD1602Tester("lcd1602", "sysbus.i2c0.lcd1602")
    Execute Command             start

    Wait Until Keyword Succeeds    30s    100ms    LCD Should Show    RP2040 by       Raspberry Pi
    Wait Until Keyword Succeeds    30s    100ms    LCD Should Show    A brand new     microcontroller
    Wait Until Keyword Succeeds    30s    100ms    LCD Should Show    More beans      than Heinz!

*** Keywords ***
LCD Should Show
    [Arguments]    ${first}    ${second}
    ${line0}=                   Execute Python    mc_GetLCDLine("lcd1602", 0)
    ${line1}=                   Execute Python    mc_GetLCDLine("lcd1602", 1)
    Should Be Equal             ${line0.strip()}    ${first}
    Should Be Equal             ${line1.strip()}    ${second}
