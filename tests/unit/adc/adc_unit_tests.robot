*** Comments ***
clk_adc is the 12 MHz crystal, a conversion of 96 cycles takes 8 us.

*** Settings ***
Resource        ../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Setup      Prepare ADC
Test Teardown   Test Teardown
Test Timeout    60 seconds

*** Variables ***
${CS}           0x00
${FCS}          0x08
${FIFO}         0x0c
${INTR}         0x14
${INTE}         0x18
${INTF}         0x1c
${INTS}         0x20

# CS
${EN}           1
${TS_EN}        1 << 1
${ONCE}         1 << 2
${MANY}         1 << 3

*** Keywords ***
Prepare ADC
    Execute Command    include @${CURDIR}/adc_unit_tests.resc
    # XOSC on, clk_adc from XOSC
    Execute Command    sysbus WriteDoubleWord 0x40024000 0xfabaa0
    Execute Command    sysbus WriteDoubleWord 0x40008060 0x860
    # Input n has n + 1 times 0.5 V, input 4 is the temperature sensor with 0.7 V
    FOR    ${input}    ${voltage}    IN    0    0.5    1    1.0    2    1.5    3    2.0
        Execute Command    sysbus.adc SetDefaultVoltageOnChannel ${input} ${voltage}
    END

Write ADC
    [Arguments]    ${offset}    ${value}
    ${address}=    Evaluate    hex(0x4004c000 + ${offset})
    ${number}=     Evaluate    hex(${value})
    Execute Command    sysbus WriteDoubleWord ${address} ${number}

Read ADC
    [Arguments]    ${offset}
    ${address}=    Evaluate    hex(0x4004c000 + ${offset})
    ${value}=      Execute Command    sysbus ReadDoubleWord ${address}
    ${number}=     Evaluate    int("${value.strip()}", 0)
    RETURN    ${number}

ADC Should Be
    [Arguments]    ${offset}    ${expected}
    ${value}=    Read ADC    ${offset}
    Should Be Equal As Integers    ${value}    ${expected}

Run For
    [Arguments]    ${seconds}
    Execute Command    emulation RunFor "${seconds}"

Set FIFO
    [Documentation]    Enables the FIFO with a threshold, the flags are not changed
    [Arguments]    ${threshold}
    Write ADC    ${FCS}    ${threshold} << 24 | 1

Convert Once
    [Documentation]    A start written together with EN is lost, so the ADC is enabled before
    [Arguments]    ${times}=1
    Write ADC    ${CS}    ${EN}
    FOR    ${_}    IN RANGE    ${times}
        Write ADC    ${CS}    ${EN} | ${ONCE}
        Run For    0.00002
    END

Read Input From FIFO
    ${value}=    Read ADC    ${FIFO}
    ${volts}=    Evaluate    ${value} * 3.3 / 4095
    ${input}=    Evaluate    4 if 0.6 < ${volts} < 0.8 else round(${volts} / 0.5) - 1
    RETURN    ${input}

Selected Input Should Be
    [Arguments]    ${expected}
    ${value}=    Read ADC    ${CS}
    ${input}=    Evaluate    (${value} >> 12) & 7
    Should Be Equal As Integers    ${input}    ${expected}

Free Running Inputs Should Be
    [Arguments]    ${mask}    ${first}    @{expected}
    Execute Command    sysbus.adc Reset
    Set FIFO    1
    Write ADC    ${CS}    ${mask} << 16 | ${first} << 12 | ${MANY} | ${TS_EN} | ${EN}
    Run For    0.0001
    FOR    ${input}    IN    @{expected}
        ${sampled}=    Read Input From FIFO
        Should Be Equal As Integers    ${sampled}    ${input}    msg=mask ${mask} from input ${first}
    END

Interrupt Should Be
    [Documentation]    INTS and the inputs of both NVICs
    [Arguments]    ${expected}
    ADC Should Be    ${INTS}    ${expected}
    FOR    ${core}    IN    0    1
        Execute Command    sysbus WriteDoubleWord 0xe000e280 0x400000 sysbus.cpu${core}
    END
    ${irq}=    Execute Command    sysbus.adc IRQ
    ${state}=    Evaluate    int("GPIO: set" in """${irq}""")
    Should Be Equal As Integers    ${state}    ${expected}    msg=IRQ is ${irq.strip()}

