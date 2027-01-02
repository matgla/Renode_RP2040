*** Settings ***
Resource        system_common.resource
Resource        ../../common.resource
Library         OperatingSystem
Suite Setup     Setup
Suite Teardown  Teardown
Test Setup      Prepare System
Test Teardown   Execute Command    Clear
Test Timeout    120 seconds

*** Variables ***
${SETUP}            system_rp2040_unit_tests.resc
${SYSCFG_BASE}      0x40004000
${PSM_BASE}         0x40010000
${PSM_PROC1}        16
${RESETS_BASE}      0x4000c000
${BUSCTRL_BASE}     0x40030000
${WATCHDOG_BASE}    0x40058000
${VREG_BASE}        0x40064000
${TBMAN_BASE}       0x4006c000
${BUSCTRL_BIT}      1
${SYSCFG_BIT}       18

${PERFCTR0}         0x8
${PERFSEL0}         0xc

# Events: 2 * port + 0 contested, 1 access
${APB_CONTESTED}    0x00
${APB_ACCESS}       0x01
${FASTPERI_ACCESS}  0x03
${SRAM5_ACCESS}     0x05
${SRAM4_ACCESS}     0x07
${SRAM3_ACCESS}     0x09
${SRAM0_ACCESS}     0x0f
${ROM_ACCESS}       0x13

# Channel 0 without a request, enabled
${DMA_WORDS}        0x001f8009
${DMA_INCREMENT}    0x001f8039

${HAD_POR}          0x00000100
${HAD_RUN}          0x00010000
${HAD_PSM_RESTART}  0x00100000
${RESTART_FLAG}     0x01000000

*** Test Cases ***
Chip Id Of RP2040
    [Documentation]    Stepping B2. The SDK checks that the manufacturer is 0x927
    Should Read    ${SYSINFO_BASE}    0x0    0x20002927

System Information Is Read Only
    Should Read    ${SYSINFO_BASE}    0x4    2
    Should Read    ${SYSINFO_BASE}    0x40    0xe0c912e8
    Write    ${SYSINFO_BASE}    0x0    0xffffffff
    Should Read    ${SYSINFO_BASE}    0x0    0x20002927

Platform Is ASIC
    Should Read    ${TBMAN_BASE}    0x0    1

Processor Halted Flag
    Halted Flags Should Follow The Cores    ${SYSCFG_BASE}    0x8    0x10000000

Debug Port Ids Are Stored
    Write    ${SYSCFG_BASE}    0x8    0x32ffffff
    Should Read    ${SYSCFG_BASE}    0x8    0x32000003

Memory Power Down Is Stored
    Write    ${SYSCFG_BASE}    0x18    0x20
    Should Read    ${SYSCFG_BASE}    0x18    0x20

System Configuration Registers
    Register Should Have Aliases And Replicate Narrow Writes    ${SYSCFG_BASE}    0x0    0xffffffff
    Register Should Have Aliases And Replicate Narrow Writes    ${SYSCFG_BASE}    0x4    0xffffffff
    Register Should Have Aliases And Replicate Narrow Writes    ${SYSCFG_BASE}    0xc    0x3fffffff
    Register Should Have Aliases And Replicate Narrow Writes    ${SYSCFG_BASE}    0x10    0x3f
    Register Should Have Aliases And Replicate Narrow Writes    ${SYSCFG_BASE}    0x18    0xff
    Should Read    ${SYSCFG_BASE}    0x14    0x66
    Write    ${SYSCFG_BASE}    0x14    0xffffffff
    # SWDO is read only
    Should Read    ${SYSCFG_BASE}    0x14    0xee

Reset Of System Configuration
    Write    ${SYSCFG_BASE}    0xc    0x5a5a
    Reset Block    ${SYSCFG_BIT}
    Write    ${SYSCFG_BASE}    0xc    0x5a5a
    Release Block    ${SYSCFG_BIT}
    Should Read    ${SYSCFG_BASE}    0xc    0

Reset Reason After Load
    Should Read    ${VREG_BASE}    0x8    ${HAD_POR}

Reset Reason After Machine Reset
    Execute Command    sysbus.vreg PressRun
    Execute Command    machine Reset
    Should Read    ${VREG_BASE}    0x8    ${HAD_POR}

