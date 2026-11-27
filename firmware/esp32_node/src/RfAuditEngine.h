#pragma once
#include <Arduino.h>
#include <WiFi.h>
#include <math.h>
#include "NodeConfig.h"

// ── Security & Cipher Flags ──────────────────────────────────────────────────
enum RfSecurityMode : uint8_t {
    RF_SEC_OPEN      = 0,
    RF_SEC_WEP       = 1,
    RF_SEC_WPA1      = 2,
    RF_SEC_WPA2      = 3,
    RF_SEC_WPA2_WPA3 = 4,
    RF_SEC_WPA3      = 5,
    RF_SEC_EAP       = 6
};

struct SignalQualityMetrics {
    float filteredDbm;
    float stabilityScore;   // 0..100
    float snrDb;
    float distanceM;
    const char* rating;     // "excellent", "good", "fair", "poor"
};

struct ApAuditRecord {
    bool used;
    uint8_t bssid[6];
    char ssid[33];
    uint8_t channel;
    uint16_t freqMhz;
    uint8_t security;       // RfSecurityMode
    uint8_t pmf;            // 0=off, 1=optional, 2=required
    uint8_t wps;            // 0=off, 1=unlocked, 2=locked
    uint8_t wpsPixieRisk;   // 0=none, 1=wps_pin_unlocked, 2=pixie_dust_vulnerable (CVE-2014-8361)
    uint16_t wpsConfigMethods;
    bool hasTkip;
    bool ft11r;
    uint8_t clientCount;
    int8_t rssiHistory[8];
    uint8_t rssiCount;
    uint8_t rssiHead;
    float rawScore;
    float smoothedScore;
    float highestScore;
    float lowestScore;
    uint8_t starRating;
    float stabilityScore;
    float snrDb;
    float filteredDbm;
    float distanceM;
    double weightedLat;
    double weightedLon;
    float weightSum;
    uint32_t lastSeenMs;
};

struct ClientAuditRecord {
    bool used;
    uint8_t mac[6];
    uint8_t apBssid[6];
    char probedSsid[33];
    int8_t rssi;
    uint8_t channel;
    uint16_t frameCount;
    float clientScore;
    uint8_t confidence;
    const char* deviceType;
    uint32_t lastSeenMs;
};

struct HandshakeAuditRecord {
    bool used;
    uint8_t bssid[6];
    uint8_t staMac[6];
    uint8_t channel;
    int8_t rssi;
    uint8_t msgMask;        // bit0=M1, bit1=M2, bit2=M3, bit3=M4
    bool hasKeyInfo;
    bool replayConsistent;
    bool hasNonce;
    bool hasPmkid;
    bool hasMic;
    uint64_t lastReplayCounter;
    uint8_t qualityScore;   // 0..100
    uint32_t lastSeenMs;
    bool emitted;
};

class RfAuditEngine {
public:
    static constexpr size_t MAX_APS = 32;
    static constexpr size_t MAX_CLIENTS = 32;
    static constexpr size_t MAX_HANDSHAKES = 16;

    static RfAuditEngine& instance() {
        static RfAuditEngine inst;
        return inst;
    }

    // ── Crockford Base32 Deterministic Serial Generator (Gattrose-NG serial.py) ──
    static void mintSerial(const char* prefix, const uint8_t* mac, char* out, size_t maxLen) {
        static const char B32[] = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
        uint32_t h = 2166136261u;
        for (int i = 0; i < 6; i++) {
            h ^= mac[i];
            h *= 16777619u;
        }
        char code[7];
        for (int i = 0; i < 6; i++) {
            code[i] = B32[(h >> (i * 5)) & 0x1F];
        }
        code[6] = '\0';
        snprintf(out, maxLen, "%s-%s", prefix, code);
    }

    static bool isRandomizedMac(const uint8_t* mac) {
        if (!mac) return false;
        return ((mac[0] & 0x02) != 0) && ((mac[0] & 0x01) == 0);
    }

    // ── Compact OUI Lookup & Heuristic Fingerprinter (Gattrose-NG mac_vendor.py) ──
    static const char* lookupVendor(const uint8_t* mac) {
        if (!mac) return "Unknown";
        uint32_t oui = ((uint32_t)mac[0] << 16) | ((uint32_t)mac[1] << 8) | mac[2];
        switch (oui) {
            case 0x784558: case 0x7483C2: case 0xF09FC2: case 0x245A4C:
            case 0x602232: case 0x70A741: case 0xE063DA: case 0xB4FBE4:
                return "Ubiquiti";
            case 0x001B63: case 0x00259C: case 0xCCF9E4:
                return "Cisco";
            case 0xD8C7C8: case 0x24DE9A:
                return "Aruba";
            case 0xA483E7: case 0xF01898: case 0xBC926B: case 0x3C22FB:
                return "Apple";
            case 0x3C5AB4: case 0xF4F5D8: case 0xD8EB46:
                return "Google";
            case 0x286C07: case 0x50EC50:
                return "Xiaomi";
            case 0x240AC4: case 0x30AEA4: case 0xECFA5C: case 0x94B97E:
                return "Espressif";
            case 0xB827EB: case 0xDCA632: case 0xE45F01:
                return "RaspberryPi";
            case 0x2CAA8E: case 0xD03F27:
                return "Wyze";
            case 0xB07FB9: case 0xA002DC: case 0x44650D:
                return "Amazon/Ring";
            case 0x5CAAFD: case 0x949F3E:
                return "Sonos";
            case 0xB0BE76: case 0x50C7BF: case 0x14CC20:
                return "TP-Link";
            case 0x04D4C4: case 0x2C56DC:
                return "ASUS";
            case 0x9C3DCF: case 0xA040A0:
                return "Netgear";
            case 0x0024A5:
                return "Buffalo";
            case 0x8C8CAA: case 0x4C1744:
                return "Intel";
            case 0x00E04C: case 0x00E061:
                return "Realtek";
            case 0x90D3CF: case 0x000C43:
                return "MediaTek";
            case 0x589671:
                return "Arris";
            case 0x70C94E: case 0xE865D4:
                return "FlockSafety";
            default:
                return isRandomizedMac(mac) ? "Randomized" : "Generic";
        }
    }

