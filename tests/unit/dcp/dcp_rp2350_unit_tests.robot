*** Settings ***

Documentation   Access to the double coprocessor of RP2350 from both cores and security states. All
...             expected values were measured on hardware with tests/hardware/dcp_questions.
...             The instructions are tested in RP2350DoubleCoprocessorTests.cs.
Resource        ../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Timeout    60 seconds

*** Variables ***

# Secure code and the handler of HardFault. The Non-secure code and stack are in one region of the SAU
${SECURE_CODE}         0x20000100
${HARD_FAULT}          0x20000200
${NONSECURE_CODE}      0x20001000
# mrrc2 pX, #0, r2, r3, c8 and mcrr pX, #0, r2, r3, c0: read and write the mantissa of X
${READ_P4}             0x2408fc53
${READ_P5}             0x2508fc53
${WRITE_P4}            0x2400ec43
${WRITE_P5}            0x2500ec43
${SECURE_VALUE}        0x44444444
${NONSECURE_VALUE}     0x55555555

*** Keywords ***

Prepare DCP
    # Different values in the instances of core 0
    Execute Command    Clear
    Execute Command    include @${CURDIR}/dcp_rp2350_unit_tests.resc
    # Vector of HardFault, "nop; b to the nop" as handler
    Execute Command    sysbus WriteDoubleWord 0x2000000c 0x20000201
    Execute Command    sysbus WriteDoubleWord ${HARD_FAULT} 0xe7fdbf00
    FOR    ${core}    IN    0    1
        Execute Command    cpu${core} VectorTableOffset 0x20000000
        Execute Command    cpu${core} CPACR 0xf00
    END
    Write Instance     0    ${WRITE_P4}    ${SECURE_VALUE}
    Write Instance     0    ${WRITE_P5}    ${NONSECURE_VALUE}

Run Instruction
    # Runs one instruction and returns whether it was executed without a fault
    [Arguments]    ${core}    ${instruction}    ${address}=${SECURE_CODE}
    ${loop}=           Evaluate    ${address} + 4
    Execute Command    sysbus WriteDoubleWord ${address} ${instruction}
    Execute Command    sysbus WriteDoubleWord ${loop} 0xe7fdbf00
    Execute Command    cpu${core} PC ${address}
    Execute Command    cpu${core} IsHalted false
    Execute Command    emulation RunFor "0.0001"
    Execute Command    cpu${core} IsHalted true
    ${pc}=             Execute Command    cpu${core} PC
    ${executed}=       Evaluate    int($pc.strip(), 0) in (${loop}, ${loop} + 2)
    ${faulted}=        Evaluate    int($pc.strip(), 0) in (${HARD_FAULT}, ${HARD_FAULT} + 2)
    Should Be True     ${executed} or ${faulted}    core ${core} is at ${pc}
    RETURN             ${executed}

Write Instance
    [Arguments]    ${core}    ${instruction}    ${value}
    Execute Command    cpu${core} SP 0x20000800
    Execute Command    cpu${core} SetRegister 2 ${value}
    Execute Command    cpu${core} SetRegister 3 0
    ${executed}=       Run Instruction    ${core}    ${instruction}
    Should Be True     ${executed}

Instruction Should Read
    # The expected value is FAULT for an instruction that is not allowed
    [Arguments]    ${core}    ${instruction}    ${expected}    ${address}=${SECURE_CODE}
    Execute Command    cpu${core} SetRegister 2 0xdddddddd
    ${executed}=       Run Instruction    ${core}    ${instruction}    ${address}
    IF    '${expected}' == 'FAULT'
        Should Not Be True    ${executed}    the instruction did not fault
    ELSE
        Should Be True        ${executed}    the instruction faulted
        ${value}=             Execute Command    cpu${core} GetRegister 2
        Should Be Equal As Integers    ${value.strip()}    ${expected}
    END

Secure Read
    [Arguments]    ${instruction}    ${cpacr}    ${unprivileged}    ${expected}
    Prepare DCP
    Execute Command    cpu0 CPACR ${cpacr}
    Execute Command    cpu0 Control ${unprivileged}
    Instruction Should Read    0    ${instruction}    ${expected}

Nonsecure Read
    [Arguments]    ${instruction}    ${nsacr}    ${cpacr_ns}    ${unprivileged}    ${expected}
    Prepare DCP
    # Region 0 of the SAU: 0x20001000-0x20001fff. Secure code has no access to the DCP
    Execute Command    sysbus WriteDoubleWord 0xe000edd8 0 sysbus.cpu0
    Execute Command    sysbus WriteDoubleWord 0xe000eddc 0x20001000 sysbus.cpu0
    Execute Command    sysbus WriteDoubleWord 0xe000ede0 0x20001fe1 sysbus.cpu0
    Execute Command    sysbus WriteDoubleWord 0xe000edd0 1 sysbus.cpu0
    Execute Command    sysbus WriteDoubleWord 0xe000ed8c ${nsacr} sysbus.cpu0
    Execute Command    sysbus WriteDoubleWord 0xe002ed88 ${cpacr_ns} sysbus.cpu0
    Execute Command    cpu0 CPACR 0
    Execute Command    cpu0 SecureState false
    Execute Command    cpu0 SP 0x20001f00
    Execute Command    cpu0 Control ${unprivileged}
    Instruction Should Read    0    ${instruction}    ${expected}    ${NONSECURE_CODE}

