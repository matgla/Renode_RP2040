*** Settings ***

Resource        ${CURDIR}/../../../../common.resource

Suite Setup     Setup
Suite Teardown  Teardown
Test Teardown   Test Teardown
Test Timeout    100 seconds

*** Test Cases ***
Run successfully 'hello_48MHz' example on RP2350
    Execute Command             include @${CURDIR}/hello_48MHz.resc

    Create Terminal Tester      sysbus.uart0

    Wait For Line On Uart       Hello, world!           timeout=1
    Wait For Line On Uart       pll_sys${SPACE} = 150000kHz    timeout=1
    Wait For Line On Uart       pll_usb${SPACE} = 48000kHz     timeout=1
    # ROSC: the bootrom sets its divider to 2, 44 MHz in the model. 11 MHz without the bootrom
    Uart Next Numeric Value Should Be In Range    10000    60000    1
    Wait For Line On Uart       clk_sys${SPACE} = 150000kHz    timeout=1
    Wait For Line On Uart       clk_peri = 150000kHz    timeout=1
    Wait For Line On Uart       clk_usb${SPACE} = 48000kHz     timeout=1
    Wait For Line On Uart       clk_adc${SPACE} = 48000kHz     timeout=1

    # pll_deinit powers PLL_SYS down, so its frequency counter reads 0 now
    Wait For Line On Uart       pll_sys${SPACE} = 0kHz    timeout=1
    Wait For Line On Uart       pll_usb${SPACE} = 48000kHz     timeout=1
    Uart Next Numeric Value Should Be In Range    10000    60000    1
    Wait For Line On Uart       clk_sys${SPACE} = 48000kHz     timeout=1
    Wait For Line On Uart       clk_peri = 48000kHz     timeout=1
    Wait For Line On Uart       clk_usb${SPACE} = 48000kHz     timeout=1
    Wait For Line On Uart       clk_adc${SPACE} = 48000kHz     timeout=1

    Wait For Line On Uart       Hello, 48MHz           timeout=1
