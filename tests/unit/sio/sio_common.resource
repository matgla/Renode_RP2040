*** Keywords ***

# SIO sits at 0xd0000000 on both chips. Most registers depend on the core that
# accesses them, so every access passes the CPU explicitly; a plain
# sysbus.sio access fails with "Can't verify current CPU".

Read SIO As Core
    [Arguments]    ${core}    ${offset}
    ${address}=    Evaluate    hex(0xd0000000 + int("${offset}", 0))
    ${value}=      Execute Command    sysbus ReadDoubleWord ${address} sysbus.cpu${core}
    RETURN    ${value.strip()}

Write SIO As Core
    [Arguments]    ${core}    ${offset}    ${value}
    ${address}=    Evaluate    hex(0xd0000000 + int("${offset}", 0))
    Execute Command    sysbus WriteDoubleWord ${address} ${value} sysbus.cpu${core}

Read SIO Byte As Core
    [Arguments]    ${core}    ${offset}
    ${address}=    Evaluate    hex(0xd0000000 + int("${offset}", 0))
    ${value}=      Execute Command    sysbus ReadByte ${address} sysbus.cpu${core}
    RETURN    ${value.strip()}

Write SIO Byte As Core
    [Arguments]    ${core}    ${offset}    ${value}
    ${address}=    Evaluate    hex(0xd0000000 + int("${offset}", 0))
    Execute Command    sysbus WriteByte ${address} ${value} sysbus.cpu${core}

Read SIO Half Word As Core
    [Arguments]    ${core}    ${offset}
    ${address}=    Evaluate    hex(0xd0000000 + int("${offset}", 0))
    ${value}=      Execute Command    sysbus ReadWord ${address} sysbus.cpu${core}
    RETURN    ${value.strip()}

Write SIO Half Word As Core
    [Arguments]    ${core}    ${offset}    ${value}
    ${address}=    Evaluate    hex(0xd0000000 + int("${offset}", 0))
    Execute Command    sysbus WriteWord ${address} ${value} sysbus.cpu${core}

SIO Register Should Be
    [Arguments]    ${core}    ${offset}    ${expected}
    ${value}=    Read SIO As Core    ${core}    ${offset}
    Should Be Equal As Integers    ${value}    ${expected}

SIO Register Bits Should Be
    [Arguments]    ${core}    ${offset}    ${mask}    ${expected}
    ${value}=    Read SIO As Core    ${core}    ${offset}
    ${bits}=    Evaluate    int(${value}) & int("${mask}", 0)
    Should Be Equal As Integers    ${bits}    ${expected}

Fifo Write
    [Arguments]    ${core}    ${value}
    Write SIO As Core    ${core}    ${FIFO_WR}    ${value}

Fifo Read
    [Arguments]    ${core}
    ${value}=    Read SIO As Core    ${core}    ${FIFO_RD}
    RETURN    ${value}

Fifo Status Should Be
    [Arguments]    ${core}    ${expected}
    SIO Register Should Be    ${core}    ${FIFO_ST}    ${expected}

Fifo Status Bits Should Be
    [Arguments]    ${core}    ${mask}    ${expected}
    SIO Register Bits Should Be    ${core}    ${FIFO_ST}    ${mask}    ${expected}

Fifo IRQ Should Be
    [Arguments]    ${irq}    ${expected}
    ${state}=    Execute Command    sysbus.sio ${irq} IsSet
    Should Contain    ${state}    ${expected}

Write Fifo Words
    [Arguments]    ${writer}    ${count}    ${first}
    FOR    ${i}    IN RANGE    ${count}
        ${value}=    Evaluate    ${first} + ${i}
        Fifo Write    ${writer}    ${value}
    END

Read Fifo Words
    [Arguments]    ${reader}    ${count}    ${first}
    FOR    ${i}    IN RANGE    ${count}
        ${expected}=    Evaluate    ${first} + ${i}
        ${value}=      Fifo Read    ${reader}
        Should Be Equal As Integers    ${value}    ${expected}
    END

Spinlock Offset
    [Arguments]    ${number}
    ${offset}=    Evaluate    hex(0x100 + 4 * ${number})
    RETURN    ${offset}

Spinlock Should Be
    [Arguments]    ${core}    ${number}    ${expected}
    ${offset}=    Spinlock Offset    ${number}
    SIO Register Should Be    ${core}    ${offset}    ${expected}

Select Pin Function
    [Arguments]    ${ctrl_address}    ${funcsel}
    # RP2350 bank 0: like gpio_set_function, IE = 1 and ISO = 0 before the
    # function, otherwise the input stays 0. Other banks already have IE = 1.
    ${ctrl}=    Evaluate    int("${ctrl_address}", 0)
    IF    $ctrl >= 0x40028004 and $ctrl < 0x40028004 + 8 * 48
        ${pin}=    Evaluate    (${ctrl} - 0x40028004) // 8
        ${pad}=    Evaluate    hex(0x40038000 + 4 + 4 * ${pin})
        ${pad_value}=    Execute Command    sysbus ReadDoubleWord ${pad}
        ${pad_value}=    Set Variable    ${pad_value.strip()}
        ${pad_value}=    Evaluate    hex((int("${pad_value}", 0) | 0x40) & ~0x100)
        Execute Command    sysbus WriteDoubleWord ${pad} ${pad_value}
    END
    Execute Command    sysbus WriteDoubleWord ${ctrl_address} ${funcsel}

