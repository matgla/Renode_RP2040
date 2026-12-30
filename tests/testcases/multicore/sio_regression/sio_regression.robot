*** Settings ***

Suite Setup     Setup
Suite Teardown  Teardown
Test Teardown   Test Teardown
Test Timeout    90 seconds

*** Test Cases ***
Run successfully 'sio_regression' example
    Execute Command             include @${CURDIR}/sio_regression.resc

    Create Terminal Tester      sysbus.uart0

    Wait For Line On Uart       Hello, sio_regression!    timeout=4
    Wait For Line On Uart       sio_regression spinlock same-core second try: PASS    timeout=4
    Wait For Line On Uart       sio_regression spinlock held by core 0: PASS    timeout=4
    Wait For Line On Uart       sio_regression spinlock other-core write releases: PASS    timeout=4
    Wait For Line On Uart       sio_regression spinlock reacquire after release: PASS    timeout=4
    Wait For Line On Uart       sio_regression fifo depth 8: PASS    timeout=4
    Wait For Line On Uart       sio_regression fifo full without overflow: PASS    timeout=4
    Wait For Line On Uart       sio_regression fifo wof only on writer: PASS    timeout=4
    Wait For Line On Uart       sio_regression fifo wof not cleared by reader: PASS    timeout=4
    Wait For Line On Uart       sio_regression fifo flags kept by zero write: PASS    timeout=4
    Wait For Line On Uart       sio_regression fifo flags kept by next transfer: PASS    timeout=4
    Wait For Line On Uart       sio_regression fifo flags cleared by one: PASS    timeout=4
    Wait For Line On Uart       sio_regression fifo irq once per message: PASS    timeout=4
    Wait For Line On Uart       sio_regression division signed dividend unsigned divisor: PASS    timeout=4
    Wait For Line On Uart       sio_regression division unsigned dividend signed divisor: PASS    timeout=4
    Wait For Line On Uart       sio_regression division sdivisor sets dirty: PASS    timeout=4
    Wait For Line On Uart       sio_regression done    timeout=4
