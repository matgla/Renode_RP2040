# PICO_SDK_PATH=... cmake -S . -B build -DPICO_BOARD=pico2
cmake_minimum_required(VERSION 3.13)
include($ENV{PICO_SDK_PATH}/external/pico_sdk_import.cmake)
project(pio_rp2350_questions C CXX ASM)
pico_sdk_init()

add_executable(pio_rp2350_questions main_pico.c pio_rp2350_questions.c)
target_link_libraries(pio_rp2350_questions pico_stdlib)
pico_enable_stdio_usb(pio_rp2350_questions 1)
pico_enable_stdio_uart(pio_rp2350_questions 1)
pico_add_extra_outputs(pio_rp2350_questions)
