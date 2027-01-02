*** Settings ***
Documentation     DMA requests of both controllers. I2C0 is the master, I2C1 the slave, wired to each other. The FIFO levels of a full
...               TX FIFO and the DMA going on after an abort were measured on a Raspberry Pi Pico 2
Resource          ../../common.resource
Suite Setup       Setup
Suite Teardown    Teardown
Test Teardown     Test Teardown
Test Timeout      60 seconds

*** Variables ***
${DMA}            0x50000000
${SOURCE}         0x20001000
${DESTINATION}    0x20002000

*** Test Cases ***
DMA Sends And Receives On RP2040
    DMA Should Send And Receive    raspberry_pico     0x40044000    0x40048000    15    0x20    32

DMA Sends And Receives On RP2350
    DMA Should Send And Receive    raspberry_pico2    0x40090000    0x40098000    17    0x40    44

DMA Goes On After An Abort On RP2040
    DMA Should Go On After An Abort    raspberry_pico     0x40044000    0x40048000    15    32

DMA Goes On After An Abort On RP2350
    DMA Should Go On After An Abort    raspberry_pico2    0x40090000    0x40098000    17    44

*** Keywords ***
DMA Should Send And Receive
    [Arguments]    ${board}    ${master}    ${slave}    ${request_shift}    ${increment_write}    ${request}
    Create Board    ${board}    ${master}    ${slave}    0x17
    Write Commands    24
    # The last byte ends with STOP
    Execute Command    sysbus WriteWord ${${SOURCE} + 46} 0x218
    # Channel 1 stores the bytes received by the slave
    ${control}=    Evaluate    hex(1 | 1 << 2 | int("${increment_write}", 0) | 1 << (${request_shift} - 4) | (${request} + 3) << ${request_shift})
    Start DMA    1    ${${slave} + 0x10}    ${DESTINATION}    24    ${control}
    ${control}=    Evaluate    hex(1 | 1 << 2 | 1 << 4 | ${request} << ${request_shift})
    Start DMA    0    ${SOURCE}    ${${master} + 0x10}    24    ${control}

    # The TX FIFO is filled whatever IC_DMA_TDLR tells
    Execute Command    emulation RunFor "0.00001"
    Register Should Be    ${${DMA} + 0x08}    8
    Register Should Be    ${${master} + 0x74}    16

    Execute Command    emulation RunFor "0.02"
    Register Should Be    ${${DMA} + 0x08}    0
    Register Should Be    ${${DMA} + 0x48}    0
    Register Should Be    ${${slave} + 0x78}    0
    ${first}=    Execute Command    sysbus ReadWord ${DESTINATION}
    Should Be Equal As Integers    ${first}    0x801
    FOR    ${i}    IN RANGE    1    24
        ${value}=    Execute Command    sysbus ReadWord ${${DESTINATION} + 2 * ${i}}
        Should Be Equal As Integers    ${value}    ${i + 1}
    END

DMA Should Go On After An Abort
    [Arguments]    ${board}    ${master}    ${slave}    ${request_shift}    ${request}
    Create Board    ${board}    ${master}    ${slave}    0x23
    Write Commands    24
    ${control}=    Evaluate    hex(1 | 1 << 2 | 1 << 4 | ${request} << ${request_shift})
    Start DMA    0    ${SOURCE}    ${${master} + 0x10}    24    ${control}
    Execute Command    emulation RunFor "0.001"
    Register Should Be    ${${DMA} + 0x08}    0
    Register Should Be    ${${master} + 0x74}    0
    Register Should Be    ${${master} + 0x80}    0x07800001

Create Board
    [Arguments]    ${board}    ${master}    ${slave}    ${target}
    Execute Command    path add @${CURDIR}/../../..
    Execute Command    include @${CURDIR}/../../../boards/initialize_${board}.resc
    Execute Command    sysbus.resets ReleaseAll
    Execute Command    cpu0 IsHalted true
    Execute Command    cpu1 IsHalted true
    Execute Command    emulation SetGlobalQuantum "0.00001"
    Execute Command    sysbus.i2c1 WiredTo sysbus.i2c0
    FOR    ${base}    ${control}    ${dma}    IN
    ...    ${master}    0x63    2
    ...    ${slave}     0x22    1
        # 100 cycles for each level of SCL
        Write Register    ${${base} + 0x00}    ${control}
        Write Register    ${${base} + 0x04}    ${target}
        Write Register    ${${base} + 0x08}    0x17
        Write Register    ${${base} + 0x14}    100
        Write Register    ${${base} + 0x18}    100
        Write Register    ${${base} + 0x6c}    1
        Write Register    ${${base} + 0x88}    ${dma}
    END

Write Commands
    [Arguments]    ${count}
    FOR    ${i}    IN RANGE    ${count}
        Execute Command    sysbus WriteWord ${${SOURCE} + 2 * ${i}} ${i + 1}
    END

Start DMA
    [Arguments]    ${channel}    ${read}    ${write}    ${count}    ${control}
    Write Register    ${${DMA} + 0x40 * ${channel} + 0x0}    ${read}
    Write Register    ${${DMA} + 0x40 * ${channel} + 0x4}    ${write}
    Write Register    ${${DMA} + 0x40 * ${channel} + 0x8}    ${count}
    Write Register    ${${DMA} + 0x40 * ${channel} + 0xc}    ${control}

Write Register
    [Arguments]    ${address}    ${value}
    Execute Command    sysbus WriteDoubleWord ${address} ${value}

Register Should Be
    [Arguments]    ${address}    ${expected}
    ${value}=    Execute Command    sysbus ReadDoubleWord ${address}
    Should Be Equal As Integers    ${value}    ${expected}