Gpio Ctrl Should Be
    [Arguments]    ${ctrl_address}    ${expected}
    ${value}=    Execute Command    sysbus ReadDoubleWord ${ctrl_address}
    Should Be Equal As Integers    ${value.strip()}    ${expected}

Gpio In Bits Should Be
    [Arguments]    ${mask}    ${expected}
    SIO Register Bits Should Be    0    0x04    ${mask}    ${expected}

Reset SIO
    Execute Command    sysbus.sio Reset

# --- Scenarios of behaviour that is already right ---

CPUID Is Core Dependent
    SIO Register Should Be    0    0x00    0
    SIO Register Should Be    1    0x00    1

Fifo Status Is RDY After Reset
    Fifo Status Should Be    0    0x2
    Fifo Status Should Be    1    0x2

Fifo Transfers Words In Order
    Write Fifo Words    0    3    0x11
    Read Fifo Words    1    3    0x11
    Write Fifo Words    1    2    0x44
    Read Fifo Words    0    2    0x44

Vld Only On Receiving Core
    Fifo Write    0    0x2a
    Fifo Status Bits Should Be    1    0x1    0x1
    Fifo Status Bits Should Be    0    0x1    0x0
    Fifo Read    1
    Fifo Status Bits Should Be    1    0x1    0x0

Empty Fifo Read Sets Roe On Reader Only
    ${value}=    Fifo Read    1
    Should Be Equal As Integers    ${value}    0
    Fifo Status Bits Should Be    1    0x8    0x8
    Fifo Status Bits Should Be    0    0x8    0x0

Gpio Out And Oe Set Clear Xor
    # pin 6 stays high (output) all the time, operations on pin 5 must not change it
    Select Pin Function    ${GPIO_CTRL_5}    5
    Select Pin Function    ${GPIO_CTRL_6}    5
    Write SIO As Core    0    ${OE_SET}    0x40
    SIO Register Bits Should Be    0    ${OE}    0xff    0x40
    Write SIO As Core    0    ${OE_SET}    0x20
    SIO Register Bits Should Be    0    ${OE}    0xff    0x60
    Write SIO As Core    0    ${OE_CLR}    0x20
    SIO Register Bits Should Be    0    ${OE}    0xff    0x40
    Write SIO As Core    0    ${OE_XOR}    0x20
    SIO Register Bits Should Be    0    ${OE}    0xff    0x60
    Write SIO As Core    0    ${OE_XOR}    0x20
    SIO Register Bits Should Be    0    ${OE}    0xff    0x40

    # OUT reaches the pin only with OE set
    Write SIO As Core    0    ${OE_SET}    0x20
    SIO Register Bits Should Be    0    ${OE}    0xff    0x60
    Write SIO As Core    0    ${OUT_SET}    0x40
    Gpio In Bits Should Be    0xff    0x40
    Write SIO As Core    0    ${OUT_SET}    0x20
    Gpio In Bits Should Be    0xff    0x60
    Write SIO As Core    0    ${OUT_CLR}    0x20
    Gpio In Bits Should Be    0xff    0x40
    Write SIO As Core    0    ${OUT_XOR}    0x20
    Gpio In Bits Should Be    0xff    0x60
    Write SIO As Core    0    ${OUT_XOR}    0x20
    Gpio In Bits Should Be    0xff    0x40

Byte Read Of Spinlock Claims It Once
    ${first}=    Read SIO Byte As Core    0    0x100
    Should Be Equal As Integers    ${first}    0x1
    ${second}=    Read SIO Byte As Core    0    0x100
    Should Be Equal As Integers    ${second}    0x0

Doorbell Out Set Rings Other Core Only
    Write SIO As Core    0    ${DOORBELL_OUT_SET}    0x1
    Fifo IRQ Should Be    ${Core1DoorbellIRQ}    True
    Fifo IRQ Should Be    ${Core0DoorbellIRQ}    False
    SIO Register Should Be    0    ${DOORBELL_OUT_SET}    0x1

Doorbell In Set Rings Own Core And In Clr Clears It
    Write SIO As Core    0    ${DOORBELL_IN_SET}    0x1
    Fifo IRQ Should Be    ${Core0DoorbellIRQ}    True
    Fifo IRQ Should Be    ${Core1DoorbellIRQ}    False
    Write SIO As Core    0    ${DOORBELL_IN_CLR}    0x1
    Fifo IRQ Should Be    ${Core0DoorbellIRQ}    False

Doorbells Do Not Change Fifo Irq
    Write SIO As Core    0    ${DOORBELL_OUT_SET}    0x1
    Fifo IRQ Should Be    ${Core0FifoIRQ}    False
    Fifo IRQ Should Be    ${Core1FifoIRQ}    False

Doorbell Out Clr Clears Selected Bits Of Other Core Only
    Write SIO As Core    0    ${DOORBELL_OUT_SET}    0x3
    Write SIO As Core    0    ${DOORBELL_IN_SET}    0x3
    Write SIO As Core    0    ${DOORBELL_OUT_CLR}    0x1
    SIO Register Should Be    1    ${DOORBELL_IN_SET}    0x2
    SIO Register Should Be    0    ${DOORBELL_IN_SET}    0x3
    Fifo IRQ Should Be    ${Core1DoorbellIRQ}    True
    Write SIO As Core    0    ${DOORBELL_OUT_CLR}    0x2
    Fifo IRQ Should Be    ${Core1DoorbellIRQ}    False
    Fifo IRQ Should Be    ${Core0DoorbellIRQ}    True

