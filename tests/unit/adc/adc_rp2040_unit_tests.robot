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
${ADC_HANDLER_MAIN}    0x20001000
${ADC_VECTOR_TABLE}    0x20002000
${ADC_HANDLER_BUFFER}  0x20003000

*** Test Cases ***

Reset Values
    ADC Should Be    ${ADC_CS}    0
    ADC Should Be    ${ADC_FCS}    0x100
    ADC Should Be    ${ADC_INTR}    1

Single Conversion Takes 96 Cycles
    Write ADC    ${ADC_FCS}    ${FCS_EN}
    Enable ADC
    Write ADC    ${ADC_CS}    0x5
    # 96 cycles are 8 us
    Run For    0.000007
    ADC Bits Should Be    ${ADC_CS}    ${ADC_READY}    0
    ADC Bits Should Be    ${ADC_FCS}    ${ADC_LEVEL_MASK}    0
    Run For    0.000002
    ADC Bits Should Be    ${ADC_CS}    ${ADC_READY}    ${ADC_READY}
    ADC Bits Should Be    ${ADC_FCS}    ${ADC_LEVEL_MASK}    0x10000

Fifo Shift Is Applied On The Write
    Enable ADC
    Set Default Voltage    0    1.6
    Write ADC    ${ADC_FCS}    ${{${FCS_EN} | ${FCS_SHIFT}}}
    Write ADC    ${ADC_CS}    0x5
    Run For    0.00001
    ADC Should Be    ${ADC_RESULT}    0x7c1
    ${value}=    Read Fifo
    Should Be Equal As Integers    ${value}    0x7c

Fifo Over Keeps Old Samples And Under Is Set
    Enable ADC
    # 9 different voltages: 0.1, 0.2 ... 0.9 V, the last one has to be lost
    Feed Samples    0    0.1    0.1    9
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
        ${expected}=    Evaluate    round((${i} + 1) * 0.1 / 3.3 * 4095)
        Should Be Equal As Integers    ${value}    ${expected}
    END
    Read Fifo
    ${fcs}=    Read ADC    ${ADC_FCS}
    ${under}=    Evaluate    (int("${fcs}", 0) >> 10) & 1
    Should Be Equal As Integers    ${under}    1

Clock Zero Pauses And Resumes
    Enable ADC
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
    Enable ADC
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
    ADC Should Be    ${ADC_INTS}    0

A2 Forced Interrupt Reaches Both Cores
    Write ADC    ${ADC_INTF}    1
    ADC Should Be    ${ADC_INTS}    1
    Nvic Pending Bit Should Be    0    ${ADC_IRQ}    1
    Nvic Pending Bit Should Be    1    ${ADC_IRQ}    1

A1 Interrupt Handler Drains Eight Samples On Both Cores
    FOR    ${core}    IN    0    1
        Execute Command    sysbus.adc Reset
        Enable ADC
        Set Default Voltage    0    0.4
        Write ADC    ${ADC_FCS}    ${FCS_EN}
        FOR    ${i}    IN RANGE    8
            Write ADC    ${ADC_CS}    0x5
            Run For    0.00001
        END
        # Eight samples are waiting, so the handler reads eight real values rather than underflowing.
        Write ADC    ${ADC_FCS}    0x04000001

        ${handler}=    Evaluate    hex(int("${ADC_HANDLER_MAIN}", 0) + 2)
        ${buffer}=    Evaluate    hex(int("${ADC_HANDLER_BUFFER}", 0) + 0x100 * ${core})
        ${fifo}=    Evaluate    hex(int("${ADC_BASE}", 0) + int("${ADC_FIFO}", 0))
        # main: b main; handler: read eight words from r0 into r1, then return from the exception.
        # Two Thumb halfwords are packed into each 32-bit write.
        @{program}=    Create List    0x2208e7fe    0x600b6803    0x3a013104    0x4770d1fa
        ${address}=    Evaluate    hex(int("${ADC_HANDLER_MAIN}", 0))
        FOR    ${word}    IN    @{program}
            ${wordString}=    Evaluate    hex(int("${word}", 0))
            Execute Command    sysbus WriteDoubleWord ${address} ${wordString}
            ${address}=    Evaluate    hex(int("${address}", 0) + 4)
        END
        ${vectorEntry}=    Evaluate    hex(int("${ADC_VECTOR_TABLE}", 0) + 4 * (16 + ${ADC_IRQ}))
        ${resetEntry}=    Evaluate    hex(int("${ADC_VECTOR_TABLE}", 0) + 4)
        ${resetVector}=    Evaluate    hex(int("${ADC_HANDLER_MAIN}", 0) + 1)
        ${handlerThumb}=    Evaluate    hex(int("${handler}", 0) + 1)
        ${irqBit}=    Evaluate    hex(1 << ${ADC_IRQ})
        Execute Command    sysbus WriteDoubleWord ${ADC_VECTOR_TABLE} 0x20040000
        Execute Command    sysbus WriteDoubleWord ${resetEntry} ${resetVector}
        Execute Command    sysbus WriteDoubleWord ${vectorEntry} ${handlerThumb}
        Execute Command    sysbus WriteDoubleWord 0xe000ed08 ${ADC_VECTOR_TABLE} sysbus.cpu${core}
        Execute Command    cpu${core} VectorTableOffset ${ADC_VECTOR_TABLE}
        Execute Command    sysbus WriteDoubleWord 0xe000e280 ${irqBit} sysbus.cpu${core}
        Execute Command    sysbus WriteDoubleWord 0xe000e100 ${irqBit} sysbus.cpu${core}
        Execute Command    cpu${core} PC ${ADC_HANDLER_MAIN}
        Execute Command    cpu${core} SP 0x20040000
        Execute Command    cpu${core} SetRegister 0 ${fifo}
        Execute Command    cpu${core} SetRegister 1 ${buffer}
        Execute Command    cpu${core} SetRegister 28 0
        Execute Command    cpu${core} SetRegister 19 0
        Execute Command    cpu${core} IsHalted false
        Run For    0.000001
        Write ADC    ${ADC_INTE}    1
        Run For    0.001
        Execute Command    cpu${core} IsHalted true

        FOR    ${i}    IN RANGE    8
            ${address}=    Evaluate    hex(int("${buffer}", 0) + 4 * ${i})
            ${value}=    Execute Command    sysbus ReadDoubleWord ${address}
            Should Be Equal As Integers    ${value.strip()}    0x1f0
        END
        ADC Bits Should Be    ${ADC_FCS}    ${ADC_LEVEL_MASK}    0
        ADC Should Be    ${ADC_INTS}    0
    END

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
    Divider Sample Count    0xc800    0.032    1907    1909

