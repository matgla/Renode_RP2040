/**
 * dcp_access.c
 *
 * Copyright (c) 2027 OyasanBa2 (GitHub: oyasan2-ba2)
 *
 * Distributed under the terms of the MIT License.
 */

#include "dcp_questions.h"

// Who can use the DCP: both cores, the Secure and the Non-secure state, CPACR and NSACR, and its state after a reset.
// An instruction that is refused gives a HardFault, which is recorded and skipped. Interrupts are off, and the results are
// reported at the end.

#define REG(address) (*(volatile uint32_t *)(address))
#define CPACR REG(0xe000ed88)
#define NSACR REG(0xe000ed8c)
#define CPACR_NS REG(0xe002ed88)
#define CFSR REG(0xe000ed28)
#define CFSR_NS REG(0xe002ed28)
#define HFSR REG(0xe000ed2c)
#define SFSR REG(0xe000ede4)
#define VTOR REG(0xe000ed08)
#define SAU_CTRL REG(0xe000edd0)
#define SAU_RNR REG(0xe000edd8)
#define SAU_RBAR REG(0xe000eddc)
#define SAU_RLAR REG(0xe000ede0)
#define FIFO_ST REG(0xd0000050)
#define FIFO_WR REG(0xd0000054)
#define FIFO_RD REG(0xd0000058)
#define PSM_FRCE_OFF 0x40018004
#define PSM_PROC1 (1u << 24)

extern void dcpq_save(uint32_t *words);
extern void dcpq_restore(const uint32_t *words);
extern void dcpq_save_p5(uint32_t *words);
extern void dcpq_restore_p5(const uint32_t *words);

enum
{
    ROWS = 64,
    PROBES = 3,
    STUB_WORDS = 8,
};

static struct
{
    const char *name;
    uint32_t index;
    uint32_t count;
    uint32_t words[12];
} rows[ROWS];
static uint32_t used;

// Code and data of the Non-secure state
static struct
{
    uint32_t code[PROBES][STUB_WORDS];
    uint32_t data[8];
    uint32_t stack[64];
} nonsecure __attribute__((aligned(32)));

static uint32_t vectors[2][16] __attribute__((aligned(128)));
static uint32_t core1_stack[512] __attribute__((aligned(8)));
static uint32_t core1_state[14];
static uint32_t core1_sums[8];
static volatile uint32_t core1_step;
static volatile uint32_t core1_task;
static volatile uint32_t trap[4];

// All encodings of each form of instruction for p4, with the registers r2 and r3
enum
{
    FORMS = 10,
    BITMAP_WORDS = 64,
};
static const struct
{
    const char *accepted;
    const char *changed;
    uint32_t instruction; // both halfwords, the first one in the high half
    uint32_t count;
} forms[FORMS] = {
    {"cdp", "cdp_changed", 0xee000400, 2048},     {"cdp2", "cdp2_changed", 0xfe000400, 2048},
    {"mcrr", "mcrr_changed", 0xec432400, 256},    {"mcrr2", "mcrr2_changed", 0xfc432400, 256},
    {"mrrc", "mrrc_changed", 0xec532400, 256},    {"mrrc2", "mrrc2_changed", 0xfc532400, 256},
    {"mcr", "mcr_changed", 0xee002410, 1024},     {"mcr2", "mcr2_changed", 0xfe002410, 1024},
    {"mrc", "mrc_changed", 0xee102410, 1024},     {"mrc2", "mrc2_changed", 0xfe102410, 1024},
};
static uint32_t bitmaps[FORMS][2][BITMAP_WORDS];
static uint32_t read_sums[FORMS];
static uint32_t stub[8];

static uint32_t *row(const char *name, uint32_t index, uint32_t count)
{
    rows[used].name = name;
    rows[used].index = index;
    rows[used].count = count;
    return rows[used++].words;
}

__attribute__((used)) static void dcpq_trapped(uint32_t *frame)
{
    uint16_t *pc = (uint16_t *)frame[6];
    if (*pc == 0xde00u)
    {
        // udf: back to the privileged mode
        frame[6] += 2;
        __asm volatile("msr control, %0\n isb" : : "r"(0));
    }
    else
    {
        trap[0] = CFSR;
        trap[1] = CFSR_NS;
        trap[2] = HFSR;
        trap[3] = SFSR;
        frame[6] += 4;
    }
    CFSR = CFSR;
    CFSR_NS = CFSR_NS;
    HFSR = HFSR;
    SFSR = SFSR;
}

// The frame is on the stack of the state that was running, all of them are main stacks
__attribute__((naked)) static void hard_fault(void)
{
    __asm volatile("tst lr, #0x40\n ite eq\n mrseq r0, msp_ns\n mrsne r0, msp\n push {r4, lr}\n bl dcpq_trapped\n pop {r4, pc}\n");
}