    static const char* fingerprintDevice(const uint8_t* mac, const char* ssid, bool isAp, uint8_t* outConf = nullptr) {
        const char* vendor = lookupVendor(mac);
        uint8_t conf = 55;
        const char* dtype = isAp ? "router" : "client";

        if (isAp) {
            if (strcmp(vendor, "Ubiquiti") == 0 || strcmp(vendor, "Cisco") == 0 || strcmp(vendor, "Aruba") == 0) {
                dtype = "enterprise_ap"; conf = 92;
            } else if (ssid && (strstr(ssid, "iPhone") || strstr(ssid, "Pixel") || strstr(ssid, "Galaxy"))) {
                dtype = "mobile_hotspot"; conf = 88;
            } else if (strcmp(vendor, "FlockSafety") == 0 || (ssid && strstr(ssid, "Flock"))) {
                dtype = "alpr_camera"; conf = 96;
            } else if (strcmp(vendor, "Espressif") == 0 || strcmp(vendor, "RaspberryPi") == 0) {
                dtype = "iot_node"; conf = 85;
            } else if (strcmp(vendor, "TP-Link") == 0 || strcmp(vendor, "ASUS") == 0 || strcmp(vendor, "Netgear") == 0) {
                dtype = "soho_router"; conf = 84;
            } else if (isRandomizedMac(mac)) {
                dtype = "softap_random"; conf = 72;
            }
        } else {
            if (strcmp(vendor, "Apple") == 0 || strcmp(vendor, "Google") == 0 || strcmp(vendor, "Xiaomi") == 0) {
                dtype = "smartphone"; conf = 85;
            } else if (strcmp(vendor, "Wyze") == 0 || strcmp(vendor, "Amazon/Ring") == 0 || strcmp(vendor, "FlockSafety") == 0) {
                dtype = "camera_iot"; conf = 90;
            } else if (strcmp(vendor, "Sonos") == 0) {
                dtype = "speaker"; conf = 88;
            } else if (strcmp(vendor, "Espressif") == 0 || strcmp(vendor, "RaspberryPi") == 0) {
                dtype = "iot_device"; conf = 86;
            } else if (strcmp(vendor, "Intel") == 0) {
                dtype = "laptop_ workstation"; conf = 82;
            } else if (isRandomizedMac(mac)) {
                dtype = "mobile_random"; conf = 76;
            }
        }
        if (outConf) *outConf = conf;
        return dtype;
    }

    // ── Uplink Safety Guard (Gattrose-NG WirelessCardManager) ────────────────
    bool isProtectedUplink(const uint8_t* bssid) const {
        if (!bssid || WiFi.status() != WL_CONNECTED) return false;
        const uint8_t* upBssid = WiFi.BSSID();
        if (!upBssid) return false;
        return memcmp(bssid, upBssid, 6) == 0;
    }

    // ── DFT/FFT Signal Stability & Multipath Filter (Gattrose-NG TriangulationService) ──
    static void computeFftSignalQuality(const int8_t* samples, uint8_t count, uint16_t freqMhz, SignalQualityMetrics* out) {
        if (!out) return;
        if (!samples || count == 0) {
            out->filteredDbm = -85.0f;
            out->stabilityScore = 50.0f;
            out->snrDb = 10.0f;
            out->distanceM = 20.0f;
            out->rating = "fair";
            return;
        }
        float sum = 0.0f;
        for (uint8_t i = 0; i < count; i++) sum += (float)samples[i];
        float meanDbm = sum / (float)count;

        float hfRatio = 0.0f;
        float filteredLast = (float)samples[count - 1];
        if (count >= 3) {
            // Discrete Fourier Transform (DFT) across the RSSI window to isolate multipath fade noise
            float totalAcPower = 0.0f;
            float hfPower = 0.0f;
            uint8_t halfK = count / 2;
            for (uint8_t k = 1; k <= halfK; k++) {
                float re = 0.0f, im = 0.0f;
                for (uint8_t n = 0; n < count; n++) {
                    float angle = 2.0f * 3.14159265f * (float)k * (float)n / (float)count;
                    float centered = (float)samples[n] - meanDbm;
                    re += centered * cosf(angle);
                    im -= centered * sinf(angle);
                }
                float magSq = (re * re + im * im) / (float)(count * count);
                totalAcPower += magSq;
                if (k >= 2) hfPower += magSq;
            }
            hfRatio = (totalAcPower > 0.01f) ? (hfPower / totalAcPower) : 0.0f;
            // Reconstruct low-pass filtered latest sample (DC + k=1 slow drift)
            float re1 = 0.0f, im1 = 0.0f;
            for (uint8_t n = 0; n < count; n++) {
                float angle = 2.0f * 3.14159265f * (float)n / (float)count;
                float centered = (float)samples[n] - meanDbm;
                re1 += centered * cosf(angle);
                im1 -= centered * sinf(angle);
            }
            float lastAngle = 2.0f * 3.14159265f * (float)(count - 1) / (float)count;
            filteredLast = meanDbm + (2.0f / (float)count) * (re1 * cosf(lastAngle) - im1 * sinf(lastAngle));
        }

        float varSum = 0.0f;
        for (uint8_t i = 0; i < count; i++) {
            float d = (float)samples[i] - meanDbm;
            varSum += d * d;
        }
        float stdDb = sqrtf(varSum / (float)count);
        float stability = 100.0f - (stdDb * 6.5f) - (hfRatio * 28.0f);
        if (stability < 5.0f) stability = 5.0f;
        if (stability > 100.0f) stability = 100.0f;

        float snrDb = (filteredLast - (-95.0f)) - stdDb;
        if (snrDb < 0.0f) snrDb = 0.0f;

        // Frequency-aware Free-Space/Indoor Path Loss distance estimate
        float ref1m = (freqMhz >= 5000) ? -44.0f : -40.0f;
        float nExp  = (freqMhz >= 5000) ? 2.85f  : 2.70f;
        float distM = powf(10.0f, (ref1m - filteredLast) / (10.0f * nExp));
        if (distM < 0.5f) distM = 0.5f;
        if (distM > 300.0f) distM = 300.0f;

        out->filteredDbm = filteredLast;
        out->stabilityScore = stability;
        out->snrDb = snrDb;
        out->distanceM = distM;
        out->rating = (stability >= 82.0f) ? "excellent" : ((stability >= 65.0f) ? "good" : ((stability >= 45.0f) ? "fair" : "poor"));
    }

