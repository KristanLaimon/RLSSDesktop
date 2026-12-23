# Native x86_64 port spike (Season 2 Port)

Research spike for a native x86_64 port of Rocket League Sideswipe (`libUE4.so`, ARM64 Android ELF). It translates AArch64 functions to C, validates them against an independent interpreter, and executes the generated C against the real ELF image loaded into flat memory.

This is **not** a playable build yet. It is step 2 of the port: ELF loader, real memory, stack, ABI, PLT/import stubs and a scalable dispatcher.

## Status

| Area | State |
|---|---|
| ARM64 -> C translation (`ArmScan6.cs`) | **100%** coverage: 358,580/358,580 FDE functions accepted (33,720/33,720 `.dynsym`), 0 unsupported, 0 read-before-def |
| ELF loader + relocations (`rt_mem.c`) | **100%**: flat image at base 0, 810,244 `RELATIVE`, 10,214 external slots, 687 distinct imports; FNV image hash verified in C and C# (`LoaderRef.cs`) |
| Real memory + stack (`g_sp`) + SP/x31 writeback | Done and validated |
| ABI | `x0..x7`, `v0..v3` returns; `x0..x8`, `v0..v7` args; stack writeback; callee-saved preserved by C locals |
| TLS | `TPIDR_EL0` reads through `g_tp` (inside `g_mem` TLS block) |
| PLT resolution | 660/660 `.plt` entries mapped to synthetic import addresses |
| Import stubs (`rt_stubs.c`) | Real semantics for ~60 libc/memory/heap/stdio/math/C++ runtime imports; safe no-op for GLES/EGL/EOS/Android/OpenSL/etc. |
| Dispatcher | Sorted address table + binary search (`arm_lookup`) instead of a giant `switch` |
| Batch emission (`SPLIT`/`SKIP`/`OUTDIR` + `rt_host.c`) | Chunks self-register via `__attribute__((constructor))`; `OUTDIR` writes many chunks in one analysis pass. Tested: 2 chunks cross-call, 200-function chunk, 1,000 functions in 4 chunks (6.85 MB C, 13.6 s generate, 8.9 s compile with `-O0`) |
| Callback bridge | `rt_invoke(addr, a0..a7)` lets stubs call back into translated code / imports (`qsort`, `bsearch`, `pthread_once` implemented on top) |
| Threads | ABI globals (`g_sp`, `g_tp`, `g_r*`, `g_v*`, `g_val`) are `_Thread_local` in split/host builds; `pthread_create/join/detach/self/exit/equal`, `pthread_key_*` (Win32 `TlsAlloc`), mutex/rwlock (`CRITICAL_SECTION`), cond (`CONDITION_VARIABLE`, `timedwait` ~50 ms timeout) backed by real Win32 threads; heap has a spinlock. Worker gets 256 KiB emulated stack + 4 KiB TLS block from the emulated heap |
| Assets / file I/O | `AAssetManager_fromJava/open`, `AAsset_getLength/getBuffer/close` serving real files via `RLSS_ASSET_ROOT` / `RLSS_HOST_ROOT`; POSIX `open/__open_2/read/write/lseek/close/access/unlink/fdatasync` mapped to host files with an FD table. `stat/fstat` fill the Android arm64 128-byte `struct stat` in `g_mem` (regular files and directories, size, mode, nlink, blksize, blocks, ino); `opendir/readdir/closedir` use Win32 `FindFirstFileA/FindNextFileA` and fill Android arm64 `struct dirent` (`d_ino`, `d_off`, `d_reclen`, `d_type`, `d_name[256]`); `mkdir/rmdir` mapped to host directories; `statfs`/`mmap`/`readlink` still return error |
| Fake JNI | `rt_jni_vm()` builds fake `JavaVM`/`JNIEnv` vtables in emulated heap; host-slot dispatch (`HOST_BASE=0x200000000`) handles GetEnv/FindClass/Get*MethodID/GetJavaVM/etc. Stateful JNI strings, primitive/object arrays and fields backed in `g_mem` (NewString(UTF), GetString*Length/Chars/UTFChars/UTFRegion/Region, New*Array, GetArrayLength, Get/Set*ArrayElements/Region, ObjectArray, Get(Static)*FieldID and Get/Set(Static)*Field incl. float/double in `v0`). Method IDs store `(handle,name,sig)` (`rt_jni_method_count/field`); `Call*Method`/`CallStatic*Method` dispatch by method name (e.g. `AndroidThunkJava_GetFontDirectory` -> jstring `"/system/fonts"`, `AndroidThunkJava_GetNetworkConnectionType` -> `1`, `GetNativeDisplayRefreshRate` -> `60`, `GetAndroidId` -> jstring, `SetNativeDisplayRefreshRate` -> true, metadata/gamepad -> defaults); `RegisterNatives` stores `(clazz,name,sig,fn)` entries (`rt_jni_native_count/field`). `RT_JNI_TRACE=1` logs slot calls. Translated `JNI_OnLoad` runs with closure of 128 internal callees, makes 224 JNI calls, returns `JNI_VERSION_1_6` (`0x10006`), SP restored (`0x9222000`) |
| Computed branches (`br xN`) | Functions containing `br` include all instruction slots (switch jump-table targets); interpreter jumps to internal instruction addresses and emitter uses labels-as-values (`arm_lbls[]` + computed `goto`) with external fallback. 4 small `br` functions validated OK=16 FAIL=0 |
| Pending | Full libc++/platform stubs, threads, real JNI object/array/string semantics, EGL/GLES/EOS/audio, real game loop |

