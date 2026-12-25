use clap::Parser;

#[derive(Parser)]
#[command(name = "beaconfix-agent", version, about = "BeaconFix headless GNSS averaging agent (Rust)")]
struct Cli {
    #[arg(long, default_value_t = 90.0)]
    tau_prior_s: f64,
    #[arg(long, default_value_t = 0.5)]
    floor_h_m: f64,
}

/// Sokal's integrated autocorrelation time with automatic windowing (`k >= c * tau`).
/// Returns `None` when fewer than 16 samples are supplied or variance is near zero.
pub fn integrated_autocorr_time(x: &[f64], c: f64) -> Option<(f64, bool)> {
    let n = x.len();
    if n < 16 {
        return None;
    }
    let mean = x.iter().sum::<f64>() / (n as f64);
    let d: Vec<f64> = x.iter().map(|v| v - mean).collect();
    let var = d.iter().map(|v| v * v).sum::<f64>() / (n as f64);
    if var <= 1e-12 {
        return None;
    }
    let mut tau = 1.0f64;
    for k in 1..(n / 2) {
        let mut s = 0.0;
        for i in 0..(n - k) {
            s += d[i] * d[i + k];
        }
        tau += 2.0 * (s / (n as f64)) / var;
        if (k as f64) >= c * tau {
            return Some((tau.max(1.0), true));
        }
    }
    Some((tau.max(1.0), false))
}

/// Exact variance factor of the mean of an Ornstein-Uhlenbeck process over duration `t_s`
/// with correlation time `tau_s`.
pub fn ou_mean_variance_factor(t_s: f64, tau_s: f64) -> f64 {
    if t_s <= 0.0 || tau_s <= 0.0 {
        return 1.0;
    }
    let r = tau_s / t_s;
    (2.0 * r * (1.0 - r * (1.0 - (-t_s / tau_s).exp()))).clamp(0.0, 1.0)
}

/// Honest 1-sigma horizontal position uncertainty for a parked GNSS session.
pub fn static_horizontal_sigma_m(
    east_m: &[f64],
    north_m: &[f64],
    prior_sigma_m: f64,
    duration_s: f64,
    tau_prior_s: f64,
    floor_h_m: f64,
) -> f64 {
    let prior_cap = prior_sigma_m.clamp(0.5, 5.0);
    let sample_var = |vals: &[f64]| -> f64 {
        if vals.len() < 2 {
            return prior_cap * prior_cap;
        }
        let m = vals.iter().sum::<f64>() / vals.len() as f64;
        vals.iter().map(|v| (v - m) * (v - m)).sum::<f64>() / (vals.len() - 1) as f64
    };
    let s2 = 0.5 * (sample_var(east_m) + sample_var(north_m));
    let tau_e = integrated_autocorr_time(east_m, 5.0).map(|x| x.0 * 5.0).unwrap_or(0.0);
    let tau_n = integrated_autocorr_time(north_m, 5.0).map(|x| x.0 * 5.0).unwrap_or(0.0);
    let tau_int = (2.0 * tau_prior_s).max(tau_e.max(tau_n));
    let n_eff = (duration_s / tau_int).max(1.0);
    let k_prior = 3.0;
    let sigma2 = (k_prior * prior_cap * prior_cap + n_eff * s2) / (k_prior + n_eff);
    let lp_factor = ou_mean_variance_factor(duration_s, 1200.0);
    (sigma2 / n_eff + lp_factor + floor_h_m * floor_h_m).sqrt()
}

#[tokio::main]
async fn main() {
    let cli = Cli::parse();
    println!(
        "beaconfix-agent v{} ready (tau_prior={}s, floor_h={}m)",
        env!("CARGO_PKG_VERSION"),
        cli.tau_prior_s,
        cli.floor_h_m
    );
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn sokal_and_ou_math_sanity() {
        let mut x = vec![0.0; 128];
        for i in 1..x.len() {
            x[i] = 0.8 * x[i - 1] + ((i % 7) as f64 - 3.0) * 0.2;
        }
        let (tau, _conv) = integrated_autocorr_time(&x, 5.0).unwrap();
        assert!(tau >= 1.0);
        let f_short = ou_mean_variance_factor(10.0, 1200.0);
        let f_long = ou_mean_variance_factor(36000.0, 1200.0);
        assert!(f_short > f_long);
        let s = static_horizontal_sigma_m(&x, &x, 2.0, 640.0, 90.0, 0.5);
        assert!(s >= 0.5 && s.is_finite());
    }
}
