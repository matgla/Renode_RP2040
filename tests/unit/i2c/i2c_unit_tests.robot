*** Settings ***

Resource        ../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Timeout    120 seconds

*** Variables ***

${TEST_TIMEOUT}    30

${IC_CON}             0x00
${IC_TAR}             0x04
${IC_DATA_CMD}        0x10
${IC_INTR_STAT}       0x2C
${IC_INTR_MASK}       0x30
${IC_RAW_INTR_STAT}   0x34
${IC_RX_TL}           0x38
${IC_CLR_INTR}        0x40
${IC_CLR_TX_ABRT}     0x54
${IC_ENABLE}          0x6C
${IC_RXFLR}           0x78
${IC_TX_ABRT_SOURCE}  0x80

${RX_FULL}            0x004
${TX_ABRT}            0x040
${ALL_BITS}           0xFFFFFFFF

${WRITE_STOP}         0x200
${READ}               0x100

*** Keywords ***

Enable I2C0 With Device At 0x50
    Execute Command    include @${CURDIR}/i2c_unit_tests.resc
    Execute Command    machine LoadPlatformDescriptionFromString "eeprom: I2C.I2CEEPROM @ i2c0 0x50"
    Write I2C0 Register    ${IC_CON}       0x65
    Write I2C0 Register    ${IC_ENABLE}    1

Select I2C0 Target
    [Arguments]    ${address}
    Write I2C0 Register    ${IC_ENABLE}    0
    Write I2C0 Register    ${IC_TAR}       ${address}
    Write I2C0 Register    ${IC_ENABLE}    1

Write I2C0 Register
    [Arguments]    ${offset}    ${value}
    Execute Command    sysbus.i2c0 WriteDoubleWord ${offset} ${value}

Send I2C0 Command
    [Documentation]    Writes IC_DATA_CMD and lets the time of the transfer pass
    [Arguments]    ${command}
    Write I2C0 Register    ${IC_DATA_CMD}    ${command}
    Execute Command        emulation RunFor "0.0005"

Read I2C0 Register
    [Arguments]    ${offset}
    ${value}=    Execute Command    sysbus.i2c0 ReadDoubleWord ${offset}
    RETURN    ${value.strip()}

I2C0 Register Bits Should Be
    [Arguments]    ${offset}    ${mask}    ${expected}
    ${value}=    Read I2C0 Register    ${offset}
    ${bits}=    Evaluate    ${value} & ${mask}
    Should Be Equal As Integers    ${bits}    ${expected}

I2C0 IRQ Should Be
    [Arguments]    ${expected}
    ${state}=    Execute Command    sysbus.i2c0 IRQ IsSet
    Should Contain    ${state}    ${expected}

*** Test Cases ***

I2C Reset Values Correct
    [Documentation]    Verify I2C registers have correct reset values
    Execute Command             include @${CURDIR}/i2c_unit_tests.resc
    
    # IC_CON reset value: Master=1, Speed=2, Restart=1, SlaveDisable=1 -> 0x65
    ${ic_con}=     Execute Command    sysbus.i2c0 ReadDoubleWord 0x00
    Should Contain    ${ic_con}    65
    
    # IC_TAR reset value: 0x55
    ${ic_tar}=     Execute Command    sysbus.i2c0 ReadDoubleWord 0x04
    Should Contain    ${ic_tar}    55
    
    # IC_ENABLE reset value: 0x00
    ${ic_enable}=  Execute Command    sysbus.i2c0 ReadDoubleWord 0x6C
    Should Contain    ${ic_enable}    0

I2C Register Write Read
    [Documentation]    Verify registers can be written and read back
    Execute Command             include @${CURDIR}/i2c_unit_tests.resc
    
    # Write to IC_TAR
    Execute Command    sysbus.i2c0 WriteDoubleWord 0x04 0x17
    ${value}=          Execute Command    sysbus.i2c0 ReadDoubleWord 0x04
    Should Contain     ${value}    17
    
    # Write to IC_SAR
    Execute Command    sysbus.i2c0 WriteDoubleWord 0x08 0x3F
    ${value}=          Execute Command    sysbus.i2c0 ReadDoubleWord 0x08
    Should Contain     ${value}    3F

I2C Enable Disable
    [Documentation]    Verify I2C can be enabled and disabled
    Execute Command             include @${CURDIR}/i2c_unit_tests.resc
    
    # Configure: Master mode, Fast speed, Slave disable
    Execute Command    sysbus.i2c0 WriteDoubleWord 0x00 0x65
    
    # Enable I2C
    Execute Command    sysbus.i2c0 WriteDoubleWord 0x6C 0x01
    ${value}=          Execute Command    sysbus.i2c0 ReadDoubleWord 0x6C
    Should Contain     ${value}    1

I2C Status Register
    [Documentation]    Verify status register reflects FIFO state
    Execute Command             include @${CURDIR}/i2c_unit_tests.resc
    
    # Status: TFE=1 (TX FIFO empty), TFNF=1 (TX FIFO not full)
    ${status}=    Execute Command    sysbus.i2c0 ReadDoubleWord 0x70
    # Should have bits 1 and 2 set (0x06)
    Should Contain     ${status}    6