## Memory layout (`g_mem`)

```
0x00000000 .. 0x07e00d98   ELF image (base 0, vaddrs are direct offsets)
0x07e01000 .. 0x07e20000   TLS block (g_tp points to its center, +0x10000)
0x07e20000 .. 0x07e21000   errno scratch
0x07e21000 .. 0x08e21000   emulated heap (16 MiB bump allocator)
0x08e21000 .. 0x09221000   stack (4 MiB, g_sp starts at top, 16-byte aligned)
```

Synthetic import addresses are `0x100000000 + index * 8` (687 distinct names in `g_extName[]`).

## Files

- `ArmScan6.cs`: decoder, interpreter (`Interp`), liveness/acceptance analysis, C emitter (normal validation mode + `REAL=1` runtime mode). Environment switches: `FDE=1`, `REAL=1`, `ADDRF=addr1,addr2`, `OPS=...`, `MINBYTES=...`, `LEAF=1`, `TRACE_F=idx`, `CLOSURE=max` (include transitive internal callees of `ADDRF` seeds via `bl`/tail-`b`), `SPLIT`/`SKIP`/`COUNT`/`OUTDIR`.
- `rt_mem.c`: ELF loader, relocation application, memory/TLS/heap/stack layout, `.plt` table (`g_pltAddr`/`g_pltTarget`). `-DRT_MAIN` prints image stats + FNV hash.
- `rt_stubs.c`: `ext_dispatch(addr, r[9], vl[8], vh[8])` import dispatcher with emulated libc/alloc/stdio/math/C++ runtime and safe fallbacks.
- `rt_host.h` / `rt_host.c`: shared ABI globals, global address->function registry, binary-search `call_arm`, `rt_invoke` callback bridge, and test driver `main` for chunked builds (compile with `-DRT_NO_MAIN` to reuse as library).
- `stub_test.c`: standalone test harness for import stubs and callbacks (qsort/bsearch via `rt_invoke`).
- `jni_test.c`: loads the image, creates the fake `JavaVM`, invokes translated `JNI_OnLoad` (`0x2d97a6c`) and prints the returned version.
- `entry_test.c`: generic entry driver (`entry_test.exe libUE4.so addr a0..a6`) that creates fake `JavaVM`/`JNIEnv` and invokes any translated exported entry with `env` as first arg.
- `thread_test.c`: real-thread test harness (`pthread_create` runs translated `0x3a81000`, `pthread_join`, TLS keys, mutex, `cond_timedwait`).
- `boot_test.c`: startup orchestrator that runs `JNI_OnLoad` followed by 16 `Java_com_epicgames_ue4_GameActivity_*` exports in order against one fake `JNIEnv`, checking return values and that `sp` is restored after each step.
- `maininit_test.c`: exploratory driver that invokes `0x2d9e850` (engine init + main-loop thread spawn) with a zeroed state struct in `g_mem` (expected to hang until engine init/platform is complete; run with a timeout).
- `build-batches.ps1`: batch manager (`-So`, `-Start`, `-Count`, `-ChunkSize`, `-OutDir`, `-Link`) that generates chunks with `OUTDIR` and optionally links `split.exe` with host + runtime.
- `ExportFind.cs`: lists defined/exported FUNC symbols from `.dynsym` (used to find `JNI_OnLoad` and Java entry points).
- `Xref.cs`, `SymAt.cs`: small scanners used to find store instructions referencing a global address and to resolve dynsym names at a given address.
- `peekstr.c`: prints NUL-terminated strings from the loaded image via `rt_load` (used to identify runtime string arguments).
- `rt_loader.c`: standalone early loader reference.
- `LoaderRef.cs`: independent C# loader/hash reference.
- `RelaDump.cs`, `RelaSyms.cs`, `FdeDump.cs`: ELF relocation/FDE inspection tools.
- `ScanCalls.cs`, `FindCallers.cs`, `FindX1.cs`, `FindChain.cs`, `ElfSec.cs`, `impdump.c`, `pltdump.c`, `findobj.c`: small analysis helpers used during validation.
- `results/`: coverage logs for the 100% translation pass.

