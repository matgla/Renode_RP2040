*** Settings ***
Resource        adc_common.resource
Resource        ../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Setup      Prepare ADC
Test Teardown   Execute Command    Clear
Test Timeout    120 seconds

*** Variables ***
${SETUP}           adc_rp2350_unit_tests.resc
${ADC_BASE}        0x400a0000
${CLOCKS_BASE}     0x40010000
${XOSC_BASE}       0x40048000
${ADC_CTRL}        0x6c
${ADC_IRQ}         35
${DMA_BASE}        0x50000000
${DMA_DREQ}        48
${DMA_TREQ_SHIFT}  17
${DMA_INCR_WRITE}  6
${PLLUSB_BASE}    0x40058000

*** Test Cases ***

A15 Adc Is Present
    Write ADC    ${ADC_CS}    ${ADC_EN}
    ADC Should Be    ${ADC_CS}    0x101

Single Conversion Takes 96 Cycles
    Write ADC    ${ADC_FCS}    ${FCS_EN}
    Enable ADC
    Write ADC    ${ADC_CS}    0x5
    Run For    0.000007
    ADC Bits Should Be    ${ADC_CS}    ${ADC_READY}    0
    Run For    0.000002
    ADC Bits Should Be    ${ADC_CS}    ${ADC_READY}    ${ADC_READY}
    ADC Bits Should Be    ${ADC_FCS}    ${ADC_LEVEL_MASK}    0x10000

Default Voltage Uses The Adc Reference
    Enable ADC
    Set Default Voltage    3    0.2
    Write ADC    ${ADC_FCS}    ${FCS_EN}
    Write ADC    ${ADC_CS}    0x3005
    Run For    0.00001
    ADC Should Be    ${ADC_RESULT}    0x0f8

Onboard Temperature Uses Input 4
    Enable ADC
    Execute Command    sysbus.adc SetOnboardTemperature 27.8
    Write ADC    ${ADC_FCS}    ${FCS_EN}
    Write ADC    ${ADC_CS}    0x4007
    Run For    0.00001
    ${result}=    Read ADC    ${ADC_RESULT}
    Log    temperature result=${result}
    Should Be True    870 <= int("${result}", 0) <= 880

A2 Forced Interrupt Reaches Both Cores
    Write ADC    ${ADC_INTF}    1
    ADC Should Be    ${ADC_INTS}    1
    Nvic Pending Bit Should Be    0    ${ADC_IRQ}    1
    Nvic Pending Bit Should Be    1    ${ADC_IRQ}    1

Wide Ainsel And Round Robin Are Stored
    Write ADC    ${ADC_CS}    0x01008001
    ADC Bits Should Be    ${ADC_CS}    0x01fff000    0x01008000

Round Robin Advances To The Next Input
    Set Default Voltage    0    0.4
    Set Default Voltage    1    0.8
    Set Default Voltage    2    1.6
    Write ADC    ${ADC_FCS}    ${FCS_EN}
    Write ADC    ${ADC_CS}    0x00060009
    Run For    0.00006
    FOR    ${expected}    IN    0x1f0    0x3e1    0x7c1    0x3e1    0x7c1    0x3e1
        ${value}=    Read Fifo
        Should Be Equal As Integers    ${value}    ${expected}
    END

A9 Waiting Samples Are Requested By Dma
    Enable ADC
    Set Default Voltage    0    0.4
    Write ADC    ${ADC_FCS}    0x01000009
    FOR    ${i}    IN RANGE    4
        Write ADC    ${ADC_CS}    0x5
        Run For    0.00001
    END
    Start Adc Dma    4
    Run For    0.001
    ${left}=    Dma Count
    Should Be Equal As Integers    ${left}    0

A10 Threshold Does Not Delay Dma
    Enable ADC
    Set Default Voltage    0    0.4
    Write ADC    ${ADC_FCS}    0x04000009
    Start Adc Dma    4
    FOR    ${i}    IN RANGE    2
        Write ADC    ${ADC_CS}    0x5
        Run For    0.00001
    END
    Run For    0.001
    ${left}=    Dma Count
    Should Be Equal As Integers    ${left}    2

Dma Keeps Up At 500 kS/s
    Set Adc Clock Frequency    48
    Set Quantum    0.00001
    Enable ADC
    Set Default Voltage    0    0.4
    Write ADC    ${ADC_FCS}    0x01000009
    Start Adc Dma    1000    2    1
    Write ADC    ${ADC_DIV}    0
    Write ADC    ${ADC_CS}    0x9
    Run For    0.00201
    ${left}=    Dma Count
    Should Be Equal As Integers    ${left}    0
    ${fcs}=    Read ADC    ${ADC_FCS}
    ${over}=    Evaluate    (int("${fcs}", 0) >> 11) & 1
    Should Be Equal As Integers    ${over}    0

Dma Transfers Bytes
    Dma Data Sizes Should Be Right    0

Dma Transfers Halfwords
    Dma Data Sizes Should Be Right    1

Dma Round Robin Preserves Order
    Check Dma Round Robin Order

Dma Enabled After Samples Arrived
    Check Dma Enabled After Samples

Dma With Threshold 0 Moves Only Stored Samples
    Check Dma With Threshold 0

Interrupt Comes With The Sample That Reaches The Threshold
    Check Interrupt Of An Arriving Sample

Reference Voltage Sets The Scale
    Enable ADC
    Set Default Voltage    0    0.9
    Execute Command    sysbus.adc ReferenceVoltage 1.8
    Write ADC    ${ADC_CS}    0x5
    Run For    0.00001
    ADC Should Be    ${ADC_RESULT}    0x800
    Run Keyword And Expect Error    *higher than 0 V*    Execute Command    sysbus.adc ReferenceVoltage 0
    Run Keyword And Expect Error    *higher than 0 V*    Execute Command    sysbus.adc ReferenceVoltage -1
    ${reference}=    Execute Command    sysbus.adc ReferenceVoltage
    Should Be Equal As Numbers    ${reference.strip()}    1.8

Dma Registers Can Be Written While Samples Arrive
    [Documentation]    The DMA and the event timer used to take the locks in opposite orders and hang Renode
    [Timeout]    30 seconds
    Check Dma Registers While Samples Arrive

Divider Rates Match Hardware
    # Periods measured in Q2 on RP2350
    FOR    ${megahertz}    IN    12    48
        Divider Rate Case    ${megahertz}    0.000001    0x0    97    96
        Divider Rate Case    ${megahertz}    0.000001    0x3280    147    103
        Divider Rate Case    ${megahertz}    0.000001    0x5f00    192    192
        Divider Rate Case    ${megahertz}    0.000001    0x6000    193    97
        Divider Rate Case    ${megahertz}    0.000001    0xc880    297    201.5
    END

Polling Does Not Slow Conversions Down
    [Documentation]    Time between two accesses is not a whole number of clk_adc cycles, the rest must not be lost
    [Template]    Sample Count With Polling
    # clk_adc source, its frequency, FCS, INTE
    0x800    48000000    0x1    0
    0x840    11000000    0x01000001    1

Conversions Keep Their Rate With Requests
    [Template]    Sample Count Without Polling
    0x800    48000000    0x01000001    1
    0x840    11000000    0x9    0
