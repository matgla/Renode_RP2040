*** Variables ***

# Registers of RESETS, the offsets are the same on both chips
${RESET}            0x0
${WDSEL}            0x4
${DONE}             0x8

${XOR}              0x1000
${SET}              0x2000
${CLEAR}            0x3000

${TRIGGER}          0x80000000
${ENABLE}           0x40000000

*** Keywords ***

# Shared helpers and test bodies. A suite defines ${SETUP}, ${RESETS_BASE}, ${ALL_BITS}, ${ALWAYS_DONE}, the bases of the
# blocks, the numbers of their bits, and @{BLOCKS}: bit, address, value to write, value after a reset.
# Expected values come from tests/hardware/resets_questions (Q1-Q11, RP2350), RP2040 is assumed to be the same.

Prepare Resets
    Execute Command    include @${CURDIR}/${SETUP}
    Start Clocks

Prepare Released
    Prepare Resets
    Execute Command    sysbus.resets ReleaseAll

Start Clocks
    # clk_ref from the crystal, clk_peri from clk_sys, clk_adc from the crystal
    Write    ${XOSC_BASE}    0x00    0xfabaa0
    Write    ${CLOCKS_BASE}    ${REF_CTRL}    2
    Write    ${CLOCKS_BASE}    0x48    0x800
    Write    ${CLOCKS_BASE}    ${ADC_CTRL}    0x860
    Start Ticks

Write
    [Arguments]    ${base}    ${offset}    ${value}
    ${address}=    Evaluate    hex(int("${base}", 0) + int("${offset}", 0))
    Execute Command    sysbus WriteDoubleWord ${address} ${value}

Read
    [Arguments]    ${base}    ${offset}
    ${address}=    Evaluate    hex(int("${base}", 0) + int("${offset}", 0))
    ${value}=    Execute Command    sysbus ReadDoubleWord ${address}
    RETURN    ${value.strip()}

Should Read
    [Arguments]    ${base}    ${offset}    ${expected}    ${message}=${EMPTY}
    ${value}=    Read    ${base}    ${offset}
    Should Be Equal As Integers    ${value}    ${expected}    ${message} ${base} + ${offset}

Resets Should Be
    [Arguments]    ${offset}    ${expected}
    Should Read    ${RESETS_BASE}    ${offset}    ${expected}

Write Alias
    [Arguments]    ${alias}    ${offset}    ${value}
    ${address}=    Evaluate    int("${alias}", 0) + int("${offset}", 0)
    Write    ${RESETS_BASE}    ${address}    ${value}

Hold
    [Arguments]    ${bit}
    ${mask}=    Evaluate    hex(1 << ${bit})
    Write Alias    ${SET}    ${RESET}    ${mask}

Release
    [Arguments]    ${bit}
    ${mask}=    Evaluate    hex(1 << ${bit})
    Write Alias    ${CLEAR}    ${RESET}    ${mask}

Pulse
    [Arguments]    ${bit}
    Hold    ${bit}
    Release    ${bit}

Run For
    [Arguments]    ${seconds}
    Execute Command    emulation RunFor "${seconds}"

Line Should Be
    [Arguments]    ${line}    ${expected}
    ${state}=    Execute Command    sysbus.${line} IsSet
    Should Be Equal As Strings    ${state.strip()}    ${expected}    ${line}

Dma Line Should Be
    [Arguments]    ${expected}
    ${state}=    Execute Command    python "print(monitor.Machine['sysbus.dma'].Connections[0].IsSet)"
    Should Be Equal As Strings    ${state.strip()}    ${expected}    interrupt 0 of the DMA

Pin Should Be
    [Arguments]    ${pin}    ${expected}
    ${state}=    Execute Command    sysbus.gpio GetGpioState ${pin}
    Should Be Equal As Strings    ${state.strip()}    ${expected}    pin ${pin}

# --- Registers ---

