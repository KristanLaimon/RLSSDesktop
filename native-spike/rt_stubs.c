/* Stubs de imports externos para el runtime ARM64 emulado (spike) */
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <math.h>
#include <sys/stat.h>
#if defined(_WIN32)
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>
#endif

#define EXT_BASE 0x100000000ULL
#define MAXALLOC 65536

extern uint8_t *g_mem;
extern uint64_t g_memSize, g_imageSize, g_tlsBase, g_errnoAddr;
extern uint64_t g_heapBase, g_heapSize, g_heapCur;
extern char *g_extName[2048];
extern int g_extCount;
extern uint64_t g_pltAddr[1024], g_pltTarget[1024];
extern int g_pltCount;
extern uint64_t rt_invoke(uint64_t addr, uint64_t a0, uint64_t a1, uint64_t a2, uint64_t a3, uint64_t a4, uint64_t a5, uint64_t a6, uint64_t a7);
extern uint64_t rt_get_sp(void);
extern void rt_set_sp(uint64_t v);
extern uint64_t rt_get_tp(void);
extern void rt_set_tp(uint64_t v);

static uint64_t alloc_ptr[MAXALLOC], alloc_sz[MAXALLOC];
static int alloc_n;
static uint64_t rng_state = 1, time_ctr = 1000000;
static FILE *ftab[256];
static int fn_tab;

static float b2f(uint64_t v) { uint32_t u = (uint32_t)v; float f; memcpy(&f, &u, 4); return f; }
static uint64_t f2b(float f) { uint32_t u; memcpy(&u, &f, 4); return (uint64_t)u; }
static double b2d(uint64_t v) { double d; memcpy(&d, &v, 8); return d; }
static uint64_t d2b(double d) { uint64_t u; memcpy(&u, &d, 8); return u; }

static int mem_ok(uint64_t a, uint64_t n) { return a <= g_memSize && n <= g_memSize - a; }
static uint64_t rd64(uint64_t a) { uint64_t v = 0; if (mem_ok(a, 8)) memcpy(&v, g_mem + a, 8); return v; }
static void wr64(uint64_t a, uint64_t v) { if (mem_ok(a, 8)) memcpy(g_mem + a, &v, 8); }
static void wr32(uint64_t a, uint32_t v) { if (mem_ok(a, 4)) memcpy(g_mem + a, &v, 4); }

static uint64_t c_len(uint64_t a) {
    uint64_t n = 0;
    if (a >= g_memSize) return 0;
    while (a + n < g_memSize && g_mem[a + n]) n++;
    return n;
}
static int c_get(uint64_t a, uint64_t i) { return (a + i < g_memSize) ? g_mem[a + i] : 0; }
static int c_cmp(uint64_t a, uint64_t b) {
    for (uint64_t i = 0;; i++) { int x = c_get(a, i), y = c_get(b, i); if (x != y) return x - y; if (!x) return 0; }
}
static int c_ncmp(uint64_t a, uint64_t b, uint64_t n) {
    for (uint64_t i = 0; i < n; i++) { int x = c_get(a, i), y = c_get(b, i); if (x != y) return x - y; if (!x) return 0; }
    return 0;
}
static uint64_t emu_memcpy(uint64_t d, uint64_t s, uint64_t n) {
    if (mem_ok(d, n) && mem_ok(s, n) && n) memmove(g_mem + d, g_mem + s, (size_t)n);
    return d;
}
static uint64_t emu_memset(uint64_t d, int c, uint64_t n) {
    if (mem_ok(d, n) && n) memset(g_mem + d, c, (size_t)n);
    return d;
}
static volatile int g_mem_lock;
static void mem_lock(void) { while (__atomic_exchange_n(&g_mem_lock, 1, __ATOMIC_ACQUIRE)) SwitchToThread(); }
static void mem_unlock(void) { __atomic_store_n(&g_mem_lock, 0, __ATOMIC_RELEASE); }
static uint64_t emu_memalign(uint64_t align, uint64_t n) {
    if (align < 16) align = 16;
    mem_lock();
    uint64_t a = (g_heapCur + align - 1) & ~(align - 1);
    uint64_t sz = (n + 15) & ~15ULL;
    if (a < g_heapCur || a + sz > g_heapBase + g_heapSize) { mem_unlock(); return 0; }
    g_heapCur = a + sz;
    if (alloc_n < MAXALLOC) { alloc_ptr[alloc_n] = a; alloc_sz[alloc_n] = n; alloc_n++; }
    mem_unlock();
    return a;
}
static uint64_t emu_malloc(uint64_t n) {
    if (n == 0) n = 1;
    mem_lock();
    uint64_t sz = (n + 15) & ~15ULL;
    if (g_heapCur + sz < g_heapCur || g_heapCur + sz > g_heapBase + g_heapSize) { mem_unlock(); return 0; }
    uint64_t p = g_heapCur; g_heapCur += sz;
    if (alloc_n < MAXALLOC) { alloc_ptr[alloc_n] = p; alloc_sz[alloc_n] = n; alloc_n++; }
    mem_unlock();
    return p;
}
static uint64_t emu_calloc(uint64_t cnt, uint64_t sz) {
    if (cnt && sz > (~0ULL) / cnt) return 0;
    uint64_t total = cnt * sz;
    uint64_t p = emu_malloc(total);
    if (p && total && mem_ok(p, total)) memset(g_mem + p, 0, (size_t)total);
    return p;
}
static uint64_t emu_realloc(uint64_t p, uint64_t n) {
    if (!p) return emu_malloc(n);
    uint64_t old = 0;
    for (int i = alloc_n - 1; i >= 0; i--) if (alloc_ptr[i] == p) { old = alloc_sz[i]; break; }
    uint64_t q = emu_malloc(n);
    if (!q) return 0;
    uint64_t c = old < n ? old : n;
    if (c && mem_ok(p, c) && mem_ok(q, c)) memcpy(g_mem + q, g_mem + p, (size_t)c);
    return q;
}
/* ---- ficheros / AAsset ---- */
static int host_exists(const char *p) { struct stat st; return stat(p, &st) == 0; }
static const char *asset_root(void) {
    const char *r = getenv("RLSS_ASSET_ROOT");
    if (r && *r) return r;
    const char *h = getenv("RLSS_HOST_ROOT");
    static char buf[1024];
    if (h && *h) { snprintf(buf, sizeof(buf), "%s/assets", h); return buf; }
    return "assets";
}
static const char *host_path_of(uint64_t a, int asset_hint, char *out, size_t osz) {
    out[0] = 0;
    if (!mem_ok(a, 1)) return out;
    const char *src = (const char *)(g_mem + a);
    if (host_exists(src)) { snprintf(out, osz, "%s", src); return out; }
    const char *root = getenv("RLSS_HOST_ROOT");
    if (!root || !*root) root = asset_root();
    const char *rel = src; while (*rel == '/') rel++;
    const char *rel2 = rel; if (!strncmp(rel2, "assets/", 7)) rel2 += 7;
    snprintf(out, osz, "%s/%s", root, rel);
    if (host_exists(out)) return out;
    snprintf(out, osz, "%s/assets/%s", root, rel2);
    if (host_exists(out)) return out;
    if (asset_hint) {
        const char *ar = asset_root();
        snprintf(out, osz, "%s/%s", ar, rel2);
        if (host_exists(out)) return out;
    }
    return out;
}
typedef struct { uint64_t h; FILE *f; uint64_t len; uint64_t buf; } AAssetE;
static AAssetE aas[128];
static int aas_n;
static uint64_t aas_next = 0x9100;
static AAssetE *aas_find(uint64_t h) { for (int i = 0; i < aas_n; i++) if (aas[i].h == h) return &aas[i]; return NULL; }
static FILE *fdtab[64];
static int fd_alloc(FILE *f) {
    for (int i = 3; i < 64; i++) if (!fdtab[i]) { fdtab[i] = f; return i; }
    return -1;
}
static FILE *fd_get(uint64_t fd) { return (fd >= 3 && fd < 64) ? fdtab[fd] : NULL; }
static uint64_t emu_open_path(uint64_t pathaddr, uint64_t flags) {
    char hp[1024]; host_path_of(pathaddr, 1, hp, sizeof(hp));
    int acc = (int)(flags & 3);
    const char *mode = acc == 0 ? "rb" : (acc == 1 ? ((flags & 0x40) ? "wb" : "r+b") : ((flags & 0x40) ? "w+b" : "r+b"));
    FILE *f = fopen(hp, mode);
    if (!f) return (uint64_t)(int64_t)-1;
    int fd = fd_alloc(f);
    if (fd < 0) { fclose(f); return (uint64_t)(int64_t)-1; }
    return (uint64_t)fd;
}

typedef struct { uint64_t tok, dbuf; HANDLE h; WIN32_FIND_DATAA fd; int first; } DirE;
static DirE g_dirs[32];
static int g_dirs_n;
static uint64_t g_dir_next = 0x8001;
static DirE *dir_find(uint64_t tok) { for (int i = 0; i < g_dirs_n; i++) if (g_dirs[i].tok == tok) return &g_dirs[i]; return NULL; }
static uint64_t dir_open(uint64_t pathaddr) {
    char hp[1024]; host_path_of(pathaddr, 1, hp, sizeof(hp));
    char pat[1200]; snprintf(pat, sizeof(pat), "%s\\*", hp);
    for (char *p = pat; *p; p++) if (*p == '/') *p = '\\';
    WIN32_FIND_DATAA fd; HANDLE h = FindFirstFileA(pat, &fd);
    if (h == INVALID_HANDLE_VALUE) return 0;
    if (g_dirs_n >= 32) { FindClose(h); return 0; }
    uint64_t dbuf = emu_malloc(512);
    DirE *e = &g_dirs[g_dirs_n++];
    e->tok = g_dir_next++; e->h = h; e->fd = fd; e->first = 1; e->dbuf = dbuf;
    return e->tok;
}
static uint64_t dir_read(uint64_t tok) {
    DirE *e = dir_find(tok); if (!e) return 0;
    if (e->first) e->first = 0;
    else if (!FindNextFileA(e->h, &e->fd)) return 0;
    if (!e->dbuf || !mem_ok(e->dbuf, 280)) return 0;
    memset(g_mem + e->dbuf, 0, 280);
    uint64_t ino = 0x1000; for (const char *p = e->fd.cFileName; *p; p++) ino = ino * 31 + (uint8_t)*p;
    wr64(e->dbuf + 0, ino);
    wr64(e->dbuf + 8, 0);
    uint16_t reclen = 280; memcpy(g_mem + e->dbuf + 16, &reclen, 2);
    g_mem[e->dbuf + 18] = (e->fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) ? 4 : 8;
    size_t nl = strlen(e->fd.cFileName); if (nl > 255) nl = 255;
    memcpy(g_mem + e->dbuf + 19, e->fd.cFileName, nl);
    return e->dbuf;
}
static uint64_t dir_close(uint64_t tok) {
    DirE *e = dir_find(tok); if (!e) return 0;
    if (e->h) FindClose(e->h);
    e->tok = 0; e->h = NULL;
    return 0;
}

