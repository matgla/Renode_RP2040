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
