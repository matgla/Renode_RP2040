*** Settings ***
Resource        system_common.resource
Resource        ../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Setup      Prepare System
Test Teardown   Execute Command    Clear
Test Timeout    120 seconds

*** Variables ***
${SETUP}            system_rp2350_unit_tests.resc
${SYSCFG_BASE}      0x40008000
${PSM_BASE}         0x40018000
${PSM_PROC1}        24
${RESETS_BASE}      0x40020000
${BUSCTRL_BASE}     0x40068000
${TBMAN_BASE}       0x40160000
${BUSCTRL_BIT}      1
${SYSCFG_BIT}       20
${SYSINFO_BIT}      21

${PERFCTR_EN}       0x8
${PERFCTR0}         0xc
${PERFSEL0}         0x10

# Events: 4 * port + 0 stall upstream, 1 stall downstream, 2 contested, 3 access
${APB_UPSTREAM}     0x08
${APB_DOWNSTREAM}   0x09
${APB_CONTESTED}    0x0a
${APB_ACCESS}       0x0b
${SRAM9_ACCESS}     0x13
${SRAM8_ACCESS}     0x17
${SRAM4_ACCESS}     0x27
${SRAM0_ACCESS}     0x37
${XIP1_ACCESS}      0x3b
${XIP0_ACCESS}      0x3f
${ROM_ACCESS}       0x43
${SIO0_ACCESS}      0x07
${FASTPERI_ACCESS}  0x0f

# Channel 0 without a request, enabled
${DMA_WORDS}        0x007e0009
${DMA_BYTES}        0x007e0001
${DMA_INCREMENT}    0x007e0059

*** Test Cases ***
Chip Id Of RP2350
    [Documentation]    Stepping A4, the one of the bootrom: REVISION 3 (datasheet, C.3). The value of A2 was measured (Q1)
    Should Read    ${SYSINFO_BASE}    0x0    0x30004927

Package Of A Pico 2
    [Documentation]    QFN-60. 0 was measured on RP2350B
    Should Read    ${SYSINFO_BASE}    0x4    1

System Information Is Read Only
    Should Read    ${SYSINFO_BASE}    0x8    0
    Should Read    ${SYSINFO_BASE}    0x14    0x5a09d5a2
    Write    ${SYSINFO_BASE}    0x0    0xffffffff
    Write Alias    ${SYSINFO_BASE}    0x4    ${XOR}    0xffffffff
    Should Read    ${SYSINFO_BASE}    0x0    0x30004927
    Should Read    ${SYSINFO_BASE}    0x4    1

Chip Id Is Readable In Reset
    Reset Block    ${SYSINFO_BIT}
    Should Read    ${SYSINFO_BASE}    0x0    0x30004927

Platform Is ASIC
    Should Read    ${TBMAN_BASE}    0x0    1
    Write    ${TBMAN_BASE}    0x0    0xffffffff
    Should Read    ${TBMAN_BASE}    0x0    1

Processor Halted Flag
    Halted Flags Should Follow The Cores    ${SYSCFG_BASE}    0x0

Memory Power Down Is Stored
    Write    ${SYSCFG_BASE}    0x10    0x200
    Should Read    ${SYSCFG_BASE}    0x10    0x200
    Write    ${SYSCFG_BASE}    0x10    0xffffffff
    Should Read    ${SYSCFG_BASE}    0x10    0x1fff

Values Of System Configuration After Reset
    FOR    ${offset}    ${value}    IN    0x4    0    0x8    0    0xc    0x6    0x10    0    0x14    0
        Should Read    ${SYSCFG_BASE}    ${offset}    ${value}
    END

System Configuration Registers
    Register Should Have Aliases And Replicate Narrow Writes    ${SYSCFG_BASE}    0x4    0xffffffff
    Register Should Have Aliases And Replicate Narrow Writes    ${SYSCFG_BASE}    0x8    0xff00ffff
    Register Should Have Aliases And Replicate Narrow Writes    ${SYSCFG_BASE}    0x10    0x1fff
    Register Should Have Aliases And Replicate Narrow Writes    ${SYSCFG_BASE}    0x14    0xff
    Write    ${SYSCFG_BASE}    0xc    0xffffffff
    # SWDO is read only
    Should Read    ${SYSCFG_BASE}    0xc    0xe

Reset Of System Configuration
    Write    ${SYSCFG_BASE}    0x4    0x5a5a
    Write    ${SYSCFG_BASE}    0xc    0
    Reset Block    ${SYSCFG_BIT}
    Should Read    ${SYSCFG_BASE}    0x4    0
    Should Read    ${SYSCFG_BASE}    0xc    0x6
    Write    ${SYSCFG_BASE}    0x4    0x5a5a
    Write Alias    ${SYSCFG_BASE}    0x4    ${SET}    0x5a5a
    Release Block    ${SYSCFG_BIT}
    Should Read    ${SYSCFG_BASE}    0x4    0

