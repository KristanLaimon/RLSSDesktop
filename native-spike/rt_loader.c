/* Cargador ELF64 AArch64 minimo para libUE4.so (memoria plana, base 0) */
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#define EXT_BASE 0x100000000ULL
#define MAX_EXT 2048

typedef struct {
    uint8_t *mem;
    uint64_t memSize;
    uint64_t extAddr[MAX_EXT];
    char *extName[MAX_EXT];
    int extCount;
    int nRelative, nExtRel;
} Image;

static uint16_t rd16(const uint8_t *p) { uint16_t v; memcpy(&v, p, 2); return v; }
static uint32_t rd32(const uint8_t *p) { uint32_t v; memcpy(&v, p, 4); return v; }
static uint64_t rd64(const uint8_t *p) { uint64_t v; memcpy(&v, p, 8); return v; }

static int extIndex(Image *im, const char *name) {
    for (int i = 0; i < im->extCount; i++) if (strcmp(im->extName[i], name) == 0) return i;
    if (im->extCount >= MAX_EXT) return -1;
    int i = im->extCount++;
    im->extName[i] = (char *)malloc(strlen(name) + 1);
    strcpy(im->extName[i], name);
    im->extAddr[i] = EXT_BASE + (uint64_t)i * 8;
    return i;
}

