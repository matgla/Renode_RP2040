*** Variables ***

# Registers, offsets are the same on both chips
${SSPCR0}       0x00
${SSPCR1}       0x04
${SSPDR}        0x08
${SSPSR}        0x0C
${SSPCPSR}      0x10
${SSPIMSC}      0x14
${SSPRIS}       0x18
${SSPMIS}       0x1C
${SSPICR}       0x20
${SSPDMACR}     0x24

# GPIO0 RX, GPIO1 CSn, GPIO2 SCK, GPIO3 TX, all with FUNCSEL 1
${RX_PIN}       0
${CS_PIN}       1
${SCK_PIN}     2
${TX_PIN}      3

*** Keywords ***

# Shared helpers and test bodies for the SPI suites. The chip-specific .robot file
# defines ${SETUP}, ${SPI_BASE}, ${SPI1_BASE}, ${CLOCKS_BASE}, ${GPIO_BASE},
# ${SIO_OE_SET}, ${CHIP_SELECT_REPL}, ${SPI_IRQ}, ${DREQ_TX} and ${DREQ_RX}.

Prepare SPI
    Execute Command    include @${CURDIR}/${SETUP}
    # clk_peri from clk_sys, ENABLE
    Write    ${CLOCKS_BASE}    0x48    0x800

Write
    [Arguments]    ${base}    ${offset}    ${value}
    ${address}=    Evaluate    hex(int("${base}", 0) + int("${offset}", 0))
    Execute Command    sysbus WriteDoubleWord ${address} ${value}

Read
    [Arguments]    ${base}    ${offset}
    ${address}=    Evaluate    hex(int("${base}", 0) + int("${offset}", 0))
    ${value}=    Execute Command    sysbus ReadDoubleWord ${address}
    RETURN    ${value.strip()}

Write SPI
    [Arguments]    ${offset}    ${value}
    Write    ${SPI_BASE}    ${offset}    ${value}

Read SPI
    [Arguments]    ${offset}
    ${value}=    Read    ${SPI_BASE}    ${offset}
    RETURN    ${value}

SPI Should Be
    [Arguments]    ${offset}    ${expected}
    ${value}=    Read SPI    ${offset}
    Should Be Equal As Integers    ${value}    ${expected}

Write SPI Byte
    [Arguments]    ${offset}    ${value}
    ${address}=    Evaluate    hex(int("${SPI_BASE}", 0) + int("${offset}", 0))
    Execute Command    sysbus WriteByte ${address} ${value}

Read SPI Byte
    [Arguments]    ${offset}
    ${address}=    Evaluate    hex(int("${SPI_BASE}", 0) + int("${offset}", 0))
    ${value}=    Execute Command    sysbus ReadByte ${address}
    RETURN    ${value.strip()}

SPI Byte Should Be
    [Arguments]    ${offset}    ${expected}
    ${value}=    Read SPI Byte    ${offset}
    Should Be Equal As Integers    ${value}    ${expected}

Run For
    [Arguments]    ${seconds}
    Execute Command    emulation RunFor "${seconds}"

Set Quantum
    [Arguments]    ${seconds}
    Execute Command    emulation SetGlobalQuantum "${seconds}"

Select Pin Function
    [Arguments]    ${pin}    ${funcsel}
    # Like gpio_set_function: IE = 1, ISO = 0, keeping the pulls, before the function
    ${pad_address}=    Evaluate    hex(int("${PADS_BASE}", 0) + 4 + 4 * ${pin})
    ${pad_value}=    Execute Command    sysbus ReadDoubleWord ${pad_address}
    ${pad_value}=    Set Variable    ${pad_value.strip()}
    ${pad_value}=    Evaluate    hex((int("${pad_value}", 0) | 0x40) & ~0x100)
    Execute Command    sysbus WriteDoubleWord ${pad_address} ${pad_value}
    ${address}=    Evaluate    hex(int("${GPIO_BASE}", 0) + 4 + 8 * ${pin})
    Execute Command    sysbus WriteDoubleWord ${address} ${funcsel}

Select SPI Pins
    Select Pin Function    ${RX_PIN}    1
    Select Pin Function    ${CS_PIN}    1
    Select Pin Function    ${SCK_PIN}    1
    Select Pin Function    ${TX_PIN}    1

Pin Should Be
    [Arguments]    ${pin}    ${expected}
    ${state}=    Execute Command    sysbus.gpio GetGpioState ${pin}
    Should Be Equal    ${state.strip()}    ${expected}    pin ${pin}

Drive Gpio
    [Arguments]    ${pin}    ${value}
    Execute Command    sysbus.gpio OnGPIO ${pin} ${value}

Bsy Bit
    ${sr}=    Read SPI    ${SSPSR}
    ${busy}=    Evaluate    (int("${sr}", 0) >> 4) & 1
    RETURN    ${busy}

SPI Should Be Idle
    ${busy}=    Bsy Bit
    Should Be Equal As Integers    ${busy}    0

Configure Loopback
    [Arguments]    ${cpsr}=0x2    ${cr0}=0x7    ${cr1}=0x3
    Write SPI    ${SSPCPSR}    ${cpsr}
    Write SPI    ${SSPCR0}    ${cr0}
    Write SPI    ${SSPCR1}    ${cr1}

Write Frames
    [Arguments]    @{values}
    FOR    ${value}    IN    @{values}
        Write SPI    ${SSPDR}    ${value}
    END

Should Receive
    [Arguments]    ${expected}
    ${value}=    Read SPI    ${SSPDR}
    Should Be Equal As Integers    ${value}    ${expected}

Count Pin Changes
    [Arguments]    ${pin}    ${name}
    Execute Command    python "levels_${name} = []; monitor.Machine['sysbus.gpio'].GetGpio(${pin}).AddStateChangedHook(lambda state: levels_${name}.append(state))"

Pin Change Count Is
    [Arguments]    ${name}    ${expected}
    ${count}=    Execute Command    python "print(len(levels_${name}))"
    Should Be Equal As Integers    ${count.strip()}    ${expected}    ${name}

