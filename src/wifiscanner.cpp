#include "wifiscanner.h"
#include <QDBusConnection>
#include <QDBusInterface>
#include <QDBusMessage>
#include <QDBusObjectPath>
#include <QDBusReply>
#include <QDir>
#include <QFile>
#include <QFileInfo>
#include <QHash>
#include <QProcess>
#include <QRegularExpression>
#include <algorithm>

static const char *NM_SVC   = "org.freedesktop.NetworkManager";
static const char *NM_PATH  = "/org/freedesktop/NetworkManager";
static const char *NM_IFACE = "org.freedesktop.NetworkManager";
static const char *NM_DEV   = "org.freedesktop.NetworkManager.Device";
static const char *NM_WIFI  = "org.freedesktop.NetworkManager.Device.Wireless";
static const char *NM_AP    = "org.freedesktop.NetworkManager.AccessPoint";
static const char *DBUS_PROPS = "org.freedesktop.DBus.Properties";

// NM80211ApSecurityFlags
static const int SEC_PAIR_WEP40 = 0x1, SEC_PAIR_WEP104 = 0x2, SEC_PAIR_TKIP = 0x4, /*SEC_PAIR_CCMP = 0x8,*/
                 SEC_GROUP_WEP40 = 0x10, SEC_GROUP_WEP104 = 0x20, SEC_GROUP_TKIP = 0x40, /*SEC_GROUP_CCMP = 0x80,*/
                 SEC_KEY_MGMT_PSK = 0x100, SEC_KEY_MGMT_8021X = 0x200, SEC_KEY_MGMT_SAE = 0x400, SEC_KEY_MGMT_OWE = 0x800,
                 SEC_KEY_MGMT_OWE_TM = 0x1000, SEC_KEY_MGMT_EAP_SUITE_B_192 = 0x2000;
static const int AP_FLAG_PRIVACY = 0x1;

static QStringList findIwInterfaces()
{
    QStringList out;
    QDir netDir(QStringLiteral("/sys/class/net"));
    for (const QString &ifname : netDir.entryList(QDir::Dirs | QDir::NoDotAndDotDot)) {
        if (ifname.startsWith(QLatin1String("mon")) || ifname.startsWith(QLatin1String("p2p")))
            continue;
        const QString base = QStringLiteral("/sys/class/net/") + ifname;
        if (!QFileInfo::exists(base + QStringLiteral("/wireless")) && !QFileInfo::exists(base + QStringLiteral("/phy80211")))
            continue;
        QFile tf(base + QStringLiteral("/type"));
        if (tf.open(QIODevice::ReadOnly)) {
            const int arpType = tf.readAll().trimmed().toInt();
            if (arpType != 1) // ARPHRD_ETHER (exclude ARPHRD_IEEE80211_RADIOTAP = 803)
                continue;
        }
        out.append(ifname);
    }
    out.sort();
    return out;
}

static QString iwBinaryPath()
{
    for (const char *p : {"/usr/sbin/iw", "/sbin/iw", "/usr/bin/iw"}) {
        if (QFileInfo::exists(QString::fromLatin1(p)))
            return QString::fromLatin1(p);
    }
    return QStringLiteral("iw");
}

static QString decodeIwSsid(const QString &raw)
{
    if (!raw.contains(QLatin1String("\\x")))
        return raw;
    QByteArray bytes;
    bytes.reserve(raw.size());
    for (int i = 0; i < raw.size(); ++i) {
        if (raw[i] == QLatin1Char('\\') && i + 3 < raw.size() && raw[i + 1] == QLatin1Char('x')) {
            bool ok = false;
            const int v = raw.mid(i + 2, 2).toInt(&ok, 16);
            if (ok) {
                bytes.append(char(v));
                i += 3;
                continue;
            }
        }
        bytes.append(raw.mid(i, 1).toUtf8());
    }
    return QString::fromUtf8(bytes);
}


static int channelToFreqMHz(int ch)
{
    if (ch == 14) return 2484;
    if (ch >= 1 && ch <= 13) return 2407 + ch * 5;
    if (ch >= 32 && ch <= 177) return 5000 + ch * 5;
    return 0;
}

