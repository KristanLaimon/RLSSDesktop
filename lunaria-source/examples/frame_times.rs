use std::io::{self, BufRead};

fn main() -> Result<(), Box<dyn std::error::Error>> {
    let mut intervals = Vec::new();
    for line in io::stdin().lock().lines() {
        let line = line?;
        let Some((_, sample)) = line.split_once("[rlssdesk-frame-v1] ") else {
            continue;
        };
        let mut fields = sample.split_ascii_whitespace();
        let _timestamp = fields.next().ok_or("missing timestamp")?.parse::<u64>()?;
        let interval = fields.next().ok_or("missing interval")?.parse::<u64>()?;
        if fields.next() != Some("1") || fields.next().is_some() {
            return Err("failed swap or malformed frame record".into());
        }
        if interval != 0 {
            intervals.push(interval);
        }
    }
    if intervals.is_empty() {
        return Err("no complete frame intervals".into());
    }
    intervals.sort_unstable();
    let seconds = intervals.iter().map(|&ns| ns as f64).sum::<f64>() / 1e9;
    println!(
        "intervals={} fps={:.2} p95_ms={:.3} p99_ms={:.3} longest_ms={:.3}",
        intervals.len(),
        intervals.len() as f64 / seconds,
        percentile_ms(&intervals, 95),
        percentile_ms(&intervals, 99),
        percentile_ms(&intervals, 100)
    );
    Ok(())
}

fn percentile_ms(sorted: &[u64], percentile: usize) -> f64 {
    sorted[(sorted.len() * percentile).div_ceil(100) - 1] as f64 / 1e6
}

#[test]
fn nearest_rank_across_batches() {
    let intervals: Vec<_> = (1..=101).map(|n| n * 1_000_000).collect();
    assert_eq!(percentile_ms(&intervals, 95), 96.);
    assert_eq!(percentile_ms(&intervals, 99), 100.);
    assert_eq!(percentile_ms(&intervals, 100), 101.);
}
