# PICO_SDK_PATH=... cmake -S . -B build -DPICO_BOARD=pico2
cmake_minimum_required(VERSION 3.13)
include($ENV{PICO_SDK_PATH}/external/pico_sdk_import.cmake)
project(i2c_questions C CXX ASM)
pico_sdk_init()

add_executable(i2c_questions main_pico.c i2c_questions.c)
target_link_libraries(i2c_questions pico_stdlib)
pico_enable_stdio_usb(i2c_questions 1)
pico_enable_stdio_uart(i2c_questions 1)
pico_add_extra_outputs(i2c_questions)