All Blocks Are In Reset After Loading
    Resets Should Be    ${RESET}    ${ALL_BITS}
    Resets Should Be    ${WDSEL}    0
    Resets Should Be    ${DONE}    ${ALWAYS_DONE}

Registers Keep What Was Written
    Write    ${RESETS_BASE}    ${RESET}    0
    Resets Should Be    ${RESET}    0
    Resets Should Be    ${DONE}    ${ALL_BITS}
    Write    ${RESETS_BASE}    ${RESET}    0xffffffff
    Resets Should Be    ${RESET}    ${ALL_BITS}
    Write    ${RESETS_BASE}    ${DONE}    0
    Resets Should Be    ${DONE}    ${ALWAYS_DONE}
    Write    ${RESETS_BASE}    ${RESET}    0
    Write    ${RESETS_BASE}    ${DONE}    0
    Resets Should Be    ${DONE}    ${ALL_BITS}

Aliases And Narrow Writes
    # Q7, the values of the measurement
    Write    ${RESETS_BASE}    ${WDSEL}    0xffffffff
    Resets Should Be    ${WDSEL}    ${ALL_BITS}
    Write    ${RESETS_BASE}    ${WDSEL}    0x10001
    Write Alias    ${SET}    ${WDSEL}    0x30
    Resets Should Be    ${WDSEL}    0x10031
    Write Alias    ${XOR}    ${WDSEL}    0x11
    Resets Should Be    ${WDSEL}    0x10020
    Write Alias    ${CLEAR}    ${WDSEL}    0x10000
    Resets Should Be    ${WDSEL}    0x20
    ${byte}=    Evaluate    hex(int("${RESETS_BASE}", 0) + 5)
    Execute Command    sysbus WriteByte ${byte} 0x15
    ${expected}=    Evaluate    0x15151515 & ${ALL_BITS}
    Resets Should Be    ${WDSEL}    ${expected}
    ${word}=    Evaluate    hex(int("${RESETS_BASE}", 0) + 6)
    Execute Command    sysbus WriteWord ${word} 0x0a5a
    ${expected}=    Evaluate    0x0a5a0a5a & ${ALL_BITS}
    Resets Should Be    ${WDSEL}    ${expected}

Every Bit Of Reset Has Its Own Done
    Execute Command    sysbus.resets ReleaseAll
    ${bits}=    Evaluate    bin(${ALL_BITS}).count("1")
    FOR    ${bit}    IN RANGE    ${bits}
        Hold    ${bit}
        ${held}=    Evaluate    1 << ${bit}
        Resets Should Be    ${RESET}    ${held}
        ${expected}=    Evaluate    ${ALL_BITS} & ~(1 << ${bit}) | ${ALWAYS_DONE}
        Resets Should Be    ${DONE}    ${expected}
        Release    ${bit}
        Resets Should Be    ${DONE}    ${ALL_BITS}
    END

# --- Reset of a block ---

Write Markers
    FOR    ${bit}    ${address}    ${value}    ${clean}    IN    @{BLOCKS}
        Write    ${address}    0    ${value}
        Should Read    ${address}    0    ${value}    bit ${bit}, written
    END

Only The Selected Block Is Reset
    FOR    ${bit}    ${_}    ${_}    ${_}    IN    @{BLOCKS}
        Write Markers
        Pulse    ${bit}
        FOR    ${other}    ${address}    ${value}    ${clean}    IN    @{BLOCKS}
            ${expected}=    Set Variable If    ${other} == ${bit}    ${clean}    ${value}
            Should Read    ${address}    0    ${expected}    pulse of bit ${bit}, register of bit ${other}
        END
    END

Blocks In Reset Can Not Be Reached
    # Q3: the registers of PWM and of the pins can be read on hardware, the model gives 0. An access to the DMA stops the chip
    FOR    ${bit}    ${address}    ${value}    ${clean}    IN    @{BLOCKS}
        Hold    ${bit}
        Write    ${address}    0    ${value}
        Write    ${address}    0x2000    ${value}
        Should Read    ${address}    0    0    bit ${bit} in reset
        Release    ${bit}
        Should Read    ${address}    0    ${clean}    bit ${bit} after release
    END