I2C Interrupt Mask Bit Set To One Lets The Interrupt Through
    [Documentation]    IC_INTR_MASK is active low: 0 masks the interrupt, 1 unmasks it. The raw status is not masked.
    Enable I2C0 With Device At 0x50
    I2C0 Register Bits Should Be    ${IC_INTR_MASK}    ${ALL_BITS}    0x8FF

    Write I2C0 Register             ${IC_INTR_MASK}    0
    Select I2C0 Target              0x51
    Send I2C0 Command               ${WRITE_STOP}
    I2C0 Register Bits Should Be    ${IC_RAW_INTR_STAT}    ${TX_ABRT}     ${TX_ABRT}
    I2C0 Register Bits Should Be    ${IC_INTR_STAT}        ${ALL_BITS}    0
    I2C0 IRQ Should Be              False

    # The IRQ line follows a mask change without any other bus activity
    Write I2C0 Register             ${IC_INTR_MASK}        ${TX_ABRT}
    I2C0 Register Bits Should Be    ${IC_INTR_STAT}        ${ALL_BITS}    ${TX_ABRT}
    I2C0 IRQ Should Be              True

    Write I2C0 Register             ${IC_INTR_MASK}        ${RX_FULL}
    I2C0 Register Bits Should Be    ${IC_INTR_STAT}        ${ALL_BITS}    0
    I2C0 IRQ Should Be              False

I2C RX_FULL Follows The RX FIFO Level
    [Documentation]    RX_FULL is set while the RX FIFO holds more than IC_RX_TL entries, and only then.
    Enable I2C0 With Device At 0x50
    Write I2C0 Register             ${IC_INTR_MASK}        ${RX_FULL}
    Select I2C0 Target              0x50
    I2C0 Register Bits Should Be    ${IC_RAW_INTR_STAT}    ${RX_FULL}     0

    Write I2C0 Register             ${IC_RX_TL}            2
    Send I2C0 Command               ${READ}
    Send I2C0 Command               ${READ}
    I2C0 Register Bits Should Be    ${IC_RAW_INTR_STAT}    ${RX_FULL}     0
    I2C0 IRQ Should Be              False

    Send I2C0 Command               0x300
    I2C0 Register Bits Should Be    ${IC_RXFLR}            ${ALL_BITS}    3
    I2C0 Register Bits Should Be    ${IC_RAW_INTR_STAT}    ${RX_FULL}     ${RX_FULL}
    I2C0 Register Bits Should Be    ${IC_INTR_STAT}        ${ALL_BITS}    ${RX_FULL}
    I2C0 IRQ Should Be              True

    # Only the hardware clears it: reading IC_CLR_INTR does not
    Read I2C0 Register              ${IC_CLR_INTR}
    I2C0 Register Bits Should Be    ${IC_RAW_INTR_STAT}    ${RX_FULL}     ${RX_FULL}
    I2C0 IRQ Should Be              True

    Read I2C0 Register              ${IC_DATA_CMD}
    I2C0 IRQ Should Be              False
    I2C0 Register Bits Should Be    ${IC_RAW_INTR_STAT}    ${RX_FULL}     0

    # Moving the threshold is enough to change it
    Write I2C0 Register             ${IC_RX_TL}            0
    I2C0 IRQ Should Be              True
    Write I2C0 Register             ${IC_RX_TL}            2
    I2C0 IRQ Should Be              False

I2C Disable Flushes The RX FIFO And Clears RX_FULL
    [Documentation]    With IC_ENABLE[0] = 0 the RX FIFO is flushed, so RX_FULL is cleared as well.
    Enable I2C0 With Device At 0x50
    Write I2C0 Register             ${IC_INTR_MASK}        ${RX_FULL}
    Select I2C0 Target              0x50
    Send I2C0 Command               0x300
    I2C0 IRQ Should Be              True

    Write I2C0 Register             ${IC_ENABLE}           0
    I2C0 IRQ Should Be              False
    I2C0 Register Bits Should Be    ${IC_RAW_INTR_STAT}    ${RX_FULL}     0
    I2C0 Register Bits Should Be    ${IC_RXFLR}            ${ALL_BITS}    0

I2C Address NACK Sets Only ABRT_7B_ADDR_NOACK
    [Documentation]    A 7-bit address without a device sets bit 0 of IC_TX_ABRT_SOURCE.
    ...                Reading IC_CLR_TX_ABRT or IC_CLR_INTR clears the source together with TX_ABRT.
    Enable I2C0 With Device At 0x50
    Select I2C0 Target              0x51
    FOR    ${clear}    IN    ${IC_CLR_TX_ABRT}    ${IC_CLR_INTR}
        FOR    ${command}    IN    ${WRITE_STOP}    0x300
            Send I2C0 Command               ${command}
            I2C0 Register Bits Should Be    ${IC_RAW_INTR_STAT}     ${TX_ABRT}     ${TX_ABRT}
            I2C0 Register Bits Should Be    ${IC_TX_ABRT_SOURCE}    ${ALL_BITS}    1
            Read I2C0 Register              ${clear}
            I2C0 Register Bits Should Be    ${IC_RAW_INTR_STAT}     ${TX_ABRT}     0
            I2C0 Register Bits Should Be    ${IC_TX_ABRT_SOURCE}    ${ALL_BITS}    0
        END
    END
