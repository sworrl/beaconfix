use base64::{engine::general_purpose::URL_SAFE_NO_PAD, Engine as _};
use jni::objects::{JByteArray, JClass, JDoubleArray, JFloatArray, JString};
use jni::sys::{jboolean, jint, jintArray, jlong, jstring, JNI_FALSE, JNI_TRUE};
use jni::JNIEnv;

use beaconfix_core::heatmap::render_heatmap_argb;
use beaconfix_crypto::{bfs4, scutepack, MasterKey512};

fn get_str(env: &mut JNIEnv, s: &JString) -> Option<String> {
    env.get_string(s).ok().map(|js| js.into())
}

fn ret_str(env: &JNIEnv, s: String) -> jstring {
    env.new_string(s).map(|j| j.into_raw()).unwrap_or(std::ptr::null_mut())
}

fn ret_bytes(env: &JNIEnv, b: &[u8]) -> jni::sys::jbyteArray {
    env.byte_array_from_slice(b)
        .map(|a| a.into_raw())
        .unwrap_or(std::ptr::null_mut())
}

#[no_mangle]
pub extern "system" fn Java_org_sworrl_beaconfix_core_BeaconFixNative_nativeVersion(
    env: JNIEnv,
    _class: JClass,
) -> jstring {
    ret_str(&env, format!("beaconfix-core-rs/{}", env!("CARGO_PKG_VERSION")))
}

#[no_mangle]
pub extern "system" fn Java_org_sworrl_beaconfix_core_BeaconFixNative_bfs4ParseInvite(
    mut env: JNIEnv,
    _class: JClass,
    invite: JString,
) -> jstring {
    let Some(raw) = get_str(&mut env, &invite) else {
        return ret_str(&env, String::new());
    };
    let Ok(parsed) = bfs4::InviteV4::parse(&raw) else {
        return ret_str(&env, String::new());
    };
    let out = serde_json::json!({
        "url": parsed.u,
        "fingerprint": parsed.fingerprint(),
        "inviteId": parsed.i,
        "expires": parsed.e,
        "raw": parsed,
    });
    ret_str(&env, serde_json::to_string(&out).unwrap_or_default())
}

#[no_mangle]
pub extern "system" fn Java_org_sworrl_beaconfix_core_BeaconFixNative_bfs4EnrollInit(
    mut env: JNIEnv,
    _class: JClass,
    invite_json: JString,
    name: JString,
    kind: JString,
    ts: jlong,
) -> jstring {
    let (Some(inv_s), Some(name_s), Some(kind_s)) = (
        get_str(&mut env, &invite_json),
        get_str(&mut env, &name),
        get_str(&mut env, &kind),
    ) else {
        return ret_str(&env, String::new());
    };
    let inv: bfs4::InviteV4 = match serde_json::from_str::<bfs4::InviteV4>(&inv_s) {
        Ok(i) => i,
        Err(_) => match bfs4::InviteV4::parse(&inv_s) {
            Ok(i) => i,
            Err(_) => return ret_str(&env, String::new()),
        },
    };
    let Ok(state) = bfs4::client_enroll_init(&inv, &name_s, &kind_s, ts) else {
        return ret_str(&env, String::new());
    };
    ret_str(&env, serde_json::to_string(&state).unwrap_or_default())
}

#[no_mangle]
pub extern "system" fn Java_org_sworrl_beaconfix_core_BeaconFixNative_bfs4EnrollVerify(
    mut env: JNIEnv,
    _class: JClass,
    state_json: JString,
    resp_json: JString,
) -> jboolean {
    let (Some(st_s), Some(rs_s)) = (get_str(&mut env, &state_json), get_str(&mut env, &resp_json)) else {
        return JNI_FALSE;
    };
    let (Ok(state), Ok(resp)) = (
        serde_json::from_str::<bfs4::ClientEnrollState>(&st_s),
        serde_json::from_str::<bfs4::EnrollResponseV4>(&rs_s),
    ) else {
        return JNI_FALSE;
    };
    if bfs4::client_enroll_verify(&state, &resp).is_ok() {
        JNI_TRUE
    } else {
        JNI_FALSE
    }
}

#[no_mangle]
pub extern "system" fn Java_org_sworrl_beaconfix_core_BeaconFixNative_bfs4SealRequest(
    mut env: JNIEnv,
    _class: JClass,
    root_key_b64: JString,
    device_id: JString,
    method: JString,
    target: JString,
    counter: jlong,
    ts: jlong,
    plaintext: JByteArray,
) -> jni::sys::jbyteArray {
    let (Some(rk_s), Some(dev), Some(m), Some(t)) = (
        get_str(&mut env, &root_key_b64),
        get_str(&mut env, &device_id),
        get_str(&mut env, &method),
        get_str(&mut env, &target),
    ) else {
        return ret_bytes(&env, &[]);
    };
    let Ok(rk) = MasterKey512::from_b64u(&rk_s) else {
        return ret_bytes(&env, &[]);
    };
    let Ok(pt) = env.convert_byte_array(&plaintext) else {
        return ret_bytes(&env, &[]);
    };
    match bfs4::seal_request(&rk, &dev, &m, &t, counter as u64, ts, &pt) {
        Ok(sealed) => ret_bytes(&env, &sealed),
        Err(_) => ret_bytes(&env, &[]),
    }
}