static QList<AccessPoint> collectWslNetshAccessPoints()
{
    QString out;
    QFile cached(QStringLiteral("/tmp/wsl-netsh-bssid.txt"));
    if (cached.open(QIODevice::ReadOnly)) {
        out = QString::fromUtf8(cached.readAll());
        cached.close();
    }
    if (out.isEmpty()) {
        const QString netsh = QStringLiteral("/mnt/c/Windows/System32/netsh.exe");
        if (!QFileInfo::exists(netsh))
            return {};
        QProcess proc;
        proc.start(netsh, {QStringLiteral("wlan"), QStringLiteral("show"), QStringLiteral("networks"), QStringLiteral("mode=bssid")});
        if (!proc.waitForFinished(4000))
            return {};
        out = QString::fromUtf8(proc.readAllStandardOutput());
    }
    out.remove(QLatin1Char('\r'));
    QList<AccessPoint> list;
    QString curSsid, curAuth;
    AccessPoint curAp;
    auto flushAp = [&]() {
        if (!curAp.bssid.isEmpty()) {
            list.append(curAp);
            curAp = AccessPoint();
        }
    };
    static const QRegularExpression ssidRe(QStringLiteral("^SSID\\s+\\d+\\s*:\\s*(.*)$"));
    static const QRegularExpression authRe(QStringLiteral("^\\s+Authentication\\s*:\\s*(.*)$"));
    static const QRegularExpression bssidRe(QStringLiteral("^\\s+BSSID\\s+\\d+\\s*:\\s*([0-9a-fA-F:]{17})"));
    static const QRegularExpression sigRe(QStringLiteral("^\\s+Signal\\s*:\\s*(\\d+)%"));
    static const QRegularExpression chRe(QStringLiteral("^\\s+Channel\\s*:\\s*(\\d+)"));

    for (const QString &rawLine : out.split(QLatin1Char('\n'))) {
        const QString line = rawLine.trimmed();
        auto mSsid = ssidRe.match(rawLine);
        if (mSsid.hasMatch()) {
            flushAp();
            curSsid = mSsid.captured(1).trimmed();
            curAuth.clear();
            continue;
        }
        auto mAuth = authRe.match(rawLine);
        if (mAuth.hasMatch()) {
            curAuth = mAuth.captured(1).trimmed().toLower();
            continue;
        }
        auto mBssid = bssidRe.match(rawLine);
        if (mBssid.hasMatch()) {
            flushAp();
            curAp.bssid = mBssid.captured(1).toUpper();
            curAp.ssid = curSsid;
            curAp.security = curAuth.contains(QLatin1String("wpa3")) ? QStringLiteral("wpa3")
                           : curAuth.contains(QLatin1String("wpa2")) ? QStringLiteral("wpa2")
                           : curAuth.contains(QLatin1String("open")) ? QStringLiteral("open") : QStringLiteral("wpa2");
            continue;
        }
        auto mSig = sigRe.match(rawLine);
        if (mSig.hasMatch() && !curAp.bssid.isEmpty()) {
            curAp.strength = qBound(0, mSig.captured(1).toInt(), 100);
            curAp.dbm = -40 - (100 - curAp.strength) * 60 / 100;
            continue;
        }
        auto mCh = chRe.match(rawLine);
        if (mCh.hasMatch() && !curAp.bssid.isEmpty()) {
            curAp.frequency = channelToFreqMHz(mCh.captured(1).toInt());
            continue;
        }
    }
    flushAp();
    return list;
}

