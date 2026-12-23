using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

class LoaderRef {
    const ulong EXT_BASE = 0x100000000UL;
    static byte[] b;
    static string CStr(int o) { int e = o; while (b[e] != 0) e++; return Encoding.ASCII.GetString(b, o, e - o); }
    static ulong U64(int o) { return BitConverter.ToUInt64(b, o); }
    static uint U32(int o) { return BitConverter.ToUInt32(b, o); }
    static ushort U16(int o) { return BitConverter.ToUInt16(b, o); }

    static void Main(string[] args) {
        b = File.ReadAllBytes(args[0]);
        ulong phoff = U64(32); int phent = U16(54), phnum = U16(56);
        ulong shoff = U64(40); int shent = U16(58), shnum = U16(60), shstrndx = U16(62);
        ulong maxEnd = 0;
        for (int i = 0; i < phnum; i++) {
            int p = (int)phoff + i * phent;
            if (U32(p) != 1) continue;
            ulong va = U64(p + 16), ms = U64(p + 40);
            if (va + ms > maxEnd) maxEnd = va + ms;
        }
        byte[] mem = new byte[maxEnd];
        for (int i = 0; i < phnum; i++) {
            int p = (int)phoff + i * phent;
            if (U32(p) != 1) continue;
            ulong off = U64(p + 8), va = U64(p + 16), fs = U64(p + 32);
            Array.Copy(b, (long)off, mem, (long)va, (long)fs);
        }
        int stroff = (int)U64((int)(shoff + (ulong)shstrndx * (ulong)shent) + 24);
        ulong relaDynOff = 0, relaDynSize = 0, relaPltOff = 0, relaPltSize = 0, dynsymOff = 0, dynsymEnt = 24, dynstrAddr = 0;
        for (int i = 0; i < shnum; i++) {
            int o = (int)shoff + i * shent; string name = CStr(stroff + (int)U32(o));
            if (name == ".rela.dyn") { relaDynOff = U64(o + 24); relaDynSize = U64(o + 32); }
            else if (name == ".rela.plt") { relaPltOff = U64(o + 24); relaPltSize = U64(o + 32); }
            else if (name == ".dynsym") { dynsymOff = U64(o + 24); dynsymEnt = U64(o + 56); }
            else if (name == ".dynstr") dynstrAddr = U64(o + 16);
        }
        Dictionary<string, int> ext = new Dictionary<string, int>();
        List<string> order = new List<string>();
        int nRel = 0, nExtRel = 0;
        for (int pass = 0; pass < 2; pass++) {
            ulong roff = pass == 0 ? relaDynOff : relaPltOff, rsize = pass == 0 ? relaDynSize : relaPltSize;
            int n = (int)(rsize / 24);
            for (int k = 0; k < n; k++) {
                int p = (int)roff + k * 24;
                ulong rOff = U64(p), info = U64(p + 8), add = U64(p + 16);
                int type = (int)(info & 0xffffffff); int sym = (int)(info >> 32);
                if (type == 1027) { BitConverter.GetBytes(add).CopyTo(mem, (long)rOff); nRel++; }
                else if (type == 257 || type == 1025 || type == 1026) {
                    int nameoff = BitConverter.ToInt32(mem, (int)(dynsymOff + (ulong)sym * dynsymEnt));
                    int so = (int)dynstrAddr + nameoff; string nm = "";
                    while (mem[so] != 0) { nm += (char)mem[so]; so++; }
                    int idx;
                    if (!ext.TryGetValue(nm, out idx)) { idx = order.Count; ext[nm] = idx; order.Add(nm); }
                    ulong val = EXT_BASE + (ulong)idx * 8 + (type == 257 ? add : 0);
                    BitConverter.GetBytes(val).CopyTo(mem, (long)rOff);
                    nExtRel++;
                }
            }
        }
        ulong h = 1469598103934665603UL;
        for (int i = 0; i < mem.Length; i++) { h ^= mem[i]; h *= 1099511628211UL; }
        Console.WriteLine("memSize=0x" + maxEnd.ToString("x") + " relative=" + nRel + " extRel=" + nExtRel + " extDistinct=" + order.Count + " fnv=0x" + h.ToString("x16"));
    }
}
