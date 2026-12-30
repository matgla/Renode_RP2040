*** Comments ***
piosim takes many words from a DMA channel at once and moves them to its FIFO by itself. The same transfers done one by one
have to give the same pin changes in the same cycles, the same data in the memory and the same registers.

*** Settings ***
Suite Setup     Setup
Suite Teardown  Teardown
Test Teardown   Test Teardown
Test Timeout    60 seconds
Test Template   Streams Work Like Single Transfers

*** Keywords ***
Run Transfers
    [Arguments]                 ${size}  ${ring}  ${streams}  ${time}
    Reset Emulation
    Execute Command             include @${CURDIR}/pio_edge_timing.resc
    Execute Command             include @${CURDIR}/pio_dma_streams.py
    Execute Command             emulation SetGlobalQuantum "0.00002"
    Execute Command             sysbus.piocpu0 Frequency 125000000
    Execute Command             emulation RunFor "0.0001"
    Execute Command             start_pio_dma ${size} ${ring} ${streams}
    Execute Command             emulation RunFor "${time}"
    ${result}=                  Execute Command  pio_dma_result
    RETURN                      ${result.strip()}

Streams Work Like Single Transfers
    [Arguments]                 ${size}  ${ring}  ${time}
    ${single}=                  Run Transfers  ${size}  ${ring}  0  ${time}
    ${streamed}=                Run Transfers  ${size}  ${ring}  1  ${time}
    Log                         ${single}
    Should Match Regexp         ${single}  drives [1-9][0-9]{2,} .* memory [1-9]
    Should Be Equal             ${streamed}  ${single}

*** Test Cases ***                      SIZE    RING    TIME
Words While They Are Sent               2       0       0.00004
Words Until The Transfers End           2       0       0.001
Words In A Ring                         2       6       0.001
Half Words In A Ring                    1       5       0.001
Half Words                              1       0       0.001
Bytes                                   0       0       0.001
Bytes In A Ring While They Are Sent     0       4       0.00004