int load_ue4(const char *path, Image *im) {
    memset(im, 0, sizeof(*im));
    FILE *f = fopen(path, "rb");
    if (!f) { perror("fopen"); return -1; }
    uint8_t eh[64];
    if (fread(eh, 1, 64, f) != 64) { fclose(f); return -1; }
    if (!(eh[0] == 0x7f && eh[1] == 'E' && eh[2] == 'L' && eh[3] == 'F')) { fclose(f); return -1; }
    uint64_t phoff = rd64(eh + 32); uint16_t phent = rd16(eh + 54), phnum = rd16(eh + 56);
    uint64_t shoff = rd64(eh + 40); uint16_t shent = rd16(eh + 58), shnum = rd16(eh + 60), shstrndx = rd16(eh + 62);
    uint8_t *ph = (uint8_t *)malloc((size_t)phent * phnum);
    fseek(f, (long)phoff, SEEK_SET);
    if (fread(ph, phent, phnum, f) != phnum) { free(ph); fclose(f); return -1; }
    uint64_t maxEnd = 0;
    for (int i = 0; i < phnum; i++) {
        uint8_t *p = ph + (size_t)i * phent;
        uint32_t type = rd32(p);
        if (type != 1) continue;
        uint64_t vaddr = rd64(p + 16), filesz = rd64(p + 32), memsz = rd64(p + 40);
        if (vaddr + memsz > maxEnd) maxEnd = vaddr + memsz;
        (void)filesz;
    }
    if (maxEnd == 0) { free(ph); fclose(f); return -1; }
    im->mem = (uint8_t *)calloc(1, (size_t)maxEnd);
    im->memSize = maxEnd;
    if (!im->mem) { free(ph); fclose(f); return -1; }
    for (int i = 0; i < phnum; i++) {
        uint8_t *p = ph + (size_t)i * phent;
        if (rd32(p) != 1) continue;
        uint64_t off = rd64(p + 8), vaddr = rd64(p + 16), filesz = rd64(p + 32);
        if (filesz == 0) continue;
        fseek(f, (long)off, SEEK_SET);
        if (fread(im->mem + vaddr, 1, (size_t)filesz, f) != filesz) { free(ph); fclose(f); return -1; }
    }
    free(ph);
    // Secciones
    size_t shbytes = (size_t)shent * shnum;
    uint8_t *sh = (uint8_t *)malloc(shbytes);
    fseek(f, (long)shoff, SEEK_SET);
    if (fread(sh, shent, shnum, f) != shnum) { free(sh); fclose(f); return -1; }
    uint8_t *shstr = sh + (size_t)shstrndx * shent;
    uint64_t shstrOff = rd64(shstr + 24);
    char *shstrBuf = (char *)malloc(1);
    // localizar secciones por nombre leyendo la shstrtab completa
    uint64_t shstrSize = rd64(shstr + 32);
    free(shstrBuf);
    char *strtab = (char *)malloc((size_t)shstrSize);
    fseek(f, (long)shstrOff, SEEK_SET);
    if (fread(strtab, 1, (size_t)shstrSize, f) != shstrSize) { free(strtab); free(sh); fclose(f); return -1; }
    uint64_t relaDynOff = 0, relaDynSize = 0, relaPltOff = 0, relaPltSize = 0;
    uint64_t dynsymOff = 0, dynsymSize = 0, dynsymEnt = 24, dynstrOff = 0;
    for (int i = 0; i < shnum; i++) {
        uint8_t *s = sh + (size_t)i * shent;
        uint32_t nameoff = rd32(s);
        const char *name = strtab + nameoff;
        uint64_t off = rd64(s + 24), size = rd64(s + 32);
        if (strcmp(name, ".rela.dyn") == 0) { relaDynOff = off; relaDynSize = size; }
        else if (strcmp(name, ".rela.plt") == 0) { relaPltOff = off; relaPltSize = size; }
        else if (strcmp(name, ".dynsym") == 0) { dynsymOff = off; dynsymSize = size; dynsymEnt = rd64(s + 56); }
        else if (strcmp(name, ".dynstr") == 0) dynstrOff = off;
    }
    (void)dynsymSize;
    // dynstr en memoria (seccion no cargada en PT_LOAD? .dynstr addr 0x1... esta en PT_LOAD1 si)
    const char *dynstr = (const char *)(im->mem + 0x110); // placeholder, se sobreescribe abajo
    // .dynstr addr=0x110 (del dump); usar tabla de secciones: leer su addr
    uint64_t dynstrAddr = 0;
    for (int i = 0; i < shnum; i++) {
        uint8_t *s = sh + (size_t)i * shent;
        if (strcmp(strtab + rd32(s), ".dynstr") == 0) dynstrAddr = rd64(s + 16);
    }
    dynstr = (const char *)(im->mem + dynstrAddr);
    (void)dynsymOff; (void)dynsymEnt;
    // helper para resolver R_AARCH64_ABS64/GLOB_DAT/JUMP_SLOT
    for (int pass = 0; pass < 2; pass++) {
        uint64_t roff = pass == 0 ? relaDynOff : relaPltOff;
        uint64_t rsize = pass == 0 ? relaDynSize : relaPltSize;
        uint64_t n = rsize / 24;
        uint8_t *rel = (uint8_t *)malloc((size_t)rsize);
        fseek(f, (long)roff, SEEK_SET);
        if (fread(rel, 1, (size_t)rsize, f) != rsize) { free(rel); free(strtab); free(sh); fclose(f); return -1; }
        for (uint64_t k = 0; k < n; k++) {
            uint8_t *r = rel + k * 24;
            uint64_t r_off = rd64(r), r_info = rd64(r + 8);
            uint32_t type = (uint32_t)r_info;
            uint32_t sym = (uint32_t)(r_info >> 32);
            int64_t addend = (int64_t)rd64(r + 16);
            if (type == 1027) { // RELATIVE
                uint64_t val = (uint64_t)addend;
                memcpy(im->mem + r_off, &val, 8);
                im->nRelative++;
            } else if (type == 257 || type == 1025 || type == 1026) { // ABS64, GLOB_DAT, JUMP_SLOT
                uint32_t nameoff = rd32(im->mem + dynsymOff + (uint64_t)sym * dynsymEnt);
                const char *nm = dynstr + nameoff;
                int idx = extIndex(im, nm);
                if (idx < 0) { free(rel); free(strtab); free(sh); fclose(f); return -1; }
                uint64_t val = im->extAddr[idx] + (type == 257 ? (uint64_t)addend : 0);
                memcpy(im->mem + r_off, &val, 8);
                im->nExtRel++;
            }
        }
        free(rel);
    }
    free(strtab); free(sh); fclose(f);
    return 0;
}

void free_ue4(Image *im) {
    for (int i = 0; i < im->extCount; i++) free(im->extName[i]);
    free(im->mem);
}

static uint64_t fnv(const uint8_t *p, size_t n) {
    uint64_t h = 1469598103934665603ULL;
    for (size_t i = 0; i < n; i++) { h ^= p[i]; h *= 1099511628211ULL; }
    return h;
}

int main(int argc, char **argv) {
    if (argc < 2) { printf("uso: rt_loader libUE4.so\n"); return 1; }
    Image im;
    if (load_ue4(argv[1], &im) != 0) { printf("fallo carga\n"); return 1; }
    uint64_t h = fnv(im.mem, (size_t)im.memSize);
    printf("memSize=0x%llx relative=%d extRel=%d extDistinct=%d fnv=0x%016llx\n",
        (unsigned long long)im.memSize, im.nRelative, im.nExtRel, im.extCount,
        (unsigned long long)h);
    for (int i = 0; i < im.extCount && i < 5; i++)
        printf("  ext[%d] %s @ 0x%llx\n", i, im.extName[i], (unsigned long long)im.extAddr[i]);
    free_ue4(&im);
    return 0;
}
