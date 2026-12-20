/*
 * Copyright © 2026 Yuichiro Nakada / Project Lunaria
 *
 * This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at https://mozilla.org/MPL/2.0/.
 */

/*
 * See luna_boot.h for what this card is and why it exists.
 *
 * The document is published once and then never republished.  That is not an
 * optimisation: luna-ui restarts every @keyframes timeline when a document is
 * parsed.  What changes (the two status lines, percentage, and progress arc)
 * is pushed straight into the live DOM from the presenting thread through
 * luna_set_text() and luna_update_classes().  The animation keeps running
 * and a progress update costs no stylesheet parse.
 */

/* The engine is compiled into luna_overlay.c, the one translation unit that
 * defines LUNA_UI_IMPLEMENTATION; this file only calls it. */
#define GLFW_INCLUDE_NONE
#define LUNA_UI_NO_PLATFORM
#include "luna-ui.h"
#include "luna-window.h"

#include "luna_boot.h"
#include "luna_qfkey.h"
#include "lunaria_os.h"
#include "jvm/jvm.h"
#include <GLFW/glfw3.h>
#include <EGL/egl.h>
#include <EGL/eglext.h>
#include <GLES3/gl3.h>

#include <math.h>
#include <pthread.h>
#include <stdatomic.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <strings.h>
#include <time.h>
#ifdef _WIN32
#include <windows.h>
#else
#include <unistd.h>
#endif

#ifndef EGL_PLATFORM_SURFACELESS_MESA
#define EGL_PLATFORM_SURFACELESS_MESA 0x31DD
#endif

/* ---- state ------------------------------------------------------------- *
 *
 * Dex updates arrive on the loader thread; JIT updates on a dynarmic engine
 * thread; the frame hook reads on the presenter.  A pthread mutex was the
 * previous answer and kept showing up in deadlock hunts after every lock
 * change elsewhere.  Each progress line has its own seqlock (writer bumps
 * odd→write→even; reader retries on a torn snapshot).  The two lines never
 * share a writer, so they need no cross-lock. */

static atomic_bool g_up;             /* the document has been published */
static atomic_bool g_done;           /* …and taken down for good */
static atomic_bool g_text_dirty = true;

static atomic_uint g_jit_seq;
static char         g_jit_line[160];
static atomic_uint  g_jit_pct100;    /* 0..10000 = 0.00%..100.00% */

static atomic_uint g_dex_seq;
static char         g_dex_line[160];
static atomic_uint  g_dex_pct100;

static atomic_int    g_dex_files, g_dex_done;
static atomic_ullong g_dex_bytes, g_dex_bytes_done;
static atomic_uint   g_classes, g_methods;

static int           g_ring_pct = -1; /* last ring.pN class pushed */
static double        g_last_compile_time; /* last dynarmic block compiled */
static double        g_shown_since;   /* boot_show() timestamp */
static unsigned      g_dex_pct0;      /* dex % when the card first appeared */
static atomic_uint   g_guest_swaps;   /* eglSwapBuffers since the card went up */
static double        g_displayed_pct; /* monotonic % shown on the ring */
static bool          g_installing;
static char          g_last_jit[160], g_last_dex[160], g_last_pct[16];

static void boot_document_reset(void)
{
  g_ring_pct = -1;
  g_last_jit[0] = g_last_dex[0] = g_last_pct[0] = 0;
}

static double boot_now(void)
{
  struct timespec ts;
  clock_gettime(CLOCK_MONOTONIC, &ts);
  return (double)ts.tv_sec + (double)ts.tv_nsec / 1e9;
}

static bool boot_ui_wanted(void)
{
  static int cached = -1;
  if (cached < 0) {
    const char *e = getenv("LUNARIA_JIT_UI");
    /* Default on: a blank minute looks broken.  LUNARIA_JIT_UI=0 disables. */
    cached = (!e || !*e || *e != '0') ? 1 : 0;
  }
  return cached != 0;
}

static void boot_write_begin(atomic_uint *seq)
{
  atomic_fetch_add_explicit(seq, 1u, memory_order_relaxed); /* odd */
  atomic_thread_fence(memory_order_release);
}

static void boot_write_end(atomic_uint *seq)
{
  atomic_thread_fence(memory_order_release);
  atomic_fetch_add_explicit(seq, 1u, memory_order_release); /* even */
  atomic_store_explicit(&g_text_dirty, true, memory_order_release);
}

#ifndef _WIN32
static void boot_read_line(atomic_uint *seq, const char *src, char *dst,
                           size_t dstsz, atomic_uint *pct_src, unsigned *pct100)
{
  for (;;) {
    unsigned s = atomic_load_explicit(seq, memory_order_acquire);
    if (s & 1u) continue;
    snprintf(dst, dstsz, "%s", src);
    if (pct100 && pct_src)
      *pct100 = atomic_load_explicit(pct_src, memory_order_relaxed);
    atomic_thread_fence(memory_order_acquire);
    if (s == atomic_load_explicit(seq, memory_order_acquire)) return;
  }
}
#endif

/* ---- the page ---------------------------------------------------------- *
 *
 * A CSS-only snowfall splash (splash/snow2.html), a determinate circular
 * progress indicator, the wordmark, and two progress lines.  No image assets
 * are loaded at runtime.
 *
 * The ring's conic fill is driven by ring.p0 … ring.p100 classes so the arc
 * advances every frame without republishing the document.  (Live --progress
 * custom properties did not repaint reliably through the overlay's GLES path.)
 */
#ifdef _WIN32
static const char *boot_html(void)
{
  const char *locale = getenv("LUNARIA_LOCALE");
  const char *message = locale && !strncmp(locale, "es", 2)
    ? "Cargando Sideswipe…" : "Loading Sideswipe…";
  static char html[512];
  snprintf(html, sizeof html,
    "<body><div class='boot-logo'></div>"
    "<div class='boot-track'><div class='boot-car'></div></div>"
    "<div class='boot-label'>%s</div><div id='pct' class='boot-progress'></div>"
    "</body>", message);
  return html;
}