static void put32g(uint64_t a, int64_t off, uint32_t v) { if (mem_ok(a + off, 4)) memcpy(g_mem + a + off, &v, 4); }
static void fill_android_stat(uint64_t dst, uint64_t size, uint32_t mode, uint64_t ino) {
    if (!mem_ok(dst, 128)) return;
    memset(g_mem + dst, 0, 128);
    wr64(dst + 0, 0x1234);                       /* st_dev */
    wr64(dst + 8, ino ? ino : 0x1000);           /* st_ino */
    put32g(dst, 16, mode);                       /* st_mode */
    put32g(dst, 20, 1);                          /* st_nlink */
    put32g(dst, 24, 0);                          /* st_uid */
    put32g(dst, 28, 0);                          /* st_gid */
    wr64(dst + 32, 0);                           /* st_rdev */
    wr64(dst + 40, 0);                           /* __pad1 */
    wr64(dst + 48, size);                        /* st_size */
    put32g(dst, 56, 4096);                       /* st_blksize */
    put32g(dst, 60, 0);                          /* __pad2 */
    wr64(dst + 64, (size + 511) / 512);          /* st_blocks */
    /* st_atim/st_mtim/st_ctim y __unused quedan a cero */
}

static void swap_gmem(uint64_t a, uint64_t b, uint64_t n) {
    for (uint64_t i = 0; i < n; i++) {
        if (mem_ok(a + i, 1) && mem_ok(b + i, 1)) {
            uint8_t t = g_mem[a + i]; g_mem[a + i] = g_mem[b + i]; g_mem[b + i] = t;
        }
    }
}
static uint64_t qs_base, qs_size, qs_cmp;
static int qs_depth;
static int qs_cmp_at(uint64_t i, uint64_t j) {
    return (int)(int64_t)rt_invoke(qs_cmp, qs_base + i * qs_size, qs_base + j * qs_size, 0, 0, 0, 0, 0, 0);
}
static void qs_rec(uint64_t lo, uint64_t hi) {
    if (lo >= hi || qs_depth > 64) return;
    qs_depth++;
    uint64_t mid = lo + ((hi - lo) >> 1);
    if (qs_cmp_at(mid, lo) < 0) swap_gmem(qs_base + mid * qs_size, qs_base + lo * qs_size, qs_size);
    if (qs_cmp_at(hi, lo) < 0) swap_gmem(qs_base + hi * qs_size, qs_base + lo * qs_size, qs_size);
    if (qs_cmp_at(hi, mid) < 0) swap_gmem(qs_base + hi * qs_size, qs_base + mid * qs_size, qs_size);
    swap_gmem(qs_base + mid * qs_size, qs_base + hi * qs_size, qs_size);
    uint64_t i = lo;
    for (uint64_t j = lo; j < hi; j++) {
        if (qs_cmp_at(j, hi) < 0) { swap_gmem(qs_base + i * qs_size, qs_base + j * qs_size, qs_size); i++; }
    }
    swap_gmem(qs_base + i * qs_size, qs_base + hi * qs_size, qs_size);
    if (i > lo) qs_rec(lo, i - 1);
    if (i < hi) qs_rec(i + 1, hi);
    qs_depth--;
}
static FILE *get_fp(uint64_t a) {
    for (int i = 0; i < fn_tab; i++) if ((uint64_t)(uintptr_t)ftab[i] == a) return ftab[i];
    return NULL;
}
static uint64_t put_fp(FILE *f) {
    if (!f) return 0;
    if (fn_tab < 256) ftab[fn_tab++] = f;
    return (uint64_t)(uintptr_t)f;
}
static int64_t parse_int(uint64_t s, int base, uint64_t endp, int uns, int is64) {
    uint64_t i = 0; int neg = 0;
    while (c_get(s, i) == ' ' || c_get(s, i) == '\t' || c_get(s, i) == '\n') i++;
    char ch = (char)c_get(s, i);
    if (ch == '+' || ch == '-') { neg = ch == '-'; i++; }
    if (base == 0) {
        if (c_get(s, i) == '0' && (c_get(s, i + 1) == 'x' || c_get(s, i + 1) == 'X')) { base = 16; i += 2; }
        else if (c_get(s, i) == '0') { base = 8; }
        else base = 10;
    } else if (base == 16 && c_get(s, i) == '0' && (c_get(s, i + 1) == 'x' || c_get(s, i + 1) == 'X')) i += 2;
    uint64_t val = 0; int any = 0;
    for (;; i++) {
        int c = c_get(s, i), d = -1;
        if (c >= '0' && c <= '9') d = c - '0';
        else if (c >= 'a' && c <= 'z') d = c - 'a' + 10;
        else if (c >= 'A' && c <= 'Z') d = c - 'A' + 10;
        if (d < 0 || d >= base) break;
        val = val * (uint64_t)base + (uint64_t)d; any = 1;
    }
    if (!any) { if (endp) wr64(endp, s); return 0; }
    if (neg) val = (uint64_t)(-(int64_t)val);
    if (!uns && !is64) val = (uint64_t)(int64_t)(int32_t)val;
    if (endp) wr64(endp, s + i);
    return (int64_t)val;
}

/* ---- JNI falso (JavaVM/JNIEnv) ---- */
#define HOST_BASE 0x200000000ULL
static uint64_t g_jniObjBase, g_jniNextHandle = 0x100;

static uint64_t jni_init(void) {
    if (g_jniObjBase) return g_jniObjBase;
    uint64_t base = emu_malloc(0x2000);
    if (!base) return 0;
    g_jniObjBase = base;
    wr64(base + 0x000, base + 0x100);                 /* JavaVM.vtable */
    for (int i = 0; i < 8; i++) wr64(base + 0x100 + (uint64_t)i * 8, HOST_BASE + 0x1000 + (uint64_t)i * 8);
    wr64(base + 0x200, base + 0x300);                 /* JNIEnv.vtable */
    for (int i = 0; i < 240; i++) wr64(base + 0x300 + (uint64_t)i * 8, HOST_BASE + 0x2000 + (uint64_t)i * 8);
    return base;
}
uint64_t rt_jni_vm(void) { return jni_init(); }

static uint64_t jni_handle(void) { return g_jniNextHandle++; }

#define MAX_JSTR 4096
static uint64_t jstr_handle[MAX_JSTR], jstr_buf[MAX_JSTR], jstr_len[MAX_JSTR];
static int jstr_n;
static int jstr_find(uint64_t h, uint64_t *buf, uint64_t *len) {
    for (int i = 0; i < jstr_n; i++) if (jstr_handle[i] == h) { *buf = jstr_buf[i]; *len = jstr_len[i]; return 1; }
    return 0;
}
typedef struct { uint64_t h, buf, len; int esz; } JArr;
static JArr jarr[1024];
static int jarr_n;
static JArr *jarr_find(uint64_t h) {
    for (int i = 0; i < jarr_n; i++) if (jarr[i].h == h) return &jarr[i];
    return NULL;
}
static uint64_t jarr_new(uint64_t len, int esz) {
    if (len > 1000000) len = 1000000;
    uint64_t bytes = len * (uint64_t)esz;
    uint64_t buf = emu_malloc(bytes ? bytes : 16);
    if (!buf) return 0;
    if (bytes && mem_ok(buf, bytes)) memset(g_mem + buf, 0, (size_t)bytes);
    uint64_t h = jni_handle();
    if (jarr_n < 1024) { jarr[jarr_n].h = h; jarr[jarr_n].buf = buf; jarr[jarr_n].len = len; jarr[jarr_n].esz = esz; jarr_n++; }
    return h;
}
static void jarr_in(JArr *ja, uint64_t start, uint64_t len, uint64_t src) {
    if (!ja || start > ja->len || len > ja->len - start) return;
    uint64_t bytes = len * (uint64_t)ja->esz;
    if (mem_ok(ja->buf + start * (uint64_t)ja->esz, bytes) && mem_ok(src, bytes) && bytes) memmove(g_mem + ja->buf + start * (uint64_t)ja->esz, g_mem + src, (size_t)bytes);
}
static void jarr_out(JArr *ja, uint64_t start, uint64_t len, uint64_t dst) {
    if (!ja || start > ja->len || len > ja->len - start) return;
    uint64_t bytes = len * (uint64_t)ja->esz;
    if (mem_ok(ja->buf + start * (uint64_t)ja->esz, bytes) && mem_ok(dst, bytes) && bytes) memmove(g_mem + dst, g_mem + ja->buf + start * (uint64_t)ja->esz, (size_t)bytes);
}
typedef struct { uint64_t clazz, namep, sigp, fnp; } JNat;
static JNat jnat[2048];
static int jnat_n;
typedef struct { uint64_t h, val; char kind; } JFld;
static JFld jfld[2048];
static int jfld_n;
static uint64_t jfld_add(uint64_t h, char kind) {
    if (jfld_n < 2048) { jfld[jfld_n].h = h; jfld[jfld_n].val = 0; jfld[jfld_n].kind = kind; jfld_n++; }
    return h;
}
static JFld *jfld_find(uint64_t h) {
    for (int i = 0; i < jfld_n; i++) if (jfld[i].h == h) return &jfld[i];
    return NULL;
}
typedef struct { uint64_t h, namep, sigp; } JMeth;
static JMeth jmeth[2048];
static int jmeth_n;
static uint64_t jmeth_add(uint64_t h, uint64_t namep, uint64_t sigp) {
    if (jmeth_n < 2048) { jmeth[jmeth_n].h = h; jmeth[jmeth_n].namep = namep; jmeth[jmeth_n].sigp = sigp; jmeth_n++; }
    return h;
}
static JMeth *jmeth_find(uint64_t h) {
    for (int i = 0; i < jmeth_n; i++) if (jmeth[i].h == h) return &jmeth[i];
    return NULL;
}
static int jni_call_kind(int slot) {
    /* 0 object,1 boolean,2 byte,3 char,4 short,5 int,6 long,7 float,8 double,9 void */
    if (slot >= 34 && slot <= 63) return (slot - 34) / 3;
    if (slot >= 64 && slot <= 93) return (slot - 64) / 3;
    if (slot >= 114 && slot <= 143) return (slot - 114) / 3;
    return -1;
}
int rt_jni_field_count(void) { return jfld_n; }
uint64_t rt_jni_field_value(int i) { return (i >= 0 && i < jfld_n) ? jfld[i].val : 0; }
int rt_jni_method_count(void) { return jmeth_n; }
uint64_t rt_jni_method_field(int i, int which) {
    if (i < 0 || i >= jmeth_n) return 0;
    return which == 0 ? jmeth[i].h : (which == 1 ? jmeth[i].namep : jmeth[i].sigp);
}
int rt_jni_native_count(void) { return jnat_n; }
uint64_t rt_jni_native_field(int i, int which) {
    if (i < 0 || i >= jnat_n) return 0;
    return which == 0 ? jnat[i].clazz : (which == 1 ? jnat[i].namep : (which == 2 ? jnat[i].sigp : jnat[i].fnp));
}

