/* Runtime de memoria real para el port: carga libUE4.so en memoria plana (base 0) y aplica relocaciones */
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#define EXT_BASE 0x100000000ULL
#define MAX_EXT 2048

uint8_t *g_mem;
uint64_t g_memSize;
uint64_t g_imageSize;
uint64_t g_tlsBase, g_errnoAddr;
uint64_t g_heapBase, g_heapSize, g_heapCur;
uint64_t g_pltAddr[1024], g_pltTarget[1024];
int g_pltCount;
uint64_t g_extAddr[MAX_EXT];
char *g_extName[MAX_EXT];
int g_extCount;
int g_nRelative, g_nExtRel;

static uint16_t rd16(const uint8_t *p) { uint16_t v; memcpy(&v, p, 2); return v; }
static uint32_t rd32(const uint8_t *p) { uint32_t v; memcpy(&v, p, 4); return v; }
static uint64_t rd64(const uint8_t *p) { uint64_t v; memcpy(&v, p, 8); return v; }

static int extIndex(const char *name) {
    for (int i = 0; i < g_extCount; i++) if (strcmp(g_extName[i], name) == 0) return i;
    if (g_extCount >= MAX_EXT) return -1;
    int i = g_extCount++;
    g_extName[i] = (char *)malloc(strlen(name) + 1);
    strcpy(g_extName[i], name);
    g_extAddr[i] = EXT_BASE + (uint64_t)i * 8;
    return i;
}

