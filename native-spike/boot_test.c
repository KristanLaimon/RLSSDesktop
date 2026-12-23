#include <stdint.h>
#include <stdio.h>
#include <string.h>
#include "rt_host.h"

extern int rt_load(const char *path);
extern uint64_t g_memSize, g_tlsBase;
extern uint64_t rt_jni_vm(void);
extern uint64_t rt_invoke(uint64_t addr, uint64_t a0, uint64_t a1, uint64_t a2, uint64_t a3, uint64_t a4, uint64_t a5, uint64_t a6, uint64_t a7);

typedef struct { uint64_t addr; const char *name; uint64_t a2, a3, a4, a5, a6, a7; } Step;

int main(int argc, char **argv) {
    if (argc < 2 || rt_load(argv[1]) != 0) return 1;
    g_sp = g_memSize & ~15ull;
    g_tp = g_tlsBase;
    uint64_t sp0 = g_sp;
    uint64_t vm = rt_jni_vm(), env = vm + 0x200;
    printf("boot: vm=0x%llx env=0x%llx sp0=0x%llx\n", (unsigned long long)vm, (unsigned long long)env, (unsigned long long)sp0);
    uint64_t r = rt_invoke(0x2d97a6cULL, vm, 0, 0, 0, 0, 0, 0, 0);
    printf("  0x%08llx %-34s ret=0x%llx sp_ok=%d\n", (unsigned long long)0x2d97a6cULL, "JNI_OnLoad", (unsigned long long)r, (int)(g_sp == sp0));
    Step steps[] = {
        {0x2d98280ULL, "nativeSetGlobalActivity", 0x1001, 1, 800, 600, 0, 0},
        {0x3ea154cULL, "nativeSetWindowInfo", 0x1001, 1, 800, 600, 0, 0},
        {0x3ea1590ULL, "nativeSetSurfaceViewInfo", 0x1001, 1, 800, 600, 0, 0},
        {0x2d98174ULL, "nativeSetObbFilePaths", 0x1001, 0x1002, 0x1003, 0, 0, 0},
        {0x2d9ed64ULL, "nativeSetAndroidVersionInformation", 0x1001, 0x1002, 0x1003, 0x1004, 0x1005, 0x1006},
        {0x3a7de18ULL, "nativeSetConfigRulesVariables", 0x1001, 0, 0, 0, 0, 0},
        {0x3a804b4ULL, "nativeSetAffinityInfo", 0x1001, 0, 0, 0, 0, 0},
        {0x2d9ecf4ULL, "nativeInitHMDs", 0x1001, 0, 0, 0, 0, 0},
        {0x2d9efe4ULL, "nativeOnInitialDownloadStarted", 0x1001, 0, 0, 0, 0, 0},
        {0x2d9efe8ULL, "nativeOnInitialDownloadCompleted", 0x1001, 0, 0, 0, 0, 0},
        {0x2d9a09cULL, "nativeSetMemoryAdvisorState", 0x1001, 0, 0, 0, 0, 0},
        {0x2d9eff0ULL, "nativeAllowJavaBackButtonEvent", 0x1001, 0, 1, 0, 0, 0},
        {0x2d9a068ULL, "nativeOnThermalStatusChangedListener", 0x1001, 0, 0, 0, 0, 0},
        {0x2d98498ULL, "nativeIsShippingBuild", 0x1001, 0, 0, 0, 0, 0},
        {0x2d9ea88ULL, "nativeGetCPUFamily", 0x1001, 0, 0, 0, 0, 0},
        {0x2d9ea8cULL, "nativeSupportsNEON", 0x1001, 0, 0, 0, 0, 0},
    };
    int n = (int)(sizeof(steps) / sizeof(steps[0])), bad = 0;
    for (int i = 0; i < n; i++) {
        uint64_t ret = rt_invoke(steps[i].addr, env, steps[i].a2, steps[i].a3, steps[i].a4, steps[i].a5, steps[i].a6, steps[i].a7, 0);
        int spok = (g_sp == sp0);
        if (!spok) bad++;
        printf("  0x%08llx %-34s ret=0x%llx sp_ok=%d\n", (unsigned long long)steps[i].addr, steps[i].name, (unsigned long long)ret, spok);
    }
    printf("boot: done steps=%d sp_bad=%d\n", n + 1, bad);
    return bad ? 2 : 0;
}
