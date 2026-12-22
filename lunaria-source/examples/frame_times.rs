use std::io::{self, BufRead};

const PRESENT_STAGES: [&str; 5] = ["prepare", "pace", "present", "cleanup", "relock"];
const FRAME_BUDGET_100_FPS_NS: u64 = 10_000_000;

#[derive(Default)]
struct PresentTimings {
    stages: [Vec<u64>; PRESENT_STAGES.len()],
}

fn main() -> Result<(), Box<dyn std::error::Error>> {
    let mut intervals = Vec::new();
    let mut direct = PresentTimings::default();
    let mut queue = PresentTimings::default();
    for line in io::stdin().lock().lines() {
        let line = line?;
        if let Some((_, sample)) = line.split_once("[rlssdesk-present-v1] ") {
            let (path, durations) = read_present_sample(sample)?;
            let timings = if path == "direct" {
                &mut direct
            } else {
                &mut queue
            };
            for (stage, duration) in timings.stages.iter_mut().zip(durations) {
                stage.push(duration);
            }
        }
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
    if !direct.stages[0].is_empty() || !queue.stages[0].is_empty() {
        let on_budget = intervals.partition_point(|&ns| ns <= FRAME_BUDGET_100_FPS_NS);
        println!(
            "frames_at_10ms_or_less={on_budget}/{} ({:.1}%)",
            intervals.len(),
            on_budget as f64 * 100.0 / intervals.len() as f64
        );
        direct.report("direct");
        queue.report("queue");
    }
    Ok(())
}

fn read_present_sample(sample: &str) -> Result<(&str, [u64; 5]), Box<dyn std::error::Error>> {
    let mut fields = sample.split_ascii_whitespace();
    let _timestamp = fields
        .next()
        .ok_or("missing present timestamp")?
        .parse::<u64>()?;
    let path = fields.next().ok_or("missing present path")?;
    if !matches!(path, "direct" | "queue") {
        return Err("unknown present path".into());
    }
    let mut durations = [0; PRESENT_STAGES.len()];
    for duration in &mut durations {
        *duration = fields.next().ok_or("missing present duration")?.parse()?;
    }
    if fields.next() != Some("1") || fields.next().is_some() {
        return Err("failed present or malformed present record".into());
    }
    Ok((path, durations))
}

impl PresentTimings {
    fn report(&mut self, path: &str) {
        for (name, values) in PRESENT_STAGES.into_iter().zip(&mut self.stages) {
            if values.is_empty() {
                return;
            }
            values.sort_unstable();
            println!(
                "path={path} stage={name} samples={} p95_ms={:.3} p99_ms={:.3}",
                values.len(),
                percentile_ms(values, 95),
                percentile_ms(values, 99)
            );
        }
    }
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

#[test]
fn reads_direct_and_composited_present_samples() {
    assert_eq!(
        read_present_sample("1000 direct 10 20 30 40 50 1").unwrap(),
        ("direct", [10, 20, 30, 40, 50])
    );
    assert_eq!(
        read_present_sample("2000 queue 10 0 30 10 40 1").unwrap(),
        ("queue", [10, 0, 30, 10, 40])
    );
    assert!(read_present_sample("2000 queue 10 0 30 10 40 0").is_err());
    assert!(read_present_sample("2000 queue 10 0 30 10").is_err());
}
