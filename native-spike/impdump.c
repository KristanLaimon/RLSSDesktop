#include <stdio.h>
#include <stdint.h>
extern int rt_load(const char *path);
extern char *g_extName[2048];
extern uint64_t g_extAddr[2048];
extern int g_extCount;
int main(int argc, char **argv) {
    if (argc < 2 || rt_load(argv[1]) != 0) return 1;
    for (int i = 0; i < g_extCount; i++)
        printf("%d 0x%llx %s\n", i, (unsigned long long)g_extAddr[i], g_extName[i]);
    return 0;
}