Reset Clears Doorbells
    Write SIO As Core    0    ${DOORBELL_OUT_SET}    0x1
    Write SIO As Core    0    ${DOORBELL_IN_SET}    0x1
    Reset SIO
    FOR    ${core}    IN    0    1
        SIO Register Should Be    ${core}    ${DOORBELL_IN_SET}    0
        Fifo IRQ Should Be    Core${core}DoorbellIRQ    False
    END

Hi Out And Hi Oe Set Clear Xor
    FOR    ${register}    IN    HI_OUT    HI_OE
        Write SIO As Core    0    ${${register}}    0x5
        Write SIO As Core    0    ${${register}_SET}    0x2
        SIO Register Should Be    0    ${${register}}    0x7
        Write SIO As Core    0    ${${register}_CLR}    0x1
        SIO Register Should Be    0    ${${register}}    0x6
        Write SIO As Core    0    ${${register}_XOR}    0x3
        SIO Register Should Be    0    ${${register}}    0x5
    END

Hi Out And Hi Oe Keep Values And Change No Pin
    Write SIO As Core    0    ${HI_OUT}    0x1
    Gpio In Bits Should Be    0x1    0x0
    SIO Register Should Be    0    ${HI_OUT}    0x1
    Write SIO As Core    0    ${HI_OE}    0x1
    SIO Register Should Be    0    ${HI_OE}    0x1

Reset Clears Fifo Spinlocks And Flags
    # core 1 gets ROE from an empty read, core 0 gets WOF from an overflow
    Fifo Read    1
    ${count}=    Evaluate    ${FIFO_DEPTH} + 1
    Write Fifo Words    0    ${count}    0x2a
    Fifo Status Bits Should Be    1    0x8    0x8
    Fifo Status Bits Should Be    0    0x4    0x4
    Spinlock Should Be    0    0    0x1
    Reset SIO
    Fifo Status Should Be    0    0x2
    Fifo Status Should Be    1    0x2
    Spinlock Should Be    0    0    0x1
    Fifo IRQ Should Be    ${Core0FifoIRQ}    False
    Fifo IRQ Should Be    ${Core1FifoIRQ}    False
    # reading the empty FIFO sets ROE, so it comes last
    ${value}=    Fifo Read    1
    Should Be Equal As Integers    ${value}    0

Unsigned Division
    Write SIO As Core    0    ${DIV_UDIVIDEND}    123456
    Write SIO As Core    0    ${DIV_UDIVISOR}    321
    SIO Register Should Be    0    ${DIV_QUOTIENT}    384
    SIO Register Should Be    0    ${DIV_REMAINDER}    192

Signed Division
    Write SIO As Core    0    ${DIV_SDIVIDEND}    123456
    Write SIO As Core    0    ${DIV_SDIVISOR}    0xfffffebf
    SIO Register Should Be    0    ${DIV_QUOTIENT}    0xfffffe80
    SIO Register Should Be    0    ${DIV_REMAINDER}    192
    Write SIO As Core    0    ${DIV_SDIVIDEND}    0xfffe1dc0
    Write SIO As Core    0    ${DIV_SDIVISOR}    321
    SIO Register Should Be    0    ${DIV_QUOTIENT}    0xfffffe80
    SIO Register Should Be    0    ${DIV_REMAINDER}    0xffffff40

Signed Overflow Dividend By Minus One
    Write SIO As Core    0    ${DIV_SDIVIDEND}    0x80000000
    Write SIO As Core    0    ${DIV_SDIVISOR}    0xffffffff
    SIO Register Should Be    0    ${DIV_QUOTIENT}    0x80000000
    SIO Register Should Be    0    ${DIV_REMAINDER}    0

Divide By Zero Keeps Previous Result
    Write SIO As Core    0    ${DIV_UDIVIDEND}    10
    Write SIO As Core    0    ${DIV_UDIVISOR}    2
    SIO Register Should Be    0    ${DIV_QUOTIENT}    5
    Write SIO As Core    0    ${DIV_UDIVISOR}    0
    SIO Register Should Be    0    ${DIV_QUOTIENT}    5
    SIO Register Should Be    0    ${DIV_REMAINDER}    0
    Write SIO As Core    0    ${DIV_SDIVIDEND}    10
    Write SIO As Core    0    ${DIV_SDIVISOR}    2
    SIO Register Should Be    0    ${DIV_QUOTIENT}    5
    Write SIO As Core    0    ${DIV_SDIVISOR}    0
    SIO Register Should Be    0    ${DIV_QUOTIENT}    5

Quotient And Remainder Write And Read Back
    Write SIO As Core    0    ${DIV_QUOTIENT}    0x12345678
    SIO Register Should Be    0    ${DIV_QUOTIENT}    0x12345678
    Write SIO As Core    0    ${DIV_REMAINDER}    0x9abcdef0
    SIO Register Should Be    0    ${DIV_REMAINDER}    0x9abcdef0

Cores Have Independent Dividers
    Write SIO As Core    0    ${DIV_UDIVIDEND}    10
    Write SIO As Core    0    ${DIV_UDIVISOR}    2
    Write SIO As Core    1    ${DIV_UDIVIDEND}    20
    Write SIO As Core    1    ${DIV_UDIVISOR}    3
    SIO Register Should Be    1    ${DIV_QUOTIENT}    6
    SIO Register Should Be    0    ${DIV_QUOTIENT}    5