static uint64_t jstr_new_from_gmem(uint64_t src, uint64_t len) {
    uint64_t p = emu_malloc(len + 1);
    if (!p) return 0;
    if (mem_ok(p, len + 1)) {
        for (uint64_t i = 0; i < len; i++) g_mem[p + i] = (uint8_t)c_get(src, i);
        g_mem[p + len] = 0;
    }
    uint64_t h = jni_handle();
    if (jstr_n < MAX_JSTR) { jstr_handle[jstr_n] = h; jstr_buf[jstr_n] = p; jstr_len[jstr_n] = len; jstr_n++; }
    return h;
}

static uint64_t jni_host_dispatch(uint64_t off, uint64_t *r, uint64_t *vl, uint64_t *vh) {
    uint64_t a0 = r[0], a1 = r[1], a2 = r[2], a3 = r[3], a4 = r[4];
    uint64_t ivl0 = vl[0];
    for (int i = 0; i < 9; i++) r[i] = 0;
    for (int i = 0; i < 4; i++) { vl[i] = 0; vh[i] = 0; }
    (void)ivl0;
    uint64_t base = jni_init();
    uint64_t vm = base, env = base + 0x200;
    if ((off & 7) == 0 && off >= 0x1000 && off < 0x1000 + 8 * 8) {
        int slot = (int)((off - 0x1000) / 8);
        if (slot == 4) { if (mem_ok(a1, 8)) wr64(a1, env); return 0; }      /* AttachCurrentThread */
        if (slot == 5) return 0;                                            /* DetachCurrentThread */
        if (slot == 6) { if (mem_ok(a1, 8)) wr64(a1, env); r[0] = 0; return 0; } /* GetEnv */
        return 0;
    }
    if ((off & 7) == 0 && off >= 0x2000 && off < 0x2000 + 240 * 8) {
        int slot = (int)((off - 0x2000) / 8);
        if (getenv("RT_JNI_TRACE")) {
            fprintf(stderr, "JNI slot=%d a1=0x%llx a2=0x%llx a3=0x%llx a4=0x%llx",
                slot, (unsigned long long)a1, (unsigned long long)a2, (unsigned long long)a3, (unsigned long long)a4);
            if ((slot == 6 || slot == 167 || slot == 163) && a1 && mem_ok(a1, 1)) fprintf(stderr, " str1=\"%s\"", (char *)(g_mem + a1));
            if ((slot == 33 || slot == 113 || slot == 94 || slot == 144) && mem_ok(a2, 1)) fprintf(stderr, " name=\"%s\"", (char *)(g_mem + a2));
            if ((slot == 33 || slot == 113 || slot == 94 || slot == 144) && mem_ok(a3, 1)) fprintf(stderr, " sig=\"%s\"", (char *)(g_mem + a3));
            fprintf(stderr, "\n");
        }
        switch (slot) {
            case 4: r[0] = 0x00010006; return r[0];                 /* GetVersion */
            case 6: r[0] = jni_handle(); return r[0];               /* FindClass */
            case 13: case 14: case 16: case 17: return 0;           /* Throw/Exception* */
            case 15: r[0] = 0; return 0;                            /* ExceptionOccurred */
            case 18: return 0;                                      /* FatalError */
            case 21: r[0] = a1 ? a1 : jni_handle(); return r[0];    /* NewGlobalRef */
            case 22: case 23: return 0;                             /* Delete*Ref */
            case 24: r[0] = (a1 == a2) ? 1 : 0; return r[0];        /* IsSameObject */
            case 26: r[0] = 0; return 0;                            /* EnsureLocalCapacity */
            case 27: case 28: case 29: case 30: r[0] = jni_handle(); return r[0]; /* Alloc/NewObject */
            case 31: r[0] = jni_handle(); return r[0];              /* GetObjectClass */
            case 32: r[0] = 1; return 1;                            /* IsInstanceOf */
            case 33: case 113:                                       /* Get(Static)MethodID: guardar nombre/firma */
                { uint64_t mh = jni_handle(); jmeth_add(mh, a2, a3); r[0] = mh; return mh; }
            case 94: case 144:                                       /* Get(Static)FieldID: tipo segun firma */
                { uint64_t fh = jni_handle(); jfld_add(fh, (char)c_get(a3, 0)); r[0] = fh; return fh; }
            case 95: case 145: { JFld *f = jfld_find(a2); r[0] = f ? f->val : 0; return r[0]; }                    /* GetObjectField */
            case 96: case 146: { JFld *f = jfld_find(a2); r[0] = f ? (f->val ? 1 : 0) : 0; return r[0]; }          /* GetBooleanField */
            case 97: case 147: { JFld *f = jfld_find(a2); r[0] = f ? (uint64_t)(int64_t)(int8_t)f->val : 0; return r[0]; }  /* GetByteField */
            case 98: case 148: { JFld *f = jfld_find(a2); r[0] = f ? (uint64_t)(uint16_t)f->val : 0; return r[0]; } /* GetCharField */
            case 99: case 149: { JFld *f = jfld_find(a2); r[0] = f ? (uint64_t)(int64_t)(int16_t)f->val : 0; return r[0]; } /* GetShortField */
            case 100: case 150: { JFld *f = jfld_find(a2); r[0] = f ? (uint64_t)(int64_t)(int32_t)f->val : 0; return r[0]; } /* GetIntField */
            case 101: case 151: { JFld *f = jfld_find(a2); r[0] = f ? f->val : 0; return r[0]; }                    /* GetLongField */
            case 102: case 152:                                    /* GetFloatField -> s0 (v0 low 32) */
                { JFld *f = jfld_find(a2); uint32_t bits = f ? (uint32_t)f->val : 0; float fv; memcpy(&fv, &bits, 4); vl[0] = f2b(fv); return 0; }
            case 103: case 153:                                    /* GetDoubleField -> d0 (v0 64) */
                { JFld *f = jfld_find(a2); uint64_t bits = f ? f->val : 0; double dv; memcpy(&dv, &bits, 8); vl[0] = d2b(dv); return 0; }
            case 104: case 105: case 106: case 107: case 108: case 109: case 110: case 111: case 112:
            case 154: case 155: case 156: case 157: case 158: case 159: case 160: case 161: case 162:
                { JFld *f = jfld_find(a2); if (f) f->val = a3; return 0; } /* Set*Field */
            case 163:                                               /* NewString(env, jchar* chars, jsize len) */
                {
                    uint64_t len = a2, p = emu_malloc(len + 1);
                    if (!p) { r[0] = 0; return 0; }
                    if (mem_ok(p, len + 1)) {
                        for (uint64_t i = 0; i < len; i++) {
                            uint16_t u = 0;
                            if (mem_ok(a1 + 2 * i, 2)) memcpy(&u, g_mem + a1 + 2 * i, 2);
                            g_mem[p + i] = (uint8_t)(u < 128 ? u : '?');
                        }
                        g_mem[p + len] = 0;
                    }
                    uint64_t h = jni_handle();
                    if (jstr_n < MAX_JSTR) { jstr_handle[jstr_n] = h; jstr_buf[jstr_n] = p; jstr_len[jstr_n] = len; jstr_n++; }
                    r[0] = h; return h;
                }
            case 167:                                               /* NewStringUTF(env, const char* utf) */
                r[0] = jstr_new_from_gmem(a1, a1 ? c_len(a1) : 0); return r[0];
            case 164: case 168:                                     /* GetStringLength / GetStringUTFLength */
                { uint64_t buf, len; r[0] = jstr_find(a1, &buf, &len) ? len : 0; return r[0]; }
            case 171:                                               /* GetArrayLength */
                { JArr *ja = jarr_find(a1); r[0] = ja ? ja->len : 0; return r[0]; }
            case 165: case 169: case 224:                           /* GetStringChars / GetStringUTFChars / GetStringCritical */
                {
                    uint64_t buf, len;
                    if (!jstr_find(a1, &buf, &len)) { r[0] = base + 0x1F00; return r[0]; }
                    if (a2 && mem_ok(a2, 1)) g_mem[a2] = 1; /* isCopy = JNI_TRUE */
                    r[0] = buf; return buf;
                }
            case 170: case 166: case 225: return 0;                 /* ReleaseString* */
            case 220:                                               /* GetStringRegion(env,str,start,len,jchar* buf) */
                {
                    uint64_t buf, len;
                    if (jstr_find(a1, &buf, &len)) {
                        uint64_t i;
                        for (i = 0; i < a3; i++) {
                            uint8_t c = (a2 + i < len) ? g_mem[buf + a2 + i] : 0;
                            uint16_t u = c;
                            if (mem_ok(a4 + 2 * i, 2)) memcpy(g_mem + a4 + 2 * i, &u, 2);
                        }
                    }
                    return 0;
                }
            case 221:                                               /* GetStringUTFRegion(env,str,start,len,char* buf) */
                {
                    uint64_t buf, len;
                    if (jstr_find(a1, &buf, &len) && mem_ok(a4, a3 + 1)) {
                        for (uint64_t i = 0; i < a3; i++) g_mem[a4 + i] = (a2 + i < len) ? g_mem[buf + a2 + i] : 0;
                        g_mem[a4 + a3] = 0;
                    }
                    return 0;
                }
            case 172: r[0] = jarr_new(a1, 8); return r[0];          /* NewObjectArray */
            case 173:                                               /* GetObjectArrayElement */
                { JArr *ja = jarr_find(a1); uint64_t v = 0; if (ja && a2 < ja->len && mem_ok(ja->buf + a2 * 8, 8)) memcpy(&v, g_mem + ja->buf + a2 * 8, 8); r[0] = v; return v; }
            case 174:                                               /* SetObjectArrayElement */
                { JArr *ja = jarr_find(a1); if (ja && a2 < ja->len && mem_ok(ja->buf + a2 * 8, 8)) memcpy(g_mem + ja->buf + a2 * 8, &a3, 8); return 0; }
            case 175: case 176: r[0] = jarr_new(a1, 1); return r[0]; /* NewBoolean/ByteArray */
            case 177: case 178: r[0] = jarr_new(a1, 2); return r[0]; /* NewChar/ShortArray */
            case 179: case 181: r[0] = jarr_new(a1, 4); return r[0]; /* NewInt/FloatArray */
            case 180: case 182: r[0] = jarr_new(a1, 8); return r[0]; /* NewLong/DoubleArray */
            case 183: case 184: case 185: case 186: case 187: case 188: case 189: case 190:
                {                                                       /* Get*ArrayElements */
                    JArr *ja = jarr_find(a1); if (!ja) { r[0] = 0; return 0; }
                    if (a2 && mem_ok(a2, 1)) g_mem[a2] = 1;
                    r[0] = ja->buf; return ja->buf;
                }
            case 191: case 192: case 193: case 194: case 195: case 196: case 197: case 198: return 0;
            case 199: case 200: case 201: case 202: case 203: case 204: case 205: case 206:
                { JArr *ja = jarr_find(a1); if (ja) jarr_out(ja, a2, a3, a4); return 0; } /* Get*ArrayRegion */
            case 207: case 208: case 209: case 210: case 211: case 212: case 213: case 214:
                { JArr *ja = jarr_find(a1); if (ja) jarr_in(ja, a2, a3, a4); return 0; }  /* Set*ArrayRegion */
            case 222:                                               /* GetPrimitiveArrayCritical */
                { JArr *ja = jarr_find(a1); if (!ja) { r[0] = 0; return 0; } if (a2 && mem_ok(a2, 1)) g_mem[a2] = 1; r[0] = ja->buf; return ja->buf; }
            case 223: return 0;                                     /* ReleasePrimitiveArrayCritical */
            case 226: r[0] = a1 ? a1 : jni_handle(); return r[0];   /* NewWeakGlobalRef */
            case 227: return 0;                                     /* DeleteWeakGlobalRef */
            case 215:                                               /* RegisterNatives(env,clazz,methods,n) */
                {
                    uint64_t cnt = a3; if (cnt > 64) cnt = 64;
                    if (mem_ok(a2, cnt * 24)) {
                        for (uint64_t i = 0; i < cnt; i++) {
                            uint64_t mp = a2 + i * 24, namep = 0, sigp = 0, fnp = 0;
                            memcpy(&namep, g_mem + mp, 8); memcpy(&sigp, g_mem + mp + 8, 8); memcpy(&fnp, g_mem + mp + 16, 8);
                            if (jnat_n < 2048) { jnat[jnat_n].clazz = a1; jnat[jnat_n].namep = namep; jnat[jnat_n].sigp = sigp; jnat[jnat_n].fnp = fnp; jnat_n++; }
                            if (getenv("RT_JNI_TRACE")) fprintf(stderr, "JNI RegisterNatives clazz=0x%llx name=\"%s\" sig=\"%s\" fn=0x%llx\n",
                                (unsigned long long)a1, mem_ok(namep, 1) ? (char *)(g_mem + namep) : "?", mem_ok(sigp, 1) ? (char *)(g_mem + sigp) : "?",
                                (unsigned long long)fnp);
                        }
                    }
                    return 0;
                }
            case 216: return 0;                                     /* UnregisterNatives */
            case 217: case 218: return 0;                           /* MonitorEnter/Exit */
            case 219: if (mem_ok(a1, 8)) wr64(a1, vm); return 0;    /* GetJavaVM */
            case 228: r[0] = 0; return 0;                           /* ExceptionCheck */
            case 229: case 230: case 231: return 0;                 /* DirectByteBuffer */
            default:
                {
                    int ck = jni_call_kind(slot);
                    if (ck >= 0) {
                        JMeth *jm = jmeth_find(a2);
                        const char *mn = (jm && mem_ok(jm->namep, 1)) ? (const char *)(g_mem + jm->namep) : "";
                        if (ck == 0) {
                            if (!strcmp(mn, "AndroidThunkJava_GetFontDirectory")) {
                                uint64_t p = emu_malloc(32);
                                if (p && mem_ok(p, 32)) strcpy((char *)(g_mem + p), "/system/fonts");
                                r[0] = jstr_new_from_gmem(p, 13); return r[0];
                            }
                            if (!strcmp(mn, "AndroidThunkJava_GetAndroidId")) {
                                uint64_t p = emu_malloc(32);
                                if (p && mem_ok(p, 32)) strcpy((char *)(g_mem + p), "0123456789abcdef");
                                r[0] = jstr_new_from_gmem(p, 16); return r[0];
                            }
                            if (!strcmp(mn, "AndroidThunkJava_GetMetaDataString") || !strcmp(mn, "AndroidThunkJava_ClipboardPaste")) { r[0] = 0; return 0; }
                            r[0] = jni_handle(); return r[0];
                        }
                        if (ck == 5) {
                            if (!strcmp(mn, "AndroidThunkJava_GetNetworkConnectionType")) { r[0] = 1; return 1; }
                            if (!strcmp(mn, "AndroidThunkJava_GetNativeDisplayRefreshRate")) { r[0] = 60; return 60; }
                            r[0] = 0; return 0;
                        }
                        if (ck == 1) {
                            if (!strcmp(mn, "AndroidThunkJava_SetNativeDisplayRefreshRate")) { r[0] = 1; return 1; }
                            r[0] = 0; return 0;
                        }
                        if (ck == 7 || ck == 8) { vl[0] = 0; vh[0] = 0; return 0; } /* float/double 0.0 */
                        r[0] = 0; return 0;
                    }
                    if (slot >= 145 && slot <= 162) { r[0] = 0; return 0; }
                    if (slot >= 172 && slot <= 214) { r[0] = 0; return 0; }
                    return 0;
                }
        }
    }
    return 0;
}