    // ── Gattrose-NG AttackScorer Formula (src/tools/attack_scoring.py) ───────
    static float computeApAttackScore(uint8_t security, uint8_t pmf, uint8_t wps, bool hasTkip,
                                      int8_t rssi, uint8_t clientCount, uint8_t channel, bool hiddenSsid,
                                      uint8_t wpsPixieRisk = 0) {
        float encScore = 50.0f;
        switch (security) {
            case RF_SEC_OPEN:      encScore = 95.0f; break;
            case RF_SEC_WEP:       encScore = 90.0f; break;
            case RF_SEC_WPA1:      encScore = 70.0f; break;
            case RF_SEC_WPA2:      encScore = 60.0f; break;
            case RF_SEC_WPA2_WPA3: encScore = 35.0f; break;
            case RF_SEC_WPA3:      encScore = 20.0f; break;
            case RF_SEC_EAP:       encScore = 40.0f; break;
        }
        float authScore = (security == RF_SEC_WPA3) ? 10.0f : ((security == RF_SEC_WPA2_WPA3) ? 17.0f : ((security == RF_SEC_EAP) ? 15.0f : 25.0f));
        float cipherPenalty = hasTkip ? 15.0f : 5.0f;
        float wpsBonus = (wps == 1) ? 40.0f : ((wps == 2) ? -20.0f : 0.0f);
        float pixieBonus = (wpsPixieRisk == 2) ? 12.0f : ((wpsPixieRisk == 1) ? 6.0f : 0.0f);

        // Exponential signal curve (-30 dBm -> 30, -90 dBm -> 0)
        float sigBonus = 0.0f;
        if (rssi >= -30) sigBonus = 30.0f;
        else if (rssi > -90) {
            float norm = ((float)rssi + 90.0f) / 60.0f;
            sigBonus = 30.0f * powf(norm, 1.5f);
        }

        float clientBonus = (clientCount == 0) ? -10.0f : (15.0f + (clientCount >= 5 ? 10.0f : clientCount * 2.0f));
        float pmfMod = (pmf == 2) ? -12.0f : ((pmf == 0) ? 8.0f : 0.0f);
        float chBonus = (channel >= 1 && channel <= 14) ? 5.0f : 3.0f;
        float hidPenalty = hiddenSsid ? -5.0f : 0.0f;

        float raw = encScore * 0.30f + authScore * 0.15f + cipherPenalty * 0.10f +
                    wpsBonus * 0.25f + pixieBonus + sigBonus * 0.15f + clientBonus * 0.15f +
                    chBonus * 0.05f + hidPenalty + pmfMod;
        if (raw < 0.0f) raw = 0.0f;
        if (raw > 100.0f) raw = 100.0f;
        return raw;
    }

    static uint8_t scoreToStars(float score) {
        if (score >= 85.0f) return 5;
        if (score >= 70.0f) return 4;
        if (score >= 50.0f) return 3;
        if (score >= 30.0f) return 2;
        if (score >= 15.0f) return 1;
        return 0;
    }

    static bool containsAsciiCaseInsensitive(const uint8_t* hay, uint16_t hayLen, const char* needle) {
        if (!hay || !needle || !needle[0]) return false;
        size_t nLen = strlen(needle);
        if (hayLen < nLen) return false;
        for (size_t i = 0; i + nLen <= hayLen; i++) {
            bool match = true;
            for (size_t j = 0; j < nLen; j++) {
                char a = (char)hay[i + j];
                char b = needle[j];
                if (a >= 'A' && a <= 'Z') a += 32;
                if (b >= 'A' && b <= 'Z') b += 32;
                if (a != b) { match = false; break; }
            }
            if (match) return true;
        }
        return false;
    }

