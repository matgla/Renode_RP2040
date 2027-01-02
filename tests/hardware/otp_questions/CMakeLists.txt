# PICO_SDK_PATH=... cmake -S . -B build -DPICO_BOARD=pico2
cmake_minimum_required(VERSION 3.13)
include($ENV{PICO_SDK_PATH}/external/pico_sdk_import.cmake)
project(otp_questions C CXX ASM)
pico_sdk_init()

add_executable(otp_questions main_pico.c otp_questions.c)
target_link_libraries(otp_questions pico_stdlib)
pico_enable_stdio_usb(otp_questions 1)
pico_enable_stdio_uart(otp_questions 1)
pico_add_extra_outputs(otp_questions)