static const char *boot_css(void)
{
  return
    "body{margin:0;overflow:hidden;background:#000;color:#fff;}"
    ".boot-logo{position:fixed;left:25%;top:15%;width:50%;height:39%;"
    "background:url('runtime/desktop-logo.png') center/contain no-repeat;}"
    ".boot-track{position:fixed;left:22%;top:54%;width:56%;height:20%;"
    "background:url('runtime/loading-track.png') center/contain no-repeat;}"
    ".boot-car{position:absolute;left:69%;top:17%;width:22%;height:70%;"
    "background:url('runtime/loading-car.png') center/contain no-repeat;"
    "animation:boot-drive 2.2s linear infinite;}"
    "@keyframes boot-drive{0%{left:84%;opacity:0;}"
    "24%{left:67%;opacity:1;}76%{left:23%;opacity:1;}"
    "100%{left:4%;opacity:0;}}"
    ".boot-label,.boot-progress{position:fixed;left:0;width:100%;"
    "text-align:center;font-weight:700;}"
    ".boot-label{top:76%;font-size:26px;}"
    ".boot-progress{top:85%;font-size:16px;}"
    "@media(max-height:420px){.boot-label{font-size:20px;}"
    ".boot-progress{font-size:13px;}}"
    "@media(prefers-reduced-motion:reduce){.boot-car{animation:none;}}";
}
#else
static const char *boot_html(void)
{
  return
    "<body>"
    "<div class=\"snow\">"
    "<div class=\"flake\"></div><div class=\"flake\"></div>"
    "<div class=\"flake\"></div><div class=\"flake\"></div>"
    "<div class=\"flake\"></div><div class=\"flake\"></div>"
    "<div class=\"flake\"></div><div class=\"flake\"></div>"
    "<div class=\"flake\"></div><div class=\"flake\"></div>"
    "<div class=\"flake\"></div><div class=\"flake\"></div>"
    "<div class=\"flake\"></div><div class=\"flake\"></div>"
    "<div class=\"flake\"></div><div class=\"flake\"></div>"
    "<div class=\"flake\"></div><div class=\"flake\"></div>"
    "<div class=\"flake\"></div><div class=\"flake\"></div>"
    "<div class=\"flake\"></div><div class=\"flake\"></div>"
    "<div class=\"flake\"></div><div class=\"flake\"></div>"
    "</div>"
    "<div class=\"hero\">"
    "<div id=\"ring\" class=\"ring p0\">"
    "<div class=\"ring-core\">"
    "<div id=\"pct\" class=\"pct\">0%</div>"
    "<div class=\"ring-label\">LOADING</div>"
    "</div>"
    "</div>"
    "</div>"
    "<div class=\"copy\">"
    "<div class=\"wordmark\">LUNARIA</div>"
    "<div id=\"jit\" class=\"line\">starting</div>"
    "<div id=\"dex\" class=\"sub\"></div>"
    "</div>"
    "</body>";
}

/* The card is deliberately quiet.  Falling snow says the process is alive;
 * the ring arc says how far it has progressed.  RGB tokens are used because
 * luna-ui's compact CSS parser deliberately implements sRGB/rgba rather than
 * OKLCH. */
