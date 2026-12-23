#include <stdint.h>
#include <stdio.h>
#include <string.h>
#include "rt_host.h"

extern int rt_load(const char *path);
extern uint64_t g_memSize, g_tlsBase;
extern uint8_t *g_mem;
extern uint64_t ext_dispatch(uint64_t addr, uint64_t *r, uint64_t *vl, uint64_t *vh);

int main(int argc, char **argv) {
    if (argc < 2 || rt_load(argv[1]) != 0) return 1;
    g_sp = g_memSize & ~15ull;
    g_tp = g_tlsBase;
    uint64_t r[9], vl[8] = {0}, vh[8] = {0};
    const uint64_t OUT = 0x7a30000, JRET = 0x7a30008, KEYP = 0x7a30010;
    const uint64_t MX = 0x7a30100, COND = 0x7a30200, TV = 0x7a30300, TMP = 0x7a30400;
    memset(g_mem + OUT, 0, 0x600);
    /* pthread_create(&thread, NULL, 0x3a81000, 0x12345678) */
    memset(r, 0, sizeof(r)); r[0] = OUT; r[1] = 0; r[2] = 0x3a81000ULL; r[3] = 0x12345678ULL;
    ext_dispatch(0x100000010ULL, r, vl, vh);
    uint64_t cr = r[0];
    uint64_t tok = 0; memcpy(&tok, g_mem + OUT, 8);
    /* pthread_key_create + setspecific/getspecific en el hilo principal */
    memset(r, 0, sizeof(r)); r[0] = KEYP;
    ext_dispatch(0x1000005b8ULL, r, vl, vh);
    uint32_t key = 0; memcpy(&key, g_mem + KEYP, 4);
    memset(r, 0, sizeof(r)); r[0] = key; r[1] = 0xCAFEBABEULL;
    ext_dispatch(0x100000278ULL, r, vl, vh); /* setspecific */
    memset(r, 0, sizeof(r)); r[0] = key;
    ext_dispatch(0x100000270ULL, r, vl, vh); /* getspecific */
    uint64_t gs = r[0];
    memset(r, 0, sizeof(r)); r[0] = 0;
    ext_dispatch(0x100000660ULL, r, vl, vh); /* pthread_self main */
    uint64_t self = r[0];
    /* join */
    memset(r, 0, sizeof(r)); r[0] = tok; r[1] = JRET;
    ext_dispatch(0x100000740ULL, r, vl, vh);
    uint64_t jr = r[0];
    uint64_t exitv = 0; memcpy(&exitv, g_mem + JRET, 8);
    uint64_t gval = 0; memcpy(&gval, g_mem + 0x7a94e24ULL, 8);
    /* mutex: init/lock/unlock/destroy */
    memset(r, 0, sizeof(r)); r[0] = MX; ext_dispatch(0x100000018ULL, r, vl, vh); uint64_t m0 = r[0];
    memset(r, 0, sizeof(r)); r[0] = MX; ext_dispatch(0x100000020ULL, r, vl, vh); uint64_t m1 = r[0];
    memset(r, 0, sizeof(r)); r[0] = MX; ext_dispatch(0x100000028ULL, r, vl, vh); uint64_t m2 = r[0];
    memset(r, 0, sizeof(r)); r[0] = MX; ext_dispatch(0x1000001f8ULL, r, vl, vh); uint64_t m3 = r[0];
    /* cond init + timedwait con mutex ya bloqueado -> ETIMEDOUT */
    memset(r, 0, sizeof(r)); r[0] = COND; ext_dispatch(0x1000003b8ULL, r, vl, vh);
    memset(r, 0, sizeof(r)); r[0] = MX; ext_dispatch(0x100000020ULL, r, vl, vh);
    memset(r, 0, sizeof(r)); r[0] = COND; r[1] = MX; r[2] = TV;
    ext_dispatch(0x100000788ULL, r, vl, vh); uint64_t tw = r[0];
    memset(r, 0, sizeof(r)); r[0] = MX; ext_dispatch(0x100000028ULL, r, vl, vh);
    printf("thread: create=%llu tok=0x%llx join=%llu exit=0x%llx global=0x%llx\n",
        (unsigned long long)cr, (unsigned long long)tok, (unsigned long long)jr,
        (unsigned long long)exitv, (unsigned long long)gval);
    printf("thread: self=0x%llx key=%u get/set=0x%llx mutex=%llu/%llu/%llu/%llu timedwait=%llu\n",
        (unsigned long long)self, key, (unsigned long long)gs,
        (unsigned long long)m0, (unsigned long long)m1, (unsigned long long)m2, (unsigned long long)m3, (unsigned long long)tw);
    return 0;
}