/* ---- hilos / mutex / cond / TLS keys (Win32) ---- */
static volatile int g_tbl_lock;
static void tbl_lock(void) { while (__atomic_exchange_n(&g_tbl_lock, 1, __ATOMIC_ACQUIRE)) SwitchToThread(); }
static void tbl_unlock(void) { __atomic_store_n(&g_tbl_lock, 0, __ATOMIC_RELEASE); }
static _Thread_local uint64_t tls_token;
#define MAX_RT_THREADS 64
typedef struct { int used, state, detached; uint64_t tok, start, arg; HANDLE h; DWORD tid, exitcode; } RtThread;
static RtThread g_threads[MAX_RT_THREADS];
static uint64_t g_thread_next = 0x70000001;
static DWORD WINAPI rt_thread_proc(LPVOID lp) {
    int idx = (int)(intptr_t)lp;
    RtThread *t = &g_threads[idx];
    tls_token = t->tok;
    uint64_t stk = emu_malloc(256 * 1024);
    if (stk) rt_set_sp((stk + 256 * 1024) & ~15ull);
    uint64_t tls = emu_malloc(0x1000);
    if (tls) rt_set_tp(tls + 0x800);
    uint64_t start = t->start, arg = t->arg;
    uint64_t ret = rt_invoke(start, arg, 0, 0, 0, 0, 0, 0, 0);
    tbl_lock();
    t->exitcode = (DWORD)ret; t->state = 2;
    int det = t->detached; HANDLE h = t->h;
    if (det) { t->used = 0; t->h = NULL; }
    tbl_unlock();
    if (det && h) CloseHandle(h);
    return (DWORD)ret;
}
#define MAX_RT_MX 256
typedef struct { uint64_t key; CRITICAL_SECTION cs; } RtMx;
static RtMx g_mx[MAX_RT_MX];
static int g_mx_n;
static CRITICAL_SECTION *mx_get(uint64_t key, int create) {
    tbl_lock();
    for (int i = 0; i < g_mx_n; i++) if (g_mx[i].key == key) { CRITICAL_SECTION *cs = &g_mx[i].cs; tbl_unlock(); return cs; }
    if (!create || g_mx_n >= MAX_RT_MX) { tbl_unlock(); return NULL; }
    int idx = g_mx_n++;
    g_mx[idx].key = key;
    InitializeCriticalSection(&g_mx[idx].cs);
    CRITICAL_SECTION *cs = &g_mx[idx].cs;
    tbl_unlock();
    return cs;
}
typedef struct { uint64_t key; CONDITION_VARIABLE cv; } RtCv;
static RtCv g_cv[128];
static int g_cv_n;
static CONDITION_VARIABLE *cv_get(uint64_t key, int create) {
    tbl_lock();
    for (int i = 0; i < g_cv_n; i++) if (g_cv[i].key == key) { CONDITION_VARIABLE *cv = &g_cv[i].cv; tbl_unlock(); return cv; }
    if (!create || g_cv_n >= 128) { tbl_unlock(); return NULL; }
    int idx = g_cv_n++;
    g_cv[idx].key = key;
    InitializeConditionVariable(&g_cv[idx].cv);
    CONDITION_VARIABLE *cv = &g_cv[idx].cv;
    tbl_unlock();
    return cv;
}

