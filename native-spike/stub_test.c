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
extern int rt_jni_native_count(void);
extern uint64_t rt_jni_native_field(int i, int which);
extern int rt_jni_field_count(void);
extern uint64_t rt_jni_field_value(int i);
extern int rt_jni_method_count(void);
extern uint64_t rt_jni_method_field(int i, int which);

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

    /* arrays JNI: NewIntArray, SetIntArrayRegion, GetIntArrayRegion, GetArrayLength, GetIntArrayElements */
    const uint64_t JSRC = 0x7a33400, JDAT = 0x7a33440;
    int vals[4] = {10, 20, 30, 40};
    memcpy(g_mem + JSRC, vals, sizeof(vals));
    memset(r, 0, sizeof(r)); r[0] = env; r[1] = 4;
    ext_dispatch(HOSTENV + 179 * 8, r, vl, vh);
    uint64_t arr = r[0];
    memset(r, 0, sizeof(r)); r[0] = env; r[1] = arr; r[2] = 0; r[3] = 4; r[4] = JSRC;
    ext_dispatch(HOSTENV + 211 * 8, r, vl, vh);
    memset(r, 0, sizeof(r)); r[0] = env; r[1] = arr; r[2] = 0; r[3] = 4; r[4] = JDAT;
    ext_dispatch(HOSTENV + 203 * 8, r, vl, vh);
    int got[4]; memcpy(got, g_mem + JDAT, sizeof(got));
    memset(r, 0, sizeof(r)); r[0] = env; r[1] = arr;
    ext_dispatch(HOSTENV + 171 * 8, r, vl, vh);
    uint64_t alen = r[0];
    memset(r, 0, sizeof(r)); r[0] = env; r[1] = arr; r[2] = 0;
    ext_dispatch(HOSTENV + 187 * 8, r, vl, vh);
    int elem0 = 0; if (r[0]) memcpy(&elem0, g_mem + r[0], 4);
    printf("jni_arr: handle=0x%llx len=%llu out=%d,%d,%d,%d elem0=%d\n",
        (unsigned long long)arr, (unsigned long long)alen, got[0], got[1], got[2], got[3], elem0);

    /* RegisterNatives con 2 metodos */
    const uint64_t JM = 0x7a33600, JN = 0x7a33700, JS = 0x7a33720;
    putstr(JN, "nativeFoo"); putstr(JS, "(II)V");
    uint64_t meth[6] = {JN, JS, 0x3a73678ULL, JN + 0x40, JS + 0x40, 0x3aeee94ULL};
    putstr(JN + 0x40, "nativeBar"); putstr(JS + 0x40, "()V");
    memcpy(g_mem + JM, meth, sizeof(meth));
    memset(r, 0, sizeof(r)); r[0] = env; r[1] = 0x999; r[2] = JM; r[3] = 2;
    ext_dispatch(HOSTENV + 215 * 8, r, vl, vh);
    int nc = rt_jni_native_count();
    printf("jni_nat: count=%d m0=%s fn0=0x%llx m1=%s fn1=0x%llx\n", nc,
        (char *)(g_mem + rt_jni_native_field(nc - 2, 1)), (unsigned long long)rt_jni_native_field(nc - 2, 3),
        (char *)(g_mem + rt_jni_native_field(nc - 1, 1)), (unsigned long long)rt_jni_native_field(nc - 1, 3));

    /* campos JNI: instancia int, estatico int, float en v0; metadatos de metodo */
    putstr(JS + 0x80, "I");
    memset(r, 0, sizeof(r)); r[0] = env; r[1] = 0x555; r[2] = JN; r[3] = JS + 0x80;
    ext_dispatch(HOSTENV + 94 * 8, r, vl, vh);
    uint64_t fid = r[0];
    memset(r, 0, sizeof(r)); r[0] = env; r[1] = 0x777; r[2] = fid; r[3] = 0x12345678;
    ext_dispatch(HOSTENV + 109 * 8, r, vl, vh); /* SetIntField */
    memset(r, 0, sizeof(r)); r[0] = env; r[1] = 0x777; r[2] = fid;
    ext_dispatch(HOSTENV + 100 * 8, r, vl, vh); /* GetIntField */
    int gi = (int)(int64_t)r[0];
    memset(r, 0, sizeof(r)); r[0] = env; r[1] = 0x555; r[2] = JN + 0x40; r[3] = JS + 0x80;
    ext_dispatch(HOSTENV + 144 * 8, r, vl, vh); /* GetStaticFieldID */
    uint64_t sfid = r[0];
    memset(r, 0, sizeof(r)); r[0] = env; r[1] = 0x555; r[2] = sfid; r[3] = 42;
    ext_dispatch(HOSTENV + 159 * 8, r, vl, vh); /* SetStaticIntField */
    memset(r, 0, sizeof(r)); r[0] = env; r[1] = 0x555; r[2] = sfid;
    ext_dispatch(HOSTENV + 150 * 8, r, vl, vh); /* GetStaticIntField */
    int sgi = (int)(int64_t)r[0];
    putstr(JS + 0x90, "F");
    memset(r, 0, sizeof(r)); r[0] = env; r[1] = 0x555; r[2] = JN + 0x60; r[3] = JS + 0x90;
    ext_dispatch(HOSTENV + 94 * 8, r, vl, vh);
    uint64_t ffid = r[0];
    memset(r, 0, sizeof(r)); vl[0] = 0; vh[0] = 0;
    r[0] = env; r[1] = 0x777; r[2] = ffid; r[3] = 0x3fc00000; /* 1.5f bits */
    ext_dispatch(HOSTENV + 111 * 8, r, vl, vh); /* SetFloatField */
    memset(r, 0, sizeof(r)); vl[0] = 0; vh[0] = 0;
    r[0] = env; r[1] = 0x777; r[2] = ffid;
    ext_dispatch(HOSTENV + 102 * 8, r, vl, vh); /* GetFloatField */
    printf("jni_fld: count=%d int=%x static=%d fbits=%llx\n", rt_jni_field_count(), gi, sgi, (unsigned long long)vl[0]);
    putstr(JN + 0x80, "someMethod"); putstr(JS + 0xa0, "(II)I");
    memset(r, 0, sizeof(r)); r[0] = env; r[1] = 0x555; r[2] = JN + 0x80; r[3] = JS + 0xa0;
    ext_dispatch(HOSTENV + 33 * 8, r, vl, vh); /* GetMethodID */
    uint64_t mh = r[0]; int mc = rt_jni_method_count();
    printf("jni_mth: count=%d h=0x%llx name=%s sig=%s\n", mc, (unsigned long long)rt_jni_method_field(mc - 1, 0),
        (char *)(g_mem + rt_jni_method_field(mc - 1, 1)), (char *)(g_mem + rt_jni_method_field(mc - 1, 2)));
    (void)mh;

    /* Call*Method con despacho por nombre: GetFontDirectory (objeto/string) y GetNetworkConnectionType (int) */
    putstr(JN + 0x100, "AndroidThunkJava_GetFontDirectory"); putstr(JS + 0xb0, "()Ljava/lang/String;");
    memset(r, 0, sizeof(r)); r[0] = env; r[1] = 0x555; r[2] = JN + 0x100; r[3] = JS + 0xb0;
    ext_dispatch(HOSTENV + 33 * 8, r, vl, vh);
    uint64_t midFont = r[0];
    memset(r, 0, sizeof(r)); r[0] = env; r[1] = 0x777; r[2] = midFont;
    ext_dispatch(HOSTENV + 34 * 8, r, vl, vh); /* CallObjectMethod */
    uint64_t jfont = r[0];
    memset(r, 0, sizeof(r)); r[0] = env; r[1] = jfont; r[2] = 0;
    ext_dispatch(HOSTENV + 169 * 8, r, vl, vh); /* GetStringUTFChars */
    printf("jni_call: fontHandle=0x%llx fontDir=\"%s\"\n", (unsigned long long)jfont, r[0] ? (char *)(g_mem + r[0]) : "(null)");
    putstr(JN + 0x140, "AndroidThunkJava_GetNetworkConnectionType"); putstr(JS + 0xc0, "()I");
    memset(r, 0, sizeof(r)); r[0] = env; r[1] = 0x555; r[2] = JN + 0x140; r[3] = JS + 0xc0;
    ext_dispatch(HOSTENV + 33 * 8, r, vl, vh);
    uint64_t midNet = r[0];
    memset(r, 0, sizeof(r)); r[0] = env; r[1] = 0x777; r[2] = midNet;
    ext_dispatch(HOSTENV + 49 * 8, r, vl, vh); /* CallIntMethod */
    printf("jni_call: netType=%lld\n", (long long)r[0]);

    /* mas thunks: refresh rate (int 60), gamepad (bool 0), AndroidId (jstring) */
    putstr(JN + 0x180, "AndroidThunkJava_GetNativeDisplayRefreshRate"); putstr(JS + 0xd0, "()I");
    memset(r, 0, sizeof(r)); r[0] = env; r[1] = 0x555; r[2] = JN + 0x180; r[3] = JS + 0xd0;
    ext_dispatch(HOSTENV + 33 * 8, r, vl, vh); uint64_t midRate = r[0];
    memset(r, 0, sizeof(r)); r[0] = env; r[1] = 0x777; r[2] = midRate;
    ext_dispatch(HOSTENV + 49 * 8, r, vl, vh); int rate = (int)(int64_t)r[0];
    putstr(JN + 0x1c0, "AndroidThunkJava_IsGamepadAttached"); putstr(JS + 0xe0, "()Z");
    memset(r, 0, sizeof(r)); r[0] = env; r[1] = 0x555; r[2] = JN + 0x1c0; r[3] = JS + 0xe0;
    ext_dispatch(HOSTENV + 33 * 8, r, vl, vh); uint64_t midPad = r[0];
    memset(r, 0, sizeof(r)); r[0] = env; r[1] = 0x777; r[2] = midPad;
    ext_dispatch(HOSTENV + 37 * 8, r, vl, vh); int pad = (int)(int64_t)r[0];
    putstr(JN + 0x200, "AndroidThunkJava_GetAndroidId"); putstr(JS + 0xf0, "()Ljava/lang/String;");
    memset(r, 0, sizeof(r)); r[0] = env; r[1] = 0x555; r[2] = JN + 0x200; r[3] = JS + 0xf0;
    ext_dispatch(HOSTENV + 33 * 8, r, vl, vh); uint64_t midId = r[0];
    memset(r, 0, sizeof(r)); r[0] = env; r[1] = 0x777; r[2] = midId;
    ext_dispatch(HOSTENV + 34 * 8, r, vl, vh); uint64_t jid = r[0];
    memset(r, 0, sizeof(r)); r[0] = env; r[1] = jid; r[2] = 0;
    ext_dispatch(HOSTENV + 169 * 8, r, vl, vh);
    printf("jni_thunk: rate=%d gamepad=%d androidId=\"%s\"\n", rate, pad, r[0] ? (char *)(g_mem + r[0]) : "(null)");

    /* AAsset + POSIX open/read/close sobre UE4CommandLine.txt */
    const uint64_t AP = 0x7a33800, ABUF = 0x7a33900;
    putstr(AP, "UE4CommandLine.txt");
    memset(r, 0, sizeof(r)); r[0] = env; r[1] = 0x777;
    ext_dispatch(0x1000001c8ULL, r, vl, vh); /* AAssetManager_fromJava */
    uint64_t mgr = r[0];
    memset(r, 0, sizeof(r)); r[0] = mgr; r[1] = AP; r[2] = 0;
    ext_dispatch(0x100000228ULL, r, vl, vh); /* AAssetManager_open */
    uint64_t a = r[0];
    memset(r, 0, sizeof(r)); r[0] = a;
    ext_dispatch(0x100000238ULL, r, vl, vh); /* AAsset_getLength */
    uint64_t aslen = r[0];
    memset(r, 0, sizeof(r)); r[0] = a;
    ext_dispatch(0x100000230ULL, r, vl, vh); /* AAsset_getBuffer */
    uint64_t abuf = r[0];
    printf("asset: mgr=0x%llx a=0x%llx len=%llu buf=\"%s\"\n", (unsigned long long)mgr, (unsigned long long)a,
        (unsigned long long)aslen, abuf ? (char *)(g_mem + abuf) : "(null)");
    memset(r, 0, sizeof(r)); r[0] = a;
    ext_dispatch(0x100000248ULL, r, vl, vh); /* AAsset_close */
    memset(r, 0, sizeof(r)); r[0] = AP; r[1] = 0;
    ext_dispatch(0x1000004b0ULL, r, vl, vh); /* open */
    int fd = (int)(int64_t)r[0];
    memset(r, 0, sizeof(r)); r[0] = (uint64_t)fd; r[1] = ABUF; r[2] = 64;
    ext_dispatch(0x100000378ULL, r, vl, vh); /* read */
    uint64_t nread = r[0];
    g_mem[ABUF + nread] = 0;
    printf("posix: fd=%d nread=%llu data=\"%s\"\n", fd, (unsigned long long)nread, (char *)(g_mem + ABUF));
    memset(r, 0, sizeof(r)); r[0] = (uint64_t)fd; r[1] = 0; r[2] = 0;
    ext_dispatch(0x1000004b8ULL, r, vl, vh); /* lseek */
    memset(r, 0, sizeof(r)); r[0] = (uint64_t)fd;
    ext_dispatch(0x1000003e0ULL, r, vl, vh); /* close */

    /* stat / fstat con struct stat Android arm64 (128 bytes) */
    const uint64_t STBUF = 0x7a33a00, STBUF2 = 0x7a33a80;
    memset(g_mem + STBUF, 0, 128); memset(g_mem + STBUF2, 0, 128);
    memset(r, 0, sizeof(r)); r[0] = AP; r[1] = STBUF;
    ext_dispatch(0x1000006a8ULL, r, vl, vh); /* stat */
    int st_rc = (int)(int64_t)r[0];
    uint64_t st_size = 0; uint32_t st_mode = 0; uint32_t st_nlink = 0; uint32_t st_blksize = 0;
    memcpy(&st_size, g_mem + STBUF + 48, 8); memcpy(&st_mode, g_mem + STBUF + 16, 4);
    memcpy(&st_nlink, g_mem + STBUF + 20, 4); memcpy(&st_blksize, g_mem + STBUF + 56, 4);
    memset(r, 0, sizeof(r)); r[0] = AP; r[1] = 0;
    ext_dispatch(0x1000004b0ULL, r, vl, vh); int fd2 = (int)(int64_t)r[0];
    memset(r, 0, sizeof(r)); r[0] = (uint64_t)fd2; r[1] = STBUF2;
    ext_dispatch(0x100001150ULL, r, vl, vh); /* fstat */
    int fst_rc = (int)(int64_t)r[0];
    uint64_t fst_size = 0; uint32_t fst_mode = 0;
    memcpy(&fst_size, g_mem + STBUF2 + 48, 8); memcpy(&fst_mode, g_mem + STBUF2 + 16, 4);
    memset(r, 0, sizeof(r)); r[0] = (uint64_t)fd2;
    ext_dispatch(0x1000003e0ULL, r, vl, vh); /* close */
    printf("stat: rc=%d size=%llu mode=0%o nlink=%u blksize=%u | fstat: rc=%d size=%llu mode=0%o\n",
        st_rc, (unsigned long long)st_size, st_mode, st_nlink, st_blksize, fst_rc, (unsigned long long)fst_size, fst_mode);
    putstr(AP, "assets");
    memset(g_mem + STBUF, 0, 128);
    memset(r, 0, sizeof(r)); r[0] = AP; r[1] = STBUF;
    ext_dispatch(0x1000006a8ULL, r, vl, vh); /* stat("assets") */
    int dst_rc = (int)(int64_t)r[0]; uint32_t dst_mode = 0;
    memcpy(&dst_mode, g_mem + STBUF + 16, 4);
    printf("dstat: rc=%d mode=0%o\n", dst_rc, dst_mode);

    /* opendir/readdir/closedir sobre assets */
    memset(r, 0, sizeof(r)); r[0] = AP; /* AP = "assets" */
    ext_dispatch(0x100000700ULL, r, vl, vh); /* opendir */
    uint64_t dir = r[0]; int nent = 0, has_obb = 0, has_cmd = 0;
    char firstNames[256] = {0};
    if (dir) {
        for (int k = 0; k < 64; k++) {
            memset(r, 0, sizeof(r)); r[0] = dir;
            ext_dispatch(0x100000708ULL, r, vl, vh); /* readdir */
            if (!r[0]) break;
            const char *nm = (const char *)(g_mem + r[0] + 19);
            if (strstr(nm, "main.obb.png")) has_obb = 1;
            if (strstr(nm, "UE4CommandLine.txt")) has_cmd = 1;
            if (k < 3) { if (firstNames[0]) strcat(firstNames, ","); strcat(firstNames, nm); }
            nent++;
        }
        memset(r, 0, sizeof(r)); r[0] = dir;
        ext_dispatch(0x100000710ULL, r, vl, vh); /* closedir */
    }
    printf("dir: tok=0x%llx n=%d obb=%d cmd=%d sample=[%s]\n", (unsigned long long)dir, nent, has_obb, has_cmd, firstNames);
    return 0;
}
