# PICO_SDK_PATH=... cmake -S . -B build -DPICO_BOARD=pico (or pico2)
# Q14 requires the SRAM entry in main_ram.c; this flash build leaves it unset.
cmake_minimum_required(VERSION 3.13)
include($ENV{PICO_SDK_PATH}/external/pico_sdk_import.cmake)
project(gpio_questions C CXX ASM)
pico_sdk_init()

add_executable(gpio_questions main_pico.c gpio_questions.c)
target_link_libraries(gpio_questions pico_stdlib)
pico_enable_stdio_usb(gpio_questions 1)
pico_enable_stdio_uart(gpio_questions 1)
pico_add_extra_outputs(gpio_questions)
