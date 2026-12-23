#include <stdint.h>
#include <stdio.h>
#include <string.h>
#include "rt_host.h"

extern int rt_load(const char *path);
extern uint64_t g_memSize, g_tlsBase;
extern uint8_t *g_mem;
extern uint64_t rt_jni_vm(void);
extern uint64_t rt_invoke(uint64_t addr, uint64_t a0, uint64_t a1, uint64_t a2, uint64_t a3, uint64_t a4, uint64_t a5, uint64_t a6, uint64_t a7);

int main(int argc, char **argv) {
    if (argc < 2 || rt_load(argv[1]) != 0) return 1;
    g_sp = g_memSize & ~15ull;
    g_tp = g_tlsBase;
    uint64_t vm = rt_jni_vm(), env = vm + 0x200;
    const uint64_t ST = 0x7a30000;
    memset(g_mem + ST, 0, 0x400);
    /* campos que suele leer el init: JNIEnv/JavaVM/jobject en offsets basicos */
    uint64_t v = env; memcpy(g_mem + ST + 0, &v, 8);
    v = 0x1001; memcpy(g_mem + ST + 8, &v, 8);
    v = 0x1002; memcpy(g_mem + ST + 16, &v, 8);
    v = 0x1003; memcpy(g_mem + ST + 24, &v, 8);
    printf("maininit: state=0x%llx env=0x%llx\n", (unsigned long long)ST, (unsigned long long)env);
    fflush(stdout);
    uint64_t r = rt_invoke(0x2d9e850ULL, ST, 0, 0, 0, 0, 0, 0, 0);
    uint8_t flag = g_mem[0x7a237d0];
    printf("maininit: ret=0x%llx flag=0x%x sp=0x%llx\n", (unsigned long long)r, (unsigned)flag, (unsigned long long)g_sp);
    return 0;
}
