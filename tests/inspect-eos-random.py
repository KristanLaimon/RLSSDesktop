"""Verify the urandom call in the local Sideswipe EOS library without running it."""

import hashlib
import struct
import zipfile
from pathlib import Path

root = Path(__file__).resolve().parent.parent
with zipfile.ZipFile(root / "RL_Sideswipe.apk") as archive:
    data = archive.read("lib/arm64-v8a/libEOSSDK.so")

expected = "f0945e33ef07e56de92d590dc216c4f5c71c1f82fd2839bdcd60c1609b6969e4"
if hashlib.sha256(data).hexdigest() != expected:
    raise SystemExit("EOS library differs from the inspected Sideswipe build; inspect it again")

# These virtual addresses apply to the hashed ELF only. Its load segments use
# identical virtual and file offsets, checked here before reading instructions.
phoff = struct.unpack_from("<Q", data, 32)[0]
phentsize, phnum = struct.unpack_from("<HH", data, 54)
segments = [struct.unpack_from("<IIQQQQQQ", data, phoff + i * phentsize) for i in range(phnum)]
if any(p[2] != p[3] for p in segments if p[0] == 1):
    raise SystemExit("Unexpected ELF load layout")

if data[0x2BE610:0x2BE61D] != b"/dev/urandom\0":
    raise SystemExit("Expected urandom path was not found")
if not data[0x2BE670:].startswith(b"Unable to open random device"):
    raise SystemExit("Expected WebSockets failure message was not found")

def word(address):
    return struct.unpack_from("<I", data, address)[0]


def branch_target(address):
    instruction = word(address)
    if instruction & 0xFC000000 != 0x94000000:
        raise SystemExit("Expected an ARM64 BL instruction")
    immediate = instruction & 0x03FFFFFF
    if immediate & 0x02000000:
        immediate -= 0x04000000
    return address + immediate * 4


# ADRP x20 + ADD x20,x20,#0x610 loads the path, then MOV w1,#0 requests O_RDONLY.
if word(0x14473A8) != 0xF0FF73B4 or word(0x14473AC) != 0x52800001:
    raise SystemExit("Unexpected urandom open setup")
if word(0x14473B0) != 0x91184294 or word(0x14473B4) != 0xAA1403E0:
    raise SystemExit("Unexpected urandom path setup")
if branch_target(0x14473B8) != 0x14B0C30:
    raise SystemExit("Unexpected urandom open target")
if tuple(word(0x14B0C30 + i * 4) for i in range(4)) != (
    0xB00005B0, 0xF943FE11, 0x911FE210, 0xD61F0220
):
    raise SystemExit("Unexpected open PLT stub")

# The PLT slot at 0x15657f8 is an R_AARCH64_JUMP_SLOT relocation for open.
shoff = struct.unpack_from("<Q", data, 40)[0]
shentsize, shnum = struct.unpack_from("<HH", data, 58)
sections = [struct.unpack_from("<IIQQQQIIQQ", data, shoff + i * shentsize) for i in range(shnum)]
found = False
for section in sections:
    if section[1] != 4:  # SHT_RELA
        continue
    symbols = sections[section[6]]
    strings = sections[symbols[6]]
    for offset in range(section[4], section[4] + section[5], section[9]):
        address, info, _ = struct.unpack_from("<QQq", data, offset)
        if address != 0x15657F8 or info & 0xFFFFFFFF != 1026:
            continue
        name_offset = struct.unpack_from("<I", data, symbols[4] + (info >> 32) * symbols[9])[0]
        start = strings[4] + name_offset
        found = data[start:data.index(b"\0", start)] == b"open"
if not found:
    raise SystemExit("The expected open relocation was not found")
print("EOS WebSockets uses open(/dev/urandom, O_RDONLY) in this APK")