A Second Write Of The Same Bit Does Not Matter
    Hold    ${PWM_BIT}
    Hold    ${PWM_BIT}
    Release    ${PWM_BIT}
    Write    ${PWM_BASE}    0x10    0x1234
    Release    ${PWM_BIT}
    Should Read    ${PWM_BASE}    0x10    0x1234

Machine Reset Puts All Blocks In Reset
    Write    ${RESETS_BASE}    ${WDSEL}    1
    Execute Command    machine Reset
    All Blocks Are In Reset After Loading
    Write    ${PWM_BASE}    0x10    0x1234
    Should Read    ${PWM_BASE}    0x10    0
    Execute Command    sysbus.resets ReleaseAll
    Should Read    ${PWM_BASE}    0x10    0xffff

Snapshot Keeps A Block In Reset
    Hold    ${PWM_BIT}
    Write    ${UART0_BASE}    0x24    67
    ${path}=    Evaluate    tempfile.mkdtemp() + "/resets.save"    modules=tempfile
    Execute Command    Save @${path}
    Execute Command    Clear
    Execute Command    Load @${path}
    Execute Command    mach set 0
    Evaluate    shutil.rmtree(os.path.dirname($path))    modules=shutil,os
    Should Read    ${UART0_BASE}    0x24    67
    Should Read    ${PWM_BASE}    0x10    0
    Release    ${PWM_BIT}
    Should Read    ${PWM_BASE}    0x10    0xffff

# --- DONE and the clocks (Q4) ---

Done Waits For The Clock
    [Arguments]    ${bit}    ${control}
    Write    ${CLOCKS_BASE}    ${control}    0
    Pulse    ${bit}
    ${expected}=    Evaluate    ${ALL_BITS} & ~(1 << ${bit})
    Resets Should Be    ${DONE}    ${expected}
    Write    ${CLOCKS_BASE}    ${control}    0x860
    Resets Should Be    ${DONE}    ${ALL_BITS}
    # It does not go back when the clock stops
    Write    ${CLOCKS_BASE}    ${control}    0
    Resets Should Be    ${DONE}    ${ALL_BITS}

# --- Reset in the middle of work (Q5, Q6) ---

Uart Is Reset While It Sends
    Write    ${UART0_BASE}    0x24    67
    Write    ${UART0_BASE}    0x2c    0x70
    Write    ${UART0_BASE}    0x48    3
    Write    ${UART0_BASE}    0x30    0x301
    Write    ${UART0_BASE}    0x38    0x70
    # RXRIS from 4 characters on
    Write    ${UART0_BASE}    0x34    0
    FOR    ${_}    IN RANGE    8
        Execute Command    sysbus.uart0 WriteChar 0x55
        Write    ${UART0_BASE}    0x0    0x55
    END
    # A half of the characters, each takes 0.9 ms
    Run For    0.004
    Line Should Be    uart0 IRQ    True
    Pulse    ${UART0_BIT}
    Line Should Be    uart0 IRQ    False
    Line Should Be    uart0 DMATransmitRequest    False
    Line Should Be    uart0 DMAReceiveRequest    False
    Run For    0.01
    Line Should Be    uart0 IRQ    False
    # RXFE, nothing is left in the FIFO
    ${flags}=    Read    ${UART0_BASE}    0x18
    ${empty}=    Evaluate    int("${flags}", 0) >> 4 & 1
    Should Be Equal As Integers    ${empty}    1
    Should Read    ${UART0_BASE}    0x30    0x300

