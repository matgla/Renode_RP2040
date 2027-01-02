*** Settings ***
Documentation     I2C examples of pico-examples on the Raspberry Pi Pico 2
Resource          ../../../../common.resource
Suite Setup       Setup
Suite Teardown    Teardown
Test Teardown     Test Teardown
Test Timeout      60 seconds

*** Test Cases ***
Run successfully 'i2c_bus_scan' example on RP2350
    Start Example            bus_scan/i2c_bus_scan
    Wait For Line On Uart    I2C Bus Scan    timeout=5
    Wait For Line On Uart    60 .${SPACE*2}.${SPACE*2}.${SPACE*2}.${SPACE*2}.${SPACE*2}.${SPACE*2}.${SPACE*2}.${SPACE*2}@    timeout=5
    Wait For Line On Uart    Done.           timeout=5

Run successfully 'slave_mem_i2c' example on RP2350
    Start Example            slave_mem_i2c/slave_mem_i2c
    Wait For Line On Uart    I2C slave example                      timeout=10
    Wait For Line On Uart    Hello, I2C slave! - 0x00               timeout=10
    Wait For Line On Uart    , I2C slave! - 0x00                    timeout=10
    Wait For Line On Uart    Hello, I2C slave! - 0x20               timeout=10
    Wait For Line On Uart    , I2C slave! - 0x20                    timeout=10

Run successfully 'slave_mem_i2c_burst' example on RP2350
    Start Example            slave_mem_i2c/slave_mem_i2c_burst
    Wait For Line On Uart    I2C slave example                      timeout=10
    Wait For Line On Uart    Write at 0x00: 'Hello, I2C slave! - 0x00'    timeout=10
    ${line}=    Wait For Next Line On Uart                          timeout=10
    Should Contain           ${line['Line']}                        Hello, I2C slave! - 0x00

Run successfully 'pcf8523_i2c' example on RP2350
    Start Example            pcf8523_i2c/pcf8523_i2c
    Wait For Line On Uart    Time: 00 : 00 : 00                     timeout=10

*** Keywords ***
Start Example
    [Arguments]    ${example}
    Execute Command           $global.TEST_FILE=@${CURDIR}/../../../../pico-examples/build_pico2/i2c/${example}.elf
    Execute Command           $platform_file=@${CURDIR}/raspberry_pico2_i2c_devices.repl
    Execute Command           include @${CURDIR}/../../../../prepare_rp2350.resc
    Create Terminal Tester    sysbus.uart0