static const char boot_css_base[] =
  "/* Hallmark · component: boot splash · genre: atmospheric · "
  "theme: snow2 winter sky\n"
  " * pre-emit critique: P5 H5 E4 S5 R5 V5 */"
  ":root{--sky-top:#b7e7fc;--sky-bot:#00a3ef;--ink:#ffffff;"
  "--muted:rgba(255,255,255,0.88);--quiet:rgba(255,255,255,0.62);"
  "--core:rgba(0,120,210,0.55);}"
  "body{margin:0;overflow:hidden;color:var(--ink);font-size:15px;"
  "background:linear-gradient(to top,var(--sky-top) 0%,var(--sky-bot) 100%);}"

  ".snow{position:fixed;left:0;top:0;width:100%;height:100%;"
  "pointer-events:none;overflow:hidden;}"
  ".flake{position:absolute;border-radius:50%;"
  "background-image:"
  "linear-gradient(180deg,rgba(255,255,255,0) 30%,#fff 50%,#fff 60%,"
  "rgba(255,255,255,0) 60%),"
  "linear-gradient(90deg,rgba(255,255,255,0) 30%,#fff 50%,#fff 60%,"
  "rgba(255,255,255,0) 60%),"
  "linear-gradient(45deg,rgba(255,255,255,0) 33%,#fff 53%,#fff 57%,"
  "rgba(255,255,255,0) 65%),"
  "linear-gradient(135deg,rgba(255,255,255,0) 33%,#fff 53%,#fff 57%,"
  "rgba(255,255,255,0) 65%);}"
  "@keyframes flakes{100%{transform:translateY(1000px) rotateX(48deg) "
  "rotateY(15deg);opacity:0;}}"

  ".flake:nth-child(1){width:19px;height:19px;top:-610px;left:6%;opacity:0.65;"
  "filter:blur(3px);animation:55s flakes linear infinite;}"
  ".flake:nth-child(2){width:11px;height:11px;top:-634px;left:50%;opacity:0.6;"
  "filter:blur(4px);animation:42s flakes linear infinite;}"
  ".flake:nth-child(3){width:10px;height:10px;top:-602px;left:32%;opacity:0.6;"
  "filter:blur(3px);animation:18s flakes linear infinite;}"
  ".flake:nth-child(4){width:8px;height:8px;top:-409px;left:68%;opacity:0.97;"
  "filter:blur(3px);animation:38s flakes linear infinite;}"
  ".flake:nth-child(5){width:10px;height:10px;top:-70px;left:17%;opacity:0.95;"
  "filter:blur(3px);animation:45s flakes linear infinite;}"
  ".flake:nth-child(6){width:10px;height:10px;top:-591px;left:10%;opacity:0.87;"
  "filter:blur(3px);animation:67s flakes linear infinite;}"
  ".flake:nth-child(7){width:20px;height:20px;top:-123px;left:10%;opacity:0.92;"
  "filter:blur(3px);animation:67s flakes linear infinite;}"
  ".flake:nth-child(8){width:19px;height:19px;top:-361px;left:56%;opacity:0.55;"
  "filter:blur(3px);animation:44s flakes linear infinite;}"
  ".flake:nth-child(9){width:18px;height:18px;top:-6px;left:71%;opacity:0.78;"
  "filter:blur(3px);animation:42s flakes linear infinite;}"
  ".flake:nth-child(10){width:13px;height:13px;top:-619px;left:40%;opacity:0.79;"
  "filter:blur(3px);animation:28s flakes linear infinite;}"
  ".flake:nth-child(11){width:8px;height:8px;top:-25px;left:34%;opacity:0.73;"
  "filter:blur(3px);animation:32s flakes linear infinite;}"
  ".flake:nth-child(12){width:19px;height:19px;top:-555px;left:23%;opacity:0.65;"
  "filter:blur(4px);animation:25s flakes linear infinite;}"
  ".flake:nth-child(13){width:17px;height:17px;top:-235px;left:25%;opacity:0.97;"
  "filter:blur(3px);animation:31s flakes linear infinite;}"
  ".flake:nth-child(14){width:14px;height:14px;top:-681px;left:7%;opacity:0.59;"
  "filter:blur(3px);animation:39s flakes linear infinite;}"
  ".flake:nth-child(15){width:17px;height:17px;top:-124px;left:90%;opacity:0.97;"
  "filter:blur(4px);animation:32s flakes linear infinite;}"
  ".flake:nth-child(16){width:11px;height:11px;top:-480px;left:51%;opacity:0.7;"
  "filter:blur(4px);animation:38s flakes linear infinite;}"
  ".flake:nth-child(17){width:20px;height:20px;top:-350px;left:66%;opacity:0.97;"
  "filter:blur(3px);animation:47s flakes linear infinite;}"
  ".flake:nth-child(18){width:16px;height:16px;top:-607px;left:62%;opacity:0.9;"
  "filter:blur(4px);animation:39s flakes linear infinite;}"
  ".flake:nth-child(19){width:12px;height:12px;top:-187px;left:90%;opacity:0.79;"
  "filter:blur(4px);animation:29s flakes linear infinite;}"
  ".flake:nth-child(20){width:15px;height:15px;top:-486px;left:26%;opacity:0.78;"
  "filter:blur(4px);animation:37s flakes linear infinite;}"
  ".flake:nth-child(21){width:20px;height:20px;top:-323px;left:38%;opacity:0.72;"
  "filter:blur(3px);animation:45s flakes linear infinite;}"
  ".flake:nth-child(22){width:16px;height:16px;top:-672px;left:31%;opacity:0.64;"
  "filter:blur(3px);animation:26s flakes linear infinite;}"
  ".flake:nth-child(23){width:11px;height:11px;top:-652px;left:81%;opacity:0.79;"
  "filter:blur(4px);animation:63s flakes linear infinite;}"
  ".flake:nth-child(24){width:13px;height:13px;top:-167px;left:37%;opacity:0.8;"
  "filter:blur(4px);animation:41s flakes linear infinite;}"

  ".hero{position:fixed;left:50%;top:41%;width:140px;height:140px;"
  "margin-left:-70px;margin-top:-70px;}"
  ".ring{position:absolute;left:0;top:0;width:140px;height:140px;"
  "border-radius:999px;"
  "background:conic-gradient(from -90deg at 50% 50%,"
  "rgba(255,255,255,0.22) 0%,rgba(255,255,255,0.22) 100%);"
  "box-shadow:0 14px 42px rgba(0,48,96,0.28);}"
  ".ring-core{position:absolute;left:11px;top:11px;width:118px;height:118px;"
  "border-radius:999px;background:var(--core);display:flex;"
  "flex-direction:column;align-items:center;justify-content:center;"
  "box-shadow:inset 0 0 0 1px rgba(255,255,255,0.18);}"
  ".pct{font-size:28px;font-weight:700;color:#fff;letter-spacing:-1px;"
  "text-shadow:0 1px 8px rgba(0,48,96,0.35);}"
  ".ring-label{padding-top:4px;font-size:9px;font-weight:700;"
  "letter-spacing:2px;color:var(--quiet);}"

  ".copy{position:fixed;left:50%;top:54%;width:460px;margin-left:-230px;"
  "text-align:center;opacity:1;display:flex;flex-direction:column;"
  "align-items:center;}"
  ".wordmark{width:100%;font-size:25px;font-weight:700;letter-spacing:10px;"
  "color:var(--ink);text-align:center;"
  "text-shadow:0 2px 16px rgba(0,48,96,0.25);}"
  ".line{padding-top:14px;width:100%;font-size:13px;color:var(--muted);"
  "text-align:center;line-height:1.45;"
  "text-shadow:0 1px 8px rgba(0,48,96,0.22);}"
  ".sub{padding-top:5px;width:100%;font-size:12px;color:var(--quiet);"
  "text-align:center;line-height:1.45;"
  "text-shadow:0 1px 8px rgba(0,48,96,0.22);}"

  "@media (max-width:560px){.hero{top:40%;transform:scale(0.82);}"
  ".copy{top:53%;width:320px;margin-left:-160px;}.wordmark{font-size:21px;"
  "letter-spacing:8px;}.line{font-size:12px;}.sub{font-size:11px;}}"
  "@media (prefers-reduced-motion:reduce){.flake{animation:none;}}";

static char g_boot_css[32 * 1024];

static const char *boot_css(void)
{
  static int built;
  if (built) return g_boot_css;

  int n = snprintf(g_boot_css, sizeof g_boot_css, "%s", boot_css_base);
  for (int step = 0; step <= 100 && n < (int)sizeof g_boot_css - 160; ++step) {
    n += snprintf(g_boot_css + n, sizeof g_boot_css - (size_t)n,
                  ".ring.p%d{background:conic-gradient(from -90deg at 50%% 50%%,"
                  "#ffffff 0%%,#ffffff %d%%,rgba(255,255,255,0.22) %d%%,"
                  "rgba(255,255,255,0.22) 100%%);}",
                  step, step, step);
  }
  built = 1;
  return g_boot_css;
}