Bus Priority Is Acknowledged
    Should Read    ${BUSCTRL_BASE}    ${BUS_ACK}    1
    Write    ${BUSCTRL_BASE}    ${BUS_PRIORITY}    0xffffffff
    Should Read    ${BUSCTRL_BASE}    ${BUS_PRIORITY}    0x1111
    Should Read    ${BUSCTRL_BASE}    ${BUS_ACK}    1

Bus Priority Has Aliases And Replicates Narrow Writes
    ${address}=    Address    ${BUSCTRL_BASE}    1
    Execute Command    sysbus WriteByte ${address} 0x11
    Should Read    ${BUSCTRL_BASE}    ${BUS_PRIORITY}    0x1111
    Write Alias    ${BUSCTRL_BASE}    ${BUS_PRIORITY}    ${XOR}    0x101
    Should Read    ${BUSCTRL_BASE}    ${BUS_PRIORITY}    0x1010
    Write Alias    ${BUSCTRL_BASE}    ${BUS_PRIORITY}    ${CLEAR}    0x1000
    Should Read    ${BUSCTRL_BASE}    ${BUS_PRIORITY}    0x10

Counter Registers After Reset
    Should Read    ${BUSCTRL_BASE}    ${PERFCTR_EN}    0
    FOR    ${n}    IN RANGE    4
        Should Read    ${BUSCTRL_BASE}    ${{ hex(0x10 + 8 * ${n}) }}    0x1f
        Counter Should Be    ${n}    0
    END
    Write    ${BUSCTRL_BASE}    ${PERFSEL0}    0xffffffff
    Should Read    ${BUSCTRL_BASE}    ${PERFSEL0}    0x7f
    Write    ${BUSCTRL_BASE}    ${PERFCTR_EN}    0xffffffff
    Should Read    ${BUSCTRL_BASE}    ${PERFCTR_EN}    1

Counter Of DMA Transfers To APB
    [Documentation]    The writes of the monitor are not accesses of a core and are not counted. Stalls: 3 cycles of a write, 2 of a read (Q6)
    Select Event    0    ${APB_UPSTREAM}
    Select Event    1    ${APB_DOWNSTREAM}
    Select Event    2    ${APB_CONTESTED}
    Select Event    3    ${APB_ACCESS}
    Write    ${BUSCTRL_BASE}    ${PERFCTR_EN}    1
    Copy By DMA    0x20081000    ${SYSINFO_BASE}    64
    Counter Should Be    0    192
    Counter Should Be    1    192
    Counter Should Be    2    0
    Counter Should Be    3    64
    Copy By DMA    ${SYSINFO_BASE}    0x20081000    64
    Counter Should Be    0    320
    Counter Should Be    1    320
    Counter Should Be    3    128

Counters Of DMA Transfers Between Memories
    Select Event    0    ${SRAM9_ACCESS}
    Select Event    1    ${SRAM8_ACCESS}
    Select Event    2    ${SRAM4_ACCESS}
    Select Event    3    ${SRAM0_ACCESS}
    Write    ${BUSCTRL_BASE}    ${PERFCTR_EN}    1
    Copy By DMA    0x20081000    0x20080000    64
    Copy By DMA    0x20081000    0x20080000    64    ${DMA_BYTES}
    Counter Should Be    0    128
    Counter Should Be    1    128
    # Words are striped over four banks
    Copy By DMA    0x20001000    0x20041000    64    ${DMA_INCREMENT}
    Counter Should Be    2    16
    Counter Should Be    3    16

Counters Can Be Stopped And Cleared
    Select Event    0    ${SRAM9_ACCESS}
    Copy By DMA    0x20081000    0x20080000    64
    Counter Should Be    0    0
    Write    ${BUSCTRL_BASE}    ${PERFCTR_EN}    1
    Copy By DMA    0x20081000    0x20080000    64
    Write    ${BUSCTRL_BASE}    ${PERFCTR_EN}    0
    Copy By DMA    0x20081000    0x20080000    64
    Counter Should Be    0    64
    Write    ${BUSCTRL_BASE}    ${PERFSEL0}    ${SRAM8_ACCESS}
    Counter Should Be    0    64
    Write    ${BUSCTRL_BASE}    ${PERFCTR0}    0x1234
    Counter Should Be    0    0