uint64_t ext_dispatch(uint64_t addr, uint64_t *r, uint64_t *vl, uint64_t *vh) {
    for (int pi = 0; pi < g_pltCount; pi++) if (g_pltAddr[pi] == addr) { addr = g_pltTarget[pi]; break; }
    if (addr >= HOST_BASE && addr - HOST_BASE < 0x10000) return jni_host_dispatch(addr - HOST_BASE, r, vl, vh);
    if (addr < EXT_BASE) return 0;
    uint64_t off = addr - EXT_BASE;
    if (off & 7) return 0;
    uint64_t idx = off >> 3;
    if (idx >= (uint64_t)g_extCount) return 0;
    const char *nm = g_extName[idx];
    uint64_t a0 = r[0], a1 = r[1], a2 = r[2], a3 = r[3], a4 = r[4], a5 = r[5], a6 = r[6], a7 = r[7], a8 = r[8];
    uint64_t ivl[8], ivh[8];
    for (int i = 0; i < 8; i++) { ivl[i] = vl[i]; ivh[i] = vh[i]; }
    for (int i = 0; i < 9; i++) r[i] = 0;
    for (int i = 0; i < 4; i++) { vl[i] = 0; vh[i] = 0; }
    (void)a3; (void)a4; (void)a5; (void)a6; (void)a7; (void)a8; (void)ivh;

    /* ---- memoria / strings ---- */
    if (!strcmp(nm, "memcpy") || !strcmp(nm, "__memcpy_chk")) { r[0] = emu_memcpy(a0, a1, a2); return r[0]; }
    if (!strcmp(nm, "memmove") || !strcmp(nm, "__memmove_chk")) { r[0] = emu_memcpy(a0, a1, a2); return r[0]; }
    if (!strcmp(nm, "memset") || !strcmp(nm, "__memset_chk")) { r[0] = emu_memset(a0, (int)(uint8_t)a1, a2); return r[0]; }
    if (!strcmp(nm, "memcmp")) { r[0] = (uint64_t)(int64_t)(mem_ok(a0, a2) && mem_ok(a1, a2) && a2 ? memcmp(g_mem + a0, g_mem + a1, (size_t)a2) : 0); return r[0]; }
    if (!strcmp(nm, "memchr")) {
        uint8_t c = (uint8_t)a1;
        for (uint64_t i = 0; i < a2; i++) if (c_get(a0, i) == c) { r[0] = a0 + i; return r[0]; }
        return 0;
    }
    if (!strcmp(nm, "strlen") || !strcmp(nm, "__strlen_chk")) { r[0] = c_len(a0); return r[0]; }
    if (!strcmp(nm, "strcmp")) { r[0] = (uint64_t)(int64_t)c_cmp(a0, a1); return r[0]; }
    if (!strcmp(nm, "strncmp")) { r[0] = (uint64_t)(int64_t)c_ncmp(a0, a1, a2); return r[0]; }
    if (!strcmp(nm, "strcasecmp")) {
        for (uint64_t i = 0;; i++) {
            int x = c_get(a0, i), y = c_get(a1, i);
            if (x >= 'A' && x <= 'Z') x += 32; if (y >= 'A' && y <= 'Z') y += 32;
            if (x != y) { r[0] = (uint64_t)(int64_t)(x - y); return r[0]; }
            if (!x) return 0;
        }
    }
    if (!strcmp(nm, "strcpy") || !strcmp(nm, "__strcpy_chk")) {
        uint64_t n = c_len(a1) + 1; emu_memcpy(a0, a1, n); r[0] = a0; return a0;
    }
    if (!strcmp(nm, "strncpy") || !strcmp(nm, "__strncpy_chk") || !strcmp(nm, "__strncpy_chk2")) {
        uint64_t n = c_len(a1); if (n >= a2) n = a2;
        emu_memcpy(a0, a1, n);
        if (n < a2) emu_memset(a0 + n, 0, a2 - n);
        r[0] = a0; return a0;
    }
    if (!strcmp(nm, "strcat") || !strcmp(nm, "__strcat_chk")) {
        uint64_t d = a0 + c_len(a0), s = a1, n = c_len(a1) + 1;
        emu_memcpy(d, s, n); r[0] = a0; return a0;
    }
    if (!strcmp(nm, "strncat") || !strcmp(nm, "__strncat_chk")) {
        uint64_t d = a0 + c_len(a0), n = c_len(a1); if (n > a2) n = a2;
        emu_memcpy(d, a1, n); if (mem_ok(d + n, 1)) g_mem[d + n] = 0; r[0] = a0; return a0;
    }
    if (!strcmp(nm, "strchr") || !strcmp(nm, "__strchr_chk")) {
        uint8_t c = (uint8_t)a1; uint64_t n = c_len(a0);
        for (uint64_t i = 0; i <= n; i++) if (c_get(a0, i) == c) { r[0] = a0 + i; return r[0]; }
        return 0;
    }
    if (!strcmp(nm, "strrchr") || !strcmp(nm, "__strrchr_chk")) {
        uint8_t c = (uint8_t)a1; uint64_t n = c_len(a0);
        for (uint64_t i = n + 1; i-- > 0;) if (c_get(a0, i) == c) { r[0] = a0 + i; return r[0]; }
        return 0;
    }
    if (!strcmp(nm, "strstr")) {
        uint64_t n = c_len(a1); if (!n) { r[0] = a0; return a0; }
        uint64_t m = c_len(a0);
        for (uint64_t i = 0; i + n <= m; i++) if (!c_ncmp(a0 + i, a1, n)) { r[0] = a0 + i; return r[0]; }
        return 0;
    }
    if (!strcmp(nm, "strdup")) {
        uint64_t n = c_len(a0) + 1; uint64_t p = emu_malloc(n);
        if (p) emu_memcpy(p, a0, n);
        r[0] = p; return p;
    }
    if (!strcmp(nm, "strtol") || !strcmp(nm, "atol")) { r[0] = (uint64_t)parse_int(a0, !strcmp(nm, "atol") ? 10 : (int)a2, !strcmp(nm, "atol") ? 0 : a1, 0, 1); return r[0]; }
    if (!strcmp(nm, "strtoul") || !strcmp(nm, "strtoull")) { r[0] = (uint64_t)parse_int(a0, a2 ? (int)a2 : 0, a1, 1, 1); return r[0]; }
    if (!strcmp(nm, "atoi")) { r[0] = (uint64_t)(int64_t)(int32_t)parse_int(a0, 10, 0, 0, 0); return r[0]; }
    if (!strcmp(nm, "strerror")) { r[0] = 0; return 0; }
    if (!strcmp(nm, "qsort")) {
        if (a2 == 0 || a1 < 2) return 0;
        qs_base = a0; qs_size = a2; qs_cmp = a3; qs_depth = 0;
        qs_rec(0, a1 - 1);
        return 0;
    }
    if (!strcmp(nm, "bsearch")) {
        uint64_t lo = 0, hi = a2;
        while (lo < hi) {
            uint64_t mid = lo + ((hi - lo) >> 1);
            uint64_t elem = a1 + mid * a3;
            int c = (int)(int64_t)rt_invoke(a4, a0, elem, 0, 0, 0, 0, 0, 0);
            if (c == 0) { r[0] = elem; return elem; }
            if (c < 0) hi = mid; else lo = mid + 1;
        }
        r[0] = 0; return 0;
    }
    if (!strcmp(nm, "pthread_once")) {
        if (mem_ok(a0, 4)) {
            uint32_t v; memcpy(&v, g_mem + a0, 4);
            if (!v) { v = 1; memcpy(g_mem + a0, &v, 4); rt_invoke(a1, 0, 0, 0, 0, 0, 0, 0, 0); }
        }
        r[0] = 0; return 0;
    }
    if (!strcmp(nm, "isspace")) { int c = (int)(uint8_t)a0; r[0] = (c == ' ' || c == '\t' || c == '\n' || c == '\r' || c == '\v' || c == '\f'); return r[0]; }
    if (!strcmp(nm, "iscntrl")) { int c = (int)(uint8_t)a0; r[0] = (c < 32 || c == 127); return r[0]; }
    if (!strcmp(nm, "iswdigit")) { int c = (int)a0; r[0] = (c >= '0' && c <= '9'); return r[0]; }
    if (!strcmp(nm, "iswalpha")) { int c = (int)a0; r[0] = ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')); return r[0]; }

    /* ---- heap ---- */
    if (!strcmp(nm, "malloc")) { r[0] = emu_malloc(a0); return r[0]; }
    if (!strcmp(nm, "calloc")) { r[0] = emu_calloc(a0, a1); return r[0]; }
    if (!strcmp(nm, "realloc")) { r[0] = emu_realloc(a0, a1); return r[0]; }
    if (!strcmp(nm, "free")) return 0;
    if (!strcmp(nm, "memalign")) { r[0] = emu_memalign(a0, a1); return r[0]; }
    if (!strcmp(nm, "posix_memalign")) {
        uint64_t p = emu_memalign(a1, a2); if (mem_ok(a0, 8)) { uint64_t z = p; memcpy(g_mem + a0, &z, 8); } r[0] = p ? 0 : 12; return r[0];
    }

    /* ---- stdio ---- */
    if (!strcmp(nm, "fopen")) {
        const char *path = mem_ok(a0, 1) ? (const char *)(g_mem + a0) : "";
        const char *mode = mem_ok(a1, 1) ? (const char *)(g_mem + a1) : "rb";
        r[0] = put_fp(fopen(path, mode)); return r[0];
    }
    if (!strcmp(nm, "fclose")) { FILE *f = get_fp(a0); r[0] = f ? (uint64_t)fclose(f) : 0; return r[0]; }
    if (!strcmp(nm, "fread")) {
        FILE *f = get_fp(a3); if (!f || !mem_ok(a0, a1 * a2)) return 0;
        r[0] = (uint64_t)fread(g_mem + a0, (size_t)a1, (size_t)a2, f); return r[0];
    }
    if (!strcmp(nm, "fwrite")) {
        FILE *f = get_fp(a3); if (!f) { r[0] = a2; return a2; }
        if (!mem_ok(a0, a1 * a2)) return 0;
        r[0] = (uint64_t)fwrite(g_mem + a0, (size_t)a1, (size_t)a2, f); return r[0];
    }
    if (!strcmp(nm, "fseek")) { FILE *f = get_fp(a0); r[0] = f ? (uint64_t)fseek(f, (long)(int64_t)a1, (int)a2) : 0; return r[0]; }
    if (!strcmp(nm, "fseeko")) { FILE *f = get_fp(a0); r[0] = f ? (uint64_t)_fseeki64(f, (long long)(int64_t)a1, (int)a2) : 0; return r[0]; }
    if (!strcmp(nm, "ftell")) { FILE *f = get_fp(a0); r[0] = f ? (uint64_t)(int64_t)ftell(f) : 0; return r[0]; }
    if (!strcmp(nm, "ftello")) { FILE *f = get_fp(a0); r[0] = f ? (uint64_t)(int64_t)_ftelli64(f) : 0; return r[0]; }
    if (!strcmp(nm, "fgets")) {
        FILE *f = get_fp(a2); if (!f || !mem_ok(a0, a1)) return 0;
        r[0] = fgets((char *)(g_mem + a0), (int)a1, f) ? a0 : 0; return r[0];
    }
    if (!strcmp(nm, "fputs")) { FILE *f = get_fp(a1); r[0] = f ? (uint64_t)fputs((const char *)(g_mem + a0), f) : 0; return r[0]; }
    if (!strcmp(nm, "fputc")) { FILE *f = get_fp(a1); r[0] = f ? (uint64_t)fputc((int)a0, f) : 0; return r[0]; }
    if (!strcmp(nm, "puts")) { r[0] = 0; return 0; }
    if (!strcmp(nm, "fflush")) { FILE *f = a0 ? get_fp(a0) : NULL; r[0] = a0 ? (f ? (uint64_t)fflush(f) : 0) : 0; return r[0]; }
    if (!strcmp(nm, "setvbuf")) { r[0] = 0; return 0; }
    if (!strcmp(nm, "snprintf") || !strcmp(nm, "sprintf") || !strcmp(nm, "vsnprintf") || !strcmp(nm, "vsprintf") ||
        !strcmp(nm, "__vsnprintf_chk") || !strcmp(nm, "__vsprintf_chk")) {
        if (nm[0] == 'v' || nm[2] == 'v') { if (mem_ok(a0, 1)) g_mem[a0] = 0; }
        else { if (a1 > 0 && mem_ok(a0, 1)) g_mem[a0] = 0; }
        r[0] = 0; return 0;
    }
    if (!strcmp(nm, "printf") || !strcmp(nm, "__android_log_print") || !strcmp(nm, "__android_log_write")) { r[0] = 0; return 0; }

    /* ---- AAssetManager / AAsset ---- */
    if (!strcmp(nm, "AAssetManager_fromJava")) { r[0] = 0xA55E7ULL; return r[0]; }
    if (!strcmp(nm, "AAssetManager_open")) {
        char hp[1024]; host_path_of(a1, 1, hp, sizeof(hp));
        FILE *f = fopen(hp, "rb");
        if (!f) { r[0] = 0; return 0; }
        fseek(f, 0, SEEK_END); long len = ftell(f); fseek(f, 0, SEEK_SET);
        if (len < 0) len = 0;
        uint64_t h = aas_next++;
        if (aas_n < 128) { aas[aas_n].h = h; aas[aas_n].f = f; aas[aas_n].len = (uint64_t)len; aas[aas_n].buf = 0; aas_n++; }
        r[0] = h; return h;
    }
    if (!strcmp(nm, "AAsset_getLength")) { AAssetE *e = aas_find(a0); r[0] = e ? e->len : 0; return r[0]; }
    if (!strcmp(nm, "AAsset_getBuffer")) {
        AAssetE *e = aas_find(a0);
        if (!e || !e->f || e->len == 0 || e->len > (16ULL << 20)) { r[0] = 0; return 0; }
        if (!e->buf) {
            uint64_t p = emu_malloc(e->len);
            if (p && mem_ok(p, e->len)) { fseek(e->f, 0, SEEK_SET); if (fread(g_mem + p, 1, (size_t)e->len, e->f) != e->len) p = 0; }
            e->buf = p;
        }
        r[0] = e->buf; return e->buf;
    }
    if (!strcmp(nm, "AAsset_close")) { AAssetE *e = aas_find(a0); if (e) { if (e->f) fclose(e->f); e->f = NULL; e->h = 0; } return 0; }
    if (!strcmp(nm, "AAsset_openFileDescriptor")) return (uint64_t)(int64_t)-1;
    if (!strcmp(nm, "AAssetManager_openDir") || !strcmp(nm, "AAssetDir_getNextFileName") || !strcmp(nm, "AAssetDir_close")) { r[0] = 0; return 0; }

    /* ---- ficheros POSIX basicos ---- */
    if (!strcmp(nm, "open")) { r[0] = emu_open_path(a0, a1); return r[0]; }
    if (!strcmp(nm, "__open_2")) { r[0] = emu_open_path(a0, a1); return r[0]; }
    if (!strcmp(nm, "read") || !strcmp(nm, "__read_chk")) {
        FILE *f = fd_get(a0); if (!f || !mem_ok(a1, a2)) { r[0] = (uint64_t)(int64_t)-1; return r[0]; }
        r[0] = (uint64_t)fread(g_mem + a1, 1, (size_t)a2, f); return r[0];
    }
    if (!strcmp(nm, "write") || !strcmp(nm, "__write_chk")) {
        if (a0 == 1 || a0 == 2) { if (mem_ok(a1, a2)) fwrite(g_mem + a1, 1, (size_t)a2, a0 == 1 ? stdout : stderr); r[0] = a2; return r[0]; }
        FILE *f = fd_get(a0); if (!f || !mem_ok(a1, a2)) { r[0] = (uint64_t)(int64_t)-1; return r[0]; }
        r[0] = (uint64_t)fwrite(g_mem + a1, 1, (size_t)a2, f); return r[0];
    }
    if (!strcmp(nm, "lseek")) {
        FILE *f = fd_get(a0); if (!f) { r[0] = (uint64_t)(int64_t)-1; return r[0]; }
        if (fseek(f, (long)(int64_t)a1, (int)a2) != 0) { r[0] = (uint64_t)(int64_t)-1; return r[0]; }
        r[0] = (uint64_t)(int64_t)ftell(f); return r[0];
    }
    if (!strcmp(nm, "close")) { FILE *f = fd_get(a0); if (f) { fclose(f); fdtab[a0] = NULL; r[0] = 0; } else r[0] = (uint64_t)(int64_t)-1; return r[0]; }
    if (!strcmp(nm, "fdatasync")) { r[0] = 0; return 0; }
    if (!strcmp(nm, "unlink")) { char hp[1024]; host_path_of(a0, 1, hp, sizeof(hp)); r[0] = (uint64_t)(int64_t)remove(hp); return r[0]; }
    if (!strcmp(nm, "access")) { char hp[1024]; host_path_of(a0, 1, hp, sizeof(hp)); r[0] = host_exists(hp) ? 0 : (uint64_t)(int64_t)-1; return r[0]; }
    if (!strcmp(nm, "stat")) {
        char hp[1024]; host_path_of(a0, 1, hp, sizeof(hp));
        struct stat st;
        if (stat(hp, &st) != 0) { r[0] = (uint64_t)(int64_t)-1; return r[0]; }
        uint32_t md = S_ISDIR(st.st_mode) ? 0040555u : 0100444u;
        fill_android_stat(a1, (uint64_t)(st.st_size > 0 ? st.st_size : 0), md, (uint64_t)st.st_ino);
        r[0] = 0; return 0;
    }
    if (!strcmp(nm, "fstat")) {
        FILE *f = fd_get(a0); if (!f) { r[0] = (uint64_t)(int64_t)-1; return r[0]; }
        long pos = ftell(f); fseek(f, 0, SEEK_END); long sz = ftell(f); fseek(f, pos, SEEK_SET);
        fill_android_stat(a1, (uint64_t)(sz > 0 ? sz : 0), 0100444u, 0x1000 + a0);
        r[0] = 0; return 0;
    }
    if (!strcmp(nm, "statfs")) { r[0] = (uint64_t)(int64_t)-1; return r[0]; }
    if (!strcmp(nm, "mmap")) { r[0] = (uint64_t)(int64_t)-1; return r[0]; }
    if (!strcmp(nm, "munmap")) { r[0] = 0; return 0; }
    if (!strcmp(nm, "pipe")) { r[0] = (uint64_t)(int64_t)-1; return r[0]; }
    if (!strcmp(nm, "opendir")) { r[0] = dir_open(a0); return r[0]; }
    if (!strcmp(nm, "readdir")) { r[0] = dir_read(a0); return r[0]; }
    if (!strcmp(nm, "closedir")) { r[0] = dir_close(a0); return r[0]; }
    if (!strcmp(nm, "mkdir")) {
        char hp[1024]; host_path_of(a0, 1, hp, sizeof(hp));
        for (char *p = hp; *p; p++) if (*p == '/') *p = '\\';
        r[0] = CreateDirectoryA(hp, NULL) ? 0 : (uint64_t)(int64_t)-1; return r[0];
    }
    if (!strcmp(nm, "rmdir")) {
        char hp[1024]; host_path_of(a0, 1, hp, sizeof(hp));
        for (char *p = hp; *p; p++) if (*p == '/') *p = '\\';
        r[0] = RemoveDirectoryA(hp) ? 0 : (uint64_t)(int64_t)-1; return r[0];
    }
    if (!strcmp(nm, "readlink")) { r[0] = (uint64_t)(int64_t)-1; return r[0]; }
    if (!strcmp(nm, "dlopen")) { r[0] = a0 ? 0x9001 : 0; return r[0]; }
    if (!strcmp(nm, "dlsym")) { r[0] = HOST_BASE + 0x3000 + ((a1 & 0x3f) << 3); return r[0]; }
    if (!strcmp(nm, "dlclose") || !strcmp(nm, "dlerror")) { r[0] = 0; return 0; }
    if (!strcmp(nm, "ALooper_prepare")) { r[0] = 0x9001; return r[0]; }
    if (!strcmp(nm, "ALooper_addFd")) { r[0] = 1; return r[0]; }
    if (!strcmp(nm, "ALooper_acquire") || !strcmp(nm, "ALooper_release") || !strcmp(nm, "ALooper_wake")) { r[0] = 0; return 0; }
    if (!strcmp(nm, "ALooper_pollAll")) {
        int32_t t = (int32_t)a0; DWORD ms = t < 0 ? 1 : (t > 16 ? 16 : (DWORD)t);
        if (ms) Sleep(ms);
        r[0] = (uint64_t)(int64_t)-3; /* ALOOPER_POLL_TIMEOUT */
        return r[0];
    }

    /* ---- errno / tiempo / azar / hilos ---- */
    if (!strcmp(nm, "__errno")) { r[0] = g_errnoAddr; return r[0]; }
    if (!strcmp(nm, "gettid")) { r[0] = (uint64_t)GetCurrentThreadId(); return r[0]; }
    if (!strcmp(nm, "getpid")) { r[0] = 1234; return r[0]; }
    if (!strcmp(nm, "pthread_self")) { if (!tls_token) tls_token = 1; r[0] = tls_token; return r[0]; }
    if (!strcmp(nm, "clock_gettime")) {
        time_ctr += 1000000;
        if (mem_ok(a1, 16)) { wr64(a1, time_ctr / 1000000000ULL); wr64(a1 + 8, time_ctr % 1000000000ULL); }
        r[0] = 0; return 0;
    }
    if (!strcmp(nm, "sleep")) return 0;
    if (!strcmp(nm, "srand")) { rng_state = a0; return 0; }
    if (!strcmp(nm, "rand")) { rng_state = rng_state * 1103515245ULL + 12345ULL; r[0] = (rng_state >> 16) & 0x7fff; return r[0]; }
    if (!strcmp(nm, "getentropy")) { if (a1 <= 256 && mem_ok(a0, a1)) memset(g_mem + a0, 0, (size_t)a1); r[0] = 0; return 0; }
    if (!strcmp(nm, "pthread_mutexattr_init") || !strcmp(nm, "pthread_mutexattr_settype") || !strcmp(nm, "pthread_mutexattr_destroy") ||
        !strcmp(nm, "pthread_attr_init") || !strcmp(nm, "pthread_attr_setdetachstate") || !strcmp(nm, "pthread_setname_np") ||
        !strcmp(nm, "pthread_attr_setstacksize") || !strcmp(nm, "pthread_attr_destroy") ||
        !strcmp(nm, "pthread_condattr_init") || !strcmp(nm, "pthread_condattr_destroy") ||
        !strcmp(nm, "pthread_getschedparam") || !strcmp(nm, "pthread_setschedparam")) { r[0] = 0; return 0; }
    if (!strcmp(nm, "pthread_equal")) { r[0] = (a0 == a1) ? 1 : 0; return r[0]; }
    if (!strcmp(nm, "pthread_exit")) { ExitThread((DWORD)(uintptr_t)a0); return 0; }
    if (!strcmp(nm, "pthread_mutex_init")) { mx_get(a0, 1); r[0] = 0; return 0; }
    if (!strcmp(nm, "pthread_mutex_destroy")) { r[0] = 0; return 0; }
    if (!strcmp(nm, "pthread_mutex_lock")) { CRITICAL_SECTION *cs = mx_get(a0, 1); if (cs) EnterCriticalSection(cs); r[0] = 0; return 0; }
    if (!strcmp(nm, "pthread_mutex_unlock")) { CRITICAL_SECTION *cs = mx_get(a0, 0); if (cs) LeaveCriticalSection(cs); r[0] = 0; return 0; }
    if (!strcmp(nm, "pthread_mutex_trylock")) { CRITICAL_SECTION *cs = mx_get(a0, 1); r[0] = cs ? (TryEnterCriticalSection(cs) ? 0 : 16) : 22; return r[0]; }
    if (!strcmp(nm, "pthread_rwlock_init")) { mx_get(a0, 1); r[0] = 0; return 0; }
    if (!strcmp(nm, "pthread_rwlock_destroy")) { r[0] = 0; return 0; }
    if (!strcmp(nm, "pthread_rwlock_rdlock") || !strcmp(nm, "pthread_rwlock_wrlock")) { CRITICAL_SECTION *cs = mx_get(a0, 1); if (cs) EnterCriticalSection(cs); r[0] = 0; return 0; }
    if (!strcmp(nm, "pthread_rwlock_unlock")) { CRITICAL_SECTION *cs = mx_get(a0, 0); if (cs) LeaveCriticalSection(cs); r[0] = 0; return 0; }
    if (!strcmp(nm, "pthread_cond_init")) { cv_get(a0, 1); r[0] = 0; return 0; }
    if (!strcmp(nm, "pthread_cond_destroy")) { r[0] = 0; return 0; }
    if (!strcmp(nm, "pthread_cond_broadcast")) { CONDITION_VARIABLE *cv = cv_get(a0, 1); if (cv) WakeAllConditionVariable(cv); r[0] = 0; return 0; }
    if (!strcmp(nm, "pthread_cond_signal")) { CONDITION_VARIABLE *cv = cv_get(a0, 1); if (cv) WakeConditionVariable(cv); r[0] = 0; return 0; }
    if (!strcmp(nm, "pthread_cond_wait")) {
        CONDITION_VARIABLE *cv = cv_get(a0, 1); CRITICAL_SECTION *cs = mx_get(a1, 1);
        if (cv && cs) SleepConditionVariableCS(cv, cs, INFINITE);
        r[0] = 0; return 0;
    }
    if (!strcmp(nm, "pthread_cond_timedwait")) {
        CONDITION_VARIABLE *cv = cv_get(a0, 1); CRITICAL_SECTION *cs = mx_get(a1, 1);
        BOOL ok = (cv && cs) ? SleepConditionVariableCS(cv, cs, 50) : FALSE;
        r[0] = ok ? 0 : 110; /* 0 o ETIMEDOUT */
        return r[0];
    }
    if (!strcmp(nm, "pthread_key_create")) {
        DWORD idx = TlsAlloc();
        if (idx == TLS_OUT_OF_INDEXES) { r[0] = 11; return 11; }
        if (mem_ok(a0, 4)) { uint32_t v = (uint32_t)idx; memcpy(g_mem + a0, &v, 4); }
        r[0] = 0; return 0;
    }
    if (!strcmp(nm, "pthread_key_delete")) { TlsFree((DWORD)a0); r[0] = 0; return 0; }
    if (!strcmp(nm, "pthread_getspecific")) { r[0] = (uint64_t)(uintptr_t)TlsGetValue((DWORD)a0); return r[0]; }
    if (!strcmp(nm, "pthread_setspecific")) { r[0] = TlsSetValue((DWORD)a0, (LPVOID)(uintptr_t)a1) ? 0 : 22; return r[0]; }
    if (!strcmp(nm, "pthread_create")) {
        int slot = -1; uint64_t tok = 0;
        tbl_lock();
        for (int i = 0; i < MAX_RT_THREADS; i++) if (!g_threads[i].used) { slot = i; break; }
        if (slot >= 0) {
            g_threads[slot].used = 1; g_threads[slot].state = 0; g_threads[slot].detached = 0;
            g_threads[slot].tok = g_thread_next++; g_threads[slot].start = a2; g_threads[slot].arg = a3;
            g_threads[slot].h = NULL; g_threads[slot].tid = 0; g_threads[slot].exitcode = 0;
            tok = g_threads[slot].tok;
        }
        tbl_unlock();
        if (slot < 0) { r[0] = 11; return 11; }
        DWORD tid = 0;
        HANDLE h = CreateThread(NULL, 0, rt_thread_proc, (LPVOID)(intptr_t)slot, 0, &tid);
        if (!h) { tbl_lock(); g_threads[slot].used = 0; tbl_unlock(); r[0] = 11; return 11; }
        tbl_lock(); g_threads[slot].h = h; g_threads[slot].tid = tid; g_threads[slot].state = 1; tbl_unlock();
        if (a0 && mem_ok(a0, 8)) wr64(a0, tok);
        r[0] = 0; return 0;
    }
    if (!strcmp(nm, "pthread_join")) {
        int slot = -1; HANDLE h = NULL;
        tbl_lock();
        for (int i = 0; i < MAX_RT_THREADS; i++) if (g_threads[i].used && g_threads[i].tok == a0) { slot = i; h = g_threads[i].h; break; }
        tbl_unlock();
        if (slot < 0) { r[0] = 3; return 3; }
        if (h) { WaitForSingleObject(h, INFINITE); DWORD ec = 0; GetExitCodeThread(h, &ec); CloseHandle(h); if (a1 && mem_ok(a1, 8)) wr64(a1, (uint64_t)ec); }
        tbl_lock(); g_threads[slot].used = 0; g_threads[slot].h = NULL; tbl_unlock();
        r[0] = 0; return 0;
    }
    if (!strcmp(nm, "pthread_detach")) {
        int slot = -1; HANDLE h = NULL; int done = 0;
        tbl_lock();
        for (int i = 0; i < MAX_RT_THREADS; i++) if (g_threads[i].used && g_threads[i].tok == a0) {
            slot = i; g_threads[i].detached = 1;
            if (g_threads[i].state == 2) { h = g_threads[i].h; g_threads[i].used = 0; g_threads[i].h = NULL; done = 1; }
            break;
        }
        tbl_unlock();
        if (done && h) CloseHandle(h);
        r[0] = slot >= 0 ? 0 : 3; return r[0];
    }
    if (!strcmp(nm, "longjmp")) { r[0] = a1; return a1; }
    if (!strcmp(nm, "setjmp")) { r[0] = 0; return 0; }

    /* ---- C++ runtime / libc++ ---- */
    if (!strcmp(nm, "__cxa_pure_virtual")) { r[0] = 0; return 0; }
    if (!strcmp(nm, "__cxa_guard_acquire")) {
        if (!mem_ok(a0, 1)) return 0;
        if (g_mem[a0]) return 0;
        g_mem[a0] = 1; r[0] = 1; return 1;
    }
    if (!strcmp(nm, "__cxa_guard_release")) return 0;
    if (!strcmp(nm, "__cxa_guard_abort")) { if (mem_ok(a0, 1)) g_mem[a0] = 0; return 0; }
    if (!strcmp(nm, "__cxa_atexit") || !strcmp(nm, "__cxa_finalize") || !strcmp(nm, "__register_atfork") ||
        !strcmp(nm, "__gxx_personality_v0") || !strcmp(nm, "__dynamic_cast") || !strcmp(nm, "__cxa_bad_typeid") ||
        !strcmp(nm, "_ZSt9terminatev") || !strcmp(nm, "_ZSt18uncaught_exceptionv") || !strcmp(nm, "__stack_chk_fail")) { r[0] = 0; return 0; }
    if (!strcmp(nm, "__cxa_begin_catch")) { r[0] = a0; return a0; }
    if (!strcmp(nm, "__system_property_get")) { if (mem_ok(a1, 1)) g_mem[a1] = 0; r[0] = 0; return 0; }
    if (!strcmp(nm, "_ZNSt6__ndk112__next_primeEm")) {
        uint64_t n = a0 < 2 ? 2 : a0;
        if ((n & 1) == 0 && n > 2) n++;
        for (;;) {
            int prime = 1;
            if (n == 2) prime = 1;
            else for (uint64_t d = 3; d * d <= n; d += 2) if (n % d == 0) { prime = 0; break; }
            if (prime) { r[0] = n; return n; }
            n += 2;
        }
    }
    if (!strcmp(nm, "_ZNSt6__ndk16chrono12steady_clock3nowEv") || !strcmp(nm, "_ZNSt6__ndk16chrono12system_clock3nowEv")) {
        time_ctr += 1000000; r[0] = time_ctr; return r[0];
    }
    if (!strcmp(nm, "_ZNSt6__ndk119__shared_weak_count12__add_sharedEv") || !strcmp(nm, "_ZNSt6__ndk119__shared_weak_count16__release_sharedEv") ||
        !strcmp(nm, "_ZNSt6__ndk119__shared_weak_count10__add_weakEv") || !strcmp(nm, "_ZNSt6__ndk119__shared_weak_count14__release_weakEv") ||
        !strcmp(nm, "_ZNSt6__ndk119__shared_weak_count4lockEv") || !strcmp(nm, "_ZNKSt6__ndk119__shared_weak_count13__get_deleterERKSt9type_info") ||
        !strcmp(nm, "_ZNSt6__ndk119__shared_weak_countD2Ev") ||
        !strcmp(nm, "_ZNSt6__ndk15mutex4lockEv") || !strcmp(nm, "_ZNSt6__ndk15mutex6unlockEv") || !strcmp(nm, "_ZNSt6__ndk15mutex8try_lockEv") ||
        !strcmp(nm, "_ZNSt6__ndk15mutexD1Ev") || !strcmp(nm, "_ZNSt6__ndk115recursive_mutexC1Ev") ||
        !strcmp(nm, "_ZNSt6__ndk115recursive_mutex4lockEv") || !strcmp(nm, "_ZNSt6__ndk115recursive_mutex6unlockEv") ||
        !strcmp(nm, "_ZNSt6__ndk118condition_variableC1Ev") || !strcmp(nm, "_ZNSt6__ndk118condition_variableD1Ev") ||
        !strcmp(nm, "_ZNSt6__ndk118condition_variableD2Ev") || !strcmp(nm, "_ZNSt6__ndk118condition_variable4waitERNS_11unique_lockINS_5mutexEEE") ||
        !strcmp(nm, "_ZNSt6__ndk118condition_variable10notify_oneEv") || !strcmp(nm, "_ZNSt6__ndk118condition_variable10notify_allEv") ||
        !strcmp(nm, "_ZNSt6__ndk118condition_variable15__do_timed_waitERNS_11unique_lockINS_5mutexEEENS_6chrono10time_pointINS5_12system_clockENS5_8durationIxNS_5ratioILl1ELl1000000000EEEEEEE") ||
        !strcmp(nm, "_ZNSt6__ndk16thread4joinEv") || !strcmp(nm, "_ZNSt6__ndk16thread6detachEv") || !strcmp(nm, "_ZNSt6__ndk16threadD1Ev") ||
        !strcmp(nm, "_ZNSt6__ndk111this_thread9sleep_forERKNS_6chrono8durationIxNS_5ratioILl1ELl1000000000EEEEE") ||
        !strcmp(nm, "_ZNSt6__ndk115__thread_structC1Ev") || !strcmp(nm, "_ZNSt6__ndk115__thread_structD1Ev") ||
        !strcmp(nm, "_ZNSt6__ndk119__thread_local_dataEv") || !strcmp(nm, "_ZNSt6__ndk120__throw_system_errorEiPKc") ||
        !strcmp(nm, "_ZNSt6__ndk16localeC1Ev") || !strcmp(nm, "_ZNSt6__ndk16localeC1ERKS0_") || !strcmp(nm, "_ZNSt6__ndk16localeD1Ev") ||
        !strcmp(nm, "_ZNKSt6__ndk16locale9use_facetERNS0_2idE") || !strcmp(nm, "_ZNKSt6__ndk16locale9has_facetERNS0_2idE") ||
        !strcmp(nm, "_ZNSt6__ndk18ios_base4initEPv") || !strcmp(nm, "_ZNSt6__ndk18ios_base5clearEj") ||
        !strcmp(nm, "_ZNKSt6__ndk18ios_base6getlocEv") || !strcmp(nm, "_ZNSt6__ndk18ios_baseD2Ev") ||
        !strcmp(nm, "_ZNSt11logic_errorC2EPKc") || !strcmp(nm, "_ZNKSt11logic_error4whatEv") ||
        !strcmp(nm, "_ZNSt6__ndk16chrono12system_clock9to_time_tERKNS0_10time_pointIS1_NS0_8durationIxNS_5ratioILl1ELl1000000EEEEEEE")) { r[0] = 0; return 0; }

    /* ---- math (args FP en v0..v7, retorno en v0) ---- */
#define MF1(name, fn) if (!strcmp(nm, name)) { vl[0] = f2b(fn(b2f(ivl[0]))); return 0; }
#define MF2(name, fn) if (!strcmp(nm, name)) { vl[0] = f2b(fn(b2f(ivl[0]), b2f(ivl[1]))); return 0; }
#define MD1(name, fn) if (!strcmp(nm, name)) { vl[0] = d2b(fn(b2d(ivl[0]))); return 0; }
#define MD2(name, fn) if (!strcmp(nm, name)) { vl[0] = d2b(fn(b2d(ivl[0]), b2d(ivl[1]))); return 0; }
    MF1("sinf", sinf) MF1("cosf", cosf) MF1("tanf", tanf) MF1("asinf", asinf) MF1("acosf", acosf) MF1("atanf", atanf)
    MF1("sinhf", sinhf) MF1("logf", logf) MF1("log10f", log10f) MF1("expf", expf) MF1("exp2f", exp2f)
    MF1("cbrtf", cbrtf) MF1("sqrtf", sqrtf)
    MF2("powf", powf) MF2("fmodf", fmodf) MF2("atan2f", atan2f)
    MD1("sin", sin) MD1("cos", cos) MD1("tan", tan) MD1("asin", asin) MD1("acos", acos) MD1("atan", atan)
    MD1("sinh", sinh) MD1("log", log) MD1("log10", log10) MD1("exp", exp) MD1("exp2", exp2) MD1("cbrt", cbrt) MD1("sqrt", sqrt)
    MD2("pow", pow) MD2("fmod", fmod) MD2("atan2", atan2)
    if (!strcmp(nm, "ldexpf")) { vl[0] = f2b(ldexpf(b2f(ivl[0]), (int)a0)); return 0; }
    if (!strcmp(nm, "ldexp")) { vl[0] = d2b(ldexp(b2d(ivl[0]), (int)a0)); return 0; }
    if (!strcmp(nm, "sincosf")) { float s = sinf(b2f(ivl[0])), c = cosf(b2f(ivl[0])); wr32(a0, (uint32_t)f2b(s)); wr32(a1, (uint32_t)f2b(c)); return 0; }
    if (!strcmp(nm, "sincos")) { double s = sin(b2d(ivl[0])), c = cos(b2d(ivl[0])); wr64(a0, d2b(s)); wr64(a1, d2b(c)); return 0; }
    if (!strcmp(nm, "__isnanf") || !strcmp(nm, "isnanf")) { r[0] = isnan(b2f(ivl[0])) ? 1 : 0; return r[0]; }
    if (!strcmp(nm, "isnan")) { r[0] = isnan(b2d(ivl[0])) ? 1 : 0; return r[0]; }
#undef MF1
#undef MF2
#undef MD1
#undef MD2

    /* ---- plataforma: no-op seguro por defecto ---- */
    return 0;
}