Nvic Pending Bit Should Be
    [Arguments]    ${core}    ${irq}    ${expected}
    ${address}=    Evaluate    hex(0xe000e200 + 4 * (int(${irq}) // 32))
    ${value}=    Execute Command    sysbus ReadDoubleWord ${address} sysbus.cpu${core}
    ${bit}=    Evaluate    (int("${value.strip()}", 0) >> (int(${irq}) % 32)) & 1
    Should Be Equal As Integers    ${bit}    ${expected}    IRQ ${irq} on core ${core}

# --- Test bodies ---

Reset Values Should Hold
    # CR0 0, CR1 0, SR 3 (TFE | TNF), CPSR 0, IMSC 0, RIS 8 (TXRIS), DMACR 0
    SPI Should Be    ${SSPCR0}    0
    SPI Should Be    ${SSPCR1}    0
    SPI Should Be    ${SSPSR}    0x3
    SPI Should Be    ${SSPCPSR}    0
    SPI Should Be    ${SSPIMSC}    0
    SPI Should Be    ${SSPRIS}    0x8
    SPI Should Be    ${SSPDMACR}    0
    # spi1, by address
    ${cr0}=    Read    ${SPI1_BASE}    ${SSPCR0}
    Should Be Equal As Integers    ${cr0}    0
    ${sr}=    Read    ${SPI1_BASE}    ${SSPSR}
    Should Be Equal As Integers    ${sr}    0x3

Cpsr Reads Even And Zero Divides By 256
    Write SPI    ${SSPCPSR}    0x3
    SPI Should Be    ${SSPCPSR}    0x2
    Write SPI    ${SSPCPSR}    0xff
    SPI Should Be    ${SSPCPSR}    0xfe
    # CPSR = 0: a frame still completes, at clk_peri / 256
    Write SPI    ${SSPCPSR}    0
    SPI Should Be    ${SSPCPSR}    0
    Write SPI    ${SSPCR0}    0x7
    Write SPI    ${SSPCR1}    0x3
    Write SPI    ${SSPDR}    0xa5
    Run For    0.001
    Should Receive    0xa5

Dmacr Is Stored
    Write SPI    ${SSPDMACR}    0x3
    SPI Should Be    ${SSPDMACR}    0x3
    Write SPI    ${SSPDMACR}    0x1
    SPI Should Be    ${SSPDMACR}    0x1
    Write SPI    ${SSPDMACR}    0x0
    SPI Should Be    ${SSPDMACR}    0x0

Narrow Writes Are Replicated
    # 16-bit frames: a byte write is replicated, one word is written
    ${high}=    Evaluate    ${SSPDR} + 1
    Configure Loopback    0x2    0xf    0x3
    Write SPI Byte    ${SSPDR}    0xa5
    Run For    0.001
    SPI Byte Should Be    ${high}    0xa5
    Write SPI Byte    ${high}    0x3c
    Run For    0.001
    SPI Byte Should Be    ${SSPDR}    0x3c
    # 8-bit frames: a byte write sends the byte itself
    Configure Loopback    0x2    0x7    0x3
    Write SPI Byte    ${SSPDR}    0xa5
    Run For    0.001
    SPI Byte Should Be    ${SSPDR}    0xa5

Bits Above Dss Are Dropped
    Configure Loopback    0x2    0x7    0x3
    Write SPI    ${SSPDR}    0xff3c
    Run For    0.001
    Should Receive    0x3c
    Configure Loopback    0x2    0x3    0x3
    Write SPI    ${SSPDR}    0xab
    Run For    0.001
    Should Receive    0xb
    Configure Loopback    0x2    0xf    0x3
    Write SPI    ${SSPDR}    0x1234
    Run For    0.001
    Should Receive    0x1234

Frame Sizes Loop Back
    FOR    ${dss}    ${value}    IN    0x3    0x5    0x7    0x9    0xf    0x1f
        Configure Loopback    0x2    ${dss}    0x3
        Write SPI    ${SSPDR}    ${value}
        Run For    0.001
        Should Receive    ${value}
    END

Sse Gates Frames And Bsy Follows The Fifo
    Configure Loopback    0x2    0x7    0x1
    Write SPI    ${SSPDR}    0xa5
    Run For    0.001
    # BSY = 1 with SSE = 0 and data in the TX FIFO, nothing received
    ${busy}=    Bsy Bit
    Should Be Equal As Integers    ${busy}    1
    ${sr}=    Read SPI    ${SSPSR}
    ${rne}=    Evaluate    (${sr} >> 2) & 1
    Should Be Equal As Integers    ${rne}    0
    Write SPI    ${SSPCR1}    0x3
    Run For    0.001
    Should Receive    0xa5

Sse Cleared In A Frame Drops It
    # Slow clock, so the frame is still running when SSE is cleared
    Configure Loopback    0xfa    0x307    0x3
    Write SPI    ${SSPDR}    0xa5
    Write SPI    ${SSPDR}    0x3c
    Run For    0.0002
    Write SPI    ${SSPCR1}    0x1
    Run For    0.002
    ${sr}=    Read SPI    ${SSPSR}
    ${rne}=    Evaluate    (${sr} >> 2) & 1
    Should Be Equal As Integers    ${rne}    0
    Write SPI    ${SSPCR1}    0x3
    Run For    0.002
    Should Receive    0x3c

Idle Levels Follow Spo And Cs Stays High
    Select SPI Pins
    Write SPI    ${SSPCR0}    0x47
    Write SPI    ${SSPCR1}    0x2
    Run For    0.001
    Pin Should Be    ${SCK_PIN}    True
    Pin Should Be    ${CS_PIN}    True
    Pin Should Be    ${TX_PIN}    False
    Write SPI    ${SSPCR1}    0x0
    Run For    0.001
    Pin Should Be    ${SCK_PIN}    True
    Pin Should Be    ${CS_PIN}    True
    Write SPI    ${SSPCR0}    0x7
    Run For    0.001
    Pin Should Be    ${SCK_PIN}    False
    Pin Should Be    ${CS_PIN}    True

Waveform Of Mode
    [Arguments]    ${cr0}    ${frames}    ${sck}    ${cs}    ${tx}    ${idle}    ${tag}
    Execute Command    sysbus.spi0 Reset
    Select SPI Pins
    Write SPI    ${SSPCPSR}    0x2
    Write SPI    ${SSPCR0}    ${cr0}
    Write SPI    ${SSPCR1}    0x2
    Count Pin Changes    ${SCK_PIN}    sck${tag}
    Count Pin Changes    ${CS_PIN}    cs${tag}
    Count Pin Changes    ${TX_PIN}    tx${tag}
    FOR    ${i}    IN RANGE    ${frames}
        Write SPI    ${SSPDR}    0xff
    END
    Run For    0.001
    Pin Change Count Is    sck${tag}    ${sck}
    Pin Change Count Is    cs${tag}    ${cs}
    Pin Change Count Is    tx${tag}    ${tx}
    Pin Should Be    ${SCK_PIN}    ${idle}
    Pin Should Be    ${CS_PIN}    True
    Pin Should Be    ${TX_PIN}    False

Waveform Should Match The Mode
    # One frame of 0xff: SCK edges, CSn edges, TX edges
    Waveform Of Mode    0x7    1    16    2    2    False    0
    Waveform Of Mode    0x87    1    16    2    2    False    1
    Waveform Of Mode    0x47    1    16    2    2    True    2
    Waveform Of Mode    0xc7    1    16    2    2    True    3
    # Back to back: SPH = 0 pulses CSn high between frames, SPH = 1 keeps it low
    Waveform Of Mode    0x7    2    32    4    4    False    4
    Waveform Of Mode    0x87    2    32    2    2    False    5

Format Waveform
    [Arguments]    ${cr0}    ${sck}    ${cs}    ${idle_sck}    ${idle_cs}    ${idle_tx}=False
    Execute Command    sysbus.spi0 Reset
    Select SPI Pins
    Write SPI    ${SSPCPSR}    0x2
    Write SPI    ${SSPCR0}    ${cr0}
    Write SPI    ${SSPCR1}    0x2
    Count Pin Changes    ${SCK_PIN}    format_sck${cr0}
    Count Pin Changes    ${CS_PIN}    format_cs${cr0}
    Write SPI    ${SSPDR}    0xa5
    Run For    0.001
    Pin Change Count Is    format_sck${cr0}    ${sck}
    Pin Change Count Is    format_cs${cr0}    ${cs}
    Pin Should Be    ${SCK_PIN}    ${idle_sck}
    Pin Should Be    ${CS_PIN}    ${idle_cs}
    Pin Should Be    ${TX_PIN}    ${idle_tx}

Ti Frame Waveform
    # The FSS/SCK pulse precedes 8 data bits; SPO and SPH do not change TI.
    # After the frame TX is released on RP2350, its level stays at the last bit
    Format Waveform    0x17    18    2    False    False    ${TI_IDLE_TX}
    Format Waveform    0xd7    18    2    False    False    ${TI_IDLE_TX}

Microwire Frame Waveform
    # 8 control bits, one wait clock and 8 data bits.
    Format Waveform    0x27    34    2    False    True
    Format Waveform    0xe7    34    2    False    True

Idle Sck Should Ignore Spo Outside Motorola
    # Measured with SPO = 1: SCK is low between TI and Microwire frames
    Select SPI Pins
    Write SPI    ${SSPCR0}    0x57
    Pin Should Be    ${SCK_PIN}    False
    Write SPI    ${SSPCR0}    0x47
    Pin Should Be    ${SCK_PIN}    True
    Write SPI    ${SSPCR0}    0x67
    Pin Should Be    ${SCK_PIN}    False
    # FRF = 3 works as Motorola
    Write SPI    ${SSPCR0}    0x77
    Pin Should Be    ${SCK_PIN}    True

Record Edges
    # Times of the edges in python: sck[level] and tx. Once for a machine, hooks can not be removed
    Execute Command    python "sck = {True: [], False: []}; tx = []; now = lambda: monitor.Machine.ElapsedVirtualTime.TimeElapsed.TotalMicroseconds"
    Execute Command    python "monitor.Machine['sysbus.gpio'].GetGpio(${SCK_PIN}).AddStateChangedHook(lambda state: sck[bool(state)].append(now()))"
    Execute Command    python "monitor.Machine['sysbus.gpio'].GetGpio(${TX_PIN}).AddStateChangedHook(lambda state: tx.append(now()))"

Tx Should Change Only With Sck
    # A half period is about 600 us, every change of TX has to be at an edge of SCK to ${level}
    [Arguments]    ${cr0}    ${level}    ${changes}    @{words}
    Execute Command    sysbus.spi0 Reset
    Set Quantum    0.000001
    Write SPI    ${SSPCPSR}    254
    Write SPI    ${SSPCR0}    ${{ hex(0x3100 | ${cr0}) }}
    Select SPI Pins
    FOR    ${word}    IN    @{words}
        Write SPI    ${SSPDR}    ${word}
    END
    Execute Command    python "tx[:] = []; sck[True][:] = []; sck[False][:] = []"
    Write SPI    ${SSPCR1}    0x2
    Run For    0.1
    ${count}=    Execute Command    python "print(len(tx))"
    Should Be Equal As Integers    ${count.strip()}    ${changes}
    ${far}=    Execute Command    python "print(len([t for t in tx if min(abs(t - e) for e in sck[${level}]) > 50]))"
    Should Be Equal As Integers    ${far.strip()}    0    changes of TX away from SCK ${level}

Ti Should Keep The Last Bit
    # The receiver samples the last bit on the falling edge, TX keeps it for another half period
    Record Edges
    Tx Should Change Only With Sck    0x17    True    2    0x01    0x00
    Tx Should Change Only With Sck    0x17    True    6    0x81    0x02

Microwire Should Change Tx On Falling Edges
    Record Edges
    Tx Should Change Only With Sck    0x27    False    8    0x0a    0x05    0x00

Tx Output Should Be Enabled
    [Arguments]    ${expected}
    ${status}=    Read    ${GPIO_BASE}    ${{ hex(8 * ${TX_PIN}) }}
    # OETOPAD
    Should Be Equal As Integers    ${{ (int($status, 0) >> 13) & 1 }}    ${expected}

Microwire Should Release Tx After The Control Packet
    # Measured: TX is released with the rising edge of the wait clock, 9 periods after CSn
    Set Quantum    0.000001
    Write SPI    ${SSPCPSR}    254
    Write SPI    ${SSPCR0}    0x3127
    Select SPI Pins
    Record Edges
    Write SPI    ${SSPDR}    0xa5
    Write SPI    ${SSPCR1}    0x2
    Wait For Sck Edges    False    8
    Tx Output Should Be Enabled    1
    Wait For Sck Edges    True    9
    Tx Output Should Be Enabled    0

Wait For Sck Edges
    [Arguments]    ${level}    ${count}
    FOR    ${i}    IN RANGE    400
        ${seen}=    Execute Command    python "print(len(sck[${level}]))"
        IF    ${seen.strip()} >= ${count}    RETURN
        Run For    0.0001
    END
    Fail    SCK did not change

Ti Slave Last Bit
    # TX of the slave at the last rising edge, after the falling one and, with a second frame,
    # at its first rising edge. Its FSS pulse is high during the last bit
    [Arguments]    ${first}    ${second}    ${expected}    ${fss_first}
    Execute Command    sysbus.spi0 Reset
    Write SPI    ${SSPCR0}    0x17
    Write SPI    ${SSPCR1}    0x6
    Select SPI Pins
    Drive Gpio    ${SCK_PIN}    False
    Drive Gpio    ${CS_PIN}    False
    Write SPI    ${SSPDR}    ${first}
    Write SPI    ${SSPDR}    ${second}
    Drive Gpio    ${CS_PIN}    True
    Drive Gpio    ${SCK_PIN}    True
    Drive Gpio    ${SCK_PIN}    False
    Drive Gpio    ${CS_PIN}    False
    FOR    ${i}    IN RANGE    7
        Drive Gpio    ${SCK_PIN}    True
        Drive Gpio    ${SCK_PIN}    False
    END
    FOR    ${pin}    IN    @{{ [$CS_PIN, $SCK_PIN] if $fss_first else [$SCK_PIN, $CS_PIN] }}
        Drive Gpio    ${pin}    True
    END
    ${last}=    Pin Level    ${TX_PIN}
    Drive Gpio    ${SCK_PIN}    False
    ${held}=    Pin Level    ${TX_PIN}
    Drive Gpio    ${CS_PIN}    False
    Drive Gpio    ${SCK_PIN}    True
    ${next}=    Pin Level    ${TX_PIN}
    Should Be Equal    ${last}${held}${next}    ${expected}

Ti Slave Should Keep The Last Bit
    # ti_slave_back10 and ti_slave_back01 of spi_questions
    # FSS and SCK of the chip change together, a model gets one of them first
    FOR    ${fss_first}    IN    ${True}    ${False}
        Ti Slave Last Bit    0x01    0x00    110    ${fss_first}
        Ti Slave Last Bit    0x00    0x80    001    ${fss_first}
    END

Reserved Frame Format
    # FRF = 3 is undefined; the documented default is Motorola with a warning.
    Configure Loopback    0x2    0x37    0x3
    Write Frames    0xa5
    Run For    0.001
    Should Receive    0xa5
    SPI Should Be    ${SSPCR0}    0x37

Timing Of Eight Frames
    [Arguments]    ${cr0}    ${min}    ${max}    ${pins}
    Set Quantum    0.000001
    IF    ${pins} == 1
        Select SPI Pins
    END
    Write SPI    ${SSPCPSR}    0xfa
    Write SPI    ${SSPCR0}    ${cr0}
    Write SPI    ${SSPCR1}    0x1
    FOR    ${i}    IN RANGE    8
        Write SPI    ${SSPDR}    ${i}
    END
    Write SPI    ${SSPCR1}    0x3
    ${elapsed}=    Set Variable    0.0
    FOR    ${i}    IN RANGE    40
        Run For    0.0001
        ${elapsed}=    Evaluate    ${elapsed} + 0.0001
        ${busy}=    Bsy Bit
        IF    ${busy} == 0
            BREAK
        END
    END
    Should Be True    ${min} <= ${elapsed} <= ${max}    elapsed ${elapsed}, expected ${min}..${max}

Timing Should Not Depend On Pins Or Phase
    # CPSR 250, SCR 0: SPH = 0 takes 75.5 periods, SPH = 1 takes 65 periods
    # for 8 frames of 8 bits. The chip-specific files define the ranges, from
    # their clk_peri (6274715 Hz on RP2040, 11 MHz on RP2350)
    Timing Of Eight Frames    0x7    ${SPH0_MIN}    ${SPH0_MAX}    1
    Execute Command    sysbus.spi0 Reset
    Timing Of Eight Frames    0x7    ${SPH0_MIN}    ${SPH0_MAX}    0
    Execute Command    sysbus.spi0 Reset
    Timing Of Eight Frames    0x87    ${SPH1_MIN}    ${SPH1_MAX}    1
    Execute Command    sysbus.spi0 Reset
    Timing Of Eight Frames    0x87    ${SPH1_MIN}    ${SPH1_MAX}    0

Clk Peri Change Mid Transfer
    # 8 frames of 8 bits, SPH = 1, CPSR 250: 65 periods. Changing clk_peri
    # after 0.5 ms changes only the following half periods, so the total is
    # neither the unchanged time nor the changed rate for the whole transfer.
    # The chip-specific files define the change and the ranges.
    IF    ${PERI_CHANGE_ENABLE_XOSC}
        Write    ${XOSC_BASE}    0x00    0xfabaa0
    END
    Set Quantum    0.000001
    Write SPI    ${SSPCPSR}    0xfa
    Write SPI    ${SSPCR0}    0x87
    Write SPI    ${SSPCR1}    0x1
    FOR    ${i}    IN RANGE    8
        Write SPI    ${SSPDR}    ${i}
    END
    Write SPI    ${SSPCR1}    0x3
    Run For    0.0005
    Write    ${CLOCKS_BASE}    ${PERI_CHANGE_OFFSET}    ${PERI_CHANGE_VALUE}
    ${elapsed}=    Set Variable    0.0005
    FOR    ${i}    IN RANGE    60
        Run For    0.0001
        ${elapsed}=    Evaluate    ${elapsed} + 0.0001
        ${busy}=    Bsy Bit
        IF    ${busy} == 0
            BREAK
        END
    END
    Write    ${CLOCKS_BASE}    ${PERI_CHANGE_OFFSET}    ${PERI_RESTORE_VALUE}
    Should Be True    ${PERI_CHANGE_MIN} <= ${elapsed} <= ${PERI_CHANGE_MAX}    elapsed ${elapsed}, expected ${PERI_CHANGE_MIN}..${PERI_CHANGE_MAX}
    FOR    ${i}    IN RANGE    8
        Should Receive    ${i}
    END

Rtris Comes 32 Periods After Bsy
    Configure Loopback    0x2    0x7    0x3
    Write Frames    0xa    0x5
    Run For    0.000001
    ${ris}=    Read SPI    ${SSPRIS}
    ${rtris}=    Evaluate    (${ris} >> 1) & 1
    Should Be Equal As Integers    ${rtris}    0
    Run For    0.00002
    ${ris}=    Read SPI    ${SSPRIS}
    ${rtris}=    Evaluate    (${ris} >> 1) & 1
    Should Be Equal As Integers    ${rtris}    1
    # A read that leaves a word does not clear it or restart the count
    Should Receive    0xa
    ${ris}=    Read SPI    ${SSPRIS}
    ${rtris}=    Evaluate    (${ris} >> 1) & 1
    Should Be Equal As Integers    ${rtris}    1
    # ICR clears it, it comes again after 32 periods
    Write SPI    ${SSPICR}    0x2
    ${ris}=    Read SPI    ${SSPRIS}
    ${rtris}=    Evaluate    (${ris} >> 1) & 1
    Should Be Equal As Integers    ${rtris}    0
    Run For    0.00002
    ${ris}=    Read SPI    ${SSPRIS}
    ${rtris}=    Evaluate    (${ris} >> 1) & 1
    Should Be Equal As Integers    ${rtris}    1
    # The read that empties the FIFO clears it
    Should Receive    0x5
    ${ris}=    Read SPI    ${SSPRIS}
    ${rtris}=    Evaluate    (${ris} >> 1) & 1
    Should Be Equal As Integers    ${rtris}    0

Icr Aliases Clear Only Through Set And Xor
    Configure Loopback    0x2    0x7    0x3
    Write Frames    0x1    0x2    0x3    0x4    0x5    0x6    0x7    0x8
    Run For    0.001
    Write Frames    0x9    0xa
    Run For    0.001
    SPI Should Be    ${SSPRIS}    0xf
    # CLEAR alias of ICR does nothing
    ${clear_alias}=    Evaluate    ${SSPICR} + 0x3000
    Write SPI    ${clear_alias}    0x1
    SPI Should Be    ${SSPRIS}    0xf
    # SET alias clears RORRIS
    ${set_alias}=    Evaluate    ${SSPICR} + 0x2000
    Write SPI    ${set_alias}    0x1
    SPI Should Be    ${SSPRIS}    0xe
    Write Frames    0xb
    Run For    0.001
    SPI Should Be    ${SSPRIS}    0xf
    ${xor_alias}=    Evaluate    ${SSPICR} + 0x1000
    Write SPI    ${xor_alias}    0x1
    SPI Should Be    ${SSPRIS}    0xe

Dr Alias Takes A Word From The Rx Fifo
    Configure Loopback    0x2    0x7    0x3
    Write Frames    0x11    0x22
    Run For    0.001
    Write SPI    ${SSPCR1}    0x1
    # SET alias of DR reads one word from RX and writes it back to TX
    ${set_alias}=    Evaluate    ${SSPDR} + 0x2000
    Write SPI    ${set_alias}    0x0
    Should Receive    0x22
    Should Receive    0x0

Interrupt Reaches Both Cores
    Write SPI    ${SSPIMSC}    0x8
    Nvic Pending Bit Should Be    0    ${SPI_IRQ}    1
    Nvic Pending Bit Should Be    1    ${SPI_IRQ}    1

No Frame While Clk Peri Is Off
    Write    ${CLOCKS_BASE}    0x48    0x0
    Configure Loopback    0x2    0x7    0x3
    Write SPI    ${SSPDR}    0xa5
    # The old model sent frames at 1 Hz
    Run For    20
    Rx Fifo Should Be Empty
    Write    ${CLOCKS_BASE}    0x48    0x800
    Run For    0.001
    Should Receive    0xa5

Pin Moved Away Is Not Driven
    Select SPI Pins
    Configure Loopback    0x2    0x7    0x3
    Write SPI    ${SSPDR}    0xa5
    Run For    0.001
    Should Receive    0xa5
    # GPIO2 from SCK to SIO (FUNCSEL 5), which drives it low
    ${pin_mask}=    Evaluate    1 << ${SCK_PIN}
    Execute Command    sysbus WriteDoubleWord ${SIO_OE_SET} ${pin_mask}
    Select Pin Function    ${SCK_PIN}    5
    Count Pin Changes    ${SCK_PIN}    moved
    Write SPI    ${SSPDR}    0x3c
    Run For    0.001
    Pin Change Count Is    moved    0
    Should Receive    0x3c

Dreq Follows Dmacr And Sse
    Write SPI    ${SSPDMACR}    0x3
    Write SPI    ${SSPCR0}    0x7
    Write SPI    ${SSPCR1}    0x1
    ${tx_level}=    Execute Command    sysbus.spi0 GetRequestLevel 0
    Should Be Equal As Integers    ${tx_level.strip()}    0
    Write SPI    ${SSPCR1}    0x3
    Write SPI    ${SSPDR}    0xa5
    Run For    0.001
    ${tx_level}=    Execute Command    sysbus.spi0 GetRequestLevel 0
    ${tx_value}=    Evaluate    int("${tx_level.strip()}", 0)
    Should Be True    ${tx_value} > 0
    ${rx_level}=    Execute Command    sysbus.spi0 GetRequestLevel 1
    Should Be Equal As Integers    ${rx_level.strip()}    1
    Write SPI    ${SSPDMACR}    0x0
    ${rx_level}=    Execute Command    sysbus.spi0 GetRequestLevel 1
    Should Be Equal As Integers    ${rx_level.strip()}    0

Reset In The Middle Of A Frame
    Configure Loopback    0xfa    0x307    0x3
    Write SPI    ${SSPDR}    0xa5
    Run For    0.0002
    Execute Command    sysbus.spi0 Reset
    Configure Loopback    0x2    0x7    0x3
    Write SPI    ${SSPDR}    0x3c
    Run For    0.001
    Should Receive    0x3c

Pin Level
    [Arguments]    ${pin}
    ${state}=    Execute Command    sysbus.gpio GetGpioState ${pin}
    ${level}=    Evaluate    int($state.strip() == "True")
    RETURN    ${level}

Select Slave
    [Arguments]    ${selected}
    ${level}=    Evaluate    not ${selected}
    Drive Gpio    ${CS_PIN}    ${level}

Prepare Slave
    [Arguments]    ${cr0}
    ${spo}=    Evaluate    bool(${cr0} & 0x40)
    Write SPI    ${SSPCR0}    ${cr0}
    Write SPI    ${SSPCR1}    0x6
    Select SPI Pins
    Drive Gpio    ${SCK_PIN}    ${spo}
    Select Slave    ${False}

Exchange Bits With Slave
    # The test is the master. It samples TX just before the edge that captures RX
    [Arguments]    ${cr0}    ${value}    ${bits}=8
    ${idle}=    Evaluate    bool(${cr0} & 0x40)
    ${phase}=    Evaluate    bool(${cr0} & 0x80)
    ${active}=    Evaluate    not ${idle}
    ${sent}=    Set Variable    ${0}
    FOR    ${i}    IN RANGE    ${bits}
        ${bit}=    Evaluate    bool((${value} >> (7 - ${i})) & 1)
        IF    ${phase}
            Drive Gpio    ${SCK_PIN}    ${active}
        END
        Drive Gpio    ${RX_PIN}    ${bit}
        ${tx}=    Pin Level    ${TX_PIN}
        ${sent}=    Evaluate    ${sent} << 1 | ${tx}
        IF    ${phase}
            Drive Gpio    ${SCK_PIN}    ${idle}
        ELSE
            Drive Gpio    ${SCK_PIN}    ${active}
            Drive Gpio    ${SCK_PIN}    ${idle}
        END
    END
    RETURN    ${sent}

Slave Should Send
    [Arguments]    ${cr0}    ${received}    ${sent}
    ${value}=    Exchange Bits With Slave    ${cr0}    ${received}
    Should Be Equal As Integers    ${value}    ${sent}

Rx Fifo Should Be Empty
    ${sr}=    Read SPI    ${SSPSR}
    ${rne}=    Evaluate    ${sr} & 4
    Should Be Equal As Integers    ${rne}    0

Slave Exchanges Frames In All Modes
    FOR    ${cr0}    IN    0x7    0x87    0x47    0xc7
        Execute Command    sysbus.spi0 Reset
        Prepare Slave    ${cr0}
        Write Frames    0x96    0x69
        Select Slave    ${True}
        Slave Should Send    ${cr0}    0xa5    0x96
        Select Slave    ${False}
        Select Slave    ${True}
        Slave Should Send    ${cr0}    0x3c    0x69
        Select Slave    ${False}
        Should Receive    0xa5
        Should Receive    0x3c
        Rx Fifo Should Be Empty
    END

Slave With Sph 1 Sends All Frames While Selected
    Prepare Slave    0x87
    Write Frames    0x96    0x69
    Select Slave    ${True}
    Slave Should Send    0x87    0xa5    0x96
    Slave Should Send    0x87    0x3c    0x69
    # The TX FIFO is empty
    Slave Should Send    0x87    0x55    0x00
    Should Receive    0xa5
    Should Receive    0x3c
    Should Receive    0x55

Slave With Sph 0 Sends One Frame While Selected
    Prepare Slave    0x7
    Write Frames    0x96    0x69
    Select Slave    ${True}
    Slave Should Send    0x7    0xa5    0x96
    Slave Should Send    0x7    0x3c    0x00
    Should Receive    0xa5
    Rx Fifo Should Be Empty

Slave Drops A Frame When Cs Goes High
    Prepare Slave    0x87
    Select Slave    ${True}
    Exchange Bits With Slave    0x87    0xf0    4
    Select Slave    ${False}
    Rx Fifo Should Be Empty
    Select Slave    ${True}
    Slave Should Send    0x87    0xa5    0x00
    Should Receive    0xa5

Slave Takes A Word When It Is Selected
    # Measured on RP2350: the word leaves the FIFO without a clock and is lost when CSn goes high
    FOR    ${cr0}    IN    0x7    0x87
        Prepare Slave    ${cr0}
        Write Frames    0x96    0x69    0    0    0    0    0    0
        ${sr}=    Read SPI    ${SSPSR}
        Should Be Equal As Integers    ${sr}    0x10
        Select Slave    ${True}
        ${sr}=    Read SPI    ${SSPSR}
        Should Be Equal As Integers    ${sr}    0x12
        Select Slave    ${False}
        Select Slave    ${True}
        Slave Should Send    ${cr0}    0xa5    0x69
        Select Slave    ${False}
        Execute Command    sysbus.spi0 Reset
    END

Slave Sends A Word Written After It Is Selected
    Prepare Slave    0x7
    Select Slave    ${True}
    Write SPI    ${SSPDR}    0x96
    Slave Should Send    0x7    0xa5    0x96

Slave Raises The Interrupt Without A Register Access
    # RXIM. The 4th word makes the FIFO half full
    Prepare Slave    0x87
    Write SPI    ${SSPIMSC}    0x4
    Select Slave    ${True}
    FOR    ${i}    IN RANGE    3
        Exchange Bits With Slave    0x87    0x11
    END
    Nvic Pending Bit Should Be    0    ${SPI_IRQ}    0
    Exchange Bits With Slave    0x87    0x11
    Nvic Pending Bit Should Be    0    ${SPI_IRQ}    1

Connect Controllers
    # Master CSn, SCK, TX to the slave and TX of the slave back
    Execute Command    python "g = monitor.Machine['sysbus.gpio']; [g.GetGpio(a).Connect(g, b) for a, b in ((1, 9), (2, 10), (3, 8), (11, 0))]"

Two Controllers In One Machine
    # spi0 is the master, spi1 on GPIO8-11 the slave
    [Arguments]    ${cr0}
    ${dr}=    Evaluate    int("${SSPDR}", 0)
    Execute Command    machine Reset
    Execute Command    sysbus.resets ReleaseAll
    Write    ${CLOCKS_BASE}    0x48    0x800
    Write    ${SPI1_BASE}    ${SSPCR0}    ${cr0}
    Write    ${SPI1_BASE}    ${SSPCR1}    0x6
    FOR    ${pin}    IN    8    9    10    11
        Select Pin Function    ${pin}    1
    END
    Configure Loopback    0x2    ${cr0}    0x0
    Select SPI Pins
    FOR    ${value}    IN    0x96    0x69    0x81
        Write    ${SPI1_BASE}    ${SSPDR}    ${value}
    END
    Write Frames    0xa5    0x3c    0x7e
    Write SPI    ${SSPCR1}    0x2
    Run For    0.001
    FOR    ${sent}    ${answer}    IN    0xa5    0x96    0x3c    0x69    0x7e    0x81
        Should Receive    ${answer}
        ${value}=    Read    ${SPI1_BASE}    ${SSPDR}
        Should Be Equal As Integers    ${value}    ${sent}    slave, CR0 ${cr0}
    END

Master And Slave Exchange Frames In All Modes
    Connect Controllers
    FOR    ${cr0}    IN    0x7    0x87    0x47    0xc7
        Two Controllers In One Machine    ${cr0}
    END

Slave Output Enable
    # A pull-up shows whether TX is driven. ${released} is the level of a pin that the chip does not drive
    [Arguments]    ${released}
    Execute Command    sysbus.gpio SetPullDown ${TX_PIN} false
    Execute Command    sysbus.gpio SetPullUp ${TX_PIN} true
    Prepare Slave    0x7
    Select Slave    ${True}
    Pin Should Be    ${TX_PIN}    False
    Select Slave    ${False}
    Pin Should Be    ${TX_PIN}    ${released}
    # SOD
    Write SPI    ${SSPCR1}    0xe
    Select Slave    ${True}
    Pin Should Be    ${TX_PIN}    ${released}

Master Output Enable
    [Arguments]    ${released}
    Execute Command    sysbus.gpio SetPullDown ${TX_PIN} false
    Execute Command    sysbus.gpio SetPullUp ${TX_PIN} true
    Select SPI Pins
    Set Quantum    0.000001
    Configure Loopback    0xfa    0x7    0x3
    Pin Should Be    ${TX_PIN}    ${released}
    Write SPI    ${SSPDR}    0x00
    Run For    0.0001
    Pin Should Be    ${TX_PIN}    False
    Run For    0.001
    Pin Should Be    ${TX_PIN}    ${released}

# --- FIFOs and interrupts ---

Status Register Follows The Fifos
    Configure Loopback
    SPI Should Be    ${SSPSR}    0x3
    Write Frames    0x11
    Run For    0.001
    SPI Should Be    ${SSPSR}    0x7
    Should Receive    0x11
    SPI Should Be    ${SSPSR}    0x3
    # Reading an empty RX FIFO returns 0 and leaves the status unchanged
    Should Receive    0x0
    SPI Should Be    ${SSPSR}    0x3
    Write Frames    0x1    0x2    0x3    0x4    0x5    0x6    0x7    0x8
    Run For    0.001
    SPI Should Be    ${SSPSR}    0xf

Full Tx Fifo Ignores Writes
    Configure Loopback    0x2    0x7    0x1
    Write Frames    0x1    0x2    0x3    0x4    0x5    0x6    0x7    0x8
    # BSY, TX FIFO full
    SPI Should Be    ${SSPSR}    0x10
    Write Frames    0x9
    Write SPI    ${SSPCR1}    0x3
    Run For    0.001
    FOR    ${expected}    IN    0x1    0x2    0x3    0x4    0x5    0x6    0x7    0x8
        Should Receive    ${expected}
    END
    SPI Should Be    ${SSPSR}    0x3

Overrun Keeps The Fifo
    Configure Loopback
    Write Frames    0x1    0x2    0x3    0x4    0x5    0x6    0x7    0x8
    Run For    0.001
    Write Frames    0x9    0xa
    Run For    0.001
    # RORRIS | RTRIS | RXRIS | TXRIS
    SPI Should Be    ${SSPRIS}    0xf
    Write SPI    ${SSPICR}    0x1
    SPI Should Be    ${SSPRIS}    0xe
    FOR    ${expected}    IN    0x1    0x2    0x3    0x4    0x5    0x6    0x7    0x8
        Should Receive    ${expected}
    END
    SPI Should Be    ${SSPSR}    0x3

Mis Shows Only Enabled Interrupts
    Configure Loopback
    SPI Should Be    ${SSPRIS}    0x8
    SPI Should Be    ${SSPMIS}    0x0
    Write SPI    ${SSPIMSC}    0x2
    Write Frames    0x42
    Run For    0.001
    SPI Should Be    ${SSPRIS}    0xa
    SPI Should Be    ${SSPMIS}    0x2
    Nvic Pending Bit Should Be    0    ${SPI_IRQ}    1
    Write SPI    ${SSPICR}    0x2
    SPI Should Be    ${SSPMIS}    0x0

Frame After The Fifo Ran Dry
    Configure Loopback
    FOR    ${value}    IN    0xa5    0x3c
        Write Frames    ${value}
        Run For    0.001
        SPI Should Be Idle
    END
    Should Receive    0xa5
    Should Receive    0x3c
    SPI Should Be    ${SSPSR}    0x3

Exchange With Device
    [Arguments]    @{values}
    Write Frames    @{values}
    Run For    0.001
    @{received}=    Create List
    FOR    ${value}    IN    @{values}
        ${word}=    Read SPI    ${SSPDR}
        ${word}=    Evaluate    int("${word}", 0)
        Append To List    ${received}    ${word}
    END
    RETURN    ${received}

Read Flash Id
    # GPIO17 low, driven by SIO
    Execute Command    sysbus WriteDoubleWord 0xd0000010 0
    ${id}=    Exchange With Device    0x9f    0    0
    Execute Command    sysbus WriteDoubleWord 0xd0000010 0x20000
    RETURN    ${id}

Set Chip Select
    # GPIO17, driven by SIO
    [Arguments]    ${high}
    Execute Command    sysbus WriteDoubleWord 0xd0000010 ${{hex(${high} << 17)}}

Prepare Chip Select
    # The controller watches GPIO17
    Execute Command    Clear
    Execute Command    $platform_file=@${CURDIR}/${CHIP_SELECT_REPL}
    Prepare SPI
    Set Chip Select    1
    Execute Command    sysbus WriteDoubleWord ${SIO_OE_SET} 0x20000
    Select Pin Function    17    5

Connect Flash
    Execute Command    machine LoadPlatformDescriptionFromString "flash_memory: Memory.MappedMemory @ sysbus 0x30000000 { size: 0x100000 }"
    Execute Command    machine LoadPlatformDescriptionFromString "flash_device: SPI.W25QXX @ spi0 { underlyingMemory: flash_memory }"

Recorded Should Be
    [Arguments]    ${device}    ${expected}
    ${events}=    Execute Command    ${device} Events
    Should Be Equal    ${events.strip()}    ${expected}

Sixteen Bit Device Frames
    Prepare Chip Select
    Connect Flash
    Configure Loopback    0x2    0xf    0x2
    # The device gets the high byte first: 0x9f asks for the ID, its first byte
    # comes in the low byte of the same frame
    Set Chip Select    0
    Write Frames    0x9f00    0x0000
    Run For    0.001
    Set Chip Select    1
    Should Receive    0x00ef
    Should Receive    0x4014

Nine Bit Device Frames
    Prepare Chip Select
    Execute Command    include @${CURDIR}/spi_recorder.cs
    Execute Command    machine LoadPlatformDescriptionFromString "recorder: SPI.SpiRecorder @ spi0"
    Execute Command    sysbus.spi0.recorder Reset
    Configure Loopback    0x2    0x8    0x2
    Set Chip Select    0
    Write Frames    0x1a5
    Run For    0.001
    Set Chip Select    1
    # A 9-bit frame is two bytes, high first and aligned to the right
    Recorded Should Be    sysbus.spi0.recorder    01 a5 |

Ti Device Frame
    Prepare Chip Select
    Execute Command    include @${CURDIR}/spi_recorder.cs
    Execute Command    machine LoadPlatformDescriptionFromString "recorder: SPI.SpiRecorder @ spi0"
    Execute Command    sysbus.spi0.recorder Reset
    Configure Loopback    0x2    0x17    0x2
    Set Chip Select    0
    Write Frames    0xa5
    Run For    0.001
    Set Chip Select    1
    Recorded Should Be    sysbus.spi0.recorder    a5 |
    Should Receive    0x5a

Microwire Device Frame
    Prepare Chip Select
    Execute Command    include @${CURDIR}/spi_recorder.cs
    Execute Command    machine LoadPlatformDescriptionFromString "recorder: SPI.SpiRecorder @ spi0"
    Execute Command    sysbus.spi0.recorder Reset
    Configure Loopback    0x2    0x27    0x2
    Set Chip Select    0
    Write Frames    0xa5
    Run For    0.001
    Set Chip Select    1
    Recorded Should Be    sysbus.spi0.recorder    a5 00 |
    Should Receive    0xff

Chip Select Pin Ends The Transmission
    Prepare Chip Select
    Connect Flash
    Configure Loopback    0x2    0x7    0x2
    ${first}=    Read Flash Id
    Should Be Equal As Integers    ${first}[1]    0xef
    # Not selected: the device gets nothing, the RX pin is low
    ${none}=    Exchange With Device    0x9f    0    0
    Should Be Equal As Integers    ${none}[1]    0
    # Without the end of the first transmission the command would not be recognised
    ${second}=    Read Flash Id
    Should Be Equal    ${second}    ${first}

Finish Transmission Comes Once Per Selection
    Execute Command    include @${CURDIR}/spi_recorder.cs
    # GPIO17 is driven by SIO: SPH = 0 and 1, with gaps between the frames
    Prepare Chip Select
    Execute Command    machine LoadPlatformDescriptionFromString "recorder: SPI.SpiRecorder @ spi0"
    Execute Command    sysbus.spi0.recorder Reset
    FOR    ${cr0}    IN    0x7    0x87
        Configure Loopback    0x2    ${cr0}    0x2
        Set Chip Select    0
        Exchange With Device    0x9f    0x01
        ${received}=    Exchange With Device    0x02
        Should Be Equal As Integers    ${received}[0]    0xfd
        Set Chip Select    1
        Exchange With Device    0x55
    END
    Recorded Should Be    sysbus.spi0.recorder    9f 01 02 | 9f 01 02 |

    # CSn is driven by the controller: high after every frame with SPH = 0, after the last one with SPH = 1
    Execute Command    Clear
    Prepare SPI
    Execute Command    machine LoadPlatformDescriptionFromString "recorder: SPI.SpiRecorder @ spi0"
    Select SPI Pins
    Configure Loopback    0x2    0x7    0x0
    Write Frames    0x11    0x22
    Write SPI    ${SSPCR1}    0x2
    Run For    0.001
    Recorded Should Be    sysbus.spi0.recorder    11 | 22 |
    Execute Command    sysbus.spi0.recorder Reset
    Configure Loopback    0x2    0x87    0x0
    Write Frames    0x11    0x22
    Write SPI    ${SSPCR1}    0x2
    Run For    0.001
    Recorded Should Be    sysbus.spi0.recorder    11 22 |

Multiplexer Connects Two Devices
    # Chip selects on GPIO17 and GPIO20, driven by SIO
    Execute Command    include @${CURDIR}/spi_recorder.cs
    Execute Command    sysbus WriteDoubleWord 0xd0000010 0x120000
    Execute Command    sysbus WriteDoubleWord ${SIO_OE_SET} 0x120000
    Execute Command    machine LoadPlatformDescriptionFromString "mux: SPI.SPIMultiplexer @ spi0 { init: { SetActiveLow 0; SetActiveLow 1 } }"
    Execute Command    machine LoadPlatformDescriptionFromString "first: SPI.SpiRecorder @ mux 0"
    Execute Command    machine LoadPlatformDescriptionFromString "second: SPI.SpiRecorder @ mux 1"
    Execute Command    machine LoadPlatformDescriptionFromString "gpio: { 17 -> mux@0; 20 -> mux@1 }"
    Select Pin Function    17    5
    Select Pin Function    20    5
    Execute Command    sysbus.spi0.mux.first Reset
    Execute Command    sysbus.spi0.mux.second Reset
    Configure Loopback    0x2    0x7    0x2
    FOR    ${selected}    ${value}    IN    0x100000    0x11    0x20000    0x22    0x100000    0x33
        Execute Command    sysbus WriteDoubleWord 0xd0000010 ${selected}
        ${received}=    Exchange With Device    ${value}    0x0f
        Should Be Equal As Integers    ${received}[0]    ${{0xff ^ ${value}}}
        Should Be Equal As Integers    ${received}[1]    0xf0
        Execute Command    sysbus WriteDoubleWord 0xd0000010 0x120000
    END
    # SPIMultiplexer sends more than one FinishTransmission, also to the device that is not selected
    FOR    ${device}    ${expected}    IN    first    11 0f | 33 0f |    second    22 0f |
        ${events}=    Execute Command    sysbus.spi0.mux.${device} Events
        ${events}=    Evaluate    re.sub(r"^(\\| ?)+|(\\| )(?=\\|)", "", $events.strip())    modules=re
        Should Be Equal    ${events}    ${expected}
    END

Start Dma Channel
    [Arguments]    ${channel}    ${read}    ${write}    ${count}    ${size}    ${increment}    ${dreq}
    ${ctrl}=    Evaluate    1 | ${size} << 2 | 1 << ${increment} | ${channel} << ${DMA_CHAIN_TO} | ${dreq} << ${DMA_TREQ}
    FOR    ${register}    ${value}    IN    0    ${read}    4    ${write}    8    ${count}    12    ${ctrl}
        Write    0x50000000    ${{hex(${channel} * 0x40 + ${register})}}    ${{hex(int(str($value), 0))}}
    END

Dma Transfer
    # RX and TX of one controller at once, in loopback. size: 0 bytes, 1 half words
    [Arguments]    ${id}    ${size}
    ${base}=    Set Variable If    ${id} == 0    ${SPI_BASE}    ${SPI1_BASE}
    ${dr}=    Evaluate    hex(int("${base}", 0) + 8)
    ${source}=    Evaluate    hex(0x20010000 + ${id} * 0x1000)
    ${target}=    Evaluate    hex(0x20020000 + ${id} * 0x1000)
    Write    ${base}    ${SSPCPSR}    0x2
    Write    ${base}    ${SSPCR0}    ${{"0xf" if ${size} else "0x7"}}
    Write    ${base}    ${SSPDMACR}    0x3
    Write    ${base}    ${SSPCR1}    0x3
    Start Dma Channel    ${{2 * ${id}}}    ${dr}    ${target}    100    ${size}    ${DMA_INCR_WRITE}    ${{${DREQ_RX} + 2 * ${id}}}
    Start Dma Channel    ${{2 * ${id} + 1}}    ${source}    ${dr}    100    ${size}    4    ${{${DREQ_TX} + 2 * ${id}}}

Dma Transfer Should Be Right
    [Arguments]    ${id}    ${size}
    ${base}=    Set Variable If    ${id} == 0    ${SPI_BASE}    ${SPI1_BASE}
    ${length}=    Evaluate    100 << ${size}
    ${sent}=    Execute Command    sysbus ReadBytes ${{hex(0x20010000 + ${id} * 0x1000)}} ${length}
    # The bytes after the target are not written
    ${received}=    Execute Command    sysbus ReadBytes ${{hex(0x20020000 + ${id} * 0x1000)}} ${length}
    Should Be Equal    ${received}    ${sent}    spi${id}, size ${size}
    ${after}=    Execute Command    sysbus ReadByte ${{hex(0x20020000 + ${id} * 0x1000 + ${length})}}
    Should Be Equal As Integers    ${after}    0
    # RORRIS
    ${ris}=    Read    ${base}    ${SSPRIS}
    Should Be Equal As Integers    ${{int($ris, 0) & 1}}    0    overrun of spi${id}

Long Format Exchange
    [Arguments]    ${cr0}
    Execute Command    Clear
    Prepare SPI
    Set Quantum    0.0000001
    Connect Controllers
    Write    ${CLOCKS_BASE}    0x48    0x800
    Write    ${SPI1_BASE}    ${SSPCPSR}    0x2
    Write    ${SPI1_BASE}    ${SSPCR0}    ${cr0}
    Write    ${SPI1_BASE}    ${SSPCR1}    0x6
    FOR    ${pin}    IN    8    9    10    11
        Select Pin Function    ${pin}    1
    END
    Write    ${SPI_BASE}    ${SSPCPSR}    0x2
    Write    ${SPI_BASE}    ${SSPCR0}    ${cr0}
    Write    ${SPI_BASE}    ${SSPCR1}    0x0
    Select SPI Pins
    # Master control/data source and slave data/control source
    Execute Command    python "[monitor.Machine['sysbus'].WriteByte(0x20010000 + i, (i * 37 + 1) & 0xff) for i in range(256)]"
    Execute Command    python "[monitor.Machine['sysbus'].WriteByte(0x20012000 + i, (i * 53 + 7) & 0xff) for i in range(256)]"
    Write    ${SPI_BASE}    ${SSPDMACR}    0x3
    Write    ${SPI1_BASE}    ${SSPDMACR}    0x3
    ${dr0}=    Evaluate    hex(int("${SPI_BASE}", 0) + 8)
    ${dr1}=    Evaluate    hex(int("${SPI1_BASE}", 0) + 8)
    Start Dma Channel    0    ${dr0}    0x20011000    256    0    ${DMA_INCR_WRITE}    ${DREQ_RX}
    Start Dma Channel    1    0x20010000    ${dr0}    256    0    4    ${DREQ_TX}
    Start Dma Channel    2    ${dr1}    0x20013000    256    0    ${DMA_INCR_WRITE}    ${{${DREQ_RX} + 2}}
    Start Dma Channel    3    0x20012000    ${dr1}    256    0    4    ${{${DREQ_TX} + 2}}
    Write    ${SPI_BASE}    ${SSPCR1}    0x2
    Run For    0.1
    ${master_sent}=    Execute Command    sysbus ReadBytes 0x20010000 256
    ${slave_sent}=    Execute Command    sysbus ReadBytes 0x20012000 256
    ${master_received}=    Execute Command    sysbus ReadBytes 0x20011000 256
    ${slave_received}=    Execute Command    sysbus ReadBytes 0x20013000 256
    Should Be Equal    ${master_received}    ${slave_sent}    master RX, CR0 ${cr0}
    Should Be Equal    ${slave_received}    ${master_sent}    slave RX, CR0 ${cr0}

Dma Transfers On Both Controllers
    FOR    ${quantum}    IN    0.00001    0.001
        FOR    ${size}    IN    0    1
            Execute Command    Clear
            Prepare SPI
            Set Quantum    ${quantum}
            Execute Command    python "[monitor.Machine['sysbus'].WriteByte(0x20010000 + i, (i * 37 + (i >> 8) + 1) & 0xff) for i in range(0x1100)]"
            Dma Transfer    0    ${size}
            Dma Transfer    1    ${size}
            Run For    0.01
            Dma Transfer Should Be Right    0    ${size}
            Dma Transfer Should Be Right    1    ${size}
        END
    END
