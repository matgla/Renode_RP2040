# PICO_SDK_PATH=... cmake -S . -B build -DPICO_BOARD=pico (or pico2)
cmake_minimum_required(VERSION 3.13)
include($ENV{PICO_SDK_PATH}/external/pico_sdk_import.cmake)
project(dma_questions C CXX ASM)
pico_sdk_init()

add_executable(dma_questions main_pico.c dma_questions.c)
target_link_libraries(dma_questions pico_stdlib)
pico_enable_stdio_usb(dma_questions 1)
pico_enable_stdio_uart(dma_questions 1)
pico_add_extra_outputs(dma_questions)
# Runs from SRAM, the program in the flash of the board is kept
pico_set_binary_type(dma_questions no_flash)
