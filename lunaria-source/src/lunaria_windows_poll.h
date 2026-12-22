/* SPDX-License-Identifier: MPL-2.0 */
/* Descriptor lookup and blocking stay behind socket_lock. Rust owns the
 * epoll watch list, Winsock snapshot and guest readiness history. */
enum {
  WIN_EPOLL_IN = 0x001, WIN_EPOLL_OUT = 0x004,
  WIN_EPOLL_RDNORM = 0x040, WIN_EPOLL_WRNORM = 0x100,
  WIN_EPOLL_ADD = 1, WIN_EPOLL_DEL = 2, WIN_EPOLL_MOD = 3
};
#define WIN_EPOLL_READ (WIN_EPOLL_IN | WIN_EPOLL_RDNORM)
#define WIN_EPOLL_WRITE (WIN_EPOLL_OUT | WIN_EPOLL_WRNORM)
#define WIN_EVENT_MAX_COUNT (UINT64_MAX - UINT64_C(1))

struct win_readiness {
  SOCKET socket;
  uint32_t event_ready;
  uint64_t read_epoch, write_epoch;
};
enum win_epoll_change_result {
  WIN_EPOLL_OK, WIN_EPOLL_EXISTS, WIN_EPOLL_MISSING, WIN_EPOLL_NO_MEMORY
};
extern struct win_epoll *win_epoll_new(void);
extern bool win_epoll_supported(uint32_t events);
extern void win_epoll_forget(struct win_epoll *poller, const void *description);
extern enum win_epoll_change_result win_epoll_change(struct win_epoll *poller, int op, int fd,
                                                     const void *description, const luna_os_poll_event *interest);
extern int win_epoll_scan(struct win_epoll *poller, luna_os_poll_event *events, int capacity,
                          void (*snapshot)(const void *, struct win_readiness *));

static void win_epoll_forget_locked(struct socket_state *description)
{
  for (struct socket_fd *fd = sockets; fd; fd = fd->next)
    if (fd->state->poller) win_epoll_forget(fd->state->poller, description);
}

static int win_event_transfer(int fd, uint64_t *count, bool writing)
{
  const uint64_t amount = writing ? *count : 0;
  if (writing && amount == UINT64_MAX) {
    errno = EINVAL;
    return -1;
  }
  int error = 0;
  uint64_t identity = 0;
  AcquireSRWLockExclusive(&socket_lock);
  for (;;) {
    struct socket_fd *descriptor = socket_find_locked(fd);
    if (!descriptor || (identity && identity != descriptor->state->identity)) {
      error = EBADF;
      break;
    }
    struct socket_state *event = descriptor->state;
    if (event->kind != WIN_FD_EVENT) {
      error = EINVAL;
      break;
    }
    identity = event->identity;
    if (writing && amount <= WIN_EVENT_MAX_COUNT - event->event_count) {
      event->event_count += amount;
      if (event->event_count == WIN_EVENT_MAX_COUNT) ++event->write_epoch;
      WakeAllConditionVariable(&descriptor_changed);
      break;
    }
    if (!writing && event->event_count) {
      if (count) *count = event->event_count;
      event->event_count = 0;
      ++event->read_epoch;
      WakeAllConditionVariable(&descriptor_changed);
      break;
    }
    if (event->nonblock) {
      error = EAGAIN;
      break;
    }
    if (!SleepConditionVariableSRW(&descriptor_changed, &socket_lock, INFINITE, 0)) {
      error = EIO;
      break;
    }
  }
  ReleaseSRWLockExclusive(&socket_lock);
  if (error) errno = error;
  return error ? -1 : 0;
}

int luna_os_event_open(unsigned initval, int nonblock)
{
  return wrap_descriptor(INVALID_SOCKET, WIN_FD_EVENT, nonblock, initval, NULL);
}

int luna_os_event_signal(int fd, uint64_t count)
{
  return win_event_transfer(fd, &count, true);
}

int luna_os_event_drain(int fd, uint64_t *out)
{
  return win_event_transfer(fd, out, false);
}

static ptrdiff_t win_event_fd_io(int fd, void *buffer, size_t length, bool writing)
{
  uint64_t count = 0;
  if (length < sizeof count || (writing && length != sizeof count)) {
    errno = EINVAL;
    return -1;
  }
  if (!buffer) {
    errno = EFAULT;
    return -1;
  }
  if (writing) memcpy(&count, buffer, sizeof count);
  if (win_event_transfer(fd, &count, writing)) return -1;
  if (!writing) memcpy(buffer, &count, sizeof count);
  return sizeof count;
}

static uint32_t win_event_ready(const struct socket_state *event)
{
  uint32_t bits = event->event_count ? WIN_EPOLL_READ : 0;
  if (event->event_count < WIN_EVENT_MAX_COUNT) bits |= WIN_EPOLL_WRITE;
  return bits;
}

/* Polling snapshots readiness. Record transitions observed by guest I/O too,
 * so draining a socket and receiving again between snapshots cannot hide
 * the next edge. The descriptor and native socket must still match. */
