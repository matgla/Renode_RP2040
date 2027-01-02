/**
 * dcp_questions.h
 *
 * Copyright (c) 2027 OyasanBa2 (GitHub: oyasan2-ba2)
 *
 * Distributed under the terms of the MIT License.
 */

#pragma once

#include <stdint.h>

// Measures everything twice and calls report for each row of the first round. The second round reports only checksums
void dcp_measure(void (*report)(const char *name, uint32_t index, const uint32_t *words, uint32_t count));
