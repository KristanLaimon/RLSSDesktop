#include <stdio.h>
#include <stdlib.h>
#include <stdint.h>
extern int rt_load(const char *path);
extern uint8_t *g_mem;
extern uint64_t g_memSize;
int main(int argc, char **argv) {
    if (argc < 2 || rt_load(argv[1]) != 0) return 1;
    for (int i = 2; i < argc; i++) {
        uint64_t a = strtoull(argv[i], 0, 16);
        if (a >= g_memSize) { printf("0x%llx <fuera>\n", (unsigned long long)a); continue; }
        printf("0x%llx: \"%.120s\"\n", (unsigned long long)a, (char *)(g_mem + a));
    }
    return 0;
}