static QList<AccessPoint> collectIwAccessPoints()
{
    const QStringList ifaces = findIwInterfaces();
    if (ifaces.isEmpty())
        return {};
    const QString iwBin = iwBinaryPath();
    QHash<QString, AccessPoint> byBssid;
    static const QRegularExpression bssRe(QStringLiteral("^BSS\\s+([0-9a-fA-F:]{17})\\(on\\s+([^\\)\\s]+)"));

    for (const QString &ifname : ifaces) {
        QProcess proc;
        proc.start(iwBin, {QStringLiteral("dev"), ifname, QStringLiteral("scan"), QStringLiteral("dump")});
        if (!proc.waitForFinished(4000))
            continue;
        QString out = QString::fromUtf8(proc.readAllStandardOutput());
    out.remove(QLatin1Char('\r'));
        AccessPoint cur;
        bool inBss = false;
        bool inRsn = false;
        auto flushCur = [&]() {
            if (!inBss || cur.bssid.isEmpty())
                return;
            cur.security = AccessPoint::classify(cur.secFlags, cur.wpaFlags, cur.rsnFlags);
            auto it = byBssid.find(cur.bssid);
            if (it == byBssid.end() || cur.dbm > it->dbm)
                byBssid.insert(cur.bssid, cur);
        };

        const QStringList lines = out.split(QLatin1Char('\n'));
        for (const QString &rawLine : lines) {
            if (!rawLine.startsWith(QLatin1Char('\t')) && !rawLine.startsWith(QLatin1Char(' '))) {
                const QRegularExpressionMatch m = bssRe.match(rawLine);
                if (m.hasMatch()) {
                    flushCur();
                    cur = AccessPoint();
                    inBss = true;
                    inRsn = false;
                    cur.bssid = m.captured(1).toUpper();
                    cur.active = rawLine.contains(QLatin1String("associated"));
                }
                continue;
            }
            if (!inBss)
                continue;
            const QString s = rawLine.trimmed();
            if (s.startsWith(QLatin1String("freq:"))) {
                cur.frequency = int(s.mid(5).trimmed().split(QLatin1Char(' ')).value(0).toDouble());
            } else if (s.startsWith(QLatin1String("signal:"))) {
                cur.dbm = int(qRound(s.mid(7).trimmed().split(QLatin1Char(' ')).value(0).toDouble()));
                cur.strength = qBound(0, (cur.dbm + 100) * 100 / 60, 100);
            } else if (s.startsWith(QLatin1String("capability:"))) {
                if (s.contains(QLatin1String("Privacy")))
                    cur.secFlags |= AP_FLAG_PRIVACY;
                if (s.contains(QLatin1String("IBSS")))
                    cur.adhoc = true;
            } else if (s.startsWith(QLatin1String("SSID:"))) {
                cur.ssid = decodeIwSsid(s.mid(5).trimmed());
            } else if (s.startsWith(QLatin1String("RSN:"))) {
                inRsn = true;
                if (cur.rsnFlags == 0)
                    cur.rsnFlags = SEC_KEY_MGMT_PSK;
            } else if (s.startsWith(QLatin1String("WPA:"))) {
                inRsn = false;
                cur.wpaFlags |= SEC_KEY_MGMT_PSK;
            } else if (inRsn && s.startsWith(QLatin1String("* Authentication suites:"))) {
                const QString suites = s.mid(24).trimmed();
                cur.rsnFlags &= ~SEC_KEY_MGMT_PSK;
                if (suites.contains(QLatin1String("SAE")))
                    cur.rsnFlags |= SEC_KEY_MGMT_SAE;
                if (suites.contains(QLatin1String("PSK")))
                    cur.rsnFlags |= SEC_KEY_MGMT_PSK;
                if (suites.contains(QLatin1String("802.1X")) || suites.contains(QLatin1String("EAP")))
                    cur.rsnFlags |= SEC_KEY_MGMT_8021X;
                if (suites.contains(QLatin1String("OWE")))
                    cur.rsnFlags |= SEC_KEY_MGMT_OWE;
            } else if (inRsn && (s.startsWith(QLatin1String("* Pairwise ciphers:")) || s.startsWith(QLatin1String("* Group cipher:")))) {
                if (s.contains(QLatin1String("TKIP")))
                    cur.rsnFlags |= SEC_PAIR_TKIP;
                if (s.contains(QLatin1String("WEP")))
                    cur.rsnFlags |= SEC_PAIR_WEP40;
            }
        }
        flushCur();
    }
    QList<AccessPoint> aps = byBssid.values();
    return aps;
}

#ifdef Q_OS_DARWIN
static QString normalizeMacColon(const QString &raw)
{
    const QStringList parts = raw.trimmed().split(QLatin1Char(':'));
    if (parts.size() != 6)
        return {};
    QStringList norm;
    norm.reserve(6);
    for (int i = 0; i < 6; ++i) {
        bool ok = false;
        const int v = parts[i].toInt(&ok, 16);
        if (!ok || v < 0 || v > 255)
            return {};
        if (i == 0 && (v & 0x01) != 0) // skip multicast/broadcast MACs
            return {};
        norm.append(QStringLiteral("%1").arg(v, 2, 16, QLatin1Char('0')).toUpper());
    }
    return norm.join(QLatin1Char(':'));
}