    // ── Beacon IE Dissector (RSN 0x30, WPA/WPS 0xDD + Pixie Dust CVE-2014-8361, FT 0x36) ──
    ApAuditRecord* observeBeacon(const uint8_t* bssid, const char* ssid, int8_t rssi, uint8_t channel,
                                 const uint8_t* payload, int len) {
        if (!bssid) return nullptr;
        uint8_t sec = RF_SEC_OPEN;
        uint8_t pmf = 0;
        uint8_t wps = 0;
        uint8_t wpsPixieRisk = 0;
        uint16_t wpsConfigMethods = 0;
        bool hasTkip = false;
        bool ft11r = false;

        // Parse 802.11 Beacon fixed parameters (12 bytes at offset 24: timestamp[8], interval[2], capInfo[2])
        if (payload && len >= 36) {
            uint16_t capInfo = payload[34] | (payload[35] << 8);
            if (capInfo & 0x0010) sec = RF_SEC_WEP; // Privacy bit set

            bool hasWpa1 = false, hasRsn = false, hasPsk = false, hasSae = false, hasEap = false;
            const uint8_t* tags = payload + 36;
            int rem = len - 36;
            int idx = 0;
            while (rem >= 2) {
                uint8_t tNum = tags[idx];
                uint8_t tLen = tags[idx + 1];
                if (rem < 2 + tLen) break;
                const uint8_t* tVal = tags + idx + 2;

                if (tNum == 0x36) { // Mobility Domain (802.11r)
                    ft11r = true;
                } else if (tNum == 0x30 && tLen >= 8) { // RSN IE (WPA2 / WPA3)
                    hasRsn = true;
                    // Group cipher (4B at offset 2), Pairwise count (2B at offset 6)
                    int pos = 6;
                    if (pos + 2 <= tLen) {
                        uint16_t pwCnt = tVal[pos] | (tVal[pos + 1] << 8);
                        pos += 2;
                        for (uint16_t i = 0; i < pwCnt && pos + 4 <= tLen; i++, pos += 4) {
                            if (tVal[pos + 3] == 2) hasTkip = true;
                        }
                    }
                    if (pos + 2 <= tLen) {
                        uint16_t akmCnt = tVal[pos] | (tVal[pos + 1] << 8);
                        pos += 2;
                        for (uint16_t i = 0; i < akmCnt && pos + 4 <= tLen; i++, pos += 4) {
                            uint8_t akmType = tVal[pos + 3];
                            if (akmType == 1 || akmType == 5) hasEap = true;
                            else if (akmType == 2 || akmType == 4 || akmType == 6) hasPsk = true;
                            else if (akmType == 8 || akmType == 9) hasSae = true;
                            if (akmType == 3 || akmType == 4 || akmType == 9) ft11r = true;
                        }
                    }
                    if (pos + 2 <= tLen) {
                        uint16_t rsnCap = tVal[pos] | (tVal[pos + 1] << 8);
                        bool mfpr = (rsnCap & 0x0040) != 0;
                        bool mfpc = (rsnCap & 0x0080) != 0;
                        pmf = mfpr ? 2 : (mfpc ? 1 : 0);
                    }
                } else if (tNum == 0xDD && tLen >= 4) { // Vendor Specific
                    if (tVal[0] == 0x00 && tVal[1] == 0x50 && tVal[2] == 0xF2) {
                        if (tVal[3] == 0x01) {
                            hasWpa1 = true;
                        } else if (tVal[3] == 0x04) { // WPS IE (00:50:F2:04)
                            wps = 1; // unlocked unless AP Setup Locked attribute 0x1057 == 1
                            bool pixieChipset = false;
                            bool defaultSerial = false;
                            int wIdx = 4;
                            while (wIdx + 4 <= tLen) {
                                uint16_t attrType = (tVal[wIdx] << 8) | tVal[wIdx + 1];
                                uint16_t attrLen  = (tVal[wIdx + 2] << 8) | tVal[wIdx + 3];
                                wIdx += 4;
                                if (wIdx + attrLen > tLen) break;
                                const uint8_t* aVal = tVal + wIdx;
                                if (attrType == 0x1057 && attrLen >= 1 && aVal[0] == 0x01) {
                                    wps = 2; // WPS locked
                                } else if (attrType == 0x1008 && attrLen >= 2) {
                                    wpsConfigMethods = ((uint16_t)aVal[0] << 8) | aVal[1];
                                } else if (attrType == 0x1021 || attrType == 0x1023 || attrType == 0x1024 || attrType == 0x1011) {
                                    if (containsAsciiCaseInsensitive(aVal, attrLen, "realtek") ||
                                        containsAsciiCaseInsensitive(aVal, attrLen, "rtl8") ||
                                        containsAsciiCaseInsensitive(aVal, attrLen, "ecos") ||
                                        containsAsciiCaseInsensitive(aVal, attrLen, "ev-2009") ||
                                        containsAsciiCaseInsensitive(aVal, attrLen, "ralink") ||
                                        containsAsciiCaseInsensitive(aVal, attrLen, "mediatek") ||
                                        containsAsciiCaseInsensitive(aVal, attrLen, "mt69") ||
                                        containsAsciiCaseInsensitive(aVal, attrLen, "mt76") ||
                                        containsAsciiCaseInsensitive(aVal, attrLen, "broadcom") ||
                                        containsAsciiCaseInsensitive(aVal, attrLen, "arris")) {
                                        pixieChipset = true;
                                    }
                                } else if (attrType == 0x1042 && attrLen >= 5) {
                                    if (containsAsciiCaseInsensitive(aVal, attrLen, "12345") ||
                                        containsAsciiCaseInsensitive(aVal, attrLen, "000000")) {
                                        defaultSerial = true;
                                    }
                                }
                                wIdx += attrLen;
                            }
                            const char* ouiVendor = lookupVendor(bssid);
                            if (strcmp(ouiVendor, "Realtek") == 0 || strcmp(ouiVendor, "MediaTek") == 0 ||
                                strcmp(ouiVendor, "Buffalo") == 0 || strcmp(ouiVendor, "Arris") == 0) {
                                pixieChipset = true;
                            }
                            bool pinEnabled = (wpsConfigMethods & 0x610C) != 0; // Label/Display/Keypad bits
                            if (wps == 1) {
                                if (pixieChipset || defaultSerial) wpsPixieRisk = 2;
                                else if (pinEnabled) wpsPixieRisk = 1;
                            }
                        }
                    }
                }
                idx += 2 + tLen;
                rem -= (2 + tLen);
            }

            if (hasRsn) {
                if (hasSae && hasPsk) sec = RF_SEC_WPA2_WPA3;
                else if (hasSae)      sec = RF_SEC_WPA3;
                else if (hasEap)      sec = RF_SEC_EAP;
                else                  sec = RF_SEC_WPA2;
            } else if (hasWpa1) {
                sec = RF_SEC_WPA1;
            }
        }

        return upsertAp(bssid, ssid, rssi, channel, (channel > 14) ? (5000 + channel * 5) : (2407 + channel * 5),
                        sec, pmf, wps, hasTkip, ft11r, wpsPixieRisk, wpsConfigMethods);
    }