*** Test Cases ***

Secure Code Needs Access In CPACR
    [Template]    Secure Read
    # Instruction  CPACR    Unprivileged  Expected
    ${READ_P4}     0x300    0             ${SECURE_VALUE}
    ${READ_P4}     0x300    1             ${SECURE_VALUE}
    ${READ_P4}     0x100    0             ${SECURE_VALUE}
    ${READ_P4}     0x100    1             FAULT
    ${READ_P4}     0xc00    0             FAULT
    ${READ_P5}     0xc00    0             ${NONSECURE_VALUE}
    ${READ_P5}     0xc00    1             ${NONSECURE_VALUE}
    ${READ_P5}     0x400    0             ${NONSECURE_VALUE}
    ${READ_P5}     0x400    1             FAULT
    ${READ_P5}     0x300    0             FAULT

Nonsecure Code Needs Access In NSACR And CPACR_NS
    # p4 is the instance that Secure code sees as p5. p5 itself is never available
    [Template]    Nonsecure Read
    # Instruction  NSACR    CPACR_NS    Unprivileged  Expected
    ${READ_P4}     0x10     0x300       0             ${NONSECURE_VALUE}
    ${READ_P4}     0x10     0x300       1             ${NONSECURE_VALUE}
    ${READ_P4}     0x10     0x100       0             ${NONSECURE_VALUE}
    ${READ_P4}     0x10     0x100       1             FAULT
    ${READ_P4}     0x10     0xc00       0             FAULT
    ${READ_P4}     0x20     0xf00       0             FAULT
    ${READ_P5}     0x30     0xf00       0             FAULT

CPACR_NS Has No Field For P5
    Prepare DCP
    Execute Command    sysbus WriteDoubleWord 0xe002ed88 0xf00 sysbus.cpu0
    ${value}=          Execute Command    sysbus ReadDoubleWord 0xe002ed88 sysbus.cpu0
    Should Be Equal As Integers    ${value.strip()}    0x300

Cores Have Separate Instances
    Prepare DCP
    Execute Command    cpu1 SP 0x20000c00
    Instruction Should Read    1    ${READ_P4}    0
    Instruction Should Read    1    ${READ_P5}    0
    Write Instance             1    ${WRITE_P4}    0x66666666
    Write Instance             1    ${WRITE_P5}    0x77777777
    Instruction Should Read    0    ${READ_P4}    ${SECURE_VALUE}
    Instruction Should Read    0    ${READ_P5}    ${NONSECURE_VALUE}
    Instruction Should Read    1    ${READ_P4}    0x66666666
    Instruction Should Read    1    ${READ_P5}    0x77777777

Reset Of Core 1 Clears Its Instances Only
    Prepare DCP
    Write Instance             1    ${WRITE_P4}    0x66666666
    Write Instance             1    ${WRITE_P5}    0x77777777
    # PSM FRCE_OFF, PROC1
    Execute Command    sysbus WriteDoubleWord 0x4001a004 0x1000000
    Execute Command    sysbus WriteDoubleWord 0x4001b004 0x1000000
    # Core 1 waits for an event in the bootrom, which does not use the DCP
    # and lets the MPU forbid code in SRAM
    Execute Command    emulation RunFor "0.0005"
    Execute Command    cpu1 IsHalted true
    Execute Command    cpu1 SetEventFlag
    Execute Command    sysbus WriteDoubleWord 0xe000ed94 0 sysbus.cpu1
    Execute Command    cpu1 VectorTableOffset 0x20000000
    Execute Command    cpu1 CPACR 0xf00
    Execute Command    cpu1 SP 0x20000c00
    Instruction Should Read    1    ${READ_P4}    0
    Instruction Should Read    1    ${READ_P5}    0
    Instruction Should Read    0    ${READ_P4}    ${SECURE_VALUE}
    Instruction Should Read    0    ${READ_P5}    ${NONSECURE_VALUE}

Unknown Instructions Do Not Fault
    # CDP2 and MCRR2 do nothing, unknown MRRC2 and MRC return 0
    Prepare DCP
    FOR    ${instruction}    IN    0x0400fe00    0x2400fc43    0x04e0eef0
        Execute Command    cpu0 SetRegister 2 0x12345678
        ${executed}=       Run Instruction    0    ${instruction}
        Should Be True     ${executed}
        Instruction Should Read    0    ${READ_P4}    ${SECURE_VALUE}
    END
    Instruction Should Read    0    0x240ffc53    0
    Instruction Should Read    0    0x24ffee11    0
