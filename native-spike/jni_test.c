#include <stdint.h>
#include <stdio.h>
#include "rt_host.h"

extern int rt_load(const char *path);
extern uint64_t g_memSize, g_tlsBase, g_sp, g_tp;
extern uint64_t rt_jni_vm(void);
extern uint64_t rt_invoke(uint64_t addr, uint64_t a0, uint64_t a1, uint64_t a2, uint64_t a3, uint64_t a4, uint64_t a5, uint64_t a6, uint64_t a7);

int main(int argc, char **argv) {
    if (argc < 2 || rt_load(argv[1]) != 0) return 1;
    g_sp = g_memSize & ~15ull;
    g_tp = g_tlsBase;
    uint64_t vm = rt_jni_vm();
    printf("vm=0x%llx env=0x%llx\n", (unsigned long long)vm, (unsigned long long)(vm + 0x200));
    fflush(stdout);
    uint64_t r = rt_invoke(0x2d97a6cULL, vm, 0, 0, 0, 0, 0, 0, 0);
    printf("JNI_OnLoad ret=0x%llx sp=0x%llx\n", (unsigned long long)r, (unsigned long long)g_sp);
    return 0;
}