Spi Is Reset While It Sends
    Write    ${SPI0_BASE}    0x10    254
    Write    ${SPI0_BASE}    0x00    7
    Write    ${SPI0_BASE}    0x04    3
    Write    ${SPI0_BASE}    0x14    0xf
    FOR    ${_}    IN RANGE    8
        Write    ${SPI0_BASE}    0x8    0x5a
    END
    # More than three frames of 170 us, the FIFO is half empty
    Run For    0.0008
    Line Should Be    spi0 IRQ    True
    Pulse    ${SPI0_BIT}
    Line Should Be    spi0 IRQ    False
    Should Read    ${SPI0_BASE}    0x0c    3
    Should Read    ${SPI0_BASE}    0x14    0
    Should Read    ${SPI0_BASE}    0x18    8
    Run For    0.001
    Write    ${SPI0_BASE}    0x10    2
    Write    ${SPI0_BASE}    0x00    7
    Write    ${SPI0_BASE}    0x04    3
    Run For    0.001
    Should Read    ${SPI0_BASE}    0x0c    3
    # A new transfer works
    Write    ${SPI0_BASE}    0x8    0x5a
    Run For    0.001
    Should Read    ${SPI0_BASE}    0x8    0x5a

Pwm Is Reset While It Drives A Pin
    # Slice 0, channel A, on GPIO0: always high. IE = 1, ISO = 0: RP2350 isolates an untouched pad
    Write    ${PADS_BASE}    0x04    0x56
    Write    ${IO_BASE}    0x04    4
    Write    ${PWM_BASE}    0x0c    0xffff
    Write    ${PWM_BASE}    0x10    0xfff
    Write    ${PWM_BASE}    ${PWM_INTE}    1
    Write    ${PWM_BASE}    0x00    1
    Run For    0.001
    Pin Should Be    0    True
    Line Should Be    pwm ${PWM_IRQ}    True
    Pulse    ${PWM_BIT}
    Pin Should Be    0    False
    Line Should Be    pwm ${PWM_IRQ}    False
    Run For    0.001
    Should Read    ${PWM_BASE}    0x08    0
    Should Read    ${PWM_BASE}    ${PWM_INTR}    0
    Pin Should Be    0    False

Timer Is Reset While It Counts
    Run For    0.01
    Write    ${TIMER_BASE}    ${TIMER_INTE}    1
    ${now}=    Read    ${TIMER_BASE}    0x28
    Should Be True    int("${now}", 0) > 5000
    ${target}=    Evaluate    int("${now}", 0) + 1000
    Write    ${TIMER_BASE}    0x10    ${target}
    Pulse    ${TIMER_BIT}
    Should Read    ${TIMER_BASE}    0x20    0
    # It starts from 0, the tick is not reset
    Run For    0.02
    ${now}=    Read    ${TIMER_BASE}    0x28
    Should Be True    19000 < int("${now}", 0) < 21000
    Should Read    ${TIMER_BASE}    ${TIMER_INTR}    0
    Line Should Be    ${TIMER} IRQ0    False

Adc Is Reset While It Converts
    Write    ${ADC_BASE}    0x08    0x01000001
    Write    ${ADC_BASE}    0x18    1
    Write    ${ADC_BASE}    0x00    0x9
    Run For    0.0001
    Line Should Be    adc IRQ    True
    Pulse    0
    Line Should Be    adc IRQ    False
    Run For    0.001
    Line Should Be    adc IRQ    False
    Should Read    ${ADC_BASE}    0x08    0x100
    Should Read    ${ADC_BASE}    0x00    0

# Channel 0 of the DMA: words from 0x20010000 to 0x20020000 paced by DMA timer 0, a word in 1000 cycles of clk_sys
Start Paced Dma
    Execute Command    sysbus WriteDoubleWord 0x20010000 0x12345678
    Write    ${DMA_BASE}    ${DMA_TIMER0}    0x103e8
    Write    ${DMA_BASE}    0x00    0x20010000
    Write    ${DMA_BASE}    0x04    0x20020000
    Write    ${DMA_BASE}    0x08    1000
    Write    ${DMA_BASE}    0x0c    ${DMA_TIMER_CTRL}

