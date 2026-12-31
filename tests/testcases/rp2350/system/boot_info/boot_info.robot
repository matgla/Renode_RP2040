*** Settings ***

Suite Setup     Setup
Suite Teardown  Teardown
Test Teardown   Test Teardown
Test Timeout    60 seconds

*** Test Cases ***
Run successfully 'boot_info' example on RP2350
    # Only the bootrom fills this data, a start from flash leaves zeros
    Execute Command             include @${CURDIR}/boot_info.resc

    Create Terminal Tester      sysbus.uart0

    Wait For Line On Uart       boot_type: 0    timeout=1
    Wait For Line On Uart       normal    timeout=1
    Wait For Line On Uart       diagnostic_partition_index: -2    timeout=1
    Wait For Line On Uart       slot0    timeout=1
    Wait For Line On Uart       boot_diagnostics 0x0000500d:    timeout=1
    Wait For Line On Uart       valid block loop    timeout=1
    Wait For Line On Uart       valid image def    timeout=1
    Wait For Line On Uart       image launched    timeout=1
    Wait For Line On Uart       watchdog reboot 0 (0x0)    timeout=1
