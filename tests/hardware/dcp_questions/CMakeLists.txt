# PICO_SDK_PATH=... cmake -S . -B build -DPICO_BOARD=pico2
cmake_minimum_required(VERSION 3.13)
include($ENV{PICO_SDK_PATH}/external/pico_sdk_import.cmake)
project(dcp_questions C CXX ASM)
pico_sdk_init()

add_executable(dcp_questions main_pico.c dcp_questions.c dcp_access.c dcp_ops.S)
target_link_libraries(dcp_questions pico_stdlib hardware_dcp)
pico_enable_stdio_usb(dcp_questions 1)
pico_enable_stdio_uart(dcp_questions 1)
pico_add_extra_outputs(dcp_questions)
