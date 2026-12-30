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
    Select Pin Function    ${GPIO_CTRL_5}    5
    Write SIO As Core    0    ${OUT_SET}    0x20
    Gpio In Bits Should Be    0x20    0x20
    Write SIO As Core    0    ${OUT_CLR}    0x20
    Gpio In Bits Should Be    0x20    0x0
    Write SIO As Core    0    ${OUT_XOR}    0x20
    Gpio In Bits Should Be    0x20    0x20
    Write SIO As Core    0    ${OUT_XOR}    0x20
    Gpio In Bits Should Be    0x20    0x0
    Gpio In Bits Should Be    0xdf    0x0

    Write SIO As Core    0    ${OE_SET}    0x20
    SIO Register Bits Should Be    0    ${OE}    0x20    0x20
    Write SIO As Core    0    ${OE_CLR}    0x20
    SIO Register Bits Should Be    0    ${OE}    0x20    0x0
    Write SIO As Core    0    ${OE_XOR}    0x20
    SIO Register Bits Should Be    0    ${OE}    0x20    0x20
    Write SIO As Core    0    ${OE_XOR}    0x20
    SIO Register Bits Should Be    0    ${OE}    0x20    0x0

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

Hi Out And Hi Oe Keep Values And Change No Pin
    Write SIO As Core    0    ${HI_OUT}    0x1
    Gpio In Bits Should Be    0x1    0x0
    SIO Register Should Be    0    ${HI_OUT}    0x1
    Write SIO As Core    0    ${HI_OE}    0x1
    SIO Register Should Be    0    ${HI_OE}    0x1

Reset Clears Fifo Spinlocks And Flags
    Fifo Write    0    0x2a
    Spinlock Should Be    0    0    0x1
    Reset SIO
    Fifo Status Should Be    1    0x2
    Spinlock Should Be    0    0    0x1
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
