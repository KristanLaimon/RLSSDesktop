#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include "rt_host.h"

extern int rt_load(const char *path);
extern uint64_t g_memSize, g_tlsBase, g_sp, g_tp;
extern uint64_t rt_jni_vm(void);
extern uint64_t rt_invoke(uint64_t addr, uint64_t a0, uint64_t a1, uint64_t a2, uint64_t a3, uint64_t a4, uint64_t a5, uint64_t a6, uint64_t a7);

int main(int argc, char **argv) {
    if (argc < 3 || rt_load(argv[1]) != 0) return 1;
    g_sp = g_memSize & ~15ull;
    g_tp = g_tlsBase;
    uint64_t vm = rt_jni_vm(), env = vm + 0x200;
    uint64_t addr = strtoull(argv[2], 0, 16), a[8] = {0};
    for (int i = 0; i < 8 && i + 3 < argc; i++) a[i] = strtoull(argv[i + 3], 0, 16);
    printf("call 0x%llx env=0x%llx\n", (unsigned long long)addr, (unsigned long long)env);
    fflush(stdout);
    uint64_t r = rt_invoke(addr, env, a[0], a[1], a[2], a[3], a[4], a[5], a[6]);
    printf("ret=0x%llx sp=0x%llx\n", (unsigned long long)r, (unsigned long long)g_sp);
    return 0;
}
