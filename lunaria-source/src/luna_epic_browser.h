#pragma once
#include <stdbool.h>

#define LUNA_EPIC_URI_MAX 8192

bool luna_epic_scheme_valid(const char *scheme);
bool luna_epic_return_valid(const char *scheme, const char *uri);
bool luna_epic_browser_allowed(const char *package, const char *url);

#ifdef _WIN32
bool luna_epic_return_begin(const char *scheme);
bool luna_epic_return_take(char *uri);
void luna_epic_return_end(void);
#endif
