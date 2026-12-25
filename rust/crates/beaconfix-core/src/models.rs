use serde::{Deserialize, Serialize};
use serde_json::Value;

#[derive(Debug, Clone, Serialize, Deserialize, Default)]
#[serde(rename_all = "camelCase")]
pub struct ObservationDto {
    pub bssid: String,
    #[serde(default)]
    pub ssid: String,
    #[serde(default)]
    pub dbm: i32,
    pub lat: f64,
    pub lon: f64,
    pub acc: f64,
    pub time: String,
    #[serde(default)]
    pub source: String,
    #[serde(default)]
    pub identity: Option<String>,
    #[serde(default)]
    pub range_m: Option<f64>,
    #[serde(default)]
    pub range_sd: Option<f64>,
}

#[derive(Debug, Clone, Serialize, Deserialize, Default)]
pub struct FixDto {
    pub lat: f64,
    pub lon: f64,
    #[serde(default)]
    pub acc: f64,
    #[serde(default)]
    pub time: String,
    #[serde(default)]
    pub source: String,
    #[serde(default)]
    pub provider: String,
    #[serde(default)]
    pub place: String,
}

#[derive(Debug, Clone, Serialize, Deserialize, Default)]
#[serde(rename_all = "camelCase")]
pub struct NodeDetectionDto {
    pub uid: String,
    pub node: String,
    pub kind: String,
    #[serde(default)]
    pub mac: String,
    #[serde(default)]
    pub ssid: String,
    #[serde(default)]
    pub rssi: i32,
    #[serde(default)]
    pub ch: i32,
    #[serde(default)]
    pub detail: String,
    #[serde(default)]
    pub time_ms: i64,
    #[serde(default)]
    pub lat: Option<f64>,
    #[serde(default)]
    pub lon: Option<f64>,
    #[serde(default)]
    pub acc: Option<f64>,
    #[serde(default)]
    pub loc_source: String,
    #[serde(default)]
    pub stored: bool,
}

#[derive(Debug, Clone, Serialize, Deserialize, Default)]
#[serde(rename_all = "camelCase")]
pub struct HubSyncBody {
    #[serde(default)]
    pub device: String,
    #[serde(default)]
    pub kind: String,
    #[serde(default)]
    pub identity: Option<String>,
    #[serde(default)]
    pub observations: Vec<ObservationDto>,
    #[serde(default)]
    pub fixes: Vec<FixDto>,
    #[serde(default)]
    pub anchors: Option<Vec<Value>>,
    #[serde(default)]
    pub plate_events: Option<Vec<Value>>,
    #[serde(default)]
    pub node_detections: Option<Vec<NodeDetectionDto>>,
}

#[derive(Debug, Clone, Serialize, Deserialize, Default)]
pub struct RoutePointDto {
    pub lat: f64,
    pub lon: f64,
    #[serde(default)]
    pub time: String,
    #[serde(default)]
    pub acc: f64,
    #[serde(default)]
    pub source: String,
}

#[derive(Debug, Clone, Serialize, Deserialize, Default)]
pub struct RouteHeatmapDto {
    pub points: Vec<RoutePointDto>,
    pub count: usize,
}

#[derive(Debug, Clone, Serialize, Deserialize, Default)]
pub struct DevicePositionBody {
    pub lat: f64,
    pub lon: f64,
    #[serde(default)]
    pub acc: f64,
    #[serde(default)]
    pub time: String,
    #[serde(default)]
    pub beacons: i32,
    #[serde(default)]
    pub source: String,
    #[serde(default)]
    pub place: String,
}

#[derive(Debug, Clone, Serialize, Deserialize, Default)]
pub struct HeartbeatBody {
    #[serde(default)]
    pub capabilities: Value,
}

#[derive(Debug, Clone, Serialize, Deserialize, Default)]
pub struct JobLeaseRequest {
    #[serde(default)]
    pub types: Vec<String>,
    #[serde(default)]
    pub max: Option<usize>,
    #[serde(default)]
    pub cursor: Option<i64>,
    #[serde(default)]
    pub capabilities: Value,
}

#[derive(Debug, Clone, Serialize, Deserialize, Default)]
pub struct JobResultEntry {
    pub id: String,
    pub lease: String,
    #[serde(default)]
    pub result: Option<Value>,
    #[serde(default)]
    pub error: Option<String>,
}

#[derive(Debug, Clone, Serialize, Deserialize, Default)]
pub struct JobResultsBatch {
    #[serde(default)]
    pub results: Vec<JobResultEntry>,
}

#[derive(Debug, Clone, Serialize, Deserialize, Default)]
pub struct InviteCreateRequest {
    pub name: String,
    #[serde(default = "default_kind")]
    pub kind: String,
    #[serde(default = "default_protocol")]
    pub protocol: String,
    #[serde(default = "default_minutes")]
    pub minutes: i64,
}

fn default_kind() -> String {
    "android".to_string()
}

fn default_protocol() -> String {
    "bfs4".to_string()
}

fn default_minutes() -> i64 {
    15
}