# --- Reproductions: expected behaviour, tagged robot:skip-on-failure until fixed ---

Fifo Holds Depth Words
    Write Fifo Words    0    ${FIFO_DEPTH}    1
    Fifo Status Should Be    0    0x0
    Fifo Status Bits Should Be    1    0x1    0x1
    Read Fifo Words    1    ${FIFO_DEPTH}    1

Fifo Overflow Drops Word And Sets Wof On Writer Only
    ${count}=    Evaluate    ${FIFO_DEPTH} + 1
    Write Fifo Words    0    ${count}    1
    Fifo Status Bits Should Be    0    0x4    0x4
    Fifo Status Bits Should Be    1    0x4    0x0
    Read Fifo Words    1    ${FIFO_DEPTH}    1
    ${value}=    Fifo Read    1
    Should Be Equal As Integers    ${value}    0

Roe Survives Successful Read
    Fifo Read    1
    Fifo Write    0    9
    ${value}=    Fifo Read    1
    Should Be Equal As Integers    ${value}    9
    Fifo Status Bits Should Be    1    0x8    0x8

Wof Survives Successful Write
    ${count}=    Evaluate    ${FIFO_DEPTH} + 1
    Write Fifo Words    0    ${count}    1
    Fifo Status Bits Should Be    0    0x4    0x4
    Fifo Read    1
    Fifo Write    0    0x99
    Fifo Status Bits Should Be    0    0x4    0x4

Fifo Status Write Zero Keeps Flags One Clears Them
    Fifo Read    1
    Write SIO As Core    1    ${FIFO_ST}    0
    Fifo Status Bits Should Be    1    0x8    0x8
    Write SIO As Core    1    ${FIFO_ST}    0x8
    Fifo Status Bits Should Be    1    0x8    0x0
    Reset SIO
    ${count}=    Evaluate    ${FIFO_DEPTH} + 1
    Write Fifo Words    0    ${count}    1
    Write SIO As Core    0    ${FIFO_ST}    0
    Fifo Status Bits Should Be    0    0x4    0x4
    Write SIO As Core    0    ${FIFO_ST}    0x4
    Fifo Status Bits Should Be    0    0x4    0x0

Fifo Irq Drops After Draining
    Fifo Write    0    1
    Fifo IRQ Should Be    ${Core1FifoIRQ}    True
    Fifo Read    1
    Fifo IRQ Should Be    ${Core1FifoIRQ}    False

Fifo Irq Held By Roe And Wof
    Fifo Read    1
    Fifo IRQ Should Be    ${Core1FifoIRQ}    True
    Write SIO As Core    1    ${FIFO_ST}    0x8
    Fifo IRQ Should Be    ${Core1FifoIRQ}    False
    Reset SIO
    ${count}=    Evaluate    ${FIFO_DEPTH} + 1
    Write Fifo Words    0    ${count}    1
    Fifo IRQ Should Be    ${Core0FifoIRQ}    True
    Write SIO As Core    0    ${FIFO_ST}    0x4
    Fifo IRQ Should Be    ${Core0FifoIRQ}    False

Spinlock Second Read By Same Core Returns Zero
    FOR    ${n}    IN    0    1    31
        ${expected}=    Evaluate    1 << ${n}
        Spinlock Should Be    0    ${n}    ${expected}
        Spinlock Should Be    0    ${n}    0
    END

Spinlock Write From Other Core Releases
    Spinlock Should Be    0    0    0x1
    Write SIO As Core    1    0x100    1
    # read back from the writing core, so a re-claim by the owner cannot mask it
    Spinlock Should Be    1    0    0x1
    Reset SIO
    Spinlock Should Be    0    0    0x1
    Write SIO As Core    0    0x100    1
    Spinlock Should Be    0    0    0x1

Spinlock Status Shows Locked And Does Not Lock
    Spinlock Should Be    0    0    0x1
    SIO Register Should Be    0    ${SPINLOCK_ST}    0x1
    SIO Register Should Be    0    ${SPINLOCK_ST}    0x1
    Spinlock Should Be    0    0    0x0

Any Fifo Status Write Clears Flags
    # measured on RP2350 with tests/hardware/sio_questions
    ${count}=    Evaluate    ${FIFO_DEPTH} + 1
    FOR    ${value}    IN    0x0    0x1    0x2    0x4    0x8    0x10    0xfffffff0
        Reset SIO
        Fifo Read    0
        Write Fifo Words    0    ${count}    1
        Fifo Status Bits Should Be    0    0xc    0xc
        # a read does not clear them
        Fifo Status Bits Should Be    0    0xc    0xc
        Fifo IRQ Should Be    ${Core0FifoIRQ}    True
        Write SIO As Core    0    ${FIFO_ST}    ${value}
        Fifo Status Bits Should Be    0    0xc    0x0
        Fifo IRQ Should Be    ${Core0FifoIRQ}    False
    END

Fifo Status Write From Receiver Keeps Writer Wof
    ${count}=    Evaluate    ${FIFO_DEPTH} + 1
    Write Fifo Words    0    ${count}    1
    Write SIO As Core    1    ${FIFO_ST}    0xff
    Fifo Status Bits Should Be    0    0x4    0x4
    Reset SIO
    Write Fifo Words    0    ${count}    1
    Write SIO As Core    0    ${FIFO_ST}    0xff
    Fifo Status Bits Should Be    0    0x4    0x0