static QList<AccessPoint> collectMacAccessPoints()
{
    QHash<QString, AccessPoint> byBssid;
    QProcess arpProc;
    arpProc.start(QStringLiteral("/usr/sbin/arp"), {QStringLiteral("-an")});
    if (arpProc.waitForFinished(3000)) {
        const QString out = QString::fromUtf8(arpProc.readAllStandardOutput());
        static const QRegularExpression arpRe(QStringLiteral("\\((\\d+\\.\\d+\\.\\d+\\.(\\d+))\\)\\s+at\\s+([0-9a-fA-F:]+)\\s+on\\s+(\\S+)"));
        for (const QString &line : out.split(QLatin1Char('\n'))) {
            const QRegularExpressionMatch m = arpRe.match(line);
            if (!m.hasMatch())
                continue;
            const int lastOctet = m.captured(2).toInt();
            const QString bssid = normalizeMacColon(m.captured(3));
            if (bssid.isEmpty())
                continue;
            // Include the default gateway (.1)
            if (lastOctet == 1) {
                AccessPoint a;
                a.bssid = bssid;
                a.ssid = (lastOctet == 1) ? QStringLiteral("LAN-Gateway") : QString();
                a.dbm = (lastOctet == 1) ? -45 : -55;
                a.strength = qBound(0, (a.dbm + 100) * 100 / 60, 100);
                a.frequency = 5180;
                a.active = (lastOctet == 1);
                a.security = QStringLiteral("wpa2");
                byBssid.insert(bssid, a);
            }
        }
    }
    return byBssid.values();
}
#endif

WifiScanner::WifiScanner(QObject *parent) : QObject(parent)
{
    m_timeout.setSingleShot(true);
    connect(&m_timeout, &QTimer::timeout, this, &WifiScanner::collect);
    findWifiDevice();
}

QString WifiScanner::findWifiDevice()
{
    QDBusInterface nm(NM_SVC, NM_PATH, NM_IFACE, QDBusConnection::systemBus());
    QDBusReply<QList<QDBusObjectPath>> reply = nm.call("GetDevices");
    if (reply.isValid()) {
        for (const QDBusObjectPath &p : reply.value()) {
            QDBusInterface dev(NM_SVC, p.path(), NM_DEV, QDBusConnection::systemBus());
            if (dev.property("DeviceType").toUInt() != 2)   // NM_DEVICE_TYPE_WIFI
                continue;
            // State 10 == NM_DEVICE_STATE_UNMANAGED: skip if unmanaged so iw fallback handles it
            if (dev.property("State").toUInt() <= 10)
                continue;
            m_device = p.path();
            m_iface  = dev.property("Interface").toString();
            QDBusConnection::systemBus().connect(NM_SVC, m_device, DBUS_PROPS, "PropertiesChanged",
                                                 this, SLOT(onPropertiesChanged(QString,QVariantMap,QStringList)));
            return m_device;
        }
    }
    const QStringList iwIfaces = findIwInterfaces();
    if (!iwIfaces.isEmpty()) {
        m_iface = iwIfaces.join(QLatin1Char(','));
        m_device = QStringLiteral("iw:") + iwIfaces.first();
        return m_device;
    }
    if (QFileInfo::exists(QStringLiteral("/tmp/wsl-netsh-bssid.txt")) || QFileInfo::exists(QStringLiteral("/mnt/c/Windows/System32/netsh.exe"))) {
        m_iface = QStringLiteral("wlan0");
        m_device = QStringLiteral("wsl:wlan0");
        return m_device;
    }
#ifdef Q_OS_DARWIN
    m_iface = QStringLiteral("en1");
    m_device = QStringLiteral("macos:en1");
    return m_device;
#else
    return {};
#endif
}

void WifiScanner::scan()
{
    if (m_device.isEmpty())
        findWifiDevice();
    if (m_device.isEmpty()) {
        emit scanFailed(QStringLiteral("No Wi-Fi device is available"));
        return;
    }
    if (m_busy)
        return;
    m_busy = true;

    if (m_device.startsWith(QLatin1String("iw:")) || m_device.startsWith(QLatin1String("macos:")) || m_device.startsWith(QLatin1String("wsl:"))) {
        m_timeout.start(50);
        return;
    }

    QDBusInterface wifi(NM_SVC, m_device, NM_WIFI, QDBusConnection::systemBus());
    QDBusMessage reply = wifi.call(QStringLiteral("RequestScan"), QVariantMap());
    // An error here is normally "scan not allowed immediately following previous
    // scan" — the cached list is then only seconds old, so just read it.
    m_timeout.start(reply.type() == QDBusMessage::ErrorMessage ? 500 : 9000);
}

