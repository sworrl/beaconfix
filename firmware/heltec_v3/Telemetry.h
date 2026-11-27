#pragma once
#include <Arduino.h>
#include <WiFi.h>
#include <WiFiUdp.h>
#include "WifiMonitor.h"
#include "BleScanner.h"
#include "TimeSync.h"
#include "MeshEngine.h"
#include "NodeConfig.h"
#include "StoreForward.h"

#include "LoraRadio.h"

class Telemetry {
public:
    static Telemetry& instance() {
        static Telemetry inst;
        return inst;
    }

    void begin(uint16_t udpPort = 47824) {
        m_udpPort = udpPort;
        m_udpEnabled = false;
    }

    void enableUdp(bool enable) {
        m_udpEnabled = enable;
        if (m_udpEnabled) {
            m_udp.begin(m_udpPort);
        } else {
            m_udp.stop();
        }
    }

    void broadcastUdp(const char* jsonStr) {
        if (m_udpEnabled) {
            m_udp.beginPacket(IPAddress(255, 255, 255, 255), m_udpPort);
            m_udp.write((const uint8_t*)jsonStr, strlen(jsonStr));
            m_udp.write('\n');
            m_udp.endPacket();
        }
    }

    // A node following a phone that's out of reach (no BLE link, no WiFi) keeps its detections on flash until the
    // phone is back, instead of sending them nowhere
    bool storingForPhone() const {
        return StoreForward::instance().ok() && NodeConfig::instance().isAttached() &&
               !BleScanner::instance().isConnected() && WiFi.status() != WL_CONNECTED;
    }

    // bleKey/bleEveryMs: the phone keeps one beacon per AP a minute and one probe / tracker per device every 30 s, so
    // over BLE no more than that goes out (USB, WiFi and the mesh still get every line). Each notify wakes the phone.
    void broadcastJson(const char* jsonStr, bool toMesh = true, bool detection = false, uint32_t bleKey = 0, uint32_t bleEveryMs = 0) {
        if (detection && storingForPhone()) {
            StoreForward::instance().store(jsonStr);
            toMesh = false;   // the mesh queue would hand the same line to the phone a second time, cut short
        }
        // 1. USB Serial
        Serial.println(jsonStr);

        // 2. BLE GATT notification
        if (!bleKey || bleDue(bleKey, bleEveryMs)) BleScanner::instance().sendTelemetry(jsonStr);

        // 3. UDP Broadcast (if network is active)
        broadcastUdp(jsonStr);

        // 4. Mesh Engine multi-hop forwarding & store-and-forward queue
        if (toMesh) {
            MeshEngine::instance().sendTelemetry(jsonStr);
        }
    }

    void emitProbe(const DetectedFrame& f) {
        char macStr[18], serialStr[16];
        WifiMonitor::formatMac(f.mac, macStr);
        RfAuditEngine::mintSerial("CL", f.mac, serialStr, sizeof(serialStr));
        const ClientAuditRecord* cr = RfAuditEngine::instance().findClient(f.mac);
        const char* vendor = RfAuditEngine::lookupVendor(f.mac);
        uint8_t conf = cr ? cr->confidence : 60;
        const char* dtype = cr ? cr->deviceType : RfAuditEngine::fingerprintDevice(f.mac, f.ssid, false, &conf);
        float cscore = cr ? cr->clientScore : 55.0f;
        bool isRand = RfAuditEngine::isRandomizedMac(f.mac);

        char buf[448];
        if (NodeConfig::instance().hasGpsFix()) {
            snprintf(buf, sizeof(buf),
                "{\"type\":\"probe\",\"serial\":\"%s\",\"mac\":\"%s\",\"ssid\":\"%s\",\"rssi\":%d,\"ch\":%u,\"seq\":%u,\"vendor\":\"%s\",\"dtype\":\"%s\",\"conf\":%u,\"rand\":%s,\"cscore\":%.1f,\"ts\":%lu,\"ts_us\":%llu,\"lat\":%.6f,\"lon\":%.6f,\"acc\":%.1f}",
                serialStr, macStr, f.ssid, f.rssi, f.channel, f.seq, vendor, dtype, conf, isRand ? "true" : "false", cscore,
                f.timestampMs, (unsigned long long)TimeSync::instance().getNowUs(),
                NodeConfig::instance().getLat(), NodeConfig::instance().getLon(), NodeConfig::instance().getAccM());
        } else {
            snprintf(buf, sizeof(buf),
                "{\"type\":\"probe\",\"serial\":\"%s\",\"mac\":\"%s\",\"ssid\":\"%s\",\"rssi\":%d,\"ch\":%u,\"seq\":%u,\"vendor\":\"%s\",\"dtype\":\"%s\",\"conf\":%u,\"rand\":%s,\"cscore\":%.1f,\"ts\":%lu,\"ts_us\":%llu}",
                serialStr, macStr, f.ssid, f.rssi, f.channel, f.seq, vendor, dtype, conf, isRand ? "true" : "false", cscore,
                f.timestampMs, (unsigned long long)TimeSync::instance().getNowUs());
        }
        broadcastJson(buf, true, true, fnv(f.ssid, strlen(f.ssid), fnv(f.mac, 6)), 30000);
    }