Dma Words
    ${count}=    Execute Command    python "print(sum(1 for i in range(1000) if monitor.Machine['sysbus'].ReadDoubleWord(0x20020000 + 4 * i) != 0))"
    RETURN    ${count.strip()}

Dma Is Reset While A Channel Is Busy
    Write    ${DMA_BASE}    0x404    1
    Write    ${DMA_BASE}    0x408    1
    Start Paced Dma
    Run For    0.001
    Dma Line Should Be    True
    ${before}=    Dma Words
    Should Be True    0 < ${before} < 1000
    Pulse    ${DMA_BIT}
    Dma Line Should Be    False
    ${done}=    Dma Words
    Run For    0.001
    ${after}=    Dma Words
    Should Be Equal As Integers    ${done}    ${after}
    Should Read    ${DMA_BASE}    0x08    0
    Should Read    ${DMA_BASE}    0x0c    0
    # And it works again
    Start Paced Dma
    Run For    0.03
    ${all}=    Dma Words
    Should Be True    ${all} > ${after}

Dma Waits For A Block In Reset
    # Q6: the channel gets no requests and stays busy. It goes on when the UART is set up again
    Write    ${UART0_BASE}    0x24    67
    Write    ${UART0_BASE}    0x2c    0x70
    Write    ${UART0_BASE}    0x48    2
    Write    ${UART0_BASE}    0x30    0x301
    Write    ${DMA_BASE}    0x00    0x20010000
    Write    ${DMA_BASE}    0x04    ${UART0_BASE}
    Write    ${DMA_BASE}    0x08    1000
    Write    ${DMA_BASE}    0x0c    ${DMA_UART_CTRL}
    Run For    0.002
    Hold    ${UART0_BIT}
    ${count}=    Read    ${DMA_BASE}    0x08
    Should Be True    0 < int("${count}", 0) < 1000
    Run For    0.01
    Should Read    ${DMA_BASE}    0x08    ${count}
    Release    ${UART0_BIT}
    Run For    0.01
    Should Read    ${DMA_BASE}    0x08    ${count}
    ${control}=    Read    ${DMA_BASE}    0x10
    Should Be True    int("${control}", 0) & ${DMA_BUSY}
    Write    ${UART0_BASE}    0x24    67
    Write    ${UART0_BASE}    0x2c    0x70
    Write    ${UART0_BASE}    0x48    2
    Write    ${UART0_BASE}    0x30    0x301
    Run For    0.002
    ${later}=    Read    ${DMA_BASE}    0x08
    Should Be True    int("${later}", 0) < int("${count}", 0)

Dma Does Not Write To A Pio In Reset
    # Q12: 4 words fill the FIFO of a stopped state machine, 196 are left. The channel stays busy, also after the release and
    # when software uses the DMA for something else
    Write    ${PIO0_BASE}    0xc8    0x20000
    Write    ${DMA_BASE}    0x00    0x20010000
    Write    ${DMA_BASE}    0x04    ${PIO0_TXF0}
    Write    ${DMA_BASE}    0x08    200
    # EN, words, TREQ 0, fixed addresses
    Write    ${DMA_BASE}    0x0c    0x9
    Run For    0.00002
    Should Read    ${DMA_BASE}    0x08    196
    Hold    ${PIO0_BIT}
    Write    ${DMA_BASE}    0x40    0x20000000
    Run For    0.001
    Should Read    ${DMA_BASE}    0x08    196    in reset
    Release    ${PIO0_BIT}
    Write    ${DMA_BASE}    0x40    0x20000000
    Run For    0.001
    Should Read    ${DMA_BASE}    0x08    196    after the release
    ${control}=    Read    ${DMA_BASE}    0x10
    Should Be True    int("${control}", 0) & ${DMA_BUSY}

