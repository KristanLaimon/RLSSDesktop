#[unsafe(no_mangle)]
pub extern "C" fn luna_default_guest_rlimit(resource: u32, arm64: bool, stack_size: u64) -> u64 {
    const RLIMIT_STACK: u32 = 3;
    const RLIMIT_NOFILE: u32 = 7;
    const RLIMIT_AS: u32 = 9;
    match resource {
        RLIMIT_STACK => stack_size,
        RLIMIT_NOFILE => 1024,
        RLIMIT_AS if arm64 => u64::MAX,
        RLIMIT_AS => 0xc000_0000,
        _ => 0x4000_0000,
    }
}