    void emitBeacon(const DetectedFrame& f) {
        // An AP beacons ~10x a second; one report per AP every few seconds is
        // plenty, and over WiFi every frame flooded the network the node is on.
        if (!beaconDue(f)) return;
        char macStr[18], serialStr[16];
        WifiMonitor::formatMac(f.mac, macStr);
        RfAuditEngine::mintSerial("AP", f.mac, serialStr, sizeof(serialStr));
        const ApAuditRecord* ar = RfAuditEngine::instance().findAp(f.mac);
        const char* vendor = RfAuditEngine::lookupVendor(f.mac);
        uint8_t conf = 60;
        const char* dtype = RfAuditEngine::fingerprintDevice(f.mac, f.ssid, true, &conf);
        const char* secStr = ar ? RfAuditEngine::securityToStr(ar->security) : "WPA2";
        uint8_t pmf = ar ? ar->pmf : 0;
        uint8_t wps = ar ? ar->wps : 0;
        uint8_t pixie = ar ? ar->wpsPixieRisk : 0;
        float score = ar ? ar->smoothedScore : 50.0f;
        uint8_t stars = ar ? ar->starRating : 3;
        float stab = ar ? ar->stabilityScore : 85.0f;
        float snr = ar ? ar->snrDb : 20.0f;
        float distM = ar ? ar->distanceM : 10.0f;
        bool uplinkProt = RfAuditEngine::instance().isProtectedUplink(f.mac);

        char buf[544];
        if (NodeConfig::instance().hasGpsFix()) {
            snprintf(buf, sizeof(buf),
                "{\"type\":\"beacon\",\"serial\":\"%s\",\"bssid\":\"%s\",\"ssid\":\"%s\",\"rssi\":%d,\"ch\":%u,\"sec\":\"%s\",\"pmf\":%u,\"wps\":%u,\"pixie\":%u,\"score\":%.1f,\"stars\":%u,\"stab\":%.0f,\"snr\":%.1f,\"dist_m\":%.1f,\"vendor\":\"%s\",\"dtype\":\"%s\",\"uplink\":%s,\"ts\":%lu,\"ts_us\":%llu,\"lat\":%.6f,\"lon\":%.6f,\"acc\":%.1f}",
                serialStr, macStr, f.ssid, f.rssi, f.channel, secStr, pmf, wps, pixie, score, stars, stab, snr, distM, vendor, dtype,
                uplinkProt ? "true" : "false", f.timestampMs, (unsigned long long)TimeSync::instance().getNowUs(),
                NodeConfig::instance().getLat(), NodeConfig::instance().getLon(), NodeConfig::instance().getAccM());
        } else {
            snprintf(buf, sizeof(buf),
                "{\"type\":\"beacon\",\"serial\":\"%s\",\"bssid\":\"%s\",\"ssid\":\"%s\",\"rssi\":%d,\"ch\":%u,\"sec\":\"%s\",\"pmf\":%u,\"wps\":%u,\"pixie\":%u,\"score\":%.1f,\"stars\":%u,\"stab\":%.0f,\"snr\":%.1f,\"dist_m\":%.1f,\"vendor\":\"%s\",\"dtype\":\"%s\",\"uplink\":%s,\"ts\":%lu,\"ts_us\":%llu}",
                serialStr, macStr, f.ssid, f.rssi, f.channel, secStr, pmf, wps, pixie, score, stars, stab, snr, distM, vendor, dtype,
                uplinkProt ? "true" : "false", f.timestampMs, (unsigned long long)TimeSync::instance().getNowUs());
        }
        broadcastJson(buf, false, true, fnv(f.mac, 6), 60000);
    }