static void boot_set_ring_pct(int pct_i)
{
  if (pct_i < 0) pct_i = 0;
  if (pct_i > 100) pct_i = 100;

  int ring = luna_get_element_by_id("ring");
  if (ring < 0) return;

  /* HTML ships with p0; the first push must still remove it when advancing. */
  if (g_ring_pct < 0) g_ring_pct = 0;
  if (g_ring_pct == pct_i) return;

  char rem[8], add[8];
  snprintf(add, sizeof add, "p%d", pct_i);
  snprintf(rem, sizeof rem, "p%d", g_ring_pct);

  luna_update_classes(ring, rem, add);
  luna_mark_visual_dirty(ring);
  g_ring_pct = pct_i;
}
#endif

/* ---- pushing state into the live document ------------------------------ */

/* Dex fills the first half of the bar; dynarmic the second.  Progress is
 * measured from the snapshot taken when the card first appears — dex that
 * finished before the overlay was up must not jump the ring to 95% on frame
 * one.  A slow time floor keeps the arc moving during long libUE4 JIT even when
 * the compile counters plateau. */
#ifndef _WIN32
static double boot_progress_pct(unsigned jit_p, unsigned dex_p)
{
  const double elapsed = boot_now() - g_shown_since;
  double pct = 3.0 + elapsed * (22.0 / 60.0);

  unsigned dex_rel = dex_p > g_dex_pct0 ? dex_p - g_dex_pct0 : 0u;
  if (dex_rel > 0) {
    double denom = 9500.0 - (double)g_dex_pct0;
    if (denom < 1.0) denom = 1.0;
    const double dex = 8.0 + ((double)dex_rel / denom) * 32.0;
    if (dex > pct) pct = dex;
  }

  if (jit_p > 50) {
    const double jit = 35.0 + ((jit_p / 100.0) - 0.5) * (52.0 / 94.5);
    if (jit > pct) pct = jit;
  }

  if (pct < 3.0) pct = 3.0;
  if (pct > 90.0) pct = 90.0;

  /* Never move backwards, and keep crawling so a long libUE4 JIT stretch
   * cannot look frozen at one value while blocks/s climb in the line below. */
  if (pct > g_displayed_pct)
    g_displayed_pct = pct;
  else
    g_displayed_pct += 0.04;
  if (g_displayed_pct > 90.0) g_displayed_pct = 90.0;
  if (g_displayed_pct < 3.0) g_displayed_pct = 3.0;
  return g_displayed_pct;
}
#endif

static void boot_snapshot_progress(void)
{
  g_dex_pct0 = atomic_load_explicit(&g_dex_pct100, memory_order_relaxed);
}

static void boot_frame(void)
{
#ifdef _WIN32
  if (!g_installing) return;
  unsigned pct = atomic_load_explicit(&g_jit_pct100, memory_order_relaxed);
  char percent[16] = "";
  if (pct) snprintf(percent, sizeof percent, "%u%%", (pct + 50) / 100);
  if (strcmp(percent, g_last_pct) != 0) {
    int i = luna_get_element_by_id("pct");
    if (i >= 0) luna_set_text(i, percent);
    snprintf(g_last_pct, sizeof g_last_pct, "%s", percent);
  }
#else
  char jit[160], dex[160];
  unsigned jit_p = 0, dex_p = 0;
  int pct_i;

  /* Snowfall keeps moving from luna_update() alone; gating this handler on
   * g_text_dirty left the ring and status lines frozen while the flakes still
   * fell — exactly the “progress bar stuck at 0%” report on real APK boots. */
  boot_read_line(&g_jit_seq, g_jit_line, jit, sizeof jit, &g_jit_pct100, &jit_p);
  boot_read_line(&g_dex_seq, g_dex_line, dex, sizeof dex, &g_dex_pct100, &dex_p);
  atomic_store_explicit(&g_text_dirty, false, memory_order_relaxed);

  double pct = g_installing ? jit_p / 100.0 : boot_progress_pct(jit_p, dex_p);
  pct_i = (int)(pct + 0.5);

  char percent[16];
  snprintf(percent, sizeof percent, "%u%%", (unsigned)pct_i);

  if (strcmp(jit, g_last_jit) != 0) {
    int i = luna_get_element_by_id("jit");
    if (i >= 0) luna_set_text(i, jit);
    snprintf(g_last_jit, sizeof g_last_jit, "%s", jit);
  }
  if (strcmp(dex, g_last_dex) != 0) {
    int i = luna_get_element_by_id("dex");
    if (i >= 0) luna_set_text(i, dex);
    snprintf(g_last_dex, sizeof g_last_dex, "%s", dex);
  }
  if (strcmp(percent, g_last_pct) != 0) {
    int i = luna_get_element_by_id("pct");
    if (i >= 0) luna_set_text(i, percent);
    snprintf(g_last_pct, sizeof g_last_pct, "%s", percent);
  }

  boot_set_ring_pct(pct_i);
#endif
}

static void boot_show(void)
{
  bool was = atomic_exchange_explicit(&g_up, true, memory_order_acq_rel);
  if (was) return;
  boot_document_reset();
  g_shown_since = boot_now();
  g_last_compile_time = g_shown_since;
  g_displayed_pct = 3.0;
  atomic_store_explicit(&g_guest_swaps, 0u, memory_order_relaxed);
  boot_snapshot_progress();
  luna_overlay_set_frame_handler(boot_frame);
  luna_overlay_set_status(boot_html(), boot_css());
}

/* ---- what the emulator calls ------------------------------------------- */

bool luna_boot_jit_update(uint64_t compiles, uint64_t compile_ns)
{
  static uint64_t last_compiles;

  if (!boot_ui_wanted() || atomic_load_explicit(&g_done, memory_order_acquire))
    return false;

  const double now = boot_now();
  if (compiles != last_compiles) {
    last_compiles = compiles;
    g_last_compile_time = now;
  }

  const double compile_s = (double)compile_ns / 1e9;
  const bool busy = (compiles >= 256 && compile_s >= 0.4) ||
                    (compiles >= 64 && now - g_last_compile_time < 0.35);
  const bool up = atomic_load_explicit(&g_up, memory_order_acquire);

  if (!busy && !up) return false;

  if (!up) g_shown_since = now;
  boot_show();

  double pct = 100.0 * (1.0 - exp(-(double)compiles / 35000.0));
  if (pct > 95.0) pct = 95.0;
  if (pct < 2.0) pct = 2.0;

  const double elapsed = now - g_shown_since;
  const double rate = elapsed > 0.05 ? (double)compiles / elapsed : 0.0;

  char line[160];
  snprintf(line, sizeof line, "translating ARM · %llu blocks · %.0f/s",
           (unsigned long long)compiles, rate);
  (void)compile_s;

  boot_write_begin(&g_jit_seq);
  snprintf(g_jit_line, sizeof g_jit_line, "%s", line);
  atomic_store_explicit(&g_jit_pct100, (unsigned)(pct * 100.0 + 0.5),
                        memory_order_relaxed);
  boot_write_end(&g_jit_seq);
  return true;
}

