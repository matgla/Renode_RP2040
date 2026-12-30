*** Comments ***
Cores, PIO and DMA have their own locks and change the same pins from different threads. None of them may wait for another forever.

*** Settings ***
Resource        pio.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Teardown   Test Teardown
Test Timeout    60 seconds

*** Keywords ***
Write Register
    [Arguments]                 ${address}  ${value}
    Execute Command             sysbus WriteDoubleWord ${address} ${value}

Start Core
    [Arguments]                 ${core}  ${pc}  ${r0}  ${r1}
    Execute Command             sysbus.${core} PerformanceInMips 125
    Execute Command             sysbus.${core} PC ${pc}
    Execute Command             sysbus.${core} SP 0x20040000
    Execute Command             sysbus.${core} SetRegister 0 ${r0}
    Execute Command             sysbus.${core} SetRegister 1 ${r1}
    Execute Command             sysbus.${core} SetRegister 2 0x50000000
    Execute Command             sysbus.${core} IsHalted false

*** Test Cases ***
Cores PIO And DMA Use The Same Pins
    Create PIO Machine
    Write Register              0x40014004  5             # GPIO0: SIO, read by the PIO
    Write Register              0xd0000024  1
    Write Register              0x4001400c  6             # GPIO1: PIO0
    Write Register              0x50200048  0x4001        # in pins, 1
    Write Register              0x5020004c  0x8000        # push noblock
    Write Register              0x502000cc  0x00001000    # wrap 1 -> 0
    Write Register              0x502000f4  0x04000020    # SM1: one SET pin, GPIO1
    Write Register              0x502000f0  0xe081        # set pindirs, 1
    Write Register              0x50000000  0x50200020    # READ_ADDR: RXF0
    Write Register              0x50000004  0x20001000
    Write Register              0x50000008  0x7fffffff
    Write Register              0x20001000  0x5a5a5a5a
    Write Register              0x5000000c  0x00020009    # EN, words, DREQ_PIO0_RX0
    Write Register              0x50200000  1
    Write Register              0x20000000  0xe7fd61c1    # 1: str r1, [r0, #28]; b 1b
    Write Register              0x20000004  0x68d36001    # 2: str r1, [r0]; ldr r3, [r2, #12]
    Write Register              0x20000008  0x0000e7fc    # b 2b
    Start Core                  cpu0  0x20000000  0xd0000000  1             # GPIO_OUT_XOR
    Start Core                  cpu1  0x20000004  0x502000f0  0xe001        # SM1 set pins
    Execute Command             emulation RunFor "0.02"
    ${word}=                    Execute Command  sysbus ReadDoubleWord 0x20001000
    Should Not Be Equal As Integers  ${word.strip()}  0x5a5a5a5a
