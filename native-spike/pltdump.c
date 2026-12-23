#include <stdio.h>
#include <stdint.h>
#define EXT_BASE 0x100000000ULL
extern int rt_load(const char *path);
extern char *g_extName[2048];
extern uint64_t g_pltAddr[1024], g_pltTarget[1024];
extern int g_pltCount;
int main(int argc, char **argv) {
    if (argc < 2 || rt_load(argv[1]) != 0) return 1;
    printf("pltCount=%d\n", g_pltCount);
    for (int i = 0; i < g_pltCount; i++) {
        uint64_t t = g_pltTarget[i];
        const char *nm = "?";
        if (t >= EXT_BASE && ((t - EXT_BASE) & 7) == 0) { uint64_t idx = (t - EXT_BASE) >> 3; if (idx < 2048) nm = g_extName[idx]; }
        if (argc > 2 && argv[2][0] == 'q') { /* solo resumen */ }
        printf("%3d plt=0x%llx -> 0x%llx %s\n", i, (unsigned long long)g_pltAddr[i], (unsigned long long)t, nm);
    }
    return 0;
}