void luna_boot_dex_total(int files, uint64_t bytes)
{
  if (!boot_ui_wanted() || atomic_load_explicit(&g_done, memory_order_acquire)
      || files <= 0)
    return;
  atomic_store_explicit(&g_dex_files, files, memory_order_relaxed);
  atomic_store_explicit(&g_dex_bytes, bytes, memory_order_relaxed);
  atomic_store_explicit(&g_dex_done, 0, memory_order_relaxed);
  atomic_store_explicit(&g_dex_bytes_done, 0, memory_order_relaxed);
  atomic_store_explicit(&g_dex_pct100, 0, memory_order_relaxed);
  boot_show();
  boot_write_begin(&g_dex_seq);
  snprintf(g_dex_line, sizeof g_dex_line, "compiling dex — 0 of %d", files);
  atomic_store_explicit(&g_dex_pct100, 300, memory_order_relaxed);
  boot_write_end(&g_dex_seq);
}

void luna_boot_dex_loaded(const char *path, uint32_t classes,
                          uint32_t methods, uint64_t bytes)
{
  if (!boot_ui_wanted() || atomic_load_explicit(&g_done, memory_order_acquire))
    return;
  const char *base = path ? strrchr(path, '/') : NULL;
  base = base ? base + 1 : (path ? path : "dex");

  int done = atomic_fetch_add_explicit(&g_dex_done, 1, memory_order_relaxed) + 1;
  uint64_t bytes_done =
    atomic_fetch_add_explicit(&g_dex_bytes_done, bytes, memory_order_relaxed)
    + bytes;
  unsigned cls = atomic_fetch_add_explicit(&g_classes, classes,
                 memory_order_relaxed) + classes;
  unsigned meth = atomic_fetch_add_explicit(&g_methods, methods,
                  memory_order_relaxed) + methods;
  uint64_t total = atomic_load_explicit(&g_dex_bytes, memory_order_relaxed);
  int files = atomic_load_explicit(&g_dex_files, memory_order_relaxed);
  unsigned pct100 = 0;
  if (total)
    pct100 = (unsigned)(9500.0 * ((double)bytes_done / (double)total) + 0.5);

  boot_write_begin(&g_dex_seq);
  if (files > 0)
    snprintf(g_dex_line, sizeof g_dex_line,
             "%s · %d of %d · %u classes · %.1f MB",
             base, done, files, cls,
             (double)bytes_done / (1024.0 * 1024.0));
  else
    snprintf(g_dex_line, sizeof g_dex_line, "compiling %s", base);
  (void)meth;   /* counted for the log; the card has no room for it */
  atomic_store_explicit(&g_dex_pct100, pct100, memory_order_relaxed);
  boot_write_end(&g_dex_seq);
  boot_show();
}

bool luna_boot_active(void)
{
  return atomic_load_explicit(&g_up, memory_order_acquire)
         && !atomic_load_explicit(&g_done, memory_order_acquire);
}

void luna_boot_guest_presented(void)
{
  if (!atomic_load_explicit(&g_up, memory_order_acquire)
      || atomic_load_explicit(&g_done, memory_order_acquire))
    return;
  const double now = boot_now();
  const unsigned swaps =
    atomic_fetch_add_explicit(&g_guest_swaps, 1u, memory_order_relaxed) + 1u;
  const int files = atomic_load_explicit(&g_dex_files, memory_order_relaxed);
  const int done  = atomic_load_explicit(&g_dex_done, memory_order_relaxed);
  if (files > 0 && done < files) return;
  if (now - g_shown_since < 0.75) return;
  /* UE4's first swap is often a cleared back buffer; the logo movie is the
   * second or third.  Do not wait for JIT to go idle — that never happens on
   * a cold libUE4 start and left the card clearing every guest frame. */
  if (swaps < 2) return;
  luna_boot_finish("guest presented its first frame");
}

void luna_boot_finish(const char *why)
{
  if (!atomic_load_explicit(&g_up, memory_order_acquire)
      || atomic_load_explicit(&g_done, memory_order_acquire)) {
    atomic_store_explicit(&g_done, true, memory_order_release);
    return;
  }
  atomic_store_explicit(&g_done, true, memory_order_release);
  luna_overlay_set_frame_handler(NULL);
  luna_overlay_set_status(NULL, NULL);
  fprintf(stderr, "[boot] card down (%s)\n", why ? why : "done");
}

/* Installer: render on the main thread and hand the window to the guest. */
static GLFWwindow *window;
static EGLDisplay display = EGL_NO_DISPLAY;
static EGLSurface surface = EGL_NO_SURFACE;
static EGLContext context = EGL_NO_CONTEXT;
static int ready, cancelled, choosing;
static int use_pbuffer;          /* LUNARIA_PBUFFER: no GLFW, stream via qfkey */
static int fb_w, fb_h;           /* framebuffer size (window or pbuffer) */
static uint64_t last_frame;

