sideswipe.on("render.stats", function(event)
    print(string.format("%.1f FPS | P95 %.2f ms | max %.2f ms | %d intervalos",
        event.fps, event.p95Ms, event.maxMs, event.samples))
end)
