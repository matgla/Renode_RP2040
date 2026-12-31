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

${PAD_5}               0x40038018
${OUTOVER_BIT}         12
${OEOVER_BIT}          14
${GPIO_CTRL_5}         0x4002802c
${GPIO_CTRL_6}         0x40028034
${GPIO_OUT_BYTE_EXPECTED}  0xa5a5a5a5

# CRm of GPIO coprocessor instructions
${CP_OUT}              0
${CP_HI_OUT}           1
${CP_OE}               4
${CP_HI_OE}            5
${CP_IN}               8
${CP_HI_IN}            9

*** Keywords ***

Prepare SIO
    Execute Command    include @${CURDIR}/sio_rp2350_unit_tests.resc

Execute Coprocessor Instruction
    # Runs one 32-bit instruction on core 0, from SRAM. The emulation has to run,
    # RP2350Coprocessors uses hooks on executed addresses.
    # It is followed by a loop of nop and branch. After "b ." alone the core sleeps and
    # does not start again from a new PC.
    [Arguments]    ${first_halfword}    ${second_halfword}
    Execute Command    sysbus WriteWord 0x20001000 ${first_halfword}
    Execute Command    sysbus WriteWord 0x20001002 ${second_halfword}
    Execute Command    sysbus WriteWord 0x20001004 0xbf00
    Execute Command    sysbus WriteWord 0x20001006 0xe7fd
    Execute Command    cpu0 PC 0x20001000
    Execute Command    cpu0 IsHalted false
    Execute Command    emulation RunFor "0.0001"
    Execute Command    cpu0 IsHalted true
    # the core is in the loop, so the instruction did not fault
    ${pc}=    Execute Command    cpu0 PC
    Should Be True    int("${pc.strip()}", 0) in (0x20001004, 0x20001006)

Gpio Coprocessor Write
    # mcr p0, #opc1, r0, c0, crm. Opc1 is 0-3 for put, xor, set, clr of the register,
    # 5-7 for xor, set, clr of the pin with number in r0
    [Arguments]    ${opc1}    ${crm}    ${value}
    Execute Command    cpu0 SetRegister 0 ${value}
    ${first}=     Evaluate    hex(0xee00 | (${opc1} << 5))
    ${second}=    Evaluate    hex(0x0010 | ${crm})
    Execute Coprocessor Instruction    ${first}    ${second}

Gpio Coprocessor Bits Should Be
    # mrc p0, #0, r1, c0, crm
    [Arguments]    ${crm}    ${mask}    ${expected}
    Execute Command    cpu0 SetRegister 1 0xdeadbeef
    ${second}=    Evaluate    hex(0x1010 | ${crm})
    Execute Coprocessor Instruction    0xee10    ${second}
    ${value}=    Execute Command    cpu0 GetRegister 1
    ${bits}=    Evaluate    int("${value.strip()}", 0) & ${mask}
    Should Be Equal As Integers    ${bits}    ${expected}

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

B6 Any FIFO_ST Write Clears Flags
    Prepare SIO
    Any Fifo Status Write Clears Flags

B7 ROE Survives Successful Read
    Prepare SIO
    Roe Survives Successful Read

B7 WOF Survives Successful Write
    Prepare SIO
    Wof Survives Successful Write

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

B19 GPIO_HI_IN Does Not Read Back GPIO_HI_OUT
    [Tags]    B19
    Prepare SIO
    Hi In Is Constant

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

GPIO Coprocessor Accesses Low Bank
    Prepare SIO
    Select Pin Function    ${GPIO_CTRL_5}    5
    Gpio Coprocessor Write    2    ${CP_OE}    0x20
    Gpio Coprocessor Bits Should Be    ${CP_OE}    0xff    0x20
    SIO Register Bits Should Be    0    ${OE}    0xff    0x20
    # put, xor, set, clr of the register, then xor, clr, set of pin 5
    FOR    ${opc1}    ${value}    ${expected}    IN
    ...    0    0x20    0x20
    ...    1    0x20    0x00
    ...    2    0x20    0x20
    ...    3    0x20    0x00
    ...    5    5       0x20
    ...    7    5       0x00
    ...    6    5       0x20
        Gpio Coprocessor Write    ${opc1}    ${CP_OUT}    ${value}
        Gpio Coprocessor Bits Should Be    ${CP_OUT}    0xff    ${expected}
        Gpio Coprocessor Bits Should Be    ${CP_IN}    0xff    ${expected}
        SIO Register Bits Should Be    0    ${OUT}    0xff    ${expected}
    END
    Gpio Coprocessor Write    3    ${CP_OE}    0x20
    Gpio Coprocessor Bits Should Be    ${CP_OE}    0xff    0

