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

#[cfg(test)]
mod tests {
    use super::*;
    use std::net::UdpSocket;
    use std::os::windows::io::{FromRawSocket, RawSocket};
    use windows_sys::Win32::Networking::WinSock::{
        AF_INET, INVALID_SOCKET, IPPROTO_UDP, SOCK_DGRAM, SOCKADDR_IN, SOL_SOCKET, bind,
        setsockopt, socket,
    };

    #[test]
    fn winsock_accepts_sideswipe_reuse_and_multicast_options() {
        // Rust's UDP constructor initializes Winsock for the process.
        let _winsock = UdpSocket::bind("127.0.0.1:0").unwrap();
        let raw = unsafe { socket(i32::from(AF_INET), SOCK_DGRAM, IPPROTO_UDP) };
        assert_ne!(raw, INVALID_SOCKET);
        let udp = unsafe { UdpSocket::from_raw_socket(raw as RawSocket) };
        let set = |level, option, value: u32| {
            assert_eq!(
                unsafe {
                    setsockopt(
                        raw,
                        level,
                        option,
                        (&value as *const u32).cast(),
                        size_of::<u32>() as i32,
                    )
                },
                0
            );
        };

        let reuse = luna_windows_android_sockopt(1, 15, true);
        assert_eq!(reuse, SO_REUSEADDR);
        assert_eq!(luna_windows_android_sockopt(1, 15, false), 15);
        set(SOL_SOCKET, SO_REUSEADDR, 1);
        set(SOL_SOCKET, reuse, 1);
        let address = SOCKADDR_IN {
            sin_family: AF_INET,
            ..SOCKADDR_IN::default()
        };
        assert_eq!(
            unsafe {
                bind(
                    raw,
                    (&address as *const SOCKADDR_IN).cast(),
                    size_of::<SOCKADDR_IN>() as i32,
                )
            },
            0
        );
        set(
            IPPROTO_IP,
            luna_windows_android_sockopt(IPPROTO_IP, 34, true),
            0,
        );
        set(
            IPPROTO_IP,
            luna_windows_android_sockopt(IPPROTO_IP, 33, true),
            1,
        );
        assert!(!udp.multicast_loop_v4().unwrap());
        assert_eq!(udp.multicast_ttl_v4().unwrap(), 1);
    }
}