## Build and validation

```powershell
$d = ".\native-spike"
# translator
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /optimize+ /out:$d\ArmScan6.exe $d\ArmScan6.cs

# normal validation mode (10 dynsym functions, interpreter vs generated C)
$so = "<path>\libUE4.so"
$d\ArmScan6.exe $so $d\out.c 10
zig cc -target x86_64-windows-gnu -O0 -w $d\out.c -o $d\out.exe
$d\out.exe   # ArmScan6: N funciones traducidas | OK=... FAIL=0

# REAL mode: emit selected functions and run against the loaded image
$env:FDE="1"; $env:REAL="1"; $env:ADDRF="3a6cd54,4ea091c"
$d\ArmScan6.exe $so $d\real.c 10
Remove-Item Env:REAL,Env:ADDRF,Env:FDE
zig cc -target x86_64-windows-gnu -O0 -w $d\real.c $d\rt_mem.c $d\rt_stubs.c -o $d\real.exe
$d\real.exe $so 3a6cd54 0 0 0 0 0 0 0 0 7e22000
```

Chunked REAL build (`ADDRF` optional; without it `SKIP` indexes the globally sorted accepted functions):

```powershell
$env:FDE="1"; $env:REAL="1"; $env:SPLIT="3"; $env:SKIP="0"
$d\ArmScan6.exe $so $d\chunk0.c 10
$env:SKIP="3"
$d\ArmScan6.exe $so $d\chunk1.c 10
Remove-Item Env:REAL,Env:ADDRF,Env:FDE,Env:SPLIT,Env:SKIP,Env:COUNT
zig cc -target x86_64-windows-gnu -O0 -w -I $d $d\chunk0.c $d\chunk1.c $d\rt_host.c $d\rt_mem.c $d\rt_stubs.c -o $d\split.exe
```

Multi-chunk output in a single analysis pass (`OUTDIR`; `SKIP` is the global start index, `COUNT` the total functions to emit, `SPLIT` the chunk size):

```powershell
$env:FDE="1"; $env:REAL="1"; $env:SPLIT="250"; $env:SKIP="0"; $env:COUNT="1000"; $env:OUTDIR="$d\chunks"
$d\ArmScan6.exe $so "$d\unused.c" 10
Remove-Item Env:REAL,Env:FDE,Env:SPLIT,Env:SKIP,Env:COUNT,Env:OUTDIR
zig cc -target x86_64-windows-gnu -O0 -w -I $d $d\chunks\chunk_*.c $d\rt_host.c $d\rt_mem.c $d\rt_stubs.c -o $d\split.exe
```

`zig` is the portable Zig toolchain (`zig-x86_64-windows-0.17.1\zig.exe` used during development).

## Verified checkpoints

