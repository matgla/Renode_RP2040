*** Settings ***

Resource        ${CURDIR}/../../../common.resource

Suite Setup     Setup
Suite Teardown  Teardown
Test Teardown   Test Teardown
Test Timeout    120 seconds

*** Test Cases ***
Run successfully 'dma_channel_irq' example
    [Documentation]             A channel sends 10000 words to a PIO at 10 clocks per bit, 25.6 ms. Its interrupt then starts it with the next word
    Execute Command             include @${CURDIR}/channel_irq.resc

    Execute Command             emulation RunFor "0.05"
    ${first}=                   Execute Command  sysbus ReadDoubleWord 0x50000000
    Execute Command             emulation RunFor "0.115"
    ${second}=                  Execute Command  sysbus ReadDoubleWord 0x50000000
    ${steps}=                   Evaluate  (int(${second.strip()}) - int(${first.strip()})) // 4
    # 4.5 periods
    Should Be True              4 <= ${steps} <= 5
