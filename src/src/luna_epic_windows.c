/* The only host callback supported here is the Sideswipe APK's own
 * eos_login_protocol_scheme. No web session data is read or stored. */
#include <windows.h>
#include <shlobj.h>
#include <stdio.h>
#include <stdlib.h>
#include "luna_epic_browser.h"

static HANDLE server = INVALID_HANDLE_VALUE;
static wchar_t key_path[96], helper[MAX_PATH], command[MAX_PATH + 64];
static char protocol[37];
static ULONGLONG expires, next_poll;
static HKEY keys[4];
static const wchar_t *const parts[] = {key_path, L"shell", L"open", L"command"};
static bool published, cleanup_hook;

static bool set_string(HKEY key, const wchar_t *name, const wchar_t *value)
{
  return RegSetValueExW(key, name, 0, REG_SZ, (const BYTE *)value,
                       (DWORD)((wcslen(value) + 1) * sizeof(wchar_t))) == ERROR_SUCCESS;
}

void luna_epic_return_end(void)
{
  if (server != INVALID_HANDLE_VALUE) CloseHandle(server);
  server = INVALID_HANDLE_VALUE;
  if (!keys[0]) return;
  /* A changed association is no longer ours. Never recursively delete a
   * protocol, and never touch a key that existed before registration. */
  wchar_t value[MAX_PATH + 64];
  DWORD bytes = sizeof value;
  bool owned = !published ||
    (RegGetValueW(keys[3], NULL, NULL, RRF_RT_REG_SZ, NULL, value, &bytes) == ERROR_SUCCESS &&
     !wcscmp(value, command));
  for (int i = 3; i >= 0; --i) {
    if (!keys[i]) continue;
    RegCloseKey(keys[i]);
    keys[i] = NULL;
    if (owned && RegDeleteKeyW(i ? keys[i-1] : HKEY_CURRENT_USER, parts[i]) != ERROR_SUCCESS)
      owned = false;
  }
  if (published && owned) {
    SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, NULL, NULL);
    fprintf(stderr, "[browser] temporary Epic association removed\n");
  }
  published = false;
}

bool luna_epic_return_begin(const char *scheme)
{
  if (!luna_epic_scheme_valid(scheme)) return false;
  if (published && !strcmp(protocol, scheme)) {
    expires = GetTickCount64() + 600000;
    return true;
  }
  if (published) return false;
  DWORD n = GetModuleFileNameW(NULL, helper, MAX_PATH);
  if (!n || n >= MAX_PATH) return false;
  wchar_t *base = wcsrchr(helper, L'\\');
  const wchar_t filename[] = L"lunaria-epic-return.exe";
  if (!base || (size_t)(base - helper) + 1 + wcslen(filename) >= MAX_PATH) return false;
  wcscpy(base + 1, filename);
  if (GetFileAttributesW(helper) == INVALID_FILE_ATTRIBUTES) return false;
  wchar_t name[37];
  if (!MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, scheme, -1, name, 37)) return false;
  HKEY other;
  LSTATUS status = RegOpenKeyExW(HKEY_CLASSES_ROOT, name, 0, KEY_READ, &other);
  if (status == ERROR_SUCCESS) RegCloseKey(other);
  if (status != ERROR_FILE_NOT_FOUND) return false;
  if (!cleanup_hook) {
    if (atexit(luna_epic_return_end) != 0) return false;
    cleanup_hook = true;
  }
  DWORD pid = GetCurrentProcessId();
  wchar_t pipe[96];
  swprintf(pipe, 96, L"\\\\.\\pipe\\Lunaria.Sideswipe.%lu", pid);
  server = CreateNamedPipeW(pipe, PIPE_ACCESS_DUPLEX | FILE_FLAG_FIRST_PIPE_INSTANCE,
                           PIPE_TYPE_MESSAGE | PIPE_READMODE_MESSAGE | PIPE_NOWAIT | PIPE_REJECT_REMOTE_CLIENTS,
                           1, 16, LUNA_EPIC_URI_MAX, 0, NULL);
  if (server == INVALID_HANDLE_VALUE) return false;
  swprintf(key_path, 96, L"Software\\Classes\\%ls", name);
  swprintf(command, MAX_PATH + 64, L"\"%ls\" %lu \"%%1\"", helper, pid);
  for (int i = 0; i < 4; ++i) {
    DWORD disposition;
    HKEY key;
    status = RegCreateKeyExW(i ? keys[i-1] : HKEY_CURRENT_USER, parts[i], 0, NULL,
                             REG_OPTION_VOLATILE, KEY_READ | KEY_WRITE, NULL, &key, &disposition);
    if (status != ERROR_SUCCESS) goto fail;
    if (disposition != REG_CREATED_NEW_KEY) {
      RegCloseKey(key);
      goto fail;
    }
    keys[i] = key;
  }
  if (!set_string(keys[3], NULL, command) ||
      !set_string(keys[0], NULL, L"URL:RL Sideswipe (Lunaria)") ||
      !set_string(keys[0], L"URL Protocol", L"")) goto fail;
  memcpy(protocol, scheme, sizeof protocol);
  published = true;
  expires = GetTickCount64() + 600000;
  next_poll = 0;
  SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, NULL, NULL);
  fprintf(stderr, "[browser] temporary Epic return ready\n");
  return true;
fail:
  luna_epic_return_end();
  return false;
}

static bool client_is_helper(void)
{
  ULONG pid;
  if (!GetNamedPipeClientProcessId(server, &pid)) return false;
  HANDLE process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid);
  if (!process) return false;
  wchar_t path[MAX_PATH];
  DWORD length = MAX_PATH;
  bool match = QueryFullProcessImageNameW(process, 0, path, &length) && !_wcsicmp(path, helper);
  CloseHandle(process);
  return match;
}

bool luna_epic_return_take(char *uri)
{
  if (!published) return false;
  ULONGLONG now = GetTickCount64();
  if (now < next_poll) return false;
  if (now >= expires) {
    luna_epic_return_end();
    return false;
  }
  next_poll = now + 30;
  if (!ConnectNamedPipe(server, NULL)) {
    DWORD error = GetLastError();
    if (error == ERROR_NO_DATA) DisconnectNamedPipe(server);
    if (error != ERROR_PIPE_CONNECTED) return false;
  }
  DWORD received;
  if (!ReadFile(server, uri, LUNA_EPIC_URI_MAX - 1, &received, NULL)) {
    if (GetLastError() != ERROR_NO_DATA) DisconnectNamedPipe(server);
    return false;
  }
  uri[received] = 0;
  if (!client_is_helper() || received != strlen(uri) || !luna_epic_return_valid(protocol, uri)) {
    SecureZeroMemory(uri, received);
    DisconnectNamedPipe(server);
    return false;
  }
  DWORD sent;
  WriteFile(server, "1", 1, &sent, NULL);
  luna_epic_return_end();
  return true;
}