    ApAuditRecord* upsertAp(const uint8_t* bssid, const char* ssid, int8_t rssi, uint8_t channel, uint16_t freqMhz,
                            uint8_t sec, uint8_t pmf, uint8_t wps, bool hasTkip, bool ft11r,
                            uint8_t wpsPixieRisk = 0, uint16_t wpsConfigMethods = 0) {
        uint32_t now = millis();
        ApAuditRecord* slot = nullptr;
        for (size_t i = 0; i < MAX_APS; i++) {
            if (m_aps[i].used && memcmp(m_aps[i].bssid, bssid, 6) == 0) {
                slot = &m_aps[i];
                break;
            }
        }
        if (!slot) {
            slot = &m_aps[0];
            for (size_t i = 0; i < MAX_APS; i++) {
                if (!m_aps[i].used) { slot = &m_aps[i]; break; }
                if (now - m_aps[i].lastSeenMs > now - slot->lastSeenMs) slot = &m_aps[i];
            }
            memset(slot, 0, sizeof(ApAuditRecord));
            memcpy(slot->bssid, bssid, 6);
            slot->used = true;
            slot->lowestScore = 100.0f;
        }

        if (ssid && ssid[0]) {
            strncpy(slot->ssid, ssid, sizeof(slot->ssid) - 1);
            slot->ssid[sizeof(slot->ssid) - 1] = '\0';
        }
        slot->channel = channel;
        slot->freqMhz = freqMhz;
        slot->security = sec;
        slot->pmf = pmf;
        slot->wps = wps;
        slot->wpsPixieRisk = wpsPixieRisk;
        slot->wpsConfigMethods = wpsConfigMethods;
        slot->hasTkip = hasTkip;
        slot->ft11r = ft11r;
        slot->lastSeenMs = now;

        // Push RSSI sample into circular buffer
        slot->rssiHistory[slot->rssiHead] = rssi;
        slot->rssiHead = (slot->rssiHead + 1) % 8;
        if (slot->rssiCount < 8) slot->rssiCount++;

        // 5-sample moving average RSSI (Gattrose-NG AttackScoreManager)
        uint8_t nSmooth = (slot->rssiCount < 5) ? slot->rssiCount : 5;
        float sumRssi = 0.0f;
        for (uint8_t i = 0; i < nSmooth; i++) {
            uint8_t idx = (slot->rssiHead + 8 - 1 - i) % 8;
            sumRssi += (float)slot->rssiHistory[idx];
        }
        float avgRssi = sumRssi / (float)nSmooth;

        bool hidden = (slot->ssid[0] == '\0');
        slot->rawScore = computeApAttackScore(sec, pmf, wps, hasTkip, rssi, slot->clientCount, channel, hidden, wpsPixieRisk);
        slot->smoothedScore = computeApAttackScore(sec, pmf, wps, hasTkip, (int8_t)roundf(avgRssi), slot->clientCount, channel, hidden, wpsPixieRisk);
        if (slot->smoothedScore > slot->highestScore) slot->highestScore = slot->smoothedScore;
        if (slot->smoothedScore < slot->lowestScore)  slot->lowestScore  = slot->smoothedScore;
        slot->starRating = scoreToStars(slot->smoothedScore);

        // Compute DFT/FFT Signal Quality & Multipath metrics
        int8_t ordered[8];
        for (uint8_t i = 0; i < slot->rssiCount; i++) {
            uint8_t idx = (slot->rssiHead + 8 - slot->rssiCount + i) % 8;
            ordered[i] = slot->rssiHistory[idx];
        }
        SignalQualityMetrics sqm;
        computeFftSignalQuality(ordered, slot->rssiCount, freqMhz, &sqm);
        slot->stabilityScore = sqm.stabilityScore;
        slot->snrDb = sqm.snrDb;
        slot->filteredDbm = sqm.filteredDbm;
        slot->distanceM = sqm.distanceM;

        // Weighted Centroid GPS Trilateration (Gattrose-NG TriangulationService)
        if (NodeConfig::instance().hasGpsFix()) {
            float w = (1.0f / fmaxf(1.0f, sqm.distanceM)) * (sqm.stabilityScore / 100.0f);
            slot->weightedLat = (slot->weightedLat * slot->weightSum + NodeConfig::instance().getLat() * w) / (slot->weightSum + w);
            slot->weightedLon = (slot->weightedLon * slot->weightSum + NodeConfig::instance().getLon() * w) / (slot->weightSum + w);
            slot->weightSum += w;
        }
        return slot;
    }

