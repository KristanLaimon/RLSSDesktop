/* Explicit interactive test. Supply the static protocol name from the APK
 * on stdin, never a browser URL. No Epic account or network is involved. */
#include <windows.h>
#include <shellapi.h>
#include <stdio.h>
#include "luna_epic_browser.h"

int main(void)
{
  char scheme[64];
  if (!fgets(scheme, sizeof scheme, stdin)) return 2;
  scheme[strcspn(scheme, "\r\n")] = 0;
  if (!luna_epic_scheme_valid(scheme)) return 3;
  if (!luna_epic_return_begin(scheme)) {
    fprintf(stderr, "Registration unavailable (Windows status %lu)\n", GetLastError());
    return 4;
  }
  char request[160], received[LUNA_EPIC_URI_MAX];
  snprintf(request, sizeof request, "%s://test/return?source=local&check=1", scheme);
  if ((INT_PTR)ShellExecuteA(NULL, "open", request, NULL, NULL, SW_HIDE) <= 32) return 5;
  ULONGLONG end = GetTickCount64() + 10000;
  while (!luna_epic_return_take(received)) {
    if (GetTickCount64() >= end) return 6;
    Sleep(20);
  }
  if (strcmp(request, received)) return 7;
  HKEY key;
  if (RegOpenKeyExA(HKEY_CLASSES_ROOT, scheme, 0, KEY_READ, &key) != ERROR_FILE_NOT_FOUND)
    return 8;
  puts("Synthetic Sideswipe URL reached only the local test process and its association was removed");
  return 0;
}
