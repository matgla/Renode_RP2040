*** Settings ***

Suite Setup     Setup
Suite Teardown  Teardown
Test Teardown   Test Teardown
Test Timeout    270 seconds

*** Variables ***
${EXAMPLES}     ${CURDIR}/../../../pico-examples/build/pio

*** Keywords ***
Load Example
    [Arguments]                 ${path}  @{connections}
    Execute Command             $global.TEST_FILE=@${EXAMPLES}/${path}.elf
    Execute Command             include @${CURDIR}/managed_pio.resc
    FOR  ${connection}  IN  @{connections}
        Execute Command         machine LoadPlatformDescriptionFromString "gpio: { ${connection} }"
    END

*** Test Cases ***
Run successfully 'pio_addition' example
    Load Example                addition/pio_addition
    Create Terminal Tester      sysbus.uart0
    Wait For Line On Uart       Doing some random additions:
    FOR  ${i}  IN RANGE  10
        ${p}=                       Wait For Next Line On Uart
        @{words}=                   Split String    ${p['Line']}
        ${result}=                  Evaluate  ${words}[0] + ${words}[2]
        Should Be Equal As Numbers  ${result}  ${words}[4]
    END

Run successfully 'hello_pio' example
    Load Example                hello_pio/hello_pio
    Create LED Tester           sysbus.gpio.led
    Assert LED Is Blinking      testDuration=2  onDuration=0.5  tolerance=0.05  offDuration=0.5

Run successfully 'pio_differential_manchester' example
    Load Example                differential_manchester/pio_differential_manchester  2 -> gpio@3
    Create Terminal Tester      sysbus.uart0
    Wait For Line On Uart       00000000    timeout=1
    Wait For Line On Uart       0ff0a55a    timeout=1
    Wait For Line On Uart       12345678    timeout=1

Run successfully 'pio_manchester_encoding' example
    Load Example                manchester_encoding/pio_manchester_encoding  2 -> gpio@3
    Create Terminal Tester      sysbus.uart0
    Wait For Line On Uart       00000000    timeout=1
    Wait For Line On Uart       0ff0a55a    timeout=1
    Wait For Line On Uart       12345678    timeout=1

Run successfully 'pio_clocked_input' example
    Load Example                clocked_input/pio_clocked_input  2 -> gpio@5  3 -> gpio@4
    Execute Command             emulation SetGlobalQuantum "0.000001"
    Create Terminal Tester      sysbus.uart0
    Wait For Line On Uart       Reading back from RX FIFO:
    FOR  ${i}  IN RANGE  8
        ${line}=                    Wait For Next Line On Uart
        Should Contain              ${line['Line']}  OK
    END

Run successfully 'pio_spi_loopback' example
    Load Example                spi/pio_spi_loopback
    Create Terminal Tester      sysbus.uart0
    FOR  ${i}  IN RANGE  4
        Wait For Line On Uart       ^OK\\s*$    timeout=1  treatAsRegex=true
    END

Run successfully 'pio_i2c_bus_scan' example
    Load Example                i2c/pio_i2c_bus_scan
    Create Terminal Tester      sysbus.uart0
    Wait For Line On Uart       Done.    timeout=2