    // ── Client Scorer & Probe Tracker (Gattrose-NG ClientScorer) ─────────────
    ClientAuditRecord* observeClient(const uint8_t* mac, const uint8_t* bssid, const char* probedSsid,
                                     int8_t rssi, uint8_t channel) {
        if (!mac) return nullptr;
        uint32_t now = millis();
        ClientAuditRecord* slot = nullptr;
        for (size_t i = 0; i < MAX_CLIENTS; i++) {
            if (m_clients[i].used && memcmp(m_clients[i].mac, mac, 6) == 0) {
                slot = &m_clients[i];
                break;
            }
        }
        if (!slot) {
            slot = &m_clients[0];
            for (size_t i = 0; i < MAX_CLIENTS; i++) {
                if (!m_clients[i].used) { slot = &m_clients[i]; break; }
                if (now - m_clients[i].lastSeenMs > now - slot->lastSeenMs) slot = &m_clients[i];
            }
            memset(slot, 0, sizeof(ClientAuditRecord));
            memcpy(slot->mac, mac, 6);
            slot->used = true;
        }

        if (bssid) memcpy(slot->apBssid, bssid, 6);
        if (probedSsid && probedSsid[0]) {
            strncpy(slot->probedSsid, probedSsid, sizeof(slot->probedSsid) - 1);
            slot->probedSsid[sizeof(slot->probedSsid) - 1] = '\0';
        }
        slot->rssi = rssi;
        slot->channel = channel;
        slot->frameCount++;
        slot->lastSeenMs = now;
        slot->deviceType = fingerprintDevice(mac, probedSsid, false, &slot->confidence);

        // Gattrose ClientScorer curve
        float typeScore = 70.0f;
        if (strcmp(slot->deviceType, "camera_iot") == 0 || strcmp(slot->deviceType, "iot_device") == 0) typeScore = 89.0f;
        else if (strcmp(slot->deviceType, "smartphone") == 0 || strcmp(slot->deviceType, "speaker") == 0) typeScore = 85.0f;
        else if (strcmp(slot->deviceType, "laptop_workstation") == 0) typeScore = 75.0f;

        float sigScore = 20.0f;
        if (rssi >= -50) sigScore = 100.0f;
        else if (rssi >= -65) sigScore = 85.0f;
        else if (rssi >= -75) sigScore = 60.0f;
        else if (rssi >= -85) sigScore = 35.0f;

        float actScore = (slot->frameCount > 20) ? 90.0f : ((slot->frameCount > 5) ? 65.0f : 40.0f);
        float probeBonus = (slot->probedSsid[0] != '\0') ? 75.0f : 40.0f;
        float randPenalty = isRandomizedMac(mac) ? 45.0f : 65.0f;

        slot->clientScore = typeScore * 0.25f + sigScore * 0.20f + actScore * 0.15f + probeBonus * 0.15f + randPenalty * 0.10f + 12.0f;
        if (slot->clientScore > 100.0f) slot->clientScore = 100.0f;
        return slot;
    }

