/* Prueba directa de stubs: qsort/bsearch usando rt_invoke como callback */
#include <stdint.h>
#include <stdio.h>
#include <string.h>

extern int rt_load(const char *path);
extern uint8_t *g_mem;
extern uint64_t g_memSize;
extern uint64_t ext_dispatch(uint64_t addr, uint64_t *r, uint64_t *vl, uint64_t *vh);
extern uint64_t rt_invoke(uint64_t addr, uint64_t a0, uint64_t a1, uint64_t a2, uint64_t a3, uint64_t a4, uint64_t a5, uint64_t a6, uint64_t a7);

static void putstr(uint64_t a, const char *s) { memcpy(g_mem + a, s, strlen(s) + 1); }

int main(int argc, char **argv) {
    if (argc < 2 || rt_load(argv[1]) != 0) return 1;
    const uint64_t ARR = 0x7a30000, KEY = 0x7a32000, ESZ = 16;
    uint64_t r[9], vl[8] = {0}, vh[8] = {0};
    const char *words[4] = {"pear", "apple", "cherry", "banana"};
    for (int i = 0; i < 4; i++) putstr(ARR + (uint64_t)i * ESZ, words[i]);

    /* qsort(array, 4, 16, strcmp) */
    memset(r, 0, sizeof(r));
    r[0] = ARR; r[1] = 4; r[2] = ESZ; r[3] = 0x100000048ULL; /* strcmp */
    ext_dispatch(0x100000e38ULL, r, vl, vh); /* qsort */
    printf("qsort:");
    for (int i = 0; i < 4; i++) printf(" %s", (char *)(g_mem + ARR + (uint64_t)i * ESZ));
    printf("\n");

    /* bsearch("cherry", array, 4, 16, strcmp) */
    putstr(KEY, "cherry");
    memset(r, 0, sizeof(r));
    r[0] = KEY; r[1] = ARR; r[2] = 4; r[3] = ESZ; r[4] = 0x100000048ULL;
    ext_dispatch(0x1000013d0ULL, r, vl, vh); /* bsearch */
    if (!r[0]) { printf("bsearch=null\n"); return 2; }
    printf("bsearch=%s (slot=%llu)\n", (char *)(g_mem + r[0]), (unsigned long long)((r[0] - ARR) / ESZ));

    /* callback directo via rt_invoke */
    printf("cb=%lld\n", (long long)rt_invoke(0x100000048ULL, ARR, ARR + ESZ, 0, 0, 0, 0, 0, 0));
    return 0;
}
