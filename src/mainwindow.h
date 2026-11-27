#pragma once
#include <QMainWindow>
#include <QJsonObject>
#include <QHash>
#include <QPointer>

class Locator;
class BeaconView;
class TileSource;
class QLabel;
class QTableWidget;
class QPushButton;
class QSpinBox;
class QCheckBox;
class QLineEdit;
class QPlainTextEdit;

class MainWindow : public QMainWindow {
    Q_OBJECT
public:
    explicit MainWindow(Locator *loc, TileSource *tiles, QWidget *parent = nullptr);
    BeaconView *map() const { return m_map; }

protected:
    void closeEvent(QCloseEvent *e) override;

private:
    QWidget *buildSettings();
    void refreshFix();
    void refreshAps();
    void refreshHistory();
    void refreshPois();
    void refreshTrip();
    void apContextMenu(const QPoint &pos);
    void showApDetails(const QString &bssid);   // the graded estimate of one AP: score components, flags, R95 …
    QWidget *buildTrip();
    QWidget *buildDevices();
    void refreshDevices();
    QWidget *buildIdentity();
    void refreshIdentity();
public:
    void showIdentity();
    void showEmergency();
    void showRfLab();
    void setActiveAuditorNode(const QString &nodeId, bool triggerRun = false);
    void setIdempotentLoopEnabled(bool enabled);
    void openClientDeliverable(bool pdf);
    void runRfAudit(bool passive = false, const QString &targetSsid = QString(), bool forcePsk = false);
    void showPlateEvent(const QString &uid);   // a notification's Details ("" = the Sightings tab)
    void selectTab(const QString &label);   // by its visible name, case-insensitive (docs snapshots)
    void showLink();                          // the "Link a device" dialog (QR + mDNS requests), raised if open
    void importHistoryDialog();               // Settings → Map database → Import…
private:

    Locator *m_loc;
    TileSource *m_tiles = nullptr;
    BeaconView *m_map;
    QPointer<class LinkDialog> m_linkDialog;
    QLabel *m_place, *m_coords, *m_meta, *m_status, *m_chip;
    QWidget *m_fixGraphic = nullptr;
    QPushButton *m_refresh;
    QTableWidget *m_aps, *m_history, *m_pois;
    QLineEdit *m_poiFilter;
    QLabel *m_poiNote;
    class QTabWidget *m_tabs;
    QSpinBox *m_interval, *m_threshold, *m_liveScan;
    QCheckBox *m_names;
    QCheckBox *m_starlink, *m_ip, *m_apple, *m_ignoreActive, *m_notifyStops, *m_notifyRegions, *m_notifyAch, *m_prefetch, *m_elev;
    QLineEdit *m_starlinkHost, *m_wigle;
    QPlainTextEdit *m_ignore, *m_home;
    QLabel *m_tripSummary, *m_tripPlaces, *m_tripRecords;
    QTableWidget *m_stops;
    class QListWidget *m_achList;
    // Devices (LAN API)
    QCheckBox *m_apiEnabled; QSpinBox *m_apiPort; QLabel *m_apiStatus; QPushButton *m_linkBtn;
    QTableWidget *m_pendingTable, *m_devTable, *m_knownTable; QPlainTextEdit *m_accessLog; class QTimer *m_devTimer; QCheckBox *m_knownOnly;
    QTableWidget *m_linkTable = nullptr;
    QWidget *m_devicesTab = nullptr;
    // Nodes (Mesh Network & Hardware Nodes)
    QWidget *m_nodesTab = nullptr;
    QWidget *m_nodesTopologyWidget = nullptr;
    QTableWidget *m_nodesTable = nullptr;
    QLabel *m_nodesStatusBanner = nullptr;
    QLabel *m_nodesSummaryLabel = nullptr;
    QPlainTextEdit *m_nodesEventLog = nullptr;
    QWidget *buildNodes();
    void refreshNodes();
    // RF Lab & Network Audits (Encrypted MapDb network_audits + active/passive tester)
    QWidget *m_rfLabTab = nullptr;
    QWidget *m_rfDashboardWidget = nullptr;
    QWidget *m_rfInspectorGauge = nullptr;
    QWidget *m_rfSpectrumWidget = nullptr;
    QLabel *m_rfSpectrumHeader = nullptr;
    QLabel *m_rfWorkflowLabel = nullptr;
    QLabel *m_rfLiveStatusBadge = nullptr;
    QPushButton *m_rfActiveAuditBtn = nullptr;
    QPushButton *m_rfPassiveAuditBtn = nullptr;
    QTableWidget *m_rfPipelineTable = nullptr;
    QPlainTextEdit *m_rfDeliverablePreview = nullptr;
    class QTimer *m_rfBusyTickTimer = nullptr;
    qint64 m_rfAuditStartMs = 0;
    bool m_rfAuditBusy = false;
    bool m_rfAuditPassiveMode = false;
    class QComboBox *m_rfNodeCombo = nullptr;
    QCheckBox *m_rfLoopCheck = nullptr;
    class QTimer *m_rfLoopTimer = nullptr;
    QTableWidget *m_rfLatestTable = nullptr;
    QTableWidget *m_rfLedgerTable = nullptr;
    QTableWidget *m_rfSpecTxTable = nullptr;
    QLineEdit *m_rfFilterEdit = nullptr;
    class QComboBox *m_rfFilterCombo = nullptr;
    QLabel *m_rfSummaryLabel = nullptr;
    QLabel *m_rfKpiNets = nullptr;
    QLabel *m_rfKpiScore = nullptr;
    QLabel *m_rfKpiSpec = nullptr;
    QLabel *m_rfKpiDb = nullptr;
    QLabel *m_rfInspector = nullptr;
    QLabel *m_rfAlertBanner = nullptr;
    QWidget *buildRfLab();
    void refreshRfLab();
    void applyRfLabFilter();
    void updateRfInspector(const QJsonObject &a);
    // System (OS integration)
    QCheckBox *m_osTz, *m_osGeo, *m_osNight, *m_osLocale; QLabel *m_osStatus;
    // Identity
    QWidget *m_identityTab = nullptr; QLabel *m_idSummary, *m_idQr; QPushButton *m_idCreate, *m_idImport, *m_idExport, *m_idLink, *m_idForget; QPlainTextEdit *m_idDetails;
    QTableWidget *m_peerTable = nullptr; QPushButton *m_peerLink = nullptr, *m_peerSync = nullptr, *m_peerScan = nullptr; QLabel *m_peerNote = nullptr;
    void refreshPeers();
    void linkWithPeer(const QJsonObject &peer);
    QLabel *m_emergency = nullptr;
    class SightingsView *m_sightings = nullptr;
};
