*** Settings ***
Resource        adc_common.resource
Resource        ../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Setup      Prepare ADC
Test Teardown   Execute Command    Clear
Test Timeout    120 seconds

*** Variables ***
${SETUP}           adc_rp2040_unit_tests.resc
${ADC_BASE}        0x4004c000
${CLOCKS_BASE}     0x40008000
${XOSC_BASE}       0x40024000
${ADC_CTRL}        0x60
${ADC_IRQ}         22
${PADS_BASE}       0x4001c000
${DMA_BASE}        0x50000000
${DMA_DREQ}        36
${DMA_TREQ_SHIFT}  15

*** Test Cases ***

Reset Values
    ADC Should Be    ${ADC_CS}    0
    ADC Should Be    ${ADC_FCS}    0x100
    ADC Should Be    ${ADC_INTR}    1

Single Conversion Takes 96 Cycles
    Write ADC    ${ADC_FCS}    ${FCS_EN}
    Write ADC    ${ADC_CS}    ${ADC_EN}
    Write ADC    ${ADC_CS}    0x5
    Run For    0.000004
    ADC Bits Should Be    ${ADC_CS}    ${ADC_READY}    0
    # The monitor quantum is 1 us; the 96-cycle conversion is observed at 9 us.
    Run For    0.000005
    ADC Bits Should Be    ${ADC_CS}    ${ADC_READY}    ${ADC_READY}

Fifo Shift Is Applied On The Write
    Set Default Voltage    0    1.6
    Write ADC    ${ADC_FCS}    ${{${FCS_EN} | ${FCS_SHIFT}}}
    Write ADC    ${ADC_CS}    0x5
    Run For    0.00001
    ADC Should Be    ${ADC_RESULT}    0x7c1
    ${value}=    Read Fifo
    Should Be Equal As Integers    ${value}    0x7c

Fifo Over Keeps Old Samples And Under Is Set
    Set Default Voltage    0    0.4
    Write ADC    ${ADC_FCS}    ${FCS_EN}
    FOR    ${i}    IN RANGE    9
        Write ADC    ${ADC_CS}    0x5
        Run For    0.00001
    END
    ${fcs}=    Read ADC    ${ADC_FCS}
    ${over}=    Evaluate    (int("${fcs}", 0) >> 11) & 1
    Should Be Equal As Integers    ${over}    1
    FOR    ${i}    IN RANGE    8
        ${value}=    Read Fifo
        Should Be Equal As Integers    ${value}    0x1f0
    END
    Read Fifo
    ${fcs}=    Read ADC    ${ADC_FCS}
    ${under}=    Evaluate    (int("${fcs}", 0) >> 10) & 1
    Should Be Equal As Integers    ${under}    1

Clock Zero Pauses And Resumes
    Write ADC    ${ADC_FCS}    ${FCS_EN}
    Write ADC    ${ADC_CS}    0x5
    Run For    0.000004
    Write Register    ${CLOCKS_BASE}    ${ADC_CTRL}    0x60
    Run For    0.00002
    ADC Bits Should Be    ${ADC_FCS}    ${ADC_LEVEL_MASK}    0
    Write Register    ${CLOCKS_BASE}    ${ADC_CTRL}    0x860
    Run For    0.00002
    ADC Bits Should Be    ${ADC_FCS}    ${ADC_LEVEL_MASK}    0x10000

Fed Samples Are Used In Order
    Feed Samples    0    0.4    0.8    2
    Write ADC    ${ADC_FCS}    ${FCS_EN}
    FOR    ${i}    IN RANGE    2
        Write ADC    ${ADC_CS}    0x5
        Run For    0.00001
    END
    ${first}=    Read Fifo
    Should Be Equal As Integers    ${first}    0x1f0
    ${second}=    Read Fifo
    Should Be Equal As Integers    ${second}    0x5d1

# --- Reproductions: expected behaviour, tagged robot:skip-on-failure ---
# A1 aborts Renode and is deliberately added with its fix in step 2.

A2 Interrupt Status After Reset
    [Tags]    robot:skip-on-failure    A2
    ADC Should Be    ${ADC_INTS}    0

A2 Forced Interrupt Reaches Both Cores
    [Tags]    robot:skip-on-failure    A2
    Write ADC    ${ADC_INTF}    1
    ADC Should Be    ${ADC_INTS}    1
    Nvic Pending Bit Should Be    0    ${ADC_IRQ}    1
    Nvic Pending Bit Should Be    1    ${ADC_IRQ}    1

