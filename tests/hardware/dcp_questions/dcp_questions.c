/**
 * dcp_questions.c
 *
 * Copyright (c) 2027 OyasanBa2 (GitHub: oyasan2-ba2)
 *
 * Distributed under the terms of the MIT License.
 */

#include "dcp_questions.h"

// The datasheet names the instructions of the DCP, but leaves out their details. Each instruction runs here from known
// states of the coprocessor, and its whole state is read afterwards. The sequences of the SDK are measured as a whole, too.
// Interrupts have to be off, or must not use the coprocessor.

typedef void (*op_t)(uint32_t *words);
typedef void (*report_t)(const char *name, uint32_t index, const uint32_t *words, uint32_t count);

#define OPERATIONS(X) \
    X(INIT) X(ADD0) X(ADD1) X(SUB1) X(SQR0) X(NORM) X(NRDF) X(NRDD) X(NTDC) X(NRDC)
#define WRITES(X) \
    X(WXMD) X(WYMD) X(WEFD) X(WXUP) X(WYUP) X(WXYU) X(WXMS) X(WXMO) X(WXDD) X(WXDQ) X(WXUC) X(WXIC) X(WXDC) X(WXFC) X(WXFM) X(WXFD) X(WXFQ)
#define READS(X) \
    X(RXVD) X(RCMP) X(RDFA) X(RDFS) X(RDFM) X(RDFD) X(RDFQ) X(RDFG) X(RDIC) X(RDUC) X(RXMD) X(RYMD) X(REFD) X(RXYH) X(RYMR) X(RXMQ) \
    X(RDDA) X(RDDS) X(RDDM) X(RDDD) X(RDDQ) X(RDDG) X(flags) X(class_flags)
#define PEEKS(X) \
    X(PXVD) X(PCMP) X(PDFA) X(PDFS) X(PDFM) X(PDFD) X(PDFQ) X(PDFG) X(PDIC) X(PDUC) X(PXMD) X(PYMD) X(PEFD) X(PXYH) X(PYMR) X(PXMQ) \
    X(PDDA) X(PDDS) X(PDDM) X(PDDD) X(PDDQ) X(PDDG) X(PXMS_0) X(PXMS_4)
#define SHIFTS(X) \
    X(RXMS_0) X(RXMS_1) X(RXMS_2) X(RXMS_3) X(RXMS_4) X(RXMS_5) X(RXMS_6) X(RXMS_7) \
    X(RXMS_8) X(RXMS_9) X(RXMS_10) X(RXMS_11) X(RXMS_12) X(RXMS_13) X(RXMS_14) X(RXMS_15) \
    X(RYMS_0) X(RYMS_1) X(RYMS_2) X(RYMS_3) X(RYMS_4) X(RYMS_5) X(RYMS_6) X(RYMS_7) \
    X(RYMS_8) X(RYMS_9) X(RYMS_10) X(RYMS_11) X(RYMS_12) X(RYMS_13) X(RYMS_14) X(RYMS_15)
#define DOUBLE_BINARY(X) \
    X(dadd) X(dsub) X(dmul) X(ddiv) X(ddiv_fast) X(dcmp)
#define SINGLE_BINARY(X) \
    X(fadd) X(fsub) X(fmul) X(fxprod) X(fdiv) X(fdiv_fast) X(fcmp)
#define DOUBLE_UNARY(X) \
    X(dsqrt) X(dsqrt_fast) X(dclassify) X(double2float) X(double2int) X(double2uint) X(double2int_r) X(double2uint_r)
#define SINGLE_UNARY(X) \
    X(fsqrt) X(fsqrt_fast) X(fclassify) X(float2double) X(float2int) X(float2uint) X(float2int_r) X(float2uint_r)
#define INTEGER_UNARY(X) \
    X(int2double) X(uint2double) X(int2float) X(uint2float)
#define EVERYTHING(X) \
    OPERATIONS(X) WRITES(X) READS(X) PEEKS(X) SHIFTS(X) DOUBLE_BINARY(X) SINGLE_BINARY(X) DOUBLE_UNARY(X) SINGLE_UNARY(X) INTEGER_UNARY(X)

