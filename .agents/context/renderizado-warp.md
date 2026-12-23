## CPU rendering with WARP

With WARP, a Ryzen 5 5500 reached the sign-in screen at 640 × 360. After loading, 1,700 frames averaged 29.99 FPS with a 30 target. The median of the per-batch 95th percentiles of 50 frames was 35.92 ms and the maximum interval was 54.13 ms.

With the same processor and target, 1,700 frames at 1280 × 720 averaged 19.86 FPS on the sign-in screen. At 1920 × 1080, 1,150 frames of the tutorial averaged 10.52 FPS. The median of the per-batch 95th percentiles was 54.24 ms at 720p and 103.53 ms at 1080p. The sign-in screen and the tutorial have different loads.

In another WARP comparison of the tutorial, a 1920 × 1080 window and a 30 FPS target, rendering at 1080p averaged 9.97 FPS over 750 frames. With **Window** at 1080p and **Resolution** at 640 × 360, the average rose to 28.95 FPS over 600 frames. The median of the 95th percentiles dropped from 111.00 to 36.80 ms and the median presentation time per batch dropped from 79.55 to 11.37 ms.