    // ── Passive 802.11 Data / EAPOL 4-Way Handshake Dissector (Gattrose-NG HandshakeService) ──
    HandshakeAuditRecord* inspectDataFrame(const uint8_t* payload, int len, int8_t rssi, uint8_t channel) {
        if (!payload || len < 36) return nullptr;
        uint16_t fctl = payload[0] | (payload[1] << 8);
        uint8_t fType = (fctl >> 2) & 0x03;
        uint8_t fSub  = (fctl >> 4) & 0x0F;
        if (fType != 0x02) return nullptr; // Must be Data frame
        if (fSub & 0x04) return nullptr;   // Null data frame carries no payload

        bool toDs   = (fctl & 0x0100) != 0;
        bool fromDs = (fctl & 0x0200) != 0;
        int hdrLen = 24;
        if (toDs && fromDs) hdrLen = 30;
        if (fSub & 0x08) hdrLen += 2; // QoS Control
        if (fctl & 0x8000) hdrLen += 4; // HT Control
        if (len < hdrLen + 8) return nullptr;

        const uint8_t* addr1 = payload + 4;
        const uint8_t* addr2 = payload + 10;
        const uint8_t* addr3 = payload + 16;
        const uint8_t* bssid = fromDs ? addr2 : (toDs ? addr1 : addr3);
        const uint8_t* sta   = fromDs ? addr1 : addr2;

        // Increment active client count on matching AP
        for (size_t i = 0; i < MAX_APS; i++) {
            if (m_aps[i].used && memcmp(m_aps[i].bssid, bssid, 6) == 0) {
                if (m_aps[i].clientCount < 250) m_aps[i].clientCount++;
                break;
            }
        }

        // Check LLC/SNAP header for EAPOL (AA:AA:03:00:00:00:88:8E)
        const uint8_t* llc = payload + hdrLen;
        int rem = len - hdrLen;
        if (rem < 8 + 4) return nullptr;
        if (llc[0] != 0xAA || llc[1] != 0xAA || llc[2] != 0x03 ||
            llc[6] != 0x88 || llc[7] != 0x8E) {
            return nullptr;
        }

        const uint8_t* eapol = llc + 8;
        int eapolLen = rem - 8;
        // EAPOL Packet Type 3 = EAPOL-Key, minimum key descriptor is 95 bytes (or partial capture >= 49 bytes)
        if (eapol[1] != 0x03 || eapolLen < 49) return nullptr;
        uint8_t descType = eapol[4];
        if (descType != 0x02 && descType != 0xFE) return nullptr; // RSN or WPA1 Key Descriptor

        uint16_t keyInfo = ((uint16_t)eapol[5] << 8) | eapol[6];
        bool hasInstall = (keyInfo & 0x0040) != 0;
        bool hasAck     = (keyInfo & 0x0080) != 0;
        bool hasMicBit  = (keyInfo & 0x0100) != 0;
        bool hasSecure  = (keyInfo & 0x0200) != 0;

        uint64_t replayCnt = 0;
        for (int i = 0; i < 8; i++) {
            replayCnt = (replayCnt << 8) | eapol[9 + i];
        }

        bool nonceNonZero = false;
        for (int i = 0; i < 32 && (17 + i) < eapolLen; i++) {
            if (eapol[17 + i] != 0) { nonceNonZero = true; break; }
        }

        bool micNonZero = false;
        if (eapolLen >= 81 + 16) {
            for (int i = 0; i < 16; i++) {
                if (eapol[81 + i] != 0) { micNonZero = true; break; }
            }
        }

        uint16_t keyDataLen = 0;
        bool pmkidFound = false;
        if (eapolLen >= 99) {
            keyDataLen = ((uint16_t)eapol[97] << 8) | eapol[98];
            int maxKd = eapolLen - 99;
            if (keyDataLen > maxKd) keyDataLen = maxKd;
            const uint8_t* kd = eapol + 99;
            for (int i = 0; i + 20 <= (int)keyDataLen; i++) {
                if (kd[i] == 0xDD && kd[i + 1] >= 0x14 &&
                    kd[i + 2] == 0x00 && kd[i + 3] == 0x0F && kd[i + 4] == 0xAC && kd[i + 5] == 0x04) {
                    pmkidFound = true;
                    break;
                }
            }
        }

        // Classify EAPOL 4-Way Handshake Message M1..M4
        uint8_t msgBit = 0;
        if (hasAck && !hasMicBit) {
            msgBit = 0x01; // M1
        } else if (!hasAck && hasMicBit) {
            msgBit = (!hasSecure || keyDataLen > 0) ? 0x02 : 0x08; // M2 vs M4
        } else if (hasAck && hasMicBit && hasInstall) {
            msgBit = 0x04; // M3
        }

        uint32_t now = millis();
        HandshakeAuditRecord* hs = nullptr;
        for (size_t i = 0; i < MAX_HANDSHAKES; i++) {
            if (m_handshakes[i].used && memcmp(m_handshakes[i].bssid, bssid, 6) == 0) {
                hs = &m_handshakes[i];
                break;
            }
        }
        if (!hs) {
            hs = &m_handshakes[0];
            for (size_t i = 0; i < MAX_HANDSHAKES; i++) {
                if (!m_handshakes[i].used) { hs = &m_handshakes[i]; break; }
                if (now - m_handshakes[i].lastSeenMs > now - hs->lastSeenMs) hs = &m_handshakes[i];
            }
            memset(hs, 0, sizeof(HandshakeAuditRecord));
            memcpy(hs->bssid, bssid, 6);
            hs->used = true;
        }

        uint8_t prevMask = hs->msgMask;
        memcpy(hs->staMac, sta, 6);
        hs->channel = channel;
        hs->rssi = rssi;
        hs->msgMask |= msgBit;
        hs->hasKeyInfo = true;
        if (hs->lastReplayCounter == 0 || replayCnt >= hs->lastReplayCounter) {
            hs->replayConsistent = true;
        }
        hs->lastReplayCounter = replayCnt;
        if (nonceNonZero) hs->hasNonce = true;
        if (pmkidFound)   hs->hasPmkid = true;
        if (micNonZero)   hs->hasMic = true;
        hs->lastSeenMs = now;

        // Compute Gattrose-NG 0..100% Handshake Quality Score
        uint8_t msgCnt = 0;
        for (int b = 0; b < 4; b++) {
            if (hs->msgMask & (1 << b)) msgCnt++;
        }
        uint8_t qScore = 0;
        if (msgCnt >= 3) qScore += 40;
        else if ((hs->msgMask & 0x03) == 0x03) qScore += 25; // M1 + M2
        else if (hs->msgMask & 0x01) qScore += 15;           // M1 only

        if (hs->hasKeyInfo)       qScore += 15;
        if (hs->replayConsistent) qScore += 10;
        if (hs->hasNonce || hs->hasPmkid) qScore += 15;
        if (hs->hasMic)           qScore += 20;
        if (qScore > 100) qScore = 100;
        hs->qualityScore = qScore;

        if (hs->msgMask != prevMask) {
            hs->emitted = false;
        }
        m_totalEapolFrames++;
        return hs;
    }

