#include <stdint.h>
#include <stdio.h>
#include <string.h>
extern int rt_load(const char *path);
extern uint8_t *g_mem;
extern uint64_t g_imageSize;
int main(int argc, char **argv) {
    if (argc < 2 || rt_load(argv[1]) != 0) return 1;
    int n = 0;
    for (uint64_t A = 0x2d90000; A + 16 < g_imageSize; A += 8) {
        uint64_t P;
        memcpy(&P, g_mem + A + 8, 8);
        if (P >= 0x2d90000 && P + 16 <= g_imageSize) {
            uint64_t v0, v1;
            memcpy(&v0, g_mem + P, 8);
            memcpy(&v1, g_mem + P + 8, 8);
            if (v0 && v1) {
                printf("A=0x%llx P=0x%llx v0=0x%llx v1=0x%llx\n",
                    (unsigned long long)A, (unsigned long long)P,
                    (unsigned long long)v0, (unsigned long long)v1);
                if (++n >= 5) break;
            }
        }
    }
    return 0;
}