    void emitHandshake(const DetectedFrame& f) {
        char bssidStr[18], staStr[18], serialStr[16];
        WifiMonitor::formatMac(f.mac, bssidStr);
        WifiMonitor::formatMac(f.targetMac, staStr);
        RfAuditEngine::mintSerial("HS", f.mac, serialStr, sizeof(serialStr));

        char buf[352];
        snprintf(buf, sizeof(buf),
            "{\"type\":\"eapol_handshake\",\"serial\":\"%s\",\"bssid\":\"%s\",\"sta\":\"%s\",\"ch\":%u,\"rssi\":%d,\"mask\":%u,\"m1\":%s,\"m2\":%s,\"m3\":%s,\"m4\":%s,\"quality\":%u,\"ts\":%lu,\"ts_us\":%llu}",
            serialStr, bssidStr, staStr, f.channel, f.rssi, f.eapolMask,
            (f.eapolMask & 0x01) ? "true" : "false",
            (f.eapolMask & 0x02) ? "true" : "false",
            (f.eapolMask & 0x04) ? "true" : "false",
            (f.eapolMask & 0x08) ? "true" : "false",
            f.eapolQuality, f.timestampMs, (unsigned long long)TimeSync::instance().getNowUs());
        broadcastJson(buf, true, true, fnv(f.mac, 6, 0x888Eu), 15000);
    }

    void emitDeauth(const DetectedFrame& f) {
        char srcMac[18], dstMac[18];
        WifiMonitor::formatMac(f.mac, srcMac);
        WifiMonitor::formatMac(f.targetMac, dstMac);

        char buf[320];
        if (NodeConfig::instance().hasGpsFix()) {
            snprintf(buf, sizeof(buf),
                "{\"type\":\"alert\",\"event\":\"%s\",\"sa\":\"%s\",\"da\":\"%s\",\"reason\":%u,\"rssi\":%d,\"ch\":%u,\"ts\":%lu,\"ts_us\":%llu,\"lat\":%.6f,\"lon\":%.6f,\"acc\":%.1f}",
                (f.category == CAT_DEAUTH) ? "deauth" : "disassoc",
                srcMac, dstMac, f.reasonCode, f.rssi, f.channel, f.timestampMs, (unsigned long long)TimeSync::instance().getNowUs(),
                NodeConfig::instance().getLat(), NodeConfig::instance().getLon(), NodeConfig::instance().getAccM());
        } else {
            snprintf(buf, sizeof(buf),
                "{\"type\":\"alert\",\"event\":\"%s\",\"sa\":\"%s\",\"da\":\"%s\",\"reason\":%u,\"rssi\":%d,\"ch\":%u,\"ts\":%lu,\"ts_us\":%llu}",
                (f.category == CAT_DEAUTH) ? "deauth" : "disassoc",
                srcMac, dstMac, f.reasonCode, f.rssi, f.channel, f.timestampMs, (unsigned long long)TimeSync::instance().getNowUs());
        }
        broadcastJson(buf, true, true);
    }

    void emitBleTag(const DetectedBleTag& t) {
        char buf[320];
        if (NodeConfig::instance().hasGpsFix()) {
            snprintf(buf, sizeof(buf),
                "{\"type\":\"ble_tracker\",\"kind\":\"%s\",\"mac\":\"%s\",\"name\":\"%s\",\"rssi\":%d,\"payload\":\"%s\",\"ts\":%lu,\"ts_us\":%llu,\"lat\":%.6f,\"lon\":%.6f,\"acc\":%.1f}",
                t.kind, t.mac, t.name, t.rssi, t.payloadHex, t.timestampMs, (unsigned long long)TimeSync::instance().getNowUs(),
                NodeConfig::instance().getLat(), NodeConfig::instance().getLon(), NodeConfig::instance().getAccM());
        } else {
            snprintf(buf, sizeof(buf),
                "{\"type\":\"ble_tracker\",\"kind\":\"%s\",\"mac\":\"%s\",\"name\":\"%s\",\"rssi\":%d,\"payload\":\"%s\",\"ts\":%lu,\"ts_us\":%llu}",
                t.kind, t.mac, t.name, t.rssi, t.payloadHex, t.timestampMs, (unsigned long long)TimeSync::instance().getNowUs());
        }
        broadcastJson(buf, true, true, fnv(t.mac, strlen(t.mac)), 30000);
    }

    void emitBattery(uint32_t mv, uint8_t pct, const char* state, bool charging,
                     bool trained = false, uint8_t trainPct = 0, float cycles = 0.0f) {
        char buf[256];
        snprintf(buf, sizeof(buf),
            "{\"type\":\"battery\",\"mv\":%lu,\"pct\":%u,\"state\":\"%s\",\"charging\":%s,\"batt_trained\":%s,\"batt_train_pct\":%u,\"batt_cycles\":%.2f}",
            mv, pct, state, charging ? "true" : "false",
            trained ? "true" : "false", trainPct, cycles);
        broadcastJson(buf);
    }