static void pointer_position(GLFWwindow *w, double *x, double *y)
{
  int ww,wh,fw,fh;
  glfwGetWindowSize(w,&ww,&wh);
  glfwGetFramebufferSize(w,&fw,&fh);
  if (ww>0 && wh>0) {
    *x *= (double)fw/ww;
    *y *= (double)fh/wh;
  }
}
static void cursor(GLFWwindow *w, double x, double y)
{
  pointer_position(w,&x,&y);
  luna_mouse_move(x, y);
}
static void mouse(GLFWwindow *w, int button, int action, int mods)
{
  double x,y;
  glfwGetCursorPos(w,&x,&y);
  pointer_position(w,&x,&y);
  luna_mouse_button(button, action, mods, x,y);
}
static void key(GLFWwindow *w, int k, int scan, int action, int mods)
{
  (void)w;
  if (k == GLFW_KEY_ESCAPE && action == GLFW_PRESS) cancelled = 1;
  luna_key(k, scan, action, mods);
}
static void character(GLFWwindow *w, unsigned int c)
{
  (void)w;
  luna_char(c);
}
static void scroll(GLFWwindow *w, double x, double y)
{
  (void)w;
  luna_scroll(x, y);
}

/* qfkey → luna-ui while the launcher owns the surface (PBUFFER / remote). */
static void qfkey_host_touch(int action, float x, float y)
{
  double dx = (double)x, dy = (double)y;
  if (action == 0) {
    luna_mouse_move(dx, dy);
    luna_mouse_button(GLFW_MOUSE_BUTTON_LEFT, GLFW_PRESS, 0, dx, dy);
  } else if (action == 1) {
    luna_mouse_button(GLFW_MOUSE_BUTTON_LEFT, GLFW_RELEASE, 0, dx, dy);
  } else if (action == 2) {
    luna_mouse_move(dx, dy);
  }
}
static void qfkey_host_key(int hid, int down)
{
  static int shift;
  static const char lo[] = "1234567890", hi[] = "!@#$%^&*()";
  int key = 0;
  unsigned ch = 0;
  if (hid == 0xe1 || hid == 0xe5) {
    shift = down;
    return;
  }
  if (hid >= 0x04 && hid <= 0x1d) {
    key = GLFW_KEY_A + hid - 0x04;
    ch = (shift ? 'A' : 'a') + hid - 0x04;
  }
  else if (hid >= 0x1e && hid <= 0x27) {
    key = GLFW_KEY_1 + hid - 0x1e;
    if (hid == 0x27) key = GLFW_KEY_0;
    ch = (shift ? hi : lo)[hid - 0x1e];
  }
  else switch (hid) {
    case 0x29:
      key = GLFW_KEY_ESCAPE;
      break;
    case 0x28:
      key = GLFW_KEY_ENTER;
      break;
    case 0x2a:
      key = GLFW_KEY_BACKSPACE;
      break;
    case 0x2c:
      key = GLFW_KEY_SPACE;
      ch = ' ';
      break;
    case 0x2b:
      key = GLFW_KEY_TAB;
      break;
    case 0x4c:
      key = GLFW_KEY_DELETE;
      break;
    case 0x4f:
      key = GLFW_KEY_RIGHT;
      break;
    case 0x50:
      key = GLFW_KEY_LEFT;
      break;
    case 0x51:
      key = GLFW_KEY_DOWN;
      break;
    case 0x52:
      key = GLFW_KEY_UP;
      break;
    default:
      break;
    }
  if (!key) return;
  int action = down ? GLFW_PRESS : GLFW_RELEASE;
  if (key == GLFW_KEY_ESCAPE && action == GLFW_PRESS)
    cancelled = 1;
  luna_key(key, 0, action, shift ? GLFW_MOD_SHIFT : 0);
  if (ch && down) luna_char(ch);
}

static void launcher_qfkey_title(char *buf, size_t n)
{
  const char *inst = getenv("LUNARIA_INSTANCE");
  if (inst && *inst) snprintf(buf, n, "lunaria-%s", inst);
  else snprintf(buf, n, "lunaria");
}

static void launcher_publish_qfkey(int w, int h)
{
  char title[96];
  launcher_qfkey_title(title, sizeof title);
  luna_qfkey_start(title, w, h);
  luna_qfkey_capture_gl(w, h);
}

static unsigned launcher_wait_ms = 20;

static void frame(int force)
{
  if (!ready) return;
  uint64_t now = luna_os_monotonic_ns();
  if (!force && now - last_frame < UINT64_C(33000000)) return;
  luna_qfkey_pump_input();
  if (!use_pbuffer) {
    glfwPollEvents();
    if (window && glfwWindowShouldClose(window)) cancelled = 1;
  }
  int w = fb_w, h = fb_h;
  if (!use_pbuffer && window)
    glfwGetFramebufferSize(window, &w, &h);
  if (w > 0 && h > 0) {
    /* Only when the size changed: a resize re-lays the page out, and a
     * page that is laid out again starts its keyframes over -- the snow
     * would sit at its first frame for as long as this ran every pass. */
    static int last_w, last_h;
    if (w != last_w || h != last_h) {
      /* GLFW only tells us the window changed; the EGL surface is ours.
       * On Wayland it is a wl_egl_window of our own making, so without
       * this it keeps its old size while the window (and xdg geometry)
       * has moved on -- the compositor then frames a 1024x576 window
       * around a 960x680 buffer holding a cropped picture. */
      if (!use_pbuffer && last_w && window) luna_os_native_window(window);
      luna_resize((float)w, (float)h);
      last_w = w;
      last_h = h;
      fb_w = w;
      fb_h = h;
    }
    if (!choosing) boot_frame();
    const double dt = last_frame ? (double)(now-last_frame)/1e9 : 0;
    luna_file_dialog_tick(dt);
    int redraw = luna_needs_redraw(luna_platform_time(), dt);
    launcher_wait_ms = (redraw & LUNA_REDRAW_ANIM) || luna_file_dialog_is_open() ||
        luna_qfkey_wants_frame() || getenv("LUNARIA_LAUNCHER_SHOT") ? 20 :
        redraw ? 500 : 1000;
    if (!redraw && !luna_file_dialog_is_open() &&
        !luna_qfkey_wants_frame() && !getenv("LUNARIA_LAUNCHER_SHOT")) {
      last_frame = now;
      return;
    }
    glViewport(0, 0, w, h);
    glClearColor(.95f, .96f, .97f, 1);
    glClear(GL_COLOR_BUFFER_BIT);
    luna_render(w, h);
    luna_file_dialog_render(w, h);
    /* LUNARIA_LAUNCHER_SHOT=file.png: save the launcher's frame, once, a few
     * frames in (the first ones are still laying out). */
    static int frames;
    const char *shot = getenv("LUNARIA_LAUNCHER_SHOT");
    if (shot && *shot) {
      ++frames;
      char later[4200];
      snprintf(later, sizeof later, "%s.later.png", shot);
      if (frames == 8) luna_overlay_screenshot(shot);
      else if (frames == 200) luna_overlay_screenshot(later);
    }
    eglSwapBuffers(display, surface);
    launcher_publish_qfkey(w, h);
  }
  last_frame = now;
}
static void progress_document(void)
{
  luna_reset_document();
  luna_reset_css();
  luna_parse_css(boot_css());
  luna_parse_html(boot_html());
  boot_document_reset();
}