Interrupt Should Be Pending
    [Arguments]    ${expected}
    FOR    ${core}    IN    0    1
        ${value}=    Execute Command    sysbus ReadDoubleWord 0xe000e200 sysbus.cpu${core}
        ${bit}=    Evaluate    (int("${value.strip()}", 0) >> 22) & 1
        Should Be Equal As Integers    ${bit}    ${expected}    msg=core ${core}
    END

*** Test Cases ***
Round Robin Samples All Selected Inputs
    [Template]    Free Running Inputs Should Be
    # The example of the datasheet, the first input is not in the mask
    0x06    0    0    1    2    1    2    1    2    1
    0x07    0    0    1    2    0    1    2    0    1
    0x07    1    1    2    0    1    2    0    1    2
    0x07    2    2    0    1    2    0    1    2    0
    0x05    0    0    2    0    2    0    2    0    2
    0x05    3    3    0    2    0    2    0    2    0
    0x1f    2    2    3    4    0    1    2    3    4
    0x02    1    1    1    1
    0x02    3    3    1    1
    0x00    2    2    2    2

Single Conversions Move The Round Robin
    Write ADC    ${CS}    0x07 << 16 | ${EN}
    FOR    ${next}    IN    1    2    0    1
        ${status}=    Read ADC    ${CS}
        Write ADC    ${CS}    ${status} | ${ONCE}
        Run For    0.00002
        Selected Input Should Be    ${next}
    END

Single Conversions Without Round Robin Keep The Input
    Write ADC    ${CS}    2 << 12 | ${EN}
    Write ADC    ${CS}    2 << 12 | ${ONCE} | ${EN}
    Run For    0.00002
    Selected Input Should Be    2

Interrupt Follows The Level Of The FIFO
    Set FIFO    2
    Write ADC    ${INTE}    1
    Convert Once
    ADC Should Be    ${INTR}    0
    Interrupt Should Be    0
    Interrupt Should Be Pending    0
    Convert Once
    Interrupt Should Be Pending    1
    ADC Should Be    ${INTR}    1
    Interrupt Should Be    1
    Convert Once
    Read ADC    ${FIFO}
    Interrupt Should Be    1
    Read ADC    ${FIFO}
    ADC Should Be    ${INTR}    0
    Interrupt Should Be    0

Interrupt Needs INTE
    Set FIFO    1
    Convert Once
    ADC Should Be    ${INTR}    1
    Interrupt Should Be    0
    # The sample already waits
    Write ADC    ${INTE}    1
    Interrupt Should Be    1
    Write ADC    ${INTE}    0
    Interrupt Should Be    0

Threshold Changes The Interrupt At Once
    Set FIFO    3
    Write ADC    ${INTE}    1
    Convert Once    2
    Interrupt Should Be    0
    Set FIFO    2
    Interrupt Should Be    1
    Set FIFO    3
    Interrupt Should Be    0

Threshold Of Zero Is Always Reached
    [Documentation]    Measured on a Pico H, also with the FIFO disabled
    Write ADC    ${INTE}    1
    ADC Should Be    ${INTR}    1
    Interrupt Should Be    1
    Set FIFO    0
    Interrupt Should Be    1
    Read ADC    ${FIFO}
    Interrupt Should Be    1

Forced Interrupt Does Not Need INTE
    Set FIFO    1
    Write ADC    ${INTF}    1
    ADC Should Be    ${INTR}    0
    Interrupt Should Be    1
    Write ADC    ${INTF}    0
    Interrupt Should Be    0

Reset Clears The FIFO And The Interrupt
    Set FIFO    1
    Write ADC    ${INTE}    1
    Convert Once    3
    Interrupt Should Be    1
    Execute Command    sysbus.adc Reset
    Interrupt Should Be    0
    Set FIFO    1
    Write ADC    ${INTE}    1
    ${status}=    Read ADC    ${FCS}
    ${level}=    Evaluate    (${status} >> 16) & 0xf
    Should Be Equal As Integers    ${level}    0
    Interrupt Should Be    0
