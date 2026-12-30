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
    Execute Command             include @${CURDIR}/examples.resc
    FOR  ${connection}  IN  @{connections}
        Execute Command         machine LoadPlatformDescriptionFromString "gpio: { ${connection} }"
    END

*** Test Cases ***
Run successfully 'pio_manchester_encoding' example
    Load Example                manchester_encoding/pio_manchester_encoding  2 -> gpio@3
    Create Terminal Tester      sysbus.uart0
    Wait For Line On Uart       00000000    timeout=1
    Wait For Line On Uart       0ff0a55a    timeout=1
    Wait For Line On Uart       12345678    timeout=1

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