#define DECLARE(name) extern void dcpq_##name(uint32_t *words);
EVERYTHING(DECLARE)
DECLARE(save)
DECLARE(restore)
DECLARE(save_p5)
DECLARE(restore_p5)

struct entry
{
    const char *name;
    op_t run;
};
#define ENTRY(name) {#name, dcpq_##name},
#define COUNT(table) (sizeof(table) / sizeof((table)[0]))

static const struct entry operations[] = {OPERATIONS(ENTRY)};
static const struct entry writes[] = {WRITES(ENTRY)};
static const struct entry reads[] = {READS(ENTRY)};
static const struct entry peeks[] = {PEEKS(ENTRY)};
static const struct entry shifts[] = {SHIFTS(ENTRY)};
static const struct entry double_binary[] = {DOUBLE_BINARY(ENTRY)};
static const struct entry single_binary[] = {SINGLE_BINARY(ENTRY)};
static const struct entry double_unary[] = {DOUBLE_UNARY(ENTRY)};
static const struct entry single_unary[] = {SINGLE_UNARY(ENTRY)};
static const struct entry integer_unary[] = {INTEGER_UNARY(ENTRY)};

// high word, low word
static const uint32_t doubles[][2] = {
    {0x00000000, 0x00000000}, {0x80000000, 0x00000000}, // 0, -0
    {0x3ff00000, 0x00000000}, {0xbff00000, 0x00000000}, // 1, -1
    {0x3ff00000, 0x00000001}, {0x3fefffff, 0xffffffff}, // the neighbours of 1
    {0x3ca00000, 0x00000000}, {0x3ca00000, 0x00000001}, // 2^-53 and a bit more, half of the last place of 1
    {0x00100000, 0x00000000}, {0x000fffff, 0xffffffff}, // smallest normal, largest denormal
    {0x00000000, 0x00000001}, {0x80080000, 0x00000000}, // smallest denormal, a negative denormal
    {0x7fefffff, 0xffffffff}, {0xffefffff, 0xffffffff}, // largest, lowest
    {0x7ff00000, 0x00000000}, {0xfff00000, 0x00000000}, // infinities
    {0x7ff80000, 0x00000000}, {0x7ff00000, 0x00000001}, // quiet and signalling NaN
    {0xffffffff, 0xffffffff}, {0x3fd55555, 0x55555555}, // another NaN, 1/3
    {0x40080000, 0x00000000}, {0x1ff00000, 0x00000000}, // 3, 2^-512
    {0x5fe00000, 0x00000000}, {0x20000000, 0x00000000}, // 2^511, 2^-511
};
static const uint32_t singles[] = {
    0x00000000, 0x80000000, 0x3f800000, 0xbf800000, 0x3f800001, 0x3f7fffff, 0x33800000, 0x33800001, 0x00800000, 0x007fffff, 0x00000001, 0x80400000,
    0x7f7fffff, 0xff7fffff, 0x7f800000, 0xff800000, 0x7fc00000, 0x7f800001, 0xffffffff, 0x3eaaaaab, 0x40400000, 0x1f800000, 0x5f000000, 0x20000000,
};
// Around the limits and the ties of the conversions to integers
static const uint32_t integers[][2] = {
    {0x3fdfffff, 0xffffffff}, {0x3fe00000, 0x00000000}, {0x3fe00000, 0x00000001}, {0x3ff80000, 0x00000000}, {0x40040000, 0x00000000},
    {0xbfe00000, 0x00000000}, {0xbff80000, 0x00000000}, {0xc0040000, 0x00000000}, {0x41dfffff, 0xffc00000}, {0x41dfffff, 0xffdfffff},
    {0x41dfffff, 0xffe00000}, {0x41e00000, 0x00000000}, {0xc1e00000, 0x00000000}, {0xc1e00000, 0x00100000}, {0xc1e00000, 0x00200000},
    {0xc1e00000, 0x00300000}, {0x41efffff, 0xffe00000}, {0x41efffff, 0xffefffff}, {0x41efffff, 0xfff00000}, {0x41f00000, 0x00000000},
    {0x42000000, 0x00000000}, {0x43400000, 0x00000000}, {0xc2000000, 0x00000000}, {0x3ff3c0ca, 0x428c59fb},
};

struct context
{
    report_t report;
    uint32_t quiet;
    uint32_t checksum;
    uint32_t random;
};