Counters Of Core Accesses
    [Documentation]    The write that disables the counters is the last access that they count (Q6)
    Select Event    0    ${SRAM9_ACCESS}
    Select Event    1    ${APB_ACCESS}
    Select Event    2    ${SIO0_ACCESS}
    Select Event    3    ${ROM_ACCESS}
    # r0 = PERFCTR_EN, r1 = SRAM9, r2 = 0x40000000, r3 = 0xd0000000, r4 = 1, r5 = 0
    Execute Command    cpu0 SetRegister 0 0x40068008
    Execute Command    cpu0 SetRegister 1 0x20081000
    Execute Command    cpu0 SetRegister 2 0x40000000
    Execute Command    cpu0 SetRegister 3 0xd0000000
    Execute Command    cpu0 SetRegister 4 1
    Execute Command    cpu0 SetRegister 5 0
    # str r4, [r0]; ldr r6, [r1]; str r6, [r1]; ldrb r6, [r1, #1]; ldmia r1, {r6, r7}; ldr r6, [r2]; ldr r6, [r3]
    # ldr r6, [r3]; ldr r6, [r5]; str r5, [r0]; ldr r6, [r1]; b .
    Run On Core 0    0x680e6004    0x784e600e    0x6816c9c0    0x681e681e    0x6005682e    0xe7fe680e
    Counter Should Be    0    5
    Counter Should Be    1    2
    Counter Should Be    2    2
    Counter Should Be    3    1

Counter Saturates
    [Documentation]    2^24 real transfers take too long, so the counter gets most of them at once
    Select Event    0    ${SRAM9_ACCESS}
    Write    ${BUSCTRL_BASE}    ${PERFCTR_EN}    1
    Execute Command    sysbus.busctrl OnTransfers 0x20081000 0 0x20080000 0 0xffffe0
    Counter Should Be    0    0xffffe0
    Copy By DMA    0x20081000    0x20080000    64
    Counter Should Be    0    0xffffff
    Copy By DMA    0x20081000    0x20080000    64
    Counter Should Be    0    0xffffff

Core Accesses Are Counted On Request
    Write    ${BUSCTRL_BASE}    ${PERFCTR_EN}    1
    Core Should Be Counted Only When It Is Switched On

Startup Script Switches Counting Of Core Accesses
    Startup Script Should Switch Core Counting    initialize_raspberry_pico2.resc

Reset Of Bus Control
    Write    ${BUSCTRL_BASE}    ${BUS_PRIORITY}    0x1111
    Select Event    0    ${SRAM9_ACCESS}
    Write    ${BUSCTRL_BASE}    ${PERFCTR_EN}    1
    Copy By DMA    0x20081000    0x20080000    64
    Counter Should Be    0    64
    Reset Block    ${BUSCTRL_BIT}
    Should Read    ${BUSCTRL_BASE}    ${BUS_PRIORITY}    0
    Should Read    ${BUSCTRL_BASE}    ${PERFSEL0}    0x1f
    Write    ${BUSCTRL_BASE}    ${BUS_PRIORITY}    0x1111
    Write    ${BUSCTRL_BASE}    ${PERFCTR_EN}    1
    Write    ${BUSCTRL_BASE}    ${PERFSEL0}    ${SRAM9_ACCESS}
    Release Block    ${BUSCTRL_BIT}
    Copy By DMA    0x20081000    0x20080000    64
    Should Read    ${BUSCTRL_BASE}    ${BUS_PRIORITY}    0
    Should Read    ${BUSCTRL_BASE}    ${PERFCTR_EN}    0
    Should Read    ${BUSCTRL_BASE}    ${PERFSEL0}    0x1f
    Counter Should Be    0    0
    Should Read    ${BUSCTRL_BASE}    ${BUS_ACK}    1

Machine Reset Clears The Blocks
    Write    ${SYSCFG_BASE}    0x4    0x5a5a
    Write    ${BUSCTRL_BASE}    ${BUS_PRIORITY}    0x1111
    Write    ${BUSCTRL_BASE}    ${PERFCTR_EN}    1
    Execute Command    machine Reset
    Execute Command    sysbus.resets ReleaseAll
    Should Read    ${SYSCFG_BASE}    0x4    0
    Should Read    ${BUSCTRL_BASE}    ${BUS_PRIORITY}    0
    Should Read    ${BUSCTRL_BASE}    ${PERFCTR_EN}    0
    Should Read    ${SYSINFO_BASE}    0x0    0x30004927

Snapshot Keeps The Counters
    Write    ${SYSCFG_BASE}    0x4    0x5a5a
    Select Event    0    ${SRAM9_ACCESS}
    Write    ${BUSCTRL_BASE}    ${PERFCTR_EN}    1
    Copy By DMA    0x20081000    0x20080000    64
    ${snapshot}=    Set Variable    ${TEMPDIR}/system_rp2350.save
    Execute Command    Save @${snapshot}
    Execute Command    Clear
    Execute Command    Load @${snapshot}
    Execute Command    mach set 0
    Should Read    ${SYSCFG_BASE}    0x4    0x5a5a
    Counter Should Be    0    64
    Copy By DMA    0x20081000    0x20080000    64
    Counter Should Be    0    128
