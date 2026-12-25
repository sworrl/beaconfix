//! Pure-Rust continuous density accumulation heatmap rasterizer.
//! Mirrors the Alpha8 accumulation model from `src/tilesource.cpp` with three palettes:
//! - Mode 0: Route Density (blue -> cyan -> green -> yellow -> crimson)
//! - Mode 1: RF / Beacon Density (indigo -> cyan -> neon green -> gold -> magenta)
//! - Mode 2: ALPR Exposure (amber -> orange -> crimson -> white-hot)

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum HeatmapMode {
    Route = 0,
    RfDensity = 1,
    AlprExposure = 2,
}

impl HeatmapMode {
    pub fn from_u8(v: u8) -> Self {
        match v {
            1 => Self::RfDensity,
            2 => Self::AlprExposure,
            _ => Self::Route,
        }
    }
}

fn pack_argb(a: u8, r: u8, g: u8, b: u8) -> i32 {
    ((a as u32) << 24 | (r as u32) << 16 | (g as u32) << 8 | b as u32) as i32
}

fn route_ramp(i: u8) -> i32 {
    if i == 0 {
        return 0;
    }
    let f = i as f32;
    let (r, g, b, a) = if i < 40 {
        let t = f / 40.0;
        (0.0, 80.0 * t, 220.0 * t + 35.0, 140.0 * t)
    } else if i < 100 {
        let t = (f - 40.0) / 60.0;
        (40.0 * t, 80.0 * (1.0 - t) + 210.0 * t, 255.0 * (1.0 - t) + 120.0 * t, 140.0 + 40.0 * t)
    } else if i < 170 {
        let t = (f - 100.0) / 70.0;
        (40.0 * (1.0 - t) + 255.0 * t, 210.0 * (1.0 - t) + 230.0 * t, 120.0 * (1.0 - t), 180.0 + 35.0 * t)
    } else {
        let t = (f - 170.0) / 85.0;
        (255.0, 230.0 * (1.0 - t) + 70.0 * t, 200.0 * t * t, 215.0 + 40.0 * t)
    };
    pack_argb(a as u8, r as u8, g as u8, b as u8)
}

fn rf_ramp(i: u8) -> i32 {
    if i == 0 {
        return 0;
    }
    let f = i as f32;
    let (r, g, b, a) = if i < 55 {
        let t = f / 55.0;
        (30.0 * t, 100.0 * t, 210.0 * t + 45.0, 120.0 * t)
    } else if i < 120 {
        let t = (f - 55.0) / 65.0;
        (30.0 * (1.0 - t), 100.0 * (1.0 - t) + 245.0 * t, 255.0 * (1.0 - t) + 160.0 * t, 120.0 + 55.0 * t)
    } else if i < 190 {
        let t = (f - 120.0) / 70.0;
        (255.0 * t, 245.0 * (1.0 - t) + 210.0 * t, 160.0 * (1.0 - t) + 60.0 * t, 175.0 + 45.0 * t)
    } else {
        let t = (f - 190.0) / 65.0;
        (255.0, 210.0 * (1.0 - t) + 79.0 * t, 60.0 * (1.0 - t) + 216.0 * t, 220.0 + 35.0 * t)
    };
    pack_argb(a as u8, r as u8, g as u8, b as u8)
}

fn alpr_ramp(i: u8) -> i32 {
    if i == 0 {
        return 0;
    }
    let f = i as f32;
    let (r, g, b, a) = if i < 60 {
        let t = f / 60.0;
        (255.0 * t, 185.0 * t, 40.0 * t, 130.0 * t)
    } else if i < 140 {
        let t = (f - 60.0) / 80.0;
        (255.0, 185.0 * (1.0 - t) + 95.0 * t, 40.0 * (1.0 - t) + 10.0 * t, 130.0 + 60.0 * t)
    } else if i < 205 {
        let t = (f - 140.0) / 65.0;
        (255.0, 95.0 * (1.0 - t) + 28.0 * t, 10.0 * (1.0 - t) + 55.0 * t, 190.0 + 45.0 * t)
    } else {
        let t = (f - 205.0) / 50.0;
        (255.0, 28.0 + 220.0 * t, 55.0 + 190.0 * t, 235.0 + 20.0 * t)
    };
    pack_argb(a as u8, r as u8, g as u8, b as u8)
}

