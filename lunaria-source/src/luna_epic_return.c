/* Small GUI-subsystem handler for Windows protocol activation. It only
 * forwards the opaque link to the requesting game process on this PC. */
#include <windows.h>
#include <shellapi.h>
#include <stdio.h>
#include <stdlib.h>
#include "luna_epic_browser.h"

static int forward_return(const wchar_t *target, const wchar_t *link)
{
  wchar_t *end;
  DWORD pid = wcstoul(target, &end, 10);
  if (!pid || *end || wcslen(link) < 38 || wcslen(link) >= LUNA_EPIC_URI_MAX) return 1;
  char uri[LUNA_EPIC_URI_MAX], scheme[37];
  int length = WideCharToMultiByte(CP_UTF8, WC_ERR_INVALID_CHARS, link, -1, uri, sizeof uri, NULL, NULL);
  if (length < 39) return 1;
  memcpy(scheme, uri, 36);
  scheme[36] = 0;
  if (!luna_epic_return_valid(scheme, uri)) return 1;
  wchar_t name[96];
  swprintf(name, 96, L"\\\\.\\pipe\\Lunaria.Sideswipe.%lu", pid);
  HANDLE pipe = CreateFileW(name, GENERIC_READ | GENERIC_WRITE, 0, NULL, OPEN_EXISTING,
                            SECURITY_SQOS_PRESENT | SECURITY_IDENTIFICATION, NULL);
  if (pipe == INVALID_HANDLE_VALUE) return 1;
  ULONG owner;
  DWORD sent;
  int result = 1;
  if (GetNamedPipeServerProcessId(pipe, &owner) && owner == pid &&
      WriteFile(pipe, uri, (DWORD)length-1, &sent, NULL) && sent == (DWORD)length-1) {
    /* Keep the sender alive for identity verification. Do not wait for the
     * browser, or for login to complete in the game. */
    ULONGLONG limit = GetTickCount64() + 10000;
    DWORD available;
    while (GetTickCount64() < limit && PeekNamedPipe(pipe, NULL, 0, NULL, &available, NULL)) {
      if (available) { result = 0; break; }
      Sleep(20);
    }
  }
  SecureZeroMemory(uri, sizeof uri);
  CloseHandle(pipe);
  return result;
}

int WINAPI wWinMain(HINSTANCE instance, HINSTANCE prev, PWSTR args, int show)
{
  (void)instance; (void)prev; (void)args; (void)show;
  int argc;
  wchar_t **argv = CommandLineToArgvW(GetCommandLineW(), &argc);
  if (!argv) return 1;
  int result = argc == 3 ? forward_return(argv[1], argv[2]) : 1;
  LocalFree(argv);
  return result;
}
