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
${HI_OUT}             0x14
${HI_OE}              0x34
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

Reset Clears FIFO Spinlocks And Flags
    Prepare SIO
    Reset Clears Fifo Spinlocks And Flags
