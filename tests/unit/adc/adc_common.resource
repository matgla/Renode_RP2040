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

# Channel 0, 32-bit words, no address increment, chained to itself.
Start Adc Dma
    [Arguments]    ${count}
    ${source}=    Evaluate    hex(int("${ADC_BASE}", 0) + int("${ADC_FIFO}", 0))
    ${ctrl}=    Evaluate    1 | 2 << 2 | ${DMA_DREQ} << ${DMA_TREQ_SHIFT}
    Write Register    ${DMA_BASE}    0x00    ${source}
    Write Register    ${DMA_BASE}    0x04    0x20020000
    Write Register    ${DMA_BASE}    0x08    ${count}
    Write Register    ${DMA_BASE}    0x0c    ${ctrl}

Dma Count
    ${count}=    Read Register    ${DMA_BASE}    0x08
    RETURN    ${count}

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
