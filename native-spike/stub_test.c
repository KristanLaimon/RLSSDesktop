/* Prueba directa de stubs: qsort/bsearch usando rt_invoke como callback */
#include <stdint.h>
#include <stdio.h>
#include <string.h>

extern int rt_load(const char *path);
extern uint8_t *g_mem;
extern uint64_t g_memSize;
extern uint64_t ext_dispatch(uint64_t addr, uint64_t *r, uint64_t *vl, uint64_t *vh);
extern uint64_t rt_invoke(uint64_t addr, uint64_t a0, uint64_t a1, uint64_t a2, uint64_t a3, uint64_t a4, uint64_t a5, uint64_t a6, uint64_t a7);
extern uint64_t rt_jni_vm(void);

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

    /* cadenas JNI: NewStringUTF / GetStringUTFLength / GetStringUTFChars / GetStringUTFRegion / NewString */
    uint64_t vm = rt_jni_vm(), env = vm + 0x200;
    const uint64_t JSTR = 0x7a33000, JOUT = 0x7a33100, HOSTENV = 0x200002000ULL;
    putstr(JSTR, "hola mundo");
    memset(r, 0, sizeof(r)); r[0] = env; r[1] = JSTR;
    ext_dispatch(HOSTENV + 167 * 8, r, vl, vh);
    uint64_t h = r[0];
    memset(r, 0, sizeof(r)); r[0] = env; r[1] = h;
    ext_dispatch(HOSTENV + 168 * 8, r, vl, vh);
    uint64_t jlen = r[0];
    memset(r, 0, sizeof(r)); r[0] = env; r[1] = h; r[2] = 0;
    ext_dispatch(HOSTENV + 169 * 8, r, vl, vh);
    uint64_t jchars = r[0];
    memset(r, 0, sizeof(r)); r[0] = env; r[1] = h; r[2] = 5; r[3] = 5; r[4] = JOUT;
    ext_dispatch(HOSTENV + 221 * 8, r, vl, vh);
    uint16_t u[3] = {'a', 'b', 'c'};
    memcpy(g_mem + JSTR + 0x200, u, sizeof(u));
    memset(r, 0, sizeof(r)); r[0] = env; r[1] = JSTR + 0x200; r[2] = 3;
    ext_dispatch(HOSTENV + 163 * 8, r, vl, vh);
    uint64_t h2 = r[0];
    memset(r, 0, sizeof(r)); r[0] = env; r[1] = h2;
    ext_dispatch(HOSTENV + 164 * 8, r, vl, vh);
    printf("jni_str: handle=0x%llx len=%llu chars=\"%s\" region=\"%s\" utf16len=%llu\n",
        (unsigned long long)h, (unsigned long long)jlen, (char *)(g_mem + jchars),
        (char *)(g_mem + JOUT), (unsigned long long)r[0]);
    return 0;
}
