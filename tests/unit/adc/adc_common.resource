*** Variables ***

# Register offsets are the same on RP2040 and RP2350.
${ADC_CS}          0x00
${ADC_RESULT}      0x04
${ADC_FCS}         0x08
${ADC_FIFO}        0x0c
${ADC_DIV}         0x10
${ADC_INTR}        0x14
${ADC_INTE}        0x18
${ADC_INTF}        0x1c
${ADC_INTS}        0x20

# Aliases of the register block.
${ADC_XOR}         0x1000
${ADC_SET}         0x2000
${ADC_CLEAR}       0x3000

${ADC_EN}          0x1
${ADC_ONCE}        0x4
${ADC_MANY}        0x8
${ADC_READY}       0x100
${ADC_AINSEL_MASK}  0xf000
${ADC_LEVEL_MASK}   0xf0000
${FCS_EN}          0x1
${FCS_SHIFT}       0x2
${FCS_DREQ}        0x8
${FCS_UNDER}       0x400
${FCS_OVER}        0x800

*** Keywords ***

# Shared helpers for the ADC suites. The chip-specific .robot file defines
# ${SETUP}, ${ADC_BASE}, ${CLOCKS_BASE}, ${XOSC_BASE}, ${ADC_CTRL}, ${ADC_IRQ},
# ${DMA_BASE}, ${DMA_DREQ} and ${DMA_TREQ_SHIFT}.

Prepare ADC
    Execute Command    include @${CURDIR}/${SETUP}
    # clk_adc from XOSC, ENABLE. One conversion is 96 cycles of clk_adc.
    Write Register    ${XOSC_BASE}    0x00    0xfabaa0
    Write Register    ${CLOCKS_BASE}    ${ADC_CTRL}    0x860

Set Adc Clock Frequency
    [Arguments]    ${megahertz}
    IF    ${megahertz} == 48
        # PLL USB: 12 MHz * 100 / (5 * 5) = 48 MHz, then select it for clk_adc.
        Write Register    ${PLLUSB_BASE}    0x00    1
        Write Register    ${PLLUSB_BASE}    0x08    100
        Write Register    ${PLLUSB_BASE}    0x0c    0x55000
        Write Register    ${PLLUSB_BASE}    0x04    0x04
        Write Register    ${CLOCKS_BASE}    ${ADC_CTRL}    0x800
    ELSE
        Write Register    ${CLOCKS_BASE}    ${ADC_CTRL}    0x860
    END

Write Register
    [Arguments]    ${base}    ${offset}    ${value}
    ${address}=    Evaluate    hex(int("${base}", 0) + int("${offset}", 0))
    Execute Command    sysbus WriteDoubleWord ${address} ${value}

Read Register
    [Arguments]    ${base}    ${offset}
    ${address}=    Evaluate    hex(int("${base}", 0) + int("${offset}", 0))
    ${value}=    Execute Command    sysbus ReadDoubleWord ${address}
    RETURN    ${value.strip()}

Write ADC
    [Arguments]    ${offset}    ${value}
    Write Register    ${ADC_BASE}    ${offset}    ${value}

Read ADC
    [Arguments]    ${offset}
    ${value}=    Read Register    ${ADC_BASE}    ${offset}
    RETURN    ${value}

Write ADC Alias
    [Arguments]    ${alias}    ${offset}    ${value}
    ${address}=    Evaluate    int("${alias}", 0) + int("${offset}", 0)
    Write ADC    ${address}    ${value}

Read ADC Alias
    [Arguments]    ${alias}    ${offset}
    ${address}=    Evaluate    int("${alias}", 0) + int("${offset}", 0)
    ${value}=    Read ADC    ${address}
    RETURN    ${value}

ADC Should Be
    [Arguments]    ${offset}    ${expected}
    ${value}=    Read ADC    ${offset}
    Should Be Equal As Integers    ${value}    ${expected}

ADC Bits Should Be
    [Arguments]    ${offset}    ${mask}    ${expected}
    ${value}=    Read ADC    ${offset}
    ${bits}=    Evaluate    int("${value}", 0) & int("${mask}", 0)
    Should Be Equal As Integers    ${bits}    ${expected}

