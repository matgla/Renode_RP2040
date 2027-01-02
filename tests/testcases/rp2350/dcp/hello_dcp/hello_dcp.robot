*** Settings ***

Resource        ${CURDIR}/../../../../common.resource

Suite Setup     Setup
Suite Teardown  Teardown
Test Teardown   Test Teardown
Test Timeout    90 seconds

*** Test Cases ***
Run successfully 'hello_dcp' example on RP2350
    Execute Command             include @${CURDIR}/hello_dcp.resc

    Create Terminal Tester      sysbus.uart0

    Wait For Line On Uart       Hello, DCP!    timeout=1
    Wait For Line On Uart       (1,2,3).(4,5,6)=32    timeout=1
    Wait For Line On Uart       (1+pow(2,-20),2,3).(1-pow(2,-20),5,6)=28.999999999999091    timeout=1
    Wait For Line On Uart       y[ 0]=0.307043    timeout=1
    Wait For Line On Uart       y[19]=-1.77818e-05    timeout=1
    Wait For Line On Uart       Radix-2 butterfly of (2+3j,5+7j)=(7+10j,-3-4j)    timeout=1
    Wait For Line On Uart       Radix-2 DIF butterfly of (2+3j,5+7j) with twiddle factor (1.5+2.5j)=(7+10j,5.5-13.5j)    timeout=1
    Wait For Line On Uart       Radix-2 DIT butterfly of (2+3j,5+7j) with twiddle factor (1.5+2.5j)=(-8+26j,12-20j)    timeout=1
    Wait For Line On Uart       Radix-4 butterfly of (2+3j,5+7j,11+17j,41+43j)=(59+70j,-33-30j,-45+22j,27-50j)    timeout=1