// r0: where the results go. Registers that are not written keep their value
#define PROBE(name, instruction) \
    __attribute__((naked, noipa, aligned(4))) static void name(__attribute__((unused)) uint32_t *data) \
    { \
        __asm volatile("ldrd r2, r3, [r0]\n" instruction "\n strd r2, r3, [r0]\n bx lr\n nop\n nop\n nop\n nop\n nop\n nop\n nop\n nop\n"); \
    }
PROBE(read_p4, "mrrc2 p4, #0, r2, r3, c8")
PROBE(read_p5, "mrrc2 p5, #0, r2, r3, c8")
PROBE(write_p4, "mcrr p4, #0, r2, r3, c0")

static void (*const probes[PROBES])(uint32_t *data) = {read_p4, read_p5, write_p4};

__attribute__((naked, noipa)) static void call_nonsecure(__attribute__((unused)) uint32_t *data, __attribute__((unused)) uint32_t code)
{
    __asm volatile("push {r4-r11, lr}\n bic r1, r1, #1\n blxns r1\n pop {r4-r11, pc}\n");
}

static void barrier(void)
{
    __asm volatile("dsb\n isb");
}

// Mantissas that tell the instances apart
static void fill(uint32_t p4, uint32_t p5)
{
    uint32_t words[6] = {p4, p4, p4, p4, p4, p4};
    CPACR |= 0xf00;
    barrier();
    dcpq_restore(words);
    for (uint32_t i = 0; i < 6; i++)
    {
        words[i] = p5;
    }
    dcpq_restore_p5(words);
}

static void run(uint32_t probe, uint32_t privileged, uint32_t is_nonsecure, uint32_t *value)
{
    uint32_t data[2];
    uint32_t *target = is_nonsecure ? nonsecure.data : data;
    target[0] = probe == 2 ? 0x22222222 : 0xdddddddd;
    target[1] = target[0];
    trap[0] = 0;
    trap[1] = 0;
    trap[2] = 0;
    trap[3] = 0;
    barrier();
    if (is_nonsecure)
    {
        __asm volatile("msr control_ns, %0\n isb" : : "r"(privileged ? 0 : 1));
        call_nonsecure(target, (uint32_t)nonsecure.code[probe]);
    }
    else if (privileged)
    {
        probes[probe](target);
    }
    else
    {
        __asm volatile("msr control, %0\n isb" : : "r"(1));
        probes[probe](target);
        __asm volatile("udf #0");
    }
    *value = target[0];
}

// For both reads: the value, CFSR and CFSR_NS. Then the mantissas of the instances after a write to p4
static void probe_all(const char *name, uint32_t index, uint32_t privileged, uint32_t is_nonsecure, uint32_t cpacr)
{
    uint32_t state[6];
    uint32_t *words = row(name, index, 11);
    fill(0x44444444, 0x55555555);
    CPACR = (CPACR & ~0xf00u) | cpacr << 8;
    barrier();
    for (uint32_t p = 0; p < PROBES; p++)
    {
        run(p, privileged, is_nonsecure, &words[3 * p]);
        words[3 * p + 1] = trap[0] | trap[3];
        words[3 * p + 2] = trap[1];
    }
    CPACR |= 0xf00;
    barrier();
    dcpq_save(state);
    words[9] = state[0];
    dcpq_save_p5(state);
    words[10] = state[0];
}

