/**
 * pio_rp2350_questions.h
 *
 * Copyright (c) 2027 OyasanBa2 (GitHub: oyasan2-ba2)
 *
 * Distributed under the terms of the MIT License.
 */

#pragma once

#include <stdint.h>

// Measures everything once and calls report for each value
void pio_rp2350_measure(void (*report)(const char *name, uint32_t value));
