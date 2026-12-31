# PICO_SDK_PATH=... cmake -S . -B build -DPICO_BOARD=pico2 (or pico)
cmake_minimum_required(VERSION 3.13)
include($ENV{PICO_SDK_PATH}/external/pico_sdk_import.cmake)
project(clocks_questions C CXX ASM)
pico_sdk_init()

# By default it runs from SRAM: the program in the flash of the board is kept
option(IN_FLASH "Run from flash" OFF)

add_executable(clocks_questions main.c clocks_questions.c)
target_link_libraries(clocks_questions pico_stdlib hardware_clocks hardware_pll hardware_sync)
if(NOT IN_FLASH)
    pico_set_binary_type(clocks_questions no_flash)
endif()
pico_enable_stdio_usb(clocks_questions 1)
pico_enable_stdio_uart(clocks_questions 1)
pico_add_extra_outputs(clocks_questions)
