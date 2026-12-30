*** Settings ***

Resource        sio_common.resource
Resource        ../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Timeout    120 seconds

*** Variables ***

# RP2040 SIO register offsets (datasheet 2.3.1)
${FIFO_DEPTH}          8
${OUT}                 0x10
${OUT_SET}             0x14
${OUT_CLR}             0x18
${OUT_XOR}             0x1c
${OE}                  0x20
${OE_SET}              0x24
${OE_CLR}              0x28
${OE_XOR}              0x2c
${HI_OUT}              0x30
${HI_OE}               0x40
${FIFO_ST}             0x50
${FIFO_WR}             0x54
${FIFO_RD}             0x58
${SPINLOCK_ST}         0x5c
${DIV_UDIVIDEND}       0x60
${DIV_UDIVISOR}        0x64
${DIV_SDIVIDEND}       0x68
${DIV_SDIVISOR}        0x6c
${DIV_QUOTIENT}        0x70
${DIV_REMAINDER}       0x74
${DIV_CSR}             0x78

${Core0FifoIRQ}        Core0IRQ
${Core1FifoIRQ}        Core1IRQ

${PAD_5}               0x4001c018
${OUTOVER_BIT}         8
${OEOVER_BIT}          12
${GPIO_CTRL_5}         0x4001402c
${GPIO_CTRL_6}         0x40014034
${GPIO_OUT_BYTE_EXPECTED}  0x25a5a5a5

*** Keywords ***

Prepare SIO
    Execute Command    include @${CURDIR}/sio_rp2040_unit_tests.resc

*** Test Cases ***

CPUID Is Core Dependent
    Prepare SIO
    CPUID Is Core Dependent

FIFO_ST Is RDY After Reset
    Prepare SIO
    Fifo Status Is RDY After Reset

FIFO Transfers Words In Order
    Prepare SIO
    Fifo Transfers Words In Order

VLD Only On Receiving Core
    Prepare SIO
    Vld Only On Receiving Core

Empty FIFO Read Sets ROE On Reader Only
    Prepare SIO
    Empty Fifo Read Sets Roe On Reader Only

GPIO OUT And OE Set Clear Xor
    Prepare SIO
    Gpio Out And Oe Set Clear Xor

Unsigned Division
    Prepare SIO
    Unsigned Division

Signed Division
    Prepare SIO
    Signed Division

Signed Overflow Dividend By Minus One
    Prepare SIO
    Signed Overflow Dividend By Minus One

Divide By Zero Keeps Previous Result
    Prepare SIO
    Divide By Zero Keeps Previous Result

Quotient And Remainder Write And Read Back
    Prepare SIO
    Quotient And Remainder Write And Read Back

Cores Have Independent Dividers
    Prepare SIO
    Cores Have Independent Dividers

B1 Spinlock Second Read By Same Core Returns Zero
    Prepare SIO
    Spinlock Second Read By Same Core Returns Zero

B1 Byte Read Of Spinlock Claims It Once
    Prepare SIO
    Byte Read Of Spinlock Claims It Once

B2 Spinlock Write From Other Core Releases
    Prepare SIO
    Spinlock Write From Other Core Releases

B3 FIFO Holds Depth Words
    Prepare SIO
    Fifo Holds Depth Words

B3 FIFO Overflow Drops Word And Sets WOF On Writer Only
    Prepare SIO
    Fifo Overflow Drops Word And Sets Wof On Writer Only

B4 FIFO IRQ Drops After Draining
    Prepare SIO
    Fifo Irq Drops After Draining

B4 FIFO IRQ Held By ROE And WOF
    Prepare SIO
    Fifo Irq Held By Roe And Wof

B5 FIFO_ST Write From Receiver Keeps Writer WOF
    Prepare SIO
    Fifo Status Write From Receiver Keeps Writer Wof

B6 FIFO_ST Write Zero Keeps Flags One Clears Them
    Prepare SIO
    Fifo Status Write Zero Keeps Flags One Clears Them

B7 ROE Survives Successful Read
    Prepare SIO
    Roe Survives Successful Read

B7 WOF Survives Successful Write
    Prepare SIO
    Wof Survives Successful Write

B8 Reset Clears FIFO Spinlocks And Flags
    Prepare SIO
    Reset Clears Fifo Spinlocks And Flags

B8 Divider Reset
    [Tags]    B8
    Prepare SIO
    Divider Reset

B9 SPINLOCK_ST Shows Locked And Does Not Lock
    Prepare SIO
    Spinlock Status Shows Locked And Does Not Lock

B10 Every Operand Write Sets DIRTY
    [Tags]    B10
    Prepare SIO
    Every Operand Write Sets Dirty

B11 Operand Type Follows Last Write
    [Tags]    B11
    Prepare SIO
    Operand Type Follows Last Write

B12 DIV_CSR Ready After Loading Board
    [Tags]    B12
    Prepare SIO
    Csr Ready After Loading Board

B12 QUOTIENT Write Sets Ready And DIRTY
    [Tags]    B12
    Prepare SIO
    Quotient Write Sets Ready And Dirty