static uint32_t next(struct context *c)
{
    uint32_t x = c->random;
    x ^= x << 13;
    x ^= x >> 17;
    x ^= x << 5;
    c->random = x;
    return x;
}

static uint32_t mix(uint32_t checksum, uint32_t word)
{
    checksum ^= word;
    checksum *= 0x01000193u;
    return checksum ^ (checksum >> 15);
}

static void row(struct context *c, const char *name, uint32_t index, const uint32_t *words, uint32_t count)
{
    for (uint32_t i = 0; i < count; i++)
    {
        c->checksum = mix(c->checksum, words[i]);
    }
    if (c->quiet == 0u)
    {
        c->report(name, index, words, count);
    }
}

// Mantissas with long runs of equal bits round and carry more often than random ones
static uint32_t runs(struct context *c)
{
    uint32_t value = next(c);
    uint32_t shift = next(c) & 31u;
    switch (next(c) & 3u)
    {
    case 0:
        return value;
    case 1:
        return value << shift;
    case 2:
        return ~(~value << shift);
    default:
        return 0u - ((value & 1u) << shift);
    }
}

// Two doubles as low and high words, often with close exponents
static void draw_doubles(struct context *c, uint32_t *w)
{
    uint32_t exponent = next(c) & 0x7ffu;
    uint32_t kind = next(c) & 7u;
    w[0] = runs(c);
    w[1] = (runs(c) & 0x800fffffu) | exponent << 20;
    w[2] = runs(c);
    w[3] = runs(c);
    if (kind >= 2u)
    {
        exponent = (exponent + (next(c) & 127u) - 64u) & 0x7ffu;
        w[3] = (w[3] & 0x800fffffu) | exponent << 20;
    }
    if (kind >= 6u)
    {
        // Near 1, so products and quotients stay in the range
        w[1] = (w[1] & 0x803fffffu) | 0x3fc00000u;
        w[3] = (w[3] & 0x803fffffu) | 0x3fc00000u;
    }
}

// Two singles in the words 0 and 2
static void draw_singles(struct context *c, uint32_t *w)
{
    uint32_t exponent = next(c) & 0xffu;
    uint32_t kind = next(c) & 7u;
    w[0] = (runs(c) & 0x807fffffu) | exponent << 23;
    w[1] = 0;
    w[2] = runs(c);
    w[3] = 0;
    if (kind >= 2u)
    {
        exponent = (exponent + (next(c) & 63u) - 32u) & 0xffu;
        w[2] = (w[2] & 0x807fffffu) | exponent << 23;
    }
    if (kind >= 6u)
    {
        w[0] = (w[0] & 0x81ffffffu) | 0x3e000000u;
        w[2] = (w[2] & 0x81ffffffu) | 0x3e000000u;
    }
}

enum
{
    STATE_KINDS = 6,
    STATES = 72,
};

// State number n, and the two words that an instruction writes
static void prepare(struct context *c, uint32_t n, uint32_t *state, uint32_t *operand)
{
    uint32_t w[4];
    uint32_t kind = n % STATE_KINDS;
    uint32_t pair = n / STATE_KINDS;

    c->random = 0x9e3779b9u * (n + 1u);
    (void)next(c);
    draw_doubles(c, w);
    if (pair < 6u)
    {
        uint32_t k = next(c) % COUNT(doubles);
        w[1] = doubles[k][0];
        w[0] = doubles[k][1];
    }
    if (pair < 3u)
    {
        uint32_t k = next(c) % COUNT(doubles);
        w[3] = doubles[k][0];
        w[2] = doubles[k][1];
    }
    dcpq_INIT(w);
    if (kind == 0u)
    {
        for (uint32_t i = 0; i < 6u; i++)
        {
            state[i] = next(c);
        }
        dcpq_restore(state);
    }
    else
    {
        dcpq_WXUP(&w[0]);
        dcpq_WYUP(&w[2]);
        if (kind >= 2u)
        {
            dcpq_ADD0(w);
        }
        if (kind == 3u || kind == 5u)
        {
            dcpq_ADD1(w);
        }
        if (kind == 4u)
        {
            dcpq_SUB1(w);
        }
        if (kind == 5u)
        {
            dcpq_NRDD(w);
        }
    }
    dcpq_save(state);

    // Words that are a double, two singles or integers
    if ((pair & 1u) != 0u)
    {
        operand[0] = next(c);
        operand[1] = next(c);
    }
    else
    {
        draw_doubles(c, w);
        operand[0] = w[0];
        operand[1] = w[1];
    }
    if (pair >= 9u)
    {
        operand[0] = singles[next(c) % COUNT(singles)];
        operand[1] = singles[next(c) % COUNT(singles)];
    }
}