Byte Write Replicates To All Lanes
    Write SIO Byte As Core    0    ${OUT}    0xa5
    SIO Register Should Be    0    ${OUT}    ${GPIO_OUT_BYTE_EXPECTED}

Narrow Fifo Writes Push One Replicated Word
    # FIFO_ST of the reader is RDY only (0x2) after the read, so one word was pushed
    FOR    ${lane}    IN RANGE    4
        ${offset}=    Evaluate    hex(${FIFO_WR} + ${lane})
        Write SIO Byte As Core    0    ${offset}    0x5a
        SIO Register Should Be    1    ${FIFO_RD}    0x5a5a5a5a
        Fifo Status Should Be    1    0x2
    END
    FOR    ${lane}    IN    0    2
        ${offset}=    Evaluate    hex(${FIFO_WR} + ${lane})
        Write SIO Half Word As Core    0    ${offset}    0x1234
        SIO Register Should Be    1    ${FIFO_RD}    0x12341234
        Fifo Status Should Be    1    0x2
    END

Narrow Fifo Reads Pop One Word
    # a second pop would set ROE (0x8)
    FOR    ${lane}    IN RANGE    4
        ${offset}=    Evaluate    hex(${FIFO_RD} + ${lane})
        ${expected}=    Evaluate    (0x44332211 >> (8 * ${lane})) & 0xff
        Fifo Write    0    0x44332211
        ${value}=    Read SIO Byte As Core    1    ${offset}
        Should Be Equal As Integers    ${value}    ${expected}
        Fifo Status Should Be    1    0x2
    END
    FOR    ${lane}    IN    0    2
        ${offset}=    Evaluate    hex(${FIFO_RD} + ${lane})
        ${expected}=    Evaluate    (0x44332211 >> (8 * ${lane})) & 0xffff
        Fifo Write    0    0x44332211
        ${value}=    Read SIO Half Word As Core    1    ${offset}
        Should Be Equal As Integers    ${value}    ${expected}
        Fifo Status Should Be    1    0x2
    END

Narrow Writes Release Spinlock
    Spinlock Should Be    0    0    0x1
    Write SIO Byte As Core    0    0x103    0
    SIO Register Should Be    0    ${SPINLOCK_ST}    0
    Spinlock Should Be    0    0    0x1
    Write SIO Half Word As Core    0    0x102    0
    SIO Register Should Be    0    ${SPINLOCK_ST}    0

Alias Range Not Mapped
    Execute Command    sysbus WriteDoubleWord 0xd0002010 0x40 sysbus.cpu0
    SIO Register Should Be    0    ${OUT}    0

Gpio Out Reads Back Written Value And Xor Uses It
    Select Pin Function    ${GPIO_CTRL_5}    5
    Write SIO As Core    0    ${OE}    0x20
    Write SIO As Core    0    ${OUT}    0
    Execute Command    sysbus.gpio OnGPIO 5 true
    SIO Register Should Be    0    ${OUT}    0
    Write SIO As Core    0    ${OUT_XOR}    0x20
    SIO Register Should Be    0    ${OUT}    0x20

Oe Reads Back Without Sio Function
    Write SIO As Core    0    ${OE}    0x30
    SIO Register Should Be    0    ${OE}    0x30

Oe Set Does Not Change Oeover
    Select Pin Function    ${GPIO_CTRL_5}    5
    Write SIO As Core    0    ${OE_SET}    0x20
    Gpio Ctrl Should Be    ${GPIO_CTRL_5}    0x5

Rewriting Ctrl Keeps Oe
    Select Pin Function    ${GPIO_CTRL_5}    5
    Write SIO As Core    0    ${OE_SET}    0x20
    Select Pin Function    ${GPIO_CTRL_5}    5
    SIO Register Should Be    0    ${OE}    0x20

Stored Out Applied When Oe Enabled
    Select Pin Function    ${GPIO_CTRL_5}    5
    Write SIO As Core    0    ${OE_CLR}    0x20
    Write SIO As Core    0    ${OUT_SET}    0x20
    Write SIO As Core    0    ${OE_SET}    0x20
    Gpio In Bits Should Be    0x20    0x20

Selecting Sio Applies Stored Out And Oe
    Write SIO As Core    0    ${OE_SET}    0x20
    Write SIO As Core    0    ${OUT_SET}    0x20
    Select Pin Function    ${GPIO_CTRL_5}    5
    SIO Register Should Be    0    ${OE}    0x20
    Gpio In Bits Should Be    0x20    0x20

Out Does Not Drive Pin With Oe Zero
    Select Pin Function    ${GPIO_CTRL_5}    5
    Write SIO As Core    0    ${OUT_SET}    0x20
    Gpio In Bits Should Be    0x20    0x0

Out Does Not Drive Pin Of Other Function
    Select Pin Function    ${GPIO_CTRL_6}    4
    # OE is set, so only the pin function can keep OUT away from the pin
    Write SIO As Core    0    ${OE_SET}    0x40
    Write SIO As Core    0    ${OUT_SET}    0x40
    Gpio In Bits Should Be    0x40    0x0

Hi Oe Width
    Write SIO As Core    0    ${HI_OE}    0xffffffff
    SIO Register Should Be    0    ${HI_OE}    0x3f