A3 Round Robin Advances To The Next Input
    [Tags]    robot:skip-on-failure    A3
    Set Default Voltage    0    0.4
    Set Default Voltage    1    0.8
    Set Default Voltage    2    1.6
    Write ADC    ${ADC_FCS}    ${FCS_EN}
    Write ADC    ${ADC_CS}    0x60009
    Run For    0.00006
    FOR    ${expected}    IN    0x1f0    0x3e1    0x7c1    0x3e1    0x7c1    0x3e1
        ${value}=    Read Fifo
        Should Be Equal As Integers    ${value}    ${expected}
    END

A4 Disable Stops Start Many
    [Tags]    robot:skip-on-failure    A4
    Set Default Voltage    0    0.4
    Set Default Voltage    1    0.8
    Set Default Voltage    2    1.6
    Write ADC    ${ADC_FCS}    ${FCS_EN}
    Write ADC    ${ADC_CS}    0x60009
    Run For    0.00006
    FOR    ${i}    IN RANGE    6
        Read Fifo
    END
    ${before}=    Fifo Level
    Write ADC Alias    ${ADC_CLEAR}    ${ADC_CS}    ${ADC_EN}
    Run For    0.00002
    ${after20}=    Fifo Level
    Run For    0.00004
    ${after40}=    Fifo Level
    Log    LEVEL before=${before}, after 20 us=${after20}, after 40 us=${after40}
    Should Be Equal As Integers    ${after20}    ${before}
    Should Be Equal As Integers    ${after40}    ${before}

A5 Stop Many Finishes The Conversion
    [Tags]    robot:skip-on-failure    A5
    Write ADC    ${ADC_FCS}    ${FCS_EN}
    Write ADC    ${ADC_CS}    0x9
    Run For    0.000003
    Write ADC Alias    ${ADC_CLEAR}    ${ADC_CS}    ${ADC_MANY}
    ADC Bits Should Be    ${ADC_CS}    ${ADC_READY}    0
    Run For    0.00002
    ADC Bits Should Be    ${ADC_FCS}    ${ADC_LEVEL_MASK}    0x10000

A6 Integer Divider
    [Tags]    robot:skip-on-failure    A6
    Divider Sample Count    0xc800    0.032    1909    1910

A6 Fractional Divider
    [Tags]    robot:skip-on-failure    A6
    Divider Sample Count    0xc880    0.032    1905    1906

A7 Divider Below Conversion Time
    [Tags]    robot:skip-on-failure    A7
    Divider Sample Count    0x3200    0.016    1881    1883

A9 Waiting Samples Are Requested By Dma
    [Tags]    robot:skip-on-failure    A9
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

A11 Positive Out Of Range Voltage Is Clamped
    [Tags]    robot:skip-on-failure    A11
    Out Of Range Voltage Is Clamped    5    0xfff

A11 Negative Out Of Range Voltage Is Clamped
    [Tags]    robot:skip-on-failure    A11
    Out Of Range Voltage Is Clamped    -1    0xfff

A12 Reference Is The Adc Supply
    [Tags]    robot:skip-on-failure    A12
    Write Register    ${PADS_BASE}    0x00    1
    Set Default Voltage    0    1.65
    Write ADC    ${ADC_FCS}    ${FCS_EN}
    Write ADC    ${ADC_CS}    0x5
    Run For    0.00001
    ${result}=    Read ADC    ${ADC_RESULT}
    Should Be Equal As Integers    ${result}    0x800

A13 Set Alias Does Not Clear Under
    [Tags]    robot:skip-on-failure    A13
    Write ADC    ${ADC_FCS}    ${FCS_EN}
    Read Fifo
    Write ADC Alias    ${ADC_SET}    ${ADC_FCS}    ${FCS_SHIFT}
    ${fcs}=    Read ADC    ${ADC_FCS}
    ${under}=    Evaluate    (int("${fcs}", 0) >> 10) & 1
    Should Be Equal As Integers    ${under}    1

A14 Reset Clears The Fifo
    [Tags]    robot:skip-on-failure    A14
    Set Default Voltage    0    0.4
    Write ADC    ${ADC_FCS}    ${FCS_EN}
    Write ADC    ${ADC_CS}    0x5
    Run For    0.00001
    Execute Command    sysbus.adc Reset
    ADC Should Be    ${ADC_FCS}    0x100