static void access(void)
{
    static const uint8_t levels[] = {0, 1, 3};
    for (uint32_t i = 0; i < 18; i++)
    {
        uint32_t cpacr = levels[i % 3] | levels[i / 3 % 3] << 2;
        probe_all("secure", (i / 9) << 4 | cpacr, i < 9, 0, cpacr);
    }

    for (uint32_t p = 0; p < PROBES; p++)
    {
        for (uint32_t i = 0; i < STUB_WORDS; i++)
        {
            nonsecure.code[p][i] = ((const uint32_t *)((uint32_t)probes[p] & ~1u))[i];
        }
    }
    SAU_RNR = 0;
    SAU_RBAR = (uint32_t)&nonsecure;
    SAU_RLAR = (((uint32_t)&nonsecure + sizeof(nonsecure) - 1) & ~0x1fu) | 1;
    SAU_CTRL |= 1;
    barrier();
    __asm volatile("msr msplim_ns, %0\n msr msp_ns, %1" : : "r"(0), "r"(&nonsecure.stack[64]));

    // NSACR, CPACR_NS, CPACR and the mode
    static const uint8_t cases[][4] = {
        {0x0, 0xf, 0xf, 1}, {0x1, 0xf, 0xf, 1}, {0x2, 0xf, 0xf, 1}, {0x3, 0xf, 0xf, 1}, {0x3, 0x0, 0xf, 1}, {0x3, 0x3, 0xf, 1},
        {0x3, 0xc, 0xf, 1}, {0x3, 0x5, 0xf, 1}, {0x3, 0x5, 0xf, 0}, {0x3, 0xf, 0xf, 0}, {0x3, 0xf, 0x0, 1}, {0x1, 0x3, 0x0, 1},
    };
    for (uint32_t i = 0; i < sizeof(cases) / sizeof(cases[0]); i++)
    {
        const uint8_t *c = cases[i];
        NSACR = (NSACR & ~0x30u) | 0x30;
        CPACR_NS = (CPACR_NS & ~0xf00u) | c[1] << 8;
        NSACR = (NSACR & ~0x30u) | c[0] << 4;
        barrier();
        probe_all("nonsecure", c[3] << 12 | c[2] << 8 | c[1] << 4 | c[0], c[3], 1, c[2]);
        row("cpacr_ns", i, 1)[0] = CPACR_NS & 0xf00;
    }
    SAU_RLAR = 0;
    barrier();
}

// Index: opc1, then CRm, then opc2 in the lowest bits. MCRR and MRRC have no opc2
static uint32_t encode(uint32_t form, uint32_t index)
{
    uint32_t instruction = forms[form].instruction;
    if (forms[form].count == 256)
    {
        return instruction | (index >> 4) << 4 | (index & 15);
    }
    return instruction | (index >> 7) << (forms[form].count == 2048 ? 20 : 21) | (index & 7) << 5 | (index >> 3 & 15);
}

static void try_instruction(uint32_t instruction, uint32_t *data)
{
    for (uint32_t i = 0; i < 8; i++)
    {
        stub[i] = ((const uint32_t *)((uint32_t)read_p4 & ~1u))[i];
    }
    // The second word of the function
    stub[1] = instruction >> 16 | instruction << 16;
    barrier();
    ((void (*)(uint32_t *))((uint32_t)stub | 1))(data);
}

static void sweep(void)
{
    static const uint32_t start[6] = {0x12345678, 0x0abcdef1, 0x9abcdef3, 0x0fedcba9, 0x81234567, 0x00003456};
    uint32_t before[6];
    uint32_t after[6];
    uint32_t data[2] = {0, 0};
    CPACR |= 0xf00;
    barrier();
    dcpq_restore(start);
    dcpq_save(before);
    // Renode knows an instruction that was written at run time only from the second time on
    try_instruction(encode(5, 8), data);
    for (uint32_t form = 0; form < FORMS; form++)
    {
        for (uint32_t i = 0; i < forms[form].count; i++)
        {
            uint32_t changed = 0;
            dcpq_restore(start);
            data[0] = 0x13579bdf;
            data[1] = 0x00122446;
            trap[0] = 0;
            try_instruction(encode(form, i), data);
            dcpq_save(after);
            for (uint32_t k = 0; k < 6; k++)
            {
                changed |= after[k] ^ before[k];
            }
            bitmaps[form][0][i / 32] |= (uint32_t)(trap[0] == 0) << i % 32;
            bitmaps[form][1][i / 32] |= (uint32_t)(changed != 0) << i % 32;
            read_sums[form] = (read_sums[form] ^ data[0]) * 0x01000193;
            read_sums[form] = (read_sums[form] ^ data[1]) * 0x01000193;
        }
    }
}

static void core1_report(const char *name, uint32_t index, const uint32_t *words, uint32_t count)
{
    // Only the two rows "checksum" are kept
    if (name[0] == 'c' && name[1] == 'h')
    {
        for (uint32_t i = 0; i < count; i++)
        {
            core1_sums[4 * index + i] = words[i];
        }
    }
}

// The first registers that are read have to be the ones of the reset
static void core1_main(void)
{
    __asm volatile("cpsid i");
    core1_state[0] = CPACR;
    core1_state[1] = NSACR;
    CPACR |= 0xf00;
    barrier();
    dcpq_save(&core1_state[2]);
    dcpq_save_p5(&core1_state[8]);
    fill(0x66666666, 0x77777777);
    core1_step = 1;
    while (core1_task == 0)
    {
    }
    dcp_measure(core1_report);
    core1_step = 2;
    while (1)
    {
    }
}

static void wait(uint32_t loops)
{
    for (volatile uint32_t i = 0; i < loops; i++)
    {
    }
}

