*** Comments ***
A core that uses the DMA together with a PIO has to see the transfers at its own time, also in the middle of a quantum.

*** Settings ***
Suite Setup     Setup
Suite Teardown  Teardown
Test Teardown   Test Teardown
Test Timeout    60 seconds

*** Variables ***
${BUFFER}                       0x20001000
${SNAPSHOT}                     0x20002000

*** Keywords ***
Write Register
    [Arguments]                 ${address}  ${value}
    Execute Command             sysbus WriteDoubleWord ${address} ${value}

Create Machine
    [Arguments]                 ${streams}
    Execute Command             include @${CURDIR}/pio_edge_timing.resc
    Execute Command             emulation SetGlobalQuantum "0.0001"
    Execute Command             sysbus.piocpu0 Frequency 125000000
    Execute Command             sysbus.piocpu0 DmaStreams ${streams}
    Execute Command             emulation RunFor "0.001"

Prepare Counter
    [Documentation]             The state machine pushes a word every 10 us, word n is ~n. Words are lost when the FIFO is full
    Write Register              0x50200048  0xa0c1        # mov isr, x
    Write Register              0x5020004c  0x8000        # push noblock
    Write Register              0x50200050  0x0740        # jmp x--, 0 [7]
    Write Register              0x502000c8  0x007d0000    # clock divider 125
    Write Register              0x502000d8  0xa02b        # mov x, ~null

Prepare Channel
    Write Register              0x50000000  0x50200020    # READ_ADDR: RXF0
    Write Register              0x50000004  ${BUFFER}     # WRITE_ADDR
    Write Register              0x50000008  8             # TRANS_COUNT

Run Core
    [Documentation]             Starts the PIO, 75 us later the DMA, and copies the buffer after the next 20 us
    Write Register              0x20000000  0x3a016001    # str r1, [r0]; 1: subs r2, #1
    Write Register              0x20000004  0x60dcd1fd    # bne 1b; str r4, [r3, #12]
    Write Register              0x20000008  0xd1fd3d01    # 2: subs r5, #1; bne 2b
    Write Register              0x2000000c  0x211c68da    # ldr r2, [r3, #12]; movs r1, #28
    Write Register              0x20000010  0x507a5872    # 3: ldr r2, [r6, r1]; str r2, [r7, r1]
    Write Register              0x20000014  0xd5fb3904    # subs r1, #4; bpl 3b
    Write Register              0x20000018  0x0000e7fe    # 4: b 4b
    Execute Command             sysbus.cpu0 PerformanceInMips 125
    Execute Command             sysbus.cpu0 PC 0x20000000
    Execute Command             sysbus.cpu0 SP 0x20040000
    Execute Command             sysbus.cpu0 SetRegister 0 0x50200000
    Execute Command             sysbus.cpu0 SetRegister 1 1
    Execute Command             sysbus.cpu0 SetRegister 2 4687
    Execute Command             sysbus.cpu0 SetRegister 3 0x50000000
    # EN, words, INCR_WRITE, DREQ_PIO0_RX0
    Execute Command             sysbus.cpu0 SetRegister 4 0x00020029
    Execute Command             sysbus.cpu0 SetRegister 5 1250
    Execute Command             sysbus.cpu0 SetRegister 6 ${BUFFER}
    Execute Command             sysbus.cpu0 SetRegister 7 ${SNAPSHOT}
    Execute Command             sysbus.cpu0 IsHalted false
    # Renode starts the core in the second quantum
    Execute Command             emulation RunFor "0.0002"

Snapshot Should Be
    [Arguments]                 @{expected}
    FOR  ${index}  ${value}  IN ENUMERATE  @{expected}
        ${address}=                 Evaluate  ${SNAPSHOT} + 4 * ${index}
        ${word}=                    Execute Command  sysbus ReadDoubleWord ${address}
        Should Be Equal As Integers  ${word.strip()}  ${value}  Word ${index}
    END

Core Starts The DMA In The Middle Of A Quantum
    [Arguments]                 ${streams}
    Reset Emulation
    Create Machine              ${streams}
    Prepare Counter
    Prepare Channel
    Run Core
    # 0-3 waited in the FIFO, 4-7 were lost before the start of the DMA, 10 comes after the copy
    Snapshot Should Be          0xffffffff  0xfffffffe  0xfffffffd  0xfffffffc  0xfffffff7  0xfffffff6  0  0

*** Test Cases ***
Core Sees Only Words Moved After The Start And Before The Read
    [Template]                  Core Starts The DMA In The Middle Of A Quantum
    true
    false
