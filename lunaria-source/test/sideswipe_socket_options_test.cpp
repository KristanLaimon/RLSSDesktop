#include <winsock2.h>
#include <ws2tcpip.h>
#include <cassert>
#include <cstdio>
#include "luna_windows_socket_options.h"

int main()
{
  WSADATA data;
  assert(WSAStartup(MAKEWORD(2, 2), &data) == 0);
  SOCKET socket_fd = socket(AF_INET, SOCK_DGRAM, IPPROTO_UDP);
  assert(socket_fd != INVALID_SOCKET);
  int yes = 1;
  assert(luna_windows_android_sockopt(1, 15, true) == SO_REUSEADDR);
  assert(luna_windows_android_sockopt(1, 15, false) == 15);
  assert(setsockopt(socket_fd, SOL_SOCKET, SO_REUSEADDR, (const char *)&yes, sizeof yes) == 0);
  int reuse = luna_windows_android_sockopt(1, 15, true);
  assert(setsockopt(socket_fd, SOL_SOCKET, reuse, (const char *)&yes, sizeof yes) == 0);
  sockaddr_in address{};
  address.sin_family = AF_INET;
  assert(bind(socket_fd, (sockaddr *)&address, sizeof address) == 0);
  DWORD loop = 0, ttl = 1;
  assert(setsockopt(socket_fd, IPPROTO_IP, luna_windows_android_sockopt(0, 34, true),
                    (const char *)&loop, sizeof loop) == 0);
  assert(setsockopt(socket_fd, IPPROTO_IP, luna_windows_android_sockopt(0, 33, true),
                    (const char *)&ttl, sizeof ttl) == 0);
  DWORD actual = 99;
  int length = sizeof actual;
  assert(getsockopt(socket_fd, IPPROTO_IP, IP_MULTICAST_LOOP, (char *)&actual, &length) == 0);
  assert(actual == 0);
  actual = 0;
  length = sizeof actual;
  assert(getsockopt(socket_fd, IPPROTO_IP, IP_MULTICAST_TTL, (char *)&actual, &length) == 0);
  assert(actual == 1);
  assert(closesocket(socket_fd) == 0);
  assert(WSACleanup() == 0);
  std::puts("Sideswipe UDP reuse and multicast options accepted by Winsock");
}