Dma Fills A Pio After Its Reset
    # A channel that did not wait for the PIO during the reset gets its requests, also before the PIO is set up
    Write    ${PIO0_BASE}    0xc8    0x20000
    Pulse    ${PIO0_BIT}
    Write    ${DMA_BASE}    0x00    0x20010000
    Write    ${DMA_BASE}    0x04    ${PIO0_TXF0}
    Write    ${DMA_BASE}    0x08    200
    Write    ${DMA_BASE}    0x0c    0x9
    Run For    0.00002
    Should Read    ${DMA_BASE}    0x08    196

Dma And Its Target Are Reset Together
    Write    ${DMA_BASE}    ${DMA_TIMER0}    0x10001
    Execute Command    sysbus WriteDoubleWord 0x20010000 0x1234
    Write    ${DMA_BASE}    0x00    0x20010000
    ${top}=    Evaluate    hex(int("${PWM_BASE}", 0) + 0x10)
    Write    ${DMA_BASE}    0x04    ${top}
    Write    ${DMA_BASE}    0x08    100000
    Write    ${DMA_BASE}    0x0c    ${DMA_FIXED_CTRL}
    Run For    0.0001
    Should Read    ${PWM_BASE}    0x10    0x1234
    ${mask}=    Evaluate    hex(1 << ${DMA_BIT} | 1 << ${PWM_BIT})
    Write Alias    ${SET}    ${RESET}    ${mask}
    Run For    0.0001
    Write Alias    ${CLEAR}    ${RESET}    ${mask}
    Run For    0.0001
    Should Read    ${PWM_BASE}    0x10    0xffff

# --- Pins (Q8, Q9) ---

Io Bank Is Reset Alone
    # SIO drives GPIO3 high, a device drives GPIO4 high, both with a changed pad. IE = 1 as in
    # tests/hardware/resets_questions, the interrupt level is 0 without it (Q2 of gpio_questions)
    Write    ${PADS_BASE}    0x10    0x78
    Write    ${PADS_BASE}    0x14    0x56
    Write    ${SIO_BASE}    ${SIO_OUT_SET}    8
    Write    ${SIO_BASE}    ${SIO_OE_SET}    8
    Write    ${IO_BASE}    0x1c    5
    Write    ${IO_BASE}    0x24    5
    Execute Command    sysbus.gpio OnGPIO 4 true
    # All interrupts of both pins
    Write    ${IO_BASE}    ${IO_INTE}    0xff000
    Line Should Be    gpio IRQ0    True
    ${pad}=    Read    ${PADS_BASE}    0x10
    Pulse    ${IO_BIT}
    Line Should Be    gpio IRQ0    False
    Should Read    ${IO_BASE}    0x1c    0x1f
    Should Read    ${IO_BASE}    ${IO_INTE}    0
    # No edges, both pins are high: GPIO3 by its pull-up, GPIO4 by the device
    ${raw}=    Read    ${IO_BASE}    ${IO_INTR}
    ${raw}=    Evaluate    int("${raw}", 0) >> 12 & 0xff
    Should Be Equal As Integers    ${raw}    0x22
    Should Read    ${PADS_BASE}    0x10    ${pad}
    Should Read    ${SIO_BASE}    ${SIO_OUT}    8
    Should Read    ${SIO_BASE}    ${SIO_OE}    8
    Write    ${PADS_BASE}    0x10    0x74
    Pin Should Be    3    False
    # SIO drives the pin again
    Write    ${IO_BASE}    0x1c    5
    Pin Should Be    3    True