static void win_socket_epoch(int fd, SOCKET socket, bool writing)
{
  AcquireSRWLockExclusive(&socket_lock);
  struct socket_fd *entry = socket_find_locked(fd);
  if (entry && entry->socket == socket) {
    if (writing) ++entry->state->write_epoch;
    else ++entry->state->read_epoch;
  }
  ReleaseSRWLockExclusive(&socket_lock);
}

static void win_socket_io_completed(int fd, SOCKET socket, bool writing, bool peek,
                                    size_t requested, size_t moved, int error)
{
  if (peek || !requested) return;
  if (error == WSAEWOULDBLOCK || (!error && (writing ? moved < requested : moved > 0)))
    win_socket_epoch(fd, socket, writing);
}

int luna_os_poll_create(int cloexec)
{
  struct win_epoll *poller = win_epoll_new();
  if (!poller) {
    errno = ENOMEM;
    return -1;
  }
  int fd = wrap_descriptor(INVALID_SOCKET, WIN_FD_EPOLL, 0, 0, poller);
  if (fd < 0) {
    win_epoll_free(poller);
    return -1;
  }
  if (!cloexec && luna_fd_cloexec(fd, 0)) {
    int error = errno;
    luna_fd_close(fd);
    errno = error;
    return -1;
  }
  return fd;
}

int luna_os_poll_ctl(int pollfd, int op, int fd, const luna_os_poll_event *event)
{
  if (op != WIN_EPOLL_ADD && op != WIN_EPOLL_MOD && op != WIN_EPOLL_DEL) {
    errno = EINVAL;
    return -1;
  }
  if (op != WIN_EPOLL_DEL && !event) {
    errno = EFAULT;
    return -1;
  }
  if (op != WIN_EPOLL_DEL && !win_epoll_supported(event->events)) {
    errno = EOPNOTSUPP;
    return -1;
  }
  int error = 0;
  AcquireSRWLockExclusive(&socket_lock);
  struct socket_fd *owner = socket_find_locked(pollfd);
  struct socket_fd *watched = socket_find_locked(fd);
  if (!owner) {
    error = file_descriptor_handle(pollfd) == -1 ? EBADF : EINVAL;
  } else if (!owner->state->poller) {
    error = EINVAL;
  } else if (!watched) {
    error = file_descriptor_handle(fd) == -1 ? EBADF : EPERM;
  } else if (owner->state == watched->state) {
    error = EINVAL;
  } else if (watched->state->kind == WIN_FD_EPOLL) {
    error = EOPNOTSUPP;
  } else {
    const luna_os_poll_event *interest = op == WIN_EPOLL_DEL ? NULL : event;
    switch (win_epoll_change(owner->state->poller, op, fd, watched->state, interest)) {
    case WIN_EPOLL_OK: break;
    case WIN_EPOLL_EXISTS: error = EEXIST; break;
    case WIN_EPOLL_MISSING: error = ENOENT; break;
    case WIN_EPOLL_NO_MEMORY: error = ENOMEM; break;
    }
  }
  if (!error) WakeAllConditionVariable(&descriptor_changed);
  ReleaseSRWLockExclusive(&socket_lock);
  if (error) errno = error;
  return error ? -1 : 0;
}

static void win_epoll_snapshot(const void *description, struct win_readiness *ready)
{
  const struct socket_state *state = description;
  ready->socket = state->kind == WIN_FD_SOCKET ? state->watch_socket : INVALID_SOCKET;
  ready->event_ready = state->kind == WIN_FD_EVENT ? win_event_ready(state) : 0;
  ready->read_epoch = state->read_epoch;
  ready->write_epoch = state->write_epoch;
}

int luna_os_poll_wait(int pollfd, luna_os_poll_event *events, int max_events, int timeout_ms)
{
  if (!events || max_events <= 0) {
    errno = EINVAL;
    return -1;
  }
  uint64_t identity = 0;
  const ULONGLONG started = GetTickCount64();
  AcquireSRWLockExclusive(&socket_lock);
  int ready;
  for (;;) {
    struct socket_fd *fd = socket_find_locked(pollfd);
    if (!fd || (identity && identity != fd->state->identity)) {
      errno = !identity && file_descriptor_handle(pollfd) != -1 ? EINVAL : EBADF;
      ready = -1;
      break;
    }
    if (!fd->state->poller) {
      errno = EINVAL;
      ready = -1;
      break;
    }
    identity = fd->state->identity;
    ready = win_epoll_scan(fd->state->poller, events, max_events, win_epoll_snapshot);
    if (ready < 0) ready = failed();
    if (ready || !timeout_ms) break;
    const ULONGLONG elapsed = GetTickCount64() - started;
    if (timeout_ms > 0 && elapsed >= (ULONGLONG)timeout_ms) break;
    /* Native sockets are sampled. Counter writes, ctl and close can wake
     * waiters immediately through the same lock. The ARM scheduler polls at 0. */
    DWORD delay = 2;
    if (timeout_ms > 0 && (ULONGLONG)timeout_ms - elapsed < delay)
      delay = (DWORD)((ULONGLONG)timeout_ms - elapsed);
    if (!SleepConditionVariableSRW(&descriptor_changed, &socket_lock, delay, 0) &&
        GetLastError() != ERROR_TIMEOUT) {
      errno = EIO;
      ready = -1;
      break;
    }
  }
  ReleaseSRWLockExclusive(&socket_lock);
  return ready;
}
