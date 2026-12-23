using System;
using System.Collections.Generic;
using System.IO;
class RelaDump {
    static void Main(string[] args) {
        byte[] b = File.ReadAllBytes(args[0]);
        // section header parse
        ulong shoff = BitConverter.ToUInt64(b, 0x28);
        int shent = BitConverter.ToUInt16(b, 0x3A), shnum = BitConverter.ToUInt16(b, 0x3C), shstr = BitConverter.ToUInt16(b, 0x3E);
        int stroff = (int)(BitConverter.ToUInt64(b, (int)(shoff + (ulong)shstr * (ulong)shent) + 24));
        for (int i = 0; i < shnum; i++) {
            int o = (int)shoff + i * shent;
            int no = BitConverter.ToInt32(b, o);
            string name = "";
            for (int p = stroff + no; b[p] != 0; p++) name += (char)b[p];
            if (name != ".rela.dyn" && name != ".rela.plt") continue;
            ulong off = BitConverter.ToUInt64(b, o + 24), size = BitConverter.ToUInt64(b, o + 32);
            int n = (int)(size / 24);
            Dictionary<int, int> types = new Dictionary<int, int>();
            int relCount = 0; ulong minOff = ulong.MaxValue, maxOff = 0; long minAdd = long.MaxValue, maxAdd = long.MinValue;
            for (int k = 0; k < n; k++) {
                int p = (int)off + k * 24;
                ulong ro = BitConverter.ToUInt64(b, p);
                ulong info = BitConverter.ToUInt64(b, p + 8);
                long add = BitConverter.ToInt64(b, p + 16);
                int type = (int)(info & 0xffffffff);
                int sym = (int)(info >> 32);
                if (!types.ContainsKey(type)) types[type] = 0;
                types[type]++;
                if (ro < minOff) minOff = ro; if (ro > maxOff) maxOff = ro;
                if (add < minAdd) minAdd = add; if (add > maxAdd) maxAdd = add;
                if (type == 1027) relCount++; // R_AARCH64_RELATIVE = 1027
                if (k < 4) Console.WriteLine(name + " entry" + k + ": off=0x" + ro.ToString("x") + " sym=" + sym + " type=" + type + " add=0x" + add.ToString("x"));
            }
            Console.WriteLine(name + ": n=" + n + " offRange=[0x" + minOff.ToString("x") + ",0x" + maxOff.ToString("x") + "] addRange=[0x" + minAdd.ToString("x") + ",0x" + maxAdd.ToString("x") + "] relative=" + relCount);
            foreach (var kv in types) Console.WriteLine("   type " + kv.Key + " count=" + kv.Value);
        }
        // dynamic DT_NEEDED names
        int dynOff = -1, dynSize = 0, dynstr = -1;
        for (int i = 0; i < shnum; i++) {
            int o = (int)shoff + i * shent; int no = BitConverter.ToInt32(b, o); string name = "";
            for (int p = stroff + no; b[p] != 0; p++) name += (char)b[p];
            if (name == ".dynamic") { dynOff = (int)BitConverter.ToUInt64(b, o + 24); dynSize = (int)BitConverter.ToUInt64(b, o + 32); }
            if (name == ".dynstr") dynstr = (int)BitConverter.ToUInt64(b, o + 24);
        }
        Console.WriteLine("DT_NEEDED:");
        for (int p = dynOff; p < dynOff + dynSize; p += 16) {
            long tag = BitConverter.ToInt64(b, p), val = BitConverter.ToInt64(b, p + 8);
            if (tag == 0) break;
            if (tag == 1) { string s = ""; for (int q = dynstr + (int)val; b[q] != 0; q++) s += (char)b[q]; Console.WriteLine("   " + s); }
        }
    }
}
