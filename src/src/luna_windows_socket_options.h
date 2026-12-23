#ifndef LUNA_WINDOWS_SOCKET_OPTIONS_H
#define LUNA_WINDOWS_SOCKET_OPTIONS_H

/* Winsock's reuse-address permits the Sideswipe UDP listener to share a
 * port; it does not reproduce Linux SO_REUSEPORT's packet distribution. */
static inline int luna_windows_android_sockopt(int level, int name, bool sideswipe)
{
  if (level == 1 && name == 15 && sideswipe) return SO_REUSEADDR;
  if (level == IPPROTO_IP) {
    switch (name) {
    case 8: return IP_PKTINFO;
    case 32: return IP_MULTICAST_IF;
    case 33: return IP_MULTICAST_TTL;
    case 34: return IP_MULTICAST_LOOP;
    case 35: return IP_ADD_MEMBERSHIP;
    case 36: return IP_DROP_MEMBERSHIP;
    }
  }
  if (level == IPPROTO_IPV6 && name == 26) return IPV6_V6ONLY;
  return name;
}

#endif