fn merc_y(lat: f64) -> f64 {
    let clamped = lat.clamp(-85.05112878, 85.05112878).to_radians();
    (1.0 - ((clamped.tan() + 1.0 / clamped.cos()).ln() / std::f64::consts::PI)) * 0.5
}

fn project(lat: f64, lon: f64, min_x: f64, span_x: f64, min_y: f64, span_y: f64, w: f32, h: f32) -> (f32, f32) {
    let x = ((lon + 180.0) / 360.0 - min_x) / span_x * (w as f64);
    let y = (merc_y(lat) - min_y) / span_y * (h as f64);
    (x as f32, y as f32)
}

fn add_stamp(buf: &mut [u8], w: usize, h: usize, cx: f32, cy: f32, radius: f32, intensity: f32) {
    let r = radius.max(1.5);
    let x0 = ((cx - r).floor().max(0.0) as usize).min(w);
    let x1 = ((cx + r).ceil().min((w - 1) as f32) as usize).min(w.saturating_sub(1));
    let y0 = ((cy - r).floor().max(0.0) as usize).min(h);
    let y1 = ((cy + r).ceil().min((h - 1) as f32) as usize).min(h.saturating_sub(1));
    if x0 > x1 || y0 > y1 {
        return;
    }
    let inv_r2 = 1.0 / (r * r);
    for y in y0..=y1 {
        let dy = y as f32 + 0.5 - cy;
        let dy2 = dy * dy;
        let row = y * w;
        for x in x0..=x1 {
            let dx = x as f32 + 0.5 - cx;
            let d2 = (dx * dx + dy2) * inv_r2;
            if d2 < 1.0 {
                // Smooth quadratic-Gaussian falloff
                let falloff = (1.0 - d2) * (1.0 - d2);
                let add = (intensity * falloff) as u32;
                let cur = buf[row + x] as u32;
                buf[row + x] = (cur + add).min(255) as u8;
            }
        }
    }
}

fn add_stroke(buf: &mut [u8], w: usize, h: usize, ax: f32, ay: f32, bx: f32, by: f32, hw: f32, val: f32) {
    let dx = bx - ax;
    let dy = by - ay;
    let len2 = dx * dx + dy * dy;
    if len2 < 0.25 {
        return;
    }
    let margin = hw + 1.0;
    let y0 = (ay.min(by) - margin).floor().max(0.0) as usize;
    let y1 = (ay.max(by) + margin).ceil().min((h - 1) as f32) as usize;
    let x_min_seg = (ax.min(bx) - margin).floor().max(0.0) as usize;
    let x_max_seg = (ax.max(bx) + margin).ceil().min((w - 1) as f32) as usize;
    if y0 > y1 || x_min_seg > x_max_seg || y0 >= h || x_min_seg >= w {
        return;
    }
    let y_end = y1.min(h - 1);
    let x_end = x_max_seg.min(w - 1);
    for y in y0..=y_end {
        let py = y as f32 + 0.5;
        let row = y * w;
        for x in x_min_seg..=x_end {
            let px = x as f32 + 0.5;
            let t = (((px - ax) * dx + (py - ay) * dy) / len2).clamp(0.0, 1.0);
            let ex = ax + t * dx - px;
            let ey = ay + t * dy - py;
            let dist = (ex * ex + ey * ey).sqrt();
            if dist < hw {
                let cov = 1.0 - dist / hw;
                let add = (val * cov * cov) as u32;
                let cur = buf[row + x] as u32;
                buf[row + x] = (cur + add).min(255) as u8;
            }
        }
    }
}