A17 Start Once Reads Zero During Conversion
    [Tags]    robot:skip-on-failure    A17
    Write ADC    ${ADC_CS}    0x5
    ADC Should Be    ${ADC_CS}    0x1

A18 Divider Starts From The Div Write
    [Tags]    robot:skip-on-failure    A18
    Write ADC    ${ADC_FCS}    ${FCS_EN}
    Write ADC    ${ADC_DIV}    0x3e700
    Run For    0.000025
    Write ADC    ${ADC_CS}    0x9
    ${elapsed}=    First Sample Elapsed
    Log    first sample after START_MANY: ${elapsed} s
    Should Be True    0.000065 <= ${elapsed} <= 0.000068

A18 Div Write Restarts Conversion
    [Tags]    robot:skip-on-failure    A18
    Write ADC    ${ADC_FCS}    ${FCS_EN}
    Write ADC    ${ADC_DIV}    0x3e700
    Write ADC    ${ADC_CS}    0x9
    First Sample Elapsed
    Read Fifo
    Run For    0.0000416667
    Write ADC    ${ADC_DIV}    0x3e700
    ${elapsed}=    First Sample Elapsed
    Log    next sample after DIV write: ${elapsed} s
    Should Be True    0.000007 <= ${elapsed} <= 0.00001

A19 Round Robin Advances After Start Once
    [Tags]    robot:skip-on-failure    A19
    Write ADC    ${ADC_CS}    0x60005
    Run For    0.00001
    ${cs}=    Read ADC    ${ADC_CS}
    ${ainsel}=    Evaluate    (int("${cs}", 0) >> 12) & 0xf
    Should Be Equal As Integers    ${ainsel}    1

A20 Disable Clears Ready
    [Tags]    robot:skip-on-failure    A20
    Write ADC    ${ADC_FCS}    ${FCS_EN}
    Write ADC    ${ADC_CS}    0x5
    Run For    0.00001
    Write ADC Alias    ${ADC_CLEAR}    ${ADC_CS}    ${ADC_EN}
    ADC Bits Should Be    ${ADC_CS}    0x101    0

A20 Start Once While Disabled Is Ignored
    [Tags]    robot:skip-on-failure    A20
    Write ADC    ${ADC_FCS}    ${FCS_EN}
    Write ADC    ${ADC_CS}    ${ADC_ONCE}
    Write ADC Alias    ${ADC_SET}    ${ADC_CS}    ${ADC_EN}
    Run For    0.00002
    ${level}=    Fifo Level
    Should Be Equal As Integers    ${level}    0

A21 Alias Fifo Read Does Not Pop
    [Tags]    robot:skip-on-failure    A21
    Write ADC    ${ADC_FCS}    ${FCS_EN}
    FOR    ${i}    IN RANGE    2
        Write ADC    ${ADC_CS}    0x5
        Run For    0.00001
    END
    Read ADC Alias    ${ADC_SET}    ${ADC_FIFO}
    ${level}=    Fifo Level
    Should Be Equal As Integers    ${level}    2

*** Keywords ***

Divider Sample Count
    [Arguments]    ${div}    ${seconds}    ${minimum}    ${maximum}
    Feed Samples    0    0    0.000805860805860806    4000
    Write ADC    ${ADC_FCS}    ${FCS_EN}
    Write ADC    ${ADC_DIV}    ${div}
    Write ADC    ${ADC_CS}    0x9
    Run For    ${seconds}
    ${result}=    Read ADC    ${ADC_RESULT}
    ${index}=    Evaluate    int("${result}", 0)
    Log    last sample index=${index}, DIV=${div}
    Should Be True    ${minimum} <= ${index} <= ${maximum}

Out Of Range Voltage Is Clamped
    [Arguments]    ${voltage}    ${expected}
    Set Default Voltage    0    ${voltage}
    Write ADC    ${ADC_FCS}    ${FCS_EN}
    Write ADC    ${ADC_CS}    0x5
    Run For    0.00001
    ${result}=    Read ADC    ${ADC_RESULT}
    ${fifo}=    Read Fifo
    Log    voltage=${voltage}, RESULT=${result}, FIFO=${fifo}
    Should Be Equal As Integers    ${result}    ${expected}
    Should Be Equal As Integers    ${fifo}    ${expected}
