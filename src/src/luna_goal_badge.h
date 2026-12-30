#pragma once

#include <stdbool.h>
#include <stddef.h>
#include <stdio.h>

static inline void luna_goal_badge_format(char *html, size_t size, unsigned speed, bool miles, bool spanish)
{
  snprintf(html, size,
      "<div id='goal-speed' style='position:fixed;left:0;right:0;top:20px;display:flex;"
      "justify-content:center;pointer-events:none;'><div style='background:rgba(5,12,19,0.88);"
      "border-radius:6px;padding:8px 18px;color:#ffcf62;font-size:20px;font-weight:bold;"
      "pointer-events:none;'>%s %u %s</div></div>",
      spanish ? "VELOCIDAD DEL GOL" : "GOAL SPEED", speed, miles ? "mph" : "km/h");
}
