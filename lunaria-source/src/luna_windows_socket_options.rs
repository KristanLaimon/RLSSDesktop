// SPDX-License-Identifier: MPL-2.0

use windows_sys::Win32::Networking::WinSock::{
    IP_ADD_MEMBERSHIP, IP_DROP_MEMBERSHIP, IP_MULTICAST_IF, IP_MULTICAST_LOOP, IP_MULTICAST_TTL,
    IP_PKTINFO, IPPROTO_IP, IPPROTO_IPV6, IPV6_V6ONLY, SO_REUSEADDR,
};

#[unsafe(no_mangle)]
extern "C" fn luna_windows_android_sockopt(level: i32, name: i32, sideswipe: bool) -> i32 {
    const ANDROID_SOL_SOCKET: i32 = 1;
    const ANDROID_SO_REUSEPORT: i32 = 15;
    match (level, name) {
        // Winsock lets the Sideswipe UDP listeners share the port.
        (ANDROID_SOL_SOCKET, ANDROID_SO_REUSEPORT) if sideswipe => SO_REUSEADDR,
        (IPPROTO_IP, 8) => IP_PKTINFO,
        (IPPROTO_IP, 32) => IP_MULTICAST_IF,
        (IPPROTO_IP, 33) => IP_MULTICAST_TTL,
        (IPPROTO_IP, 34) => IP_MULTICAST_LOOP,
        (IPPROTO_IP, 35) => IP_ADD_MEMBERSHIP,
        (IPPROTO_IP, 36) => IP_DROP_MEMBERSHIP,
        (IPPROTO_IPV6, 26) => IPV6_V6ONLY,
        _ => name,
    }
}