#[no_mangle]
pub extern "system" fn Java_org_sworrl_beaconfix_core_BeaconFixNative_bfs4OpenResponse(
    mut env: JNIEnv,
    _class: JClass,
    root_key_b64: JString,
    device_id: JString,
    counter: jlong,
    status: jint,
    sealed: JByteArray,
) -> jni::sys::jbyteArray {
    let (Some(rk_s), Some(dev)) = (get_str(&mut env, &root_key_b64), get_str(&mut env, &device_id)) else {
        return ret_bytes(&env, &[]);
    };
    let Ok(rk) = MasterKey512::from_b64u(&rk_s) else {
        return ret_bytes(&env, &[]);
    };
    let Ok(ct) = env.convert_byte_array(&sealed) else {
        return ret_bytes(&env, &[]);
    };
    match bfs4::open_response(&rk, &dev, counter as u64, status as u16, &ct) {
        Ok(pt) => ret_bytes(&env, &pt),
        Err(_) => ret_bytes(&env, &[]),
    }
}

#[no_mangle]
pub extern "system" fn Java_org_sworrl_beaconfix_core_BeaconFixNative_bfs4OpenEvent(
    mut env: JNIEnv,
    _class: JClass,
    root_key_b64: JString,
    device_id: JString,
    counter: jlong,
    seq: jlong,
    line_b64: JString,
) -> jni::sys::jbyteArray {
    let (Some(rk_s), Some(dev), Some(line)) = (
        get_str(&mut env, &root_key_b64),
        get_str(&mut env, &device_id),
        get_str(&mut env, &line_b64),
    ) else {
        return ret_bytes(&env, &[]);
    };
    let Ok(rk) = MasterKey512::from_b64u(&rk_s) else {
        return ret_bytes(&env, &[]);
    };
    match bfs4::open_event(&rk, &dev, counter as u64, seq as u64, &line) {
        Ok(pt) => ret_bytes(&env, &pt),
        Err(_) => ret_bytes(&env, &[]),
    }
}

#[no_mangle]
pub extern "system" fn Java_org_sworrl_beaconfix_core_BeaconFixNative_scutepackSeal(
    mut env: JNIEnv,
    _class: JClass,
    master_key_b64: JString,
    ctx_json: JString,
    payload_json: JString,
) -> jstring {
    let (Some(mk_s), Some(ctx_s), Some(val_s)) = (
        get_str(&mut env, &master_key_b64),
        get_str(&mut env, &ctx_json),
        get_str(&mut env, &payload_json),
    ) else {
        return ret_str(&env, String::new());
    };
    let Ok(mk_raw) = URL_SAFE_NO_PAD.decode(mk_s.trim().trim_end_matches('=')) else {
        return ret_str(&env, String::new());
    };
    let Ok(mk): Result<[u8; 32], _> = mk_raw.try_into() else {
        return ret_str(&env, String::new());
    };
    let (Ok(ctx), Ok(val)) = (
        serde_json::from_str::<scutepack::PackContext>(&ctx_s),
        serde_json::from_str::<serde_json::Value>(&val_s),
    ) else {
        return ret_str(&env, String::new());
    };
    ret_str(&env, scutepack::pack_v3(&mk, &ctx, &val).unwrap_or_default())
}

#[no_mangle]
pub extern "system" fn Java_org_sworrl_beaconfix_core_BeaconFixNative_scutepackOpen(
    mut env: JNIEnv,
    _class: JClass,
    master_key_b64: JString,
    ctx_json: JString,
    packed: JString,
) -> jstring {
    let (Some(mk_s), Some(ctx_s), Some(p_s)) = (
        get_str(&mut env, &master_key_b64),
        get_str(&mut env, &ctx_json),
        get_str(&mut env, &packed),
    ) else {
        return ret_str(&env, String::new());
    };
    let Ok(mk_raw) = URL_SAFE_NO_PAD.decode(mk_s.trim().trim_end_matches('=')) else {
        return ret_str(&env, String::new());
    };
    let Ok(mk): Result<[u8; 32], _> = mk_raw.try_into() else {
        return ret_str(&env, String::new());
    };
    let Ok(ctx) = serde_json::from_str::<scutepack::PackContext>(&ctx_s) else {
        return ret_str(&env, String::new());
    };
    let Ok(val) = scutepack::unpack_v3(&mk, &ctx, &p_s) else {
        return ret_str(&env, String::new());
    };
    ret_str(&env, serde_json::to_string(&val).unwrap_or_default())
}

#[no_mangle]
pub extern "system" fn Java_org_sworrl_beaconfix_core_BeaconFixNative_renderHeatmapBitmap(
    env: JNIEnv,
    _class: JClass,
    points_flat: JDoubleArray,
    weights_arr: JFloatArray,
    mode: jint,
    min_lat: f64,
    max_lat: f64,
    min_lon: f64,
    max_lon: f64,
    width: jint,
    height: jint,
    radius_px: f32,
) -> jintArray {
    if width <= 0 || height <= 0 {
        return std::ptr::null_mut();
    }
    let plen = env.get_array_length(&points_flat).unwrap_or(0) as usize;
    let mut pts = vec![0.0f64; plen];
    if env.get_double_array_region(&points_flat, 0, &mut pts).is_err() {
        return std::ptr::null_mut();
    }
    let wlen = env.get_array_length(&weights_arr).unwrap_or(0) as usize;
    let mut weights = vec![1.0f32; wlen];
    if wlen > 0 {
        let _ = env.get_float_array_region(&weights_arr, 0, &mut weights);
    }
    let pixels = render_heatmap_argb(
        &pts,
        &weights,
        mode.clamp(0, 2) as u8,
        min_lat,
        max_lat,
        min_lon,
        max_lon,
        width as usize,
        height as usize,
        radius_px,
    );
    let Ok(out) = env.new_int_array(pixels.len() as i32) else {
        return std::ptr::null_mut();
    };
    let _ = env.set_int_array_region(&out, 0, &pixels);
    out.into_raw()
}