/* The launcher's window, EGL surface and luna-ui instance.  Shared by the
 * "open an application" screen and the installer, so one window serves the
 * whole run up to the guest taking it over.  Returns 0 when there is no
 * display to open it on (unless LUNARIA_PBUFFER uses a headless pbuffer). */
static int launcher_window_open(int width, int height)
{
  if (ready) return 1;
  const char *pb = getenv("LUNARIA_PBUFFER");
  use_pbuffer = (pb && *pb && *pb != '0');
  if (width <= 0 || height <= 0) {
    if (use_pbuffer) {
      width = 960;
      height = 680;
    }
    else {
      const struct lunaria_screen *screen = lunaria_screen();
      width = screen->width;
      height = screen->height;
    }
  }
  {
    const char *ew = getenv("LUNARIA_WIDTH"), *eh = getenv("LUNARIA_HEIGHT");
    if (use_pbuffer && ew && *ew) width = atoi(ew);
    if (use_pbuffer && eh && *eh) height = atoi(eh);
    if (width <= 0) width = 960;
    if (height <= 0) height = 680;
  }
  fb_w = width;
  fb_h = height;
  cancelled = 0;

  EGLint major, minor, n;
  EGLConfig config;
  const EGLint context_attrs[] = { EGL_CONTEXT_CLIENT_VERSION, 3, EGL_NONE };

  if (use_pbuffer) {
    fprintf(stderr, "[apk-ui] LUNARIA_PBUFFER=1 — headless launcher %dx%d via qfkey\n",
            width, height);
#if !defined(_WIN32) && !defined(__APPLE__)
    {
      PFNEGLGETPLATFORMDISPLAYEXTPROC getPlatformDisplay =
        (PFNEGLGETPLATFORMDISPLAYEXTPROC)eglGetProcAddress("eglGetPlatformDisplayEXT");
      if (getPlatformDisplay) {
        display = getPlatformDisplay(EGL_PLATFORM_SURFACELESS_MESA,
                                     EGL_DEFAULT_DISPLAY, NULL);
        if (display != EGL_NO_DISPLAY && !eglInitialize(display, &major, &minor))
          display = EGL_NO_DISPLAY;
      }
    }
#endif
    if (display == EGL_NO_DISPLAY) {
      display = eglGetDisplay(EGL_DEFAULT_DISPLAY);
      if (display == EGL_NO_DISPLAY || !eglInitialize(display, &major, &minor))
        goto fail;
    }
    const EGLint config_attrs[] = { EGL_SURFACE_TYPE, EGL_PBUFFER_BIT,
                                    EGL_RENDERABLE_TYPE, EGL_OPENGL_ES3_BIT, EGL_RED_SIZE, 8,
                                    EGL_GREEN_SIZE, 8, EGL_BLUE_SIZE, 8, EGL_NONE
                                  };
    if (!eglBindAPI(EGL_OPENGL_ES_API) ||
        !eglChooseConfig(display, config_attrs, &config, 1, &n) || !n) goto fail;
    const EGLint pb_attribs[] = { EGL_WIDTH, width, EGL_HEIGHT, height, EGL_NONE };
    surface = eglCreatePbufferSurface(display, config, pb_attribs);
    context = eglCreateContext(display, config, EGL_NO_CONTEXT, context_attrs);
    if (surface == EGL_NO_SURFACE || context == EGL_NO_CONTEXT ||
        !eglMakeCurrent(display, surface, surface, context)) goto fail;
  } else {
    if (!glfwInit()) return 0;
    glfwWindowHint(GLFW_CLIENT_API, GLFW_NO_API);
    window = glfwCreateWindow(width, height, "Lunaria — Preparing application", NULL, NULL);
    if (!window) return 0;
    display = eglGetDisplay((EGLNativeDisplayType)luna_os_native_display());
    const EGLint config_attrs[] = { EGL_SURFACE_TYPE, EGL_WINDOW_BIT,
                                    EGL_RENDERABLE_TYPE, EGL_OPENGL_ES3_BIT, EGL_RED_SIZE, 8,
                                    EGL_GREEN_SIZE, 8, EGL_BLUE_SIZE, 8, EGL_NONE
                                  };
    if (display == EGL_NO_DISPLAY || !eglInitialize(display, &major, &minor) ||
        !eglBindAPI(EGL_OPENGL_ES_API) ||
        !eglChooseConfig(display, config_attrs, &config, 1, &n) || !n) goto fail;
    surface = eglCreateWindowSurface(display, config,
                                     (EGLNativeWindowType)(uintptr_t)luna_os_native_window(window), NULL);
    context = eglCreateContext(display, config, EGL_NO_CONTEXT, context_attrs);
    if (surface == EGL_NO_SURFACE || context == EGL_NO_CONTEXT ||
        !eglMakeCurrent(display, surface, surface, context)) goto fail;
  }

  luna_overlay_prepare_platform();
  luna_set_gles3(1);
  LunaInitConfig cfg = {.width=width, .height=height, .frameless=1,
                        .get_proc=luna_platform_get_proc()
                       };
  if (!luna_init(&cfg)) goto fail;
  ready = 1;
  g_installing = true;
  luna_qfkey_set_host_handlers(qfkey_host_touch, qfkey_host_key);
  luna_qfkey_set_host_scroll(luna_scroll);
  {
    char title[96];
    launcher_qfkey_title(title, sizeof title);
    luna_qfkey_start(title, width, height);
  }
  if (!use_pbuffer) {
    glfwSetCursorPosCallback(window, cursor);
    glfwSetMouseButtonCallback(window, mouse);
    glfwSetKeyCallback(window, key);
    glfwSetCharCallback(window, character);
    glfwSetScrollCallback(window, scroll);
    luna_qfkey_set_wake(glfwPostEmptyEvent);
  }
  return 1;
fail:
  fprintf(stderr, "[apk-ui] cannot initialize launch UI (EGL 0x%x)\n", eglGetError());
  luna_launcher_end(0);
  return 0;
}