Reset Of Io Bank Leaves No Interrupt
    # Q14: the reset changes the level of a pin with an enabled interrupt, nothing is pending in the NVIC after it
    [Arguments]    ${enable}
    Write    ${SIO_BASE}    ${SIO_OUT_SET}    8
    Write    ${SIO_BASE}    ${SIO_OE_SET}    8
    Write    ${IO_BASE}    0x1c    5
    # Pull-down, IE = 1
    Write    ${PADS_BASE}    0x10    0x74
    Write    ${IO_BASE}    ${IO_INTR}    0xf000
    Write    ${IO_BASE}    ${IO_INTE}    ${enable}
    Gpio Interrupt Should Be Pending    0    before
    Pulse    ${IO_BIT}
    Pin Should Be    3    False
    Gpio Interrupt Should Be Pending    0    after

Gpio Interrupt Should Be Pending
    [Arguments]    ${expected}    ${message}
    ${pending}=    Execute Command    sysbus ReadDoubleWord 0xe000e200 cpu0
    ${pending}=    Evaluate    int("${pending.strip()}", 0) >> ${IO_IRQ} & 1
    Should Be Equal As Integers    ${pending}    ${expected}    ${message}

Gpio Interrupt Is Seen By The Nvic
    # Checks the test above: the same edge made by SIO is pending
    Write    ${SIO_BASE}    ${SIO_OUT_SET}    8
    Write    ${SIO_BASE}    ${SIO_OE_SET}    8
    Write    ${IO_BASE}    0x1c    5
    Write    ${PADS_BASE}    0x10    0x74
    Write    ${IO_BASE}    ${IO_INTR}    0xf000
    Write    ${IO_BASE}    ${IO_INTE}    0x4000
    Write    ${SIO_BASE}    ${SIO_OE_CLR}    8
    Gpio Interrupt Should Be Pending    1    after the edge

Pads Are Reset Alone
    Write    ${IO_BASE}    0x1c    5
    Write    ${PADS_BASE}    0x10    0xb8
    Pin Should Be    3    True
    Pulse    ${PADS_BIT}
    Should Read    ${PADS_BASE}    0x10    ${PAD_RESET}
    Should Read    ${IO_BASE}    0x1c    5
    Pin Should Be    3    False

Pads In Reset Read Their Reset Values
    # ISO = 0 first: RESETS keeps ISO, and RP2350 isolates the pads after loading
    Write    ${PADS_BASE}    0x10    0x56
    Hold    ${PADS_BIT}
    Write    ${PADS_BASE}    0x10    0x38
    Should Read    ${PADS_BASE}    0x10    ${PAD_RESET}
    Release    ${PADS_BIT}
    Should Read    ${PADS_BASE}    0x10    ${PAD_RESET}
    Write    ${PADS_BASE}    0x10    0x38
    Should Read    ${PADS_BASE}    0x10    0x38

A Device Keeps Its Pin After The Output Is Released
    Write    ${PADS_BASE}    0x10    0x56
    Execute Command    sysbus.gpio OnGPIO 3 true
    Write    ${IO_BASE}    0x1c    5
    Write    ${SIO_BASE}    ${SIO_OE_SET}    8
    Pin Should Be    3    False
    Write    ${SIO_BASE}    ${SIO_OE_CLR}    8
    Pin Should Be    3    True

System Pll Is Reset While It Is Used
    Write    ${PLL_BASE}    0x08    125
    Write    ${PLL_BASE}    0x0c    0x62000
    Write    ${PLL_BASE}    0x04    0
    Write    ${CLOCKS_BASE}    0x3c    1
    Pulse    ${PLL_BIT}
    Should Read    ${PLL_BASE}    0x08    0
    ${frequency}=    Execute Command    sysbus.clocks SystemClockFrequency
    Should Be Equal As Integers    ${frequency.strip()}    0

# --- Watchdog (Q10) ---

Prepare Watchdog Case
    [Arguments]    ${selection}
    Write    ${PSM_BASE}    0x08    0
    Write    ${RESETS_BASE}    ${WDSEL}    ${selection}
    Write    ${PWM_BASE}    0x10    0x1234
    Write    ${UART0_BASE}    0x24    67
    Write    ${DMA_BASE}    0x00    0x20000000
    Write    ${WATCHDOG_BASE}    0x04    1000