Reset Reason After The Run Pin
    Write    ${SYSCFG_BASE}    0xc    0x5a5a
    Write    ${VREG_BASE}    0x0    0xf1
    Execute Command    sysbus.vreg PressRun
    Should Read    ${VREG_BASE}    0x8    ${HAD_RUN}
    Should Read    ${VREG_BASE}    0x0    0x10b1
    Execute Command    sysbus.resets ReleaseAll
    Should Read    ${SYSCFG_BASE}    0xc    0

Reset Reason After A Rescue Reset
    Execute Command    sysbus.vreg RescueReset
    Should Read    ${VREG_BASE}    0x8    ${{ hex(${HAD_PSM_RESTART} | ${RESTART_FLAG}) }}
    # Write one to clear, also by the aliases
    Write    ${VREG_BASE}    0x8    ${HAD_PSM_RESTART}
    Write Alias    ${VREG_BASE}    0x8    ${SET}    ${RESTART_FLAG}
    Should Read    ${VREG_BASE}    0x8    ${{ hex(${HAD_PSM_RESTART} | ${RESTART_FLAG}) }}
    Write Alias    ${VREG_BASE}    0x8    ${CLEAR}    ${RESTART_FLAG}
    Should Read    ${VREG_BASE}    0x8    ${HAD_PSM_RESTART}
    Execute Command    sysbus.vreg RescueReset
    Write    ${VREG_BASE}    0x8    ${RESTART_FLAG}
    Should Read    ${VREG_BASE}    0x8    ${HAD_PSM_RESTART}

Watchdog Keeps The Reset Reason
    Execute Command    sysbus.vreg PressRun
    Write    ${PSM_BASE}    0x8    0x0001fff3
    Write    ${WATCHDOG_BASE}    0x0    0x80000000
    Execute Command    emulation RunFor "0.00001"
    Should Read    ${WATCHDOG_BASE}    0x8    2
    Should Read    ${VREG_BASE}    0x8    ${HAD_RUN}

Voltage Is Stored
    [Documentation]    vreg_set_voltage of the SDK. ROK is 1 while the regulator works
    Should Read    ${VREG_BASE}    0x0    0x10b1
    Should Read    ${VREG_BASE}    0x4    0x91
    Write Alias    ${VREG_BASE}    0x0    ${XOR}    0x40
    Should Read    ${VREG_BASE}    0x0    0x10f1
    Write    ${VREG_BASE}    0x0    0xffffffff
    Should Read    ${VREG_BASE}    0x0    0xf3
    Write    ${VREG_BASE}    0x4    0xffffffff
    Should Read    ${VREG_BASE}    0x4    0xf1

Bus Priority Is Acknowledged
    Write    ${BUSCTRL_BASE}    ${BUS_PRIORITY}    0xffffffff
    Should Read    ${BUSCTRL_BASE}    ${BUS_PRIORITY}    0x1111
    Should Read    ${BUSCTRL_BASE}    ${BUS_ACK}    1

Bus Priority Has Aliases And Replicates Narrow Writes
    Register Should Have Aliases And Replicate Narrow Writes    ${BUSCTRL_BASE}    ${BUS_PRIORITY}    0x1111

Counter Of DMA Transfers To APB
    Should Read    ${BUSCTRL_BASE}    ${PERFSEL0}    0x1f
    Select Event    0    ${APB_ACCESS}
    Select Event    1    ${APB_CONTESTED}
    Select Event    2    ${SRAM5_ACCESS}
    Copy By DMA    0x20041000    ${SYSINFO_BASE}    64
    Counter Should Be    0    64
    Counter Should Be    1    0
    Counter Should Be    2    64
    Write    ${BUSCTRL_BASE}    ${PERFCTR0}    0x1234
    Counter Should Be    0    0

Counters Of Striped Memory
    Select Event    0    ${SRAM0_ACCESS}
    Select Event    1    ${SRAM3_ACCESS}
    Select Event    2    ${SRAM4_ACCESS}
    Copy By DMA    0x20001000    0x20040000    64    ${DMA_INCREMENT}
    Counter Should Be    0    16
    Counter Should Be    1    16
    Counter Should Be    2    64

