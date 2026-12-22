#define LUNARIA_SYMLINK_NATIVE
#include "lunaria_os.h"
#include <assert.h>
#include <stdio.h>

/* Android's libcurl checks priority data alongside read/write readiness. */
enum { ANDROID_IN = 1, ANDROID_PRI = 2, ANDROID_OUT = 4, ANDROID_WRNORM = 0x100 };
static int poll_guest(int fd, uint16_t events, int timeout_ms)
{
  struct { int32_t fd; uint16_t events, revents; } guest = {fd, events, 0};
  struct pollfd host;
  uint16_t requested;
  luna_poll_load_android(&host, &guest, 1, &requested);
  int ready = luna_socket_poll(&host, 1, timeout_ms);
  if (ready < 0) {
    perror("poll");
    return -1;
  }
  luna_poll_store_android(&guest, &host, 1, &requested);
  assert(ready == (guest.revents != 0));
  return guest.revents;
}

static void test_pipe_poll(void)
{
  int pipe_fds[2];
  assert(luna_os_pipe_open(pipe_fds, 1, 1) == 0);
  assert(poll_guest(pipe_fds[0], ANDROID_IN, 0) == 0);
  assert(poll_guest(pipe_fds[1], ANDROID_OUT, 0) == ANDROID_OUT);

  int reader = luna_fd_dup(pipe_fds[0], 0, 1);
  assert(reader >= 0);
  assert(luna_fd_close(pipe_fds[0]) == 0);
  assert(luna_fd_write(pipe_fds[1], "p", 1) == 1);
  assert(poll_guest(reader, ANDROID_IN, 0) == ANDROID_IN);
  char data;
  assert(luna_fd_read(reader, &data, 1) == 1 && data == 'p');
  assert(poll_guest(reader, ANDROID_IN, 0) == 0);
  assert(luna_fd_close(pipe_fds[1]) == 0);
  struct pollfd closed = luna_pollfd_make(reader, POLLIN);
  assert(luna_socket_poll(&closed, 1, 0) == 1 && (closed.revents & POLLHUP));
  assert(luna_fd_close(reader) == 0);
}

static void test_epoll_event_counter(void)
{
  int poller = luna_os_poll_create(1);
  int counter = luna_os_event_open(0, 1);
  assert(poller >= 0 && counter >= 0);
  enum { ADD = 1, MOD = 3, EDGE = 0x80000000u, ONESHOT = 0x40000000u };
  luna_os_poll_event interest = {ANDROID_IN | EDGE, UINT64_C(0xfedcba9876543210)};
  luna_os_poll_event ready;
  assert(luna_os_poll_ctl(poller, ADD, counter, &interest) == 0);
  assert(luna_os_poll_wait(poller, &ready, 1, 0) == 0);
  int duplicate = luna_fd_dup(counter, 0, 1);
  assert(duplicate >= 0);
  assert(luna_os_event_signal(duplicate, 1) == 0);
  assert(luna_os_poll_wait(poller, &ready, 1, 0) == 1);
  assert(ready.events == ANDROID_IN && ready.data == interest.data);
  assert(luna_os_poll_wait(poller, &ready, 1, 0) == 0);
  uint64_t value;
  assert(luna_os_event_drain(counter, &value) == 0 && value == 1);
  assert(luna_os_event_signal(duplicate, 2) == 0);
  assert(luna_os_poll_wait(poller, &ready, 1, 0) == 1);
  interest.events = ANDROID_IN | ONESHOT;
  assert(luna_os_poll_ctl(poller, MOD, counter, &interest) == 0);
  assert(luna_os_poll_wait(poller, &ready, 1, 0) == 1);
  assert(luna_os_poll_wait(poller, &ready, 1, 0) == 0);
  assert(luna_os_poll_ctl(poller, MOD, counter, &interest) == 0);
  assert(luna_fd_close(counter) == 0);
  assert(luna_os_poll_wait(poller, &ready, 1, 0) == 1);
  assert(luna_fd_close(duplicate) == 0);
  assert(luna_os_poll_wait(poller, &ready, 1, 0) == 0);
  assert(luna_fd_close(poller) == 0);
}

static void test_epoll_socket(void)
{
  int pair[2];
  assert(luna_socket_pair(AF_UNIX, SOCK_STREAM, 0, pair) == 0);
  int poller = luna_os_poll_create(1);
  assert(poller >= 0);
  luna_os_poll_event interest = {ANDROID_IN, 42};
  luna_os_poll_event ready;
  assert(luna_os_poll_ctl(poller, 1, pair[0], &interest) == 0);
  assert(luna_os_poll_wait(poller, &ready, 1, 0) == 0);
  assert(luna_socket_send(pair[1], "x", 1, 0) == 1);
  assert(luna_os_poll_wait(poller, &ready, 1, 1000) == 1);
  assert(ready.events == ANDROID_IN && ready.data == 42);
  assert(luna_os_poll_ctl(poller, 2, pair[0], NULL) == 0);
  assert(luna_os_poll_wait(poller, &ready, 1, 0) == 0);
  assert(luna_fd_close(pair[0]) == 0);
  assert(luna_fd_close(pair[1]) == 0);
  assert(luna_fd_close(poller) == 0);
}

static void test_epoll_full_result_buffer(void)
{
  int poller = luna_os_poll_create(1);
  int first = luna_os_event_open(1, 1);
  int second = luna_os_event_open(1, 1);
  assert(poller >= 0 && first >= 0 && second >= 0);
  luna_os_poll_event interest = {ANDROID_IN | UINT32_C(0x80000000), 1};
  assert(luna_os_poll_ctl(poller, 1, first, &interest) == 0);
  interest.data = 2;
  assert(luna_os_poll_ctl(poller, 1, second, &interest) == 0);
  luna_os_poll_event ready;
  assert(luna_os_poll_wait(poller, &ready, 1, 0) == 1 && ready.data == 1);
  assert(luna_os_poll_wait(poller, &ready, 1, 0) == 1 && ready.data == 2);
  assert(luna_os_poll_wait(poller, &ready, 1, 0) == 0);
  assert(luna_fd_close(first) == 0);
  assert(luna_fd_close(second) == 0);
  assert(luna_fd_close(poller) == 0);
}

int main(void)
{
  WSADATA winsock;
  assert(WSAStartup(MAKEWORD(2, 2), &winsock) == 0);
  int pair[2];
  assert(luna_socket_pair(AF_UNIX, SOCK_STREAM, 0, pair) == 0);
  const int writing = ANDROID_OUT | ANDROID_WRNORM;
  if (poll_guest(pair[0], writing | ANDROID_PRI, 1000) != writing) return 1;
  assert(poll_guest(pair[0], ANDROID_IN | ANDROID_PRI, 0) == 0);
  assert(luna_socket_send(pair[1], "a", 1, 0) == 1);
  assert(poll_guest(pair[0], ANDROID_IN | ANDROID_PRI, 1000) == ANDROID_IN);
  char data;
  assert(luna_socket_recv(pair[0], &data, 1, 0) == 1 && data == 'a');
  assert(luna_socket_send(pair[1], "b", 1, MSG_OOB) == 1);
  assert(poll_guest(pair[0], ANDROID_PRI, 1000) == ANDROID_PRI);
  assert(luna_fd_close(pair[0]) == 0);
  assert(luna_fd_close(pair[1]) == 0);
  test_pipe_poll();
  test_epoll_event_counter();
  test_epoll_socket();
  test_epoll_full_result_buffer();
  assert(WSACleanup() == 0);
  puts("Android poll and epoll passed for pipes, counters and Winsock loopback");
}