Only Pwm Should Be Reset
    [Arguments]    ${reason}
    Should Read    ${PWM_BASE}    0x10    0xffff
    Should Read    ${UART0_BASE}    0x24    67
    Should Read    ${DMA_BASE}    0x00    0x20000000
    Should Read    ${WATCHDOG_BASE}    0x08    ${reason}
    Resets Should Be    ${RESET}    0
    Resets Should Be    ${DONE}    ${ALL_BITS}
    ${selection}=    Evaluate    1 << ${PWM_BIT}
    Resets Should Be    ${WDSEL}    ${selection}

Watchdog Trigger Resets The Selected Block
    ${selection}=    Evaluate    hex(1 << ${PWM_BIT})
    Prepare Watchdog Case    ${selection}
    Write    ${WATCHDOG_BASE}    0x00    ${TRIGGER}
    Only Pwm Should Be Reset    2

Watchdog Timeout Resets The Selected Block
    ${selection}=    Evaluate    hex(1 << ${PWM_BIT})
    Prepare Watchdog Case    ${selection}
    Write    ${WATCHDOG_BASE}    0x00    ${ENABLE}
    Run For    0.0001
    Should Read    ${PWM_BASE}    0x10    0x1234
    Run For    0.002
    Only Pwm Should Be Reset    1

Watchdog Resets Two Blocks
    ${selection}=    Evaluate    hex(1 << ${PWM_BIT} | 1 << ${DMA_BIT})
    Prepare Watchdog Case    ${selection}
    Write    ${WATCHDOG_BASE}    0x00    ${TRIGGER}
    Should Read    ${PWM_BASE}    0x10    0xffff
    Should Read    ${DMA_BASE}    0x00    0
    Should Read    ${UART0_BASE}    0x24    67

Watchdog Without Its Tick Keeps The Block In Reset
    ${selection}=    Evaluate    hex(1 << ${PWM_BIT})
    Prepare Watchdog Case    ${selection}
    Stop Ticks
    Write    ${WATCHDOG_BASE}    0x00    ${TRIGGER}
    ${expected}=    Evaluate    ${ALL_BITS} & ~(1 << ${PWM_BIT})
    Resets Should Be    ${RESET}    0
    Resets Should Be    ${DONE}    ${expected}
    Should Read    ${PWM_BASE}    0x10    0
    # A pulse of RESET does not help, only the tick
    Pulse    ${PWM_BIT}
    Resets Should Be    ${DONE}    ${expected}
    Start Ticks
    Resets Should Be    ${DONE}    ${ALL_BITS}
    Should Read    ${PWM_BASE}    0x10    0xffff

Watchdog Reboot Of The Machine Clears Wdsel
    Write    ${RESETS_BASE}    ${WDSEL}    1
    Write    ${PSM_BASE}    0x08    ${PSM_WDSEL_OF_SDK}
    Write    ${WATCHDOG_BASE}    0x04    1000
    Write    ${WATCHDOG_BASE}    0x00    ${TRIGGER}
    Run For    0.00001
    Resets Should Be    ${WDSEL}    0
    ${reset}=    Read    ${RESETS_BASE}    ${RESET}
    Should Not Be Equal As Integers    ${reset}    0

# --- Two cores ---

Both Cores Use The Aliases
    Execute Command    include @${CURDIR}/resets_race.py
    ${result}=    Execute Command    resets_race ${RESETS_BASE} ${PWM_BIT} ${SPI0_BIT}
    Should Contain    ${result}    lost 0

Done Is Set When The Block Can Be Used
    Execute Command    include @${CURDIR}/resets_race.py
    ${register}=    Evaluate    int("${UART0_BASE}", 0) + 0x24
    ${result}=    Execute Command    resets_done_race ${RESETS_BASE} ${UART0_BIT} ${register}
    Should Contain    ${result}    lost 0