static void archive_error_close(LunaElement *element)
{
  (void)element;
  cancelled = 1;
}

void luna_launcher_archive_error(const char *detail)
{
  const char *pb = getenv("LUNARIA_PBUFFER");
  if ((pb && *pb && *pb != '0') || !launcher_window_open(0, 0)) return;
  choosing = 1;
  luna_reset_document();
  luna_reset_css();
  luna_parse_css("body{background:#f4f5f7;color:#202532;padding:32px;} h1{font-size:24px;} p{font-size:18px;} button{padding:12px;}");
  luna_parse_html("<body><h1>Cannot open damaged archive</h1><p id='archive-item'></p><button id='dismiss'>Close</button></body>");
  luna_set_text(luna_get_element_by_id("archive-item"), detail);
  luna_set_on_click(luna_get_element_by_id("dismiss"), archive_error_close);
  while (!cancelled) {
    frame(1);
    if (!cancelled) glfwWaitEventsTimeout((double)launcher_wait_ms / 1000.0);
  }
  choosing = 0;
  luna_launcher_end(0);
}

int luna_launcher_begin(const char *path)
{
  const char *pb = getenv("LUNARIA_PBUFFER");
  int headless = (pb && *pb && *pb != '0');
  const struct lunaria_screen *screen = lunaria_screen();
  if (!launcher_window_open(headless ? screen->width : 0,
                            headless ? screen->height : 0))
    return 0;
  /* Resolve the app size after launcher edits and manifest/config loading.
   * The setup form must not freeze the guest display before these inputs. */
  if (!use_pbuffer && window) {
    int ww, wh;
    glfwGetWindowSize(window, &ww, &wh);
    if (ww != screen->width || wh != screen->height)
      glfwSetWindowSize(window, screen->width, screen->height);
  }
  progress_document();
  luna_launcher_progress("Opening archive", path, 0, 0);
  frame(1);
  fprintf(stderr, "[apk-ui] %s shown before archive extraction (%dx%d)\n",
          use_pbuffer ? "pbuffer" : "window",
          use_pbuffer ? fb_w : screen->width,
          use_pbuffer ? fb_h : screen->height);
  return 1;
}

void luna_launcher_progress(const char *stage, const char *file, uint64_t bytes, uint64_t total)
{
  if (!ready || choosing) return;
  if (!stage && luna_os_monotonic_ns() - last_frame < UINT64_C(33000000)) return;
  boot_write_begin(&g_jit_seq);
  if (stage) snprintf(g_jit_line, sizeof g_jit_line, "%s", stage);
  unsigned pct = total ? (unsigned)(10000.0L * bytes / total) : 0;
  atomic_store_explicit(&g_jit_pct100, pct > 10000 ? 10000 : pct, memory_order_relaxed);
  boot_write_end(&g_jit_seq);
  boot_write_begin(&g_dex_seq);
  if (total) snprintf(g_dex_line, sizeof g_dex_line, "%.1f / %.1f MiB · %.100s",
                        (double)bytes/1048576, (double)total/1048576, file ? file : "");
  else snprintf(g_dex_line, sizeof g_dex_line, "%s", file ? file : "");
  boot_write_end(&g_dex_seq);
  frame(0);
}
int luna_launcher_cancelled(void) {
  return cancelled;
}

void luna_launcher_end(int keep_window)
{
  g_installing = false;
  luna_qfkey_set_host_handlers(NULL, NULL);
  luna_qfkey_set_host_scroll(NULL);
  if (keep_window && ready) {
    boot_write_begin(&g_jit_seq);
    snprintf(g_jit_line, sizeof g_jit_line, "Starting application");
    atomic_store_explicit(&g_jit_pct100, 0, memory_order_relaxed);
    boot_write_end(&g_jit_seq);
    boot_write_begin(&g_dex_seq);
    g_dex_line[0] = 0;
    boot_write_end(&g_dex_seq);
    if (boot_ui_wanted()) boot_show();
  }
  luna_qfkey_set_wake(NULL);
  if (window) {
    glfwSetCursorPosCallback(window, NULL);
    glfwSetMouseButtonCallback(window, NULL);
    glfwSetKeyCallback(window, NULL);
    glfwSetCharCallback(window, NULL);
    glfwSetScrollCallback(window, NULL);
  }
  if (ready) {
    luna_shutdown();
    ready=0;
  }
  if (display != EGL_NO_DISPLAY) {
    eglMakeCurrent(display, EGL_NO_SURFACE, EGL_NO_SURFACE, EGL_NO_CONTEXT);
    if (context != EGL_NO_CONTEXT) eglDestroyContext(display, context);
    if (surface != EGL_NO_SURFACE) eglDestroySurface(display, surface);
    eglTerminate(display);
  }
  display=EGL_NO_DISPLAY;
  context=EGL_NO_CONTEXT;
  surface=EGL_NO_SURFACE;
  if (!keep_window && window) {
    glfwDestroyWindow(window);
    window=NULL;
  }
  use_pbuffer = 0;
}
void *luna_launcher_take_window(void)
{
  GLFWwindow *result=window;
  window=NULL;
  return result;
}

unsigned luna_display_refresh_hz(void)
{
  static atomic_uint cached;
  unsigned hz = atomic_load_explicit(&cached, memory_order_relaxed);
  if (hz) return hz;
  const char *configured = getenv("LUNARIA_REFRESH_HZ");
  hz = 60;
  if (configured && *configured) {
    char *end;
    long value = strtol(configured, &end, 10);
    if (!*end && value >= 30 && value <= LUNA_DISPLAY_MAX_HZ) hz = (unsigned)value;
  }
  atomic_store_explicit(&cached, hz, memory_order_relaxed);
  return hz;
}