    void emitStatus(const char* nodeName, uint32_t uptimeS, uint32_t freeHeap,
                    uint8_t ch, bool hopping, uint32_t pps, uint32_t total,
                    uint32_t probes, uint32_t beacons, uint32_t deauths, int bleClients,
                    uint32_t battMv = 3800, uint8_t battPct = 50, const char* battState = "halfway", bool charging = false,
                    bool battTrained = false, uint8_t battTrainPct = 0, float battCycles = 0.0f) {
        char buf[768];   // GPS fix + a long attached-device name runs past 600
        bool hasAnt = LoraRadio::instance().hasAntenna();
        bool txInhib = LoraRadio::instance().isTxInhibited();
        int ambRssi = LoraRadio::instance().getAmbientRssi();
        bool traveling = NodeConfig::instance().isTraveling();
        float speedKmh = NodeConfig::instance().getSpeedKmh();

        if (NodeConfig::instance().hasGpsFix()) {
            snprintf(buf, sizeof(buf),
                "{\"type\":\"status\",\"version\":\"%s\",\"hardware\":\"Heltec V3\",\"node\":\"%s\",\"uptime\":%lu,\"heap\":%lu,\"ch\":%u,\"hop\":%s,\"pps\":%lu,\"total\":%lu,\"probes\":%lu,\"beacons\":%lu,\"deauths\":%lu,\"ble\":%d,\"batt_mv\":%lu,\"batt_pct\":%u,\"batt_state\":\"%s\",\"charging\":%s,\"batt_trained\":%s,\"batt_train_pct\":%u,\"batt_cycles\":%.2f,\"antenna_detected\":%s,\"tx_inhibited\":%s,\"ambient_rssi\":%d,\"traveling\":%s,\"speed_kmh\":%.1f,\"attached_dev\":\"%s\",\"following\":%s,\"on_wifi\":%s,\"has_gps\":true,\"lat\":%.6f,\"lon\":%.6f,\"acc\":%.1f}",
                BEACONFIX_FW_VERSION, nodeName, uptimeS, freeHeap, ch, hopping ? "true" : "false", pps, total, probes, beacons, deauths, bleClients,
                battMv, battPct, battState, charging ? "true" : "false",
                battTrained ? "true" : "false", battTrainPct, battCycles,
                hasAnt ? "true" : "false", txInhib ? "true" : "false", ambRssi,
                traveling ? "true" : "false", speedKmh,
                NodeConfig::instance().getAttachedDevice(),
                NodeConfig::instance().isAttached() ? "true" : "false", WiFi.status() == WL_CONNECTED ? "true" : "false",
                NodeConfig::instance().getLat(), NodeConfig::instance().getLon(), NodeConfig::instance().getAccM());
        } else {
            snprintf(buf, sizeof(buf),
                "{\"type\":\"status\",\"version\":\"%s\",\"hardware\":\"Heltec V3\",\"node\":\"%s\",\"uptime\":%lu,\"heap\":%lu,\"ch\":%u,\"hop\":%s,\"pps\":%lu,\"total\":%lu,\"probes\":%lu,\"beacons\":%lu,\"deauths\":%lu,\"ble\":%d,\"batt_mv\":%lu,\"batt_pct\":%u,\"batt_state\":\"%s\",\"charging\":%s,\"batt_trained\":%s,\"batt_train_pct\":%u,\"batt_cycles\":%.2f,\"antenna_detected\":%s,\"tx_inhibited\":%s,\"ambient_rssi\":%d,\"traveling\":%s,\"speed_kmh\":%.1f,\"attached_dev\":\"%s\",\"following\":%s,\"on_wifi\":%s,\"has_gps\":false}",
                BEACONFIX_FW_VERSION, nodeName, uptimeS, freeHeap, ch, hopping ? "true" : "false", pps, total, probes, beacons, deauths, bleClients,
                battMv, battPct, battState, charging ? "true" : "false",
                battTrained ? "true" : "false", battTrainPct, battCycles,
                hasAnt ? "true" : "false", txInhib ? "true" : "false", ambRssi,
                traveling ? "true" : "false", speedKmh,
                NodeConfig::instance().getAttachedDevice(),
                NodeConfig::instance().isAttached() ? "true" : "false", WiFi.status() == WL_CONNECTED ? "true" : "false");
        }
        broadcastJson(buf);
    }