    // ── BLE GATT Appearance & 16-bit Service UUID Decoder (Gattrose-NG BluetoothService) ──
    static const char* classifyBleGattDevice(uint16_t appearance, uint16_t serviceUuid16, const char* name) {
        if (serviceUuid16 == 0xFD6F) return "exposure_notif";
        if (serviceUuid16 == 0xFE9F) return "fast_pair";
        if (serviceUuid16 == 0xFEEC) return "tile";
        if (serviceUuid16 == 0xFD44) return "findmy";
        if (serviceUuid16 == 0x180D) return "heart_rate";
        if (serviceUuid16 == 0x1812) return "ble_hid";
        if (serviceUuid16 == 0x180F) return "ble_battery";

        uint16_t cat = appearance >> 6;
        if (cat == 1)  return "ble_phone";
        if (cat == 2)  return "ble_computer";
        if (cat == 3)  return "ble_watch";
        if (cat == 15) return "ble_hid";
        if (cat == 33) return "ble_audio";

        if (name && (strstr(name, "AirPods") || strstr(name, "Buds") || strstr(name, "Bose"))) return "ble_audio";
        if (name && (strstr(name, "Watch") || strstr(name, "Garmin") || strstr(name, "Fitbit"))) return "ble_watch";
        return nullptr;
    }

    // ── BW16 (RTL8720DN) Dual-Band 2.4/5 GHz UART Bridge Parser (Gattrose-NG BW16Service) ──
    bool ingestBw16ScanLine(const char* line) {
        if (!line) return false;
        // Format: BW16,SSID,BSSID,CHANNEL,RSSI,SEC
        if (strncmp(line, "BW16,", 5) != 0) return false;
        char buf[160];
        strncpy(buf, line + 5, sizeof(buf) - 1);
        buf[sizeof(buf) - 1] = '\0';

        char* savePtr = nullptr;
        char* ssid = strtok_r(buf, ",", &savePtr);
        char* bssidStr = strtok_r(nullptr, ",", &savePtr);
        char* chStr = strtok_r(nullptr, ",", &savePtr);
        char* rssiStr = strtok_r(nullptr, ",", &savePtr);
        char* secStr = strtok_r(nullptr, ",", &savePtr);
        if (!ssid || !bssidStr || !chStr || !rssiStr) return false;

        unsigned int m[6];
        if (sscanf(bssidStr, "%x:%x:%x:%x:%x:%x", &m[0], &m[1], &m[2], &m[3], &m[4], &m[5]) != 6) return false;
        uint8_t bssid[6];
        for (int i = 0; i < 6; i++) bssid[i] = (uint8_t)m[i];

        uint8_t ch = (uint8_t)atoi(chStr);
        int8_t rssi = (int8_t)atoi(rssiStr);
        uint16_t freq = (ch > 14) ? (5000 + ch * 5) : (2407 + ch * 5);
        uint8_t sec = RF_SEC_WPA2;
        if (secStr) {
            if (strstr(secStr, "WPA3")) sec = RF_SEC_WPA3;
            else if (strstr(secStr, "OPEN")) sec = RF_SEC_OPEN;
        }
        upsertAp(bssid, ssid, rssi, ch, freq, sec, (sec == RF_SEC_WPA3) ? 2 : 0, 0, false, false);
        m_bw16Active = true;
        m_bw16Frames++;
        return true;
    }

    const ApAuditRecord* findAp(const uint8_t* bssid) const {
        if (!bssid) return nullptr;
        for (size_t i = 0; i < MAX_APS; i++) {
            if (m_aps[i].used && memcmp(m_aps[i].bssid, bssid, 6) == 0) return &m_aps[i];
        }
        return nullptr;
    }

    const ClientAuditRecord* findClient(const uint8_t* mac) const {
        if (!mac) return nullptr;
        for (size_t i = 0; i < MAX_CLIENTS; i++) {
            if (m_clients[i].used && memcmp(m_clients[i].mac, mac, 6) == 0) return &m_clients[i];
        }
        return nullptr;
    }

    const ApAuditRecord* getApTable() const { return m_aps; }
    const ClientAuditRecord* getClientTable() const { return m_clients; }
    const HandshakeAuditRecord* getHandshakeTable() const { return m_handshakes; }
    uint32_t getTotalEapolFrames() const { return m_totalEapolFrames; }
    bool isBw16Active() const { return m_bw16Active; }
    uint32_t getBw16Frames() const { return m_bw16Frames; }

    static const char* securityToStr(uint8_t sec) {
        switch (sec) {
            case RF_SEC_OPEN:      return "OPEN";
            case RF_SEC_WEP:       return "WEP";
            case RF_SEC_WPA1:      return "WPA";
            case RF_SEC_WPA2:      return "WPA2";
            case RF_SEC_WPA2_WPA3: return "WPA2/WPA3";
            case RF_SEC_WPA3:      return "WPA3";
            case RF_SEC_EAP:       return "WPA2-EAP";
            default:               return "WPA2";
        }
    }

private:
    RfAuditEngine() : m_totalEapolFrames(0), m_bw16Active(false), m_bw16Frames(0) {
        memset(m_aps, 0, sizeof(m_aps));
        memset(m_clients, 0, sizeof(m_clients));
        memset(m_handshakes, 0, sizeof(m_handshakes));
    }

    ApAuditRecord m_aps[MAX_APS];
    ClientAuditRecord m_clients[MAX_CLIENTS];
    HandshakeAuditRecord m_handshakes[MAX_HANDSHAKES];
    volatile uint32_t m_totalEapolFrames;
    bool m_bw16Active;
    uint32_t m_bw16Frames;
};