- Translation: 250 normal functions OK=898 FAIL=0; 1,000 FDE functions OK=3,612 FAIL=0; 10-function regression OK=32 FAIL=0.
- Loader hash: `memSize=0x7e00d98 relative=810244 extRel=10214 extDistinct=687 fnv=0x740965f7b1f69c7b` in C and C#.
- Stack + call: `0x2d9a388` (`stp/ldp [sp]!` + `bl`) returns with restored `g_sp`.
- ABI: `0x4ea091c` (`ldp x0,x1,[x8]; ret`) returns `x0=0x6d1123e9d105c3ff`, `x1=0xa9135ff8f90093fc`; caller `0x4f3c0b4` stores both returned qwords on its stack.
- TLS: emitted code uses `xN = g_tp` for `mrs xN, TPIDR_EL0`.
- End-to-end PLT/stub: translated `0x3a6cd54` calls `malloc(16416)` and `memset` through `.plt`, returns `0x7e22000` from the emulated heap, buffer zeroed, SP restored.
- Chunks: two chunks (`SPLIT=3`, `SKIP=0/3`) register 4 functions; `0x4f3c0b4` in chunk 1 calls `0x4ea091c` in chunk 0 through the global registry and stores `x0/x1` correctly on its stack. A 200-function chunk registers 200 functions and `0x2d90e88` returns `1`.
- PLT resolution: 660/660 entries mapped (`pltdump`).
- Stubs: `memset(0x7a30000,0x5a,32)` -> `0x5a5a5a5a5a5a5a5a`; `sincosf(0.0, ...)` writes `cos = 0x3f800000` (`1.0f`).
- Callback bridge: `stub_test.c` runs `qsort` with `strcmp` comparator through `rt_invoke` -> `apple banana cherry pear`; `bsearch("cherry", ...)` -> slot 2; direct callback `strcmp("apple","banana")` = `-1`.
- JNI strings (`stub_test.c`): `NewStringUTF("hola mundo")` -> handle `0x100`, length 10, UTF chars `"hola mundo"`, `GetStringUTFRegion(5,5)` -> `"mundo"`, `NewString("abc")` UTF-16 length 3.
- JNI arrays/natives (`stub_test.c`): `NewIntArray(4)` + `SetIntArrayRegion(10,20,30,40)` + `GetIntArrayRegion` -> `out=10,20,30,40`, `GetArrayLength=4`, `GetIntArrayElements` -> `elem0=10`; `RegisterNatives` with 2 methods -> `count=2 m0=nativeFoo fn0=0x3a73678 m1=nativeBar fn1=0x3aeee94`.
- Assets/file I/O (`stub_test.c` with `RLSS_HOST_ROOT=<extracted APK>` / `RLSS_ASSET_ROOT=<extracted APK>/assets`): `AAssetManager_open("UE4CommandLine.txt")` -> `len=28`, buffer `"../../../RL2D/RL2D.uproject "`; POSIX `open/read/close` -> `fd=3 nread=28` with same content; `stat` -> `rc=0 size=28 mode=0100444 nlink=1 blksize=4096`; `fstat` -> `rc=0 size=28 mode=0100444`; `stat("assets")` -> `rc=0 mode=040555`; `opendir("assets")`/`readdir`/`closedir` -> `tok=0x8001 n=6 obb=1 cmd=1 sample=[.,..,dexopt]` (encuentra `main.obb.png` y `UE4CommandLine.txt`).
- JNI fields/methods (`stub_test.c`): SetIntField(0x12345678)/GetIntField -> `0x12345678`; SetStaticIntField(42)/GetStaticIntField -> `42`; SetFloatField(1.5f)/GetFloatField -> `0x3fc00000` in `v0`; GetMethodID stores `name=someMethod sig=(II)I`.
- JNI Call*Method (`stub_test.c`): `AndroidThunkJava_GetFontDirectory` -> handle `0x108`, UTF chars `"/system/fonts"`; `AndroidThunkJava_GetNetworkConnectionType` -> `1`; `GetNativeDisplayRefreshRate` -> `60`, `IsGamepadAttached` -> `0`, `GetAndroidId` -> `"0123456789abcdef"`.
- Entry test: translated `nativeSetGlobalActivity` (`0x2d98280`) with `ADDRF=2d98280 CLOSURE=128` runs with fake `JNIEnv`: `ret=0x0 sp=0x9222000`; JNI trace shows `NewGlobalRef`, `IsSameObject`, `GetStringUTFChars`, `ReleaseStringUTFChars`.
- Real threads (`thread_test.c`): `pthread_create(&thread, NULL, 0x3a81000, 0x12345678)` -> `create=0 tok=0x70000001`, `pthread_join` -> `join=0 exit=0x12345678`, global `0x7a94e24=0x12345678`; `pthread_self` main `0x1`; TLS key `setspecific(0xcafebabe)/getspecific` -> `0xcafebabe`; mutex init/lock/unlock/destroy all 0; `cond_timedwait` on locked mutex -> `110` (ETIMEDOUT). With TLS globals, `JNI_OnLoad` still returns `0x10006 sp=0x9222000`, `nativeIsShippingBuild` -> `1`, single-file `0x3a6cd54` -> `ret=0x7e22000`.
- Boot orchestrator (`boot_test.c`, chunk with 256 functions): `JNI_OnLoad` -> `ret=0x10006`; then 16 GameActivity exports including `nativeSetGlobalActivity`, `nativeSetWindowInfo`, `nativeSetSurfaceViewInfo`, `nativeSetObbFilePaths`, `nativeSetAndroidVersionInformation`, `nativeInitHMDs`, `nativeSetMemoryAdvisorState`, `nativeAllowJavaBackButtonEvent`, `nativeOnThermalStatusChangedListener`, `nativeIsShippingBuild` (`1`), `nativeGetCPUFamily` (`4`), `nativeSupportsNEON` (`1`) all complete with `sp_bad=0` (`boot: done steps=17 sp_bad=0`). `nativeResumeMainInit` is not included yet because it spins waiting for a flag set by another thread/initialization path.
- Entry smoke test: 15 `Java_com_epicgames_ue4_GameActivity_*` exports (`nativeSetWindowInfo`, `nativeSetSurfaceViewInfo`, `nativeSetObbFilePaths`, `nativeSetAndroidVersionInformation`, `nativeSetConfigRulesVariables`, `nativeSetAffinityInfo`, `nativeInitHMDs`, `nativeOnThermalStatusChangedListener`, `nativeIsShippingBuild`, `nativeGetCPUFamily`, `nativeSupportsNEON`, `nativeSetMemoryAdvisorState`, `nativeAllowJavaBackButtonEvent`, `nativeOnInitialDownloadStarted/Completed`) each ran in its own process with a 3 s timeout, returned without crashing and restored `sp=0x9222000`. `nativeIsShippingBuild` -> `1`. `nativeGetCPUFamily`/`nativeSupportsNEON` initially returned 0 because they call `pthread_once(&once, 0x2db7558)` and the init pointer is an argument invisible to static closure; adding `2db7558` as a seed makes `pthread_once` invoke the translated init and returns CPU family `4` / NEON `1`.
- JNI trace (`RT_JNI_TRACE=1` with `JNI_OnLoad` closure 128): 206 JNI calls — 11 FindClass, 82 GetMethodID, 3 GetStaticMethodID, 8 GetFieldID, 3 GetStaticFieldID, 3 GetStaticIntField, 6 NewStringUTF, 5 CallObjectMethodV, etc. — then `JNI_OnLoad ret=0x10006 sp=0x9222000`.
- Multi-chunk output: `OUTDIR` with `SPLIT=250 SKIP=0 COUNT=1000` generated 4 chunks (chunk_0000.c..chunk_0003.c, 6.85 MB total) in 13.6 s; compiling all chunks + host with `-O0` took 8.9 s; binary reports `registered=1000` and `0x2d90e88` returns `1`. Extrapolated full 358,580 functions: ~2.4 GB of generated C, so compile in batches.