static void each_state(struct context *c, const struct entry *table, uint32_t entries, uint32_t step)
{
    for (uint32_t e = 0; e < entries; e++)
    {
        for (uint32_t n = 0; n < STATES; n += step)
        {
            // state, then the words read or written
            uint32_t w[8];
            prepare(c, n, w, &w[6]);
            dcpq_restore(w);
            table[e].run(&w[6]);
            dcpq_save(w);
            row(c, table[e].name, n, w, 8);
        }
    }
}

static void instructions(struct context *c)
{
    for (uint32_t n = 0; n < STATES; n++)
    {
        uint32_t w[8];
        prepare(c, n, w, &w[6]);
        row(c, "state", n, w, 8);
    }
    each_state(c, operations, COUNT(operations), 1);
    each_state(c, writes, COUNT(writes), 1);
    each_state(c, reads, COUNT(reads), 1);
    each_state(c, peeks, COUNT(peeks), 23);
    each_state(c, shifts, COUNT(shifts), 11);
}

// Which bits of the state exist, and the two instances
static void registers(struct context *c)
{
    for (uint32_t i = 0; i < 2u; i++)
    {
        uint32_t w[12];
        for (uint32_t k = 0; k < 6u; k++)
        {
            w[k] = 0u - i;
            w[k + 6u] = 0x11111111u * (k + 1u);
        }
        dcpq_restore(w);
        dcpq_restore_p5(&w[6]);
        dcpq_save(w);
        row(c, "bits_p4", i, w, 6);
        dcpq_save_p5(&w[6]);
        row(c, "bits_p5", i, &w[6], 6);
    }
}

// The approximations of 1/y and 1/sqrt(x) for all values of the highest bits
static void tables(struct context *c)
{
    uint32_t w[8];
    uint32_t m[2];
    uint32_t zero[6] = {0, 0, 0, 0, 0, 0};

    for (uint32_t t = 0; t < 2u; t++)
    {
        for (uint32_t i = 0; i < 1024u; i++)
        {
            dcpq_restore(zero);
            m[0] = 0;
            m[1] = i << 22;
            if (t == 0u)
            {
                dcpq_WYMD(m);
                dcpq_RYMR(m);
            }
            else
            {
                dcpq_WXMD(m);
                dcpq_RXMQ(m);
            }
            w[i & 7u] = m[0];
            if ((i & 7u) == 7u)
            {
                row(c, (t == 0u) ? "recip" : "rsqrt", i - 7u, w, 8);
            }
        }
    }
}

static void results(struct context *c, const struct entry *e, uint32_t cases, void (*operands)(uint32_t n, uint32_t *w))
{
    uint32_t out[8];
    uint32_t used = 0;
    uint32_t first = 0;
    for (uint32_t n = 0; n < cases; n++)
    {
        uint32_t w[4];
        operands(n, w);
        e->run(w);
        out[used++] = w[0];
        out[used++] = w[1];
        if (used == 8u || n + 1u == cases)
        {
            row(c, e->name, first, out, used);
            first = n + 1u;
            used = 0;
        }
    }
}

static void double_pair(uint32_t n, uint32_t *w)
{
    uint32_t x = n / COUNT(doubles);
    uint32_t y = n % COUNT(doubles);
    w[0] = doubles[x][1];
    w[1] = doubles[x][0];
    w[2] = doubles[y][1];
    w[3] = doubles[y][0];
}

static void single_pair(uint32_t n, uint32_t *w)
{
    w[0] = singles[n / COUNT(singles)];
    w[1] = 0;
    w[2] = singles[n % COUNT(singles)];
    w[3] = 0;
}

