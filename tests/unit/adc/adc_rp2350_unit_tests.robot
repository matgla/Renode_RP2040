*** Settings ***
Resource        adc_common.resource
Resource        ../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Setup      Prepare ADC
Test Teardown   Execute Command    Clear
Test Timeout    120 seconds

*** Variables ***
${SETUP}           adc_rp2350_unit_tests.resc
${ADC_BASE}        0x400a0000
${CLOCKS_BASE}     0x40010000
${XOSC_BASE}       0x40048000
${ADC_CTRL}        0x6c
${ADC_IRQ}         35
${DMA_BASE}        0x50000000
${DMA_DREQ}        48
${DMA_TREQ_SHIFT}  17

*** Test Cases ***

# The shared conversion, FIFO and DMA tests are enabled with the ADC model in step 5.
A15 Adc Is Present
    [Tags]    robot:skip-on-failure    A15
    Write ADC    ${ADC_CS}    ${ADC_EN}
    ADC Should Be    ${ADC_CS}    0x101