# QSPI pins (RP2040 only): CTRL of pin n is 0x40018004 + 8*n, FUNCSEL 0 = XIP,
# 5 = SIO, 0x1f = NULL. HI_IN is SIO offset 0x08, bit n is QSPI pin n.
Qspi Hi Out And Oe Follow Funcsel
    # SS (pin 1) starts high from the QSPI pads; XIP must keep it that way
    Select Pin Function    0x4001800c    0
    Write SIO As Core    0    ${HI_OE}    0x3f
    Write SIO As Core    0    ${HI_OUT}    0
    SIO Register Bits Should Be    0    0x08    0x2    0x2
    # pin 0 with XIP must not be driven either
    Select Pin Function    0x40018004    0
    Write SIO As Core    0    ${HI_OE}    0x1
    Write SIO As Core    0    ${HI_OUT}    0x1
    SIO Register Bits Should Be    0    0x08    0x1    0x0
    # pin 0 with SIO is driven by HI_OE and HI_OUT
    Select Pin Function    0x40018004    5
    Write SIO As Core    0    ${HI_OE}    0x1
    Write SIO As Core    0    ${HI_OUT}    0x1
    SIO Register Bits Should Be    0    0x08    0x1    0x1
    Write SIO As Core    0    ${HI_OUT}    0
    SIO Register Bits Should Be    0    0x08    0x1    0x0
    # values stored before the pin gets the SIO function are applied then
    Write SIO As Core    0    ${HI_OE}    0x4
    Write SIO As Core    0    ${HI_OUT}    0x4
    Select Pin Function    0x40018014    5
    SIO Register Bits Should Be    0    0x08    0x4    0x4
    # HI_OUT stored while OE is 0 reaches the pin when OE goes to 1
    Write SIO As Core    0    ${HI_OUT}    0x8
    Select Pin Function    0x4001801c    5
    SIO Register Bits Should Be    0    0x08    0x8    0x0
    Write SIO As Core    0    ${HI_OE}    0x8
    SIO Register Bits Should Be    0    0x08    0x8    0x8
    # NULL (0x1f) drives nothing
    Select Pin Function    0x40018024    0x1f
    Write SIO As Core    0    ${HI_OE}    0x10
    Write SIO As Core    0    ${HI_OUT}    0x10
    SIO Register Bits Should Be    0    0x08    0x10    0x0

Nvic Pending Bit Should Be
    [Arguments]    ${core}    ${irq}    ${expected}
    ${value}=    Execute Command    sysbus ReadDoubleWord 0xe000e200 sysbus.cpu${core}
    ${bit}=     Evaluate    (int("${value.strip()}", 0) >> ${irq}) & 1
    Should Be Equal As Integers    ${bit}    ${expected}

Fifo Irq Reaches Both Cores
    # IRQ 15 is the FIFO of core 0, IRQ 16 the FIFO of core 1
    Fifo Write    0    5
    FOR    ${core}    IN    0    1
        Nvic Pending Bit Should Be    ${core}    16    1
        Nvic Pending Bit Should Be    ${core}    15    0
    END
    Fifo Write    1    6
    FOR    ${core}    IN    0    1
        Nvic Pending Bit Should Be    ${core}    15    1
    END

Every Operand Write Sets Dirty
    Write SIO As Core    0    ${DIV_UDIVIDEND}    10
    Write SIO As Core    0    ${DIV_UDIVISOR}    2
    SIO Register Should Be    0    ${DIV_QUOTIENT}    5
    Write SIO As Core    0    ${DIV_UDIVIDEND}    10
    SIO Register Should Be    0    ${DIV_CSR}    0x3
    SIO Register Should Be    0    ${DIV_QUOTIENT}    5
    Write SIO As Core    0    ${DIV_UDIVISOR}    2
    SIO Register Should Be    0    ${DIV_CSR}    0x3
    SIO Register Should Be    0    ${DIV_QUOTIENT}    5
    Write SIO As Core    0    ${DIV_SDIVIDEND}    10
    SIO Register Should Be    0    ${DIV_CSR}    0x3
    SIO Register Should Be    0    ${DIV_QUOTIENT}    5
    Write SIO As Core    0    ${DIV_SDIVISOR}    2
    SIO Register Should Be    0    ${DIV_CSR}    0x3
    SIO Register Should Be    0    ${DIV_QUOTIENT}    5
    SIO Register Should Be    0    ${DIV_CSR}    0x1
    Write SIO As Core    0    ${DIV_UDIVIDEND}    10
    SIO Register Should Be    0    ${DIV_REMAINDER}    0
    SIO Register Should Be    0    ${DIV_CSR}    0x3

Operand Type Follows Last Write
    Write SIO As Core    0    ${DIV_SDIVIDEND}    0xfffffff9
    Write SIO As Core    0    ${DIV_UDIVISOR}    2
    SIO Register Should Be    0    ${DIV_QUOTIENT}    0x7ffffffc
    Write SIO As Core    0    ${DIV_UDIVIDEND}    0xfffffff9
    Write SIO As Core    0    ${DIV_SDIVISOR}    2
    SIO Register Should Be    0    ${DIV_QUOTIENT}    0xfffffffd

Csr Ready After Loading Board
    SIO Register Should Be    0    ${DIV_CSR}    0x1

Quotient Write Sets Ready And Dirty
    Write SIO As Core    0    ${DIV_QUOTIENT}    7
    SIO Register Should Be    0    ${DIV_CSR}    0x3