Counters Of Core Accesses
    [Documentation]    There is no PERFCTR_EN, an event counts as soon as it is selected
    Select Event    0    0x1f
    Select Event    1    ${APB_ACCESS}
    Select Event    2    ${FASTPERI_ACCESS}
    Select Event    3    ${ROM_ACCESS}
    # r0 = PERFSEL0, r1 = SRAM5, r2 = 0x40000000, r3 = 0x50000000, r4 = SRAM5 accesses, r5 = 0
    Execute Command    cpu0 SetRegister 0 0x4003000c
    Execute Command    cpu0 SetRegister 1 0x20041000
    Execute Command    cpu0 SetRegister 2 0x40000000
    Execute Command    cpu0 SetRegister 3 0x50000000
    Execute Command    cpu0 SetRegister 4 ${SRAM5_ACCESS}
    Execute Command    cpu0 SetRegister 5 0
    # str r4, [r0]; ldr r6, [r1]; str r6, [r1]; ldrb r6, [r1, #1]; ldmia r1, {r6, r7}; ldr r6, [r2]; ldr r6, [r3]
    # ldr r6, [r3]; ldr r6, [r5]; b .
    Run On Core 0    0x680e6004    0x784e600e    0x6816c9c0    0x681e681e    0xe7fe682e
    Counter Should Be    0    5
    Counter Should Be    1    2
    Counter Should Be    2    2
    Counter Should Be    3    1

Core Accesses Are Counted On Request
    Core Should Be Counted Only When It Is Switched On

Startup Script Switches Counting Of Core Accesses
    Startup Script Should Switch Core Counting    initialize_raspberry_pico.resc

Reset Of Bus Control
    Write    ${BUSCTRL_BASE}    ${BUS_PRIORITY}    0x1111
    Select Event    0    ${SRAM5_ACCESS}
    Copy By DMA    0x20041000    0x20040000    64
    Counter Should Be    0    64
    Reset Block    ${BUSCTRL_BIT}
    Write    ${BUSCTRL_BASE}    ${BUS_PRIORITY}    0x1111
    Release Block    ${BUSCTRL_BIT}
    Should Read    ${BUSCTRL_BASE}    ${BUS_PRIORITY}    0
    Should Read    ${BUSCTRL_BASE}    ${PERFSEL0}    0x1f
    Counter Should Be    0    0

Machine Reset Clears The Blocks
    Write    ${SYSCFG_BASE}    0xc    0x5a5a
    Write    ${VREG_BASE}    0x0    0xf1
    Write    ${BUSCTRL_BASE}    ${BUS_PRIORITY}    0x1111
    Select Event    0    ${SRAM5_ACCESS}
    Copy By DMA    0x20041000    0x20040000    64
    Execute Command    machine Reset
    Execute Command    sysbus.resets ReleaseAll
    Should Read    ${SYSCFG_BASE}    0xc    0
    Should Read    ${VREG_BASE}    0x0    0x10b1
    Should Read    ${BUSCTRL_BASE}    ${BUS_PRIORITY}    0
    Should Read    ${BUSCTRL_BASE}    ${PERFSEL0}    0x1f
    Counter Should Be    0    0

Snapshot Keeps The Blocks
    ${snapshot}=    Set Variable    ${TEMPDIR}/system_rp2040.save
    Execute Command    sysbus.vreg RescueReset
    # The bootrom would clear the flag
    Execute Command    cpu0 IsHalted true
    Execute Command    cpu1 IsHalted true
    Execute Command    sysbus.resets ReleaseAll
    Write    ${SYSCFG_BASE}    0xc    0x5a5a
    Write    ${VREG_BASE}    0x0    0xf1
    Select Event    0    ${SRAM5_ACCESS}
    Copy By DMA    0x20041000    0x20040000    64
    Execute Command    Save @${snapshot}
    Execute Command    Clear
    Execute Command    Load @${snapshot}
    Execute Command    mach set 0
    Should Read    ${SYSCFG_BASE}    0xc    0x5a5a
    Should Read    ${VREG_BASE}    0x0    0x10f1
    Should Read    ${VREG_BASE}    0x8    ${{ hex(${HAD_PSM_RESTART} | ${RESTART_FLAG}) }}
    Counter Should Be    0    64
    Copy By DMA    0x20041000    0x20040000    64
    Counter Should Be    0    128
    [Teardown]    Run Keywords    Remove File    ${snapshot}    AND    Execute Command    Clear
