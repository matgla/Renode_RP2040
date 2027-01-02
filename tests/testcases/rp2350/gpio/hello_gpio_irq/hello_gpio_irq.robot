*** Settings ***

Suite Setup     Setup
Suite Teardown  Teardown
Test Teardown   Test Teardown
Test Timeout    300 seconds

*** Test Cases ***
Run successfully 'hello_gpio_irq' example on RP2350
    Execute Command             include @${CURDIR}/hello_gpio_irq.resc

    Create Terminal Tester      sysbus.uart0

    Wait For Line On Uart       Hello GPIO IRQ    timeout=4
    # The example enables the interrupt without setting up the pad: IE = 1 and
    # ISO = 0, as gpio_init does, otherwise the edge never reaches INTR
    Execute Command             sysbus WriteDoubleWord 0x4003800c 0x54
    Execute Command             sysbus.gpio OnGPIO 2 true
    Wait For Line On Uart       GPIO 2 EDGE_RISE    timeout=4
    Execute Command             sysbus.gpio OnGPIO 2 false
    Wait For Line On Uart       GPIO 2 EDGE_FALL    timeout=4