Divider Reset
    Write SIO As Core    0    ${DIV_UDIVIDEND}    100
    Write SIO As Core    0    ${DIV_UDIVISOR}    7
    # QUOTIENT is not read before the reset, it would clear DIRTY
    SIO Register Should Be    0    ${DIV_CSR}    0x3
    Reset SIO
    SIO Register Should Be    0    ${DIV_CSR}    0x1
    SIO Register Should Be    0    ${DIV_QUOTIENT}    0
    SIO Register Should Be    0    ${DIV_REMAINDER}    0

Hi In Is Constant
    # The value of hardware after reset: no pins are modelled, BOOTSEL is released
    FOR    ${out}    IN    0xffffffff    0
        Write SIO As Core    0    ${HI_OUT}    ${out}
        SIO Register Should Be    0    0x08    0xc8000000
    END

Hi Oe Reserved Bits Masked
    Write SIO As Core    0    ${HI_OE}    0x00ff0000
    SIO Register Should Be    0    ${HI_OE}    0

Hi Out Write All Ones Reads Valid Bits
    Write SIO As Core    0    ${HI_OUT}    0xffffffff
    SIO Register Should Be    0    ${HI_OUT}    0xff00ffff

Peri Nonsec Per Core
    Write SIO As Core    0    ${PERI_NONSEC}    0x23
    SIO Register Should Be    1    ${PERI_NONSEC}    0
    SIO Register Should Be    0    ${PERI_NONSEC}    0x23
    Write SIO As Core    0    ${PERI_NONSEC}    0xffffffff
    SIO Register Should Be    0    ${PERI_NONSEC}    0x23
    Reset SIO
    SIO Register Should Be    0    ${PERI_NONSEC}    0
    SIO Register Should Be    1    ${PERI_NONSEC}    0

Doorbell Write Releases Spinlock Below
    Spinlock Should Be    0    0    0x1
    Write SIO As Core    0    0x180    1
    SIO Register Should Be    0    ${SPINLOCK_ST}    0
    Reset SIO
    Spinlock Should Be    0    5    0x20
    Write SIO As Core    0    0x194    1
    SIO Register Should Be    0    ${SPINLOCK_ST}    0
    Reset SIO
    Spinlock Should Be    0    0    0x1
    SIO Register Should Be    0    0x180    0
    SIO Register Should Be    0    ${SPINLOCK_ST}    0x1

Repeated Out Put Drives Pin Again
    # the first write is lost, output of pin 5 is disabled
    Select Pin Function    ${GPIO_CTRL_5}    5
    Write SIO As Core    0    ${OE_CLR}    0x20
    Write SIO As Core    0    ${OUT}    0x20
    Write SIO As Core    0    ${OE_SET}    0x20
    Write SIO As Core    0    ${OUT}    0x20
    Gpio In Bits Should Be    0x20    0x20
    # the level is changed from outside
    Execute Command    sysbus.gpio OnGPIO 5 false
    Gpio In Bits Should Be    0x20    0
    Write SIO As Core    0    ${OUT}    0x20
    Gpio In Bits Should Be    0x20    0x20

Repeated Oe Put Enables Output Again
    Select Pin Function    ${GPIO_CTRL_5}    5
    Write SIO As Core    0    ${OE}    0x20
    Select Pin Function    ${GPIO_CTRL_5}    5
    Write SIO As Core    0    ${OE}    0x20
    ${enabled}=    Execute Command    sysbus.gpio GetOutputEnableBitmap
    Should Be Equal As Integers    ${enabled.strip()}    0x20

Operation Done Comes After All Pins Change
    # ResistorDAC samples the pins on this signal
    Select Pin Function    ${GPIO_CTRL_5}    5
    Select Pin Function    ${GPIO_CTRL_6}    5
    Write SIO As Core    0    ${OE}    0x60
    Execute Command    python "gpio = monitor.Machine['sysbus.gpio']; seen = []; gpio.OperationDone.AddStateChangedHook(lambda state: seen.append(int(gpio.GetGpioStateBitmap()) & 0x60))"
    FOR    ${value}    IN    0x60    0x00    0x20    0x40
        Execute Command    python "del seen[:]"
        Write SIO As Core    0    ${OUT}    ${value}
        ${seen}=    Execute Command    python "print(seen)"
        ${expected}=    Evaluate    str([${value}])
        Should Be Equal    ${seen.strip()}    ${expected}
    END

Selecting Sio Does Not Pulse High Pin
    Select Pin Function    ${GPIO_CTRL_5}    5
    Write SIO As Core    0    ${OE}    0x20
    Write SIO As Core    0    ${OUT}    0x20
    # the pin keeps its level with another function
    Select Pin Function    ${GPIO_CTRL_5}    2
    Gpio In Bits Should Be    0x20    0x20
    Execute Command    python "levels = []; monitor.Machine['sysbus.gpio'].GetGpio(5).AddStateChangedHook(lambda state: levels.append(state)); del levels[:]"
    Select Pin Function    ${GPIO_CTRL_5}    5
    ${levels}=    Execute Command    python "print(levels)"
    Should Be Equal    ${levels.strip()}    []
    Gpio In Bits Should Be    0x20    0x20

Operation Done Only When Oe Enables Pins
    Select Pin Function    ${GPIO_CTRL_5}    5
    Execute Command    python "seen = []; monitor.Machine['sysbus.gpio'].OperationDone.AddStateChangedHook(lambda state: seen.append(1)); del seen[:]"
    # pin 5 is enabled, enabled again, disabled; pin 6 does not have the SIO function
    FOR    ${register}    ${value}    ${expected}    IN
    ...    OE_SET    0x20    1
    ...    OE_SET    0x20    1
    ...    OE_CLR    0x20    1
    ...    OE_SET    0x40    1
    ...    OE_SET    0x20    2
        Write SIO As Core    0    ${${register}}    ${value}
        ${count}=    Execute Command    python "print(len(seen))"
        Should Be Equal As Integers    ${count.strip()}    ${expected}
    END

