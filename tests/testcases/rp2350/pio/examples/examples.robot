*** Settings ***

Resource        ${CURDIR}/../../../../common.resource

Suite Setup     Setup
Suite Teardown  Teardown
Test Teardown   Test Teardown
Test Timeout    270 seconds

*** Variables ***
${EXAMPLES}     ${CURDIR}/../../../../pico-examples/build_pico2/pio

*** Keywords ***
Load Example
    [Arguments]                 ${path}  @{connections}
    Execute Command             $global.TEST_FILE=@${EXAMPLES}/${path}.elf
    Execute Command             include @${CURDIR}/examples.resc
    FOR  ${connection}  IN  @{connections}
        Execute Command         machine LoadPlatformDescriptionFromString "gpio: { ${connection} }"
    END

Decoded Words Should Be Printed
    Create Terminal Tester      sysbus.uart0
    Wait For Line On Uart       00000000    timeout=1
    Wait For Line On Uart       0ff0a55a    timeout=1
    Wait For Line On Uart       12345678    timeout=1

*** Test Cases ***
Run successfully 'pio_addition' example on RP2350
    Load Example                addition/pio_addition
    Create Terminal Tester      sysbus.uart0
    Wait For Line On Uart       Doing some random additions:
    FOR  ${i}  IN RANGE  10
        ${p}=                       Wait For Next Line On Uart
        @{words}=                   Split String    ${p['Line']}
        ${result}=                  Evaluate    ${words}[0] + ${words}[2]
        Should Be Equal As Numbers  ${result}  ${words}[4]
    END

Run successfully 'hello_pio' example on RP2350
    Load Example                hello_pio/hello_pio
    Create LED Tester           sysbus.gpio.led
    Assert LED Is Blinking      testDuration=2  onDuration=0.5  tolerance=0.05  offDuration=0.5

Run successfully 'pio_blink' example on RP2350
    Load Example                pio_blink/pio_blink
    @{testers}=                 Create List
    FOR  ${pin}  IN RANGE  3  7
        Execute Command         machine LoadPlatformDescriptionFromString "led${pin}: Miscellaneous.LED @ gpio ${pin}"
        Execute Command         machine LoadPlatformDescriptionFromString "gpio: { ${pin} -> led${pin}@0 }"
        ${tester}=              Create LED Tester  sysbus.gpio.led${pin}
        Append To List          ${testers}  ${tester}
    END
    Assert LED Is Blinking      testDuration=0.4  onDuration=0.125  offDuration=0.125  testerId=${testers}[0]
    Assert LED Is Blinking      testDuration=0.5  onDuration=0.165  offDuration=0.165  testerId=${testers}[1]
    Assert LED Is Blinking      testDuration=0.7  onDuration=0.25  offDuration=0.25  testerId=${testers}[2]
    Assert LED Is Blinking      testDuration=1.2  onDuration=0.5  offDuration=0.5  testerId=${testers}[3]

Run successfully 'pio_differential_manchester' example on RP2350
    Load Example                differential_manchester/pio_differential_manchester  2 -> gpio@3
    Decoded Words Should Be Printed

Run successfully 'pio_manchester_encoding' example on RP2350
    Load Example                manchester_encoding/pio_manchester_encoding  2 -> gpio@3
    Decoded Words Should Be Printed

Run successfully 'pio_clocked_input' example on RP2350
    Load Example                clocked_input/pio_clocked_input  2 -> gpio@5  3 -> gpio@4
    Create Terminal Tester      sysbus.uart0
    Wait For Line On Uart       Data to transmit:
    @{data}=                    Create List
    FOR  ${i}  IN RANGE  8
        ${number}=              Wait For Next Line On Uart
        Append To List          ${data}  ${number['Line']} OK
    END
    Wait For Line On Uart       Reading back from RX FIFO:
    FOR  ${i}  IN RANGE  8
        ${number}=              Wait For Next Line On Uart
        Should Be Equal         ${number['Line']}  ${data}[${i}]
    END

Run successfully 'pio_spi_loopback' example on RP2350
    Load Example                spi/pio_spi_loopback
    Create Terminal Tester      sysbus.uart0
    FOR  ${i}  IN RANGE  4
        Wait For Line On Uart   ^OK\\s*$    timeout=1  treatAsRegex=true
    END

Run successfully 'pio_i2c_bus_scan' example on RP2350
    Load Example                i2c/pio_i2c_bus_scan
    Create Terminal Tester      sysbus.uart0
    Wait For Line On Uart       Done.    timeout=2