// Resets core 1 and starts it with the protocol of the bootrom
static void start_core1(void)
{
    const uint32_t commands[] = {0, 0, 1, (uint32_t)vectors[1], (uint32_t)&core1_stack[512], (uint32_t)core1_main};
    core1_step = 0;
    core1_task = 0;
    REG(PSM_FRCE_OFF + 0x2000) = PSM_PROC1;
    while ((REG(PSM_FRCE_OFF) & PSM_PROC1) == 0)
    {
    }
    REG(PSM_FRCE_OFF + 0x3000) = PSM_PROC1;
    wait(20000);
    for (uint32_t i = 0; i < 6;)
    {
        if (commands[i] == 0)
        {
            while (FIFO_ST & 1)
            {
                (void)FIFO_RD;
            }
            __asm volatile("sev");
        }
        while ((FIFO_ST & 2) == 0)
        {
        }
        FIFO_WR = commands[i];
        __asm volatile("sev");
        while ((FIFO_ST & 1) == 0)
        {
        }
        i = FIFO_RD == commands[i] ? i + 1 : 0;
    }
    while (core1_step == 0)
    {
    }
}

static void both_cores(void)
{
    fill(0x44444444, 0x55555555);
    for (uint32_t i = 0; i < 2; i++)
    {
        uint32_t *words = row("core1_access", i, 2);
        start_core1();
        words[0] = core1_state[0];
        words[1] = core1_state[1];
        words = row("core1_state", i, 12);
        for (uint32_t k = 0; k < 12; k++)
        {
            words[k] = core1_state[k + 2];
        }
        // Core 1 has written all of its registers
        words = row("core0_state", i, 12);
        dcpq_save(words);
        dcpq_save_p5(&words[6]);
    }

    // All instructions on core 1, while core 0 uses its own instances
    uint32_t loops = 0;
    uint32_t errors = 0;
    core1_task = 1;
    while (core1_step != 2)
    {
        uint32_t words[6];
        uint32_t value = loops++ & 0x3ffff;
        fill(value, ~value);
        dcpq_save(words);
        errors += words[0] != value || words[3] != value;
        dcpq_save_p5(words);
        errors += words[0] != ~value || words[3] != ~value;
    }
    uint32_t *words = row("core1_checksum", 0, 8);
    for (uint32_t i = 0; i < 8; i++)
    {
        words[i] = core1_sums[i];
    }
    words = row("both_errors", 0, 2);
    words[0] = errors;
    words[1] = loops != 0;
    REG(PSM_FRCE_OFF + 0x2000) = PSM_PROC1;
    wait(100);
    REG(PSM_FRCE_OFF + 0x3000) = PSM_PROC1;
}

void dcp_measure_access(void (*report)(const char *name, uint32_t index, const uint32_t *words, uint32_t count))
{
    uint32_t primask;
    uint32_t *words;
    __asm volatile("mrs %0, primask\n cpsid i" : "=r"(primask));
    used = 0;
    for (uint32_t i = 0; i < FORMS * 2 * BITMAP_WORDS; i++)
    {
        ((uint32_t *)bitmaps)[i] = 0;
    }
    for (uint32_t i = 0; i < FORMS; i++)
    {
        read_sums[i] = 0x811c9dc5;
    }
    words = row("core0_access", 0, 2);
    words[0] = CPACR;
    words[1] = NSACR;
    CPACR |= 0xf00;
    barrier();
    words = row("core0_start", 0, 12);
    dcpq_save(words);
    dcpq_save_p5(&words[6]);

    uint32_t vtor = VTOR;
    uint32_t cpacr = CPACR;
    uint32_t nsacr = NSACR;
    uint32_t cpacr_ns = CPACR_NS;
    for (uint32_t i = 0; i < 16; i++)
    {
        vectors[0][i] = (uint32_t)hard_fault;
        vectors[1][i] = (uint32_t)hard_fault;
    }
    VTOR = (uint32_t)vectors[0];
    barrier();
    access();
    sweep();
    CPACR = cpacr;
    NSACR = nsacr;
    CPACR_NS = cpacr_ns;
    barrier();
    both_cores();
    VTOR = vtor;
    barrier();
    __asm volatile("msr primask, %0" : : "r"(primask));

    for (uint32_t i = 0; i < used; i++)
    {
        report(rows[i].name, rows[i].index, rows[i].words, rows[i].count);
    }
    for (uint32_t form = 0; form < FORMS; form++)
    {
        for (uint32_t i = 0; i < forms[form].count; i += 256)
        {
            report(forms[form].accepted, i, &bitmaps[form][0][i / 32], 8);
            report(forms[form].changed, i, &bitmaps[form][1][i / 32], 8);
        }
    }
    report("read_sums", 0, read_sums, FORMS);
}
