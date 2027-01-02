/**
 * i2c_questions.h
 *
 * Copyright (c) 2027 OyasanBa2 (GitHub: oyasan2-ba2)
 *
 * Distributed under the terms of the MIT License.
 */

#pragma once

#include <stdint.h>

// Measures everything once and calls report for each value. drive_pins: also the times of SCL, I2C0 drives GPIO4 and 5 for them
void i2c_measure(void (*report)(const char *name, uint32_t value), uint32_t drive_pins);