GPIO Coprocessor Accesses High Bank
    # reserved bits 23:16 are masked (B20) and GPIO_HI_IN is constant (B19), as on the bus
    Prepare SIO
    FOR    ${crm}    ${offset}    IN
    ...    ${CP_HI_OUT}    ${HI_OUT}
    ...    ${CP_HI_OE}     ${HI_OE}
        FOR    ${opc1}    ${value}    ${expected}    IN
        ...    0    0xffffffff    0xff00ffff
        ...    1    0xffffffff    0x00000000
        ...    2    0xffffffff    0xff00ffff
        ...    3    0x00ff00ff    0xff00ff00
            Gpio Coprocessor Write    ${opc1}    ${crm}    ${value}
            Gpio Coprocessor Bits Should Be    ${crm}    0xffffffff    ${expected}
            SIO Register Should Be    0    ${offset}    ${expected}
            Gpio Coprocessor Bits Should Be    ${CP_HI_IN}    0xffffffff    0xc8000000
        END
    END

GPIO_OUT Repeated Put Drives Pin Again
    Prepare SIO
    Repeated Out Put Drives Pin Again

GPIO_OE Repeated Put Enables Output Again
    Prepare SIO
    Repeated Oe Put Enables Output Again

GPIO_OUT Put Signals OperationDone After All Pins Change
    Prepare SIO
    Operation Done Comes After All Pins Change

GPIO Coprocessor Keeps Writes Of Both Cores
    # Each core sets, reads, clears and reads its own pin in a loop. The coprocessor does
    # not go through the bus, so nothing but SIO orders the writes. R5 counts iterations,
    # R6 counts wrong reads.
    Prepare SIO
    # mcr p0,#2,r1,c0,c0; mrc p0,#0,r2,c0,c0; tst r2,r1; bne +2; adds r6,#1
    # mcr p0,#3,r1,c0,c0; mrc p0,#0,r2,c0,c0; tst r2,r1; beq +2; adds r6,#1
    # adds r5,#1; b to the first instruction
    @{program}=    Create List
    ...    0xee40    0x1010    0xee10    0x2010    0x420a    0xd100    0x3601
    ...    0xee60    0x1010    0xee10    0x2010    0x420a    0xd000    0x3601
    ...    0x3501    0xe7ef
    FOR    ${core}    IN    0    1
        ${address}=    Evaluate    0x20001000 + 0x1000 * ${core}
        ${pin_mask}=    Evaluate    0x20 << ${core}
        FOR    ${halfword}    IN    @{program}
            Execute Command    sysbus WriteWord ${address} ${halfword}
            ${address}=    Evaluate    ${address} + 2
        END
        Execute Command    cpu${core} SetRegister 1 ${pin_mask}
        Execute Command    cpu${core} SetRegister 5 0
        Execute Command    cpu${core} SetRegister 6 0
        ${pc}=    Evaluate    0x20001000 + 0x1000 * ${core}
        Execute Command    cpu${core} PC ${pc}
        Execute Command    cpu${core} IsHalted false
    END
    Execute Command    emulation RunFor "0.005"
    FOR    ${core}    IN    0    1
        ${iterations}=    Execute Command    cpu${core} GetRegister 5
        Should Be True    int("${iterations.strip()}", 0) > 10000
        ${lost}=    Execute Command    cpu${core} GetRegister 6
        Should Be Equal As Integers    ${lost.strip()}    0
    END

Selecting SIO Function Does Not Pulse High Pin
    Prepare SIO
    Selecting Sio Does Not Pulse High Pin

GPIO_OE Write Signals OperationDone Only When It Enables Pins
    Prepare SIO
    Operation Done Only When Oe Enables Pins

Reset Disables Outputs Of SIO Pins Only
    Prepare SIO
    Reset Disables Sio Outputs Only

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