    // Command replies (SPRINTF) arrive in fragments; put each finished line on the LAN as one datagram
    void udpReply(const char* s) {
        if (!m_udpEnabled || WiFi.status() != WL_CONNECTED) return;
        for (; *s; ++s) {
            if (*s == '\n' || m_replyLen >= sizeof(m_replyBuf) - 1) {
                m_replyBuf[m_replyLen] = 0;
                if (m_replyLen) broadcastUdp(m_replyBuf);
                m_replyLen = 0;
                if (*s == '\n') continue;
            }
            m_replyBuf[m_replyLen++] = *s;
        }
    }

    // Commands over WiFi on UDP 47825, as the desktop bridge sends them ("@NodeName cmd" or plain "cmd" for every
    // node). Only from the network the node joined as a station: the soft-AP is open, so anyone in range could
    // join it and reconfigure the node. Returns false when nothing is waiting; cmd is empty when a packet was dropped.
    bool popUdpCommand(String& cmd) {
        cmd = "";
        if (!m_udpEnabled || WiFi.status() != WL_CONNECTED) return false;
        if (!m_cmdOpen) m_cmdOpen = m_cmdUdp.begin(47825);
        if (!m_cmdOpen || m_cmdUdp.parsePacket() <= 0) return false;
        char buf[256];
        int n = m_cmdUdp.read((uint8_t*)buf, sizeof(buf) - 1);
        uint32_t from = m_cmdUdp.remoteIP(), ip = WiFi.localIP(), mask = WiFi.subnetMask();
        if (n <= 0 || (from & mask) != (ip & mask)) return true;
        buf[n] = 0;
        String line(buf);
        int nl = line.indexOf('\n');
        if (nl >= 0) line = line.substring(0, nl);
        line.trim();
        if (line.startsWith("@")) {
            int sp = line.indexOf(' ');
            if (sp < 0 || !line.substring(1, sp).equalsIgnoreCase(NodeConfig::instance().getName())) return true;
            line = line.substring(sp + 1);
            line.trim();
        }
        cmd = line;
        return true;
    }

private:
    Telemetry() : m_udpPort(47824), m_udpEnabled(false) {}
    uint16_t m_udpPort;
    bool m_udpEnabled;
    WiFiUDP m_udp;
    WiFiUDP m_cmdUdp;
    bool m_cmdOpen = false;

    static uint32_t fnv(const void* p, size_t n, uint32_t h = 2166136261u) {
        const uint8_t* b = (const uint8_t*)p;
        for (size_t i = 0; i < n; i++) { h ^= b[i]; h *= 16777619u; }
        return h ? h : 1;
    }

    struct BleSent { uint32_t key; uint32_t ms; };
    BleSent m_bleSent[128] = {};
    bool bleDue(uint32_t key, uint32_t everyMs) {
        if (!BleScanner::instance().isConnected()) return false;
        const uint32_t now = millis();
        BleSent* slot = &m_bleSent[0];
        for (auto& e : m_bleSent) {
            if (e.key == key) { if (now - e.ms < everyMs) return false; slot = &e; break; }
            if (now - e.ms > now - slot->ms) slot = &e;   // else the oldest (an empty slot counts as oldest)
        }
        slot->key = key;
        slot->ms = now;
        return true;
    }

    struct BeaconSeen { uint8_t mac[6]; uint32_t ms; int8_t rssi; bool used; };
    BeaconSeen m_beaconSeen[48] = {};

    bool beaconDue(const DetectedFrame& f) {
        const uint32_t now = millis();
        BeaconSeen* slot = nullptr;
        for (auto& b : m_beaconSeen) {
            if (b.used && memcmp(b.mac, f.mac, 6) == 0) { slot = &b; break; }
        }
        if (slot) {
            const uint32_t every = storingForPhone() ? 60000 : 3000;   // flash is small; once a minute per AP
            if (now - slot->ms < every && abs(f.rssi - slot->rssi) < 8) return false;
        } else {
            slot = &m_beaconSeen[0];
            for (auto& b : m_beaconSeen) {
                if (!b.used) { slot = &b; break; }
                if (b.ms - slot->ms > 0x80000000u) slot = &b;   // oldest, wrap-safe
            }
            memcpy(slot->mac, f.mac, 6);
            slot->used = true;
        }
        slot->ms = now;
        slot->rssi = f.rssi;
        return true;
    }
    char m_replyBuf[768];
    size_t m_replyLen = 0;
};