static void one_double(uint32_t n, uint32_t *w)
{
    const uint32_t *d = (n < COUNT(doubles)) ? doubles[n] : integers[n - COUNT(doubles)];
    w[0] = d[1];
    w[1] = d[0];
    w[2] = 0;
    w[3] = 0;
}

// The singles, then the same limits as for doubles without the bits that do not fit
static void one_single(uint32_t n, uint32_t *w)
{
    w[1] = 0;
    w[2] = 0;
    w[3] = 0;
    if (n < COUNT(singles))
    {
        w[0] = singles[n];
    }
    else
    {
        const uint32_t *d = integers[n - COUNT(singles)];
        w[0] = (d[0] & 0x80000000u) | ((((d[0] >> 20) & 0x7ffu) - 896u) << 23) | (d[0] & 0xfffffu) << 3 | d[1] >> 29;
    }
}

static void one_integer(uint32_t n, uint32_t *w)
{
    static const uint32_t values[] = {0, 1, 2, 0x7fffffff, 0x80000000, 0x80000001, 0xffffffff, 0xfffffffe, 0x00ffffff, 0x01000001, 0x01000002, 0x01000003,
                                      0x7fffffc0, 0x7fffffbf, 0xffffff80, 0xffffff7f};
    w[0] = values[n];
    w[1] = 0;
    w[2] = 0;
    w[3] = 0;
}

// Checksums of many random operands, eight blocks in a row
static void random_operands(struct context *c, const struct entry *e, uint32_t kind, uint32_t rows)
{
    for (uint32_t r = 0; r < rows; r++)
    {
        uint32_t sums[8];
        for (uint32_t b = 0; b < 8u; b++)
        {
            sums[b] = 0x811c9dc5u;
            c->random = 0x9e3779b9u * (r * 8u + b + 1u);
            for (uint32_t n = 0; n < 128u; n++)
            {
                uint32_t w[4];
                if (kind == 0u)
                {
                    draw_doubles(c, w);
                }
                else if (kind == 1u)
                {
                    draw_singles(c, w);
                }
                else
                {
                    w[0] = runs(c);
                    w[1] = 0;
                    w[2] = 0;
                    w[3] = 0;
                }
                e->run(w);
                sums[b] = mix(mix(sums[b], w[0]), w[1]);
            }
        }
        row(c, e->name, 0x1000u + r, sums, 8);
    }
    if (c->quiet != 0u)
    {
        c->report("again", 0, &c->checksum, 1);
    }
}

static void sequences(struct context *c)
{
    enum
    {
        ROWS = 8
    };
    for (uint32_t e = 0; e < COUNT(double_binary); e++)
    {
        results(c, &double_binary[e], COUNT(doubles) * COUNT(doubles), double_pair);
        random_operands(c, &double_binary[e], 0, ROWS);
    }
    for (uint32_t e = 0; e < COUNT(single_binary); e++)
    {
        results(c, &single_binary[e], COUNT(singles) * COUNT(singles), single_pair);
        random_operands(c, &single_binary[e], 1, ROWS);
    }
    for (uint32_t e = 0; e < COUNT(double_unary); e++)
    {
        results(c, &double_unary[e], COUNT(doubles) + COUNT(integers), one_double);
        random_operands(c, &double_unary[e], 0, ROWS);
    }
    for (uint32_t e = 0; e < COUNT(single_unary); e++)
    {
        results(c, &single_unary[e], COUNT(singles) + COUNT(integers), one_single);
        random_operands(c, &single_unary[e], 1, ROWS);
    }
    for (uint32_t e = 0; e < COUNT(integer_unary); e++)
    {
        results(c, &integer_unary[e], 16, one_integer);
        random_operands(c, &integer_unary[e], 2, ROWS);
    }
}

void dcp_measure(report_t report)
{
    *(volatile uint32_t *)0xe000ed88u |= 0xf00u; // CPACR: p4 and p5
    __asm volatile("dsb\n isb");
    for (uint32_t round = 0; round < 2u; round++)
    {
        struct context c = {report, round, 0x811c9dc5u, 1u};
        uint32_t sums[4];
        registers(&c);
        sums[0] = c.checksum;
        instructions(&c);
        sums[1] = c.checksum;
        tables(&c);
        sums[2] = c.checksum;
        sequences(&c);
        sums[3] = c.checksum;
        report("checksum", round, sums, 4);
    }
}
