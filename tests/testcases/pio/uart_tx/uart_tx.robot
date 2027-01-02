*** Settings ***
Suite Setup                   Setup
Suite Teardown                Teardown
Test Teardown                 Test Teardown
Test Timeout                  90 seconds

*** Variables ***
${UART1}                      0x40038000
${PADS}                       0x4001c000
${GPIO}                       0x40014000

*** Keywords ***
Write
    [Arguments]                 ${address}    ${value}
    Execute Command             sysbus WriteDoubleWord ${address} ${value}

*** Test Cases ***
Run successfully 'uart_tx' example
    [Documentation]             UART1 receives on GPIO5 what the PIO sends on GPIO0, 27 characters every second
    Execute Command             include @${CURDIR}/uart_tx.resc
    Execute Command             emulation RunFor "0.5"
    ${clock}=                   Execute Command    sysbus.clocks PeripheralClockFrequency
    ${divisor}=                 Evaluate    round(int("${clock.strip()}", 0) * 4 / 115200)
    # As gpio_set_function(5, GPIO_FUNC_UART) and uart_init(uart1, 115200)
    Write                       ${${PADS} + 0x18}    0x56
    Write                       ${${GPIO} + 0x2c}    2
    Write                       ${${UART1} + 0x24}    ${${divisor} // 64}
    Write                       ${${UART1} + 0x28}    ${${divisor} % 64}
    Write                       ${${UART1} + 0x2c}    0x70
    Write                       ${${UART1} + 0x30}    0x301
    Execute Command             emulation RunFor "1"
    ${text}=                    Set Variable    ${EMPTY}
    FOR  ${i}  IN RANGE  27
        ${value}=               Execute Command    sysbus ReadDoubleWord ${UART1}
        ${text}=                Evaluate    $text + chr(int($value, 0))
    END
    Should Be Equal             ${text}    Hello, world! (from PIO!)\r\n
    ${flags}=                   Execute Command    sysbus ReadDoubleWord ${${UART1} + 0x18}
    ${empty}=                   Evaluate    int($flags, 0) & 0x10
    Should Be Equal As Integers    ${empty}    0x10
