using System;
using System.Collections.Generic;
using System.IO;
class RelaSyms {
    static byte[] b;
    static string CStr(int o) { int e = o; while (b[e] != 0) e++; return System.Text.Encoding.ASCII.GetString(b, o, e - o); }
    static ulong U64(int o) { return BitConverter.ToUInt64(b, o); }
    static uint U32(int o) { return BitConverter.ToUInt32(b, o); }
    static ushort U16(int o) { return BitConverter.ToUInt16(b, o); }
    static void Main(string[] args) {
        b = File.ReadAllBytes(args[0]);
        ulong shoff = U64(0x28); int shent = U16(0x3A), shnum = U16(0x3C), shstr = U16(0x3E);
        int stroff = (int)U64((int)(shoff + (ulong)shstr * (ulong)shent) + 24);
        int dynsymOff = 0, dynsymEnt = 24, dynsymSize = 0, dynstrOff = 0;
        int relaDynOff = 0, relaDynSize = 0, relaPltOff = 0, relaPltSize = 0;
        for (int i = 0; i < shnum; i++) {
            int o = (int)shoff + i * shent; int no = BitConverter.ToInt32(b, o); string name = "";
            for (int p = stroff + no; b[p] != 0; p++) name += (char)b[p];
            if (name == ".dynsym") { dynsymOff = (int)U64(o + 24); dynsymSize = (int)U64(o + 32); dynsymEnt = (int)U64(o + 56); }
            else if (name == ".dynstr") dynstrOff = (int)U64(o + 24);
            else if (name == ".rela.dyn") { relaDynOff = (int)U64(o + 24); relaDynSize = (int)U64(o + 32); }
            else if (name == ".rela.plt") { relaPltOff = (int)U64(o + 24); relaPltSize = (int)U64(o + 32); }
        }
        foreach (string which in new string[] { ".rela.dyn", ".rela.plt" }) {
            int off = which == ".rela.dyn" ? relaDynOff : relaPltOff;
            int size = which == ".rela.dyn" ? relaDynSize : relaPltSize;
            Dictionary<int, int> types = new Dictionary<int, int>();
            int defined = 0, undefRel = 0; Dictionary<string, int> undefs = new Dictionary<string, int>();
            List<string> samples = new List<string>();
            for (int k = 0; k < size / 24; k++) {
                int p = off + k * 24;
                ulong info = U64(p + 8); int type = (int)(info & 0xffffffff); int sym = (int)(info >> 32);
                if (type == 1027) continue;
                int so = dynsymOff + sym * dynsymEnt;
                string nm = CStr(dynstrOff + (int)U32(so));
                ushort shndx = U16(so + 6); ulong val = U64(so + 8);
                if (shndx == 0) { undefRel++; if (!undefs.ContainsKey(nm)) undefs[nm] = 0; undefs[nm]++; }
                else defined++;
                if (samples.Count < 10) samples.Add("type=" + type + " sym=" + nm + " shndx=" + shndx + " val=0x" + val.ToString("x"));
            }
            Console.WriteLine("== " + which + " defined=" + defined + " undefEntries=" + undefRel + " distinctUndef=" + undefs.Count);
            foreach (string s in samples) Console.WriteLine("  " + s);
            int shown = 0; foreach (var kv in undefs) { if (shown++ < 30) Console.WriteLine("   U " + kv.Key + " x" + kv.Value); }
        }
    }
}