/// Renders points (flat `[lat0, lon0, lat1, lon1, ...]`) and optional per-point weights into
/// an ARGB pixel buffer suitable for Android `Bitmap.createBitmap(..., ARGB_8888)`.
#[allow(clippy::too_many_arguments)]
pub fn render_heatmap_argb(
    points_lat_lon: &[f64],
    weights: &[f32],
    mode: u8,
    min_lat: f64,
    max_lat: f64,
    min_lon: f64,
    max_lon: f64,
    width: usize,
    height: usize,
    radius_px: f32,
) -> Vec<i32> {
    if width == 0 || height == 0 || width > 2048 || height > 2048 || points_lat_lon.len() < 2 {
        return Vec::new();
    }
    let min_x = (min_lon + 180.0) / 360.0;
    let max_x = (max_lon + 180.0) / 360.0;
    let min_y = merc_y(max_lat); // top of screen is smaller merc_y
    let max_y = merc_y(min_lat);
    let span_x = (max_x - min_x).max(1e-9);
    let span_y = (max_y - min_y).max(1e-9);

    let mut alpha = vec![0u8; width * height];
    let n_pts = points_lat_lon.len() / 2;
    let r = radius_px.clamp(3.0, 64.0);
    let hm_mode = HeatmapMode::from_u8(mode);

    let wf = width as f32;
    let hf = height as f32;
    let mut prev: Option<(f32, f32)> = None;
    let max_seg_px = (wf.max(hf)) * 0.45; // break strokes across huge gaps / jumps

    for i in 0..n_pts {
        let lat = points_lat_lon[i * 2];
        let lon = points_lat_lon[i * 2 + 1];
        if !lat.is_finite() || !lon.is_finite() || (lat == 0.0 && lon == 0.0) {
            prev = None;
            continue;
        }
        let weight = weights.get(i).copied().unwrap_or(1.0).clamp(0.15, 8.0);
        let (px, py) = project(lat, lon, min_x, span_x, min_y, span_y, wf, hf);
        let in_pad = px >= -r && px <= wf + r && py >= -r && py <= hf + r;

        if hm_mode == HeatmapMode::Route {
            if let Some((ax, ay)) = prev {
                let d = ((px - ax) * (px - ax) + (py - ay) * (py - ay)).sqrt();
                let seg_in = in_pad || (ax >= -r && ax <= wf + r && ay >= -r && ay <= hf + r);
                if seg_in && d > 1.2 && d < max_seg_px {
                    add_stroke(&mut alpha, width, height, ax, ay, px, py, r * 0.72, 34.0 * weight);
                    add_stroke(&mut alpha, width, height, ax, ay, px, py, (r * 0.24).max(1.8), 72.0 * weight);
                }
            }
            if in_pad {
                add_stamp(&mut alpha, width, height, px, py, r * 0.85, 28.0 * weight);
            }
            prev = Some((px, py));
        } else if in_pad {
            let base = if hm_mode == HeatmapMode::AlprExposure { 92.0 } else { 68.0 };
            add_stamp(&mut alpha, width, height, px, py, r, base * weight);
        }
    }

    let mut lut = [0i32; 256];
    for (i, slot) in lut.iter_mut().enumerate() {
        *slot = match hm_mode {
            HeatmapMode::Route => route_ramp(i as u8),
            HeatmapMode::RfDensity => rf_ramp(i as u8),
            HeatmapMode::AlprExposure => alpr_ramp(i as u8),
        };
    }

    alpha.into_iter().map(|v| lut[v as usize]).collect()
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn renders_nonzero_pixels_for_all_modes() {
        let pts = [39.6295, -79.9559, 39.6310, -79.9540, 39.6325, -79.9520];
        let w = [1.0f32, 1.5, 2.0];
        for mode in 0..=2u8 {
            let px = render_heatmap_argb(
                &pts, &w, mode, 39.62, 39.64, -79.96, -79.94, 128, 128, 14.0,
            );
            assert_eq!(px.len(), 128 * 128);
            assert!(px.iter().any(|&p| p != 0), "mode {mode} produced blank image");
        }
    }
}