Reset Disables Sio Outputs Only
    # pin 6 has the UART function, its output does not depend on SIO
    Select Pin Function    ${GPIO_CTRL_5}    5
    Select Pin Function    ${GPIO_CTRL_6}    2
    Write SIO As Core    0    ${OE}    0x20
    ${enabled}=    Execute Command    sysbus.gpio GetOutputEnableBitmap
    Should Be Equal As Integers    ${enabled.strip()}    0x60
    Reset SIO
    ${enabled}=    Execute Command    sysbus.gpio GetOutputEnableBitmap
    Should Be Equal As Integers    ${enabled.strip()}    0x40

Pin Level From Table
    [Documentation]    Level of a pin with the default pull-down, all four values of both overrides
    [Arguments]    ${pin_out}    ${pin_oe}    ${outover}    ${oeover}
    ${level}=    Evaluate    0x20 if [${pin_oe}, 1 - ${pin_oe}, 0, 1][${oeover}] and [${pin_out}, 1 - ${pin_out}, 0, 1][${outover}] else 0
    RETURN    ${level}

Overrides Act On Sio Out And Oe
    # combinations of OUTOVER, OEOVER, OUT and OE
    FOR    ${i}    IN RANGE    64
        ${pin_out}=        Evaluate    ${i} & 1
        ${pin_oe}=         Evaluate    (${i} >> 1) & 1
        ${outover}=    Evaluate    (${i} >> 2) & 3
        ${oeover}=     Evaluate    ${i} >> 4
        ${ctrl}=       Evaluate    hex(5 | (${outover} << ${OUTOVER_BIT}) | (${oeover} << ${OEOVER_BIT}))
        Select Pin Function    ${GPIO_CTRL_5}    5
        Write SIO As Core    0    ${OUT}    0
        Write SIO As Core    0    ${OE}    0x20

        # overrides written after OUT and OE
        ${value}=    Evaluate    hex(${pin_oe} << 5)
        Write SIO As Core    0    ${OE}    ${value}
        ${value}=    Evaluate    hex(${pin_out} << 5)
        Write SIO As Core    0    ${OUT}    ${value}
        Select Pin Function    ${GPIO_CTRL_5}    ${ctrl}
        ${level}=    Pin Level From Table    ${pin_out}    ${pin_oe}    ${outover}    ${oeover}
        Run Keyword And Continue On Failure    Gpio In Bits Should Be    0x20    ${level}

        # OUT written with the overrides in place
        ${pin_out}=    Evaluate    1 - ${pin_out}
        Write SIO As Core    0    ${OUT_XOR}    0x20
        ${level}=    Pin Level From Table    ${pin_out}    ${pin_oe}    ${outover}    ${oeover}
        Run Keyword And Continue On Failure    Gpio In Bits Should Be    0x20    ${level}

        # an output turned on by OE
        ${pin_oe}=    Evaluate    1 - ${pin_oe}
        Write SIO As Core    0    ${OE_XOR}    0x20
        ${on}=    Evaluate    [${pin_oe}, 1 - ${pin_oe}, 0, 1][${oeover}]
        ${level}=    Pin Level From Table    ${pin_out}    ${pin_oe}    ${outover}    ${oeover}
        IF    ${on}    Run Keyword And Continue On Failure    Gpio In Bits Should Be    0x20    ${level}
    END

Level Written With Pad Output Disabled Appears Later
    Select Pin Function    ${GPIO_CTRL_5}    5
    Write SIO As Core    0    ${OE}    0x20
    # OD, pull-down enabled
    Execute Command    sysbus WriteDoubleWord ${PAD_5} 0xd6
    Write SIO As Core    0    ${OUT}    0x20
    Gpio In Bits Should Be    0x20    0
    Execute Command    sysbus WriteDoubleWord ${PAD_5} 0x56
    Gpio In Bits Should Be    0x20    0x20
    Execute Command    sysbus WriteDoubleWord ${PAD_5} 0xd6
    Gpio In Bits Should Be    0x20    0

Reset Clears Level Of Sio Pins
    Select Pin Function    ${GPIO_CTRL_5}    5
    Write SIO As Core    0    ${OE}    0x20
    Write SIO As Core    0    ${OUT}    0x20
    Reset SIO
    ${ctrl}=    Evaluate    hex(5 | (3 << ${OEOVER_BIT}))
    Select Pin Function    ${GPIO_CTRL_5}    ${ctrl}
    Gpio In Bits Should Be    0x20    0

Pins Changed By Two Threads Are Not Lost
    # Pins 5 and 6 have to see their pad: IE = 1, pull-down, as gpio_set_function does
    ${pad6}=    Evaluate    hex(int("${PAD_5}", 0) + 4)
    Execute Command    sysbus WriteDoubleWord ${PAD_5} 0x54
    Execute Command    sysbus WriteDoubleWord ${pad6} 0x54
    Execute Command    include @${CURDIR}/gpio_race.py
    ${result}=    Execute Command    gpio_race
    Should Be Equal    ${result.strip()}    lost 0