B13 GPIO_OUT Reads Back Written Value And XOR Uses It
    [Tags]    B13
    Prepare SIO
    Gpio Out Reads Back Written Value And Xor Uses It

B14 GPIO_OE Reads Back Without SIO Function
    [Tags]    B14
    Prepare SIO
    Oe Reads Back Without Sio Function

B14 GPIO_OE_SET Does Not Change OEOVER
    [Tags]    B14
    Prepare SIO
    Oe Set Does Not Change Oeover

B14 Rewriting GPIOx_CTRL Keeps GPIO_OE
    [Tags]    B14
    Prepare SIO
    Rewriting Ctrl Keeps Oe

B15 Stored GPIO_OUT Applied When OE Enabled
    [Tags]    B15
    Prepare SIO
    Stored Out Applied When Oe Enabled

B15 Selecting SIO Applies Stored GPIO_OUT And GPIO_OE
    [Tags]    B15
    Prepare SIO
    Selecting Sio Applies Stored Out And Oe

B16 GPIO_OUT Does Not Drive Pin With OE Zero
    [Tags]    B16
    Prepare SIO
    Out Does Not Drive Pin With Oe Zero

B16 GPIO_OUT Does Not Drive Pin Of Other Function
    [Tags]    B16
    Prepare SIO
    Out Does Not Drive Pin Of Other Function

B17 GPIO_HI_OE Width Is Six Bits
    [Tags]    B17
    Prepare SIO
    Hi Oe Width

B17 QSPI Funcsel Selects SIO Or XIP
    [Tags]    B17
    Prepare SIO
    Qspi Hi Out And Oe Follow Funcsel

B18 FIFO IRQ Reaches Both Cores
    [Tags]    B18
    Prepare SIO
    Fifo Irq Reaches Both Cores

B23 Alias Range Is Not Mapped
    [Tags]    B23
    Prepare SIO
    Alias Range Not Mapped

B24 Byte Write Replicates To All Lanes
    [Tags]    B24
    Prepare SIO
    Byte Write Replicates To All Lanes

B24 Narrow FIFO Writes Push One Replicated Word
    [Tags]    B24
    Prepare SIO
    Narrow Fifo Writes Push One Replicated Word

B24 Narrow FIFO Reads Pop One Word
    [Tags]    B24
    Prepare SIO
    Narrow Fifo Reads Pop One Word

B24 Narrow Writes Release Spinlock
    [Tags]    B24
    Prepare SIO
    Narrow Writes Release Spinlock

GPIO_OUT Repeated Put Drives Pin Again
    Prepare SIO
    Repeated Out Put Drives Pin Again

GPIO_OE Repeated Put Enables Output Again
    Prepare SIO
    Repeated Oe Put Enables Output Again

GPIO_OUT Put Signals OperationDone After All Pins Change
    Prepare SIO
    Operation Done Comes After All Pins Change

Selecting SIO Function Does Not Pulse High Pin
    Prepare SIO
    Selecting Sio Does Not Pulse High Pin

GPIO_OE Write Signals OperationDone Only When It Enables Pins
    Prepare SIO
    Operation Done Only When Oe Enables Pins

Reset Disables Outputs Of SIO Pins Only
    Prepare SIO
    Reset Disables Sio Outputs Only

I2C Keeps Output Of Pin Moved To SIO
    # GPIO 4 is SDA of I2C0 and then goes straight to SIO, as in gpio_init()
    Prepare SIO
    Select Pin Function    0x40014024    3
    Select Pin Function    ${GPIO_CTRL_5}    3
    Select Pin Function    0x40014024    5
    Write SIO As Core    0    ${OE_SET}    0x10
    Write SIO As Core    0    ${OUT_SET}    0x10
    # master write with STOP to address 0x42, there is no such device
    Execute Command    sysbus WriteDoubleWord 0x4004406c 0
    Execute Command    sysbus WriteDoubleWord 0x40044000 0x63
    Execute Command    sysbus WriteDoubleWord 0x40044004 0x42
    Execute Command    sysbus WriteDoubleWord 0x4004406c 1
    Execute Command    sysbus WriteDoubleWord 0x40044010 0x2aa
    Execute Command    emulation RunFor "0.01"
    # IC_TX_ABRT_SOURCE: the transfer ended with a NACK of the address
    ${abort}=    Execute Command    sysbus ReadDoubleWord 0x40044080
    Should Be Equal As Integers    ${abort.strip()}    0x1
    Write SIO As Core    0    ${OUT_CLR}    0x10
    Gpio In Bits Should Be    0x10    0

OUTOVER And OEOVER Act On SIO OUT And OE
    Prepare SIO
    Overrides Act On Sio Out And Oe

GPIO_OUT Written With Pad OD Set Appears After OD Is Cleared
    Prepare SIO
    Level Written With Pad Output Disabled Appears Later

Reset Clears Level Of SIO Pins
    Prepare SIO
    Reset Clears Level Of Sio Pins

Pins Changed By Two Threads Are Not Lost
    Prepare SIO
    Pins Changed By Two Threads Are Not Lost