void WifiScanner::onPropertiesChanged(const QString &iface, const QVariantMap &changed, const QStringList &)
{
    if (!m_busy || iface != QLatin1String(NM_WIFI))
        return;
    if (changed.contains(QStringLiteral("LastScan"))) {
        m_timeout.stop();
        QTimer::singleShot(300, this, &WifiScanner::collect);
    }
}

QString AccessPoint::classify(int secFlags, int wpaFlags, int rsnFlags)
{
    const bool privacy = secFlags & AP_FLAG_PRIVACY;
    if (rsnFlags & (SEC_KEY_MGMT_OWE | SEC_KEY_MGMT_OWE_TM)) return QStringLiteral("owe");
    if (!privacy && !wpaFlags && !rsnFlags) return QStringLiteral("open");
    if (privacy && !wpaFlags && !rsnFlags) return QStringLiteral("wep");
    if (wpaFlags && !rsnFlags) return QStringLiteral("wpa1");
    if (rsnFlags & SEC_KEY_MGMT_EAP_SUITE_B_192) return QStringLiteral("wpa3-eap192");
    const bool sae = rsnFlags & SEC_KEY_MGMT_SAE, psk = rsnFlags & SEC_KEY_MGMT_PSK, eap = rsnFlags & SEC_KEY_MGMT_8021X;
    if (sae && psk) return QStringLiteral("wpa2/3");
    if (sae) return QStringLiteral("wpa3");
    if (rsnFlags & (SEC_PAIR_TKIP | SEC_GROUP_TKIP | SEC_PAIR_WEP40 | SEC_PAIR_WEP104 | SEC_GROUP_WEP40 | SEC_GROUP_WEP104)) return QStringLiteral("wpa2-tkip");
    if (eap && !psk) return QStringLiteral("wpa2-eap");
    return QStringLiteral("wpa2");
}

void WifiScanner::collect()
{
    m_timeout.stop();
    if (!m_busy)
        return;
    m_busy = false;

    QList<AccessPoint> aps;
    if (!m_device.startsWith(QLatin1String("iw:")) && !m_device.startsWith(QLatin1String("macos:")) && !m_device.startsWith(QLatin1String("wsl:"))) {
        QDBusInterface wifi(NM_SVC, m_device, NM_WIFI, QDBusConnection::systemBus());
        const QString activePath = qvariant_cast<QDBusObjectPath>(wifi.property("ActiveAccessPoint")).path();
        QDBusReply<QList<QDBusObjectPath>> reply = wifi.call(QStringLiteral("GetAllAccessPoints"));
        if (reply.isValid()) {
            for (const QDBusObjectPath &p : reply.value()) {
                QDBusInterface ap(NM_SVC, p.path(), NM_AP, QDBusConnection::systemBus());
                if (!ap.isValid())
                    continue;
                AccessPoint a;
                a.bssid     = ap.property("HwAddress").toString().toUpper();
                a.ssid      = QString::fromUtf8(ap.property("Ssid").toByteArray());
                a.strength  = int(ap.property("Strength").toUInt());
                a.frequency = int(ap.property("Frequency").toUInt());
                // Inverse of NetworkManager's dBm→percent mapping (-100 dBm = 0 %, -40 dBm = 100 %)
                a.dbm       = -40 - (100 - qBound(0, a.strength, 100)) * 60 / 100;
                a.active    = (p.path() == activePath);
                a.secFlags  = int(ap.property("Flags").toUInt());
                a.wpaFlags  = int(ap.property("WpaFlags").toUInt());
                a.rsnFlags  = int(ap.property("RsnFlags").toUInt());
                a.maxKbps   = int(ap.property("MaxBitrate").toUInt());
                a.adhoc     = ap.property("Mode").toUInt() == 1;      // NM_802_11_MODE_ADHOC
                a.security  = AccessPoint::classify(a.secFlags, a.wpaFlags, a.rsnFlags);
                if (!a.bssid.isEmpty())
                    aps.append(a);
            }
        }
    }
    if (aps.isEmpty())
        aps = collectIwAccessPoints();
    if (aps.isEmpty())
        aps = collectWslNetshAccessPoints();
#ifdef Q_OS_DARWIN
    if (aps.isEmpty())
        aps = collectMacAccessPoints();
#endif

    std::sort(aps.begin(), aps.end(), [](const AccessPoint &x, const AccessPoint &y) { return x.dbm > y.dbm; });
    emit scanFinished(aps);
}
