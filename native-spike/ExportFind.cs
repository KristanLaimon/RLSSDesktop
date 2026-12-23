using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
class ExportFind {
    static byte[] b;
    static string CStr(int o) { int e = o; while (b[e] != 0) e++; return Encoding.ASCII.GetString(b, o, e - o); }
    static ulong U64(int o) { return BitConverter.ToUInt64(b, o); }
    static uint U32(int o) { return BitConverter.ToUInt32(b, o); }
    static ushort U16(int o) { return BitConverter.ToUInt16(b, o); }
    static void Main(string[] args) {
        b = File.ReadAllBytes(args[0]);
        ulong shoff = U64(40); int shent = U16(58), shnum = U16(60), shstrndx = U16(62);
        int stroff = (int)U64((int)(shoff + (ulong)shstrndx * (ulong)shent) + 24);
        ulong dynsymOff = 0, dynsymSize = 0, dynsymEnt = 24, dynstrOff = 0;
        for (int i = 0; i < shnum; i++) {
            int o = (int)shoff + i * shent; string name = CStr(stroff + (int)U32(o));
            if (name == ".dynsym") { dynsymOff = U64(o + 24); dynsymSize = U64(o + 32); dynsymEnt = U64(o + 56); }
            else if (name == ".dynstr") dynstrOff = U64(o + 24);
        }
        // dynstr is in loaded image at vaddr dynstrAddr; file offset is dynstrAddr - 0x1000 for this ELF
        int n = (int)(dynsymSize / dynsymEnt), shown = 0, total = 0;
        for (int i = 0; i < n; i++) {
            int o = (int)dynsymOff + i * (int)dynsymEnt;
            uint nameoff = U32(o); byte info = b[o + 4]; ushort shndx = U16(o + 6); ulong val = U64(o + 8);
            if (shndx == 0 || (info & 0xF) != 2) continue; // FUNC defined
            int so = (int)dynstrOff + (int)nameoff;
            string nm = CStr(so); total++;
            string low = nm.ToLowerInvariant();
            if (nm == "JNI_OnLoad" || nm == "ANativeActivity_onCreate" || nm == "android_main" || nm == "_init" || nm == "main" || nm.Contains("Java_") || nm.Contains("ANativeActivity") || nm.Contains("JNI_")) {
                Console.WriteLine("0x" + val.ToString("x") + " " + nm);
                shown++;
            }
        }
        Console.WriteLine("defined FUNC total=" + total + " shown=" + shown);
    }
}
