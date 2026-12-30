*** Comments ***
The platform with piosim has to work also without the native library: a warning is logged and the C# model is used.

*** Settings ***
Library         OperatingSystem
Resource        pio.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Teardown   Test Teardown
Test Timeout    60 seconds

*** Keywords ***
Create Machine With Library Directory
    [Arguments]                 ${directory}
    # Loads the peripherals and sets the default directory of the library
    Create PIO Machine
    Create Log Tester           1
    Execute Command             piosim_path path "${directory}"
    Execute Command             mach create "without_piosim"
    Execute Command             machine LoadPlatformDescription @${CURDIR}/../../../boards/raspberry_pico_piosim.repl
    Execute Command             sysbus.cpu0 IsHalted true
    Execute Command             sysbus.cpu1 IsHalted true

Write Register
    [Arguments]                 ${address}  ${value}
    Execute Command             sysbus WriteDoubleWord ${address} ${value}

Should Work As The C# Model
    Wait For Log Entry          PIO0: can't use piosim
    Wait For Log Entry          PIO1: can't use piosim
    ${native}=                  Execute Command  sysbus.pio0 IsNative
    Should Be Equal             ${native.strip()}  False
    Execute Command             sysbus.pio0 Frequency 1000000
    Write Register              0x50200048  0x8000        # push noblock
    Write Register              0x502000c8  0x00640000    # clock divider 100
    Write Register              0x502000cc  0x00000000    # wrap 0 -> 0
    Execute Command             sysbus.pio0 IsHalted true
    # SET alias
    Write Register              0x50202000  1
    Execute Command             emulation RunFor "0.001"
    FIFO Level Should Be        0
    Execute Command             sysbus.pio0 IsHalted false
    Execute Command             emulation RunFor "0.00025"
    FIFO Level Should Be        3
    Execute Command             machine Reset
    FIFO Level Should Be        0

FIFO Level Should Be
    [Arguments]                 ${expected}
    ${level}=                   Execute Command  sysbus ReadDoubleWord 0x5020000c
    ${level}=                   Evaluate  int("${level.strip()}", 16) >> 4 & 15
    Should Be Equal As Integers  ${level}  ${expected}

*** Test Cases ***
C# Model Is Used When The Library Is Missing
    Create Machine With Library Directory  ${CURDIR}/missing_directory
    Should Work As The C# Model

C# Model Is Used When The Library Can Not Be Loaded
    ${directory}=               Evaluate  tempfile.mkdtemp()  modules=tempfile
    FOR  ${name}  IN  libpiosim.so  libpiosim.dll  libpiosim.dylib
        Create File             ${directory}/${name}  not a library
    END
    Create Machine With Library Directory  ${directory}
    Should Work As The C# Model
    [Teardown]                  Run Keywords  Test Teardown  AND  Remove Directory  ${directory}  recursive=True

Library Is Used When It Works
    Create Machine With Library Directory  ${CURDIR}/../../../piosim
    ${native}=                  Execute Command  sysbus.pio0 IsNative
    Should Be Equal             ${native.strip()}  True
