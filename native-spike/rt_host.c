/* Host del port nativo: globals ABI, registro de lotes y call_arm con busqueda binaria */
#include "rt_host.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

_Thread_local uint64_t g_sp, g_tp;
_Thread_local uint64_t g_r1,g_r2,g_r3,g_r4,g_r5,g_r6,g_r7;
_Thread_local uint64_t g_v0l,g_v0h,g_v1l,g_v1h,g_v2l,g_v2h,g_v3l,g_v3h;
_Thread_local uint64_t g_val[8], g_vah[8];

uint64_t rt_get_sp(void) { return g_sp; }
void rt_set_sp(uint64_t v) { g_sp = v; }
uint64_t rt_get_tp(void) { return g_tp; }
void rt_set_tp(uint64_t v) { g_tp = v; }

extern uint8_t *g_mem;
extern uint64_t g_memSize, g_imageSize, g_tlsBase;
extern int rt_load(const char *path);
extern uint64_t ext_dispatch(uint64_t addr, uint64_t *r, uint64_t *vl, uint64_t *vh);

#define MAX_FUNCS 400000
typedef struct { uint64_t addr; arm_fn_t fn; } ArmReg;
static ArmReg g_regs[MAX_FUNCS];
static int g_regCount;
static int g_regDirty;

static int reg_cmp(const void *a, const void *b) {
    uint64_t x = ((const ArmReg *)a)->addr, y = ((const ArmReg *)b)->addr;
    return x < y ? -1 : (x > y ? 1 : 0);
}

void arm_register_batch(const uint64_t *addrs, arm_fn_t *fns, int n) {
    if (n <= 0) return;
    if (g_regCount + n > MAX_FUNCS) n = MAX_FUNCS - g_regCount;
    for (int i = 0; i < n; i++) {
        g_regs[g_regCount].addr = addrs[i];
        g_regs[g_regCount].fn = fns[i];
        g_regCount++;
    }
    g_regDirty = 1;
}

static void reg_finalize(void) {
    if (!g_regDirty) return;
    qsort(g_regs, (size_t)g_regCount, sizeof(ArmReg), reg_cmp);
    g_regDirty = 0;
}

static int arm_lookup(uint64_t a) {
    if (g_regDirty) reg_finalize();
    int lo = 0, hi = g_regCount - 1;
    while (lo <= hi) {
        int mid = lo + ((hi - lo) >> 1);
        uint64_t v = g_regs[mid].addr;
        if (v == a) return mid;
        if (v < a) lo = mid + 1; else hi = mid - 1;
    }
    return -1;
}

uint64_t call_arm(uint64_t addr,
    uint64_t a0, uint64_t a1, uint64_t a2, uint64_t a3, uint64_t a4, uint64_t a5, uint64_t a6, uint64_t a7, uint64_t a8,
    uint64_t vl0, uint64_t vh0, uint64_t vl1, uint64_t vh1, uint64_t vl2, uint64_t vh2, uint64_t vl3, uint64_t vh3,
    uint64_t vl4, uint64_t vh4, uint64_t vl5, uint64_t vh5, uint64_t vl6, uint64_t vh6, uint64_t vl7, uint64_t vh7) {
    uint64_t va_l[8] = {vl0, vl1, vl2, vl3, vl4, vl5, vl6, vl7};
    uint64_t va_h[8] = {vh0, vh1, vh2, vh3, vh4, vh5, vh6, vh7};
    for (int i = 0; i < 8; i++) { g_val[i] = va_l[i]; g_vah[i] = va_h[i]; }
    g_r1 = g_r2 = g_r3 = g_r4 = g_r5 = g_r6 = g_r7 = 0;
    g_v0l = g_v0h = g_v1l = g_v1h = g_v2l = g_v2h = g_v3l = g_v3h = 0;
    static int trace_calls = -1;
    if (trace_calls < 0) trace_calls = getenv("RT_CALL_TRACE") ? 1 : 0;
    if (trace_calls) fprintf(stderr, "CALL 0x%llx sp=0x%llx\n", (unsigned long long)addr, (unsigned long long)g_sp);
    int ai = arm_lookup(addr);
    if (ai >= 0) return g_regs[ai].fn(a0, a1, a2, a3, a4, a5, a6, a7, a8);
    uint64_t rr[9] = {a0, a1, a2, a3, a4, a5, a6, a7, a8};
    uint64_t ret = ext_dispatch(addr, rr, va_l, va_h);
    g_r1 = rr[1]; g_r2 = rr[2]; g_r3 = rr[3]; g_r4 = rr[4]; g_r5 = rr[5]; g_r6 = rr[6]; g_r7 = rr[7];
    g_v0l = va_l[0]; g_v0h = va_h[0]; g_v1l = va_l[1]; g_v1h = va_h[1];
    g_v2l = va_l[2]; g_v2h = va_h[2]; g_v3l = va_l[3]; g_v3h = va_h[3];
    return ret;
}

uint64_t rt_invoke(uint64_t addr, uint64_t a0, uint64_t a1, uint64_t a2, uint64_t a3, uint64_t a4, uint64_t a5, uint64_t a6, uint64_t a7) {
    return call_arm(addr, a0, a1, a2, a3, a4, a5, a6, a7, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
}

static uint8_t rbyte(uint64_t a) { return a < g_memSize ? g_mem[a] : 0; }

#ifndef RT_NO_MAIN
int main(int argc, char **argv) {
    if (argc < 3) { printf("uso: exe libUE4.so addr [a0..a7] [peek]\n"); return 1; }
    if (rt_load(argv[1]) != 0) { printf("fallo load\n"); return 2; }
    g_sp = g_memSize & ~15ull;
    g_tp = g_tlsBase;
    printf("registered=%d\n", g_regCount);
    uint64_t addr = strtoull(argv[2], 0, 16), a[8] = {0};
    for (int i = 0; i < 8 && i + 3 < argc; i++) a[i] = strtoull(argv[i + 3], 0, 16);
    uint64_t r = call_arm(addr, a[0], a[1], a[2], a[3], a[4], a[5], a[6], a[7], 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
    printf("ret=0x%llx\n", (unsigned long long)r);
    printf("sp=0x%llx\n", (unsigned long long)g_sp);
    printf("r1=0x%llx r2=0x%llx r3=0x%llx r4=0x%llx\n", (unsigned long long)g_r1, (unsigned long long)g_r2, (unsigned long long)g_r3, (unsigned long long)g_r4);
    if (argc > 11) {
        uint64_t pa = strtoull(argv[11], 0, 16), pv = 0;
        for (int i = 0; i < 8; i++) pv |= ((uint64_t)rbyte(pa + i)) << (8 * i);
        printf("peek=0x%llx\n", (unsigned long long)pv);
    }
    return 0;
}
#endif