A6 Fractional Divider
    [Tags]    robot:skip-on-failure    A6
    Divider Sample Count    0xc880    0.032    1903    1905

A7 Divider Below Conversion Time
    [Tags]    robot:skip-on-failure    A7
    Divider Sample Count    0x3200    0.016    1879    1881

A9 Waiting Samples Are Requested By Dma
    [Tags]    robot:skip-on-failure    A9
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

A11 Positive Out Of Range Voltage Is Clamped
    Out Of Range Voltage Is Clamped    5    0xfff

A11 Negative Out Of Range Voltage Is Clamped
    Out Of Range Voltage Is Clamped    -1    0

A12 Reference Is The Adc Supply
    Enable ADC
    Write Register    ${PADS_BASE}    0x00    1
    Set Default Voltage    0    1.65
    Write ADC    ${ADC_FCS}    ${FCS_EN}
    Write ADC    ${ADC_CS}    0x5
    Run For    0.00001
    ${result}=    Read ADC    ${ADC_RESULT}
    Should Be Equal As Integers    ${result}    0x800

A13 Set Alias Does Not Clear Under
    Write ADC    ${ADC_FCS}    ${FCS_EN}
    Read Fifo
    Write ADC Alias    ${ADC_SET}    ${ADC_FCS}    ${FCS_SHIFT}
    ${fcs}=    Read ADC    ${ADC_FCS}
    ${under}=    Evaluate    (int("${fcs}", 0) >> 10) & 1
    Should Be Equal As Integers    ${under}    1

A14 Reset Clears The Fifo
    Enable ADC
    Set Default Voltage    0    0.4
    Write ADC    ${ADC_FCS}    ${FCS_EN}
    Write ADC    ${ADC_CS}    0x5
    Run For    0.00001
    Execute Command    sysbus.adc Reset
    ADC Should Be    ${ADC_FCS}    0x100

A17 Start Once Reads Zero During Conversion
    Enable ADC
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
    Enable ADC
    Write ADC    ${ADC_CS}    0x60005
    Run For    0.00001
    ${cs}=    Read ADC    ${ADC_CS}
    ${ainsel}=    Evaluate    (int("${cs}", 0) >> 12) & 0xf
    Should Be Equal As Integers    ${ainsel}    1

A20 Disable Clears Ready
    [Tags]    robot:skip-on-failure    A20
    Enable ADC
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

A22 Start Once Together With Enable Is Lost
    [Tags]    robot:skip-on-failure    A22
    Write ADC    ${ADC_FCS}    ${FCS_EN}
    Write ADC    ${ADC_CS}    0x5
    Run For    0.00002
    ${level}=    Fifo Level
    Should Be Equal As Integers    ${level}    0

A21 Alias Fifo Read Does Not Pop
    Enable ADC
    Write ADC    ${ADC_FCS}    ${FCS_EN}
    FOR    ${i}    IN RANGE    2
        Write ADC    ${ADC_CS}    0x5
        Run For    0.00001
    END
    Read ADC Alias    ${ADC_SET}    ${ADC_FIFO}
    ${level}=    Fifo Level
    Should Be Equal As Integers    ${level}    2

*** Keywords ***

# The divider ticks every 1 + INT + FRAC/256 cycles from the write to DIV, the first conversion waits for the first
# tick. A tick is lost when the previous conversion started less than 97 cycles before. RESULT is the index of the last
# sample, counted from 0: 1908, 1904 and 1880 for the three dividers, +-1 for the end of the quantum.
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
    Enable ADC
    Set Default Voltage    0    ${voltage}
    Write ADC    ${ADC_FCS}    ${FCS_EN}
    Write ADC    ${ADC_CS}    0x5
    Run For    0.00001
    ${result}=    Read ADC    ${ADC_RESULT}
    ${fifo}=    Read Fifo
    Log    voltage=${voltage}, RESULT=${result}, FIFO=${fifo}
    Should Be Equal As Integers    ${result}    ${expected}
    Should Be Equal As Integers    ${fifo}    ${expected}
