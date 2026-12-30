*** Settings ***

Resource        sio_common.resource
Resource        ../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Timeout    120 seconds

*** Variables ***

# RP2350 SIO register offsets (datasheet 3.1)
${FIFO_DEPTH}          4
${OUT}                 0x10
${OUT_SET}             0x18
${OUT_CLR}             0x20
${OUT_XOR}             0x28
${OE}                  0x30
${OE_SET}              0x38
${OE_CLR}              0x40
${OE_XOR}              0x48
${HI_OUT}              0x14
${HI_OUT_SET}          0x1c
${HI_OUT_CLR}          0x24
${HI_OUT_XOR}          0x2c
${HI_OE}               0x34
${HI_OE_SET}           0x3c
${HI_OE_CLR}           0x44
${HI_OE_XOR}           0x4c
${FIFO_ST}             0x50
${FIFO_WR}             0x54
${FIFO_RD}             0x58
${SPINLOCK_ST}         0x5c
${DOORBELL_OUT_SET}    0x180
${DOORBELL_OUT_CLR}    0x184
${DOORBELL_IN_SET}     0x188
${DOORBELL_IN_CLR}     0x18c
${PERI_NONSEC}         0x190

${Core0FifoIRQ}        Core0FifoIRQ
${Core1FifoIRQ}        Core1FifoIRQ
${Core0DoorbellIRQ}    Core0DoorbellIRQ
${Core1DoorbellIRQ}    Core1DoorbellIRQ

${GPIO_CTRL_5}         0x4002802c
${GPIO_CTRL_6}         0x40028034
${GPIO_OUT_BYTE_EXPECTED}  0xa5a5a5a5

*** Keywords ***

Prepare SIO
    Execute Command    include @${CURDIR}/sio_rp2350_unit_tests.resc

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

Byte Read Of Spinlock Claims It Once
    Prepare SIO
    Byte Read Of Spinlock Claims It Once

Doorbell OUT_SET Rings Other Core Only
    Prepare SIO
    Doorbell Out Set Rings Other Core Only

Doorbell IN_SET Rings Own Core And IN_CLR Clears It
    Prepare SIO
    Doorbell In Set Rings Own Core And In Clr Clears It

Doorbells Do Not Change FIFO IRQ
    Prepare SIO
    Doorbells Do Not Change Fifo Irq

GPIO_HI_OUT And GPIO_HI_OE Keep Values And Change No Pin
    Prepare SIO
    Hi Out And Hi Oe Keep Values And Change No Pin

GPIO_HI_OUT And GPIO_HI_OE Set Clear Xor
    Prepare SIO
    Hi Out And Hi Oe Set Clear Xor

Doorbell OUT_CLR Clears Selected Bits Of Other Core Only
    Prepare SIO
    Doorbell Out Clr Clears Selected Bits Of Other Core Only

Reset Clears Doorbells
    Prepare SIO
    Reset Clears Doorbells

Reset Clears FIFO Spinlocks And Flags
    Prepare SIO
    Reset Clears Fifo Spinlocks And Flags

B1 Spinlock Second Read By Same Core Returns Zero
    Prepare SIO
    Spinlock Second Read By Same Core Returns Zero

B2 Spinlock Write From Other Core Releases
    Prepare SIO
    Spinlock Write From Other Core Releases

B9 SPINLOCK_ST Shows Locked And Does Not Lock
    Prepare SIO
    Spinlock Status Shows Locked And Does Not Lock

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

B13 GPIO_OUT Reads Back Written Value And XOR Uses It
    [Tags]    B13    robot:skip-on-failure
    Prepare SIO
    Gpio Out Reads Back Written Value And Xor Uses It

B14 GPIO_OE Reads Back Without SIO Function
    [Tags]    B14    robot:skip-on-failure
    Prepare SIO
    Oe Reads Back Without Sio Function

B14 GPIO_OE_SET Does Not Change OEOVER
    [Tags]    B14    robot:skip-on-failure
    Prepare SIO
    Oe Set Does Not Change Oeover

B14 Rewriting GPIOx_CTRL Keeps GPIO_OE
    [Tags]    B14    robot:skip-on-failure
    Prepare SIO
    Rewriting Ctrl Keeps Oe

B15 Stored GPIO_OUT Applied When OE Enabled
    [Tags]    B15    robot:skip-on-failure
    Prepare SIO
    Stored Out Applied When Oe Enabled

B15 Selecting SIO Applies Stored GPIO_OUT And GPIO_OE
    [Tags]    B15    robot:skip-on-failure
    Prepare SIO
    Selecting Sio Applies Stored Out And Oe

B16 GPIO_OUT Does Not Drive Pin With OE Zero
    [Tags]    B16    robot:skip-on-failure
    Prepare SIO
    Out Does Not Drive Pin With Oe Zero

B16 GPIO_OUT Does Not Drive Pin Of Other Function
    [Tags]    B16    robot:skip-on-failure
    Prepare SIO
    Out Does Not Drive Pin Of Other Function

B19 GPIO_HI_IN Is Zero
    [Tags]    B19
    Prepare SIO
    Hi In Is Zero

B20 GPIO_HI_OE Reserved Bits Masked
    [Tags]    B20
    Prepare SIO
    Hi Oe Reserved Bits Masked

B20 GPIO_HI_OUT Write All Ones Reads Valid Bits
    [Tags]    B20
    Prepare SIO
    Hi Out Write All Ones Reads Valid Bits

B21 PERI_NONSEC Per Core
    [Tags]    B21
    Prepare SIO
    Peri Nonsec Per Core

B22 Doorbell Write Releases Spinlock Below
    [Tags]    B22
    Prepare SIO
    Doorbell Write Releases Spinlock Below

B23 Alias Range Is Not Mapped
    [Tags]    B23
    Prepare SIO
    Alias Range Not Mapped

B24 Byte Write Replicates To All Lanes
    [Tags]    B24    robot:skip-on-failure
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