Run For
    [Arguments]    ${seconds}
    Execute Command    emulation RunFor "${seconds}"

Set Quantum
    [Arguments]    ${seconds}
    Execute Command    emulation SetGlobalQuantum "${seconds}"

# START_ONCE written together with EN is lost on hardware, so EN comes first
Enable ADC
    Write ADC    ${ADC_CS}    ${ADC_EN}
    Run For    0.000002
    ADC Bits Should Be    ${ADC_CS}    ${ADC_READY}    ${ADC_READY}

Read Fifo
    ${value}=    Read ADC    ${ADC_FIFO}
    RETURN    ${value}

Fifo Level
    ${fcs}=    Read ADC    ${ADC_FCS}
    ${level}=    Evaluate    (int("${fcs}", 0) >> 16) & 0xf
    RETURN    ${level}

Set Default Voltage
    [Arguments]    ${channel}    ${voltage}
    Execute Command    sysbus.adc SetDefaultVoltageOnChannel ${channel} ${voltage}

Feed Samples
    [Arguments]    ${channel}    ${start}    ${step}    ${count}
    Execute Command    sysbus.adc FeedVoltageSampleToChannel ${channel} ${start} ${step} 1 ${count}

Nvic Pending Bit Should Be
    [Arguments]    ${core}    ${irq}    ${expected}
    ${address}=    Evaluate    hex(0xe000e200 + 4 * (int(${irq}) // 32))
    ${value}=    Execute Command    sysbus ReadDoubleWord ${address} sysbus.cpu${core}
    ${bit}=    Evaluate    (int("${value.strip()}", 0) >> (int(${irq}) % 32)) & 1
    Should Be Equal As Integers    ${bit}    ${expected}    IRQ ${irq} on core ${core}

# Channel 0. size: 0 = byte, 1 = halfword, 2 = word. The source address is
# constant; optionally increment the destination and select another destination.
Start Adc Dma
    [Arguments]    ${count}    ${size}=2    ${incrementWrite}=0    ${destination}=0x20020000
    ${source}=    Evaluate    hex(int("${ADC_BASE}", 0) + int("${ADC_FIFO}", 0))
    ${ctrl}=    Evaluate    1 | ${size} << 2 | ${incrementWrite} << ${DMA_INCR_WRITE} | ${DMA_DREQ} << ${DMA_TREQ_SHIFT}
    Write Register    ${DMA_BASE}    0x00    ${source}
    Write Register    ${DMA_BASE}    0x04    ${destination}
    Write Register    ${DMA_BASE}    0x08    ${count}
    Write Register    ${DMA_BASE}    0x0c    ${ctrl}

Dma Count
    ${count}=    Read Register    ${DMA_BASE}    0x08
    RETURN    ${count}

Dma Data Sizes Should Be Right
    [Arguments]    ${size}
    Enable ADC
    Set Default Voltage    0    0.4
    Write ADC    ${ADC_FCS}    0x01000009
    FOR    ${i}    IN RANGE    2
        Write ADC    ${ADC_CS}    0x5
        Run For    0.00001
    END
    Start Adc Dma    2    ${size}    1
    Run For    0.001
    ${left}=    Dma Count
    Should Be Equal As Integers    ${left}    0
    IF    ${size} == 0
        ${first}=    Execute Command    sysbus ReadByte 0x20020000
        ${second}=    Execute Command    sysbus ReadByte 0x20020001
        Should Be Equal As Integers    ${first.strip()}    0xf0
        Should Be Equal As Integers    ${second.strip()}    0xf0
    ELSE IF    ${size} == 1
        ${first}=    Execute Command    sysbus ReadWord 0x20020000
        ${second}=    Execute Command    sysbus ReadWord 0x20020002
        Should Be Equal As Integers    ${first.strip()}    0x1f0
        Should Be Equal As Integers    ${second.strip()}    0x1f0
    ELSE
        ${first}=    Execute Command    sysbus ReadDoubleWord 0x20020000
        ${second}=    Execute Command    sysbus ReadDoubleWord 0x20020004
        Should Be Equal As Integers    ${first.strip()}    0x1f0
        Should Be Equal As Integers    ${second.strip()}    0x1f0
    END

Check Dma Round Robin Order
    Enable ADC
    Set Default Voltage    0    0.4
    Set Default Voltage    1    0.8
    Set Default Voltage    2    1.6
    Write ADC    ${ADC_FCS}    0x01000009
    Start Adc Dma    3    2    1
    Write ADC    ${ADC_DIV}    0
    Write ADC    ${ADC_CS}    0x00060009
    Run For    0.0001
    Write ADC    ${ADC_CS}    0x00060001
    ${left}=    Dma Count
    Should Be Equal As Integers    ${left}    0
    ${first}=    Execute Command    sysbus ReadDoubleWord 0x20020000
    ${second}=    Execute Command    sysbus ReadDoubleWord 0x20020004
    ${third}=    Execute Command    sysbus ReadDoubleWord 0x20020008
    Should Be Equal As Integers    ${first.strip()}    0x1f0
    Should Be Equal As Integers    ${second.strip()}    0x3e1
    Should Be Equal As Integers    ${third.strip()}    0x7c1

Check Dma Enabled After Samples
    Enable ADC
    Set Default Voltage    0    0.4
    Write ADC    ${ADC_FCS}    ${FCS_EN}
    FOR    ${i}    IN RANGE    2
        Write ADC    ${ADC_CS}    0x5
        Run For    0.00001
    END
    Write ADC    ${ADC_FCS}    0x01000009
    Start Adc Dma    2
    Run For    0.001
    ${left}=    Dma Count
    Should Be Equal As Integers    ${left}    0

# The hardware also reads an empty FIFO here and sets UNDER, the model deliberately does not (decision D5)
Check Dma With Threshold 0
    Enable ADC
    Set Default Voltage    0    0.4
    Write ADC    ${ADC_FCS}    0x00000009
    Start Adc Dma    4
    Run For    0.0001
    ${left}=    Dma Count
    Should Be Equal As Integers    ${left}    4
    FOR    ${i}    IN RANGE    2
        Write ADC    ${ADC_CS}    0x5
        Run For    0.00001
    END
    ${left}=    Dma Count
    Should Be Equal As Integers    ${left}    2
    ADC Bits Should Be    ${ADC_FCS}    ${{${ADC_LEVEL_MASK} | ${FCS_UNDER}}}    0
    ${value}=    Execute Command    sysbus ReadDoubleWord 0x20020000
    Should Be Equal As Integers    ${value.strip()}    0x1f0

# INTE is set before the conversions, so the event timer has to raise the interrupt
Check Interrupt Of An Arriving Sample
    Write ADC    ${ADC_FCS}    0x04000001
    Write ADC    ${ADC_INTE}    1
    Write ADC    ${ADC_CS}    0x9
    # 97 + 3 * 96 cycles at 12 MHz are 32.1 us
    Run For    0.000030
    Nvic Pending Bit Should Be    0    ${ADC_IRQ}    0
    Nvic Pending Bit Should Be    1    ${ADC_IRQ}    0
    Run For    0.000004
    Nvic Pending Bit Should Be    0    ${ADC_IRQ}    1
    Nvic Pending Bit Should Be    1    ${ADC_IRQ}    1
    ADC Should Be    ${ADC_INTS}    1

# Writes of another channel take the lock of the DMA while the event timer of the ADC requests transfers
# OVER is not checked: transfers done by the thread of the monitor can be late, accesses of firmware are not
Check Dma Registers While Samples Arrive
    Set Adc Clock Frequency    48
    Set Quantum    0.00001
    Write ADC    ${ADC_FCS}    0x01000009
    Start Adc Dma    0xfffffff
    Write ADC    ${ADC_CS}    0x9
    Start Emulation
    FOR    ${i}    IN RANGE    500
        Write Register    ${DMA_BASE}    0x40    0x20010000
    END
    Execute Command    pause
    ${left}=    Dma Count
    Should Be True    int("${left}", 0) < 0xffffff0

# Poll the FIFO without letting a bug in the test make the suite hang.
First Sample Elapsed
    ${elapsed}=    Set Variable    0.0
    FOR    ${i}    IN RANGE    100
        Run For    0.000001
        ${elapsed}=    Evaluate    ${elapsed} + 0.000001
        ${level}=    Fifo Level
        IF    ${level} > 0
            BREAK
        END
    END
    RETURN    ${elapsed}

Sample Count With Polling
    [Arguments]    ${source}    ${frequency}    ${fcs}    ${inte}
    Start Indexed Conversions    ${source}    ${fcs}    ${inte}
    FOR    ${i}    IN RANGE    1000
        Run For    0.00000101
        Read ADC    ${ADC_CS}
    END
    Last Sample Should Match The Time    ${frequency}    0.00101

Sample Count Without Polling
    [Arguments]    ${source}    ${frequency}    ${fcs}    ${inte}
    Start Indexed Conversions    ${source}    ${fcs}    ${inte}
    Run For    0.00505
    Last Sample Should Match The Time    ${frequency}    0.00505

# START_MANY with DIV = 0, the value of every sample is its index
Start Indexed Conversions
    [Arguments]    ${source}    ${fcs}    ${inte}
    Execute Command    Clear
    Prepare ADC
    Set Adc Clock Frequency    48
    Write Register    ${CLOCKS_BASE}    ${ADC_CTRL}    ${source}
    Set Quantum    0.00000101
    Feed Samples    0    0    0.000805860805860806    4095
    Write ADC    ${ADC_FCS}    ${fcs}
    Write ADC    ${ADC_INTE}    ${inte}
    Write ADC    ${ADC_CS}    0x9

Last Sample Should Match The Time
    [Arguments]    ${frequency}    ${seconds}
    ${result}=    Read ADC    ${ADC_RESULT}
    ${index}=    Evaluate    int("${result}", 0)
    ${expected}=    Evaluate    int((${frequency} * ${seconds} - 97) / 96)
    Log    last sample index=${index}, expected=${expected}
    Should Be True    abs(${index} - ${expected}) <= 1    last sample ${index}, expected ${expected}

Divider Rate Case
    [Arguments]    ${megahertz}    ${quantum}    ${div}    ${firstEnd}    ${period}
    # Fed samples survive ADC Reset by design, so use a fresh machine for each case.
    Execute Command    Clear
    Prepare ADC
    Set Adc Clock Frequency    ${megahertz}
    Set Quantum    ${quantum}
    ${target}=    Evaluate    ${firstEnd} + 1000 * ${period}
    ${quantumCycles}=    Evaluate    ${megahertz} * 1000000 * ${quantum}
    ${cycles}=    Evaluate    (int(${target} / ${quantumCycles}) + 1) * ${quantumCycles}
    ${seconds}=    Evaluate    ${cycles} / (${megahertz} * 1000000)
    Divider Sample Count For Period    ${div}    ${seconds}    ${cycles}    ${firstEnd}    ${period}

# The divider ticks every 1 + INT + FRAC/256 cycles from the write to DIV, the first conversion waits for the first
# tick. A tick is lost when the previous conversion started less than 97 cycles before. RESULT is the index of the last
# sample, counted from 0: 1908, 1904 and 1880 for the three dividers, +-1 for the end of the quantum.
Divider Sample Count
    [Arguments]    ${div}    ${seconds}    ${minimum}    ${maximum}
    Execute Command    sysbus.adc Reset
    Feed Samples    0    0    0.000805860805860806    20000
    Write ADC    ${ADC_FCS}    ${FCS_EN}
    Write ADC    ${ADC_DIV}    ${div}
    Write ADC    ${ADC_CS}    0x9
    Run For    ${seconds}
    ${result}=    Read ADC    ${ADC_RESULT}
    ${index}=    Evaluate    int("${result}", 0)
    Log    last sample index=${index}, DIV=${div}
    Should Be True    ${minimum} <= ${index} <= ${maximum}

Divider Sample Count For Period
    [Arguments]    ${div}    ${seconds}    ${cycles}    ${firstEnd}    ${period}
    ${expected}=    Evaluate    int((${cycles} - ${firstEnd}) / ${period})
    ${minimum}=    Evaluate    max(0, ${expected} - 1)
    ${maximum}=    Evaluate    ${expected} + 1
    Divider Sample Count    ${div}    ${seconds}    ${minimum}    ${maximum}