int rt_load(const char *path) {
    memset(&g_extCount, 0, sizeof(int)); g_nRelative = g_nExtRel = 0; g_extCount = 0;
    FILE *f = fopen(path, "rb");
    if (!f) { perror("fopen"); return -1; }
    uint8_t eh[64];
    if (fread(eh, 1, 64, f) != 64) { fclose(f); return -1; }
    if (!(eh[0] == 0x7f && eh[1] == 'E' && eh[2] == 'L' && eh[3] == 'F')) { fclose(f); return -1; }
    uint64_t phoff = rd64(eh + 32); uint16_t phent = rd16(eh + 54), phnum = rd16(eh + 56);
    uint64_t shoff = rd64(eh + 40); uint16_t shent = rd16(eh + 58), shnum = rd16(eh + 60), shstrndx = rd16(eh + 62);
    uint8_t *ph = (uint8_t *)malloc((size_t)phent * phnum);
    if (!ph) { fclose(f); return -1; }
    fseek(f, (long)phoff, SEEK_SET);
    if (fread(ph, phent, phnum, f) != phnum) { free(ph); fclose(f); return -1; }
    uint64_t maxEnd = 0;
    for (int i = 0; i < phnum; i++) {
        uint8_t *p = ph + (size_t)i * phent;
        if (rd32(p) != 1) continue;
        uint64_t vaddr = rd64(p + 16), memsz = rd64(p + 40);
        if (vaddr + memsz > maxEnd) maxEnd = vaddr + memsz;
    }
    if (maxEnd == 0) { free(ph); fclose(f); return -1; }
    g_imageSize = maxEnd;
    uint64_t imgEnd = (maxEnd + 0xfffULL) & ~0xfffULL;
    g_tlsBase = imgEnd + 0x10000ULL;   /* centro de un bloque TLS de 128 KiB */
    g_errnoAddr = imgEnd + 0x20000ULL;
    g_heapBase = imgEnd + 0x21000ULL;
    g_heapSize = 16ULL << 20;
    g_heapCur = g_heapBase;
    uint64_t stackBase = g_heapBase + g_heapSize;
    uint64_t total = stackBase + (4ULL << 20);
    g_mem = (uint8_t *)calloc(1, (size_t)total);
    g_memSize = total;
    if (!g_mem) { free(ph); fclose(f); return -1; }
    for (int i = 0; i < phnum; i++) {
        uint8_t *p = ph + (size_t)i * phent;
        if (rd32(p) != 1) continue;
        uint64_t off = rd64(p + 8), vaddr = rd64(p + 16), filesz = rd64(p + 32);
        if (filesz == 0) continue;
        fseek(f, (long)off, SEEK_SET);
        if (fread(g_mem + vaddr, 1, (size_t)filesz, f) != filesz) { free(ph); fclose(f); return -1; }
    }
    free(ph);
    uint8_t *sh = (uint8_t *)malloc((size_t)shent * shnum);
    fseek(f, (long)shoff, SEEK_SET);
    if (fread(sh, shent, shnum, f) != shnum) { free(sh); fclose(f); return -1; }
    uint8_t *shstr = sh + (size_t)shstrndx * shent;
    uint64_t shstrOff = rd64(shstr + 24), shstrSize = rd64(shstr + 32);
    char *strtab = (char *)malloc((size_t)shstrSize);
    fseek(f, (long)shstrOff, SEEK_SET);
    if (fread(strtab, 1, (size_t)shstrSize, f) != shstrSize) { free(strtab); free(sh); fclose(f); return -1; }
    uint64_t relaDynOff = 0, relaDynSize = 0, relaPltOff = 0, relaPltSize = 0;
    uint64_t dynsymOff = 0, dynsymEnt = 24, dynstrAddr = 0;
    uint64_t pltAddr = 0, pltSize = 0;
    for (int i = 0; i < shnum; i++) {
        uint8_t *s = sh + (size_t)i * shent;
        const char *name = strtab + rd32(s);
        uint64_t off = rd64(s + 24), size = rd64(s + 32);
        if (strcmp(name, ".rela.dyn") == 0) { relaDynOff = off; relaDynSize = size; }
        else if (strcmp(name, ".rela.plt") == 0) { relaPltOff = off; relaPltSize = size; }
        else if (strcmp(name, ".dynsym") == 0) { dynsymOff = off; dynsymEnt = rd64(s + 56); }
        else if (strcmp(name, ".dynstr") == 0) dynstrAddr = rd64(s + 16);
        else if (strcmp(name, ".plt") == 0) { pltAddr = rd64(s + 16); pltSize = size; }
    }
    const char *dynstr = (const char *)(g_mem + dynstrAddr);
    for (int pass = 0; pass < 2; pass++) {
        uint64_t roff = pass == 0 ? relaDynOff : relaPltOff;
        uint64_t rsize = pass == 0 ? relaDynSize : relaPltSize;
        uint64_t n = rsize / 24;
        uint8_t *rel = (uint8_t *)malloc((size_t)(rsize ? rsize : 1));
        if (rsize) { fseek(f, (long)roff, SEEK_SET); if (fread(rel, 1, (size_t)rsize, f) != rsize) { free(rel); free(strtab); free(sh); fclose(f); return -1; } }
        for (uint64_t k = 0; k < n; k++) {
            uint8_t *r = rel + k * 24;
            uint64_t r_off = rd64(r), r_info = rd64(r + 8);
            uint32_t type = (uint32_t)r_info, sym = (uint32_t)(r_info >> 32);
            int64_t addend = (int64_t)rd64(r + 16);
            if (type == 1027) {
                uint64_t val = (uint64_t)addend;
                memcpy(g_mem + r_off, &val, 8);
                g_nRelative++;
            } else if (type == 257 || type == 1025 || type == 1026) {
                uint32_t nameoff = rd32(g_mem + dynsymOff + (uint64_t)sym * dynsymEnt);
                const char *nm = dynstr + nameoff;
                int idx = extIndex(nm);
                if (idx < 0) { free(rel); free(strtab); free(sh); fclose(f); return -1; }
                uint64_t val = g_extAddr[idx] + (type == 257 ? (uint64_t)addend : 0);
                memcpy(g_mem + r_off, &val, 8);
                g_nExtRel++;
            }
        }
        free(rel);
    }
    g_pltCount = 0;
    if (pltAddr && pltSize >= 32) {
        for (uint64_t e = pltAddr + 32; e + 16 <= pltAddr + pltSize && g_pltCount < 1024; e += 16) {
            uint32_t w0 = rd32(g_mem + e), w1 = rd32(g_mem + e + 4);
            if ((w0 & 0x9F00001Fu) != 0x90000010u) continue; /* adrp x16 */
            int64_t immlo = (w0 >> 29) & 3;
            int64_t immhi = (w0 >> 5) & 0x7FFFF;
            int64_t imm = (immhi << 2) | immlo;
            if (imm & 0x100000) imm |= ~0x1FFFFFLL;
            uint64_t page = ((e & ~0xfffULL) + ((uint64_t)imm << 12)) & ~0xfffULL;
            if ((w1 & 0xFFC00000u) != 0xF9400000u) continue; /* ldr x17,[x16,#imm] */
            if (((w1 >> 5) & 31) != 16 || (w1 & 31) != 17) continue;
            uint64_t off = ((w1 >> 10) & 0xFFF) * 8;
            uint64_t slot = page + off;
            if (slot + 8 <= g_memSize) {
                uint64_t tgt = rd64(g_mem + slot);
                g_pltAddr[g_pltCount] = e;
                g_pltTarget[g_pltCount] = tgt;
                g_pltCount++;
            }
        }
    }
    free(strtab); free(sh); fclose(f);
    return 0;
}

#ifdef RT_MAIN
static uint64_t fnv(const uint8_t *p, size_t n) {
    uint64_t h = 1469598103934665603ULL;
    for (size_t i = 0; i < n; i++) { h ^= p[i]; h *= 1099511628211ULL; }
    return h;
}
int main(int argc, char **argv) {
    if (argc < 2) return 1;
    if (rt_load(argv[1]) != 0) return 1;
    printf("memSize=0x%llx extra=0x%llx tls=0x%llx heap=0x%llx relative=%d extRel=%d extDistinct=%d fnv=0x%016llx\n",
        (unsigned long long)g_imageSize, (unsigned long long)(g_memSize - g_imageSize),
        (unsigned long long)g_tlsBase, (unsigned long long)g_heapBase, g_nRelative, g_nExtRel, g_extCount,
        (unsigned long long)fnv(g_mem, (size_t)g_imageSize));
    return 0;
}
#endif