## Entry points found

- `JNI_OnLoad` at `0x2d97a6c`: reads `(*vm)->GetEnv(vm, &env, JNI_VERSION_1_6)` via vtable offset 48 and then calls JNI functions (`FindClass`, `GetMethodID`, `GetStaticMethodID`, ...). The fake JNI layer (`rt_jni_vm()` + `jni_host_dispatch`) lets the translated function return `JNI_VERSION_1_6` (`ret=0x10006`, `sp=0x9222000`). With `ADDRF=2d97a6c SPLIT=128 CLOSURE=128` the chunk includes 128 transitive callees and still returns the correct version with restored SP; callees beyond the closure limit fall back to 0.
- Computed jumps: `br xN` may be a switch jump table inside the same function. `Analyze` now includes all words of any function containing `br` (undecodable slots become `skip`) and `Ins.addr` maps instruction addresses; the interpreter jumps to matching internal addresses, and the emitter builds `arm_lbls[]` indexed by `(target-fnAddr)/4` with an `L__brfallback` label for external calls. Validated `0x3a73678`, `0x3aeee94`, `0x3af6ef0`, `0x3af7088` (OK=16 FAIL=0).
- `Java_com_epicgames_ue4_GameActivity_nativeResumeMainInit` at `0x2d9a3e8` (76 B): sets byte `0x7a23938 = 1`, then polls byte `0x7a237d0` in a loop (sleeps 10 ms via `0x3ac84f0` with float `0x3c23d70a`) until it becomes non-zero, then returns.
- The only static writer of `0x7a237d0` is `0x2d9a628` (3488 B, heavy engine init, store at `0x2d9b108`); it is called from `0x2d9e850` (184 B), which is called from `0x2db7258` (348 B, no static `bl` callers -> passed as a callback/function pointer). So `nativeResumeMainInit` must run concurrently with the `0x2db7258`/`0x2d9e850` path (or after it has set the flag); calling it alone loops forever.
- `0x2d9e850(x0=state)`: saves `x0` in `x19`, calls `gettid`, `pthread_attr_init`, `pthread_attr_setdetachstate`, creates a thread with `pthread_create(&global_0x7a23888, attr, 0x2d9e908, x0)`, then calls `0x2d9a628(x0)` directly in the caller thread. `0x2d9e908` is the real engine/main-loop thread routine (reads state fields at `x0+56/+192/+208`, stores at `+8/+56`, calls engine helpers). An exploratory call of `0x2d9e850` with a zeroed state struct in `g_mem` (`maininit_test.c`) hangs (timeout after 6 s) because the real init needs valid JNI/state/platform and the full function graph; no crash was observed. `RT_CALL_TRACE=1` call tracing shows:
  - Worker thread `0x2d9e908` calls `gettid`, `pthread_setname_np`, `pthread_key_create`, `syscall`, `ALooper_prepare`, `ALooper_addFd`, then loops in `ALooper_pollAll(-1, ...)` (with `ALooper_pollAll` now sleeping 1 ms and returning `ALOOPER_POLL_TIMEOUT=-3` to avoid a 100% CPU busy loop).
  - Main thread inside `0x2d9a628` calls logging (`0x3bd3894` with tag `"AndroidMain"`), `0x3ac3ce8`, `0x3a72b00`, `ANativeActivity_setWindowFormat`, `getrlimit/setrlimit`, then `dlopen("libandroid.so")` and `dlsym("AMotionEvent_getAxisValue")` (both now return non-null fake handle/pointer), then `0x3ac4470 -> 0x3acafe8` which repeatedly calls `0x3acd0b4` (string append) and does not reach the flag write with the zeroed state. No crash; stopping there for now.
- Batch test: `build-batches.ps1 -So <so> -Start 0 -Count 500 -ChunkSize 250 -Link` generated 2 chunks (3.44 MB), linked in 21.4 s total, binary reported `registered=500`, `0x2d90e88` -> `ret=0x1`.

## Known limitations

- Generated C from all 358k functions in one file is impractical on a weak PC; batch emission is the next step.
- Many libc++/platform imports are no-ops for now (GLES/EGL/OpenSLES/EOS/Android/stdio formatting with varargs).
- Threads are real Win32 threads, but each worker consumes 256 KiB of emulated heap for its stack + 4 KiB TLS (16 MiB heap limits thread count); JNI/array/string tables are not fully synchronized; `pthread_cond_timedwait` uses a fixed ~50 ms timeout instead of the absolute deadline; detached thread handle cleanup is minimal.
- This spike does not build the game; it is the foundation for the native runtime.
