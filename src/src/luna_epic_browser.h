#pragma once

#include <stdbool.h>
#include <string.h>
#include <strings.h>

#define LUNA_EPIC_URI_MAX 8192

/* The protocol comes from the game's own eos_login_protocol_scheme resource. */
static inline bool luna_epic_scheme_valid(const char *scheme)
{
  if (!scheme || strlen(scheme) != 36 || strncmp(scheme, "eos.", 4)) return false;
  return strspn(scheme + 4, "abcdefghijklmnopqrstuvwxyz0123456789") == 32;
}

static inline bool luna_epic_return_valid(const char *scheme, const char *uri)
{
  if (!luna_epic_scheme_valid(scheme) || !uri || strncmp(uri, scheme, 36) ||
      uri[36] != ':' || !uri[37] || strlen(uri) >= LUNA_EPIC_URI_MAX) return false;
  for (const unsigned char *p = (const unsigned char *)uri + 37; *p; ++p)
    if (*p <= 0x20 || *p == 0x7f || *p == '"' || *p == '\\') return false;
  return true;
}

#if defined(_WIN32) || defined(__linux__)
bool luna_epic_return_begin(const char *scheme);
bool luna_epic_return_take(char *uri);
void luna_epic_return_end(void);
#endif

/* Only the requested game's Epic HTTPS links may leave the Android browser.
 * Include the slash in each prefix so ports, userinfo and suffixes cannot
 * change the destination. Never log the URL: it includes the login code. */
static inline bool luna_epic_browser_allowed(const char *package, const char *url)
{
  if (!package || strcmp(package, "com.Psyonix.RL2D") || !url) return false;
  static const char *const origins[] = {
    "https://www.epicgames.com/", "https://epicgames.com/",
    "https://accounts.epicgames.com/"
  };
  for (size_t i = 0; i < sizeof origins / sizeof origins[0]; ++i) {
    if (strncasecmp(url, origins[i], strlen(origins[i]))) continue;
    for (const unsigned char *p = (const unsigned char *)url; *p; ++p)
      if (*p <= 0x20 || *p == 0x7f || *p == '"' || *p == '\\') return false;
    return true;
  }
  return false;
}
