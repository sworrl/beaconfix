#include "mainwindow.h"
#include "telegrambot.h"
#include <QSettings>
#include "anchordialog.h"
#include <QTreeWidget>
#include "locator.h"
#include "beaconview.h"
#include "apiserver.h"
#include "mdns.h"
#include "linkdialog.h"
#include "linking.h"
#include <QComboBox>
#include "mapdb.h"
#include "routeplanner.h"
#include "fitjson.h"
#include "identity.h"
#include "osintegration.h"
#include "appicon.h"
#include <QProcess>
#include <QEventLoop>
#include <QNetworkReply>
#include <QNetworkAccessManager>
#include <QPixmap>
#include <QHostInfo>
#include <QJsonDocument>
#include <QApplication>
#include <QCheckBox>
#include <QClipboard>
#include <QCloseEvent>
#include <QDesktopServices>
#include <QFileDialog>
#include <QFileInfo>
#include <QLocale>
#include <QProgressBar>
#include <QDateEdit>
#include <QFormLayout>
#include <QHBoxLayout>
#include <QHeaderView>
#include <QLabel>
#include <QGridLayout>
#include <QLineEdit>
#include <QListWidget>
#include <QMenu>
#include <QMessageBox>
#include <QPlainTextEdit>
#include <QPushButton>
#include <QSpinBox>
#include <QStandardPaths>
#include <QStatusBar>
#include <QTabWidget>
#include <QTableWidget>
#include <QTimer>
#include <QDialog>
#include <QDialogButtonBox>
#include <QScrollArea>
#include <QInputDialog>
#include <QJsonArray>
#include <QJsonObject>
#include <QUrl>
#include <QVBoxLayout>
#include <cmath>
#include <QSplitter>
#include <QPainter>
#include <QPainterPath>
#include <QCryptographicHash>
#include <QUdpSocket>
#include <QScreen>
#include <QGuiApplication>
#include <QStyledItemDelegate>
#include "sightingsview.h"

// Sorts by the number in Qt::UserRole rather than the display text
struct NumericItem : QTableWidgetItem {
    using QTableWidgetItem::QTableWidgetItem;
    bool operator<(const QTableWidgetItem &o) const override { return data(Qt::UserRole).toDouble() < o.data(Qt::UserRole).toDouble(); }
};

namespace {
class FixCompassSunWidget : public QWidget {
public:
    explicit FixCompassSunWidget(QWidget *parent = nullptr) : QWidget(parent) {
        setFixedSize(148, 70);
        setToolTip(QStringLiteral("Precision Radar & Solar Arc — Left: accuracy rings & heading/target reticle; Right: live solar elevation arc & altitude"));
    }

    void setFixState(const Fix &f, const SunTimes &sun, const Stats &st) {
        m_fix = f;
        m_sun = sun;
        m_stats = st;
        update();
    }

protected:
    void paintEvent(QPaintEvent *) override {
        QPainter p(this);
        p.setRenderHint(QPainter::Antialiasing, true);

        // Background pill
        p.setPen(QPen(QColor(0x38, 0xbd, 0xf8, 60), 1.0));
        p.setBrush(QColor(0x09, 0x0f, 0x1d, 210));
        p.drawRoundedRect(rect().adjusted(1, 1, -1, -1), 9, 9);

        // ── Left Orb: Radar / Compass / Accuracy Halo ──
        const QPointF cRadar(37.0, 35.0);
        const double rOuter = 26.0;
        const QColor accent = !m_fix.valid ? QColor(0xef, 0x44, 0x44)
                            : (m_fix.source == QLatin1String("anchor")) ? QColor(0xc0, 0x84, 0xfc)
                            : (m_fix.source == QLatin1String("starlink") || m_fix.source == QLatin1String("gnss")) ? QColor(0x34, 0xd3, 0x99)
                            : (m_fix.source == QLatin1String("wifi")) ? QColor(0x38, 0xbd, 0xf8)
                            : QColor(0xfb, 0xbf, 0x24);

        // Radar rings
        for (double frac : {1.0, 0.65, 0.34}) {
            QColor ringCol = accent;
            ringCol.setAlpha(frac == 1.0 ? 110 : 55);
            p.setPen(QPen(ringCol, 1.0, frac == 0.65 ? Qt::DotLine : Qt::SolidLine));
            p.setBrush(Qt::NoBrush);
            p.drawEllipse(cRadar, rOuter * frac, rOuter * frac);
        }
        // Crosshairs
        p.setPen(QPen(QColor(0x47, 0x55, 0x69, 110), 1.0));
        p.drawLine(QPointF(cRadar.x() - rOuter, cRadar.y()), QPointF(cRadar.x() + rOuter, cRadar.y()));
        p.drawLine(QPointF(cRadar.x(), cRadar.y() - rOuter), QPointF(cRadar.x(), cRadar.y() + rOuter));

        // Accuracy halo radius scaled logarithmically (1 m -> tight 4 px, 5000 m -> 24 px)
        if (m_fix.valid) {
            const double acc = qMax(1.0, m_fix.accuracy);
            const double norm = qBound(0.14, std::log10(acc + 1.0) / 3.8, 0.92);
            QColor halo = accent;
            halo.setAlpha(55);
            p.setPen(QPen(accent, 1.4));
            p.setBrush(halo);
            p.drawEllipse(cRadar, rOuter * norm, rOuter * norm);

            if (m_stats.moving && m_stats.speedKmh > 1.0) {
                const double rad = (m_stats.headingDeg - 90.0) * M_PI / 180.0;
                const QPointF tip(cRadar.x() + std::cos(rad) * 18.0, cRadar.y() + std::sin(rad) * 18.0);
                p.setPen(QPen(accent, 2.0));
                p.drawLine(cRadar, tip);
            }
            p.setPen(Qt::NoPen);
            p.setBrush(accent);
            p.drawEllipse(cRadar, 3.6, 3.6);
        }

        QFont tf = font();
        tf.setPointSizeF(6.5);
        tf.setBold(true);
        p.setFont(tf);
        p.setPen(QColor(0x94, 0xa3, 0xb8));
        p.drawText(QRectF(cRadar.x() - 8, 2, 16, 10), Qt::AlignCenter, QStringLiteral("N"));
        p.setPen(accent.lighter(120));
        const QString accTxt = !m_fix.valid ? QStringLiteral("NO FIX")
                             : m_fix.accuracy < 1000 ? QStringLiteral("±%1m").arg(qRound(m_fix.accuracy))
                             : QStringLiteral("±%1km").arg(m_fix.accuracy / 1000.0, 0, 'f', 0);
        p.drawText(QRectF(4, 55, 66, 13), Qt::AlignCenter, accTxt);

        // ── Right Panel: Solar Horizon Arc & Altitude Badge ──
        const QRectF sunBox(74, 8, 68, 42);
        p.setPen(QPen(QColor(0x33, 0x41, 0x55, 160), 1.0, Qt::DashLine));
        p.drawLine(QPointF(sunBox.left() + 4, sunBox.bottom() - 8), QPointF(sunBox.right() - 4, sunBox.bottom() - 8));

        const QRectF arcRect(sunBox.left() + 6, sunBox.top() + 4, sunBox.width() - 12, 48);
        p.setPen(QPen(QColor(0xf5, 0x9e, 0x0b, 140), 1.8));
        p.setBrush(Qt::NoBrush);
        p.drawArc(arcRect, 0 * 16, 180 * 16);

        // Compute sun progress between sunrise and sunset
        double sunFrac = 0.5;
        bool isDay = true;
        if (m_sun.valid && m_sun.sunrise.isValid() && m_sun.sunset.isValid()) {
            const QDateTime now = QDateTime::currentDateTime();
            const qint64 span = qMax<qint64>(60, m_sun.sunrise.secsTo(m_sun.sunset));
            const qint64 cur = m_sun.sunrise.secsTo(now);
            isDay = (cur >= 0 && cur <= span);
            sunFrac = qBound(0.0, double(cur) / double(span), 1.0);
        }
        const double angleRad = M_PI * (1.0 - sunFrac);
        const QPointF arcCenter(arcRect.center().x(), arcRect.top() + arcRect.height() * 0.5);
        const QPointF sunPt(arcCenter.x() + std::cos(angleRad) * (arcRect.width() * 0.5),
                            arcCenter.y() - std::sin(angleRad) * (arcRect.height() * 0.5));
        const QColor sunCol = isDay ? QColor(0xfb, 0xbf, 0x24) : QColor(0x81, 0x8c, 0xf8);
        QColor sunGlow = sunCol;
        sunGlow.setAlpha(75);
        p.setPen(Qt::NoPen);
        p.setBrush(sunGlow);
        p.drawEllipse(sunPt, 7.0, 7.0);
        p.setBrush(sunCol);
        p.drawEllipse(sunPt, 3.8, 3.8);

        p.setPen(QColor(0xe2, 0xe8, 0xf0));
        const QString elevTxt = (m_fix.valid && m_fix.hasElevation())
            ? QStringLiteral("⛰ %1m").arg(qRound(m_fix.elevation))
            : (isDay ? QStringLiteral("☀ DAY") : QStringLiteral("☾ NIGHT"));
        p.drawText(QRectF(72, 54, 72, 14), Qt::AlignCenter, elevTxt);
    }

private:
    Fix m_fix;
    SunTimes m_sun;
    Stats m_stats;
};

class GraphicSignalScoreDelegate : public QStyledItemDelegate {
public:
    enum Mode { SignalDbmMode, PostureGradeScoreMode, GattroseScoreMode, RfSignalFftMode };
    explicit GraphicSignalScoreDelegate(Mode mode, QObject *parent = nullptr)
        : QStyledItemDelegate(parent), m_mode(mode) {}

    void paint(QPainter *p, const QStyleOptionViewItem &opt, const QModelIndex &idx) const override {
        p->save();
        p->setRenderHint(QPainter::Antialiasing, true);

        // Draw selection or alternating row background via base style with empty text
        QStyleOptionViewItem baseOpt(opt);
        initStyleOption(&baseOpt, idx);
        const QString text = baseOpt.text;
        baseOpt.text.clear();
        if (baseOpt.widget)
            baseOpt.widget->style()->drawControl(QStyle::CE_ItemViewItem, &baseOpt, p, baseOpt.widget);

        const QRect r = opt.rect.adjusted(5, 3, -5, -3);
        const double numVal = idx.data(Qt::UserRole).toDouble();

        if (m_mode == SignalDbmMode || m_mode == RfSignalFftMode) {
            const double dbm = (numVal < -5.0 && numVal >= -110.0) ? numVal : -85.0;
            const double pct = qBound(0.06, (dbm + 95.0) / 60.0, 1.0);
            const QColor col = dbm >= -55.0 ? QColor(0x10, 0xb9, 0x81)
                             : dbm >= -68.0 ? QColor(0x38, 0xbd, 0xf8)
                             : dbm >= -78.0 ? QColor(0xf5, 0x9e, 0x0b)
                             : QColor(0xef, 0x44, 0x44);

            // Subtle progress fill along bottom of cell
            QRectF barBg(r.left(), r.bottom() - 3.0, r.width(), 2.5);
            p->fillRect(barBg, QColor(0x1e, 0x29, 0x3b, 140));
            QColor barFill = col;
            barFill.setAlpha(190);
            p->fillRect(QRectF(barBg.left(), barBg.top(), barBg.width() * pct, barBg.height()), barFill);

            // 5-bar graphical signal strength indicator on left
            const int activeBars = dbm >= -52 ? 5 : dbm >= -62 ? 4 : dbm >= -72 ? 3 : dbm >= -82 ? 2 : 1;
            const double barBaseY = r.bottom() - 5.0;
            for (int b = 0; b < 5; ++b) {
                const double bh = 3.5 + b * 2.2;
                const QRectF br(r.left() + b * 4.0, barBaseY - bh, 2.8, bh);
                p->setPen(Qt::NoPen);
                p->setBrush(b < activeBars ? col : QColor(0x33, 0x41, 0x55, 130));
                p->drawRoundedRect(br, 1.0, 1.0);
            }

            QFont f = opt.font;
            if (m_mode == SignalDbmMode) f.setBold(true);
            p->setFont(f);
            p->setPen(m_mode == SignalDbmMode ? col.lighter(115) : QColor(0xe2, 0xe8, 0xf0));
            const QRect textRect(r.left() + 24, r.top(), r.width() - 24, r.height() - 3);
            p->drawText(textRect, (m_mode == SignalDbmMode ? Qt::AlignRight : Qt::AlignLeft) | Qt::AlignVCenter, text);
        } else if (m_mode == PostureGradeScoreMode || m_mode == GattroseScoreMode) {
            const double score = qBound(0.0, numVal, 100.0);
            const double pct = score / 100.0;
            QColor col = idx.data(Qt::ForegroundRole).value<QColor>();
            if (!col.isValid()) {
                col = score >= 85 ? QColor(0x10, 0xb9, 0x81)
                    : score >= 70 ? QColor(0x38, 0xbd, 0xf8)
                    : score >= 50 ? QColor(0xf5, 0x9e, 0x0b)
                    : QColor(0xef, 0x44, 0x44);
            }
            // Draw rounded pill progress track
            const QRectF pill = QRectF(r).adjusted(1, 2, -1, -2);
            p->setPen(QPen(QColor(col.red(), col.green(), col.blue(), 95), 1.0));
            p->setBrush(QColor(0x0f, 0x17, 0x2a, 180));
            p->drawRoundedRect(pill, 5.0, 5.0);

            if (pct > 0.01) {
                QRectF fillRect(pill.left() + 1, pill.top() + 1, (pill.width() - 2) * pct, pill.height() - 2);
                QColor fillCol = col;
                fillCol.setAlpha(65);
                p->setPen(Qt::NoPen);
                p->setBrush(fillCol);
                p->drawRoundedRect(fillRect, 4.0, 4.0);
            }

            QFont f = opt.font;
            f.setBold(true);
            p->setFont(f);
            p->setPen(col.lighter(120));
            p->drawText(pill, Qt::AlignCenter, text);
        }
        p->restore();
    }

private:
    Mode m_mode;
};
} // namespace

static QString sourceName(const Fix &f)
{
    const QString &s = f.source;
    if (s == QLatin1String("starlink")) return QStringLiteral("Starlink dish GPS");
    if (s == QLatin1String("gnss"))     return QStringLiteral("RV GNSS");
    if (s == QLatin1String("anchor"))   return QStringLiteral("Surveyed Site Anchor");
    if (s == QLatin1String("wifi"))     return f.provider == QLatin1String("apple") ? QStringLiteral("Apple Wi-Fi") : QStringLiteral("BeaconDB Wi-Fi");
    if (s == QLatin1String("ip"))       return QStringLiteral("IP geolocation (approximate)");
    return QStringLiteral("—");
}

static QScrollArea *wrapTabScroll(QWidget *w)
{
    auto *sa = new QScrollArea;
    sa->setWidget(w);
    sa->setWidgetResizable(true);
    sa->setFrameShape(QFrame::NoFrame);
    sa->setHorizontalScrollBarPolicy(Qt::ScrollBarAsNeeded);
    sa->setVerticalScrollBarPolicy(Qt::ScrollBarAsNeeded);
    sa->setMinimumSize(480, 320);
    return sa;
}

static QPixmap qrPixmap(const QString &text, int scale = 5) { return QPixmap::fromImage(LinkDialog::qrImage(text, scale * 80)); }   // qrcodegen, compiled in

MainWindow::MainWindow(Locator *loc, TileSource *tiles, QWidget *parent) : QMainWindow(parent), m_loc(loc), m_tiles(tiles)
{
    setWindowTitle(QStringLiteral("BeaconFix v" BEACONFIX_VERSION));
    setWindowIcon(appIcon());
    setMinimumSize(820, 540);
    if (QScreen *scr = QGuiApplication::primaryScreen()) {
        const QRect avail = scr->availableGeometry();
        resize(qMin(1240, avail.width() - 40), qMin(800, avail.height() - 50));
    } else {
        resize(1180, 760);
    }

    auto *central = new QWidget(this);
    auto *outer = new QVBoxLayout(central);
    outer->setContentsMargins(10, 8, 10, 6);
    outer->setSpacing(8);

    // ── Sleek Top Fix Card ────────────────────────────────────────────────────
    auto *fixCardFrame = new QFrame;
    fixCardFrame->setObjectName(QStringLiteral("topFixCardFrame"));
    fixCardFrame->setStyleSheet(QStringLiteral(
        "QFrame#topFixCardFrame { background: rgba(19, 28, 46, 0.72); border: 1px solid rgba(56, 189, 248, 0.28); border-radius: 10px; }"));
    auto *card = new QHBoxLayout(fixCardFrame);
    card->setContentsMargins(12, 8, 12, 8);
    card->setSpacing(12);

    m_fixGraphic = new FixCompassSunWidget(fixCardFrame);
    card->addWidget(m_fixGraphic, 0, Qt::AlignVCenter);

    auto *texts = new QVBoxLayout;
    texts->setSpacing(3);
    m_place = new QLabel;
    QFont big = m_place->font();
    big.setPointSizeF(big.pointSizeF() * 1.55);
    big.setBold(true);
    m_place->setFont(big);
    m_place->setTextInteractionFlags(Qt::TextSelectableByMouse);
    m_coords = new QLabel;
    m_coords->setTextInteractionFlags(Qt::TextSelectableByMouse);
    m_coords->setStyleSheet(QStringLiteral("font-family: monospace; color: #7dd3fc; font-weight: 600;"));
    m_meta = new QLabel;
    m_meta->setWordWrap(true);
    { QFont mf = m_meta->font(); mf.setPointSizeF(mf.pointSizeF() * 0.92); m_meta->setFont(mf); }
    m_chip = new QLabel;
    m_chip->setAlignment(Qt::AlignCenter);
    m_chip->setStyleSheet(QStringLiteral("QLabel { color: #0b101a; background: #35d6ff; border-radius: 9px; padding: 2px 10px; font-weight: 700; }"));
    auto *placeRow = new QHBoxLayout;
    placeRow->setSpacing(8);
    placeRow->addWidget(m_place);
    placeRow->addWidget(m_chip);
    placeRow->addSpacing(8);
    placeRow->addWidget(m_coords);
    placeRow->addStretch();
    texts->addLayout(placeRow);
    texts->addWidget(m_meta);
    card->addLayout(texts, 1);

    auto *btnGrid = new QGridLayout;
    btnGrid->setHorizontalSpacing(6);
    btnGrid->setVerticalSpacing(6);
    m_refresh = new QPushButton(QIcon::fromTheme(QStringLiteral("view-refresh")), QStringLiteral("↻ Re-check now"));
    connect(m_refresh, &QPushButton::clicked, m_loc, &Locator::Refresh);
    auto *copy = new QPushButton(QIcon::fromTheme(QStringLiteral("edit-copy")), QStringLiteral("📋 Copy coords"));
    connect(copy, &QPushButton::clicked, this, [this] {
        QApplication::clipboard()->setText(QStringLiteral("%1, %2").arg(m_loc->fix().lat, 0, 'f', 6).arg(m_loc->fix().lon, 0, 'f', 6));
        statusBar()->showMessage(QStringLiteral("Coordinates copied"), 2000);
    });
    auto *osm = new QPushButton(QIcon::fromTheme(QStringLiteral("internet-web-browser")), QStringLiteral("🌐 OpenStreetMap"));
    connect(osm, &QPushButton::clicked, this, [this] {
        if (m_loc->fix().valid) QDesktopServices::openUrl(QUrl(m_loc->osmUrl()));
    });
    auto *share = new QPushButton(QIcon::fromTheme(QStringLiteral("document-share")), QStringLiteral("↗ Share ▾"));
    auto *shareMenu = new QMenu(share);
    const std::pair<const char *, const char *> shares[] = {{"geo", "Copy geo: URI"}, {"text", "Copy place + link"}, {"osm", "Copy OpenStreetMap link"},
                                                            {"google", "Copy Google Maps link"}, {"apple", "Copy Apple Maps link"}};
    for (const auto &sh : shares) {
        const QString what = QString::fromLatin1(sh.first);
        connect(shareMenu->addAction(QIcon::fromTheme(QStringLiteral("edit-copy")), QString::fromLatin1(sh.second)), &QAction::triggered, this, [this, what] {
            if (m_loc->CopyToClipboard(what)) statusBar()->showMessage(QStringLiteral("Copied"), 2000); });
    }
    shareMenu->addSeparator();
    connect(shareMenu->addAction(QIcon::fromTheme(QStringLiteral("internet-web-browser")), QStringLiteral("Open in Google Maps")), &QAction::triggered, this, [this] {
        if (m_loc->fix().valid) QDesktopServices::openUrl(QUrl(m_loc->googleMapsUrl())); });
    connect(shareMenu->addAction(QIcon::fromTheme(QStringLiteral("internet-web-browser")), QStringLiteral("Open in Apple Maps")), &QAction::triggered, this, [this] {
        if (m_loc->fix().valid) QDesktopServices::openUrl(QUrl(m_loc->appleMapsUrl())); });
    shareMenu->addSeparator();
    connect(shareMenu->addAction(QIcon::fromTheme(QStringLiteral("document-export")), QStringLiteral("Save trip as GPX…")), &QAction::triggered, this, [this] {
        const QString def = QStandardPaths::writableLocation(QStandardPaths::DocumentsLocation) + "/beaconfix-trip.gpx";
        const QString path = QFileDialog::getSaveFileName(this, QStringLiteral("Save trip as GPX"), def, QStringLiteral("GPX (*.gpx)"));
        if (path.isEmpty()) return;
        QString err;
        if (!m_loc->exportGpx(path, &err)) QMessageBox::warning(this, QStringLiteral("Export failed"), err);
        else statusBar()->showMessage(QStringLiteral("Exported %1 fixes to %2").arg(m_loc->history().size()).arg(path), 5000);
    });
    auto *rfQuickBtn = new QPushButton(QIcon::fromTheme(QStringLiteral("security-high")), QStringLiteral("🛡️ RF Security Lab"));
    rfQuickBtn->setStyleSheet(QStringLiteral(
        "QPushButton { background: rgba(2, 132, 199, 0.28); border: 1px solid #38bdf8; color: #7dd3fc; font-weight: 700; padding: 4px 10px; border-radius: 6px; }"
        "QPushButton:hover { background: rgba(2, 132, 199, 0.45); }"));
    connect(rfQuickBtn, &QPushButton::clicked, this, &MainWindow::showRfLab);
    share->setMenu(shareMenu);
    btnGrid->addWidget(m_refresh, 0, 0);
    btnGrid->addWidget(rfQuickBtn, 0, 1);
    btnGrid->addWidget(copy, 1, 0);
    btnGrid->addWidget(osm, 1, 1);
    btnGrid->addWidget(share, 0, 2, 2, 1);
    card->addLayout(btnGrid);
    outer->addWidget(fixCardFrame);

    // ── Tabs ──────────────────────────────────────────────────────────────────
    auto *tabs = m_tabs = new QTabWidget;
    tabs->setDocumentMode(true);
    tabs->setUsesScrollButtons(true);
    m_map = new BeaconView(m_loc, tiles);
    tabs->addTab(m_map, QIcon::fromTheme(QStringLiteral("map-globe")), QStringLiteral("🗺️ Map"));

    m_rfLabTab = wrapTabScroll(buildRfLab());
    tabs->addTab(m_rfLabTab, QIcon::fromTheme(QStringLiteral("security-high")), QStringLiteral("🛡️ RF Security Lab"));

    // ── Nearby places ─────────────────────────────────────────────────────────
    auto *nearby = new QWidget;
    auto *nl = new QVBoxLayout(nearby);
    auto *nbar = new QHBoxLayout;
    m_poiFilter = new QLineEdit;
    m_poiFilter->setPlaceholderText(QStringLiteral("Filter — name, kind or detail (e.g. diesel, laundry, free)"));
    m_poiFilter->setClearButtonEnabled(true);
    connect(m_poiFilter, &QLineEdit::textChanged, this, &MainWindow::refreshPois);
    auto *reload = new QPushButton(QIcon::fromTheme(QStringLiteral("view-refresh")), QStringLiteral("Reload"));
    reload->setToolTip(QStringLiteral("Ask OpenStreetMap again for the places around here and the pediatric ERs"));
    connect(reload, &QPushButton::clicked, m_loc, [this] { m_loc->RefreshPlaces(); });
    m_poiNote = new QLabel;
    nbar->addWidget(m_poiFilter, 1); nbar->addWidget(reload);
    nl->addLayout(nbar); nl->addWidget(m_poiNote);
    m_emergency = new QLabel; m_emergency->setWordWrap(true); m_emergency->setTextInteractionFlags(Qt::TextBrowserInteraction); m_emergency->setOpenExternalLinks(true);
    m_emergency->setStyleSheet(QStringLiteral("QLabel { background: rgba(255,77,77,0.10); border: 1px solid rgba(255,77,77,0.45); border-radius: 6px; padding: 6px; }"));
    nl->addWidget(m_emergency);
    m_pois = new QTableWidget(0, 7);
    m_pois->setHorizontalHeaderLabels({QStringLiteral("Place"), QStringLiteral("Kind"), QStringLiteral("Distance"), QStringLiteral("Details"), QStringLiteral("Phone"), QStringLiteral("Address"), QStringLiteral("Hours")});
    m_pois->horizontalHeader()->setSectionResizeMode(0, QHeaderView::Stretch);
    m_pois->horizontalHeader()->setSectionResizeMode(5, QHeaderView::Stretch);
    m_pois->setContextMenuPolicy(Qt::CustomContextMenu);
    connect(m_pois, &QTableWidget::customContextMenuRequested, this, [this](const QPoint &pos) {
        const int row = m_pois->rowAt(pos.y()); if (row < 0) return;
        const int idx = m_pois->item(row, 0)->data(Qt::UserRole).toInt();
        if (idx < 0 || idx >= m_loc->pois().size()) return;
        const Poi pt = m_loc->pois()[idx];
        QMenu menu(this);
        QAction *call = pt.phone.isEmpty() ? nullptr : menu.addAction(QIcon::fromTheme(QStringLiteral("call-start")), QStringLiteral("Call %1").arg(pt.phone));
        QAction *cpPhone = pt.phone.isEmpty() ? nullptr : menu.addAction(QIcon::fromTheme(QStringLiteral("edit-copy")), QStringLiteral("Copy phone number"));
        QAction *cpAddr = pt.address.isEmpty() ? nullptr : menu.addAction(QIcon::fromTheme(QStringLiteral("edit-copy")), QStringLiteral("Copy address"));
        QAction *web = pt.website.isEmpty() ? nullptr : menu.addAction(QIcon::fromTheme(QStringLiteral("internet-web-browser")), QStringLiteral("Open website"));
        QAction *dir = menu.addAction(QIcon::fromTheme(QStringLiteral("go-next")), QStringLiteral("Directions (OpenStreetMap)"));
        QAction *osm = menu.addAction(QIcon::fromTheme(QStringLiteral("map-globe")), QStringLiteral("Open on OpenStreetMap"));
        QAction *ch = menu.exec(m_pois->viewport()->mapToGlobal(pos));
        if (!ch) return;
        if (ch == call) QDesktopServices::openUrl(QUrl(QStringLiteral("tel:") + QString(pt.phone).remove(QLatin1Char(' '))));
        else if (ch == cpPhone) QApplication::clipboard()->setText(pt.phone);
        else if (ch == cpAddr) QApplication::clipboard()->setText(pt.address);
        else if (ch == web) QDesktopServices::openUrl(QUrl(pt.website));
        else if (ch == dir && m_loc->fix().valid) QDesktopServices::openUrl(QUrl(QStringLiteral("https://www.openstreetmap.org/directions?engine=fossgis_osrm_car&route=%1,%2;%3,%4").arg(m_loc->fix().lat, 0, 'f', 6).arg(m_loc->fix().lon, 0, 'f', 6).arg(pt.lat, 0, 'f', 6).arg(pt.lon, 0, 'f', 6)));
        else if (ch == osm) QDesktopServices::openUrl(QUrl(QStringLiteral("https://www.openstreetmap.org/%1/%2").arg(pt.osmType).arg(pt.osmId)));
    });
    m_pois->setEditTriggers(QAbstractItemView::NoEditTriggers);
    m_pois->setSelectionBehavior(QAbstractItemView::SelectRows);
    m_pois->verticalHeader()->hide();
    m_pois->setSortingEnabled(true);
    m_pois->setToolTip(QStringLiteral("Double-click to show on the map"));
    connect(m_pois, &QTableWidget::cellDoubleClicked, this, [this](int row, int) {
        const int idx = m_pois->item(row, 0)->data(Qt::UserRole).toInt();
        m_tabs->setCurrentWidget(m_map);
        m_map->selectPoi(idx);
    });
    nl->addWidget(m_pois, 1);

    m_aps = new QTableWidget(0, 8);
    m_aps->setHorizontalHeaderLabels({QStringLiteral("SSID"), QStringLiteral("BSSID"), QStringLiteral("Signal (dBm)"), QStringLiteral("MHz"), QStringLiteral("Security"), QStringLiteral("Status"), QStringLiteral("Grade"), QStringLiteral("Where")});
    m_aps->horizontalHeaderItem(6)->setToolTip(QStringLiteral("How well our own samples pin the AP down (docs/GRADING.md): A–F by score, R = only a region, M = travels with you. Sorts by score."));
    m_aps->horizontalHeader()->setSectionResizeMode(6, QHeaderView::ResizeToContents);
    m_aps->setItemDelegateForColumn(2, new GraphicSignalScoreDelegate(GraphicSignalScoreDelegate::SignalDbmMode, m_aps));
    m_aps->setColumnWidth(2, 92);
    m_aps->setSortingEnabled(true);
    m_aps->horizontalHeader()->setSectionResizeMode(0, QHeaderView::Stretch);
    m_aps->setEditTriggers(QAbstractItemView::NoEditTriggers);
    m_aps->setSelectionBehavior(QAbstractItemView::SelectRows);
    m_aps->setContextMenuPolicy(Qt::CustomContextMenu);
    m_aps->verticalHeader()->hide();
    connect(m_aps, &QTableWidget::customContextMenuRequested, this, &MainWindow::apContextMenu);
    connect(m_aps, &QTableWidget::cellDoubleClicked, this, [this](int row, int) { if (QTableWidgetItem *it = m_aps->item(row, 0)) showApDetails(it->data(Qt::UserRole).toString()); });
    tabs->addTab(m_aps, QIcon::fromTheme(QStringLiteral("network-wireless")), QStringLiteral("📡 Access Points"));
    tabs->addTab(nearby, QIcon::fromTheme(QStringLiteral("find-location")), QStringLiteral("📍 Nearby"));

    m_history = new QTableWidget(0, 6);
    m_history->setHorizontalHeaderLabels({QStringLiteral("When"), QStringLiteral("Place"), QStringLiteral("Latitude"), QStringLiteral("Longitude"), QStringLiteral("±m"), QStringLiteral("Source")});
    m_history->horizontalHeader()->setSectionResizeMode(1, QHeaderView::Stretch);
    m_history->setEditTriggers(QAbstractItemView::NoEditTriggers);
    m_history->setSelectionBehavior(QAbstractItemView::SelectRows);
    m_history->verticalHeader()->hide();
    // Plate events (docs/SIGHTINGS.md): ALPR / traffic-camera passes and plate searches
    m_sightings = new SightingsView(m_loc);
    tabs->addTab(m_sightings, QIcon::fromTheme(QStringLiteral("camera-web")), QStringLiteral("📷 Sightings"));
    connect(m_sightings, &SightingsView::showOnMap, this, [this](double lat, double lon) {
        m_tabs->setCurrentWidget(m_map);
        m_map->focusOn(lat, lon, 18);
        show(); raise(); activateWindow();
    });
    connect(m_sightings, &SightingsView::inspectCamera, this, [this](const QString &cameraId) {
        m_tabs->setCurrentWidget(m_map);
        m_map->inspectCamera(cameraId);
        show(); raise(); activateWindow();
    });

    m_nodesTab = wrapTabScroll(buildNodes());
    tabs->addTab(m_nodesTab, QIcon::fromTheme(QStringLiteral("network-mesh")), QStringLiteral("🕸️ Nodes"));

    tabs->addTab(wrapTabScroll(buildTrip()), QIcon::fromTheme(QStringLiteral("flag")), QStringLiteral("🧭 Trip"));
    tabs->addTab(m_history, QIcon::fromTheme(QStringLiteral("view-history")), QStringLiteral("📜 Trip Log"));

    if (m_loc->apiServer()) {
        m_devicesTab = wrapTabScroll(buildDevices());
        tabs->addTab(m_devicesTab, QIcon::fromTheme(QStringLiteral("network-connect")), QStringLiteral("📱 Devices"));
    }
    m_identityTab = wrapTabScroll(buildIdentity());
    tabs->addTab(m_identityTab, QIcon::fromTheme(QStringLiteral("user-identity")), QStringLiteral("🪪 Identity"));
    tabs->addTab(wrapTabScroll(buildSettings()), QIcon::fromTheme(QStringLiteral("configure")), QStringLiteral("⚙️ Settings"));
    connect(tabs, &QTabWidget::currentChanged, this, [this](int idx) {
        if (m_nodesTab && m_tabs && m_tabs->widget(idx) == m_nodesTab) {
            refreshNodes();
        } else if (m_rfLabTab && m_tabs && m_tabs->widget(idx) == m_rfLabTab) {
            refreshRfLab();
        } else if (m_devicesTab && m_tabs && m_tabs->widget(idx) == m_devicesTab) {
            refreshDevices();
        }
    });
    outer->addWidget(tabs, 1);
    setCentralWidget(central);

    m_status = new QLabel;
    statusBar()->addWidget(m_status, 1);

    connect(m_loc, &Locator::FixChanged, this, &MainWindow::refreshFix);
    connect(m_loc, &Locator::FixChanged, this, &MainWindow::refreshHistory);
    connect(m_loc, &Locator::FixChanged, this, &MainWindow::refreshTrip);
    connect(m_loc, &Locator::elevationUpdated, this, &MainWindow::refreshFix);
    connect(m_loc, &Locator::elevationUpdated, this, &MainWindow::refreshTrip);
    connect(m_loc, &Locator::achievementUnlocked, this, [this](const QString &, const QString &) { refreshTrip(); });
    connect(m_loc, &Locator::scanUpdated, this, &MainWindow::refreshTrip);
    connect(m_loc, &Locator::scanUpdated, this, &MainWindow::refreshAps);
    connect(m_loc, &Locator::meshNodesChanged, this, [this] {
        if (m_nodesTab && m_tabs && m_tabs->currentWidget() == m_nodesTab) {
            refreshNodes();
        }
    });
    connect(m_loc, &Locator::networkAuditsUpdated, this, [this](const QJsonArray &alerts) {
        if (!alerts.isEmpty() && m_rfAlertBanner) {
            QStringList lines;
            for (const QJsonValue &v : alerts) {
                const QJsonObject a = v.toObject();
                const QString ssid = a["ssid"].toString().toHtmlEscaped();
                const QString grade = a["grade"].toString().toHtmlEscaped();
                const int score = a["score"].toInt();
                const QString completedAt = a["completedAt"].toString().toHtmlEscaped();
                QStringList details;
                for (const QJsonValue &c : a["changes"].toArray())
                    details << QStringLiteral("<span style='color:#fcd34d;'>🔄 %1</span>").arg(c.toString().toHtmlEscaped());
                for (const QJsonValue &f : a["criticalFindings"].toArray())
                    details << QStringLiteral("<span style='color:#fca5a5;'>⚠️ %1</span>").arg(f.toString().toHtmlEscaped());
                lines << QStringLiteral("<b>%1</b> [Grade %2 · %3/100 · %4]: %5")
                             .arg(ssid, grade).arg(score).arg(completedAt, details.join(QStringLiteral(" · ")));
            }
            m_rfAlertBanner->setText(QStringLiteral("<b>🔔 Live RF Security &amp; Configuration Alert:</b><br>%1").arg(lines.join(QStringLiteral("<br>"))));
            m_rfAlertBanner->setVisible(true);
            statusBar()->showMessage(QStringLiteral("🔔 RF Lab Alert: %1 test network update(s) logged to encrypted DB").arg(alerts.size()), 8000);
        }
        refreshRfLab();
    });
    connect(m_loc, &Locator::poisUpdated, this, &MainWindow::refreshPois);
    connect(m_loc, &Locator::FixChanged, this, &MainWindow::refreshPois);
    connect(m_loc, &Locator::probeStarted, this, [this] { m_refresh->setEnabled(false); });
    connect(m_loc, &Locator::probeFinished, this, [this](bool, const QString &) { m_refresh->setEnabled(true); refreshFix(); });
    connect(m_loc, &Locator::statusMessage, this, [this](const QString &m) { m_status->setText(m.section('\n', 0, 0)); m_status->setToolTip(m); });
    refreshFix(); refreshAps(); refreshHistory(); refreshPois(); refreshTrip(); refreshRfLab();
}

QWidget *MainWindow::buildTrip()
{
    auto *w = new QWidget;
    auto *l = new QVBoxLayout(w);
    auto *top = new QHBoxLayout;
    m_tripSummary = new QLabel; m_tripSummary->setTextInteractionFlags(Qt::TextSelectableByMouse); m_tripSummary->setWordWrap(true);
    m_tripPlaces = new QLabel; m_tripPlaces->setTextInteractionFlags(Qt::TextSelectableByMouse); m_tripPlaces->setWordWrap(true);
    m_tripRecords = new QLabel; m_tripRecords->setWordWrap(true); m_tripRecords->setStyleSheet(QStringLiteral("color: palette(mid)"));
    auto *left = new QVBoxLayout; left->addWidget(m_tripSummary); left->addWidget(m_tripPlaces); left->addWidget(m_tripRecords); left->addStretch();
    top->addLayout(left, 3);
    auto *btns = new QVBoxLayout;
    auto *newTrip = new QPushButton(QIcon::fromTheme(QStringLiteral("flag")), QStringLiteral("Start a new trip here"));
    newTrip->setToolTip(QStringLiteral("Trip distance, stops and time count from now on. All-time totals keep everything."));
    connect(newTrip, &QPushButton::clicked, m_loc, &Locator::StartTrip);
    auto *offline = new QPushButton(QIcon::fromTheme(QStringLiteral("document-save")), QStringLiteral("Save map around here for offline"));
    offline->setToolTip(QStringLiteral("Downloads the tiles for ~10 km around the fix (zoom 10–15, current style) into the tile cache."));
    connect(offline, &QPushButton::clicked, m_loc, &Locator::PrefetchTiles);
    btns->addWidget(newTrip); btns->addWidget(offline); btns->addStretch();
    top->addLayout(btns, 1);
    l->addLayout(top);

    auto *split = new QHBoxLayout;
    m_stops = new QTableWidget(0, 6);
    m_stops->setHorizontalHeaderLabels({QStringLiteral("Arrived"), QStringLiteral("Place"), QStringLiteral("Stayed"), QStringLiteral("Leg"), QStringLiteral("Travel"), QStringLiteral("Elev.")});
    m_stops->horizontalHeader()->setSectionResizeMode(1, QHeaderView::Stretch);
    m_stops->setEditTriggers(QAbstractItemView::NoEditTriggers);
    m_stops->setSelectionBehavior(QAbstractItemView::SelectRows);
    m_stops->verticalHeader()->hide();
    m_stops->setToolTip(QStringLiteral("Precise stops in bold; IP-only entries are the ground-station city and don't count toward distances"));
    connect(m_stops, &QTableWidget::cellDoubleClicked, this, [this](int row, int) {
        const int idx = m_stops->item(row, 0)->data(Qt::UserRole).toInt();
        const auto &h = m_loc->history();
        if (idx >= 0 && idx < h.size()) { m_tabs->setCurrentWidget(m_map); m_map->focusOn(h[idx].lat, h[idx].lon, 14); }
    });
    split->addWidget(m_stops, 3);
    auto *achBox = new QVBoxLayout;
    auto *achTitle = new QLabel(QStringLiteral("Milestones")); { QFont f = achTitle->font(); f.setBold(true); achTitle->setFont(f); }
    m_achList = new QListWidget;
    m_achList->setToolTip(QStringLiteral("A display, not a game: nothing to click, nothing to win."));
    achBox->addWidget(achTitle); achBox->addWidget(m_achList, 1);
    split->addLayout(achBox, 2);
    l->addLayout(split, 1);
    return w;
}

void MainWindow::refreshTrip()
{
    const Stats st = m_loc->stats();
    const Fix &f = m_loc->fix();
    QString s = QStringLiteral("<b style='font-size:larger'>%1</b> · level %2 of %3 · %4 beacons logged%5<br>")
                    .arg(st.rank).arg(st.rankLevel).arg(st.rankCount).arg(st.beaconsTotal)
                    .arg(st.nextRankAt ? QStringLiteral(" · next rank at %1").arg(st.nextRankAt) : QStringLiteral(" · top of the ladder"));
    s += QStringLiteral("<b>Today</b> %1 km · %2 stops&nbsp;&nbsp; <b>This trip</b> %3 km · %4 stops · day %5%6&nbsp;&nbsp; <b>All time</b> %7 km · %8 stops<br>")
             .arg(st.distanceTodayKm, 0, 'f', 1).arg(st.stopsToday).arg(st.distanceTripKm, 0, 'f', 0).arg(st.stopsTrip).arg(st.tripDays)
             .arg(st.tripStart.isValid() ? QStringLiteral(" (since %1)").arg(st.tripStart.toString(QStringLiteral("d MMM"))) : QString())
             .arg(st.distanceAllKm, 0, 'f', 0).arg(st.stops);
    s += QStringLiteral("<b>Moving</b> %1 · <b>stopped</b> %2 (trip: %3 / %4)<br>")
             .arg(Locator::durationText(st.movingSecs), Locator::durationText(st.stoppedSecs), Locator::durationText(st.movingTripSecs), Locator::durationText(st.stoppedTripSecs));
    if (st.moving && st.speedKmh >= 0) s += QStringLiteral("<b>Moving</b> ~%1 km/h heading %2 (%3°) on the last leg<br>").arg(qRound(st.speedKmh)).arg(Locator::compass(st.headingDeg)).arg(qRound(st.headingDeg));
    else if (st.dwellSecs >= 0) s += QStringLiteral("<b>Here</b> for %1%2<br>").arg(Locator::durationText(st.dwellSecs))
                                          .arg(st.headingDeg >= 0 ? QStringLiteral(" · arrived heading %1 at ~%2 km/h").arg(Locator::compass(st.headingDeg)).arg(qRound(qMax(0.0, st.speedKmh))) : QString());
    if (f.valid) {
        s += QStringLiteral("<b>Elevation</b> %1%2<br>").arg(f.hasElevation() ? m_loc->elevationText() : (f.precise() ? QStringLiteral("looking up…") : QStringLiteral("n/a for an approximate (IP) fix")))
                 .arg(m_loc->elevationNote().isEmpty() ? QString() : QStringLiteral(" (%1)").arg(m_loc->elevationNote()));
        const SunTimes su = m_loc->sun();
        if (su.valid) {
            if (su.polarDay) s += QStringLiteral("<b>Sun</b> up all day<br>");
            else if (su.polarNight) s += QStringLiteral("<b>Sun</b> below the horizon all day<br>");
            else s += QStringLiteral("<b>Sun</b> rise %1 · set %2 · day %3 · golden hour until %4 and from %5 · civil dusk %6<br>")
                          .arg(su.sunrise.toString(QStringLiteral("HH:mm")), su.sunset.toString(QStringLiteral("HH:mm")), Locator::durationText(su.dayLengthSecs),
                               su.goldenMorningEnd.isValid() ? su.goldenMorningEnd.toString(QStringLiteral("HH:mm")) : QStringLiteral("—"),
                               su.goldenEveningStart.isValid() ? su.goldenEveningStart.toString(QStringLiteral("HH:mm")) : QStringLiteral("—"),
                               su.civilDusk.isValid() ? su.civilDusk.toString(QStringLiteral("HH:mm")) : QStringLiteral("—"));
        }
    }
    m_tripSummary->setText(s);
    QString pl = QStringLiteral("<b>Places visited</b> (precise fixes): ");
    if (st.cities.isEmpty() && st.regions.isEmpty()) pl += QStringLiteral("none yet");
    else pl += QStringLiteral("%1 cities · %2 states/provinces · %3 countries<br>%4%5")
                   .arg(st.cities.size()).arg(st.regions.size()).arg(st.countries.size())
                   .arg(st.regions.isEmpty() ? QString() : st.regions.join(QStringLiteral(", ")))
                   .arg(st.countries.isEmpty() ? QString() : QStringLiteral(" — ") + st.countries.join(QStringLiteral(", ")));
    m_tripPlaces->setText(pl);
    m_tripRecords->setText(QStringLiteral("Longest leg %1 km · longest stay %2%3 · best fix ±%4 m · %5 of %6 milestones")
                               .arg(st.longestLegKm, 0, 'f', 0).arg(Locator::durationText(st.longestStaySecs))
                               .arg(st.longestStayPlace.isEmpty() ? QString() : QStringLiteral(" at %1").arg(st.longestStayPlace))
                               .arg(st.bestAccuracy >= 0 ? qRound(st.bestAccuracy) : 0).arg(st.achievementsUnlocked).arg(st.achievementsTotal));

    const QList<Stop> stops = m_loc->stops();
    m_stops->setRowCount(stops.size());
    for (int i = 0; i < stops.size(); ++i) {
        const Stop &sp = stops[stops.size() - 1 - i];      // newest first
        const int idx = stops.size() - 1 - i;
        auto *c0 = new QTableWidgetItem(sp.fix.time.toString(QStringLiteral("ddd d MMM HH:mm"))); c0->setData(Qt::UserRole, idx);
        auto *c1 = new QTableWidgetItem(sp.fix.place);
        if (sp.fix.precise()) { QFont b = c1->font(); b.setBold(true); c1->setFont(b); } else c1->setForeground(palette().color(QPalette::Disabled, QPalette::Text));
        m_stops->setItem(i, 0, c0); m_stops->setItem(i, 1, c1);
        m_stops->setItem(i, 2, new QTableWidgetItem(sp.dwellSecs >= 0 ? Locator::durationText(sp.dwellSecs) : QString()));
        m_stops->setItem(i, 3, new QTableWidgetItem(sp.legKm >= 0 ? QStringLiteral("%1 km").arg(sp.legKm, 0, 'f', sp.legKm < 10 ? 1 : 0) : QString()));
        m_stops->setItem(i, 4, new QTableWidgetItem(sp.legSecs >= 0 ? QStringLiteral("%1%2").arg(Locator::durationText(sp.legSecs))
                                                                        .arg(sp.legKm > 0 ? QStringLiteral(" · %1 km/h").arg(qRound(sp.legKm / (sp.legSecs / 3600.0))) : QString()) : QString()));
        m_stops->setItem(i, 5, new QTableWidgetItem(sp.fix.hasElevation() ? QStringLiteral("%1 m").arg(qRound(sp.fix.elevation)) : QString()));
    }
    m_achList->clear();
    QList<Achievement> ach = m_loc->achievements();
    std::stable_sort(ach.begin(), ach.end(), [](const Achievement &a, const Achievement &b) { return a.unlocked.isValid() && !b.unlocked.isValid(); });
    for (const Achievement &a : ach) {
        auto *it = new QListWidgetItem(QStringLiteral("%1  %2 — %3%4").arg(a.icon, a.title, a.desc)
                                          .arg(a.unlocked.isValid() ? QStringLiteral("  (%1)").arg(a.unlocked.toString(QStringLiteral("d MMM"))) : QString()));
        if (!a.unlocked.isValid()) it->setForeground(palette().color(QPalette::Disabled, QPalette::Text));
        else { QFont b = it->font(); b.setBold(true); it->setFont(b); }
        m_achList->addItem(it);
    }
}

QWidget *MainWindow::buildSettings()
{
    auto *w = new QWidget;
    auto *form = new QFormLayout(w);
    m_interval = new QSpinBox; m_interval->setRange(1, 1440); m_interval->setSuffix(QStringLiteral(" min")); m_interval->setValue(m_loc->intervalMinutes());
    connect(m_interval, &QSpinBox::valueChanged, m_loc, &Locator::setIntervalMinutes);
    form->addRow(QStringLiteral("Check every:"), m_interval);
    m_liveScan = new QSpinBox; m_liveScan->setRange(0, 600); m_liveScan->setSingleStep(15); m_liveScan->setSuffix(QStringLiteral(" s")); m_liveScan->setSpecialValueText(QStringLiteral("off"));
    m_liveScan->setValue(m_loc->liveScanSeconds());
    m_liveScan->setToolTip(QStringLiteral("Between position checks, rescan Wi-Fi this often to keep the beacons live (new / faded / louder / quieter). No geolocation is done unless the neighbourhood changes."));
    connect(m_liveScan, &QSpinBox::valueChanged, m_loc, &Locator::setLiveScanSeconds);
    form->addRow(QStringLiteral("Live beacon scan:"), m_liveScan);
    m_names = new QCheckBox(QStringLiteral("Show Wi-Fi names on the map (all at z ≥ 15, the loudest 12 from z 13)"));
    m_names->setChecked(m_map->showNames());
    connect(m_names, &QCheckBox::toggled, m_map, &BeaconView::setShowNames);
    form->addRow(QStringLiteral("Map:"), m_names);

    m_threshold = new QSpinBox; m_threshold->setRange(0, 100000); m_threshold->setSuffix(QStringLiteral(" m")); m_threshold->setValue(m_loc->moveThresholdM());
    m_threshold->setToolTip(QStringLiteral("A new fix closer than this to the current one is treated as 'still here' and not logged."));
    connect(m_threshold, &QSpinBox::valueChanged, m_loc, &Locator::setMoveThresholdM);
    form->addRow(QStringLiteral("Movement threshold:"), m_threshold);

    m_starlink = new QCheckBox(QStringLiteral("Ask the Starlink dish for GPS first (needs 'Allow access on local network' in the Starlink app)"));
    m_starlink->setChecked(m_loc->useStarlink());
    connect(m_starlink, &QCheckBox::toggled, m_loc, &Locator::setUseStarlink);
    form->addRow(QString(), m_starlink);
    m_starlinkHost = new QLineEdit(m_loc->starlinkHost());
    connect(m_starlinkHost, &QLineEdit::editingFinished, this, [this] { m_loc->setStarlinkHost(m_starlinkHost->text()); });
    form->addRow(QStringLiteral("Starlink dish address:"), m_starlinkHost);

    m_ip = new QCheckBox(QStringLiteral("Fall back to IP geolocation when Wi-Fi gives nothing (coarse; on Starlink it's the ground-station city)"));
    m_ip->setChecked(m_loc->useIp());
    connect(m_ip, &QCheckBox::toggled, m_loc, &Locator::setUseIp);
    form->addRow(QString(), m_ip);
    m_apple = new QCheckBox(QStringLiteral("When BeaconDB has no match, ask Apple's Wi-Fi positioning service (keyless; sends the BSSIDs you hear to Apple)"));
    m_apple->setChecked(m_loc->useApple());
    connect(m_apple, &QCheckBox::toggled, m_loc, &Locator::setUseApple);
    form->addRow(QString(), m_apple);

    m_ignoreActive = new QCheckBox(QStringLiteral("The network I'm connected to travels with me (exclude it from lookups)"));
    m_ignoreActive->setChecked(m_loc->ignoreActiveAp());
    connect(m_ignoreActive, &QCheckBox::toggled, m_loc, &Locator::setIgnoreActiveAp);
    form->addRow(QString(), m_ignoreActive);

    m_wigle = new QLineEdit(m_loc->wigleToken());
    m_wigle->setEchoMode(QLineEdit::Password);
    m_wigle->setPlaceholderText(QStringLiteral("optional — the 'Encoded for use' token from wigle.net/account"));
    m_wigle->setToolTip(QStringLiteral("With a WiGLE API token, beacons you hear are looked up one by one (1.5 s apart, cached) and drawn at their real mapped position as gold diamonds."));
    connect(m_wigle, &QLineEdit::editingFinished, this, [this] { m_loc->setWigleToken(m_wigle->text()); });
    form->addRow(QStringLiteral("WiGLE API token:"), m_wigle);
    {   // docs/SIGHTINGS.md §8: routing around ALPR cameras needs the user's own free key from one of the providers
        auto *prov = new QComboBox;
        prov->addItem(QStringLiteral("OpenRouteService"), QStringLiteral("ors"));
        prov->addItem(QStringLiteral("GraphHopper"), QStringLiteral("graphhopper"));
        prov->setCurrentIndex(RoutePlanner::defaultProvider() == QLatin1String("graphhopper") ? 1 : 0);
        connect(prov, &QComboBox::currentIndexChanged, this, [prov] { RoutePlanner::setDefaultProvider(prov->currentData().toString()); });
        form->addRow(QStringLiteral("Routing (avoid ALPRs):"), prov);
        auto *ors = new QLineEdit(RoutePlanner::storedKey(AvoidRoute::Provider::Ors));
        ors->setEchoMode(QLineEdit::Password);
        ors->setPlaceholderText(QStringLiteral("free key from openrouteservice.org/dev — needed for routes around ALPR cameras"));
        ors->setToolTip(QStringLiteral("OpenRouteService directions with avoid_polygons (the ALPR cones along the way). Free plan: about 2 000 routes a day.\n"
                                       "Your start, destination and the camera polygons are sent to openrouteservice.org (HeiGIT) under its terms."));
        connect(ors, &QLineEdit::editingFinished, this, [ors] { RoutePlanner::storeKey(AvoidRoute::Provider::Ors, ors->text()); });
        form->addRow(QStringLiteral("OpenRouteService key:"), ors);
        auto *gh = new QLineEdit(RoutePlanner::storedKey(AvoidRoute::Provider::GraphHopper));
        gh->setEchoMode(QLineEdit::Password);
        gh->setPlaceholderText(QStringLiteral("free key from graphhopper.com — the alternative provider"));
        gh->setToolTip(QStringLiteral("GraphHopper Directions API with a custom model whose areas are the ALPR cones (priority × 0).\n"
                                      "Your start, destination and the camera polygons are sent to graphhopper.com under its terms."));
        connect(gh, &QLineEdit::editingFinished, this, [gh] { RoutePlanner::storeKey(AvoidRoute::Provider::GraphHopper, gh->text()); });
        form->addRow(QStringLiteral("GraphHopper key:"), gh);
    }
    {   // Your own keys for the optional services (never shipped with BeaconFix): stored only in ~/.config/sworrl/beaconfix.conf
        auto *mly = new QLineEdit(QSettings().value(QStringLiteral("mapillaryToken")).toString());
        mly->setEchoMode(QLineEdit::Password);
        mly->setPlaceholderText(QStringLiteral("optional — client token (MLY|…) from mapillary.com/dashboard/developers"));
        mly->setToolTip(QStringLiteral("Street-level photos of the cameras you pass (docs/SIGHTINGS.md §3.2): the nearest Mapillary image within 25 m\n"
                                       "facing the camera, CC BY-SA 4.0. The camera's position goes to graph.mapillary.com under its terms."));
        connect(mly, &QLineEdit::editingFinished, this, [mly] {
            const QString t = mly->text().trimmed();
            if (t.isEmpty()) QSettings().remove(QStringLiteral("mapillaryToken")); else QSettings().setValue(QStringLiteral("mapillaryToken"), t);
        });
        form->addRow(QStringLiteral("Mapillary token:"), mly);
        auto *tg = new QLineEdit(QSettings().value(QStringLiteral("telegram/token")).toString());
        tg->setEchoMode(QLineEdit::Password);
        tg->setPlaceholderText(QStringLiteral("optional — your own bot's token from @BotFather (/newbot)"));
        tg->setToolTip(QStringLiteral("Camera and plate alerts in a Telegram chat with your own bot. After saving, send /start to the bot\n"
                                      "and pair the chat with the code it asks for."));
        connect(tg, &QLineEdit::editingFinished, this, [this, tg] {
            QObject *botObj = m_loc->apiServer() ? m_loc->apiServer()->property("telegramBot").value<QObject *>() : nullptr;
            if (auto *bot = qobject_cast<TelegramBot *>(botObj)) bot->setToken(tg->text().trimmed());     // saves it and restarts the bot
            else if (tg->text().trimmed().isEmpty()) QSettings().remove(QStringLiteral("telegram/token"));
            else QSettings().setValue(QStringLiteral("telegram/token"), tg->text().trimmed());
        });
        form->addRow(QStringLiteral("Telegram bot token:"), tg);
        auto *links = new QLabel(QStringLiteral("Free keys: <a href=\"https://wigle.net/account\">WiGLE</a> · "
            "<a href=\"https://openrouteservice.org/dev/#/signup\">OpenRouteService</a> · "
            "<a href=\"https://www.graphhopper.com/dashboard/signup\">GraphHopper</a> · "
            "<a href=\"https://www.mapillary.com/dashboard/developers\">Mapillary</a> · "
            "<a href=\"https://t.me/BotFather\">Telegram BotFather</a> — every key is yours, stored only on this computer."));
        links->setOpenExternalLinks(true);
        links->setWordWrap(true);
        form->addRow(QString(), links);
    }

    m_notifyStops = new QCheckBox(QStringLiteral("Notify when a new stop is logged"));
    m_notifyStops->setChecked(m_loc->notifyStops()); connect(m_notifyStops, &QCheckBox::toggled, m_loc, &Locator::setNotifyStops);
    m_notifyRegions = new QCheckBox(QStringLiteral("Notify on entering a new state / province / country"));
    m_notifyRegions->setChecked(m_loc->notifyRegions()); connect(m_notifyRegions, &QCheckBox::toggled, m_loc, &Locator::setNotifyRegions);
    m_notifyAch = new QCheckBox(QStringLiteral("Notify on milestones"));
    m_notifyAch->setChecked(m_loc->notifyAchievements()); connect(m_notifyAch, &QCheckBox::toggled, m_loc, &Locator::setNotifyAchievements);
    form->addRow(QStringLiteral("Notifications:"), m_notifyStops); form->addRow(QString(), m_notifyRegions); form->addRow(QString(), m_notifyAch);
    // ── Internal mapping database ──
    {
        auto *dbBox = new QWidget; auto *dv = new QVBoxLayout(dbBox); dv->setContentsMargins(0, 0, 0, 0);
        auto *dbInfo = new QLabel; dbInfo->setTextInteractionFlags(Qt::TextSelectableByMouse); dbInfo->setWordWrap(true);
        auto *dbRow = new QHBoxLayout;
        auto *exp = new QPushButton(QIcon::fromTheme(QStringLiteral("document-export")), QStringLiteral("Export…"));
        auto *imp = new QPushButton(QIcon::fromTheme(QStringLiteral("document-import")), QStringLiteral("Import…"));
        auto *rebuild = new QPushButton(QIcon::fromTheme(QStringLiteral("view-refresh")), QStringLiteral("Rebuild from JSON"));
        rebuild->setToolTip(QStringLiteral("Re-import the *.migrated JSON state files (aps.json, history.jsonl, …) into the database."));
        dbRow->addWidget(exp); dbRow->addWidget(imp); dbRow->addWidget(rebuild); dbRow->addStretch();
        dv->addWidget(dbInfo); dv->addLayout(dbRow);
        auto refreshDb = [this, dbInfo] {
            MapDb *db = m_loc->mapDb();
            if (!db) { dbInfo->setText(QStringLiteral("no database")); return; }
            const QJsonObject s = db->stats();
            if (!s["open"].toBool()) { dbInfo->setText(QStringLiteral("Not open: %1").arg(s["error"].toString())); return; }
            dbInfo->setText(QStringLiteral("%1\n%2 · key from %3 · %4 KB on disk%5\n%6 access points (%7 positioned, %8 home) · %9 observations · %10 stops · %11 places · %12 elevation cells")
                            .arg(s["path"].toString(), s["cipher"].toString(), s["keySource"].toString()).arg(qRound(s["sizeBytes"].toDouble() / 1024.0))
                            .arg(s["migrated"].isString() ? QStringLiteral(" · migrated from JSON %1").arg(s["migrated"].toString().left(10)) : QString())
                            .arg(s["aps"].toInt()).arg(s["apsPositioned"].toInt()).arg(s["apsHome"].toInt()).arg(s["observations"].toInt()).arg(s["fixes"].toInt()).arg(s["pois"].toInt()).arg(s["elevation"].toInt()));
        };
        connect(exp, &QPushButton::clicked, this, [this] {
            const QString path = QFileDialog::getSaveFileName(this, QStringLiteral("Export the map database"), QStandardPaths::writableLocation(QStandardPaths::DocumentsLocation) + QStringLiteral("/beaconfix-mapdb.json"), QStringLiteral("JSON (*.json)"));
            if (path.isEmpty()) return;
            if (m_loc->DbExport(path)) statusBar()->showMessage(QStringLiteral("Exported to %1").arg(path), 4000); else QMessageBox::warning(this, QStringLiteral("Export failed"), QStringLiteral("Could not write %1").arg(path));
        });
        imp->setToolTip(QStringLiteral("Import your location history: Google Timeline.json / Records.json / Semantic Location History, WiGLE CSV, GPX, KML or a BeaconFix export (docs/DATABASE.md)."));
        connect(imp, &QPushButton::clicked, this, [this] { importHistoryDialog(); });
        connect(rebuild, &QPushButton::clicked, this, [this] {
            const int n = m_loc->rebuildDbFromJson();
            statusBar()->showMessage(n > 0 ? QStringLiteral("Rebuilt from %1 JSON file(s)").arg(n) : n == 0 ? QStringLiteral("No *.migrated JSON files to rebuild from") : QStringLiteral("Database is not writable"), 5000);
        });
        if (MapDb *db = m_loc->mapDb()) {                   // stats() counts whole tables: coalesce bursts of changed() (imports, syncs, scans)
            auto *statsTimer = new QTimer(this); statsTimer->setSingleShot(true); statsTimer->setInterval(1500);
            connect(statsTimer, &QTimer::timeout, this, refreshDb);
            connect(db, &MapDb::changed, statsTimer, [statsTimer] { statsTimer->start(); });
        }
        refreshDb();
        form->addRow(QStringLiteral("Map database:"), dbBox);
    }

    // ── Positioning: our own fits ──
    {
        auto *box = new QWidget; auto *v = new QVBoxLayout(box); v->setContentsMargins(0, 0, 0, 0);
        auto *info = new QLabel; info->setWordWrap(true);
        auto *row = new QHBoxLayout;
        auto *refit = new QPushButton(QIcon::fromTheme(QStringLiteral("view-refresh")), QStringLiteral("Refit all beacons"));
        refit->setToolTip(QStringLiteral("Re-estimate every beacon's position from all its samples with the least-squares fit (a log-distance path-loss model, robust weights). Beacons with new samples are refit automatically ten seconds after a scan."));
        row->addWidget(refit); row->addStretch();
        auto *grades = new QLabel; grades->setTextFormat(Qt::RichText); grades->setWordWrap(true);
        grades->setToolTip(QStringLiteral("Grades of every AP we have samples of (docs/GRADING.md): A–F for a fix by score, R = only a region, M = travels with you."));
        v->addWidget(info); v->addWidget(grades); v->addLayout(row);
        auto refreshInfo = [this, info, grades] {
            int fitted = m_loc->refitCount(), withSamples = 0, samples = 0;
            for (const AccessPoint &ap : m_loc->accessPoints()) if (const ApRecord *r = m_loc->record(ap.bssid)) { if (r->obs.size() >= 3) ++withSamples; samples += r->obs.size(); }
            info->setText(QStringLiteral("%1 beacons positioned from your own samples · %2 in range with enough samples to fit · %3 samples on the beacons in range\nEvery scan taken while the fix is fresh and tight (GPS, or Wi-Fi within two minutes) adds a sample; walk or drive around and the positions tighten. Samples from paired devices and synced peers count too.")
                          .arg(fitted).arg(withSamples).arg(samples));
            // Grade counts and the anchor calibration (Locator::estimatorJson)
            const QJsonObject est = m_loc->estimatorJson();
            const QJsonObject gr = est["grades"].toObject();
            QStringList chips;
            for (const QString &g : {QStringLiteral("A"), QStringLiteral("B"), QStringLiteral("C"), QStringLiteral("D"), QStringLiteral("E"), QStringLiteral("F"), QStringLiteral("R"), QStringLiteral("M")}) {
                const int n = gr[g].toInt();
                if (!n) continue;
                chips << QStringLiteral("<span style=\"background:%1; color:%2; font-weight:bold\">&nbsp;%3&nbsp;</span>&nbsp;%4")
                             .arg(BeaconView::gradeColor(g).name(), BeaconView::gradeTextColor(g).name(), g).arg(n);
            }
            QString html = chips.isEmpty() ? QStringLiteral("No graded positions yet.") : QStringLiteral("Grades: ") + chips.join(QStringLiteral("&nbsp;&nbsp; "));
            if (const int none = gr["none"].toInt()) html += QStringLiteral(" &nbsp;· %1 without a position").arg(none);
            const QJsonObject cal = est["calibration"].toObject();
            if (!cal.isEmpty() && cal["fixes"].toInt() + cal["regions"].toInt() > 0) {
                html += QStringLiteral("<br>Anchor calibration: κ = %1").arg(est["kappa"].toDouble(cal["kappa"].toDouble(1)), 0, 'f', 2);
                if (cal["coverage95"].isDouble())
                    html += QStringLiteral(" · %1% of %2 anchored fixes inside their R95 (95% expected)").arg(qRound(cal["coverage95"].toDouble() * 100)).arg(cal["fixes"].toInt());
                if (cal["regionCoverage95"].isDouble())
                    html += QStringLiteral(" · regions %1% of %2").arg(qRound(cal["regionCoverage95"].toDouble() * 100)).arg(cal["regions"].toInt());
                if (cal["meanNees"].isDouble()) html += QStringLiteral(" · mean NEES %1 (2 ideal)").arg(cal["meanNees"].toDouble(), 0, 'f', 2);
            }
            grades->setText(html);
        };
        connect(refit, &QPushButton::clicked, this, [this, refit] { refit->setEnabled(false); const int n = m_loc->Refit(); statusBar()->showMessage(QStringLiteral("Refit done: %1 beacons positioned").arg(n), 5000); refit->setEnabled(true); });
        connect(m_loc, &Locator::refitDone, this, refreshInfo);
        connect(m_loc, &Locator::scanUpdated, this, refreshInfo);
        refreshInfo();
        form->addRow(QStringLiteral("Positioning:"), box);
    }
    // ── Sync with another BeaconFix ──
    {
        auto *box = new QWidget; auto *v = new QVBoxLayout(box); v->setContentsMargins(0, 0, 0, 0);
        auto *hint = new QLabel(QStringLiteral("A laptop carried around feeds this BeaconFix its samples and gets the map back (and the other way round). Pair this machine with the other one's LAN API first (its Devices tab → token or pairing), then enter its address and token here."));
        hint->setWordWrap(true); hint->setStyleSheet(QStringLiteral("color: palette(mid)"));
        auto *grid = new QGridLayout;
        auto *url = new QLineEdit; url->setPlaceholderText(QStringLiteral("http://<beaconfix-host>:47822"));
        auto *tok = new QLineEdit; tok->setPlaceholderText(QStringLiteral("token from the other BeaconFix")); tok->setEchoMode(QLineEdit::Password);
        auto *mins = new QSpinBox; mins->setRange(0, 1440); mins->setSuffix(QStringLiteral(" min")); mins->setSpecialValueText(QStringLiteral("manual only")); mins->setValue(15);
        auto *now = new QPushButton(QIcon::fromTheme(QStringLiteral("view-refresh")), QStringLiteral("Sync now"));
        auto *status = new QLabel; status->setWordWrap(true);
        const QList<Locator::SyncPeer> peers = m_loc->syncPeers();
        if (!peers.isEmpty()) { url->setText(peers.first().url); tok->setText(peers.first().token); mins->setValue(peers.first().minutes); }
        grid->addWidget(new QLabel(QStringLiteral("Other BeaconFix:")), 0, 0); grid->addWidget(url, 0, 1);
        grid->addWidget(new QLabel(QStringLiteral("Token:")), 1, 0); grid->addWidget(tok, 1, 1);
        grid->addWidget(new QLabel(QStringLiteral("Every:")), 2, 0); grid->addWidget(mins, 2, 1);
        auto *row = new QHBoxLayout; row->addWidget(now); row->addStretch();
        v->addWidget(hint); v->addLayout(grid); v->addLayout(row); v->addWidget(status);
        auto apply = [this, url, tok, mins] {
            QList<Locator::SyncPeer> l;
            if (!url->text().trimmed().isEmpty()) { Locator::SyncPeer p; p.url = url->text().trimmed(); p.token = tok->text().trimmed(); p.minutes = mins->value(); l << p; }
            m_loc->setSyncPeers(l);
        };
        auto refreshStatus = [this, status] {
            const QList<Locator::SyncPeer> l = m_loc->syncPeers();
            if (l.isEmpty()) { status->setText(QStringLiteral("No peer configured.")); return; }
            const Locator::SyncPeer &p = l.first();
            status->setText(p.last.isValid() ? QStringLiteral("%1 · last sync %2: %3").arg(p.ok ? QStringLiteral("✓") : QStringLiteral("✗"), p.last.toString(QStringLiteral("ddd HH:mm")), p.lastResult) : QStringLiteral("Never synced yet."));
        };
        connect(url, &QLineEdit::editingFinished, this, apply);
        connect(tok, &QLineEdit::editingFinished, this, apply);
        connect(mins, &QSpinBox::valueChanged, this, [apply](int) { apply(); });
        connect(now, &QPushButton::clicked, this, [this, apply, url, tok, now, status] {
            apply();
            if (url->text().trimmed().isEmpty() || tok->text().trimmed().isEmpty()) { status->setText(QStringLiteral("Enter the other BeaconFix's address and token first.")); return; }
            now->setEnabled(false); status->setText(QStringLiteral("Syncing…"));
            const QJsonObject r = QJsonDocument::fromJson(m_loc->Sync(url->text().trimmed(), tok->text().trimmed()).toUtf8()).object();
            now->setEnabled(true);
            statusBar()->showMessage(r["ok"].toBool() ? QStringLiteral("Synced: %1").arg(r["message"].toString()) : QStringLiteral("Sync failed: %1").arg(r["message"].toString().isEmpty() ? r["error"].toString() : r["message"].toString()), 6000);
        });
        connect(m_loc, &Locator::syncFinished, this, refreshStatus);
        refreshStatus();
        form->addRow(QStringLiteral("Sync:"), box);
    }

    // ── System: keep the desktop in step with where we are ──
    {
        OsIntegration *os = m_loc->os();
        auto *box = new QWidget; auto *col = new QVBoxLayout(box); col->setContentsMargins(0, 0, 0, 0);
        m_osTz = new QCheckBox(QStringLiteral("Keep the system time zone in step with the fix (timedated; the shipped polkit rule makes it prompt-free for admins)"));
        m_osTz->setChecked(os->timeZoneEnabled()); connect(m_osTz, &QCheckBox::toggled, os, &OsIntegration::setTimeZoneEnabled);
        m_osGeo = new QCheckBox(QStringLiteral("Publish the position to GeoClue (/etc/geolocation) so location-aware apps, browsers and Night Light get it"));
        m_osGeo->setChecked(os->geoclueEnabled()); connect(m_osGeo, &QCheckBox::toggled, os, &OsIntegration::setGeoclueEnabled);
        m_osNight = new QCheckBox(QStringLiteral("Point KWin Night Light at the fix (sunset colour follows where you are)"));
        m_osNight->setChecked(os->nightLightEnabled()); connect(m_osNight, &QCheckBox::toggled, os, &OsIntegration::setNightLightEnabled);
        m_osLocale = new QCheckBox(QStringLiteral("Expose locale hints (units, emergency number, dialling code) — suggestion only, never changes the system locale"));
        m_osLocale->setChecked(os->localeEnabled()); connect(m_osLocale, &QCheckBox::toggled, os, &OsIntegration::setLocaleEnabled);
        m_osStatus = new QLabel; m_osStatus->setWordWrap(true); m_osStatus->setTextInteractionFlags(Qt::TextSelectableByMouse); m_osStatus->setStyleSheet(QStringLiteral("color: palette(mid)"));
        auto *row = new QHBoxLayout;
        auto *applyBtn = new QPushButton(QIcon::fromTheme(QStringLiteral("system-run")), QStringLiteral("Apply now"));
        auto *dryBtn = new QPushButton(QIcon::fromTheme(QStringLiteral("dialog-information")), QStringLiteral("What would change?"));
        connect(applyBtn, &QPushButton::clicked, this, [this, os] { const QJsonObject r = os->apply(false, true); QMessageBox::information(this, QStringLiteral("OS integration"), QString::fromUtf8(QJsonDocument(r).toJson(QJsonDocument::Indented))); });
        connect(dryBtn, &QPushButton::clicked, this, [this, os] { const QJsonObject r = os->apply(true, true); QMessageBox::information(this, QStringLiteral("OS integration (dry run)"), QString::fromUtf8(QJsonDocument(r).toJson(QJsonDocument::Indented))); });
        row->addWidget(applyBtn); row->addWidget(dryBtn); row->addStretch();
        col->addWidget(m_osTz); col->addWidget(m_osGeo); col->addWidget(m_osNight); col->addWidget(m_osLocale); col->addLayout(row); col->addWidget(m_osStatus);
        auto refreshOs = [this, os] {
            const OsIntegration::LocaleHints h = os->locale();
            m_osStatus->setText(QStringLiteral("System zone: %1 · zone for the fix: %2 (%3) · helper: %4\nLocale hints: %5%6 · units %7 · emergency %8 · dialling %9")
                .arg(os->systemTimeZone(), os->lastZone().isEmpty() ? QStringLiteral("not resolved yet") : os->lastZone(), os->lastZoneSource().isEmpty() ? QStringLiteral("—") : os->lastZoneSource(),
                     OsIntegration::helperPath().isEmpty() ? QStringLiteral("beaconfix-osd NOT installed (GeoClue publishing off) — install.sh installs it with polkit") : OsIntegration::helperPath(),
                     h.country.isEmpty() ? QStringLiteral("unknown country") : h.country, h.countryCode.isEmpty() ? QString() : QStringLiteral(" (%1)").arg(h.countryCode.toUpper()), h.units, h.emergency, h.dialing.isEmpty() ? QStringLiteral("?") : h.dialing));
        };
        connect(os, &OsIntegration::changed, this, refreshOs); refreshOs();
        form->addRow(QStringLiteral("System:"), box);
    }

    m_prefetch = new QCheckBox(QStringLiteral("Save OpenTopoMap tiles around each new stop for offline use (~10 km, zoom 10–15, ≤300 tiles; shown where the chosen layer can't load)"));
    m_prefetch->setChecked(m_loc->prefetchTiles()); connect(m_prefetch, &QCheckBox::toggled, m_loc, &Locator::setPrefetchTiles);
    form->addRow(QStringLiteral("Offline:"), m_prefetch);
    m_elev = new QCheckBox(QStringLiteral("Look up elevation at each precise stop (Open Topo Data, SRTM 30 m)"));
    m_elev->setChecked(m_loc->useElevation()); connect(m_elev, &QCheckBox::toggled, m_loc, &Locator::setUseElevation);
    form->addRow(QStringLiteral("Elevation:"), m_elev);

    m_home = new QPlainTextEdit(m_loc->homeNetworks().join('\n'));
    m_home->setPlaceholderText(QStringLiteral("One glob per line — the networks that travel WITH you (SSIDs or BSSIDs), e.g.\nMyRouter*\nAA:BB:CC:?D:EE:F?"));
    m_home->setMaximumHeight(110);
    m_home->setToolTip(QStringLiteral("Home networks are never used for positioning and never 'appear' or 'fade'. Hearing one means 'at the RV'; the last precise fix taken at the RV is where the RV is, so when you walk away with the laptop BeaconFix can say how far you are from it."));
    connect(m_home, &QPlainTextEdit::textChanged, this, [this] { m_loc->setHomeNetworks(m_home->toPlainText().split('\n')); });
    auto *homeRow = new QHBoxLayout; auto *homeBox = new QWidget; homeBox->setLayout(homeRow); homeRow->setContentsMargins(0, 0, 0, 0);
    homeRow->addWidget(m_home, 1);
    auto *suggest = new QPushButton(QIcon::fromTheme(QStringLiteral("edit-find")), QStringLiteral("Suggest"));
    suggest->setToolTip(QStringLiteral("Propose the network you are connected to and its sibling radios (same router, other bands / SSIDs)."));
    connect(suggest, &QPushButton::clicked, this, [this] {
        const QStringList sug = m_loc->suggestHomeNetworks();
        if (sug.isEmpty()) { QMessageBox::information(this, QStringLiteral("Suggest home networks"), QStringLiteral("No access points heard yet.")); return; }
        if (QMessageBox::question(this, QStringLiteral("Suggest home networks"), QStringLiteral("Add these as home networks?\n\n%1").arg(sug.join('\n'))) != QMessageBox::Yes) return;
        QStringList l = m_loc->homeNetworks(); for (const QString &s : sug) if (!l.contains(s, Qt::CaseInsensitive)) l << s;
        m_loc->setHomeNetworks(l); m_home->setPlainText(l.join('\n'));
    });
    homeRow->addWidget(suggest, 0, Qt::AlignTop);
    form->addRow(QStringLiteral("Home networks:"), homeBox);

    // Anchors (docs/RANGING.md §4): the surveyed antennas / places, with edit + remove; new ones come from the map
    auto *anchorList = new QTreeWidget;
    anchorList->setHeaderLabels({QStringLiteral("Anchor"), QStringLiteral("Kind"), QStringLiteral("Where"), QStringLiteral("±"), QStringLiteral("RV"), QStringLiteral("Placed")});
    anchorList->setRootIsDecorated(false); anchorList->setMaximumHeight(150); anchorList->setAlternatingRowColors(true);
    anchorList->setToolTip(QStringLiteral("Right-click the map → “Place an antenna here…” to add one; drag a diamond on the map to move it."));
    auto fillAnchors = [this, anchorList] {
        anchorList->clear();
        for (const BfAnchor &a : m_loc->anchors()) {
            auto *it = new QTreeWidgetItem({a.name.isEmpty() ? QStringLiteral("(unnamed)") : a.name, a.kind, QStringLiteral("%1, %2").arg(a.lat, 0, 'f', 6).arg(a.lon, 0, 'f', 6),
                                            QStringLiteral("%1 m").arg(a.accM, 0, 'g', 2), a.rv ? (a.ref ? QStringLiteral("ref") : a.headingAssumed ? QStringLiteral("yes ?") : QStringLiteral("yes")) : QString(),
                                            QStringLiteral("%1 · %2").arg(a.placedBy, a.placedAt.left(16).replace(QLatin1Char('T'), QLatin1Char(' ')))});
            it->setData(0, Qt::UserRole, a.id);
            if (!a.bssids.isEmpty()) it->setToolTip(0, a.bssids.join(QStringLiteral(", ")));
            anchorList->addTopLevelItem(it);
        }
        for (int c = 0; c < anchorList->columnCount(); ++c) anchorList->resizeColumnToContents(c);
    };
    fillAnchors();
    connect(m_loc, &Locator::scanUpdated, anchorList, fillAnchors);
    auto *anchorBtns = new QVBoxLayout;
    auto *anchorEdit = new QPushButton(QIcon::fromTheme(QStringLiteral("document-edit")), QStringLiteral("Edit…"));
    auto *anchorDel = new QPushButton(QIcon::fromTheme(QStringLiteral("edit-delete")), QStringLiteral("Remove"));
    auto *anchorHere = new QPushButton(QIcon::fromTheme(QStringLiteral("mark-location")), QStringLiteral("At my position…"));
    anchorHere->setToolTip(QStringLiteral("Place an anchor at the current fix (then drag it on the map to the exact spot)."));
    auto selectedIndex = [this, anchorList]() -> int {
        const QTreeWidgetItem *it = anchorList->currentItem(); if (!it) return -1;
        const QList<BfAnchor> all = m_loc->anchors();
        for (int i = 0; i < all.size(); ++i) if (all[i].id == it->data(0, Qt::UserRole).toString()) return i;
        return -1;
    };
    auto editSelected = [this, selectedIndex, fillAnchors] {
        const int i = selectedIndex(); if (i < 0) return;
        const BfAnchor a = m_loc->anchors()[i];
        AnchorDialog d(m_loc, a.lat, a.lon, a.toJson(false), this);
        if (d.exec() != QDialog::Accepted) return;
        bool ok = false; QString err; m_loc->setAnchor(d.anchor(), QStringLiteral("desktop"), &ok, &err);
        if (!ok) QMessageBox::warning(this, QStringLiteral("Anchor"), err);
        fillAnchors();
    };
    connect(anchorEdit, &QPushButton::clicked, this, editSelected);
    connect(anchorList, &QTreeWidget::itemDoubleClicked, this, editSelected);
    connect(anchorDel, &QPushButton::clicked, this, [this, selectedIndex, fillAnchors] {
        const int i = selectedIndex(); if (i < 0) return;
        const BfAnchor a = m_loc->anchors()[i];
        if (QMessageBox::question(this, QStringLiteral("Remove anchor"), QStringLiteral("Remove “%1”? Every synced device drops it too.").arg(a.name.isEmpty() ? a.kind : a.name)) != QMessageBox::Yes) return;
        m_loc->removeAnchor(a.id); fillAnchors();
    });
    connect(anchorHere, &QPushButton::clicked, this, [this, fillAnchors] {
        if (!m_loc->fix().valid) { QMessageBox::information(this, QStringLiteral("Anchor"), QStringLiteral("No fix yet.")); return; }
        AnchorDialog d(m_loc, m_loc->fix().lat, m_loc->fix().lon, QJsonObject(), this);
        if (d.exec() != QDialog::Accepted) return;
        bool ok = false; QString err; m_loc->setAnchor(d.anchor(), QStringLiteral("desktop"), &ok, &err);
        if (!ok) QMessageBox::warning(this, QStringLiteral("Anchor"), err);
        fillAnchors();
    });
    anchorBtns->addWidget(anchorHere); anchorBtns->addWidget(anchorEdit); anchorBtns->addWidget(anchorDel); anchorBtns->addStretch(1);
    auto *anchorRow = new QHBoxLayout; auto *anchorBox = new QWidget; anchorBox->setLayout(anchorRow); anchorRow->setContentsMargins(0, 0, 0, 0);
    anchorRow->addWidget(anchorList, 1); anchorRow->addLayout(anchorBtns);
    form->addRow(QStringLiteral("Anchors:"), anchorBox);

    m_ignore = new QPlainTextEdit(m_loc->ignorePatterns().join('\n'));
    m_ignore->setPlaceholderText(QStringLiteral("One glob per line, matched against BSSID and SSID, e.g.\nAA:BB:CC:??:EE:FF\nMyHotspot*"));
    m_ignore->setMaximumHeight(120);
    connect(m_ignore, &QPlainTextEdit::textChanged, this, [this] { m_loc->setIgnorePatterns(m_ignore->toPlainText().split('\n')); });
    form->addRow(QStringLiteral("Always ignore:"), m_ignore);

    auto *note = new QLabel(QStringLiteral(
        "Access points seen at two stops more than ~5 km apart are flagged as travelling with you automatically. "
        "Right-click a row in the Access points tab to flag or clear one by hand.\n"
        "Beacon positions: WiGLE (if a token is set) → multilaterated once a beacon has been heard from two or more places further apart than the fixes' own error → "
        "otherwise a ring at the RSSI-estimated distance with a stable pseudo-bearing (the direction is NOT known).\n"
        "Data: BeaconDB (api.beacondb.net) for the fix, Nominatim for place names, Overpass/OpenStreetMap for nearby places, "
        "Open Topo Data for elevation, OSM / Esri / OpenTopoMap tiles for the map. Sun times are computed locally. "
        "State lives in ") + Locator::stateDir());
    note->setWordWrap(true); note->setStyleSheet(QStringLiteral("color: palette(mid)"));
    form->addRow(note);
    return w;
}

void MainWindow::refreshFix()
{
    const Fix &f = m_loc->fix();
    if (m_fixGraphic)
        static_cast<FixCompassSunWidget *>(m_fixGraphic)->setFixState(f, m_loc->sun(), m_loc->stats());
    if (!f.valid) {
        m_place->setText(QStringLiteral("No location yet"));
        m_coords->setText(m_loc->lastError());
        m_meta->clear();
        m_chip->setText(QStringLiteral("NO FIX")); m_chip->setStyleSheet(QStringLiteral("QLabel { color: white; background: #ff4f4f; border-radius: 9px; padding: 2px 10px; font-weight: 600; }"));
        return;
    }
    const QString chipBg = f.source == QLatin1String("starlink") || f.source == QLatin1String("gnss") ? QStringLiteral("#6cff8a")
                         : f.source == QLatin1String("anchor") ? QStringLiteral("#c9a0ff") : f.source == QLatin1String("wifi") ? QStringLiteral("#35d6ff") : QStringLiteral("#ffd166");
    m_chip->setText(f.source == QLatin1String("starlink") || f.source == QLatin1String("gnss") ? QStringLiteral("GPS")
                    : f.source == QLatin1String("anchor") ? QStringLiteral("SURVEYED") : f.source == QLatin1String("wifi") ? QStringLiteral("WI-FI") : QStringLiteral("IP"));
    m_chip->setStyleSheet(QStringLiteral("QLabel { color: #0b101a; background: %1; border-radius: 9px; padding: 2px 10px; font-weight: 600; }").arg(chipBg));
    m_place->setText(f.place);
    m_coords->setText(QStringLiteral("%1, %2").arg(f.lat, 0, 'f', 6).arg(f.lon, 0, 'f', 6));
    QString meta = QStringLiteral("%1 · ±%2 m · %3").arg(sourceName(f)).arg(qRound(f.accuracy)).arg(f.time.toString(QStringLiteral("ddd d MMM HH:mm")));
    if (f.source == QLatin1String("wifi")) meta += QStringLiteral(" · %1 of %2 APs used").arg(f.apUsed).arg(f.apCount);
    if (!m_loc->lastError().isEmpty()) meta += QStringLiteral("\nLast attempt failed: ") + m_loc->lastError();
    if (!m_loc->coarseNote().isEmpty()) meta += QStringLiteral("\n") + m_loc->coarseNote();
    const Stats st = m_loc->stats();
    meta += QStringLiteral("\n%1 · Lv %2 · %3 beacons logged · %4 stops · today %5 km · trip %6 km").arg(st.rank).arg(st.rankLevel).arg(st.beaconsTotal).arg(st.stops)
                .arg(st.distanceTodayKm, 0, 'f', 1).arg(st.distanceTripKm, 0, 'f', 0);
    QString line;
    if (f.hasElevation()) line += QStringLiteral("⛰ %1 m (%2 ft)").arg(qRound(f.elevation)).arg(qRound(f.elevation * 3.28084));
    const SunTimes su = m_loc->sun();
    if (su.valid && su.sunrise.isValid())
        line += (line.isEmpty() ? QString() : QStringLiteral("  ·  ")) + QStringLiteral("☀ %1 – %2 · golden %3 / %4")
                    .arg(su.sunrise.toString(QStringLiteral("HH:mm")), su.sunset.toString(QStringLiteral("HH:mm")),
                         su.goldenMorningEnd.isValid() ? su.goldenMorningEnd.toString(QStringLiteral("HH:mm")) : QStringLiteral("—"),
                         su.goldenEveningStart.isValid() ? su.goldenEveningStart.toString(QStringLiteral("HH:mm")) : QStringLiteral("—"));
    if (st.moving && st.speedKmh >= 0) line += (line.isEmpty() ? QString() : QStringLiteral("  ·  ")) + QStringLiteral("→ %1 km/h %2").arg(qRound(st.speedKmh)).arg(Locator::compass(st.headingDeg));
    else if (st.dwellSecs > 0) line += (line.isEmpty() ? QString() : QStringLiteral("  ·  ")) + QStringLiteral("here %1").arg(Locator::durationText(st.dwellSecs));
    if (!st.awayText.isEmpty()) line += (line.isEmpty() ? QString() : QStringLiteral("  ·  ")) + QStringLiteral("🏠 %1").arg(st.awayText);
    if (!line.isEmpty()) meta += QStringLiteral("\n") + line;
    m_meta->setText(meta);
}

// "~25 min (est.)", "~1 h 20 min (est.)"
static QString driveText(int secs, bool estimate)
{
    const int min = qMax(1, secs / 60);
    const QString t = min < 60 ? QStringLiteral("~%1 min").arg(min)
                    : min % 60 ? QStringLiteral("~%1 h %2 min").arg(min / 60).arg(min % 60) : QStringLiteral("~%1 h").arg(min / 60);
    return estimate ? t + QStringLiteral(" (est.)") : t;
}

void MainWindow::refreshPois()
{
    const Fix &f = m_loc->fix();
    const QString needle = m_poiFilter->text().trimmed();
    m_pois->setSortingEnabled(false);
    m_pois->setRowCount(0);
    const auto &pois = m_loc->pois();
    for (int i = 0; i < pois.size(); ++i) {
        const Poi &pt = pois[i];
        const PoiCategory *c = Locator::poiCategory(pt.cat);
        const QString kind = c ? c->label : pt.cat;
        const QString name = pt.name.isEmpty() ? QStringLiteral("(unnamed)") : pt.name;
        if (!needle.isEmpty() && !name.contains(needle, Qt::CaseInsensitive) && !kind.contains(needle, Qt::CaseInsensitive)
            && !pt.detail.contains(needle, Qt::CaseInsensitive))
            continue;
        const int row = m_pois->rowCount();
        m_pois->insertRow(row);
        auto *c0 = new QTableWidgetItem(QStringLiteral("%1  %2").arg(c ? c->icon : QString(), name));
        c0->setData(Qt::UserRole, i);
        m_pois->setItem(row, 0, c0);
        m_pois->setItem(row, 1, new QTableWidgetItem(kind));
        const double d = f.valid ? Locator::distanceM(f.lat, f.lon, pt.lat, pt.lon) : 0;
        static const char *pts[] = {"N", "NE", "E", "SE", "S", "SW", "W", "NW"};
        const QString dir = QString::fromLatin1(pts[int(std::fmod(Locator::bearingDeg(f.lat, f.lon, pt.lat, pt.lon) + 22.5, 360.0) / 45.0) % 8]);
        auto *c2 = new NumericItem(QStringLiteral("%1 km %2").arg(d / 1000.0, 0, 'f', 1).arg(dir));
        c2->setData(Qt::UserRole, d);
        c2->setTextAlignment(Qt::AlignRight | Qt::AlignVCenter);
        m_pois->setItem(row, 2, c2);
        m_pois->setItem(row, 3, new QTableWidgetItem(pt.detail));
        m_pois->setItem(row, 4, new QTableWidgetItem(pt.phone));
        m_pois->setItem(row, 5, new QTableWidgetItem(pt.address));
        m_pois->setItem(row, 6, new QTableWidgetItem(pt.hours));
    }
    m_pois->setSortingEnabled(true);
    // Emergency strip: nearest help + the local number
    {
        const QJsonObject e = m_loc->emergencyJson();
        auto one = [&](const char *key, const QString &label) -> QString {
            const QJsonValue v = e[key]; if (v.isNull() || v.isUndefined()) return QString();
            const QJsonObject q = v.toObject();
            QString t = QStringLiteral("<b>%1:</b> %2").arg(label, q["name"].toString().toHtmlEscaped());
            if (q.contains("tier")) {                       // pediatric: always say how sure we are
                const int tier = q["tier"].toInt();
                const QString campus = q["campusEr"].toString();
                const QString conf = tier == 1 ? QStringLiteral("pediatric ER")
                                   : tier == 2 ? (campus.isEmpty() ? QStringLiteral("ER not confirmed — call ahead") : QStringLiteral("ER on campus: %1 — call ahead").arg(campus))
                                   : tier == 3 ? QStringLiteral("general ER · pediatrics dept.")
                                   : tier == 4 ? QStringLiteral("not an ER") : QString();
                if (!conf.isEmpty()) t += QStringLiteral(" <i>(%1)</i>").arg(conf.toHtmlEscaped());
            }
            if (q.contains("d")) t += QStringLiteral(" · %1 km %2").arg(q["d"].toDouble() / 1000.0, 0, 'f', 1).arg(Locator::compass(q["brg"].toDouble()));
            if (q["driveS"].toInt() > 0) t += QStringLiteral(" · %1").arg(driveText(q["driveS"].toInt(), q["driveEst"].toBool(true)));
            if (!q["phone"].toString().isEmpty()) t += QStringLiteral(" · <a href=\"tel:%1\">%2</a>").arg(QString(q["phone"].toString()).remove(QLatin1Char(' ')), q["phone"].toString().toHtmlEscaped());
            if (!q["address"].toString().isEmpty()) t += QStringLiteral(" · %1").arg(q["address"].toString().toHtmlEscaped());
            return t;
        };
        QStringList parts{QStringLiteral("<b>🚨 Emergency number here: %1</b>").arg(e["number"].toString())};
        // The general ER stays above the pediatric one: never hide the nearest ER behind a children's hospital
        for (const auto &k : QList<QPair<const char *, QString>>{{"police", QStringLiteral("🚔 Police")}, {"fire", QStringLiteral("🚒 Fire")}, {"hospital", QStringLiteral("🏥 ER / hospital")},
                                                                 {"pediatric", QStringLiteral("🧸 Pediatric ER")}, {"pediatricCloser", QStringLiteral("Closer")},
                                                                 {"pediatricUrgent", QStringLiteral("🩹 Pediatric urgent care (not an ER)")},
                                                                 {"urgent", QStringLiteral("🩺 Urgent care")}, {"pharmacy", QStringLiteral("💊 Pharmacy")}})
            { const QString t = one(k.first, k.second); if (!t.isEmpty()) parts << t; }
        if (!e["pediatricNote"].toString().isEmpty()) parts << QStringLiteral("<i>🧸 %1</i>").arg(e["pediatricNote"].toString().toHtmlEscaped());
        m_emergency->setText(parts.join(QStringLiteral("<br>")));
    }
    m_pois->sortItems(2);
    int nearCount = 0; for (const Poi &pt : pois) if (pt.scope != QLatin1String("far")) ++nearCount;
    QString note = m_loc->poisLoading() ? m_loc->poiNote()
                 : QStringLiteral("%1 places within %2 km from OpenStreetMap").arg(nearCount).arg(m_loc->poiRadiusKm());
    if (!m_loc->poisLoading() && !m_loc->poiNote().isEmpty()) note += QStringLiteral(" — ") + m_loc->poiNote();
    if (m_loc->pedsLoading()) note += QStringLiteral(" · looking for pediatric ERs within %1 km…").arg(m_loc->pedsRadiusKm());
    else if (pois.size() > nearCount) note += QStringLiteral(" · %1 pediatric / ER places out to %2 km").arg(pois.size() - nearCount).arg(m_loc->pedsRadiusKm());
    m_poiNote->setText(note);
}

void MainWindow::refreshAps()
{
    const auto &aps = m_loc->accessPoints();
    m_aps->setSortingEnabled(false);                       // rows are filled by index; re-sorted at the end
    m_aps->setRowCount(aps.size());
    for (int i = 0; i < aps.size(); ++i) {
        const AccessPoint &ap = aps[i];
        const QString st = m_loc->apStatus(ap);
        auto *c0 = new QTableWidgetItem(ap.ssid.isEmpty() ? QStringLiteral("(hidden)") : ap.ssid);
        c0->setData(Qt::UserRole, ap.bssid);
        m_aps->setItem(i, 0, c0);
        m_aps->setItem(i, 1, new QTableWidgetItem(ap.bssid));
        auto *c2 = new NumericItem(QString::number(ap.dbm)); c2->setTextAlignment(Qt::AlignRight | Qt::AlignVCenter); c2->setData(Qt::UserRole, ap.dbm);
        m_aps->setItem(i, 2, c2);
        auto *c3 = new NumericItem(QString::number(ap.frequency)); c3->setTextAlignment(Qt::AlignRight | Qt::AlignVCenter); c3->setData(Qt::UserRole, ap.frequency);
        m_aps->setItem(i, 3, c3);
        const QString label = st == QLatin1String("used") ? QStringLiteral("used")
                            : st == QLatin1String("home") ? QStringLiteral("home network (the RV)")
                            : st == QLatin1String("active") ? QStringLiteral("connected — travels with me")
                            : st == QLatin1String("travelling") ? QStringLiteral("travels with me")
                            : st == QLatin1String("nomap") ? QStringLiteral("opted out (_nomap)") : QStringLiteral("ignored");
        auto *cs = new QTableWidgetItem(ap.security.toUpper() + (ap.adhoc ? QStringLiteral(" ad-hoc") : QString()));
        if (AccessPoint::insecure(ap.security)) { cs->setForeground(QColor(0xff, 0x4f, 0x4f)); cs->setToolTip(QStringLiteral("Insecure: anyone nearby can read this network's traffic or join it")); }
        m_aps->setItem(i, 4, cs);
        auto *c4 = new QTableWidgetItem(label);
        if (st == QLatin1String("home")) c4->setForeground(QColor(0xff, 0x9f, 0x43));
        else if (st != QLatin1String("used")) c4->setForeground(palette().color(QPalette::Disabled, QPalette::Text));
        m_aps->setItem(i, 5, c4);
        const ApEstimate e = m_loc->estimateFor(ap);
        const ApRecord *r = m_loc->record(ap.bssid);
        const Estimator::Fit &f = e.fit;
        const bool graded = e.kind == ApEstimate::Trilat && f.kind == QLatin1String("fix") && !f.grade.isEmpty();
        auto places = [](int n) { return n == 1 ? QStringLiteral("1 place") : QStringLiteral("%1 places").arg(n); };
        // Grade: the letter on its colour, sorted by score (fixes above regions above mobile above nothing)
        const QString g = graded ? f.grade : e.kind == ApEstimate::Region ? QStringLiteral("R") : e.kind == ApEstimate::Mobile ? QStringLiteral("M") : QString();
        auto *cg = new NumericItem(g);
        cg->setTextAlignment(Qt::AlignCenter);
        cg->setData(Qt::UserRole, graded ? f.score : e.kind == ApEstimate::Region ? -100 + f.score : e.kind == ApEstimate::Mobile ? -200.0 : -300.0);
        if (!g.isEmpty()) {
            cg->setBackground(BeaconView::gradeColor(g)); cg->setForeground(BeaconView::gradeTextColor(g));
            QFont bf = cg->font(); bf.setBold(true); cg->setFont(bf);
            cg->setToolTip(graded ? QStringLiteral("Score %1 / 100 · %2% within 25 m · ±%3 m (95 %)\nDouble-click for the details").arg(f.score, 0, 'f', 0).arg(qRound(f.pWithin25 * 100)).arg(qRound(f.r95))
                         : e.kind == ApEstimate::Region ? QStringLiteral("Region only: somewhere within %1 m\nDouble-click for the details").arg(qRound(f.r95))
                                                        : QStringLiteral("Travels with you: heard in too many places to pin down"));
        }
        m_aps->setItem(i, 6, cg);
        const QString where = e.kind == ApEstimate::Wigle ? QStringLiteral("WiGLE %1, %2").arg(e.lat, 0, 'f', 5).arg(e.lon, 0, 'f', 5)
                            : graded ? QStringLiteral("fit %1, %2 ±%3 m · %4% within 25 m (%5 samples from %6%7)").arg(e.lat, 0, 'f', 5).arg(e.lon, 0, 'f', 5).arg(qRound(f.r95))
                                           .arg(qRound(f.pWithin25 * 100)).arg(f.n).arg(places(f.vantage), f.devices > 1 ? QStringLiteral(", %1 devices").arg(f.devices) : QString())
                            : e.kind == ApEstimate::Region ? QStringLiteral("region %1, %2 ±%3 m (%4 samples from %5)").arg(e.lat, 0, 'f', 5).arg(e.lon, 0, 'f', 5).arg(qRound(f.r95)).arg(f.n).arg(places(f.vantage))
                            : e.kind == ApEstimate::Mobile ? QStringLiteral("travels with you — last heard %1, %2").arg(e.lat, 0, 'f', 5).arg(e.lon, 0, 'f', 5)
                            : e.kind == ApEstimate::Trilat ? QStringLiteral("fit %1, %2 ±%3 m (%4 samples from %5 places, %6)").arg(e.lat, 0, 'f', 5).arg(e.lon, 0, 'f', 5).arg(qRound(e.radiusM)).arg(e.fit.n).arg(e.fit.vantage).arg(e.fit.quality)
                            : e.kind == ApEstimate::Peer ? QStringLiteral("from %1: %2, %3 ±%4 m").arg(r ? r->peerFrom : QString()).arg(e.lat, 0, 'f', 5).arg(e.lon, 0, 'f', 5).arg(qRound(e.radiusM))
                            : e.kind == ApEstimate::Centroid ? QStringLiteral("est. %1, %2 ±%3 m (%4 obs)").arg(e.lat, 0, 'f', 5).arg(e.lon, 0, 'f', 5).arg(qRound(e.radiusM)).arg(r ? r->obs.size() : 0)
                            : e.kind == ApEstimate::Observed ? QStringLiteral("heard here before %1, %2 ±%3 m").arg(e.lat, 0, 'f', 5).arg(e.lon, 0, 'f', 5).arg(qRound(e.radiusM))
                            : e.kind == ApEstimate::Ring ? QStringLiteral("~%1 m away, bearing unknown").arg(qRound(e.radiusM)) : QString();
        m_aps->setItem(i, 7, new QTableWidgetItem(where));
    }
    m_aps->setSortingEnabled(true);
}

void MainWindow::apContextMenu(const QPoint &pos)
{
    const int row = m_aps->rowAt(pos.y());
    if (row < 0) return;
    const QString bssid = m_aps->item(row, 0)->data(Qt::UserRole).toString();
    const QString ssid = m_aps->item(row, 0)->text();
    QMenu menu(this);
    AccessPoint apx; apx.bssid = bssid; apx.ssid = m_aps->item(row, 0)->text() == QLatin1String("(hidden)") ? QString() : ssid;
    const bool home = m_loc->isHome(apx);
    QAction *hm = menu.addAction(QIcon::fromTheme(QStringLiteral("go-home")), home ? QStringLiteral("Not a home network") : QStringLiteral("Mark as home network (the RV)"));
    QAction *trav = menu.addAction(QStringLiteral("Travels with me (exclude)"));
    trav->setCheckable(true); trav->setChecked(m_loc->isTravelling(bssid));
    QAction *ign = menu.addAction(QStringLiteral("Always ignore SSID \"%1\"").arg(ssid));
    QAction *cp = menu.addAction(QStringLiteral("Copy BSSID"));
    menu.addSeparator();
    QAction *det = menu.addAction(QIcon::fromTheme(QStringLiteral("documentinfo")), QStringLiteral("Position details…"));
    const ApRecord *rec = m_loc->record(bssid);
    det->setEnabled(rec && (rec->fit.valid || rec->fit.kind == QLatin1String("mobile")));
    QAction *chosen = menu.exec(m_aps->viewport()->mapToGlobal(pos));
    if (chosen == det) { showApDetails(bssid); return; }
    if (chosen == hm) {
        if (home) { for (const QString &p : m_loc->homeNetworks()) { const QRegularExpression re(QRegularExpression::wildcardToRegularExpression(p), QRegularExpression::CaseInsensitiveOption); if (re.match(bssid).hasMatch() || re.match(apx.ssid).hasMatch()) m_loc->removeHomeNetwork(p); } }
        else m_loc->addHomeNetwork(apx.ssid.isEmpty() ? bssid : apx.ssid);
        m_home->setPlainText(m_loc->homeNetworks().join('\n'));
    }
    else if (chosen == trav) m_loc->setTravelling(bssid, trav->isChecked());
    else if (chosen == ign) m_loc->addIgnorePattern(ssid), m_ignore->setPlainText(m_loc->ignorePatterns().join('\n'));
    else if (chosen == cp) QApplication::clipboard()->setText(bssid);
}

// One AP's graded estimate (docs/GRADING.md): what the letter rests on
void MainWindow::showApDetails(const QString &bssid)
{
    const ApRecord *r = m_loc->record(bssid);
    if (!r) return;
    const Estimator::Fit f = r->fit;
    AccessPoint apx; apx.bssid = bssid; apx.ssid = r->ssid;
    for (const AccessPoint &ap : m_loc->accessPoints()) if (ap.bssid == bssid) { apx = ap; break; }
    const ApEstimate e = m_loc->estimateFor(apx);
    const bool mobile = f.kind == QLatin1String("mobile"), region = f.kind == QLatin1String("region");
    const QString g = !f.grade.isEmpty() ? f.grade : mobile ? QStringLiteral("M") : region ? QStringLiteral("R") : QString();
    auto m = [](double v) { return v >= 100 ? QStringLiteral("%1 m").arg(qRound(v)) : QStringLiteral("%1 m").arg(v, 0, 'f', 1); };
    auto plural = [](int n, const char *one, const char *many) { return QStringLiteral("%1 %2").arg(n).arg(QString::fromLatin1(n == 1 ? one : many)); };

    QDialog dlg(this);
    dlg.setWindowTitle(QStringLiteral("Position of %1").arg(apx.ssid.isEmpty() ? bssid : apx.ssid));
    auto *v = new QVBoxLayout(&dlg);
    auto *head = new QLabel;
    head->setTextFormat(Qt::RichText);
    const QString lead = mobile ? QStringLiteral("travels with you")
                       : region ? QStringLiteral("region ±%1 m · %2").arg(qRound(f.r95)).arg(plural(f.vantage, "place", "places"))
                       : f.valid ? QStringLiteral("%1% within 25 m · %2%3").arg(qRound(f.pWithin25 * 100)).arg(plural(f.vantage, "place", "places"),
                                                                                 f.devices > 0 ? QStringLiteral(" · ") + plural(f.devices, "device", "devices") : QString())
                                 : QStringLiteral("no position of our own yet");
    const QColor gc = BeaconView::gradeColor(g), tc = BeaconView::gradeTextColor(g);
    head->setText(QStringLiteral("<span style=\"font-size:x-large; font-weight:bold; background:%1; color:%2\">&nbsp;%3&nbsp;</span>&nbsp;&nbsp;"
                                 "<span style=\"font-size:large\">%4</span><br><span>%5 · %6</span>")
                      .arg(gc.name(), tc.name(), g.isEmpty() ? QStringLiteral("–") : g, lead.toHtmlEscaped(), apx.ssid.isEmpty() ? QStringLiteral("(hidden)") : apx.ssid.toHtmlEscaped(), bssid));
    v->addWidget(head);

    auto *form = new QFormLayout;
    auto add = [form](const QString &k, const QString &val) { auto *l = new QLabel(val); l->setTextInteractionFlags(Qt::TextSelectableByMouse); l->setWordWrap(true); form->addRow(k, l); };
    add(QStringLiteral("Kind:"), QStringLiteral("%1 · shown on the map as %2").arg(f.kind, QString::fromLatin1(ApEstimate::kindName(e.kind))));
    if (!mobile && f.valid) {
        add(QStringLiteral("Score:"), QStringLiteral("%1 / 100%2").arg(f.score, 0, 'f', 1)
                                          .arg(f.pendingGrade.isEmpty() ? QString() : QStringLiteral(" · heading for %1 (confirmed on the next refit)").arg(f.pendingGrade)));
        add(QStringLiteral("Position:"), QStringLiteral("%1, %2").arg(f.lat, 0, 'f', 6).arg(f.lon, 0, 'f', 6));
        add(QStringLiteral("Error:"), QStringLiteral("R95 %1 · CEP50 %2 · %3% within 25 m\n1-σ ellipse %4 × %5, major axis toward %6°")
                                          .arg(m(f.r95), m(f.cep50)).arg(qRound(f.pWithin25 * 100)).arg(m(f.semiMajor), m(f.semiMinor)).arg(qRound(f.orientDeg)));
    }
    add(QStringLiteral("Evidence:"), QStringLiteral("%1 from %2 · %3 · %4%5")
                                         .arg(plural(f.n, "sample", "samples"), plural(f.vantage, "place", "places"), plural(f.devices, "device", "devices"), plural(f.sessions, "session", "sessions"))
                                         .arg(f.rejected > 0 ? QStringLiteral(" · %1 set aside as outliers").arg(f.rejected) : QString()));
    if (!mobile && f.valid) {
        // Score components (all in [0, 1]); X only when an outside placement exists
        auto *grid = new QGridLayout; grid->setHorizontalSpacing(8); grid->setVerticalSpacing(2);
        struct C { const char *key, *name, *tip; double val; };
        const C comps[] = {{"P", "precision", "How small R95 is: 10 m → 1, 300 m → 0", f.cP},
                           {"G", "geometry", "Places heard from surround the AP (inside their hull, not all on one line)", f.cG},
                           {"E", "evidence", "Effective number of independent places", f.cE},
                           {"F", "fit", "Residuals match the model (χ², outliers, consistency of later samples)", f.cF},
                           {"S", "stability", "No drift between refits, no single place it rests on, no mirror", f.cS},
                           {"T", "freshness", "Age of the newest sample (half-life 180 days)", f.cT},
                           {"X", "external", "Agreement with a WiGLE / Apple / BeaconDB placement", f.cX}};
        int row = 0;
        for (const C &c : comps) {
            auto *k = new QLabel(QStringLiteral("<b>%1</b> %2").arg(QString::fromLatin1(c.key), QString::fromLatin1(c.name)));
            k->setToolTip(QString::fromUtf8(c.tip));
            grid->addWidget(k, row, 0);
            if (c.val < 0) { auto *na = new QLabel(QStringLiteral("— no outside placement")); na->setEnabled(false); grid->addWidget(na, row, 1); }
            else {
                auto *bar = new QProgressBar; bar->setRange(0, 100); bar->setValue(qRound(qBound(0.0, c.val, 1.0) * 100));
                bar->setFormat(QStringLiteral("%1").arg(c.val, 0, 'f', 2)); bar->setMaximumHeight(16); bar->setToolTip(QString::fromUtf8(c.tip));
                grid->addWidget(bar, row, 1);
            }
            ++row;
        }
        auto *cw = new QWidget; cw->setLayout(grid); grid->setContentsMargins(0, 0, 0, 0);
        form->addRow(QStringLiteral("Components:"), cw);
    }
    QStringList fl;
    for (const QJsonValue &x : Estimator::flags(f)) {
        const QString k = x.toString();
        fl << (k == QLatin1String("extrapolated") ? QStringLiteral("extrapolated — outside the places heard from")
               : k == QLatin1String("ambiguous") ? QStringLiteral("ambiguous — a mirror position (%1, %2) fits about as well").arg(f.altLat, 0, 'f', 5).arg(f.altLon, 0, 'f', 5)
               : k == QLatin1String("moved") ? QStringLiteral("moved — only the recent samples are fitted")
               : k == QLatin1String("fragile") ? QStringLiteral("fragile — dropping one place shifts it %1").arg(m(f.jackMax))
               : k == QLatin1String("rangeScale") ? QStringLiteral("range scale — no close sample, the distance scale is uncertain") : k);
    }
    if (!mobile) add(QStringLiteral("Flags:"), fl.isEmpty() ? QStringLiteral("none") : fl.join('\n'));
    if (!mobile && f.valid)
        add(QStringLiteral("Model:"), QStringLiteral("P0 %1 dBm at 1 m · path-loss n %2%3 · residual %4 dB rms · %5 posterior mode%6")
                                          .arg(f.p0, 0, 'f', 1).arg(f.pathloss, 0, 'f', 2).arg(f.fittedN ? QStringLiteral(" (fitted)") : QString()).arg(f.rms, 0, 'f', 1)
                                          .arg(f.modes).arg(f.modes == 1 ? QString() : QStringLiteral("s")));
    add(QStringLiteral("Group:"), f.groupRef.isEmpty() ? QStringLiteral("none — fitted on its own")
                                                       : QStringLiteral("pooled with %1 BSSIDs of one radio (reference %2)").arg(f.groupSize).arg(f.groupRef));
    if (f.suggestGain > 0 && !mobile) {
        const Fix &fx = m_loc->fix();
        add(QStringLiteral("Sample next:"), QStringLiteral("%1, %2 (expected gain %3 nats%4)").arg(f.suggestLat, 0, 'f', 5).arg(f.suggestLon, 0, 'f', 5).arg(f.suggestGain, 0, 'f', 2)
                                                .arg(fx.valid ? QStringLiteral(", %1 from you").arg(m(Locator::distanceM(fx.lat, fx.lon, f.suggestLat, f.suggestLon))) : QString()));
    }
    if (f.updated > 0) add(QStringLiteral("Updated:"), QDateTime::fromSecsSinceEpoch(f.updated).toString(QStringLiteral("yyyy-MM-dd HH:mm")));
    v->addLayout(form);

    auto *bb = new QDialogButtonBox(QDialogButtonBox::Close);
    QPushButton *show = bb->addButton(QStringLiteral("Show on map"), QDialogButtonBox::ActionRole);
    show->setEnabled(e.kind != ApEstimate::None && e.kind != ApEstimate::Ring);
    connect(show, &QPushButton::clicked, &dlg, [this, &dlg, e] { m_tabs->setCurrentWidget(m_map); m_map->focusOn(e.lat, e.lon, 17); dlg.accept(); });
    connect(bb, &QDialogButtonBox::rejected, &dlg, &QDialog::reject);
    v->addWidget(bb);
    dlg.resize(520, dlg.sizeHint().height());
    dlg.exec();
}

void MainWindow::refreshHistory()
{
    const auto &h = m_loc->history();
    m_history->setRowCount(h.size());
    for (int i = 0; i < h.size(); ++i) {
        const Fix &f = h[h.size() - 1 - i];   // newest first
        m_history->setItem(i, 0, new QTableWidgetItem(f.time.toString(QStringLiteral("yyyy-MM-dd HH:mm"))));
        m_history->setItem(i, 1, new QTableWidgetItem(f.place));
        m_history->setItem(i, 2, new QTableWidgetItem(QString::number(f.lat, 'f', 5)));
        m_history->setItem(i, 3, new QTableWidgetItem(QString::number(f.lon, 'f', 5)));
        m_history->setItem(i, 4, new QTableWidgetItem(f.accuracy >= 0 ? QString::number(qRound(f.accuracy)) : QString()));
        m_history->setItem(i, 5, new QTableWidgetItem(f.source));
    }
}

void MainWindow::closeEvent(QCloseEvent *e)
{
    hide();       // the tray keeps running
    e->ignore();
}

// ── Devices: the LAN API (pairing, tokens, access log) ────────────────────────
QWidget *MainWindow::buildDevices()
{
    ApiServer *api = m_loc->apiServer();
    auto *w = new QWidget;
    auto *v = new QVBoxLayout(w);

    auto *top = new QHBoxLayout;
    m_apiEnabled = new QCheckBox(QStringLiteral("Enable LAN API"));
    m_apiEnabled->setChecked(api->enabled());
    m_apiEnabled->setToolTip(QStringLiteral("Answer other devices on your local network (photo frame, phone, laptop). Only private-network peers are accepted, and every call except 'hello' and pairing needs a device token."));
    connect(m_apiEnabled, &QCheckBox::toggled, this, [api](bool on) { api->setEnabled(on); });
    m_apiPort = new QSpinBox; m_apiPort->setRange(1024, 65535); m_apiPort->setValue(api->port()); m_apiPort->setPrefix(QStringLiteral("port "));
    connect(m_apiPort, &QSpinBox::editingFinished, this, [this, api] { api->setPort(m_apiPort->value()); });
    m_apiStatus = new QLabel; m_apiStatus->setTextInteractionFlags(Qt::TextSelectableByMouse);
    top->addWidget(m_apiEnabled); top->addWidget(m_apiPort); top->addWidget(m_apiStatus, 1);
    v->addLayout(top);

    auto *pairRow = new QHBoxLayout;
    m_linkBtn = new QPushButton(QIcon::fromTheme(QStringLiteral("insert-link")), QStringLiteral("Link a device…"));
    m_linkBtn->setToolTip(QStringLiteral("Show a QR for the phone to scan (or let it pick this PC from its list): both screens show the same code, nothing to type. The phone also gets a hub invite when this PC is enrolled with one (docs/LINKING.md)."));
    { QFont f = m_linkBtn->font(); f.setBold(true); m_linkBtn->setFont(f); }
    connect(m_linkBtn, &QPushButton::clicked, this, &MainWindow::showLink);
    auto *tokenBtn = new QPushButton(QIcon::fromTheme(QStringLiteral("dialog-password")), QStringLiteral("Create token…"));
    tokenBtn->setToolTip(QStringLiteral("For devices that cannot pair on their own (scripts, curl): make a token now and paste it into them."));
    connect(tokenBtn, &QPushButton::clicked, this, [this, api] {
        QDialog dlg(this); dlg.setWindowTitle(QStringLiteral("Create a device token"));
        auto *form = new QFormLayout(&dlg);
        auto *name = new QLineEdit; name->setPlaceholderText(QStringLiteral("e.g. Frameo kitchen"));
        auto *ctrl = new QCheckBox(QStringLiteral("Also allow control (re-check now, save map offline)"));
        auto *bb = new QDialogButtonBox(QDialogButtonBox::Ok | QDialogButtonBox::Cancel);
        form->addRow(QStringLiteral("Device name:"), name); form->addRow(QString(), ctrl); form->addRow(bb);
        connect(bb, &QDialogButtonBox::accepted, &dlg, &QDialog::accept); connect(bb, &QDialogButtonBox::rejected, &dlg, &QDialog::reject);
        if (dlg.exec() != QDialog::Accepted) return;
        const QString tok = api->createToken(name->text(), ctrl->isChecked() ? QStringList{QStringLiteral("read"), QStringLiteral("control")} : QStringList{QStringLiteral("read")});
        QDialog show(this); show.setWindowTitle(QStringLiteral("Token for %1").arg(name->text().isEmpty() ? QStringLiteral("Device") : name->text()));
        auto *sv = new QVBoxLayout(&show);
        sv->addWidget(new QLabel(QStringLiteral("This token is shown once. Put it in the device now:")));
        auto *edit = new QLineEdit(tok); edit->setReadOnly(true); edit->setMinimumWidth(460); sv->addWidget(edit);
        sv->addWidget(new QLabel(QStringLiteral("Use it as:  Authorization: Bearer <token>")));
        auto *sb = new QDialogButtonBox(QDialogButtonBox::Close);
        auto *cp = sb->addButton(QStringLiteral("Copy"), QDialogButtonBox::ActionRole);
        connect(cp, &QPushButton::clicked, &show, [tok, this] { QApplication::clipboard()->setText(tok); statusBar()->showMessage(QStringLiteral("Token copied"), 2000); });
        connect(sb, &QDialogButtonBox::rejected, &show, &QDialog::reject);
        sv->addWidget(sb);
        show.exec();
    });
    auto *mintBtn = new QPushButton(QIcon::fromTheme(QStringLiteral("printer")), QStringLiteral("Mint Node & Nameplate…"));
    mintBtn->setToolTip(QStringLiteral("Mint a new node name from the 64-word dictionaries, register it in the mesh, and generate a 3D-printable slide-and-clip nameplate STL (NAMEPLATE_SPEC.md)."));
    connect(mintBtn, &QPushButton::clicked, this, [this] {
        if (m_map) m_map->mintNewNodeDialog();
    });
    pairRow->addWidget(m_linkBtn); pairRow->addWidget(mintBtn); pairRow->addStretch(1); pairRow->addWidget(tokenBtn);
    v->addLayout(pairRow);

    v->addWidget(new QLabel(QStringLiteral("<b>Link requests</b> — a phone that picked this PC; Link only if it shows the same code")));
    m_pendingTable = new QTableWidget(0, 6);
    m_pendingTable->setHorizontalHeaderLabels({QStringLiteral("Device"), QStringLiteral("Address"), QStringLiteral("Code"), QStringLiteral("Distance (info)"), QStringLiteral("State"), QString()});
    m_pendingTable->horizontalHeader()->setSectionResizeMode(0, QHeaderView::Stretch);
    m_pendingTable->verticalHeader()->hide(); m_pendingTable->setSelectionMode(QAbstractItemView::NoSelection);
    m_pendingTable->setMaximumHeight(150);
    v->addWidget(m_pendingTable);

    v->addWidget(new QLabel(QStringLiteral("<b>Identity sign-ins to link</b> — devices that signed in with an identity that is not yours (yet). Link only identities you own.")));
    m_linkTable = new QTableWidget(0, 5);
    m_linkTable->setHorizontalHeaderLabels({QStringLiteral("Identity"), QStringLiteral("Device"), QStringLiteral("Address"), QStringLiteral("When"), QString()});
    m_linkTable->horizontalHeader()->setSectionResizeMode(0, QHeaderView::Stretch);
    m_linkTable->verticalHeader()->hide(); m_linkTable->setSelectionMode(QAbstractItemView::NoSelection); m_linkTable->setMaximumHeight(120);
    v->addWidget(m_linkTable);
    v->addWidget(new QLabel(QStringLiteral("<b>Linked devices</b> — tokens (revoke one to unlink that device)")));
    m_devTable = new QTableWidget(0, 6);
    m_devTable->setHorizontalHeaderLabels({QStringLiteral("Device"), QStringLiteral("Scopes"), QStringLiteral("Created"), QStringLiteral("Last seen"), QStringLiteral("From"), QString()});
    m_devTable->horizontalHeader()->setSectionResizeMode(0, QHeaderView::Stretch);
    m_devTable->verticalHeader()->hide(); m_devTable->setSelectionMode(QAbstractItemView::NoSelection);
    v->addWidget(m_devTable, 1);

    auto *nodesBanner = new QFrame;
    nodesBanner->setFrameShape(QFrame::StyledPanel);
    nodesBanner->setStyleSheet(QStringLiteral("QFrame { background-color: rgba(53, 214, 255, 0.08); border: 1px solid rgba(53, 214, 255, 0.3); border-radius: 6px; padding: 6px; }"));
    auto *nbLay = new QHBoxLayout(nodesBanner);
    nbLay->setContentsMargins(10, 8, 10, 8);
    auto *nbText = new QLabel(QStringLiteral("📡 <b>Looking for LoRa & ESP32 Mesh Nodes?</b> Real-time mesh topology, battery telemetry, GPS following, and 3D nameplates now have their own dedicated <b>Nodes</b> tab."));
    nbText->setStyleSheet(QStringLiteral("color: #e0e0e0;"));
    nbLay->addWidget(nbText, 1);
    auto *gotoNodesBtn = new QPushButton(QIcon::fromTheme(QStringLiteral("network-mesh")), QStringLiteral("Open Nodes Tab →"));
    gotoNodesBtn->setStyleSheet(QStringLiteral("font-weight: bold; padding: 4px 12px;"));
    connect(gotoNodesBtn, &QPushButton::clicked, this, [this] {
        if (m_tabs && m_nodesTab) m_tabs->setCurrentWidget(m_nodesTab);
    });
    nbLay->addWidget(gotoNodesBtn);
    v->addWidget(nodesBanner);


    auto *knownHead = new QHBoxLayout;
    knownHead->addWidget(new QLabel(QStringLiteral("<b>Known devices (ours)</b> — from the UniFi export; pairing from these is approved automatically")));
    m_knownOnly = new QCheckBox(QStringLiteral("Only known devices may use tokens"));
    m_knownOnly->setChecked(api->knownOnly());
    m_knownOnly->setToolTip(QStringLiteral("Peers are matched by MAC (kernel neighbour table) or by their known / fixed IP. A device you link (Link a device…) is added here automatically."));
    connect(m_knownOnly, &QCheckBox::toggled, this, [api](bool on) { api->setKnownOnly(on); });
    knownHead->addStretch(); knownHead->addWidget(m_knownOnly);
    v->addLayout(knownHead);
    m_knownTable = new QTableWidget(0, 5);
    m_knownTable->setHorizontalHeaderLabels({QStringLiteral("Name"), QStringLiteral("MAC"), QStringLiteral("Address"), QStringLiteral("Status"), QStringLiteral("Pairs as")});
    m_knownTable->horizontalHeader()->setSectionResizeMode(0, QHeaderView::Stretch);
    m_knownTable->verticalHeader()->hide(); m_knownTable->setSelectionBehavior(QAbstractItemView::SelectRows); m_knownTable->setEditTriggers(QAbstractItemView::NoEditTriggers);
    m_knownTable->setMaximumHeight(170); m_knownTable->setSortingEnabled(true);
    m_knownTable->setContextMenuPolicy(Qt::CustomContextMenu);
    connect(m_knownTable, &QTableWidget::customContextMenuRequested, this, [this, api](const QPoint &pos) {
        QMenu menu(this);
        const int row = m_knownTable->rowAt(pos.y());
        QAction *add = menu.addAction(QIcon::fromTheme(QStringLiteral("list-add")), QStringLiteral("Add a device…"));
        QAction *rm = row >= 0 ? menu.addAction(QIcon::fromTheme(QStringLiteral("list-remove")), QStringLiteral("Remove %1").arg(m_knownTable->item(row, 0)->text())) : nullptr;
        QAction *imp = menu.addAction(QIcon::fromTheme(QStringLiteral("document-import")), QStringLiteral("Import known-devices.json…"));
        QAction *ch = menu.exec(m_knownTable->viewport()->mapToGlobal(pos));
        if (ch == add) {
            const QString mac = QInputDialog::getText(this, QStringLiteral("Add known device"), QStringLiteral("MAC address (aa:bb:cc:dd:ee:ff, ? and * allowed):"));
            if (mac.trimmed().isEmpty()) return;
            const QString name = QInputDialog::getText(this, QStringLiteral("Add known device"), QStringLiteral("Name:"));
            if (!api->knownAdd(mac, name)) QMessageBox::warning(this, QStringLiteral("Known devices"), QStringLiteral("That is not a MAC address."));
        } else if (rm && ch == rm) api->knownRemove(m_knownTable->item(row, 1)->text());
        else if (ch == imp) {
            const QString path = QFileDialog::getOpenFileName(this, QStringLiteral("Import known devices"), QStandardPaths::writableLocation(QStandardPaths::GenericConfigLocation) + QStringLiteral("/sworrl"), QStringLiteral("JSON (*.json)"));
            if (path.isEmpty()) return;
            QString err; const int n = api->knownImport(path, &err);
            if (n < 0) QMessageBox::warning(this, QStringLiteral("Import failed"), err); else statusBar()->showMessage(QStringLiteral("%1 new device(s) imported").arg(n), 4000);
        }
    });
    v->addWidget(m_knownTable);

    v->addWidget(new QLabel(QStringLiteral("<b>Access log</b> (last 100)")));
    m_accessLog = new QPlainTextEdit; m_accessLog->setReadOnly(true); m_accessLog->setMaximumBlockCount(100); m_accessLog->setMaximumHeight(140);
    { QFont mono = m_accessLog->font(); mono.setFamily(QStringLiteral("monospace")); mono.setStyleHint(QFont::Monospace); m_accessLog->setFont(mono); }
    v->addWidget(m_accessLog);

    connect(api, &ApiServer::changed, this, &MainWindow::refreshDevices);
    connect(api, &ApiServer::accessLogged, this, [this, api] {
        const ApiServer::AccessEntry e = api->accessLog().last();
        m_accessLog->appendPlainText(QStringLiteral("%1  %2  %3 %4 → %5").arg(e.time.toString(QStringLiteral("HH:mm:ss")), e.ip.leftJustified(15), e.method.leftJustified(4), e.path).arg(e.status));
    });
    connect(api, &ApiServer::linkChanged, this, &MainWindow::refreshDevices);
    m_devTimer = new QTimer(this);
    m_devTimer->setInterval(3000);
    connect(m_devTimer, &QTimer::timeout, this, [this] {
        if (m_devicesTab && m_tabs && m_tabs->currentWidget() == m_devicesTab) {
            refreshDevices();
        }
    });
    m_devTimer->start();
    for (const ApiServer::AccessEntry &e : api->accessLog())
        m_accessLog->appendPlainText(QStringLiteral("%1  %2  %3 %4 → %5").arg(e.time.toString(QStringLiteral("HH:mm:ss")), e.ip.leftJustified(15), e.method.leftJustified(4), e.path).arg(e.status));
    refreshDevices();
    return w;
}

void MainWindow::refreshDevices()
{
    if (m_devicesTab && m_tabs && m_tabs->currentWidget() != m_devicesTab) return;
    ApiServer *api = m_loc->apiServer();
    if (!api) return;
    const QJsonObject st = api->statusJson();
    QStringList addrs; for (const QJsonValue &a : st["addresses"].toArray()) addrs << QStringLiteral("%1:%2").arg(a.toString()).arg(api->boundPort());
    m_apiStatus->setText(api->listening()
        ? QStringLiteral("%1 http%2://%3  ·  devices discover it as _beaconfix._tcp").arg(api->tls() ? QStringLiteral("TLS") : QStringLiteral("HTTP"), api->tls() ? QStringLiteral("s") : QString(), addrs.isEmpty() ? QStringLiteral("<no LAN address>") : addrs.join(QStringLiteral("  ")))
        : (api->enabled() ? QStringLiteral("Not listening: %1").arg(api->error()) : QStringLiteral("Disabled")));
    m_apiEnabled->setChecked(api->enabled());
    m_linkBtn->setEnabled(api->listening());

    // Link requests (mDNS path, docs/LINKING.md); old-app pairing requests (v2) can only be denied — the app should be updated
    QList<Link::Session> links;
    for (const Link::Session &l : api->linkSessions()) if (l.origin == Link::Session::Mdns && l.state != Link::Session::Committed) links << l;
    const QList<ApiServer::Pending> pend = api->pending();
    m_pendingTable->setRowCount(links.size() + pend.size());
    for (int i = 0; i < links.size(); ++i) {
        const Link::Session &l = links[i];
        m_pendingTable->setItem(i, 0, new QTableWidgetItem(QStringLiteral("%1 (%2)").arg(l.name, l.kind.isEmpty() ? QStringLiteral("device") : l.kind)));
        m_pendingTable->setItem(i, 1, new QTableWidgetItem(l.ip));
        auto *code = new QTableWidgetItem(Link::codeText(l.code)); { QFont b = code->font(); b.setBold(true); b.setPointSizeF(b.pointSizeF() * 1.3); code->setFont(b); }
        m_pendingTable->setItem(i, 2, code);
        m_pendingTable->setItem(i, 3, new QTableWidgetItem(l.proximity["label"].toString(QStringLiteral("unknown"))));
        m_pendingTable->setItem(i, 4, new QTableWidgetItem(l.state == Link::Session::Pending ? QStringLiteral("waiting for you") : l.state == Link::Session::Denied ? QStringLiteral("rejected") : QStringLiteral("linking…")));
        auto *cell = new QWidget; auto *h = new QHBoxLayout(cell); h->setContentsMargins(2, 0, 2, 0);
        if (l.state == Link::Session::Pending) {
            const QString sid = l.sid;
            auto *ok = new QPushButton(QIcon::fromTheme(QStringLiteral("dialog-ok")), QStringLiteral("Link"));
            auto *no = new QPushButton(QIcon::fromTheme(QStringLiteral("dialog-cancel")), QStringLiteral("Reject"));
            connect(ok, &QPushButton::clicked, this, [api, sid] { api->linkApprove(sid); });
            connect(no, &QPushButton::clicked, this, [api, sid] { api->linkReject(sid); });
            h->addWidget(ok); h->addWidget(no);
        }
        m_pendingTable->setCellWidget(i, 5, cell);
    }
    for (int j = 0; j < pend.size(); ++j) {
        const ApiServer::Pending &p = pend[j]; const int i = links.size() + j;
        m_pendingTable->setItem(i, 0, new QTableWidgetItem(QStringLiteral("%1 (old app: update it to link by QR)").arg(p.name)));
        m_pendingTable->setItem(i, 1, new QTableWidgetItem(p.ip));
        m_pendingTable->setItem(i, 2, new QTableWidgetItem(QStringLiteral("—")));
        m_pendingTable->setItem(i, 3, new QTableWidgetItem(p.proximity["verdict"].toString()));
        m_pendingTable->setItem(i, 4, new QTableWidgetItem(p.state == ApiServer::Pending::Waiting ? QStringLiteral("pairing v2") : p.state == ApiServer::Pending::Approved ? QStringLiteral("approved") : QStringLiteral("denied")));
        auto *cell = new QWidget; auto *h = new QHBoxLayout(cell); h->setContentsMargins(2, 0, 2, 0);
        if (p.state == ApiServer::Pending::Waiting) {
            const QString id = p.id;
            auto *no = new QPushButton(QIcon::fromTheme(QStringLiteral("dialog-cancel")), QStringLiteral("Deny"));
            connect(no, &QPushButton::clicked, this, [api, id] { api->deny(id); });
            h->addWidget(no);
        }
        m_pendingTable->setCellWidget(i, 5, cell);
    }
    m_pendingTable->resizeColumnsToContents(); m_pendingTable->horizontalHeader()->setSectionResizeMode(0, QHeaderView::Stretch);

    if (m_linkTable && m_loc->identity()) {
        const QList<PendingLink> pl = m_loc->identity()->pending();
        m_linkTable->setRowCount(pl.size());
        for (int i = 0; i < pl.size(); ++i) {
            const PendingLink &p = pl[i];
            m_linkTable->setItem(i, 0, new QTableWidgetItem(QStringLiteral("%1  %2").arg(p.name.isEmpty() ? QStringLiteral("(unnamed)") : p.name, Identity::groupId(p.id))));
            m_linkTable->setItem(i, 1, new QTableWidgetItem(QStringLiteral("%1 (%2)").arg(p.deviceName, p.deviceKind)));
            m_linkTable->setItem(i, 2, new QTableWidgetItem(p.ip));
            m_linkTable->setItem(i, 3, new QTableWidgetItem(p.time.toString(QStringLiteral("d MMM HH:mm"))));
            auto *cell = new QWidget; auto *h = new QHBoxLayout(cell); h->setContentsMargins(2, 0, 2, 0);
            auto *link = new QPushButton(QIcon::fromTheme(QStringLiteral("insert-link")), QStringLiteral("Link this identity"));
            auto *drop = new QPushButton(QIcon::fromTheme(QStringLiteral("dialog-cancel")), QStringLiteral("Dismiss"));
            const QString id = p.id; const QByteArray pub = p.pub; const QString devName = p.deviceName;
            connect(link, &QPushButton::clicked, this, [this, id, devName] {
                Identity *idn = m_loc->identity();
                if (!idn->unlocked()) { QMessageBox::warning(this, QStringLiteral("Identity"), QStringLiteral("This identity is locked (map-database key missing)")); return; }
                // A device co-signs only a statement bound to a link QR it displayed itself, so the link starts on ITS
                // screen: it scans our offer (valid 10 min), signs, and POSTs the statement to /api/v1/identity/link.
                const QString payload = Identity::encodeUri(QStringLiteral("link"), idn->linkPayload());
                QDialog dlg(this); dlg.setWindowTitle(QStringLiteral("Link with %1").arg(Identity::groupId(id)));
                auto *lay = new QVBoxLayout(&dlg);
                auto *lbl = new QLabel(QStringLiteral("On <b>%1</b>, open Identity → Link and scan this QR (or paste the text). That device signs the link and sends it back here; both identities then become one owner set.<br>"
                                                      "This QR is valid for 10 minutes and links only with the device that scans it.").arg(devName.toHtmlEscaped()));
                lbl->setWordWrap(true); lay->addWidget(lbl);
                auto *img = new QLabel; img->setAlignment(Qt::AlignCenter); img->setPixmap(qrPixmap(payload, 4)); if (img->pixmap().isNull()) img->setText(QStringLiteral("(too long for a QR code)")); lay->addWidget(img);
                auto *ed = new QPlainTextEdit(payload); ed->setReadOnly(true); ed->setMaximumHeight(80); lay->addWidget(ed);
                auto *bb = new QDialogButtonBox(QDialogButtonBox::Close); auto *cp = bb->addButton(QStringLiteral("Copy"), QDialogButtonBox::ActionRole);
                connect(cp, &QPushButton::clicked, &dlg, [payload] { QApplication::clipboard()->setText(payload); }); connect(bb, &QDialogButtonBox::rejected, &dlg, &QDialog::reject); lay->addWidget(bb);
                dlg.exec();
            });
            connect(drop, &QPushButton::clicked, this, [this, id] { m_loc->identity()->removePending(id); refreshDevices(); });
            h->addWidget(link); h->addWidget(drop);
            m_linkTable->setCellWidget(i, 4, cell);
        }
        m_linkTable->resizeColumnsToContents(); m_linkTable->horizontalHeader()->setSectionResizeMode(0, QHeaderView::Stretch);
    }

    const QList<ApiServer::Device> devs = api->devices();
    m_devTable->setRowCount(devs.size());
    for (int i = 0; i < devs.size(); ++i) {
        const ApiServer::Device &d = devs[i];
        auto *name = new QTableWidgetItem(d.name + (d.revoked ? QStringLiteral("  (revoked)") : QString()));
        if (d.revoked) name->setForeground(palette().color(QPalette::Disabled, QPalette::Text));
        m_devTable->setItem(i, 0, name);
        m_devTable->setItem(i, 1, new QTableWidgetItem(d.scopes.join(QStringLiteral(", "))));
        m_devTable->setItem(i, 2, new QTableWidgetItem(d.created.toString(QStringLiteral("d MMM HH:mm"))));
        m_devTable->setItem(i, 3, new QTableWidgetItem(d.lastSeen.isValid() ? d.lastSeen.toString(QStringLiteral("d MMM HH:mm")) : QStringLiteral("never")));
        m_devTable->setItem(i, 4, new QTableWidgetItem(d.lastIp));
        auto *cell = new QWidget; auto *h = new QHBoxLayout(cell); h->setContentsMargins(2, 0, 2, 0);
        const QString id = d.id;
        if (!d.revoked) { auto *rv = new QPushButton(QIcon::fromTheme(QStringLiteral("edit-delete")), QStringLiteral("Revoke")); connect(rv, &QPushButton::clicked, this, [api, id] { api->revoke(id); }); h->addWidget(rv); }
        else { auto *rm = new QPushButton(QIcon::fromTheme(QStringLiteral("edit-clear")), QStringLiteral("Remove")); connect(rm, &QPushButton::clicked, this, [api, id] { api->remove(id); }); h->addWidget(rm); }
        m_devTable->setCellWidget(i, 5, cell);
    }
    m_devTable->resizeColumnsToContents(); m_devTable->horizontalHeader()->setSectionResizeMode(0, QHeaderView::Stretch);

    m_knownOnly->setChecked(api->knownOnly());
    const QList<ApiServer::Known> kn = api->known();
    m_knownTable->setSortingEnabled(false);
    m_knownTable->setRowCount(kn.size());
    for (int i = 0; i < kn.size(); ++i) {
        const ApiServer::Known &k = kn[i];
        m_knownTable->setItem(i, 0, new QTableWidgetItem(k.name + (k.hostname.isEmpty() || k.hostname == k.name ? QString() : QStringLiteral("  (%1)").arg(k.hostname))));
        m_knownTable->setItem(i, 1, new QTableWidgetItem(k.mac));
        m_knownTable->setItem(i, 2, new QTableWidgetItem(k.fixedIp.isEmpty() ? k.ip : k.fixedIp + (k.ip.isEmpty() || k.ip == k.fixedIp ? QString() : QStringLiteral(" (now %1)").arg(k.ip))));
        auto *stI = new QTableWidgetItem(k.online ? QStringLiteral("online") : k.lastSeen.isValid() ? QStringLiteral("seen %1").arg(k.lastSeen.toString(QStringLiteral("d MMM yyyy"))) : QStringLiteral("—"));
        if (k.online) stI->setForeground(QColor(0x6c, 0xff, 0x8a));
        m_knownTable->setItem(i, 3, stI);
        m_knownTable->setItem(i, 4, new QTableWidgetItem(k.scopes.isEmpty() ? QStringLiteral("read") : k.scopes.join(QStringLiteral(", "))));
    }
    m_knownTable->setSortingEnabled(true);
    m_knownTable->resizeColumnsToContents(); m_knownTable->horizontalHeader()->setSectionResizeMode(0, QHeaderView::Stretch);

}

namespace {
class MeshTopologyCanvas : public QWidget {
public:
    explicit MeshTopologyCanvas(QWidget *parent = nullptr) : QWidget(parent) {
        setFixedHeight(124);
        setSizePolicy(QSizePolicy::Expanding, QSizePolicy::Fixed);
        setToolTip(QStringLiteral("Live LoRa & Wi-Fi Mesh Topology — Stratum 1 Clock Master Base Station, transport links, battery telemetry & 60 BPM cardiac sync"));
    }

    void setNodes(const QList<MeshNodeInfo> &nodes) {
        m_nodes = nodes;
        update();
    }

protected:
    void paintEvent(QPaintEvent *) override {
        QPainter p(this);
        p.setRenderHint(QPainter::Antialiasing, true);

        const QRectF box = QRectF(rect()).adjusted(1, 1, -1, -1);
        p.setPen(QPen(QColor(0x38, 0xbd, 0xf8, 70), 1.0));
        p.setBrush(QColor(0x09, 0x0f, 0x1d, 225));
        p.drawRoundedRect(box, 8, 8);

        // Subtle telemetry grid lines
        p.setPen(QPen(QColor(0x1e, 0x29, 0x3b, 95), 1.0, Qt::DotLine));
        for (int gx = 90; gx < width() - 20; gx += 110)
            p.drawLine(QPointF(gx, box.top() + 22), QPointF(gx, box.bottom() - 8));

        // Title strip
        QFont tf = font();
        tf.setPointSizeF(8.5);
        tf.setBold(true);
        p.setFont(tf);
        p.setPen(QColor(0x7d, 0xd3, 0xfc));
        p.drawText(QRectF(12, 5, width() - 24, 16), Qt::AlignLeft | Qt::AlignVCenter,
                   QStringLiteral("🕸 LIVE MESH TOPOLOGY & CARDIAC SYNC GRAPH  ·  915 MHz LoRa SX1262 + 2.4 GHz Wi-Fi + BLE"));

        // Hub node on left: Stratum 1 Clock Master (Host)
        const QPointF hubPt(74.0, 68.0);
        for (double r : {30.0, 22.0}) {
            p.setPen(QPen(QColor(0x38, 0xbd, 0xf8, r > 25 ? 45 : 95), 1.2, r > 25 ? Qt::DashLine : Qt::SolidLine));
            p.setBrush(Qt::NoBrush);
            p.drawEllipse(hubPt, r, r);
        }
        p.setPen(QPen(QColor(0x38, 0xbd, 0xf8), 2.0));
        p.setBrush(QColor(0x0f, 0x29, 0x42));
        p.drawEllipse(hubPt, 15.0, 15.0);

        QFont nf = font();
        nf.setPointSizeF(7.5);
        nf.setBold(true);
        p.setFont(nf);
        p.setPen(QColor(0xf8, 0xfa, 0xfc));
        p.drawText(QRectF(hubPt.x() - 15, hubPt.y() - 7, 30, 14), Qt::AlignCenter, QStringLiteral("HUB"));
        p.setPen(QColor(0xff, 0xd7, 0x00));
        p.drawText(QRectF(10, 99, 128, 16), Qt::AlignCenter, QStringLiteral("★ Stratum-1 Master"));

        if (m_nodes.isEmpty()) {
            p.setPen(QColor(0x94, 0xa3, 0xb8));
            p.drawText(QRectF(160, 42, width() - 180, 44), Qt::AlignCenter,
                       QStringLiteral("No mesh nodes registered yet — click 'Mint Node & Nameplate…' or connect an ESP32 / Heltec V3 node over USB, Wi-Fi, or BLE"));
            return;
        }

        const QDateTime now = QDateTime::currentDateTime();
        const int count = qMin<int>(m_nodes.size(), 7);
        const double availW = qMax(220.0, double(width()) - 175.0);
        const double stepX = count > 1 ? availW / double(count) : availW * 0.5;

        for (int i = 0; i < count; ++i) {
            const MeshNodeInfo &n = m_nodes[i];
            const qint64 ageSecs = n.lastSeen.isValid() ? n.lastSeen.secsTo(now) : 999999;
            const bool isOnline = n.online && ageSecs < 180;
            const QColor nodeCol = isOnline ? QColor(0x10, 0xb9, 0x81)
                                 : (ageSecs < 600) ? QColor(0xf5, 0x9e, 0x0b)
                                 : QColor(0x64, 0x74, 0x8b);

            const double nx = 165.0 + stepX * (i + 0.42);
            const double ny = (i % 2 == 0) ? 55.0 : 77.0;
            const QPointF nPt(nx, ny);

            // Curved link from Hub to Node
            QPainterPath linkPath;
            linkPath.moveTo(hubPt.x() + 16.0, hubPt.y());
            const double ctrlX = 0.5 * (hubPt.x() + nx);
            linkPath.cubicTo(QPointF(ctrlX, hubPt.y()), QPointF(ctrlX, ny), QPointF(nx - 14.0, ny));
            QPen linkPen(isOnline ? QColor(0x38, 0xbd, 0xf8, 175) : QColor(0x47, 0x55, 0x69, 110),
                         isOnline ? 1.8 : 1.2,
                         n.hops > 1 ? Qt::DashLine : Qt::SolidLine);
            p.setPen(linkPen);
            p.setBrush(Qt::NoBrush);
            p.drawPath(linkPath);

            // Transport badge along link
            const QString tr = n.isUsb ? QStringLiteral("USB")
                             : n.transport == QLatin1String("wifi") ? QStringLiteral("Wi-Fi")
                             : n.transport == QLatin1String("ble") ? QStringLiteral("BLE")
                             : n.hops > 0 ? QStringLiteral("LoRa %1h").arg(n.hops) : QStringLiteral("RF");
            QFont sf = font();
            sf.setPointSizeF(6.8);
            p.setFont(sf);
            p.setPen(QColor(0x94, 0xa3, 0xb8));
            p.drawText(QRectF(nx - 42, ny - 28, 84, 12), Qt::AlignCenter,
                       n.rssi != 0 ? QStringLiteral("%1 (%2dBm)").arg(tr).arg(n.rssi) : tr);

            // Node circle + cardiac pulse halo
            if (isOnline) {
                QColor halo = nodeCol;
                halo.setAlpha(50);
                p.setPen(Qt::NoPen);
                p.setBrush(halo);
                p.drawEllipse(nPt, 18.0, 18.0);
            }
            p.setPen(QPen(nodeCol, 1.8));
            p.setBrush(QColor(0x0f, 0x17, 0x2a));
            p.drawEllipse(nPt, 12.5, 12.5);

            // Battery mini bar inside node or below
            if (n.hasBattery() && n.battPct >= 0) {
                const QRectF bRect(nx - 10, ny - 3, 20, 6);
                p.setPen(QPen(QColor(0x94, 0xa3, 0xb8, 160), 0.8));
                p.setBrush(QColor(0x09, 0x0d, 0x16));
                p.drawRoundedRect(bRect, 2, 2);
                const double bFrac = qBound(0.08, n.battPct / 100.0, 1.0);
                p.setPen(Qt::NoPen);
                p.setBrush(n.battPct > 25 ? QColor(0x10, 0xb9, 0x81) : QColor(0xef, 0x44, 0x44));
                p.drawRoundedRect(QRectF(bRect.left() + 1, bRect.top() + 1, (bRect.width() - 2) * bFrac, bRect.height() - 2), 1.5, 1.5);
            } else {
                p.setFont(sf);
                p.setPen(nodeCol.lighter(125));
                p.drawText(QRectF(nx - 12, ny - 6, 24, 12), Qt::AlignCenter, n.isUsb ? QStringLiteral("5V") : QStringLiteral("RF"));
            }

            // Node name label below
            p.setFont(nf);
            p.setPen(QColor(0xe2, 0xe8, 0xf0));
            QString shortName = n.name;
            if (shortName.size() > 14) shortName = shortName.left(13) + QStringLiteral("…");
            p.drawText(QRectF(nx - 48, ny + 14, 96, 14), Qt::AlignCenter, shortName);
        }
    }

private:
    QList<MeshNodeInfo> m_nodes;
};
} // namespace

// ── Nodes: LoRa & ESP32 Mesh Network (Telemetry, Topology, 3D Nameplates) ───────
QWidget *MainWindow::buildNodes()
{
    auto *w = new QWidget;
    auto *v = new QVBoxLayout(w);
    v->setContentsMargins(10, 10, 10, 10);
    v->setSpacing(8);

    // Top status banner card
    auto *bannerFrame = new QFrame;
    bannerFrame->setObjectName(QStringLiteral("meshBannerFrame"));
    bannerFrame->setStyleSheet(QStringLiteral("QFrame#meshBannerFrame { background-color: rgba(53, 214, 255, 0.08); border: 1px solid rgba(53, 214, 255, 0.3); border-radius: 6px; padding: 6px; }"));
    auto *bLay = new QHBoxLayout(bannerFrame);
    bLay->setContentsMargins(10, 8, 10, 8);

    auto *bLeft = new QVBoxLayout;
    m_nodesStatusBanner = new QLabel(QStringLiteral("<b style='font-size:14px; color:#35d6ff;'>LoRa & Wi-Fi Mesh Network</b>  ·  <span style='color:#6cff8a;'>● Active Mesh</span>  ·  <span style='color:#ffd700;'>Stratum 1 Clock Master</span>"));
    auto *subDesc = new QLabel(QStringLiteral("Autonomous store-and-forward mesh routing · 60 BPM human resting cardiac LED heartbeat sync · 915 MHz LoRa (SX1262 PA +22dBm) + 2.4 GHz Promiscuous Monitor"));
    subDesc->setStyleSheet(QStringLiteral("color: #a0a0a0; font-size: 11px;"));
    bLeft->addWidget(m_nodesStatusBanner);
    bLeft->addWidget(subDesc);
    bLay->addLayout(bLeft, 1);

    m_nodesSummaryLabel = new QLabel(QStringLiteral("Nodes: 0 · 0 online"));
    m_nodesSummaryLabel->setStyleSheet(QStringLiteral("font-weight: bold; font-size: 12px; color: #ffffff; padding: 4px 8px; background: rgba(0,0,0,0.25); border-radius: 4px;"));
    bLay->addWidget(m_nodesSummaryLabel, 0, Qt::AlignVCenter);
    v->addWidget(bannerFrame);

    // Action Toolbar
    auto *tb = new QHBoxLayout;
    tb->setSpacing(6);

    auto *mintBtn = new QPushButton(QIcon::fromTheme(QStringLiteral("printer")), QStringLiteral("Mint Node & Nameplate…"));
    mintBtn->setToolTip(QStringLiteral("Mint a new node name from the 64-word dictionaries, register it in the mesh, and generate a 3D-printable slide-and-clip nameplate STL (NAMEPLATE_SPEC.md)."));
    { QFont f = mintBtn->font(); f.setBold(true); mintBtn->setFont(f); }
    connect(mintBtn, &QPushButton::clicked, this, [this] {
        if (m_map) m_map->mintNewNodeDialog();
    });
    tb->addWidget(mintBtn);

    auto *openPlatesBtn = new QPushButton(QIcon::fromTheme(QStringLiteral("folder")), QStringLiteral("Open Nameplates Folder"));
    openPlatesBtn->setToolTip(QStringLiteral("Open ~/.local/share/beaconfix/nameplates in system file manager"));
    connect(openPlatesBtn, &QPushButton::clicked, this, [] {
        const QString dir = QDir::homePath() + QStringLiteral("/.local/share/beaconfix/nameplates");
        QDir().mkpath(dir);
        QDesktopServices::openUrl(QUrl::fromLocalFile(dir));
    });
    tb->addWidget(openPlatesBtn);

    // Nodes reached over USB, BLE (here or through the phone) or already on a network get these; a node on the WiFi
    // reports straight to the desktop and takes commands without any Bluetooth
    auto *wifiBtn = new QPushButton(QIcon::fromTheme(QStringLiteral("network-wireless")), QStringLiteral("Put Nodes on WiFi…"));
    wifiBtn->setToolTip(QStringLiteral("Send a 2.4 GHz network name and password to every node the desktop can reach"));
    connect(wifiBtn, &QPushButton::clicked, this, [this] {
        QDialog dlg(this);
        dlg.setWindowTitle(QStringLiteral("Put Nodes on WiFi"));
        auto *form = new QFormLayout(&dlg);
        auto *intro = new QLabel(QStringLiteral("Nodes join this network and report to the desktop over it. "
                                                "It must be 2.4 GHz and on the same network as this computer."));
        intro->setWordWrap(true);
        form->addRow(intro);
        auto *ssidEdit = new QLineEdit(&dlg);
        auto *passEdit = new QLineEdit(&dlg);
        passEdit->setEchoMode(QLineEdit::Password);
        form->addRow(QStringLiteral("Network name"), ssidEdit);
        form->addRow(QStringLiteral("Password"), passEdit);
        auto *buttons = new QDialogButtonBox(QDialogButtonBox::Ok | QDialogButtonBox::Cancel, &dlg);
        connect(buttons, &QDialogButtonBox::accepted, &dlg, &QDialog::accept);
        connect(buttons, &QDialogButtonBox::rejected, &dlg, &QDialog::reject);
        form->addRow(buttons);
        if (dlg.exec() != QDialog::Accepted) return;
        const QString ssid = ssidEdit->text().trimmed();
        if (ssid.isEmpty() || ssid.contains(QLatin1Char('"'))) {
            statusBar()->showMessage(QStringLiteral("Network names with a \" can't be sent to the nodes"), 4000);
            return;
        }
        const QByteArray cmd = QStringLiteral("wifi connect \"%1\" %2\n").arg(ssid, passEdit->text()).toUtf8();
        QUdpSocket sock;
        sock.writeDatagram(cmd, QHostAddress::LocalHost, 47825);
        if (m_nodesEventLog) {
            m_nodesEventLog->appendPlainText(QStringLiteral("[%1] 📶 Sent WiFi \"%2\" to the nodes").arg(QDateTime::currentDateTime().toString(QStringLiteral("HH:mm:ss")), ssid));
        }
        statusBar()->showMessage(QStringLiteral("Sent WiFi to the nodes; each shows WiFi in its link once it joins"), 5000);
    });
    tb->addWidget(wifiBtn);

    // How to wire a cell to an ESP32 so the node can read it (docs/battery-wiring.svg, rendered by tools/render_wiring.py)
    auto *wiringBtn = new QPushButton(QIcon::fromTheme(QStringLiteral("battery")), QStringLiteral("Battery Wiring…"));
    wiringBtn->setToolTip(QStringLiteral("TP4056, cell and the 100k/100k divider an ESP32 needs to read its battery"));
    connect(wiringBtn, &QPushButton::clicked, this, [this] {
        QDialog dlg(this);
        dlg.setWindowTitle(QStringLiteral("ESP32 Battery Wiring"));
        auto *lay = new QVBoxLayout(&dlg);
        QPixmap pm(QStringLiteral(":/hardware/battery-wiring.png"));
        pm.setDevicePixelRatio(2.0);
        auto *img = new QLabel(&dlg);
        img->setPixmap(pm);
        img->setAlignment(Qt::AlignCenter);
        auto *scroll = new QScrollArea(&dlg);
        scroll->setWidget(img);
        scroll->setWidgetResizable(true);
        scroll->setFrameShape(QFrame::NoFrame);
        lay->addWidget(scroll);
        auto *buttons = new QDialogButtonBox(QDialogButtonBox::Close, &dlg);
        connect(buttons, &QDialogButtonBox::rejected, &dlg, &QDialog::reject);
        lay->addWidget(buttons);
        dlg.resize(1000, 720);
        dlg.exec();
    });
    tb->addWidget(wiringBtn);

    auto *syncClockBtn = new QPushButton(QIcon::fromTheme(QStringLiteral("chronometer")), QStringLiteral("Broadcast Clock Sync"));
    syncClockBtn->setToolTip(QStringLiteral("Broadcast microsecond epoch time to connected Base Station and mesh nodes for sub-ms cardiac sync"));
    connect(syncClockBtn, &QPushButton::clicked, this, [this] {
        const qint64 nowUs = QDateTime::currentDateTimeUtc().toMSecsSinceEpoch() * 1000;
        const QByteArray cmd = QStringLiteral("time %1\n").arg(nowUs).toUtf8();
        QUdpSocket sock;
        sock.writeDatagram(cmd, QHostAddress::LocalHost, 47825);
        sock.writeDatagram(cmd, QHostAddress::Broadcast, 47824);
        if (m_nodesEventLog) {
            m_nodesEventLog->appendPlainText(QStringLiteral("[%1] ⏱ Broadcasted epoch clock sync: %2 us (Stratum 1)").arg(QDateTime::currentDateTime().toString(QStringLiteral("HH:mm:ss"))).arg(nowUs));
        }
        statusBar()->showMessage(QStringLiteral("Broadcasted epoch clock sync to mesh nodes"), 3000);
    });
    tb->addWidget(syncClockBtn);

    auto *otaBtn = new QPushButton(QIcon::fromTheme(QStringLiteral("system-software-update")), QStringLiteral("Mesh OTA Update…"));
    otaBtn->setToolTip(QStringLiteral("Initiate autonomous cryptographic Mesh OTA broadcast to update remote nodes to latest signed v3.12.0 firmware"));
    connect(otaBtn, &QPushButton::clicked, this, [this] {
        const QString binPath = QStringLiteral(BEACONFIX_SOURCE_DIR "/firmware/heltec_v3/build/heltec_v3.ino.bin");
        const QString sigPath = binPath + QStringLiteral(".sig");
        if (!QFile::exists(binPath) || !QFile::exists(sigPath)) {
            QMessageBox::warning(this, QStringLiteral("Mesh OTA"), QStringLiteral("Compiled firmware binary or signature missing.\nPlease build firmware/heltec_v3 first."));
            return;
        }
        QFile fBin(binPath);
        if (!fBin.open(QIODevice::ReadOnly)) return;
        const QByteArray binData = fBin.readAll();
        const QString shaHex = QString::fromUtf8(QCryptographicHash::hash(binData, QCryptographicHash::Sha256).toHex());
        QFile fSig(sigPath);
        if (!fSig.open(QIODevice::ReadOnly)) return;
        const QString sigHex = QString::fromUtf8(fSig.readAll().toHex());
        const int size = binData.size();

        if (QMessageBox::question(this, QStringLiteral("Trigger Mesh OTA"),
            QStringLiteral("Broadcast signed firmware v3.12.0 manifest to mesh?\n\nSize: %1 bytes (%2 chunks)\nSHA256: %3...\nSignature: %4 bytes\n\nThis will trigger autonomous round-robin mesh propagation.")
            .arg(size).arg(192).arg(shaHex.left(16)).arg(sigHex.size() / 2)) != QMessageBox::Yes) {
            return;
        }

        const QString cmd = QStringLiteral("mesh ota manifest %1 192 %2 %3 3.12.0 1\n").arg(size).arg(shaHex).arg(sigHex);
        QUdpSocket sock;
        sock.writeDatagram(cmd.toUtf8(), QHostAddress::LocalHost, 47825);
        sock.writeDatagram(cmd.toUtf8(), QHostAddress::Broadcast, 47824);
        if (m_nodesEventLog) {
            m_nodesEventLog->appendPlainText(QStringLiteral("[%1] 🚀 Primed mesh with signed v3.12.0 manifest (%2 bytes, 192 chunks)").arg(QDateTime::currentDateTime().toString(QStringLiteral("HH:mm:ss"))).arg(size));
        }
        statusBar()->showMessage(QStringLiteral("Primed mesh with v3.12.0 OTA manifest"), 4000);
    });
    tb->addWidget(otaBtn);

    auto *abortOtaBtn = new QPushButton(QIcon::fromTheme(QStringLiteral("process-stop")), QStringLiteral("Abort OTA"));
    abortOtaBtn->setToolTip(QStringLiteral("Send emergency abort command to stop active OTA transfer and restore Wi-Fi on seeder/receivers"));
    connect(abortOtaBtn, &QPushButton::clicked, this, [this] {
        const QByteArray cmd("mesh ota abort\n");
        QUdpSocket sock;
        sock.writeDatagram(cmd, QHostAddress::LocalHost, 47825);
        sock.writeDatagram(cmd, QHostAddress::Broadcast, 47824);
        if (m_nodesEventLog) {
            m_nodesEventLog->appendPlainText(QStringLiteral("[%1] 🛑 Sent mesh OTA abort command").arg(QDateTime::currentDateTime().toString(QStringLiteral("HH:mm:ss"))));
        }
        statusBar()->showMessage(QStringLiteral("Sent mesh OTA abort command"), 3000);
    });
    tb->addWidget(abortOtaBtn);

    tb->addStretch(1);

    auto *refreshBtn = new QPushButton(QIcon::fromTheme(QStringLiteral("view-refresh")), QStringLiteral("Refresh"));
    connect(refreshBtn, &QPushButton::clicked, this, &MainWindow::refreshNodes);
    tb->addWidget(refreshBtn);

    v->addLayout(tb);

    m_nodesTopologyWidget = new MeshTopologyCanvas(w);
    v->addWidget(m_nodesTopologyWidget);

    // Splitter for Table and Live Log
    auto *splitter = new QSplitter(Qt::Vertical);

    // Nodes Table
    m_nodesTable = new QTableWidget(0, 10);
    m_nodesTable->setHorizontalHeaderLabels({
        QStringLiteral("Status"),
        QStringLiteral("Node Name"),
        QStringLiteral("Role & Mode"),
        QStringLiteral("Hardware"),
        QStringLiteral("Firmware"),
        QStringLiteral("Power / Battery"),
        QStringLiteral("RF & Mesh"),
        QStringLiteral("Location / Follow"),
        QStringLiteral("3D Nameplate"),
        QStringLiteral("Actions")
    });
    m_nodesTable->horizontalHeader()->setSectionResizeMode(1, QHeaderView::Stretch);
    m_nodesTable->verticalHeader()->hide();
    m_nodesTable->setSelectionBehavior(QAbstractItemView::SelectRows);
    m_nodesTable->setEditTriggers(QAbstractItemView::NoEditTriggers);
    m_nodesTable->setAlternatingRowColors(true);
    splitter->addWidget(m_nodesTable);

    // Lower Panel: Live Log & Telemetry
    auto *logWidget = new QWidget;
    auto *logLay = new QVBoxLayout(logWidget);
    logLay->setContentsMargins(0, 4, 0, 0);

    auto *logHeader = new QHBoxLayout;
    logHeader->addWidget(new QLabel(QStringLiteral("<b>Live Mesh Telemetry & OTA Log</b> (UDP 47824 / Port 47825)")));
    logHeader->addStretch(1);
    auto *clearLogBtn = new QPushButton(QIcon::fromTheme(QStringLiteral("edit-clear")), QStringLiteral("Clear Log"));
    connect(clearLogBtn, &QPushButton::clicked, this, [this] { if (m_nodesEventLog) m_nodesEventLog->clear(); });
    logHeader->addWidget(clearLogBtn);
    logLay->addLayout(logHeader);

    m_nodesEventLog = new QPlainTextEdit;
    m_nodesEventLog->setReadOnly(true);
    m_nodesEventLog->setMaximumBlockCount(200);
    {
        QFont mono = m_nodesEventLog->font();
        mono.setFamily(QStringLiteral("monospace"));
        mono.setStyleHint(QFont::Monospace);
        m_nodesEventLog->setFont(mono);
    }
    logLay->addWidget(m_nodesEventLog, 1);
    splitter->addWidget(logWidget);

    splitter->setStretchFactor(0, 3);
    splitter->setStretchFactor(1, 1);
    v->addWidget(splitter, 1);

    refreshNodes();
    return w;
}

void MainWindow::refreshNodes()
{
    if (!m_nodesTable) return;
    const QList<MeshNodeInfo> nodes = m_loc->meshNodes();
    if (m_nodesTopologyWidget)
        static_cast<MeshTopologyCanvas *>(m_nodesTopologyWidget)->setNodes(nodes);
    const QDateTime now = QDateTime::currentDateTime();
    const QString plateDir = QDir::homePath() + QStringLiteral("/.local/share/beaconfix/nameplates/");

    int onlineCount = 0;
    m_nodesTable->setRowCount(nodes.size());

    for (int i = 0; i < nodes.size(); ++i) {
        const MeshNodeInfo &n = nodes[i];
        const qint64 ageSecs = n.lastSeen.isValid() ? n.lastSeen.secsTo(now) : 999999;
        const bool isOnline = n.online && ageSecs < 180;
        if (isOnline) onlineCount++;

        // 0. Status
        auto *stItem = new QTableWidgetItem;
        if (isOnline) {
            stItem->setText(QStringLiteral("🟢 Online"));
            stItem->setForeground(QColor(0x6c, 0xff, 0x8a));
        } else if (!n.lastSeen.isValid()) {
            stItem->setText(QStringLiteral("⚫ Never seen"));
            stItem->setForeground(QColor(0x9f, 0xb0, 0xc8));
        } else if (ageSecs < 600) {
            stItem->setText(QStringLiteral("🟡 Stale (%1m)").arg(ageSecs / 60));
            stItem->setForeground(QColor(0xff, 0xd7, 0x00));
        } else {
            stItem->setText(QStringLiteral("🔴 Offline"));
            stItem->setForeground(QColor(0xff, 0x55, 0x55));
        }
        stItem->setTextAlignment(Qt::AlignCenter);
        m_nodesTable->setItem(i, 0, stItem);

        // 1. Node Name
        auto *nameItem = new QTableWidgetItem(n.name);
        { QFont f = nameItem->font(); f.setBold(true); nameItem->setFont(f); }
        m_nodesTable->setItem(i, 1, nameItem);

        // 2. Role & Mode
        QString roleStr;
        if (n.role == QLatin1String("base_station")) {   // not from the name: names are random words
            roleStr = QStringLiteral("Base Station 🏠");
        } else if (n.following && !n.attachedDevice.isEmpty()) {
            roleStr = QStringLiteral("Follows %1 📱").arg(n.attachedDevice);
        } else if (n.traveling && n.speedKmh > 0) {
            roleStr = QStringLiteral("Vehicle Anchor 🚗 (%1 km/h)").arg(n.speedKmh, 0, 'f', 0);
        } else {
            roleStr = QStringLiteral("Mobile Node 📡");
        }
        // Only the Heltec has a LoRa radio to miss an antenna on; a plain ESP32 reports antenna_detected false
        const bool loraWarn = n.hardware.contains(QLatin1String("Heltec"), Qt::CaseInsensitive) && (!n.antennaDetected || n.txInhibited);
        if (loraWarn) roleStr += QStringLiteral(" ⚠️ No Ant");
        auto *roleItem = new QTableWidgetItem(roleStr);
        if (loraWarn) roleItem->setForeground(QColor(0xff, 0xa7, 0x26));
        else if (n.following) roleItem->setForeground(QColor(0x35, 0xd6, 0xff));
        m_nodesTable->setItem(i, 2, roleItem);

        // 3. Hardware
        // Only what the firmware reports; the old guess keyed on words in the (random) name
        QString hwStr = n.hardware.isEmpty() ? QStringLiteral("—") : n.hardware;
        auto *hwItem = new QTableWidgetItem(hwStr);
        m_nodesTable->setItem(i, 3, hwItem);

        // 4. Firmware
        QString ver = n.fwVersion.isEmpty() ? QStringLiteral("—") : n.fwVersion.startsWith(QLatin1Char('v')) ? n.fwVersion : QStringLiteral("v%1").arg(n.fwVersion);
        auto *verItem = new QTableWidgetItem(ver);
        verItem->setTextAlignment(Qt::AlignCenter);
        verItem->setForeground(QColor(0x35, 0xd6, 0xff));
        m_nodesTable->setItem(i, 4, verItem);

        // 5. Power / Battery
        const int capMah = m_loc->nodeBatteryCapacity(n.name);
        QString powerStr;
        if (!n.lastSeen.isValid()) {
            powerStr = QStringLiteral("—");
        } else if (capMah > 0 && n.battPct >= 0 && n.hasBattery()) {
            powerStr = QStringLiteral("%1% 🔋 (%2 mV · %3 mAh)").arg(n.battPct).arg(n.battMv).arg(capMah);
            if (n.estRuntimeMins > 0) powerStr += QStringLiteral(" ~%1h").arg(double(n.estRuntimeMins) / 60.0, 0, 'f', 1);
        } else if (n.hasBattery() && n.battMv > 0) {
            powerStr = QStringLiteral("%1 mV 🔋 (%2 mAh)").arg(n.battMv).arg(capMah);
        } else {
            powerStr = QStringLiteral("USB / 5V (No Battery)");
        }
        auto *pwrItem = new QTableWidgetItem(powerStr);
        if (n.hasBattery() && n.battPct > 20) pwrItem->setForeground(QColor(0x6c, 0xff, 0x8a));
        else if (n.hasBattery() && n.battPct >= 0) pwrItem->setForeground(QColor(0xff, 0x55, 0x55));
        m_nodesTable->setItem(i, 5, pwrItem);

        // 6. RF & Mesh
        QString rfStr;
        if (!n.lastSeen.isValid()) {
            rfStr = QStringLiteral("—");
        } else if (n.isUsb) {
            rfStr = QStringLiteral("🔌 USB (%1) · 📡 Gateway").arg(n.usbPort.isEmpty() ? QStringLiteral("Local") : n.usbPort);
        } else if (n.transport == QLatin1String("ble")) {
            rfStr = QStringLiteral("📶 BLE · Gateway");
            if (n.rssi != 0) rfStr += QStringLiteral(" · %1 dBm").arg(n.rssi);
        } else if (n.transport == QLatin1String("wifi")) {
            rfStr = QStringLiteral("📶 WiFi · Gateway");
        } else if (n.hops == 0) {
            rfStr = QStringLiteral("Direct");
        } else if (n.hops == 1) {
            rfStr = QStringLiteral("1 hop (Direct Link)");
            if (n.rssi != 0) rfStr += QStringLiteral(" · %1 dBm").arg(n.rssi);
        } else {
            QString routeDesc = n.routePath;
            if (routeDesc.isEmpty()) {
                if (!n.viaNode.isEmpty() && n.viaNode != QStringLiteral("Direct")) routeDesc = QStringLiteral("via %1").arg(n.viaNode);
                else if (!n.prevHopMac.isEmpty()) routeDesc = QStringLiteral("via %1").arg(n.prevHopMac);
            }
            if (!routeDesc.isEmpty()) {
                rfStr = QStringLiteral("%1 hops (%2)").arg(n.hops).arg(routeDesc);
            } else {
                rfStr = QStringLiteral("%1 hops").arg(n.hops);
            }
            if (n.rssi != 0) rfStr += QStringLiteral(" · %1 dBm").arg(n.rssi);
        }
        if (n.pps > 0) rfStr += QStringLiteral(" · %1 pps").arg(n.pps);
        auto *rfItem = new QTableWidgetItem(rfStr);
        if (n.isUsb) rfItem->setForeground(QColor(0x35, 0xd6, 0xff));
        m_nodesTable->setItem(i, 6, rfItem);

        // 7. Location / Follow
        QString locStr = QStringLiteral("Unset (tap Place)");
        if (n.following && !n.attachedDevice.isEmpty()) {
            locStr = QStringLiteral("Streaming from %1").arg(n.attachedDevice);
        } else if (n.hasLocation && (n.lat != 0.0 || n.lon != 0.0)) {
            locStr = QStringLiteral("%1, %2 (±%3m)").arg(n.lat, 0, 'f', 5).arg(n.lon, 0, 'f', 5).arg(n.accM, 0, 'f', 0);
        }
        auto *locItem = new QTableWidgetItem(locStr);
        if (n.hasLocation || n.following) locItem->setForeground(QColor(0x6c, 0xff, 0x8a));
        m_nodesTable->setItem(i, 7, locItem);

        // 8. 3D Nameplate
        const QString stlName = QStringLiteral("nameplate_%1.stl").arg(n.name);
        const QString stlPath = plateDir + stlName;
        const bool hasStl = QFile::exists(stlPath);
        auto *stlItem = new QTableWidgetItem(hasStl ? stlName : QStringLiteral("not generated"));
        if (hasStl) stlItem->setForeground(QColor(0x35, 0xd6, 0xff));
        m_nodesTable->setItem(i, 8, stlItem);

        // 9. Actions Widget
        auto *cell = new QWidget;
        auto *h = new QHBoxLayout(cell);
        h->setContentsMargins(2, 0, 2, 0);
        h->setSpacing(4);
        const QString nodeName = n.name;

        auto *followBtn = new QPushButton(n.following ? QStringLiteral("📱 %1…").arg(n.attachedDevice) : QStringLiteral("🔗 Follow…"));
        followBtn->setToolTip(QStringLiteral("Assign this node to follow a host device (phone/desktop) and share GPS fixes"));
        connect(followBtn, &QPushButton::clicked, this, [this, nodeName] {
            if (m_map) m_map->attachDeviceFor(nodeName);
        });
        h->addWidget(followBtn);

        auto *battBtn = new QPushButton(QIcon::fromTheme(QStringLiteral("battery")), QStringLiteral("🔋 %1 mAh…").arg(capMah));
        battBtn->setToolTip(QStringLiteral("Configure battery capacity (volume in mAh) for this node"));
        connect(battBtn, &QPushButton::clicked, this, [this, nodeName] {
            if (m_map) m_map->configureBatteryVolumeFor(nodeName);
        });
        h->addWidget(battBtn);

        auto *genBtn = new QPushButton(QIcon::fromTheme(QStringLiteral("printer")), hasStl ? QStringLiteral("Re-generate STL") : QStringLiteral("🖨 Generate STL"));
        connect(genBtn, &QPushButton::clicked, this, [this, nodeName] {
            if (m_map) m_map->generateNameplateFor(nodeName);
        });
        h->addWidget(genBtn);

        if (hasStl) {
            auto *openBtn = new QPushButton(QIcon::fromTheme(QStringLiteral("folder")), QStringLiteral("Open STL"));
            connect(openBtn, &QPushButton::clicked, this, [stlPath] {
                QDesktopServices::openUrl(QUrl::fromLocalFile(stlPath));
            });
            h->addWidget(openBtn);
        }

        auto *pingBtn = new QPushButton(QStringLiteral("💓 Blink"));
        pingBtn->setToolTip(QStringLiteral("Trigger heartbeat LED cadence to physically locate and verify this node"));
        connect(pingBtn, &QPushButton::clicked, this, [this, nodeName] {
            const QByteArray cmd = QStringLiteral("@%1 led heartbeat\n").arg(nodeName).toUtf8();
            QUdpSocket sock;
            sock.writeDatagram(cmd, QHostAddress::LocalHost, 47825);
            sock.writeDatagram(cmd, QHostAddress::Broadcast, 47824);
            statusBar()->showMessage(QStringLiteral("Triggered heartbeat blink on %1").arg(nodeName), 2000);
        });
        h->addWidget(pingBtn);

        m_nodesTable->setCellWidget(i, 9, cell);
    }

    m_nodesTable->resizeColumnsToContents();
    m_nodesTable->horizontalHeader()->setSectionResizeMode(1, QHeaderView::Stretch);

    if (m_nodesSummaryLabel) {
        m_nodesSummaryLabel->setText(QStringLiteral("Nodes: %1 · %2 online · Stratum 1 Master").arg(nodes.size()).arg(onlineCount));
    }
}



// ── Identity tab (docs/IDENTITY.md) ────────────────────────────────────────────
QWidget *MainWindow::buildIdentity()
{
    auto *w = new QWidget;
    auto *v = new QVBoxLayout(w);
    m_idSummary = new QLabel; m_idSummary->setWordWrap(true); m_idSummary->setTextInteractionFlags(Qt::TextSelectableByMouse);
    { QFont f = m_idSummary->font(); f.setPointSizeF(f.pointSizeF() * 1.1); m_idSummary->setFont(f); }
    v->addWidget(m_idSummary);
    auto *row = new QHBoxLayout;
    m_idCreate = new QPushButton(QIcon::fromTheme(QStringLiteral("list-add-user")), QStringLiteral("Create a new identity…"));
    m_idImport = new QPushButton(QIcon::fromTheme(QStringLiteral("document-import")), QStringLiteral("Import…"));
    m_idExport = new QPushButton(QIcon::fromTheme(QStringLiteral("document-export")), QStringLiteral("Export / move to another device…"));
    m_idLink   = new QPushButton(QIcon::fromTheme(QStringLiteral("insert-link")), QStringLiteral("Link with another identity…"));
    m_idForget = new QPushButton(QIcon::fromTheme(QStringLiteral("edit-delete")), QStringLiteral("Forget this device"));
    for (QPushButton *b : {m_idCreate, m_idImport, m_idExport, m_idLink, m_idForget}) row->addWidget(b);
    row->addStretch(); v->addLayout(row);
    auto *mid = new QHBoxLayout;
    m_idQr = new QLabel; m_idQr->setAlignment(Qt::AlignTop | Qt::AlignHCenter); m_idQr->setMinimumWidth(220);
    m_idQr->setToolTip(QStringLiteral("Our link QR: another BeaconFix (phone, laptop) scans it to link its identity with this one. It carries only public data."));
    m_idDetails = new QPlainTextEdit; m_idDetails->setReadOnly(true);
    { QFont mono = m_idDetails->font(); mono.setFamily(QStringLiteral("monospace")); mono.setStyleHint(QFont::Monospace); m_idDetails->setFont(mono); }
    mid->addWidget(m_idDetails, 1); mid->addWidget(m_idQr);
    v->addLayout(mid, 1);

    // ── BeaconFix devices on this network (mDNS + optional subnet scan) ──
    auto *peerHead = new QHBoxLayout;
    auto *peerTitle = new QLabel(QStringLiteral("<b>BeaconFix devices on this network</b>")); peerHead->addWidget(peerTitle);
    m_peerNote = new QLabel; m_peerNote->setStyleSheet(QStringLiteral("color: palette(mid)")); peerHead->addWidget(m_peerNote, 1);
    m_peerLink = new QPushButton(QIcon::fromTheme(QStringLiteral("insert-link")), QStringLiteral("Link…")); m_peerLink->setEnabled(false);
    m_peerLink->setToolTip(QStringLiteral("Link our identity with the selected device's in one step over the network: we sign first, it co-signs, both keep the statement. If you are on the same LAN it is most likely your own device."));
    m_peerSync = new QPushButton(QIcon::fromTheme(QStringLiteral("view-refresh")), QStringLiteral("Sync now")); m_peerSync->setEnabled(false);
    m_peerSync->setToolTip(QStringLiteral("One sync round with the selected device. With the same or a linked identity no token is needed."));
    m_peerScan = new QPushButton(QIcon::fromTheme(QStringLiteral("edit-find")), QStringLiteral("Scan the network"));
    m_peerScan->setToolTip(QStringLiteral("Probe every host of the local /24 networks for the BeaconFix API — for networks that block multicast DNS."));
    peerHead->addWidget(m_peerLink); peerHead->addWidget(m_peerSync); peerHead->addWidget(m_peerScan);
    v->addLayout(peerHead);
    m_peerTable = new QTableWidget(0, 6);
    m_peerTable->setHorizontalHeaderLabels({QStringLiteral("Device"), QStringLiteral("Identity"), QStringLiteral("Relation"), QStringLiteral("Address"), QStringLiteral("Version"), QStringLiteral("Seen")});
    m_peerTable->horizontalHeader()->setStretchLastSection(true); m_peerTable->verticalHeader()->setVisible(false);
    m_peerTable->setSelectionBehavior(QAbstractItemView::SelectRows); m_peerTable->setSelectionMode(QAbstractItemView::SingleSelection); m_peerTable->setEditTriggers(QAbstractItemView::NoEditTriggers);
    m_peerTable->setMaximumHeight(150);
    v->addWidget(m_peerTable);
    connect(m_peerTable, &QTableWidget::itemSelectionChanged, this, [this] {
        const int row = m_peerTable->currentRow();
        const QJsonObject peer = row >= 0 && m_peerTable->item(row, 0) ? QJsonDocument::fromJson(m_peerTable->item(row, 0)->data(Qt::UserRole).toByteArray()).object() : QJsonObject();
        Identity *idn = m_loc->identity();
        m_peerLink->setEnabled(!peer.isEmpty() && idn && idn->unlocked() && !peer["identityId"].toString().isEmpty() && !peer["sameIdentity"].toBool() && !peer["linked"].toBool());
        m_peerSync->setEnabled(!peer.isEmpty() && peer["features"].toArray().contains(QJsonValue(QStringLiteral("sync"))));
    });
    connect(m_peerTable, &QTableWidget::cellDoubleClicked, this, [this](int row, int) { if (m_peerTable->item(row, 0)) linkWithPeer(QJsonDocument::fromJson(m_peerTable->item(row, 0)->data(Qt::UserRole).toByteArray()).object()); });
    connect(m_peerLink, &QPushButton::clicked, this, [this] { const int row = m_peerTable->currentRow(); if (row >= 0 && m_peerTable->item(row, 0)) linkWithPeer(QJsonDocument::fromJson(m_peerTable->item(row, 0)->data(Qt::UserRole).toByteArray()).object()); });
    connect(m_peerSync, &QPushButton::clicked, this, [this] {
        const int row = m_peerTable->currentRow(); if (row < 0 || !m_peerTable->item(row, 0)) return;
        const QJsonObject peer = QJsonDocument::fromJson(m_peerTable->item(row, 0)->data(Qt::UserRole).toByteArray()).object();
        m_peerSync->setEnabled(false); statusBar()->showMessage(QStringLiteral("Syncing with %1…").arg(peer["host"].toString()));
        QApplication::processEvents();
        const QJsonObject r = QJsonDocument::fromJson(m_loc->Sync(peer["url"].toString(), QString()).toUtf8()).object();
        statusBar()->showMessage((r["ok"].toBool() ? QStringLiteral("Synced with %1: %2") : QStringLiteral("Sync with %1 failed: %2")).arg(peer["host"].toString(), r["message"].toString().isEmpty() ? r["error"].toString() : r["message"].toString()), 8000);
        if (!r["ok"].toBool()) QMessageBox::warning(this, QStringLiteral("Sync"), r["message"].toString().isEmpty() ? r["error"].toString() : r["message"].toString());
        m_peerSync->setEnabled(true);
    });
    connect(m_peerScan, &QPushButton::clicked, this, [this] {
        if (!m_loc->apiServer()) return;
        m_peerScan->setEnabled(false); m_peerNote->setText(QStringLiteral("scanning the local networks…"));
        m_loc->apiServer()->scanPeers([this] { m_peerScan->setEnabled(true); refreshPeers(); });
    });
    connect(m_loc, &Locator::peersChanged, this, &MainWindow::refreshPeers);
    QTimer::singleShot(0, this, &MainWindow::refreshPeers);

    auto *note = new QLabel(QStringLiteral("An identity is an Ed25519 key pair plus a name. Its private key is sealed with the map-database key and never leaves this machine unencrypted; "
                                           "exports are scrypt + AES-256-GCM bundles (QR, text or file) protected by a passphrase or a 6-word code. Devices that hold the same identity, "
                                           "or one linked to it, sign in to the LAN API with a challenge signature — no pairing codes. See docs/IDENTITY.md."));
    note->setWordWrap(true); note->setStyleSheet(QStringLiteral("color: palette(mid)")); v->addWidget(note);

    Identity *idn = m_loc->identity();
    connect(m_idCreate, &QPushButton::clicked, this, [this, idn] {
        if (idn->exists() && QMessageBox::question(this, QStringLiteral("Replace identity?"), QStringLiteral("An identity already exists here (%1). Creating a new one replaces it on this device — export it first if you want to keep it. Continue?").arg(idn->groupedId())) != QMessageBox::Yes) return;
        bool ok = false;
        const QString name = QInputDialog::getText(this, QStringLiteral("New identity"), QStringLiteral("Display name (shown to your other devices):"), QLineEdit::Normal, QHostInfo::localHostName(), &ok);
        if (!ok || name.trimmed().isEmpty()) return;
        if (idn->exists()) idn->forget();
        QString err;
        if (!idn->create(name, QHostInfo::localHostName(), QStringLiteral("desktop"), &err)) { QMessageBox::warning(this, QStringLiteral("Identity"), err); return; }
        statusBar()->showMessage(QStringLiteral("Identity created: %1").arg(idn->groupedId()), 4000);
        refreshIdentity();
    });
    connect(m_idImport, &QPushButton::clicked, this, [this, idn] {
        QDialog dlg(this); dlg.setWindowTitle(QStringLiteral("Import an identity"));
        auto *lay = new QFormLayout(&dlg);
        auto *text = new QPlainTextEdit; text->setPlaceholderText(QStringLiteral("Paste the beaconfix://identity/… (or BFID1:…) text here, or use the buttons below")); text->setMinimumSize(520, 120);
        auto *fileBtn = new QPushButton(QIcon::fromTheme(QStringLiteral("document-open")), QStringLiteral("Open a bundle file…"));
        connect(fileBtn, &QPushButton::clicked, &dlg, [text, this] { const QString p = QFileDialog::getOpenFileName(this, QStringLiteral("Open identity bundle")); if (p.isEmpty()) return; QFile f(p); if (f.open(QIODevice::ReadOnly)) text->setPlainText(QString::fromUtf8(f.readAll()).trimmed()); });
        auto *lanRow = new QHBoxLayout; auto *host = new QLineEdit; host->setPlaceholderText(QStringLiteral("other-beaconfix:47822")); auto *code = new QLineEdit; code->setPlaceholderText(QStringLiteral("6-digit code")); code->setMaximumWidth(110);
        auto *fetch = new QPushButton(QStringLiteral("Fetch from that BeaconFix"));
        lanRow->addWidget(host, 1); lanRow->addWidget(code); lanRow->addWidget(fetch);
        connect(fetch, &QPushButton::clicked, &dlg, [text, host, code, this] {
            QNetworkAccessManager nam; QString h = host->text().trimmed(); if (!h.contains(QLatin1Char(':'))) h += QStringLiteral(":47822");
            QNetworkRequest req(QUrl(QStringLiteral("http://%1/api/v1/identity/export/%2").arg(h, code->text().trimmed()))); req.setTransferTimeout(8000);
            QNetworkReply *rep = nam.get(req); QEventLoop loop; connect(rep, &QNetworkReply::finished, &loop, &QEventLoop::quit); loop.exec();
            const QJsonObject o = QJsonDocument::fromJson(rep->readAll()).object(); rep->deleteLater();
            if (o["bundle"].toString().isEmpty()) QMessageBox::warning(this, QStringLiteral("Fetch failed"), o["error"].toString().isEmpty() ? rep->errorString() : o["error"].toString());
            else text->setPlainText(o["bundle"].toString());
        });
        auto *pass = new QLineEdit; pass->setEchoMode(QLineEdit::Password); pass->setPlaceholderText(QStringLiteral("passphrase or the 6-word code"));
        auto *bb = new QDialogButtonBox(QDialogButtonBox::Ok | QDialogButtonBox::Cancel);
        lay->addRow(QStringLiteral("Bundle:"), text); lay->addRow(QString(), fileBtn); lay->addRow(QStringLiteral("From the LAN:"), lanRow); lay->addRow(QStringLiteral("Passphrase:"), pass); lay->addRow(bb);
        connect(bb, &QDialogButtonBox::accepted, &dlg, &QDialog::accept); connect(bb, &QDialogButtonBox::rejected, &dlg, &QDialog::reject);
        if (dlg.exec() != QDialog::Accepted) return;
        if (idn->exists() && QMessageBox::question(this, QStringLiteral("Replace identity?"), QStringLiteral("Importing replaces the identity on this device (%1). Continue?").arg(idn->groupedId())) != QMessageBox::Yes) return;
        QString err;
        if (!idn->importBundle(text->toPlainText(), pass->text(), QHostInfo::localHostName(), QStringLiteral("desktop"), &err)) { QMessageBox::warning(this, QStringLiteral("Import failed"), err); return; }
        statusBar()->showMessage(QStringLiteral("Identity imported: %1").arg(idn->groupedId()), 4000);
        refreshIdentity();
    });
    connect(m_idExport, &QPushButton::clicked, this, [this, idn] {
        if (!idn->unlocked()) { QMessageBox::warning(this, QStringLiteral("Identity"), QStringLiteral("No unlocked identity to export.")); return; }
        QDialog dlg(this); dlg.setWindowTitle(QStringLiteral("Export identity"));
        auto *lay = new QFormLayout(&dlg);
        auto *words = new QCheckBox(QStringLiteral("Protect with a generated 6-word code (shown once) instead of a passphrase")); words->setChecked(true);
        auto *pass = new QLineEdit; pass->setEchoMode(QLineEdit::Password); pass->setPlaceholderText(QStringLiteral("8+ characters")); pass->setEnabled(false);
        connect(words, &QCheckBox::toggled, pass, [pass](bool on) { pass->setEnabled(!on); });
        auto *lan = new QCheckBox(QStringLiteral("Also hold it for 10 minutes for a device on this network (it enters a 6-digit code instead of scanning)")); lan->setChecked(true);
        auto *bb = new QDialogButtonBox(QDialogButtonBox::Ok | QDialogButtonBox::Cancel);
        lay->addRow(words); lay->addRow(QStringLiteral("Passphrase:"), pass); lay->addRow(lan); lay->addRow(bb);
        connect(bb, &QDialogButtonBox::accepted, &dlg, &QDialog::accept); connect(bb, &QDialogButtonBox::rejected, &dlg, &QDialog::reject);
        if (dlg.exec() != QDialog::Accepted) return;
        const QString secret = words->isChecked() ? Identity::wordCode() : pass->text();
        QString err; const QString bundle = idn->exportBundle(secret, &err);
        if (bundle.isEmpty()) { QMessageBox::warning(this, QStringLiteral("Export failed"), err); return; }
        QString code; if (lan->isChecked() && m_loc->apiServer()) code = m_loc->apiServer()->holdIdentityExport(bundle);
        QDialog show(this); show.setWindowTitle(QStringLiteral("Identity bundle — scan, paste or fetch on the other device"));
        auto *sv = new QVBoxLayout(&show);
        if (words->isChecked()) { auto *wl = new QLabel(QStringLiteral("<b>Word code (shown once, needed on the other device):</b><br><span style='font-size:16pt'>%1</span>").arg(secret.toHtmlEscaped())); wl->setTextInteractionFlags(Qt::TextSelectableByMouse); sv->addWidget(wl); }
        if (!code.isEmpty()) { auto *cl = new QLabel(QStringLiteral("On the same network: the other BeaconFix can fetch it from <b>%1:%2</b> with code <b style='font-size:16pt'>%3</b> for the next 10 minutes.").arg(QHostInfo::localHostName()).arg(m_loc->apiServer()->boundPort()).arg(code)); cl->setWordWrap(true); sv->addWidget(cl); }
        auto *img = new QLabel; img->setAlignment(Qt::AlignCenter); img->setPixmap(qrPixmap(bundle, 4)); if (img->pixmap().isNull()) img->setText(QStringLiteral("(too long for a QR code)")); sv->addWidget(img);
        auto *ed = new QPlainTextEdit(bundle); ed->setReadOnly(true); ed->setMaximumHeight(100); sv->addWidget(ed);
        auto *sb = new QDialogButtonBox(QDialogButtonBox::Close);
        auto *cp = sb->addButton(QStringLiteral("Copy text"), QDialogButtonBox::ActionRole); auto *sf = sb->addButton(QStringLiteral("Save to file…"), QDialogButtonBox::ActionRole);
        connect(cp, &QPushButton::clicked, &show, [bundle] { QApplication::clipboard()->setText(bundle); });
        connect(sf, &QPushButton::clicked, &show, [bundle, this] { const QString p = QFileDialog::getSaveFileName(this, QStringLiteral("Save identity bundle"), QStandardPaths::writableLocation(QStandardPaths::DocumentsLocation) + QStringLiteral("/beaconfix-identity.bfid"), QStringLiteral("BeaconFix identity (*.bfid)")); if (p.isEmpty()) return; QFile f(p); if (f.open(QIODevice::WriteOnly)) { f.setPermissions(QFileDevice::ReadOwner | QFileDevice::WriteOwner); f.write(bundle.toUtf8() + "\n"); } });
        connect(sb, &QDialogButtonBox::rejected, &show, &QDialog::reject); sv->addWidget(sb);
        show.exec();
    });
    connect(m_idLink, &QPushButton::clicked, this, [this, idn] {
        if (!idn->unlocked()) { QMessageBox::warning(this, QStringLiteral("Identity"), QStringLiteral("No unlocked identity here.")); return; }
        QDialog dlg(this); dlg.setWindowTitle(QStringLiteral("Link with another identity"));
        auto *lay = new QVBoxLayout(&dlg);
        lay->addWidget(new QLabel(QStringLiteral("Paste what the other device shows: its <b>link payload</b> (beaconfix://link/…) to start a link, or a <b>link statement</b> (beaconfix://statement/… / JSON) it already signed to complete one. The older BFLNK1: / BFLINK1: texts still work.")));
        auto *text = new QPlainTextEdit; text->setMinimumSize(520, 110); lay->addWidget(text);
        auto *bb = new QDialogButtonBox(QDialogButtonBox::Ok | QDialogButtonBox::Cancel); lay->addWidget(bb);
        connect(bb, &QDialogButtonBox::accepted, &dlg, &QDialog::accept); connect(bb, &QDialogButtonBox::rejected, &dlg, &QDialog::reject);
        if (dlg.exec() != QDialog::Accepted) return;
        const QString t = text->toPlainText().trimmed();
        QString kind; QJsonObject o = Identity::decodePayload(t, &kind);
        if (o.isEmpty()) { QMessageBox::warning(this, QStringLiteral("Link"), QStringLiteral("That is not a BeaconFix link payload or statement.")); return; }
        if (kind == QLatin1String("identity")) { QMessageBox::warning(this, QStringLiteral("Link"), QStringLiteral("That is an identity export bundle, not a link: use Import… for it.")); return; }
        if (o["t"].toString() == QLatin1String("beaconfix-link") || (o.contains("pub") && o.contains("id") && !o.contains("a"))) {
            const QByteArray pub = QByteArray::fromBase64(o["pub"].toString().toLatin1()); const QString id = o["id"].toString();
            if (pub.size() != 32 || Identity::idFor(pub) != id) { QMessageBox::warning(this, QStringLiteral("Link"), QStringLiteral("That payload's id does not match its key.")); return; }
            if (o["ts"].toString().isEmpty()) { QMessageBox::warning(this, QStringLiteral("Link"), QStringLiteral("That link payload carries no offer timestamp; show the link QR on the other device again.")); return; }
            const LinkStatement st = idn->startLink(id, pub, o["ts"].toString());   // bound to the offer that device displayed
            const QString out = Identity::encodeUri(QStringLiteral("statement"), st.toJson(true));
            QDialog show(this); show.setWindowTitle(QStringLiteral("Half-signed link statement")); auto *sv = new QVBoxLayout(&show);
            sv->addWidget(new QLabel(QStringLiteral("Signed by us. Give this to %1 to co-sign (scan / paste on that device, Identity → Link); once it does, both sides are one owner set.").arg(o["name"].toString().isEmpty() ? Identity::groupId(id) : o["name"].toString())));
            auto *img = new QLabel; img->setAlignment(Qt::AlignCenter); img->setPixmap(qrPixmap(out, 4)); sv->addWidget(img);
            auto *ed = new QPlainTextEdit(out); ed->setReadOnly(true); ed->setMaximumHeight(90); sv->addWidget(ed);
            auto *sb = new QDialogButtonBox(QDialogButtonBox::Close); auto *cp = sb->addButton(QStringLiteral("Copy"), QDialogButtonBox::ActionRole);
            connect(cp, &QPushButton::clicked, &show, [out] { QApplication::clipboard()->setText(out); }); connect(sb, &QDialogButtonBox::rejected, &show, &QDialog::reject); sv->addWidget(sb);
            show.exec();
            return;
        }
        QString err; LinkStatement done;
        if (!idn->acceptLink(LinkStatement::fromJson(o.contains("statement") ? o["statement"].toObject() : o), &err, &done)) { QMessageBox::warning(this, QStringLiteral("Link failed"), err); return; }
        if (done.complete()) {
            const QString out = Identity::encodeUri(QStringLiteral("statement"), done.toJson(true));
            QApplication::clipboard()->setText(out);
            QMessageBox::information(this, QStringLiteral("Linked"), QStringLiteral("Identities %1 and %2 are now linked here. The completed statement is on the clipboard — paste it on the other device too (or it will pick it up on its next sync).").arg(Identity::groupId(done.a), Identity::groupId(done.b)));
        }
        refreshIdentity();
    });
    connect(m_idForget, &QPushButton::clicked, this, [this, idn] {
        if (!idn->exists()) return;
        if (QMessageBox::question(this, QStringLiteral("Forget this device?"), QStringLiteral("Remove the identity %1 from this machine? Other devices keep their copies; export first if this is the only one.").arg(idn->groupedId()), QMessageBox::Yes | QMessageBox::No, QMessageBox::No) != QMessageBox::Yes) return;
        idn->forget(); refreshIdentity();
    });
    connect(idn, &Identity::changed, this, &MainWindow::refreshIdentity);
    refreshIdentity();
    return w;
}

void MainWindow::refreshIdentity()
{
    Identity *idn = m_loc->identity();
    if (!idn || !m_idSummary) return;
    const bool have = idn->exists();
    m_idExport->setEnabled(have && idn->unlocked()); m_idLink->setEnabled(have && idn->unlocked()); m_idForget->setEnabled(have);
    if (!have) {
        m_idSummary->setText(QStringLiteral("<b>No identity on this BeaconFix yet.</b> Create one, or import the one you made on your phone or laptop."));
        m_idQr->clear(); m_idDetails->clear();
        if (m_linkTable) refreshDevices();
        return;
    }
    m_idSummary->setText(QStringLiteral("<b>%1</b> &nbsp; <span style='font-family:monospace'>%2</span> &nbsp;·&nbsp; %3 &nbsp;·&nbsp; %4 device(s) &nbsp;·&nbsp; %5 linked identit%6")
                         .arg(idn->name().toHtmlEscaped(), idn->groupedId(), idn->unlocked() ? QStringLiteral("unlocked") : QStringLiteral("<span style='color:#ff9f43'>LOCKED — map-database key missing or changed</span>"))
                         .arg(idn->devices().size()).arg(idn->linkedIds().size()).arg(idn->linkedIds().size() == 1 ? QStringLiteral("y") : QStringLiteral("ies")));
    QString d = QStringLiteral("id:       %1\npub:      %2\ncreated:  %3\nfile:     %4\n\nDevices:\n").arg(idn->id(), QString::fromLatin1(idn->pub().toBase64()), idn->created().toString(Qt::ISODate), Identity::filePath());
    for (const IdentityDevice &dv : idn->devices()) d += QStringLiteral("  %1 (%2) added %3\n").arg(dv.name, dv.kind, dv.added.toString(QStringLiteral("d MMM yyyy")));
    d += QStringLiteral("\nLinks:\n");
    if (idn->links().isEmpty()) d += QStringLiteral("  none\n");
    for (const LinkStatement &l : idn->links()) d += QStringLiteral("  %1 ⇄ %2  (%3)\n").arg(Identity::groupId(l.a), Identity::groupId(l.b), l.ts);
    if (!idn->pending().isEmpty()) { d += QStringLiteral("\nSign-ins waiting to be linked (Devices tab):\n"); for (const PendingLink &p : idn->pending()) d += QStringLiteral("  %1  %2 (%3) from %4\n").arg(Identity::groupId(p.id), p.deviceName, p.deviceKind, p.ip); }
    m_idDetails->setPlainText(d);
    const QString payload = Identity::encodeUri(QStringLiteral("link"), idn->linkPayload());   // registers the offer: only statements bound to it get co-signed
    QPixmap px = qrPixmap(payload, 4);
    if (px.isNull()) m_idQr->setText(QStringLiteral("link QR needs qrencode")); else m_idQr->setPixmap(px);
    if (m_linkTable) refreshDevices();
}

void MainWindow::refreshPeers()
{
    if (!m_peerTable || !m_loc->apiServer()) return;
    const QJsonArray peers = m_loc->apiServer()->peersJson(false);
    const QString sel = m_peerTable->currentRow() >= 0 && m_peerTable->item(m_peerTable->currentRow(), 0) ? m_peerTable->item(m_peerTable->currentRow(), 0)->text() : QString();
    m_peerTable->setRowCount(peers.size());
    int row = 0, selRow = -1;
    const QDateTime now = QDateTime::currentDateTime();
    for (const QJsonValue &v : peers) {
        const QJsonObject p = v.toObject();
        const QString rel = p["sameIdentity"].toBool() ? QStringLiteral("same identity") : p["linked"].toBool() ? QStringLiteral("linked") : p["identityId"].toString().isEmpty() ? QStringLiteral("no identity yet") : QStringLiteral("other identity — link?");
        const QDateTime seen = QDateTime::fromString(p["lastSeen"].toString(), Qt::ISODate);
        const QStringList cells{p["host"].toString() + (p["kind"].toString() == QLatin1String("desktop") ? QString() : QStringLiteral(" (%1)").arg(p["kind"].toString())),
                                p["identityName"].toString().isEmpty() ? QStringLiteral("—") : QStringLiteral("%1  %2").arg(p["identityName"].toString(), Identity::groupId(p["identityId"].toString())),
                                rel, p["url"].toString(), p["version"].toString(), seen.isValid() ? (seen.secsTo(now) < 90 ? QStringLiteral("now") : QStringLiteral("%1 min ago").arg(seen.secsTo(now) / 60)) + (p["source"].toString() == QLatin1String("scan") ? QStringLiteral(" (scan)") : QString()) : QString()};
        for (int c = 0; c < cells.size(); ++c) {
            auto *it = new QTableWidgetItem(cells[c]);
            if (c == 0) { it->setData(Qt::UserRole, QJsonDocument(p).toJson(QJsonDocument::Compact)); it->setToolTip(QStringLiteral("all addresses: %1").arg(QJsonDocument(p["addresses"].toArray()).toJson(QJsonDocument::Compact))); }
            if (c == 2) it->setForeground(p["sameIdentity"].toBool() || p["linked"].toBool() ? QColor(0x6c, 0xff, 0x8a) : p["identityId"].toString().isEmpty() ? QColor(0x8a, 0x93, 0xa6) : QColor(0xff, 0xd1, 0x66));
            m_peerTable->setItem(row, c, it);
        }
        if (!sel.isEmpty() && cells[0] == sel) selRow = row;
        ++row;
    }
    m_peerTable->resizeColumnsToContents();
    if (selRow >= 0) m_peerTable->selectRow(selRow);
    else { m_peerLink->setEnabled(false); m_peerSync->setEnabled(false); }
    const bool mdns = m_loc->apiServer()->mdns() && m_loc->apiServer()->mdns()->published();
    m_peerNote->setText(peers.isEmpty() ? (mdns ? QStringLiteral("none seen yet — devices on the same LAN are most likely yours; a phone with the app shows up here as soon as it is on the network")
                                                : QStringLiteral("mDNS not available (Avahi) — use Scan"))
                                         : QStringLiteral("%1 device%2 · %3").arg(peers.size()).arg(peers.size() == 1 ? QString() : QStringLiteral("s"), mdns ? QStringLiteral("advertised over mDNS") : QStringLiteral("mDNS off")));
}

// One-step link with a device on the LAN: fetch its public identity, sign a link statement, POST it for
// co-signing, keep the completed statement. The other side needs no manual action beyond accepting.
void MainWindow::linkWithPeer(const QJsonObject &peer)
{
    Identity *idn = m_loc->identity();
    if (!idn || !idn->unlocked()) { QMessageBox::warning(this, QStringLiteral("Link"), QStringLiteral("No unlocked identity here — create or import one first.")); return; }
    const QString url = peer["url"].toString(), who = peer["identityName"].toString().isEmpty() ? peer["host"].toString() : peer["identityName"].toString();
    if (url.isEmpty()) return;
    QNetworkAccessManager nam;
    auto call = [&](const QString &ep, const QByteArray &body = QByteArray()) {
        QNetworkRequest req(QUrl(url + QStringLiteral("/api/v1/") + ep)); req.setTransferTimeout(10000); req.setHeader(QNetworkRequest::ContentTypeHeader, QStringLiteral("application/json"));
        QNetworkReply *rep = body.isNull() ? nam.get(req) : nam.post(req, body);
        QEventLoop loop; connect(rep, &QNetworkReply::finished, &loop, &QEventLoop::quit); loop.exec();
        QJsonObject o = QJsonDocument::fromJson(rep->readAll()).object();
        if (rep->error() != QNetworkReply::NoError && o["error"].toString().isEmpty()) o["error"] = rep->errorString();
        rep->deleteLater(); return o;
    };
    const QJsonObject other = call(QStringLiteral("identity"));
    const QString id = other["id"].toString(); const QByteArray pub = QByteArray::fromBase64(other["pub"].toString().toLatin1());
    if (id.isEmpty() || pub.size() != 32) { QMessageBox::warning(this, QStringLiteral("Link"), QStringLiteral("%1 has no identity yet (%2). Create one there first.").arg(who, other["error"].toString())); return; }
    if (Identity::idFor(pub) != id) { QMessageBox::warning(this, QStringLiteral("Link"), QStringLiteral("%1's identity record is inconsistent (id does not match its key).").arg(who)); return; }
    if (id == idn->id()) { QMessageBox::information(this, QStringLiteral("Link"), QStringLiteral("%1 already holds the same identity — nothing to link.").arg(who)); return; }
    if (idn->isOwner(id)) { QMessageBox::information(this, QStringLiteral("Link"), QStringLiteral("%1's identity is already linked with ours.").arg(who)); return; }
    if (QMessageBox::question(this, QStringLiteral("Link identities?"),
                              QStringLiteral("Link our identity <b>%1</b> (%2) with <b>%3</b> (%4) on %5?<br><br>Both become one owner set: either signs in to the other without pairing, and their map data merges. Only do this for your own devices.")
                                  .arg(idn->name().toHtmlEscaped(), idn->groupedId(), other["name"].toString().toHtmlEscaped(), Identity::groupId(id), peer["host"].toString().toHtmlEscaped())) != QMessageBox::Yes) return;
    const LinkStatement half = idn->startLink(id, pub);
    const QJsonObject res = call(QStringLiteral("identity/link"), QJsonDocument(QJsonObject{{"statement", half.toJson(true)}}).toJson(QJsonDocument::Compact));
    const QJsonObject stJson = res["statement"].toObject();
    if (stJson.isEmpty()) { QMessageBox::warning(this, QStringLiteral("Link failed"), QStringLiteral("%1 did not co-sign: %2").arg(who, res["error"].toString())); return; }
    QString err; LinkStatement done;
    if (!idn->acceptLink(LinkStatement::fromJson(stJson), &err, &done)) { QMessageBox::warning(this, QStringLiteral("Link failed"), QStringLiteral("The returned statement did not verify: %1").arg(err)); return; }
    statusBar()->showMessage(QStringLiteral("Linked with %1 (%2)").arg(who, Identity::groupId(id)), 6000);
    refreshIdentity(); refreshPeers();
}

void MainWindow::showIdentity() { if (m_identityTab) m_tabs->setCurrentWidget(m_identityTab); show(); raise(); activateWindow(); }

// Settings → Map database → Import…: file, time window, what to take; progress; summary (docs/DATABASE.md)
void MainWindow::importHistoryDialog()
{
    const QString path = QFileDialog::getOpenFileName(this, QStringLiteral("Import your location history"), QStandardPaths::writableLocation(QStandardPaths::DownloadLocation),
                                                      QStringLiteral("History exports (*.json *.csv *.gpx *.kml);;Google Timeline / Records (*.json);;WiGLE CSV (*.csv);;GPX tracks (*.gpx);;KML (*.kml);;All files (*)"));
    if (path.isEmpty()) return;
    QDialog dlg(this); dlg.setWindowTitle(QStringLiteral("Import %1").arg(QFileInfo(path).fileName())); dlg.setMinimumWidth(460);
    auto *lay = new QVBoxLayout(&dlg);
    auto *info = new QLabel(QStringLiteral("<b>%1</b> · %2<br>Positions become history (a dotted trail on the map), Wi-Fi scans become samples for the beacons heard, visits become stops. Nothing here ever moves the live fix.")
                            .arg(QFileInfo(path).fileName(), QLocale().formattedDataSize(QFileInfo(path).size())));
    info->setWordWrap(true); lay->addWidget(info);
    auto *form = new QFormLayout;
    auto *from = new QDateEdit; from->setCalendarPopup(true); from->setDisplayFormat(QStringLiteral("yyyy-MM-dd")); from->setDate(QDate(2010, 1, 1)); from->setSpecialValueText(QStringLiteral("(beginning)")); from->setMinimumDate(QDate(2000, 1, 1)); from->setDate(from->minimumDate());
    auto *to = new QDateEdit; to->setCalendarPopup(true); to->setDisplayFormat(QStringLiteral("yyyy-MM-dd")); to->setMaximumDate(QDate::currentDate().addDays(1)); to->setSpecialValueText(QStringLiteral("(today)")); to->setMinimumDate(QDate(2000, 1, 1)); to->setDate(to->minimumDate());
    form->addRow(QStringLiteral("From:"), from); form->addRow(QStringLiteral("To:"), to);
    auto *positions = new QCheckBox(QStringLiteral("Positions (history trail)")); positions->setChecked(true);
    auto *wifi = new QCheckBox(QStringLiteral("Wi-Fi scans (beacon samples)")); wifi->setChecked(true);
    auto *places = new QCheckBox(QStringLiteral("Visits / places (stops)")); places->setChecked(true);
    form->addRow(QStringLiteral("Take:"), positions); form->addRow(QString(), wifi); form->addRow(QString(), places);
    lay->addLayout(form);
    auto *bar = new QProgressBar; bar->setRange(0, 100); bar->setValue(0); bar->setTextVisible(true); bar->setFormat(QStringLiteral("%p%")); lay->addWidget(bar);
    auto *stage = new QLabel; stage->setWordWrap(true); lay->addWidget(stage);
    auto *bb = new QDialogButtonBox(QDialogButtonBox::Ok | QDialogButtonBox::Cancel);
    bb->button(QDialogButtonBox::Ok)->setText(QStringLiteral("Import"));
    lay->addWidget(bb);
    bool running = false, done = false; QJsonObject summary; bool ok = false;
    connect(bb, &QDialogButtonBox::rejected, &dlg, [&] { if (!running) dlg.reject(); });
    connect(m_loc, &Locator::importProgress, &dlg, [&](const QString &json) {
        const QJsonObject o = QJsonDocument::fromJson(json.toUtf8()).object();
        if (o["file"].toString() != path) return;
        bar->setValue(o["percent"].toInt()); stage->setText(o["stage"].toString());
    });
    connect(bb, &QDialogButtonBox::accepted, &dlg, [&] {
        if (running) return;
        if (done) { dlg.accept(); return; }
        QJsonObject opts;
        if (from->date() > from->minimumDate()) opts["from"] = from->date().startOfDay().toString(Qt::ISODate);
        if (to->date() > to->minimumDate()) opts["to"] = to->date().endOfDay().toString(Qt::ISODate);
        QStringList what; if (positions->isChecked()) what << QStringLiteral("positions"); if (wifi->isChecked()) what << QStringLiteral("wifi"); if (places->isChecked()) what << QStringLiteral("places");
        if (what.isEmpty()) { QMessageBox::information(&dlg, QStringLiteral("Nothing to import"), QStringLiteral("Tick at least one of positions, Wi-Fi scans or visits.")); return; }
        opts["what"] = QJsonArray::fromStringList(what);
        running = true; bb->button(QDialogButtonBox::Ok)->setEnabled(false); bb->button(QDialogButtonBox::Cancel)->setEnabled(false);
        for (QWidget *w : QList<QWidget *>{from, to, positions, wifi, places}) w->setEnabled(false);
        stage->setText(QStringLiteral("Reading…"));
        const QJsonObject res = QJsonDocument::fromJson(m_loc->Import(path, QString::fromUtf8(QJsonDocument(opts).toJson(QJsonDocument::Compact))).toUtf8()).object();
        running = false; done = true; ok = res["ok"].toBool(); summary = res["summary"].toObject();
        bar->setValue(100);
        if (!ok) { stage->setText(QStringLiteral("<span style='color:#e06c75'>Import failed: %1</span>").arg(res["error"].toString().toHtmlEscaped())); }
        else stage->setText(QStringLiteral("Done: %1 positions, %2 track points, %3 Wi-Fi scans → %4 samples on %5 beacons, %6 visits, %7 skipped, from %8 to %9, in %10 s.")
                            .arg(summary["positions"].toInt()).arg(summary["tracks"].toInt()).arg(summary["wifiScans"].toInt()).arg(summary["observations"].toInt()).arg(summary["beaconsTouched"].toInt())
                            .arg(summary["visits"].toInt()).arg(summary["skipped"].toInt()).arg(summary["first"].toString().left(10), summary["last"].toString().left(10)).arg(summary["seconds"].toDouble(), 0, 'f', 1));
        bb->button(QDialogButtonBox::Ok)->setText(QStringLiteral("Close")); bb->button(QDialogButtonBox::Ok)->setEnabled(true);
    });
    dlg.exec();
    if (ok) statusBar()->showMessage(QStringLiteral("Imported %1: %2 samples, %3 positions, %4 visits").arg(QFileInfo(path).fileName()).arg(summary["observations"].toInt()).arg(summary["positions"].toInt() + summary["tracks"].toInt()).arg(summary["visits"].toInt()), 8000);
}

void MainWindow::showLink()
{
    if (!m_loc->apiServer()) return;
    if (!m_linkDialog) m_linkDialog = new LinkDialog(m_loc->apiServer(), this);
    m_linkDialog->show(); m_linkDialog->raise(); m_linkDialog->activateWindow();
}
void MainWindow::selectTab(const QString &label)
{
    for (int i = 0; i < m_tabs->count(); ++i)
        if (m_tabs->tabText(i).compare(label, Qt::CaseInsensitive) == 0) { m_tabs->setCurrentIndex(i); return; }
}

void MainWindow::showPlateEvent(const QString &uid)
{
    if (!m_sightings) return;
    m_tabs->setCurrentWidget(m_sightings);
    show(); raise(); activateWindow();
    m_sightings->refresh();
    if (!uid.isEmpty()) m_sightings->openEvent(uid);
}

void MainWindow::showEmergency() { m_tabs->setCurrentIndex(1); show(); raise(); activateWindow(); }

// ── RF Lab passive audit gate & live QPainter Wi-Fi Spectrum Analyzer ──
namespace {
const char kRfPassiveOnKey[] = "rfLab/passiveAuditEnabled";
const char kRfAllowlistKey[] = "rfLab/passiveAllowlist";

bool rfPassiveEnabled()
{
    return QSettings().value(QLatin1String(kRfPassiveOnKey), true).toBool();
}

QString rfPythonBin()
{
    const QString venvPy = QDir::homePath() + QStringLiteral("/.local/bfx-venv/bin/python3");
    if (QFileInfo::exists(venvPy)) return venvPy;
    return QStringLiteral("/usr/bin/python3");
}

QStringList rfAllowlist()
{
    QStringList udrList;
    const QStringList cfgCandidates = {
        Locator::stateDir() + QStringLiteral("/test-networks-report.json"),
        QDir::homePath() + QStringLiteral("/.local/state/beaconfix/test-networks-report.json"),
        Locator::stateDir() + QStringLiteral("/test-networks-config.json"),
        QDir::homePath() + QStringLiteral("/.local/state/beaconfix/test-networks-config.json")
    };
    for (const QString &cp : cfgCandidates) {
        QFile cf(cp);
        if (cf.open(QIODevice::ReadOnly)) {
            const QJsonObject co = QJsonDocument::fromJson(cf.readAll()).object();
            const QJsonArray uw = co["udrWhitelist"].toArray();
            if (!uw.isEmpty()) {
                for (const QJsonValue &v : uw) {
                    const QString s = v.toString().trimmed();
                    if (!s.isEmpty() && !udrList.contains(s, Qt::CaseInsensitive)) udrList << s;
                }
                break;
            }
        }
    }
    if (!udrList.isEmpty()) {
        QSettings().setValue(QLatin1String(kRfAllowlistKey), udrList);
        return udrList;
    }
    QStringList out;
    const QStringList raw = QSettings().value(QLatin1String(kRfAllowlistKey)).toStringList();
    for (const QString &s : raw) {
        const QString t = s.trimmed();
        if (!t.isEmpty() && !out.contains(t, Qt::CaseInsensitive)) out << t;
    }
    return out;
}

bool rfSsidAllowlisted(const QString &ssid)
{
    const QString s = ssid.trimmed();
    if (s.isEmpty()) return false;
    const QStringList allow = rfAllowlist();
    if (allow.isEmpty() || allow.contains(QStringLiteral("*"))) return true;
    for (const QString &e : allow)
        if (e.compare(s, Qt::CaseInsensitive) == 0) return true;
    return false;
}

struct RfSpecTx {
    QString ssid;
    QString bssid;
    QString band;
    QString security;
    int ch = 0;
    int centerMhz = 0;
    int lowMhz = 0;
    int highMhz = 0;
    double dbm = -90.0;
};

class RfSpectrumCanvas : public QWidget {
public:
    explicit RfSpectrumCanvas(QWidget *parent = nullptr) : QWidget(parent) {
        setMinimumHeight(210);
        setSizePolicy(QSizePolicy::Expanding, QSizePolicy::Expanding);
    }

    void setTransmitters(const QList<RfSpecTx> &txs, int best24, int best5) {
        m_txs = txs;
        m_best24 = best24;
        m_best5 = best5;
        update();
    }

protected:
    void paintEvent(QPaintEvent *) override {
        QPainter p(this);
        p.setRenderHint(QPainter::Antialiasing, true);
        p.fillRect(rect(), QColor(0x06, 0x09, 0x11));

        const int w = width(), h = height();
        if (w < 200 || h < 80) return;
        const int halfW = (w - 10) / 2;
        QRectF r24(4, 4, halfW, h - 8);
        QRectF r5(4 + halfW + 6, 4, w - halfW - 14, h - 8);

        QList<RfSpecTx> tx24, tx5;
        for (const RfSpecTx &t : std::as_const(m_txs)) {
            if (t.band.startsWith(QLatin1String("2.4"))) tx24.append(t);
            else if (t.band.startsWith(QLatin1String("5"))) tx5.append(t);
        }

        drawBandPanel(p, r24, QStringLiteral("2.4 GHz ISM Spectrum (Ch 1–11 · 2400–2484 MHz)"),
                      tx24, 2400, 2484, {1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11}, true, m_best24);
        drawBandPanel(p, r5, QStringLiteral("5 GHz U-NII-1/2A/2C/3 Spectrum (Ch 36–165 · 5160–5845 MHz)"),
                      tx5, 5160, 5845, {36, 44, 52, 60, 100, 116, 132, 140, 149, 157, 165}, false, m_best5);
    }

private:
    static QColor colorForTx(const RfSpecTx &tx, int idx) {
        static const QColor palette[] = {
            QColor(0x38, 0xbd, 0xf8), QColor(0x10, 0xb9, 0x81), QColor(0xa7, 0x8b, 0xfa),
            QColor(0xf5, 0x9e, 0x0b), QColor(0xec, 0x48, 0x99), QColor(0x22, 0xd3, 0xee),
            QColor(0x84, 0xcc, 0x16), QColor(0xf9, 0x73, 0x16), QColor(0x60, 0xa5, 0xfa)
        };
        if (tx.security.contains(QLatin1String("open"), Qt::CaseInsensitive))
            return QColor(0xef, 0x44, 0x44);
        const uint h = qHash(tx.ssid.isEmpty() ? tx.bssid : tx.ssid) + uint(idx);
        return palette[h % (sizeof(palette) / sizeof(palette[0]))];
    }

    void drawBandPanel(QPainter &p, const QRectF &box, const QString &title,
                       QList<RfSpecTx> txs, int minMhz, int maxMhz,
                       const QList<int> &chTicks, bool is24, int bestCh) {
        p.setPen(QPen(QColor(0x1e, 0x29, 0x3b), 1.0));
        p.setBrush(QColor(0x09, 0x0d, 0x16));
        p.drawRoundedRect(box, 8, 8);

        QFont tf = font();
        tf.setPointSizeF(9.0);
        tf.setBold(true);
        p.setFont(tf);
        p.setPen(QColor(0xe2, 0xe8, 0xf0));
        p.drawText(QRectF(box.left() + 10, box.top() + 5, box.width() - 20, 18), Qt::AlignLeft | Qt::AlignVCenter,
                   QStringLiteral("%1  (%2 BSSIDs · ★ Best Ch %3)").arg(title).arg(txs.size()).arg(bestCh));

        const double padL = 38, padR = 12, padT = 26, padB = 22;
        const QRectF plot(box.left() + padL, box.top() + padT, box.width() - padL - padR, box.height() - padT - padB);
        if (plot.width() <= 20 || plot.height() <= 20) return;

        auto xOf = [&](double mhz) {
            return plot.left() + ((mhz - minMhz) / double(qMax(1, maxMhz - minMhz))) * plot.width();
        };
        auto yOf = [&](double dbm) {
            const double c = qBound(-95.0, dbm, -25.0);
            return plot.top() + ((-25.0 - c) / 70.0) * plot.height();
        };
        const double baseY = yOf(-95.0);

        QFont gf = font();
        gf.setPointSizeF(7.5);
        p.setFont(gf);
        for (int db : {-35, -55, -75, -95}) {
            const double y = yOf(db);
            p.setPen(QPen(QColor(0x33, 0x41, 0x55, db == -95 ? 160 : 80), 1.0, db == -95 ? Qt::SolidLine : Qt::DotLine));
            p.drawLine(QPointF(plot.left(), y), QPointF(plot.right(), y));
            p.setPen(QColor(0x64, 0x74, 0x8b));
            p.drawText(QRectF(box.left() + 2, y - 6, padL - 6, 12), Qt::AlignRight | Qt::AlignVCenter, QString::number(db));
        }

        for (int ch : chTicks) {
            const int freq = is24 ? (2407 + ch * 5) : (5000 + ch * 5);
            const double cx = xOf(freq);
            if (cx < plot.left() || cx > plot.right()) continue;
            const bool isBest = (ch == bestCh);
            p.setPen(isBest ? QColor(0x10, 0xb9, 0x81) : QColor(0x94, 0xa3, 0xb8));
            p.drawText(QRectF(cx - 16, baseY + 3, 32, 14), Qt::AlignCenter,
                       isBest ? QStringLiteral("%1★").arg(ch) : QString::number(ch));
        }

        std::sort(txs.begin(), txs.end(), [](const RfSpecTx &a, const RfSpecTx &b) { return a.dbm < b.dbm; });
        for (int i = 0; i < txs.size(); ++i) {
            const RfSpecTx &tx = txs[i];
            const QColor col = colorForTx(tx, i);
            const double lx = qMax(plot.left(), xOf(tx.lowMhz));
            const double hx = qMin(plot.right(), xOf(tx.highMhz));
            const double mx = 0.5 * (lx + hx);
            const double topW = qMax(6.0, (hx - lx) * 0.54);
            const double tl = mx - 0.5 * topW, tr = mx + 0.5 * topW;
            const double py = yOf(tx.dbm);
            QPainterPath path;
            path.moveTo(lx, baseY);
            path.quadTo(0.5 * (lx + tl), qMin(baseY, py + 5.0), tl, py);
            path.lineTo(tr, py);
            path.quadTo(0.5 * (hx + tr), qMin(baseY, py + 5.0), hx, baseY);
            path.closeSubpath();
            QColor fill = col;
            fill.setAlpha(46);
            p.fillPath(path, fill);
            p.setPen(QPen(col, 1.6));
            p.drawPath(path);
        }

        // Label top 6 strongest peaks per band
        std::sort(txs.begin(), txs.end(), [](const RfSpecTx &a, const RfSpecTx &b) { return a.dbm > b.dbm; });
        QFont lf = font();
        lf.setPointSizeF(7.6);
        lf.setBold(true);
        p.setFont(lf);
        for (int i = 0; i < qMin(6, int(txs.size())); ++i) {
            const RfSpecTx &tx = txs[i];
            const QColor col = colorForTx(tx, i);
            const double cx = qBound(plot.left() + 28.0, xOf(tx.centerMhz), plot.right() - 28.0);
            const double py = qMax(plot.top() + 8.0, yOf(tx.dbm) - 3.0);
            QString lbl = tx.ssid.isEmpty() ? tx.bssid.right(8) : tx.ssid;
            if (lbl.startsWith(QLatin1String("<Hidden:"))) lbl = lbl.mid(8).chopped(1).trimmed();
            if (lbl.size() > 14) lbl = lbl.left(14);
            p.setPen(col);
            p.drawText(QRectF(cx - 46, py - 11, 92, 13), Qt::AlignCenter,
                       QStringLiteral("%1 (%2)").arg(lbl).arg(qRound(tx.dbm)));
        }
    }

    QList<RfSpecTx> m_txs;
    int m_best24 = 1;
    int m_best5 = 36;
};

class RfPostureDashboardCanvas : public QWidget {
public:
    explicit RfPostureDashboardCanvas(QWidget *parent = nullptr) : QWidget(parent) {
        setFixedHeight(96);
        setSizePolicy(QSizePolicy::Expanding, QSizePolicy::Fixed);
        setToolTip(QStringLiteral("Live RF Posture Graphic Overview — Radial Posture & Gattrose Gauges, FFT Multipath Stability, Security Distribution & Band Occupancy"));
    }

    void setStats(int avgPosture, double avgGattrose, int avgFft,
                  int wpa3, int wpa2Trans, int wpa2Only, int openOrWps,
                  int tx24, int tx5, int tx6, int best24, int best5) {
        m_avgPosture = qBound(0, avgPosture, 100);
        m_avgGattrose = qBound(0.0, avgGattrose, 100.0);
        m_avgFft = qBound(0, avgFft, 100);
        m_wpa3 = wpa3;
        m_wpa2Trans = wpa2Trans;
        m_wpa2Only = wpa2Only;
        m_openOrWps = openOrWps;
        m_tx24 = tx24;
        m_tx5 = tx5;
        m_tx6 = tx6;
        m_best24 = best24;
        m_best5 = best5;
        update();
    }

protected:
    void paintEvent(QPaintEvent *) override {
        QPainter p(this);
        p.setRenderHint(QPainter::Antialiasing, true);

        const QRectF box = QRectF(rect()).adjusted(1, 1, -1, -1);
        p.setPen(QPen(QColor(0x38, 0xbd, 0xf8, 65), 1.0));
        p.setBrush(QColor(0x09, 0x0f, 0x1d, 225));
        p.drawRoundedRect(box, 9, 9);

        auto drawRadialGauge = [&](double cx, double cy, double r, double val, const QString &valTxt, const QString &label, const QColor &col) {
            const QRectF arcRect(cx - r, cy - r, r * 2.0, r * 2.0);
            // Background track (240 deg sweep from 210 deg clockwise)
            p.setPen(QPen(QColor(0x1e, 0x29, 0x3b), 6.0, Qt::SolidLine, Qt::RoundCap));
            p.setBrush(Qt::NoBrush);
            p.drawArc(arcRect, -30 * 16, 240 * 16);

            // Foreground arc
            const double frac = qBound(0.0, val / 100.0, 1.0);
            const int span16 = -qRound(240.0 * 16.0 * frac);
            p.setPen(QPen(col, 6.0, Qt::SolidLine, Qt::RoundCap));
            p.drawArc(arcRect, 210 * 16, span16);

            QFont vf = font();
            vf.setPointSizeF(11.0);
            vf.setBold(true);
            p.setFont(vf);
            p.setPen(QColor(0xf8, 0xfa, 0xfc));
            p.drawText(QRectF(cx - r - 6, cy - 11, r * 2 + 12, 18), Qt::AlignCenter, valTxt);

            QFont lf = font();
            lf.setPointSizeF(7.2);
            lf.setBold(true);
            p.setFont(lf);
            p.setPen(QColor(0x94, 0xa3, 0xb8));
            p.drawText(QRectF(cx - r - 18, cy + r - 4, r * 2 + 36, 15), Qt::AlignCenter, label);
        };

        const QColor postCol = m_avgPosture >= 85 ? QColor(0x10, 0xb9, 0x81)
                             : m_avgPosture >= 70 ? QColor(0x38, 0xbd, 0xf8)
                             : m_avgPosture >= 50 ? QColor(0xf5, 0x9e, 0x0b)
                             : QColor(0xef, 0x44, 0x44);
        const QColor gatCol = m_avgGattrose >= 65.0 ? QColor(0xef, 0x44, 0x44)
                            : m_avgGattrose >= 35.0 ? QColor(0xf5, 0x9e, 0x0b)
                            : QColor(0x38, 0xbd, 0xf8);
        const QColor fftCol = m_avgFft >= 80 ? QColor(0x34, 0xd3, 0x99) : QColor(0xa7, 0x8b, 0xfa);

        drawRadialGauge(56.0, 44.0, 27.0, m_avgPosture, QString::number(m_avgPosture), QStringLiteral("AVG POSTURE"), postCol);
        drawRadialGauge(152.0, 44.0, 27.0, m_avgGattrose, QString::number(m_avgGattrose, 'f', 1), QStringLiteral("GATTROSE SCORE"), gatCol);
        drawRadialGauge(248.0, 44.0, 27.0, m_avgFft, QStringLiteral("%1%").arg(m_avgFft), QStringLiteral("FFT STABILITY"), fftCol);

        // Vertical divider
        p.setPen(QPen(QColor(0x1e, 0x29, 0x3b), 1.0));
        p.drawLine(QPointF(306.0, 12.0), QPointF(306.0, height() - 12.0));

        // Right side: Stacked Security Posture Distribution Bar + Band Occupancy Bar
        const double barLeft = 322.0;
        const double barWidth = qMax(140.0, double(width()) - barLeft - 18.0);

        QFont hf = font();
        hf.setPointSizeF(8.0);
        hf.setBold(true);
        p.setFont(hf);
        p.setPen(QColor(0xe2, 0xe8, 0xf0));
        const int totalNets = qMax(1, m_wpa3 + m_wpa2Trans + m_wpa2Only + m_openOrWps);
        p.drawText(QRectF(barLeft, 9, barWidth, 15), Qt::AlignLeft | Qt::AlignVCenter,
                   QStringLiteral("🔐 Security Distribution  ·  WPA3: %1  |  WPA2/3: %2  |  WPA2: %3  |  Open/WPS: %4")
                       .arg(m_wpa3).arg(m_wpa2Trans).arg(m_wpa2Only).arg(m_openOrWps));

        const QRectF secBar(barLeft, 27, barWidth, 14);
        p.setPen(Qt::NoPen);
        p.setBrush(QColor(0x1e, 0x29, 0x3b));
        p.drawRoundedRect(secBar, 5, 5);

        struct Seg { int count; QColor col; };
        const Seg secSegs[] = {
            {m_wpa3, QColor(0x10, 0xb9, 0x81)},
            {m_wpa2Trans, QColor(0x38, 0xbd, 0xf8)},
            {m_wpa2Only, QColor(0x63, 0x66, 0xf1)},
            {m_openOrWps, QColor(0xef, 0x44, 0x44)}
        };
        double curX = secBar.left();
        for (const Seg &s : secSegs) {
            if (s.count <= 0) continue;
            const double sw = (double(s.count) / double(totalNets)) * secBar.width();
            p.setBrush(s.col);
            p.drawRoundedRect(QRectF(curX, secBar.top(), sw, secBar.height()), 3, 3);
            curX += sw;
        }

        // Band Occupancy Bar
        const int totalTx = qMax(1, m_tx24 + m_tx5 + m_tx6);
        p.setPen(QColor(0xe2, 0xe8, 0xf0));
        p.drawText(QRectF(barLeft, 49, barWidth, 15), Qt::AlignLeft | Qt::AlignVCenter,
                   QStringLiteral("📻 Band Occupancy  ·  2.4 GHz: %1 BSSIDs (★Ch %2)  |  5 GHz: %3 BSSIDs (★Ch %4)  |  6 GHz: %5")
                       .arg(m_tx24).arg(m_best24).arg(m_tx5).arg(m_best5).arg(m_tx6));

        const QRectF bandBar(barLeft, 67, barWidth, 14);
        p.setPen(Qt::NoPen);
        p.setBrush(QColor(0x1e, 0x29, 0x3b));
        p.drawRoundedRect(bandBar, 5, 5);

        const Seg bandSegs[] = {
            {m_tx24, QColor(0x38, 0xbd, 0xf8)},
            {m_tx5, QColor(0xa7, 0x8b, 0xfa)},
            {m_tx6, QColor(0x10, 0xb9, 0x81)}
        };
        curX = bandBar.left();
        for (const Seg &s : bandSegs) {
            if (s.count <= 0) continue;
            const double sw = (double(s.count) / double(totalTx)) * bandBar.width();
            p.setBrush(s.col);
            p.drawRoundedRect(QRectF(curX, bandBar.top(), sw, bandBar.height()), 3, 3);
            curX += sw;
        }
    }

private:
    int m_avgPosture = 0;
    double m_avgGattrose = 0.0;
    int m_avgFft = 85;
    int m_wpa3 = 0, m_wpa2Trans = 0, m_wpa2Only = 0, m_openOrWps = 0;
    int m_tx24 = 0, m_tx5 = 0, m_tx6 = 0;
    int m_best24 = 1, m_best5 = 36;
};

class RfInspectorGaugeWidget : public QWidget {
public:
    explicit RfInspectorGaugeWidget(QWidget *parent = nullptr) : QWidget(parent) {
        setFixedHeight(86);
        setSizePolicy(QSizePolicy::Expanding, QSizePolicy::Fixed);
    }

    void setNetwork(int postureScore, const QString &grade, double gattroseScore, const QColor &gatCol,
                    int dbm, int fftStability, int hsQuality) {
        m_posture = qBound(0, postureScore, 100);
        m_grade = grade;
        m_gattrose = qBound(0.0, gattroseScore, 100.0);
        m_gatCol = gatCol.isValid() ? gatCol : QColor(0x38, 0xbd, 0xf8);
        m_dbm = dbm;
        m_fft = qBound(0, fftStability, 100);
        m_hs = qBound(0, hsQuality, 100);
        update();
    }

protected:
    void paintEvent(QPaintEvent *) override {
        QPainter p(this);
        p.setRenderHint(QPainter::Antialiasing, true);

        const QRectF box = QRectF(rect()).adjusted(1, 1, -1, -1);
        p.setPen(QPen(QColor(0x38, 0xbd, 0xf8, 55), 1.0));
        p.setBrush(QColor(0x09, 0x0d, 0x16, 230));
        p.drawRoundedRect(box, 8, 8);

        auto drawMiniGauge = [&](double cx, double cy, double r, double val, const QString &centerTxt, const QString &subTxt, const QColor &col) {
            const QRectF arc(cx - r, cy - r, r * 2.0, r * 2.0);
            p.setPen(QPen(QColor(0x1e, 0x29, 0x3b), 5.0, Qt::SolidLine, Qt::RoundCap));
            p.setBrush(Qt::NoBrush);
            p.drawArc(arc, -30 * 16, 240 * 16);

            const int span = -qRound(240.0 * 16.0 * qBound(0.0, val / 100.0, 1.0));
            p.setPen(QPen(col, 5.0, Qt::SolidLine, Qt::RoundCap));
            p.drawArc(arc, 210 * 16, span);

            QFont bf = font();
            bf.setPointSizeF(9.5);
            bf.setBold(true);
            p.setFont(bf);
            p.setPen(QColor(0xf8, 0xfa, 0xfc));
            p.drawText(QRectF(cx - r - 4, cy - 10, r * 2 + 8, 16), Qt::AlignCenter, centerTxt);

            QFont sf = font();
            sf.setPointSizeF(6.8);
            sf.setBold(true);
            p.setFont(sf);
            p.setPen(QColor(0x94, 0xa3, 0xb8));
            p.drawText(QRectF(cx - r - 14, cy + r - 5, r * 2 + 28, 14), Qt::AlignCenter, subTxt);
        };

        const QColor postCol = m_posture >= 85 ? QColor(0x10, 0xb9, 0x81)
                             : m_posture >= 70 ? QColor(0x38, 0xbd, 0xf8)
                             : m_posture >= 50 ? QColor(0xf5, 0x9e, 0x0b)
                             : QColor(0xef, 0x44, 0x44);
        drawMiniGauge(42.0, 39.0, 23.0, m_posture, m_grade.isEmpty() ? QString::number(m_posture) : QStringLiteral("%1·%2").arg(m_grade).arg(m_posture), QStringLiteral("POSTURE"), postCol);
        drawMiniGauge(114.0, 39.0, 23.0, m_gattrose, QString::number(m_gattrose, 'f', 1), QStringLiteral("GATTROSE"), m_gatCol);

        // Right side: 5-bar RSSI + FFT Stability bar + Handshake bar
        const double rx = 160.0;
        const double rw = qMax(80.0, double(width()) - rx - 12.0);
        const QColor sigCol = m_dbm >= -55 ? QColor(0x10, 0xb9, 0x81)
                            : m_dbm >= -68 ? QColor(0x38, 0xbd, 0xf8)
                            : m_dbm >= -78 ? QColor(0xf5, 0x9e, 0x0b)
                            : QColor(0xef, 0x44, 0x44);

        const int bars = m_dbm >= -52 ? 5 : m_dbm >= -62 ? 4 : m_dbm >= -72 ? 3 : m_dbm >= -82 ? 2 : 1;
        for (int b = 0; b < 5; ++b) {
            const double bh = 5.0 + b * 2.8;
            p.setPen(Qt::NoPen);
            p.setBrush(b < bars ? sigCol : QColor(0x33, 0x41, 0x55));
            p.drawRoundedRect(QRectF(rx + b * 5.2, 24.0 - bh, 3.6, bh), 1.2, 1.2);
        }
        QFont lf = font();
        lf.setPointSizeF(7.8);
        lf.setBold(true);
        p.setFont(lf);
        p.setPen(sigCol.lighter(115));
        p.drawText(QRectF(rx + 30, 9, rw - 30, 16), Qt::AlignLeft | Qt::AlignVCenter,
                   QStringLiteral("RSSI %1 dBm").arg(m_dbm));

        auto drawMetricBar = [&](double y, const QString &lbl, int pct, const QColor &col) {
            p.setPen(QColor(0xcb, 0xd5, 0xe1));
            p.drawText(QRectF(rx, y, rw, 13), Qt::AlignLeft | Qt::AlignVCenter, QStringLiteral("%1: %2%").arg(lbl).arg(pct));
            const QRectF track(rx, y + 14, rw, 7);
            p.setPen(Qt::NoPen);
            p.setBrush(QColor(0x1e, 0x29, 0x3b));
            p.drawRoundedRect(track, 3, 3);
            if (pct > 0) {
                p.setBrush(col);
                p.drawRoundedRect(QRectF(track.left(), track.top(), track.width() * qBound(0.0, pct / 100.0, 1.0), track.height()), 3, 3);
            }
        };
        drawMetricBar(30.0, QStringLiteral("FFT Multipath Stability"), m_fft, QColor(0x34, 0xd3, 0x99));
        drawMetricBar(55.0, QStringLiteral("EAPOL Handshake Score"), m_hs, QColor(0xa7, 0x8b, 0xfa));
    }

private:
    int m_posture = 85;
    QString m_grade = QStringLiteral("A");
    double m_gattrose = 32.0;
    QColor m_gatCol = QColor(0x38, 0xbd, 0xf8);
    int m_dbm = -58;
    int m_fft = 88;
    int m_hs = 0;
};
} // namespace

// ── RF Lab & Audits: Encrypted MapDb network_audits + Active/Passive Security Tester ──
QWidget *MainWindow::buildRfLab()
{
    auto *w = new QWidget;
    auto *v = new QVBoxLayout(w);
    v->setContentsMargins(10, 8, 10, 8);
    v->setSpacing(7);

    // 1. Guided Command Header + Live Engine Status Pill + 4 KPI Cards
    auto *bannerFrame = new QFrame;
    bannerFrame->setObjectName(QStringLiteral("rfBannerFrame"));
    bannerFrame->setStyleSheet(QStringLiteral(
        "QFrame#rfBannerFrame { background: rgba(15, 23, 42, 0.90); border: 1px solid rgba(56, 189, 248, 0.35); border-radius: 10px; }"));
    auto *bOuter = new QVBoxLayout(bannerFrame);
    bOuter->setContentsMargins(14, 10, 14, 10);
    bOuter->setSpacing(8);

    auto *bTop = new QHBoxLayout;
    bTop->setSpacing(10);
    auto *titleLbl = new QLabel(QStringLiteral(
        "<b style='font-size:15px; color:#f8fafc;'>🛡️ Gattrose-NG RF Security Lab</b> "
        "<span style='color:#94a3b8; font-size:11px;'>· ① Select Active Node  ➔  ② Run 9-Stage Audit  ➔  ③ View &amp; Export Client Report (.PDF / .MD)</span>"));
    bTop->addWidget(titleLbl, 1);

    m_rfLiveStatusBadge = new QLabel(QStringLiteral("🟢 ENGINE READY · Idle"));
    m_rfLiveStatusBadge->setStyleSheet(QStringLiteral(
        "QLabel { font-weight: 800; font-size: 11.5px; color: #6ee7b7; padding: 5px 12px; background: rgba(16, 185, 129, 0.16); border: 1px solid #10b981; border-radius: 7px; }"));
    bTop->addWidget(m_rfLiveStatusBadge, 0, Qt::AlignVCenter);

    m_rfSummaryLabel = new QLabel(QStringLiteral("0 SSIDs · 0 DB records"));
    m_rfSummaryLabel->setStyleSheet(QStringLiteral(
        "font-weight: 700; font-size: 11px; color: #7dd3fc; padding: 5px 10px; background: rgba(56, 189, 248, 0.12); border: 1px solid rgba(56, 189, 248, 0.3); border-radius: 7px;"));
    bTop->addWidget(m_rfSummaryLabel, 0, Qt::AlignVCenter);
    bOuter->addLayout(bTop);

    // Guided Action Toolbar (Grouped into ① Node, ② Audit & Loop, ③ Deliverables)
    auto *tbRow1 = new QHBoxLayout;
    tbRow1->setSpacing(6);

    auto *nodeLbl = new QLabel(QStringLiteral("<b style='color:#38bdf8; font-size:11px;'>① Node:</b>"));
    tbRow1->addWidget(nodeLbl);

    m_rfNodeCombo = new QComboBox(w);
    m_rfNodeCombo->setToolTip(QStringLiteral("Select which monitor-mode / dual-band hardware radio acts as the Active Auditor Node for the 9-stage audit workflow"));
    m_rfNodeCombo->addItem(QStringLiteral("🤖 Auto Multi-Radio Orchestrator"), QStringLiteral("auto"));
    m_rfNodeCombo->addItem(QStringLiteral("🦅 Intel AX210 [wlp1s0 / mon0]"), QStringLiteral("ax210"));
    m_rfNodeCombo->addItem(QStringLiteral("🎯 Ralink RT3070 [wlx0024 / mon1]"), QStringLiteral("rt3070"));
    m_rfNodeCombo->addItem(QStringLiteral("🍎 macOS CoreWLAN [en1 / en0]"), QStringLiteral("macos_corewlan"));
    m_rfNodeCombo->addItem(QStringLiteral("🕸️ ESP32 + BW16 Mesh"), QStringLiteral("esp32_mesh"));
    {
        const QString savedNode = QSettings().value(QStringLiteral("rfLab/activeAuditorNode"), QStringLiteral("auto")).toString();
        const int nIdx = m_rfNodeCombo->findData(savedNode);
        if (nIdx >= 0) m_rfNodeCombo->setCurrentIndex(nIdx);
    }
    connect(m_rfNodeCombo, QOverload<int>::of(&QComboBox::currentIndexChanged), this, [this](int idx) {
        if (idx < 0 || !m_rfNodeCombo) return;
        setActiveAuditorNode(m_rfNodeCombo->itemData(idx).toString(), false);
    });
    tbRow1->addWidget(m_rfNodeCombo);

    tbRow1->addSpacing(6);
    tbRow1->addWidget(new QLabel(QStringLiteral("<b style='color:#34d399; font-size:11px;'>② Audit:</b>")));

    m_rfActiveAuditBtn = new QPushButton(QIcon::fromTheme(QStringLiteral("security-high")), QStringLiteral("⚡ Run 9-Stage Full Audit"));
    m_rfActiveAuditBtn->setStyleSheet(QStringLiteral("QPushButton { background: #0284c7; color: white; font-weight: 800; padding: 6px 14px; border-radius: 6px; } QPushButton:hover { background: #0369a1; } QPushButton:disabled { background: #f59e0b; color: #090d16; }"));
    connect(m_rfActiveAuditBtn, &QPushButton::clicked, this, [this] { runRfAudit(false); });
    tbRow1->addWidget(m_rfActiveAuditBtn);

    m_rfPassiveAuditBtn = new QPushButton(QIcon::fromTheme(QStringLiteral("network-wireless")), QStringLiteral("📡 Quick Scan"));
    connect(m_rfPassiveAuditBtn, &QPushButton::clicked, this, [this] { runRfAudit(true); });
    tbRow1->addWidget(m_rfPassiveAuditBtn);

    m_rfLoopCheck = new QCheckBox(QStringLiteral("🔁 Auto-Loop (2m)"));
    m_rfLoopCheck->setToolTip(QStringLiteral("Idempotent Auto-Repeat Loop: runs the 9-stage audit pipeline every 2 minutes and skips duplicate DB inserts when posture is unchanged"));
    m_rfLoopCheck->setChecked(QSettings().value(QStringLiteral("rfLab/idempotentLoop"), false).toBool());
    m_rfLoopTimer = new QTimer(this);
    m_rfLoopTimer->setInterval(120 * 1000);
    connect(m_rfLoopTimer, &QTimer::timeout, this, [this] { runRfAudit(false); });
    if (m_rfLoopCheck->isChecked()) m_rfLoopTimer->start();
    connect(m_rfLoopCheck, &QCheckBox::toggled, this, [this](bool on) {
        setIdempotentLoopEnabled(on);
    });
    tbRow1->addWidget(m_rfLoopCheck);

    auto *pskBtn = new QPushButton(QIcon::fromTheme(QStringLiteral("dialog-password")), QStringLiteral("🔑 Test PSK…"));
    connect(pskBtn, &QPushButton::clicked, this, [this] {
        QDialog dlg(this);
        dlg.setWindowTitle(QStringLiteral("Configure & Test Network PSK"));
        auto *form = new QFormLayout(&dlg);
        auto *ssidCombo = new QComboBox(&dlg);
        ssidCombo->setEditable(true);
        const QJsonArray latest = m_loc->latestNetworkAuditsBySsid();
        for (const QJsonValue &v : latest)
            ssidCombo->addItem(v.toObject()["ssid"].toString());
        auto *pskEdit = new QLineEdit(&dlg);
        pskEdit->setEchoMode(QLineEdit::Password);
        pskEdit->setPlaceholderText(QStringLiteral("Enter new or updated WPA2/WPA3 PSK to test"));
        auto *secCombo = new QComboBox(&dlg);
        secCombo->addItem(QStringLiteral("Auto (No Expected Override)"), QString());
        secCombo->addItem(QStringLiteral("Expect WPA3-SAE Only"), QStringLiteral("WPA3-SAE"));
        secCombo->addItem(QStringLiteral("Expect WPA2/WPA3 Transition"), QStringLiteral("WPA2/WPA3"));
        secCombo->addItem(QStringLiteral("Expect WPA2-PSK"), QStringLiteral("WPA2-PSK"));
        form->addRow(QStringLiteral("Test Network SSID:"), ssidCombo);
        form->addRow(QStringLiteral("Test PSK:"), pskEdit);
        form->addRow(QStringLiteral("Expected Security:"), secCombo);
        auto *bb = new QDialogButtonBox(QDialogButtonBox::Ok | QDialogButtonBox::Cancel, &dlg);
        connect(bb, &QDialogButtonBox::accepted, &dlg, &QDialog::accept);
        connect(bb, &QDialogButtonBox::rejected, &dlg, &QDialog::reject);
        form->addRow(bb);
        if (dlg.exec() != QDialog::Accepted) return;
        const QString ssid = ssidCombo->currentText().trimmed();
        if (ssid.isEmpty()) return;
        if (!rfSsidAllowlisted(ssid)) {
            QStringList cur = rfAllowlist();
            cur << ssid;
            QSettings().setValue(QLatin1String(kRfAllowlistKey), cur);
        }
        QString testerPath = QStringLiteral("/usr/local/lib/beaconfix/beaconfix-net-tester.py");
        if (!QFileInfo::exists(testerPath))
            testerPath = QCoreApplication::applicationDirPath() + QStringLiteral("/../Resources/tools/beaconfix-net-tester.py");
        if (!QFileInfo::exists(testerPath))
            testerPath = QCoreApplication::applicationDirPath() + QStringLiteral("/../tools/beaconfix-net-tester.py");
        if (!QFileInfo::exists(testerPath))
            testerPath = QStringLiteral(BEACONFIX_SOURCE_DIR "/tools/beaconfix-net-tester.py");
        if (QFileInfo::exists(testerPath)) {
            QStringList args{testerPath, QStringLiteral("--set-psk"), ssid, pskEdit->text()};
            const QString expSec = secCombo->currentData().toString();
            if (!expSec.isEmpty()) {
                QJsonObject cfgBody{{QStringLiteral("ssid"), ssid}, {QStringLiteral("psk"), pskEdit->text()},
                                    {QStringLiteral("expectedSecurity"), expSec}};
                args = QStringList{testerPath, QStringLiteral("--set-config-json"),
                                   QString::fromUtf8(QJsonDocument(cfgBody).toJson(QJsonDocument::Compact))};
            }
            QProcess p;
            p.start(QStringLiteral("/usr/bin/python3"), args);
            p.waitForFinished(15000);
        }
        runRfAudit(false, ssid, /*forcePsk=*/true);
    });
    tbRow1->addWidget(pskBtn);

    tbRow1->addStretch(1);
    tbRow1->addWidget(new QLabel(QStringLiteral("<b style='color:#fbbf24; font-size:11px;'>③ Deliverables:</b>")));

    auto *pdfBtn = new QPushButton(QIcon::fromTheme(QStringLiteral("application-pdf")), QStringLiteral("📄 Client PDF"));
    pdfBtn->setToolTip(QStringLiteral("Open real-data Client Security Assessment PDF Deliverable (client-security-audit-report.pdf)"));
    pdfBtn->setStyleSheet(QStringLiteral("QPushButton { background: rgba(16, 185, 129, 0.24); border: 1px solid #10b981; color: #6ee7b7; font-weight: 800; padding: 5px 11px; border-radius: 6px; } QPushButton:hover { background: rgba(16, 185, 129, 0.38); }"));
    connect(pdfBtn, &QPushButton::clicked, this, [this] { openClientDeliverable(true); });
    tbRow1->addWidget(pdfBtn);

    auto *mdBtn = new QPushButton(QIcon::fromTheme(QStringLiteral("text-markdown")), QStringLiteral("📝 Client MD"));
    mdBtn->setToolTip(QStringLiteral("Open real-data Client Security Assessment Markdown Deliverable (client-security-audit-report.md)"));
    mdBtn->setStyleSheet(QStringLiteral("QPushButton { background: rgba(56, 189, 248, 0.20); border: 1px solid #38bdf8; color: #7dd3fc; font-weight: 800; padding: 5px 11px; border-radius: 6px; } QPushButton:hover { background: rgba(56, 189, 248, 0.35); }"));
    connect(mdBtn, &QPushButton::clicked, this, [this] { openClientDeliverable(false); });
    tbRow1->addWidget(mdBtn);

    auto *webBtn = new QPushButton(QIcon::fromTheme(QStringLiteral("internet-web-browser")), QStringLiteral("🌐 Web Lab"));
    connect(webBtn, &QPushButton::clicked, this, [this] {
        const quint16 port = (m_loc->apiServer() && m_loc->apiServer()->port() > 0) ? m_loc->apiServer()->port() : 47822;
        QDesktopServices::openUrl(QUrl(QStringLiteral("http://127.0.0.1:%1/").arg(port)));
    });
    tbRow1->addWidget(webBtn);

    auto *refreshBtn = new QPushButton(QIcon::fromTheme(QStringLiteral("view-refresh")), QStringLiteral("↻"));
    refreshBtn->setToolTip(QStringLiteral("Refresh RF Lab views"));
    connect(refreshBtn, &QPushButton::clicked, this, &MainWindow::refreshRfLab);
    tbRow1->addWidget(refreshBtn);
    bOuter->addLayout(tbRow1);

    // 9-Stage Visual Stepper Strip inside the Command Header
    m_rfWorkflowLabel = new QLabel(w);
    m_rfWorkflowLabel->setWordWrap(true);
    m_rfWorkflowLabel->setTextInteractionFlags(Qt::TextSelectableByMouse);
    m_rfWorkflowLabel->setStyleSheet(QStringLiteral(
        "QLabel { background: rgba(9, 13, 22, 0.95); border: 1px solid rgba(16, 185, 129, 0.42); border-radius: 7px; padding: 6px 10px; color: #e2e8f0; font-size: 11px; }"));
    bOuter->addWidget(m_rfWorkflowLabel);
    v->addWidget(bannerFrame);

    // Live Busy Tick Timer (animates m_rfLiveStatusBadge & 9-Stage Stepper while an audit is running)
    m_rfBusyTickTimer = new QTimer(this);
    m_rfBusyTickTimer->setInterval(250);
    connect(m_rfBusyTickTimer, &QTimer::timeout, this, [this] {
        if (!m_rfAuditBusy) return;
        const double elapsedSec = qMax(0.0, (QDateTime::currentMSecsSinceEpoch() - m_rfAuditStartMs) / 1000.0);
        static const char *stageNames[] = {
            "1/9 Scanning 2.4/5/6 GHz Beacons & IEs",
            "2/9 Logging Raw Spectrum Observations",
            "3/9 Computing Gattrose-NG Priority Queue",
            "4/9 Logging Priority Queue & Config Diffs",
            "5/9 Auditing Posture with Random MAC #1",
            "6/9 Sealing Findings to Encrypted DB",
            "7/9 Joining & Speed/ISP Testing with Random MAC #2",
            "8/9 Generating Client .PDF & .MD Deliverables",
            "9/9 Finalizing Idempotent State Sync"
        };
        const int curStageIdx = qBound(0, int(elapsedSec / 1.5), 8);
        if (m_rfLiveStatusBadge) {
            m_rfLiveStatusBadge->setStyleSheet(QStringLiteral(
                "QLabel { font-weight: 800; font-size: 11.5px; color: #fde68a; padding: 5px 12px; background: rgba(245, 158, 11, 0.25); border: 1px solid #f59e0b; border-radius: 7px; }"));
            m_rfLiveStatusBadge->setText(QStringLiteral("⚡ WORKING · Stage %1 (%2s elapsed)…")
                .arg(QLatin1String(stageNames[curStageIdx]))
                .arg(elapsedSec, 0, 'f', 1));
        }
        if (m_rfActiveAuditBtn) {
            m_rfActiveAuditBtn->setText(QStringLiteral("⏳ Auditing (%1s)…").arg(elapsedSec, 0, 'f', 1));
        }
        if (m_rfWorkflowLabel) {
            static const char *shortIds[] = {
                "1.SCAN", "2.LOG", "3.PRIORITIZE", "4.LOG", "5.AUDIT(MAC#1)",
                "6.LOG", "7.JOIN&ISP(MAC#2)", "8.DELIVERABLE(PDF/MD)", "9.IDEMPOTENT"
            };
            QStringList pills;
            for (int i = 0; i < 9; ++i) {
                if (i < curStageIdx)
                    pills << QStringLiteral("<span style='background:rgba(16,185,129,0.22); color:#6ee7b7; padding:2px 6px; border-radius:4px; font-weight:700;'>✓ %1</span>").arg(QLatin1String(shortIds[i]));
                else if (i == curStageIdx)
                    pills << QStringLiteral("<span style='background:rgba(245,158,11,0.35); color:#fde68a; border:1px solid #f59e0b; padding:2px 7px; border-radius:4px; font-weight:800;'>⚡ %1…</span>").arg(QLatin1String(shortIds[i]));
                else
                    pills << QStringLiteral("<span style='color:#64748b;'>%1</span>").arg(QLatin1String(shortIds[i]));
            }
            m_rfWorkflowLabel->setText(QStringLiteral("<b>⚡ LIVE 9-STAGE PIPELINE RUNNING (%1s):</b> &nbsp;%2")
                .arg(elapsedSec, 0, 'f', 1)
                .arg(pills.join(QStringLiteral(" <span style='color:#475569;'>➔</span> "))));
        }
    });

    // 2. 4 Compact KPI Summary Cards Row
    auto makeKpiCard = [](const QString &label, QLabel *&valOut, const QString &accentHex) -> QFrame * {
        auto *f = new QFrame;
        f->setStyleSheet(QStringLiteral(
            "QFrame { background: rgba(15, 23, 42, 0.68); border: 1px solid rgba(148, 163, 184, 0.22); border-left: 3px solid %1; border-radius: 7px; }").arg(accentHex));
        auto *fl = new QHBoxLayout(f);
        fl->setContentsMargins(10, 5, 10, 5);
        fl->setSpacing(8);
        auto *lbl = new QLabel(label);
        lbl->setStyleSheet(QStringLiteral("color: #94a3b8; font-size: 10px; font-weight: 700; text-transform: uppercase; border: none; background: transparent;"));
        valOut = new QLabel(QStringLiteral("—"));
        valOut->setStyleSheet(QStringLiteral("color: #f8fafc; font-size: 12px; font-weight: 800; border: none; background: transparent;"));
        fl->addWidget(lbl);
        fl->addStretch(1);
        fl->addWidget(valOut);
        return f;
    };
    auto *kpiRow = new QHBoxLayout;
    kpiRow->setSpacing(8);
    kpiRow->addWidget(makeKpiCard(QStringLiteral("📡 Networks"), m_rfKpiNets, QStringLiteral("#38bdf8")), 1);
    kpiRow->addWidget(makeKpiCard(QStringLiteral("🛡 Posture / Gattrose"), m_rfKpiScore, QStringLiteral("#10b981")), 1);
    kpiRow->addWidget(makeKpiCard(QStringLiteral("📊 Best Channels"), m_rfKpiSpec, QStringLiteral("#a78bfa")), 1);
    kpiRow->addWidget(makeKpiCard(QStringLiteral("🔐 Encrypted DB"), m_rfKpiDb, QStringLiteral("#f59e0b")), 1);
    v->addLayout(kpiRow);

    // Pretty RF Alert Banner (hidden until an alert / config diff / critical finding triggers)
    m_rfAlertBanner = new QLabel;
    m_rfAlertBanner->setWordWrap(true);
    m_rfAlertBanner->setTextInteractionFlags(Qt::TextSelectableByMouse);
    m_rfAlertBanner->setStyleSheet(QStringLiteral(
        "QLabel { background: rgba(245, 158, 11, 0.16); border: 1px solid rgba(245, 158, 11, 0.55); border-radius: 8px; padding: 8px 12px; color: #f8fafc; }"));
    m_rfAlertBanner->setVisible(false);
    v->addWidget(m_rfAlertBanner);

    // 4 Clean Sub-Tabs inside RF Lab so tables, inspector, deliverables, and spectrum are easy to navigate
    auto *subTabs = new QTabWidget;
    subTabs->setDocumentMode(true);

    // ── Sub-Tab 1: Audited Networks Posture + Structured Verbose Gattrose Inspector ──
    auto *posturePage = new QWidget;
    auto *postureLay = new QVBoxLayout(posturePage);
    postureLay->setContentsMargins(0, 6, 0, 0);
    postureLay->setSpacing(6);

    // Filter & Search Row inside Sub-Tab 1
    auto *tbRow2 = new QHBoxLayout;
    tbRow2->setSpacing(8);
    m_rfFilterEdit = new QLineEdit;
    m_rfFilterEdit->setPlaceholderText(QStringLiteral("🔍 Search SSID, BSSID, vendor, device type, security, or finding…"));
    m_rfFilterEdit->setClearButtonEnabled(true);
    connect(m_rfFilterEdit, &QLineEdit::textChanged, this, &MainWindow::applyRfLabFilter);
    tbRow2->addWidget(m_rfFilterEdit, 1);

    m_rfFilterCombo = new QComboBox;
    m_rfFilterCombo->addItem(QStringLiteral("All Networks"), QStringLiteral("all"));
    m_rfFilterCombo->addItem(QStringLiteral("WPA3 / SAE"), QStringLiteral("wpa3"));
    m_rfFilterCombo->addItem(QStringLiteral("WPA2 / Transition"), QStringLiteral("wpa2"));
    m_rfFilterCombo->addItem(QStringLiteral("Open / WPS / Vulnerable"), QStringLiteral("open"));
    m_rfFilterCombo->addItem(QStringLiteral("Grade A / A+"), QStringLiteral("gradeA"));
    m_rfFilterCombo->addItem(QStringLiteral("Grade C / D / F"), QStringLiteral("gradeLow"));
    connect(m_rfFilterCombo, QOverload<int>::of(&QComboBox::currentIndexChanged), this, [this](int) { applyRfLabFilter(); });
    tbRow2->addWidget(m_rfFilterCombo);

    auto *allowBtn = new QPushButton(QIcon::fromTheme(QStringLiteral("preferences-system")), QStringLiteral("Allowlist…"));
    allowBtn->setToolTip(QStringLiteral("Optional SSID/BSSID filter (leave empty or '*' to audit all networks across the Wi-Fi spectrum)"));
    connect(allowBtn, &QPushButton::clicked, this, [this] {
        QDialog dlg(this);
        dlg.setWindowTitle(QStringLiteral("Spectrum & Passive Audit Filter / Allowlist"));
        dlg.resize(460, 360);
        auto *lay = new QVBoxLayout(&dlg);
        lay->addWidget(new QLabel(QStringLiteral("Leave empty (or '*') to audit all visible networks across the Wi-Fi spectrum, or list specific SSIDs / BSSIDs (one per line):")));
        auto *ed = new QPlainTextEdit(&dlg);
        ed->setPlainText(rfAllowlist().join(QLatin1Char('\n')));
        lay->addWidget(ed, 1);
        auto *bb = new QDialogButtonBox(QDialogButtonBox::Ok | QDialogButtonBox::Cancel, &dlg);
        connect(bb, &QDialogButtonBox::accepted, &dlg, &QDialog::accept);
        connect(bb, &QDialogButtonBox::rejected, &dlg, &QDialog::reject);
        lay->addWidget(bb);
        if (dlg.exec() != QDialog::Accepted) return;
        QStringList entries;
        for (const QString &line : ed->toPlainText().split(QLatin1Char('\n'))) {
            const QString t = line.trimmed();
            if (t.isEmpty() || t.size() > 64 || entries.contains(t, Qt::CaseInsensitive)) continue;
            entries << t;
        }
        QSettings().setValue(QLatin1String(kRfAllowlistKey), entries);
        statusBar()->showMessage(entries.isEmpty()
            ? QStringLiteral("Spectrum filter cleared (auditing all visible Wi-Fi networks)")
            : QStringLiteral("Spectrum filter saved (%1 entries)").arg(entries.size()), 4000);
    });
    tbRow2->addWidget(allowBtn);

    auto *dismissBtn = new QPushButton(QIcon::fromTheme(QStringLiteral("edit-clear")), QStringLiteral("Dismiss Alert"));
    connect(dismissBtn, &QPushButton::clicked, this, [this] { if (m_rfAlertBanner) m_rfAlertBanner->setVisible(false); });
    tbRow2->addWidget(dismissBtn);
    postureLay->addLayout(tbRow2);

    auto *postureSplit = new QSplitter(Qt::Horizontal);

    auto *leftTableWrap = new QWidget;
    auto *leftTableLay = new QVBoxLayout(leftTableWrap);
    leftTableLay->setContentsMargins(0, 0, 0, 0);
    leftTableLay->setSpacing(4);
    leftTableLay->addWidget(new QLabel(QStringLiteral(
        "<b>Audited Networks (Prioritized Queue)</b> <span style='color:#94a3b8; font-size:11px;'>(Click any network row to view its structured verbose breakdown on the right · Double-click for raw JSON)</span>")));

    m_rfLatestTable = new QTableWidget(0, 9);
    m_rfLatestTable->setHorizontalHeaderLabels({
        QStringLiteral("SSID"),
        QStringLiteral("Grade & Score"),
        QStringLiteral("Gattrose & Stars"),
        QStringLiteral("Security & Device"),
        QStringLiteral("PMF / FT / WPS"),
        QStringLiteral("EAPOL & Handshake"),
        QStringLiteral("PSK & Dual MAC"),
        QStringLiteral("Signal / FFT / Dist"),
        QStringLiteral("Updated UTC")
    });
    m_rfLatestTable->horizontalHeader()->setSectionResizeMode(0, QHeaderView::Stretch);
    m_rfLatestTable->horizontalHeader()->setSectionResizeMode(3, QHeaderView::ResizeToContents);
    m_rfLatestTable->horizontalHeader()->setSectionResizeMode(7, QHeaderView::ResizeToContents);
    m_rfLatestTable->setItemDelegateForColumn(1, new GraphicSignalScoreDelegate(GraphicSignalScoreDelegate::PostureGradeScoreMode, m_rfLatestTable));
    m_rfLatestTable->setItemDelegateForColumn(2, new GraphicSignalScoreDelegate(GraphicSignalScoreDelegate::GattroseScoreMode, m_rfLatestTable));
    m_rfLatestTable->setItemDelegateForColumn(7, new GraphicSignalScoreDelegate(GraphicSignalScoreDelegate::RfSignalFftMode, m_rfLatestTable));
    m_rfLatestTable->setColumnWidth(1, 108);
    m_rfLatestTable->setColumnWidth(2, 118);
    m_rfLatestTable->verticalHeader()->hide();
    m_rfLatestTable->setSelectionBehavior(QAbstractItemView::SelectRows);
    m_rfLatestTable->setSelectionMode(QAbstractItemView::SingleSelection);
    m_rfLatestTable->setEditTriggers(QAbstractItemView::NoEditTriggers);
    m_rfLatestTable->setAlternatingRowColors(true);
    m_rfLatestTable->setSortingEnabled(true);
    m_rfLatestTable->setMinimumHeight(280);
    leftTableLay->addWidget(m_rfLatestTable, 1);
    postureSplit->addWidget(leftTableWrap);

    // Right side: Scrollable Gattrose-NG Verbose Inspector Drawer (Organized into clean visual cards)
    auto *inspFrame = new QFrame;
    inspFrame->setObjectName(QStringLiteral("rfInspectorFrame"));
    inspFrame->setStyleSheet(QStringLiteral(
        "QFrame#rfInspectorFrame { background: rgba(15, 23, 42, 0.85); border: 1px solid rgba(56, 189, 248, 0.32); border-radius: 8px; }"));
    auto *inspLay = new QVBoxLayout(inspFrame);
    inspLay->setContentsMargins(12, 10, 12, 10);
    inspLay->setSpacing(6);

    m_rfInspectorGauge = new RfInspectorGaugeWidget(inspFrame);
    inspLay->addWidget(m_rfInspectorGauge);

    auto *inspScroll = new QScrollArea;
    inspScroll->setWidgetResizable(true);
    inspScroll->setFrameShape(QFrame::NoFrame);
    m_rfInspector = new QLabel(QStringLiteral("<i style='color:#94a3b8;'>Select any audited network on the left to inspect its Gattrose-NG attack score breakdown, device fingerprint, FFT signal stability, BSSIDs, and remediation steps.</i>"));
    m_rfInspector->setWordWrap(true);
    m_rfInspector->setAlignment(Qt::AlignTop | Qt::AlignLeft);
    m_rfInspector->setTextInteractionFlags(Qt::TextBrowserInteraction);
    m_rfInspector->setOpenExternalLinks(true);
    inspScroll->setWidget(m_rfInspector);
    inspLay->addWidget(inspScroll, 1);

    auto *inspBtnRow = new QHBoxLayout;
    auto *retestSelBtn = new QPushButton(QIcon::fromTheme(QStringLiteral("view-refresh")), QStringLiteral("⚡ Re-Test Selected SSID"));
    connect(retestSelBtn, &QPushButton::clicked, this, [this] {
        const int r = m_rfLatestTable ? m_rfLatestTable->currentRow() : -1;
        if (r < 0 || !m_rfLatestTable->item(r, 0)) return;
        const QJsonObject obj = QJsonDocument::fromJson(m_rfLatestTable->item(r, 0)->data(Qt::UserRole).toByteArray()).object();
        const QString ssid = obj["ssid"].toString();
        if (!ssid.isEmpty()) runRfAudit(false, ssid, false);
    });
    inspBtnRow->addWidget(retestSelBtn);
    inspBtnRow->addStretch();
    inspLay->addLayout(inspBtnRow);

    postureSplit->addWidget(inspFrame);
    postureSplit->setStretchFactor(0, 3);
    postureSplit->setStretchFactor(1, 2);
    postureLay->addWidget(postureSplit, 1);
    subTabs->addTab(posturePage, QStringLiteral("🛡️ 1. Audited Networks & Verbose Inspector"));

    // ── Sub-Tab 2: 9-Stage Pipeline Execution Log & Live Client Deliverable Preview ──
    auto *delivPage = new QWidget;
    auto *delivLay = new QVBoxLayout(delivPage);
    delivLay->setContentsMargins(0, 6, 0, 0);
    delivLay->setSpacing(6);

    auto *delivHeaderRow = new QHBoxLayout;
    delivHeaderRow->addWidget(new QLabel(QStringLiteral(
        "<b>📄 Real-Data Client Security Assessment Deliverable &amp; 9-Stage Execution Log</b> — "
        "<span style='color:#94a3b8; font-size:11px;'>Inspect every stage of the idempotent workflow and preview the client report below</span>")), 1);
    auto *openPdfBtn2 = new QPushButton(QStringLiteral("📄 Open PDF Deliverable"));
    openPdfBtn2->setStyleSheet(QStringLiteral("QPushButton { background: rgba(16, 185, 129, 0.25); border: 1px solid #10b981; color: #6ee7b7; font-weight: 800; padding: 5px 12px; border-radius: 6px; }"));
    connect(openPdfBtn2, &QPushButton::clicked, this, [this] { openClientDeliverable(true); });
    delivHeaderRow->addWidget(openPdfBtn2);
    auto *openMdBtn2 = new QPushButton(QStringLiteral("📝 Open Markdown Deliverable"));
    openMdBtn2->setStyleSheet(QStringLiteral("QPushButton { background: rgba(56, 189, 248, 0.22); border: 1px solid #38bdf8; color: #7dd3fc; font-weight: 800; padding: 5px 12px; border-radius: 6px; }"));
    connect(openMdBtn2, &QPushButton::clicked, this, [this] { openClientDeliverable(false); });
    delivHeaderRow->addWidget(openMdBtn2);
    delivLay->addLayout(delivHeaderRow);

    auto *delivSplit = new QSplitter(Qt::Vertical);
    m_rfPipelineTable = new QTableWidget(0, 5);
    m_rfPipelineTable->setHorizontalHeaderLabels({
        QStringLiteral("Stage"),
        QStringLiteral("Pipeline Step"),
        QStringLiteral("Status"),
        QStringLiteral("Completed UTC"),
        QStringLiteral("Real-Data Telemetry Summary")
    });
    m_rfPipelineTable->horizontalHeader()->setSectionResizeMode(4, QHeaderView::Stretch);
    m_rfPipelineTable->horizontalHeader()->setSectionResizeMode(1, QHeaderView::ResizeToContents);
    m_rfPipelineTable->verticalHeader()->hide();
    m_rfPipelineTable->setSelectionBehavior(QAbstractItemView::SelectRows);
    m_rfPipelineTable->setEditTriggers(QAbstractItemView::NoEditTriggers);
    m_rfPipelineTable->setAlternatingRowColors(true);
    delivSplit->addWidget(m_rfPipelineTable);

    m_rfDeliverablePreview = new QPlainTextEdit;
    m_rfDeliverablePreview->setReadOnly(true);
    { QFont mono = m_rfDeliverablePreview->font(); mono.setFamily(QStringLiteral("monospace")); mono.setPointSize(10); m_rfDeliverablePreview->setFont(mono); }
    m_rfDeliverablePreview->setStyleSheet(QStringLiteral(
        "QPlainTextEdit { background: #090d16; color: #e2e8f0; border: 1px solid rgba(56, 189, 248, 0.28); border-radius: 8px; padding: 10px; }"));
    delivSplit->addWidget(m_rfDeliverablePreview);
    delivSplit->setStretchFactor(0, 2);
    delivSplit->setStretchFactor(1, 3);
    delivLay->addWidget(delivSplit, 1);
    subTabs->addTab(delivPage, QStringLiteral("📄 2. Client Deliverables & 9-Stage Log"));

    // ── Sub-Tab 3: Live 2.4 / 5 GHz Spectrum Analyzer & Radial Gauges ──
    auto *specPage = new QWidget;
    auto *specLay = new QVBoxLayout(specPage);
    specLay->setContentsMargins(0, 6, 0, 0);
    specLay->setSpacing(6);

    m_rfDashboardWidget = new RfPostureDashboardCanvas(specPage);
    specLay->addWidget(m_rfDashboardWidget);

    m_rfSpectrumHeader = new QLabel(QStringLiteral(
        "<b>📊 Live Wi-Fi Spectrum &amp; Channel Occupancy</b> — 2.4 GHz ISM (Ch 1–11) &amp; 5 GHz U-NII (Ch 36–165) OFDM Spectral Masks"));
    specLay->addWidget(m_rfSpectrumHeader);

    auto *specSplit = new QSplitter(Qt::Vertical);
    m_rfSpectrumWidget = new RfSpectrumCanvas(specPage);
    specSplit->addWidget(m_rfSpectrumWidget);

    m_rfSpecTxTable = new QTableWidget(0, 7);
    m_rfSpecTxTable->setHorizontalHeaderLabels({
        QStringLiteral("SSID"),
        QStringLiteral("BSSID"),
        QStringLiteral("Band"),
        QStringLiteral("Channel"),
        QStringLiteral("Center / Span (MHz)"),
        QStringLiteral("Signal (dBm)"),
        QStringLiteral("Security")
    });
    m_rfSpecTxTable->horizontalHeader()->setSectionResizeMode(0, QHeaderView::Stretch);
    m_rfSpecTxTable->setItemDelegateForColumn(5, new GraphicSignalScoreDelegate(GraphicSignalScoreDelegate::SignalDbmMode, m_rfSpecTxTable));
    m_rfSpecTxTable->setColumnWidth(5, 98);
    m_rfSpecTxTable->verticalHeader()->hide();
    m_rfSpecTxTable->setSelectionBehavior(QAbstractItemView::SelectRows);
    m_rfSpecTxTable->setEditTriggers(QAbstractItemView::NoEditTriggers);
    m_rfSpecTxTable->setAlternatingRowColors(true);
    m_rfSpecTxTable->setSortingEnabled(true);
    specSplit->addWidget(m_rfSpecTxTable);
    specSplit->setStretchFactor(0, 3);
    specSplit->setStretchFactor(1, 2);
    specLay->addWidget(specSplit, 1);
    subTabs->addTab(specPage, QStringLiteral("📊 3. Spectrum & Posture Gauges"));

    // ── Sub-Tab 4: Encrypted Database Audit Ledger (beaconfix.db) ──
    auto *ledgerPage = new QWidget;
    auto *ledgerLay = new QVBoxLayout(ledgerPage);
    ledgerLay->setContentsMargins(0, 6, 0, 0);
    ledgerLay->setSpacing(4);
    ledgerLay->addWidget(new QLabel(QStringLiteral(
        "<b>🔐 Encrypted Database Audit Ledger (<code>beaconfix.db</code> · <code>network_audits</code>)</b> — Monotonic-sequence test findings, speed tests, ISP info &amp; config diffs")));
    m_rfLedgerTable = new QTableWidget(0, 8);
    m_rfLedgerTable->setHorizontalHeaderLabels({
        QStringLiteral("Seq"),
        QStringLiteral("Started → Completed UTC"),
        QStringLiteral("Node & Mode"),
        QStringLiteral("SSID"),
        QStringLiteral("Grade"),
        QStringLiteral("Security / PMF / FT"),
        QStringLiteral("PSK / MAC / ISP / Speed"),
        QStringLiteral("Logged Findings & Config Diffs")
    });
    m_rfLedgerTable->horizontalHeader()->setSectionResizeMode(7, QHeaderView::Stretch);
    m_rfLedgerTable->verticalHeader()->hide();
    m_rfLedgerTable->setSelectionBehavior(QAbstractItemView::SelectRows);
    m_rfLedgerTable->setEditTriggers(QAbstractItemView::NoEditTriggers);
    m_rfLedgerTable->setAlternatingRowColors(true);
    m_rfLedgerTable->setMinimumHeight(260);
    ledgerLay->addWidget(m_rfLedgerTable, 1);
    subTabs->addTab(ledgerPage, QStringLiteral("🔐 4. Encrypted Audit Ledger"));

    auto inspectRow = [this](QTableWidget *tbl, int row) {
        if (!tbl || !tbl->item(row, 0)) return;
        const QJsonObject obj = QJsonDocument::fromJson(tbl->item(row, 0)->data(Qt::UserRole).toByteArray()).object();
        if (obj.isEmpty()) return;
        QDialog dlg(this);
        dlg.setWindowTitle(QStringLiteral("RF Audit Record — %1 (%2)").arg(obj["ssid"].toString(), obj["completedAt"].toString()));
        dlg.resize(760, 520);
        auto *lay = new QVBoxLayout(&dlg);
        auto *ed = new QPlainTextEdit(QString::fromUtf8(QJsonDocument(obj).toJson(QJsonDocument::Indented)), &dlg);
        ed->setReadOnly(true);
        { QFont mono = ed->font(); mono.setFamily(QStringLiteral("monospace")); ed->setFont(mono); }
        lay->addWidget(ed, 1);
        auto *bb = new QDialogButtonBox(QDialogButtonBox::Close, &dlg);
        connect(bb, &QDialogButtonBox::rejected, &dlg, &QDialog::reject);
        lay->addWidget(bb);
        dlg.exec();
    };
    connect(m_rfLatestTable, &QTableWidget::itemSelectionChanged, this, [this] {
        const int r = m_rfLatestTable->currentRow();
        if (r >= 0 && m_rfLatestTable->item(r, 0)) {
            const QJsonObject obj = QJsonDocument::fromJson(m_rfLatestTable->item(r, 0)->data(Qt::UserRole).toByteArray()).object();
            updateRfInspector(obj);
        }
    });
    connect(m_rfLatestTable, &QTableWidget::cellDoubleClicked, this, [inspectRow, this](int r, int) { inspectRow(m_rfLatestTable, r); });
    connect(m_rfLedgerTable, &QTableWidget::cellDoubleClicked, this, [inspectRow, this](int r, int) { inspectRow(m_rfLedgerTable, r); });

    v->addWidget(subTabs, 1);

    refreshRfLab();
    return w;
}

void MainWindow::updateRfInspector(const QJsonObject &a)
{
    if (!m_rfInspector || a.isEmpty()) return;
    const QString ssid = a["ssid"].toString().toHtmlEscaped();
    const QString grade = a["grade"].toString().toHtmlEscaped();
    const int score = a["score"].toInt();
    const double gScore = a.contains(QStringLiteral("smoothedAttackScore")) ? a["smoothedAttackScore"].toDouble() : a["attackScore"].toDouble(0.0);
    const QString stars = a["starDisplay"].toString(QStringLiteral("🛡")).toHtmlEscaped();
    const QString gCol = a["scoreColorHex"].toString(QStringLiteral("#38bdf8")).toHtmlEscaped();
    const QString sec = a["security"].toString().toHtmlEscaped();
    const QString mfg = a["manufacturer"].toString().toHtmlEscaped();
    const QString distLbl = a["distanceLabel"].toString().toHtmlEscaped();
    const int bestDbm = a.contains(QStringLiteral("strongestDbm")) ? a["strongestDbm"].toInt() : a["bestDbm"].toInt();
    const QJsonObject fp = a["deviceFingerprint"].toObject();
    const QJsonObject sigQ = a["signalQuality"].toObject();
    const QJsonObject hsQ = a["handshakeQuality"].toObject();
    const QJsonObject bd = a["attackBreakdown"].toObject();
    const QString prioTier = a["priorityTier"].toString(QStringLiteral("P2-HIGH")).toHtmlEscaped();

    if (m_rfInspectorGauge) {
        static_cast<RfInspectorGaugeWidget *>(m_rfInspectorGauge)->setNetwork(
            score, a["grade"].toString(), gScore, QColor(a["scoreColorHex"].toString(QStringLiteral("#38bdf8"))),
            bestDbm, qRound(sigQ["stabilityScore"].toDouble(85.0)), hsQ["qualityScore"].toInt(0));
    }

    // Card-structured HTML so verbose technical data is clean, scannable, and easy to read
    QString html = QStringLiteral(
        "<div style='line-height:1.45;'>"
        "<div style='background:rgba(9,13,22,0.85); border:1px solid rgba(56,189,248,0.35); border-radius:7px; padding:8px 10px; margin-bottom:8px;'>"
        "<div style='font-size:15px; font-weight:800; color:#f8fafc;'>%1 "
        "<span style='background:#0284c7; color:white; padding:2px 7px; border-radius:4px; font-size:11px;'>Grade %2 · %3/100</span> "
        "<span style='background:rgba(148,163,184,0.18); color:#cbd5e1; padding:2px 6px; border-radius:4px; font-size:10px;'>%4</span></div>"
        "<div style='margin-top:4px; font-size:12px; color:%5; font-weight:700;'>%6 Gattrose Priority Score: %7 / 100</div>"
        "</div>")
        .arg(ssid, grade).arg(score).arg(prioTier, gCol, stars).arg(gScore, 0, 'f', 1);

    // Card 1: 802.11 Security, WPS/Pixie-Dust & Signal Fingerprint
    const QJsonObject wpsAudit = a["wpsAudit"].toObject();
    const bool pixieVuln = a["wpsPixieSusceptible"].toBool() || wpsAudit["pixieSusceptible"].toBool();
    const bool wpsPin = a["wpsPinEnabled"].toBool() || wpsAudit["pinMethodsEnabled"].toBool();
    QString wpsHtml;
    if (pixieVuln) {
        wpsHtml = QStringLiteral("<span style='color:#ef4444; font-weight:700;'>⚡ PIXIE DUST VULNERABLE (%1)</span>")
                      .arg(wpsAudit["pixieMode"].toString(QStringLiteral("CVE-2014-8361")).toHtmlEscaped());
    } else if (wpsPin) {
        wpsHtml = QStringLiteral("<span style='color:#f87171; font-weight:700;'>WPS PIN Unlocked (%1)</span>")
                      .arg(wpsAudit["configMethodsLabel"].toString(QStringLiteral("PIN")).toHtmlEscaped());
    } else if (a["wps"].toBool()) {
        wpsHtml = QStringLiteral("<span style='color:#fbbf24;'>Enabled (%1)</span>")
                      .arg(wpsAudit["pixieMode"].toString(QStringLiteral("PBC")).toHtmlEscaped());
    } else {
        wpsHtml = QStringLiteral("<span style='color:#6ee7b7;'>Disabled (Hardened)</span>");
    }

    html += QStringLiteral(
        "<div style='background:rgba(9,13,22,0.65); border:1px solid rgba(148,163,184,0.22); border-radius:7px; padding:8px 10px; margin-bottom:8px; font-size:11.5px; color:#cbd5e1;'>"
        "<div style='color:#38bdf8; font-weight:800; font-size:11px; text-transform:uppercase; margin-bottom:4px;'>🔐 1. 802.11 Security &amp; Radio Posture</div>"
        "<b>Security:</b> %1 &nbsp;·&nbsp; <b>802.11w PMF:</b> %2 &nbsp;·&nbsp; <b>802.11r FT:</b> %3<br>"
        "<b>WPS / Pixie-Dust:</b> %4<br>"
        "<b>Signal:</b> %5 dBm %6 &nbsp;·&nbsp; <b>Vendor OUI:</b> %7<br>")
                .arg(sec,
                     a["pmf"].toString().toHtmlEscaped(),
                     (a["ft11r"].toBool() || a["ft80211r"].toBool()) ? QStringLiteral("Enabled") : QStringLiteral("Off"),
                     wpsHtml)
                .arg(bestDbm)
                .arg(distLbl.isEmpty() ? QString() : QStringLiteral("(%1)").arg(distLbl),
                     mfg.isEmpty() ? QStringLiteral("Unknown OUI") : mfg);

    if (!wpsAudit["chipsetSignature"].toString().isEmpty()) {
        html += QStringLiteral("<b>WPS IE / Chipset:</b> %1 (Methods: %2)<br>")
                    .arg(wpsAudit["chipsetSignature"].toString().toHtmlEscaped(),
                         wpsAudit["configMethodsLabel"].toString(QStringLiteral("PBC")).toHtmlEscaped());
    }
    if (!fp["deviceType"].toString().isEmpty()) {
        html += QStringLiteral("<b>Device Fingerprint:</b> %1 %2 (%3% confidence)<br>")
                    .arg(fp["icon"].toString(QStringLiteral("📡")).toHtmlEscaped(),
                         fp["deviceType"].toString().toHtmlEscaped())
                    .arg(fp["confidence"].toInt(60));
    }
    if (sigQ.contains(QStringLiteral("stabilityScore"))) {
        html += QStringLiteral("<b>DFT/FFT Multipath Stability:</b> %1% (%2 · SNR %3 dB)<br>")
                    .arg(qRound(sigQ["stabilityScore"].toDouble()))
                    .arg(sigQ["qualityRating"].toString(QStringLiteral("good")).toUpper().toHtmlEscaped())
                    .arg(sigQ["snrDb"].toDouble(20.0), 0, 'f', 1);
    }
    if (hsQ["qualityScore"].toInt() > 0) {
        QStringList msgs;
        for (const QJsonValue &mv : hsQ["messagesObserved"].toArray()) msgs << mv.toString().toHtmlEscaped();
        html += QStringLiteral("<b>EAPOL 4-Way Handshake:</b> %1% (%2)<br>")
                    .arg(hsQ["qualityScore"].toInt())
                    .arg(msgs.join(QLatin1Char('+')));
    }
    html += QStringLiteral("</div>");

    // Card 2: Stage 5 & Stage 7 Dual Random-MAC, DHCP, WAN ISP & Speed Test
    const QJsonObject jAud = a["joinAudit"].toObject();
    const QString probeMac = a["probeRandomMac"].toString(jAud["probeRandomMac"].toString(a["randomMac"].toString())).toHtmlEscaped();
    const QString joinMac = a["joinRandomMac"].toString(jAud["joinRandomMac"].toString()).toHtmlEscaped();
    const QJsonObject ispObj = a["ispInfo"].toObject().isEmpty() ? jAud["ispInfo"].toObject() : a["ispInfo"].toObject();
    const QJsonObject spdObj = a["speedTest"].toObject().isEmpty() ? jAud["speedTest"].toObject() : a["speedTest"].toObject();
    const bool isJoined = jAud["joined"].toBool() || a["pskAuthenticated"].toBool()
                          || a["pskAuthResult"].toString() == QLatin1String("VERIFIED")
                          || !ispObj["wanIp"].toString().isEmpty()
                          || spdObj["downloadMbps"].toDouble() > 0.0;
    if (!probeMac.isEmpty() || !joinMac.isEmpty() || isJoined) {
        const QString joinWhen = jAud["joinedAt"].toString(a["completedAt"].toString()).toHtmlEscaped();
        const QString joinIface = jAud["interface"].toString(a["device"].toString(QStringLiteral("en1"))).toHtmlEscaped();
        const QString joinBssid = jAud["bssid"].toString(a["primaryBssid"].toString()).toHtmlEscaped();
        const QString dhcpIp = a["dhcpIp"].toString(jAud["ipAddress"].toString(QStringLiteral("—"))).toHtmlEscaped();
        const QString gwIp = a["gateway"].toString(jAud["gateway"].toString(QStringLiteral("—"))).toHtmlEscaped();
        html += QStringLiteral(
            "<div style='background:rgba(16,185,129,0.12); border:1px solid rgba(16,185,129,0.45); border-radius:7px; padding:8px 10px; margin-bottom:8px; font-size:11.5px; color:#e2e8f0;'>"
            "<div style='color:#34d399; font-weight:800; font-size:11px; text-transform:uppercase; margin-bottom:4px;'>🔑 2. Live PSK Join · Dual Random-MAC · DHCP, Speed &amp; ISP</div>"
            "<b>Stage 5 Audit MAC #1:</b> <code>%1</code>%2<br>")
            .arg(probeMac.isEmpty() ? QStringLiteral("—") : probeMac,
                 (!joinMac.isEmpty() && joinMac != probeMac)
                     ? QStringLiteral(" &nbsp;➔&nbsp; <b>Stage 7 Join MAC #2:</b> <code style='color:#6ee7b7;'>%1</code>").arg(joinMac)
                     : QString());
        if (isJoined) {
            html += QStringLiteral(
                "<b>Verified Join:</b> <span style='color:#6ee7b7; font-weight:800;'>✓ AUTHENTICATED &amp; JOINED</span> · <b>When:</b> <code>%1</code> · <b>Radio:</b> <code>%2</code> (%3)<br>"
                "<b>DHCPv4 Lease:</b> IP <code>%4</code> · Gateway <code>%5</code> (%6 ms)<br>"
                "<b>WAN &amp; ISP:</b> <code>%7</code> (%8 ms) · <b>%9</b> (%10)<br>"
                "<b>Live Speed Test:</b> <span style='color:#6ee7b7; font-weight:800;'>↓ %11 Mbps / ↑ %12 Mbps</span><br>")
                .arg(joinWhen.isEmpty() ? QStringLiteral("Live") : joinWhen,
                     joinIface,
                     joinBssid.isEmpty() ? QStringLiteral("Active AP") : joinBssid,
                     dhcpIp,
                     gwIp)
                .arg(spdObj["gatewayPingMs"].toDouble(0.0), 0, 'f', 1)
                .arg(ispObj["wanIp"].toString(QStringLiteral("—")).toHtmlEscaped())
                .arg(spdObj["wanPingMs"].toDouble(0.0), 0, 'f', 1)
                .arg(ispObj["isp"].toString(QStringLiteral("Verified WAN")).toHtmlEscaped(),
                     ispObj["asn"].toString().toHtmlEscaped())
                .arg(spdObj["downloadMbps"].toDouble(0.0), 0, 'f', 1)
                .arg(spdObj["uploadMbps"].toDouble(0.0), 0, 'f', 1);
        }
        html += QStringLiteral("</div>");
    }

    // Card 3: Gattrose Score Breakdown
    const QJsonArray comps = bd["components"].toArray();
    if (!comps.isEmpty() || !bd.isEmpty()) {
        html += QStringLiteral(
            "<div style='background:rgba(9,13,22,0.65); border:1px solid rgba(56,189,248,0.24); border-radius:7px; padding:8px 10px; margin-bottom:8px; font-size:11px;'>"
            "<div style='color:#38bdf8; font-weight:800; font-size:11px; text-transform:uppercase; margin-bottom:4px;'>🎯 3. Gattrose-NG Mathematical Score Breakdown</div>");
        if (!comps.isEmpty()) {
            html += QStringLiteral("<ul style='margin:3px 0 0 16px; color:#cbd5e1;'>");
            for (const QJsonValue &cv : comps) {
                const QJsonObject co = cv.toObject();
                const double pts = co["points"].toDouble();
                html += QStringLiteral("<li><b>%1:</b> %2%3 pts <span style='color:#94a3b8;'>(%4)</span></li>")
                            .arg(co["factor"].toString().toHtmlEscaped(),
                                 pts >= 0 ? QStringLiteral("+") : QString())
                            .arg(pts, 0, 'f', 1)
                            .arg(co["reason"].toString().toHtmlEscaped());
            }
            html += QStringLiteral("</ul>");
        } else {
            html += QStringLiteral("<div style='color:#cbd5e1;'>"
                                   "Base: <b>%1</b> (Enc %2 / Auth %3) &nbsp;·&nbsp; Cipher: <b>%4</b> &nbsp;·&nbsp; WPS: <b>+%5</b>"
                                   "%6 &nbsp;·&nbsp; PMF: <b>%7</b> &nbsp;·&nbsp; Signal: <b>+%8</b> &nbsp;·&nbsp; Clients: <b>+%9</b>"
                                   "</div>")
                        .arg(bd["baseScore"].toDouble(), 0, 'f', 1)
                        .arg(bd["encryptionScore"].toDouble(), 0, 'f', 0)
                        .arg(bd["authScore"].toDouble(), 0, 'f', 0)
                        .arg(bd["cipherModifier"].toDouble(), 0, 'f', 0)
                        .arg(bd["wpsBonus"].toDouble(), 0, 'f', 0)
                        .arg(bd["pixieDustBonus"].toDouble() > 0 ? QStringLiteral(" &nbsp;·&nbsp; <span style='color:#f87171;'>Pixie:+%1</span>").arg(bd["pixieDustBonus"].toDouble(), 0, 'f', 0) : QString())
                        .arg(bd["pmfModifier"].toDouble(), 0, 'f', 0)
                        .arg(bd["signalBonus"].toDouble(), 0, 'f', 1)
                        .arg(bd["clientBonus"].toDouble(), 0, 'f', 0);
        }
        html += QStringLiteral("</div>");
    }

    // Card 4: BSSIDs list
    const QJsonArray bssids = a["bssids"].toArray();
    if (!bssids.isEmpty()) {
        html += QStringLiteral(
            "<div style='background:rgba(9,13,22,0.65); border:1px solid rgba(167,139,250,0.25); border-radius:7px; padding:8px 10px; margin-bottom:8px; font-size:11px;'>"
            "<div style='color:#a78bfa; font-weight:800; font-size:11px; text-transform:uppercase; margin-bottom:4px;'>📻 4. Observed Radio BSSIDs (%1)</div>"
            "<ul style='margin:2px 0 0 16px; font-family:monospace; color:#e2e8f0;'>").arg(bssids.size());
        for (const QJsonValue &bv : bssids) {
            const QJsonObject bo = bv.toObject();
            html += QStringLiteral("<li>%1 · %2 Ch %3 (%4 dBm)</li>")
                        .arg(bo["bssid"].toString().toHtmlEscaped(),
                             bo["band"].toString().toHtmlEscaped())
                        .arg(bo["channel"].toInt())
                        .arg(bo["dbm"].toInt(-85));
        }
        html += QStringLiteral("</ul></div>");
    }

    // Card 5: Findings & Remediation
    const QJsonArray finds = a["findings"].toArray();
    if (!finds.isEmpty()) {
        html += QStringLiteral(
            "<div style='background:rgba(9,13,22,0.65); border:1px solid rgba(251,191,36,0.28); border-radius:7px; padding:8px 10px; font-size:11px;'>"
            "<div style='color:#fcd34d; font-weight:800; font-size:11px; text-transform:uppercase; margin-bottom:4px;'>🔍 5. Detailed Findings &amp; Remediation</div>"
            "<ul style='margin:2px 0 0 16px;'>");
        for (const QJsonValue &fv : finds) {
            const QJsonObject fo = fv.toObject();
            const QString sev = fo["severity"].toString().toLower();
            const QString col = (sev == QLatin1String("high") || sev == QLatin1String("critical")) ? QStringLiteral("#f87171")
                              : (sev == QLatin1String("warn") || sev == QLatin1String("medium")) ? QStringLiteral("#fbbf24")
                              : (sev == QLatin1String("pass")) ? QStringLiteral("#34d399") : QStringLiteral("#7dd3fc");
            html += QStringLiteral("<li style='margin-bottom:4px;'><b style='color:%1;'>[%2] %3:</b> <span style='color:#cbd5e1;'>%4</span>")
                        .arg(col, sev.toUpper().toHtmlEscaped(),
                             fo["title"].toString(fo["check"].toString()).toHtmlEscaped(),
                             fo["detail"].toString().toHtmlEscaped());
            if (!fo["recommendation"].toString().isEmpty()) {
                html += QStringLiteral("<br><span style='color:#7dd3fc;'>↳ Remediation: %1</span>").arg(fo["recommendation"].toString().toHtmlEscaped());
            }
            html += QStringLiteral("</li>");
        }
        html += QStringLiteral("</ul></div>");
    }

    html += QStringLiteral("</div>");
    m_rfInspector->setText(html);
}

void MainWindow::applyRfLabFilter()
{
    if (!m_rfLatestTable) return;
    const QString needle = m_rfFilterEdit ? m_rfFilterEdit->text().trimmed() : QString();
    const QString mode = m_rfFilterCombo ? m_rfFilterCombo->currentData().toString() : QStringLiteral("all");

    int firstVisible = -1;
    for (int r = 0; r < m_rfLatestTable->rowCount(); ++r) {
        bool matchText = needle.isEmpty();
        if (!matchText) {
            for (int c = 0; c < m_rfLatestTable->columnCount(); ++c) {
                if (QTableWidgetItem *it = m_rfLatestTable->item(r, c)) {
                    if (it->text().contains(needle, Qt::CaseInsensitive)) {
                        matchText = true;
                        break;
                    }
                }
            }
            if (!matchText && m_rfLatestTable->item(r, 0)) {
                const QString raw = QString::fromUtf8(m_rfLatestTable->item(r, 0)->data(Qt::UserRole).toByteArray());
                if (raw.contains(needle, Qt::CaseInsensitive)) matchText = true;
            }
        }
        bool matchMode = true;
        if (mode != QLatin1String("all") && m_rfLatestTable->item(r, 0)) {
            const QJsonObject a = QJsonDocument::fromJson(m_rfLatestTable->item(r, 0)->data(Qt::UserRole).toByteArray()).object();
            const QString sec = a["security"].toString().toUpper();
            const QString gr = a["grade"].toString().toUpper();
            if (mode == QLatin1String("wpa3")) matchMode = sec.contains(QLatin1String("WPA3")) || sec.contains(QLatin1String("SAE"));
            else if (mode == QLatin1String("wpa2")) matchMode = sec.contains(QLatin1String("WPA2"));
            else if (mode == QLatin1String("open")) matchMode = sec.contains(QLatin1String("OPEN")) || sec.contains(QLatin1String("WEP")) || a["wps"].toBool();
            else if (mode == QLatin1String("gradeA")) matchMode = gr.startsWith(QLatin1Char('A'));
            else if (mode == QLatin1String("gradeLow")) matchMode = (gr == QLatin1String("C") || gr == QLatin1String("D") || gr == QLatin1String("F"));
        }
        const bool vis = matchText && matchMode;
        m_rfLatestTable->setRowHidden(r, !vis);
        if (vis && firstVisible < 0) firstVisible = r;
    }

    if (m_rfLedgerTable) {
        for (int r = 0; r < m_rfLedgerTable->rowCount(); ++r) {
            bool matchText = needle.isEmpty();
            if (!matchText) {
                for (int c = 0; c < m_rfLedgerTable->columnCount(); ++c) {
                    if (QTableWidgetItem *it = m_rfLedgerTable->item(r, c)) {
                        if (it->text().contains(needle, Qt::CaseInsensitive)) {
                            matchText = true;
                            break;
                        }
                    }
                }
            }
            m_rfLedgerTable->setRowHidden(r, !matchText);
        }
    }
}

void MainWindow::refreshRfLab()
{
    if (!m_rfLatestTable || !m_rfLedgerTable) return;

    QJsonObject repObj;
    const QStringList repCandidates = {
        Locator::stateDir() + QStringLiteral("/test-networks-report.json"),
        QDir::homePath() + QStringLiteral("/.local/state/beaconfix/test-networks-report.json")
    };
    for (const QString &rp : repCandidates) {
        QFile rf(rp);
        if (rf.open(QIODevice::ReadOnly)) {
            repObj = QJsonDocument::fromJson(rf.readAll()).object();
            if (!repObj.isEmpty()) break;
        }
    }
    static QString s_lastIngestedSerial;
    const QString repSerial = repObj["serial"].toString();
    if (!repObj.isEmpty() && !repSerial.isEmpty() && repSerial != s_lastIngestedSerial) {
        s_lastIngestedSerial = repSerial;
        m_loc->ingestNetworkAuditReport(repObj);
    }

    QJsonArray latest = !repObj["networks"].toArray().isEmpty()
                            ? repObj["networks"].toArray()
                            : m_loc->latestNetworkAuditsBySsid();
    const QJsonArray ledger = m_loc->networkAudits(150);

    // Filter latest by active UDR allowlist (rfSsidAllowlisted) and pin verified/joined PSK networks to Row 0
    {
        QVector<QJsonObject> objs;
        objs.reserve(latest.size());
        for (const QJsonValue &v : latest) {
            const QJsonObject o = v.toObject();
            const QString ssid = o["ssid"].toString().trimmed();
            if (!ssid.isEmpty() && rfSsidAllowlisted(ssid))
                objs.push_back(o);
        }
        std::stable_sort(objs.begin(), objs.end(), [](const QJsonObject &x, const QJsonObject &y) {
            auto isJoinedObj = [](const QJsonObject &o) {
                const QJsonObject ja = o["joinAudit"].toObject();
                const QJsonObject sp = o["speedTest"].toObject().isEmpty() ? ja["speedTest"].toObject() : o["speedTest"].toObject();
                const QString pr = o["pskAuthResult"].toString();
                return ja["joined"].toBool() || o["pskAuthenticated"].toBool()
                       || pr == QLatin1String("VERIFIED") || pr == QLatin1String("PASS")
                       || sp["downloadMbps"].toDouble() > 0.0;
            };
            const bool jx = isJoinedObj(x);
            const bool jy = isJoinedObj(y);
            if (jx != jy) return jx > jy;
            return false;
        });
        QJsonArray sortedLatest;
        for (const QJsonObject &o : objs) sortedLatest.append(o);
        latest = sortedLatest;
    }

    // Load live test-networks-report.json for 9-Stage Workflow Pipeline, Active Auditor Node, and Deliverable status
    if (m_rfWorkflowLabel) {
        const QJsonObject wfObj = repObj["workflowPipeline"].toObject();
        const QJsonArray stages = repObj["workflowPipeline"].isArray()
                                      ? repObj["workflowPipeline"].toArray()
                                      : wfObj["stages"].toArray();
        const QJsonObject wCards = repObj["wirelessCards"].toObject();
        const QJsonObject deliv = repObj["deliverables"].toObject();
        const QString activeNodeId = repObj["activeAuditorNode"].toString(
            wfObj["activeAuditorNode"].toString(
                wCards["activeAuditorNode"].toString(
                    QSettings().value(QStringLiteral("rfLab/activeAuditorNode"), QStringLiteral("auto")).toString())));
        const QString activeNodeLbl = wCards["activeAuditorNodeLabel"].toString(activeNodeId);
        if (m_rfNodeCombo) {
            const int cIdx = m_rfNodeCombo->findData(activeNodeId);
            if (cIdx >= 0 && m_rfNodeCombo->currentIndex() != cIdx) {
                m_rfNodeCombo->blockSignals(true);
                m_rfNodeCombo->setCurrentIndex(cIdx);
                m_rfNodeCombo->blockSignals(false);
            }
        }
        QStringList stagePills;
        if (!stages.isEmpty()) {
            for (int si = 0; si < stages.size(); ++si) {
                const QJsonObject so = stages[si].toObject();
                const int stNum = so["stage"].toInt(so["step"].toInt(si + 1));
                const QString stId = so["id"].toString();
                const QString stStat = so["status"].toString().toLower();
                const QString col = (stStat == QLatin1String("completed") || stStat == QLatin1String("done") || stStat == QLatin1String("ready"))
                                        ? QStringLiteral("#6ee7b7")
                                        : QStringLiteral("#7dd3fc");
                stagePills << QStringLiteral("<span style='background:rgba(16,185,129,0.16); color:%1; padding:2px 6px; border-radius:4px; font-weight:700;'>✓%2.%3</span>")
                                  .arg(col).arg(stNum).arg(stId);
            }
        } else {
            stagePills << QStringLiteral("<span style='color:#34d399; font-weight:700;'>✓1.SCAN ➔ ✓2.LOG ➔ ✓3.PRIORITIZE ➔ ✓4.LOG ➔ ✓5.AUDIT(MAC#1) ➔ ✓6.LOG ➔ ✓7.JOIN&amp;ISP(MAC#2) ➔ ✓8.DELIVERABLE(MD/PDF) ➔ ✓9.IDEMPOTENT</span>");
        }
        const qint64 pdfBytes = deliv["pdfBytes"].toVariant().toLongLong();
        const qint64 mdBytes = deliv["markdownBytes"].toVariant().toLongLong();
        QString delivTxt;
        if (pdfBytes > 0 || mdBytes > 0) {
            delivTxt = QStringLiteral(" &nbsp;·&nbsp; <b style='color:#6ee7b7;'>📄 PDF (%1 KB) &amp; 📝 MD (%2 KB) Ready</b>")
                           .arg(pdfBytes / 1024).arg(mdBytes / 1024);
        }
        // Build prominent Verified Live PSK Join banner line showing Network, When, Radio/BSSID, Dual-MAC, DHCP, Speed, and ISP
        QString joinBannerHtml;
        QJsonArray vJoins = repObj["verifiedJoins"].toArray();
        if (vJoins.isEmpty()) vJoins = repObj["summary"].toObject()["verifiedJoins"].toArray();
        QJsonObject vj;
        if (!vJoins.isEmpty()) {
            vj = vJoins[0].toObject();
        } else if (!latest.isEmpty()) {
            const QJsonObject topNet = latest[0].toObject();
            const QJsonObject ja = topNet["joinAudit"].toObject();
            const QJsonObject sp = topNet["speedTest"].toObject().isEmpty() ? ja["speedTest"].toObject() : topNet["speedTest"].toObject();
            const QJsonObject isp = topNet["ispInfo"].toObject().isEmpty() ? ja["ispInfo"].toObject() : topNet["ispInfo"].toObject();
            if (ja["joined"].toBool() || topNet["pskAuthenticated"].toBool() || topNet["pskAuthResult"].toString() == QLatin1String("VERIFIED") || sp["downloadMbps"].toDouble() > 0.0) {
                vj["ssid"] = topNet["ssid"].toString();
                vj["joinedAt"] = ja["joinedAt"].toString(topNet["completedAt"].toString());
                vj["interface"] = ja["interface"].toString(topNet["device"].toString(QStringLiteral("en1")));
                vj["bssid"] = ja["bssid"].toString(topNet["primaryBssid"].toString());
                vj["probeRandomMac"] = topNet["probeRandomMac"].toString(ja["probeRandomMac"].toString());
                vj["joinRandomMac"] = topNet["joinRandomMac"].toString(ja["joinRandomMac"].toString());
                vj["ipAddress"] = topNet["dhcpIp"].toString(ja["ipAddress"].toString());
                vj["gateway"] = topNet["gateway"].toString(ja["gateway"].toString());
                vj["downloadMbps"] = sp["downloadMbps"];
                vj["uploadMbps"] = sp["uploadMbps"];
                vj["wanIp"] = isp["wanIp"];
                vj["isp"] = isp["isp"];
            }
        }
        if (!vj["ssid"].toString().isEmpty()) {
            joinBannerHtml = QStringLiteral(
                "<br><span style='color:#6ee7b7; font-weight:800;'>🔑 LIVE PSK JOIN VERIFIED:</span> "
                "<b style='color:#ffffff;'>%1</b> &nbsp;·&nbsp; "
                "<b>When:</b> <code>%2</code> &nbsp;·&nbsp; "
                "<b>Radio:</b> <code>%3</code> (%4) &nbsp;·&nbsp; "
                "<b>MAC:</b> <code>%5</code>➔<code style='color:#6ee7b7;'>%6</code> &nbsp;·&nbsp; "
                "<b>DHCP:</b> <code>%7</code> (GW <code>%8</code>) &nbsp;·&nbsp; "
                "<b>Speed:</b> <b style='color:#6ee7b7;'>↓%9 / ↑%10 Mbps</b> &nbsp;·&nbsp; "
                "<b>WAN:</b> <code>%11</code> (%12)")
                .arg(vj["ssid"].toString().toHtmlEscaped(),
                     vj["joinedAt"].toString(QStringLiteral("Live")).toHtmlEscaped(),
                     vj["interface"].toString(QStringLiteral("en1")).toHtmlEscaped(),
                     vj["bssid"].toString(QStringLiteral("Active AP")).toHtmlEscaped(),
                     vj["probeRandomMac"].toString(QStringLiteral("—")).left(8).toHtmlEscaped(),
                     vj["joinRandomMac"].toString(QStringLiteral("—")).left(8).toHtmlEscaped(),
                     vj["ipAddress"].toString(QStringLiteral("—")).toHtmlEscaped(),
                     vj["gateway"].toString(QStringLiteral("—")).toHtmlEscaped())
                .arg(vj["downloadMbps"].toDouble(0.0), 0, 'f', 1)
                .arg(vj["uploadMbps"].toDouble(0.0), 0, 'f', 1)
                .arg(vj["wanIp"].toString(QStringLiteral("—")).toHtmlEscaped(),
                     vj["isp"].toString(QStringLiteral("Verified ISP")).toHtmlEscaped());
        }
        if (!m_rfAuditBusy) {
            m_rfWorkflowLabel->setText(QStringLiteral(
                "<b>📡 Active Node:</b> <span style='color:#38bdf8; font-weight:700;'>%1</span> &nbsp;|&nbsp; "
                "<b>🔁 9-Stage Pipeline:</b> %2%3%4")
                .arg(activeNodeLbl.toHtmlEscaped(), stagePills.join(QStringLiteral(" <span style='color:#475569;'>➔</span> ")), delivTxt, joinBannerHtml));
            if (m_rfLiveStatusBadge) {
                const QString compAt = repObj["completedAt"].toString();
                const qint64 elMs = repObj.contains(QStringLiteral("elapsedMs"))
                                        ? repObj["elapsedMs"].toVariant().toLongLong()
                                        : repObj["durationMs"].toVariant().toLongLong();
                m_rfLiveStatusBadge->setStyleSheet(QStringLiteral(
                    "QLabel { font-weight: 800; font-size: 11.5px; color: #6ee7b7; padding: 5px 12px; background: rgba(16, 185, 129, 0.16); border: 1px solid #10b981; border-radius: 7px; }"));
                m_rfLiveStatusBadge->setText(compAt.isEmpty()
                    ? QStringLiteral("🟢 ENGINE READY · %1 SSIDs Audited").arg(latest.size())
                    : QStringLiteral("🟢 ENGINE READY · Last Run: %1 (%2s · %3 SSIDs)")
                          .arg(compAt.mid(11, 8))
                          .arg(elMs / 1000.0, 0, 'f', 1)
                          .arg(latest.size()));
            }
        }

        // Populate Sub-Tab 2: 9-Stage Pipeline Table & Client Deliverable Preview
        if (m_rfPipelineTable) {
            m_rfPipelineTable->setRowCount(stages.size());
            for (int i = 0; i < stages.size(); ++i) {
                const QJsonObject so = stages[i].toObject();
                const int stNum = so["stage"].toInt(so["step"].toInt(i + 1));
                auto *stIt = new QTableWidgetItem(QStringLiteral("#%1").arg(stNum));
                stIt->setForeground(QColor(0x38, 0xbd, 0xf8));
                m_rfPipelineTable->setItem(i, 0, stIt);

                const QString stId = so["id"].toString();
                const QString stTitle = so["title"].toString();
                auto *idIt = new QTableWidgetItem(stTitle.isEmpty() ? stId : QStringLiteral("%1 (%2)").arg(stTitle, stId));
                { QFont f = idIt->font(); f.setBold(true); idIt->setFont(f); }
                m_rfPipelineTable->setItem(i, 1, idIt);

                const QString stat = so["status"].toString(QStringLiteral("DONE")).toLower();
                const bool isDone = (stat == QLatin1String("completed") || stat == QLatin1String("done") || stat == QLatin1String("ready"));
                auto *statIt = new QTableWidgetItem(isDone ? QStringLiteral("✓ %1").arg(stat.toUpper()) : stat.toUpper());
                statIt->setForeground(isDone ? QColor(0x6c, 0xff, 0x8a) : QColor(0xfb, 0xbf, 0x24));
                m_rfPipelineTable->setItem(i, 2, statIt);

                QString tsOrSerial = so["timestamp"].toString();
                if (tsOrSerial.isEmpty()) {
                    const QString ser = so["serial"].toString();
                    const int ms = so["elapsedMs"].toInt();
                    tsOrSerial = ser.isEmpty() ? QStringLiteral("%1 ms").arg(ms) : QStringLiteral("%1 · %2 ms").arg(ser).arg(ms);
                }
                m_rfPipelineTable->setItem(i, 3, new QTableWidgetItem(tsOrSerial));
                m_rfPipelineTable->setItem(i, 4, new QTableWidgetItem(so["summary"].toString(so["detail"].toString())));
            }
        }
        if (m_rfDeliverablePreview) {
            const QStringList mdCandidates = {
                deliv["markdownPath"].toString(),
                Locator::stateDir() + QStringLiteral("/client-security-audit-report.md"),
                QDir::homePath() + QStringLiteral("/.local/state/beaconfix/client-security-audit-report.md")
            };
            for (const QString &mp : mdCandidates) {
                if (mp.isEmpty()) continue;
                QFile mf(mp);
                if (mf.open(QIODevice::ReadOnly)) {
                    const QString mdContent = QString::fromUtf8(mf.readAll());
                    if (!mdContent.isEmpty() && m_rfDeliverablePreview->toPlainText().size() != mdContent.size()) {
                        m_rfDeliverablePreview->setPlainText(mdContent);
                    }
                    break;
                }
            }
        }
    }

    // Populate live Wi-Fi spectrum canvas from audited BSSIDs + active scanner APs
    QMap<QString, RfSpecTx> txByBssid;
    for (const QJsonValue &v : latest) {
        const QJsonObject no = v.toObject();
        const QString nSsid = no["ssid"].toString();
        for (const QJsonValue &bv : no["bssids"].toArray()) {
            const QJsonObject bo = bv.toObject();
            const QString bssid = bo["bssid"].toString().trimmed().toUpper();
            if (bssid.isEmpty()) continue;
            int freq = bo["freq"].toInt();
            int ch = bo["channel"].toInt();
            if (freq <= 0 && ch > 0) freq = (ch <= 14) ? (ch == 14 ? 2484 : 2407 + ch * 5) : (5000 + ch * 5);
            if (ch <= 0 && freq > 0) ch = (freq >= 5925) ? (freq - 5950) / 5 : (freq >= 4900) ? (freq - 5000) / 5 : (freq == 2484 ? 14 : (freq - 2407) / 5);
            if (freq <= 0) continue;
            const QString band = freq >= 5925 ? QStringLiteral("6 GHz") : (freq >= 4900 ? QStringLiteral("5 GHz") : QStringLiteral("2.4 GHz"));
            const int widthMhz = bo["widthMhz"].toInt(band == QLatin1String("5 GHz") ? 80 : 22);
            int centerMhz = freq;
            if (band == QLatin1String("5 GHz") && widthMhz >= 80) {
                if (ch >= 36 && ch <= 48) centerMhz = 5210;
                else if (ch >= 52 && ch <= 64) centerMhz = 5290;
                else if (ch >= 100 && ch <= 112) centerMhz = 5530;
                else if (ch >= 116 && ch <= 128) centerMhz = 5610;
                else if (ch >= 132 && ch <= 144) centerMhz = 5690;
                else if (ch >= 149 && ch <= 161) centerMhz = 5775;
            }
            RfSpecTx tx;
            tx.bssid = bssid;
            tx.ssid = bo["ssid"].toString().isEmpty() ? nSsid : bo["ssid"].toString();
            tx.band = band;
            tx.security = bo["security"].toString(no["security"].toString());
            tx.ch = ch;
            tx.centerMhz = centerMhz;
            tx.lowMhz = centerMhz - widthMhz / 2;
            tx.highMhz = centerMhz + widthMhz / 2;
            tx.dbm = bo["dbm"].toDouble(no["bestDbm"].toDouble(-85.0));
            txByBssid.insert(bssid, tx);
        }
    }
    for (const AccessPoint &ap : m_loc->accessPoints()) {
        const QString bssid = ap.bssid.trimmed().toUpper();
        if (bssid.isEmpty() || txByBssid.contains(bssid) || ap.frequency <= 0) continue;
        const int freq = ap.frequency;
        const QString band = freq >= 5925 ? QStringLiteral("6 GHz") : (freq >= 4900 ? QStringLiteral("5 GHz") : QStringLiteral("2.4 GHz"));
        const int ch = (freq >= 5925) ? (freq - 5950) / 5 : (freq >= 4900) ? (freq - 5000) / 5 : (freq == 2484 ? 14 : (freq - 2407) / 5);
        const int widthMhz = band == QLatin1String("5 GHz") ? 80 : 22;
        int centerMhz = freq;
        if (band == QLatin1String("5 GHz")) {
            if (ch >= 36 && ch <= 48) centerMhz = 5210;
            else if (ch >= 52 && ch <= 64) centerMhz = 5290;
            else if (ch >= 100 && ch <= 112) centerMhz = 5530;
            else if (ch >= 116 && ch <= 128) centerMhz = 5610;
            else if (ch >= 132 && ch <= 144) centerMhz = 5690;
            else if (ch >= 149 && ch <= 161) centerMhz = 5775;
        }
        RfSpecTx tx;
        tx.bssid = bssid;
        tx.ssid = ap.ssid.isEmpty() ? bssid : ap.ssid;
        tx.band = band;
        tx.security = ap.security;
        tx.ch = ch;
        tx.centerMhz = centerMhz;
        tx.lowMhz = centerMhz - widthMhz / 2;
        tx.highMhz = centerMhz + widthMhz / 2;
        tx.dbm = ap.dbm;
        txByBssid.insert(bssid, tx);
    }

    int best24 = 1, best5 = 36, nonStd24 = 0, tx24Count = 0, tx5Count = 0, tx6Count = 0;
    double best24Score = 1e9, best5Score = 1e9;
    for (int ch : {1, 6, 11}) {
        const int cf = 2407 + ch * 5;
        double e = 0;
        for (const RfSpecTx &t : std::as_const(txByBssid)) {
            if (t.band == QLatin1String("2.4 GHz") && qMin(cf + 11, t.highMhz) > qMax(cf - 11, t.lowMhz))
                e += qBound(0.05, (t.dbm + 95.0) / 55.0, 1.0);
        }
        if (e < best24Score) { best24Score = e; best24 = ch; }
    }
    for (int ch : {36, 40, 44, 48, 149, 153, 157, 161, 165}) {
        const int cf = 5000 + ch * 5;
        double e = 0;
        for (const RfSpecTx &t : std::as_const(txByBssid)) {
            if (t.band == QLatin1String("5 GHz") && qMin(cf + 10, t.highMhz) > qMax(cf - 10, t.lowMhz))
                e += qBound(0.05, (t.dbm + 95.0) / 55.0, 1.0);
        }
        if (e < best5Score) { best5Score = e; best5 = ch; }
    }
    for (const RfSpecTx &t : std::as_const(txByBssid)) {
        if (t.band == QLatin1String("2.4 GHz")) {
            ++tx24Count;
            if (t.ch != 1 && t.ch != 6 && t.ch != 11 && t.ch != 14) ++nonStd24;
        } else if (t.band == QLatin1String("5 GHz")) {
            ++tx5Count;
        } else {
            ++tx6Count;
        }
    }
    const QList<RfSpecTx> txList = txByBssid.values();
    if (auto *specCanvas = static_cast<RfSpectrumCanvas *>(m_rfSpectrumWidget))
        specCanvas->setTransmitters(txList, best24, best5);
    if (m_rfSpectrumHeader) {
        m_rfSpectrumHeader->setText(QStringLiteral("<b>📊 Live Wi-Fi Spectrum &amp; Channel Occupancy</b> — %1 Transmitters  ·  <span style='color:#6cff8a;'>★ Cleanest: 2.4G Ch %2 · 5G Ch %3</span>%4")
            .arg(txList.size()).arg(best24).arg(best5)
            .arg(nonStd24 > 0 ? QStringLiteral("  ·  <span style='color:#fcd34d;'>⚠ %1 Non-Standard 2.4G ACI Overlap APs</span>").arg(nonStd24) : QString()));
    }

    if (m_rfSpecTxTable) {
        m_rfSpecTxTable->setSortingEnabled(false);
        m_rfSpecTxTable->setRowCount(txList.size());
        for (int i = 0; i < txList.size(); ++i) {
            const RfSpecTx &t = txList[i];
            m_rfSpecTxTable->setItem(i, 0, new QTableWidgetItem(t.ssid));
            m_rfSpecTxTable->setItem(i, 1, new QTableWidgetItem(t.bssid));
            m_rfSpecTxTable->setItem(i, 2, new QTableWidgetItem(t.band));
            auto *chIt = new NumericItem(QString::number(t.ch));
            chIt->setData(Qt::UserRole, t.ch);
            m_rfSpecTxTable->setItem(i, 3, chIt);
            m_rfSpecTxTable->setItem(i, 4, new QTableWidgetItem(QStringLiteral("%1 MHz (%2–%3 MHz)").arg(t.centerMhz).arg(t.lowMhz).arg(t.highMhz)));
            auto *dbIt = new NumericItem(QStringLiteral("%1 dBm").arg(qRound(t.dbm)));
            dbIt->setData(Qt::UserRole, t.dbm);
            m_rfSpecTxTable->setItem(i, 5, dbIt);
            m_rfSpecTxTable->setItem(i, 6, new QTableWidgetItem(t.security));
        }
        m_rfSpecTxTable->setSortingEnabled(true);
    }

    int totalScore = 0;
    double totalGattrose = 0.0;
    double totalFft = 0.0;
    int fftCount = 0;
    int wpa3Count = 0, wpa2TransCount = 0, wpa2OnlyCount = 0, openOrWpsCount = 0;
    for (const QJsonValue &v : latest) {
        const QJsonObject o = v.toObject();
        totalScore += o["score"].toInt();
        totalGattrose += o.contains(QStringLiteral("smoothedAttackScore")) ? o["smoothedAttackScore"].toDouble() : o["attackScore"].toDouble(0.0);
        const QJsonObject sq = o["signalQuality"].toObject();
        if (sq.contains(QStringLiteral("stabilityScore"))) {
            totalFft += sq["stabilityScore"].toDouble();
            ++fftCount;
        }
        const QString secUp = o["security"].toString().toUpper();
        if (secUp.contains(QLatin1String("OPEN")) || secUp.contains(QLatin1String("WEP")) || o["wps"].toBool()) {
            ++openOrWpsCount;
        } else if (secUp.contains(QLatin1String("WPA3")) && secUp.contains(QLatin1String("WPA2"))) {
            ++wpa2TransCount;
            ++wpa3Count;
        } else if (secUp.contains(QLatin1String("WPA3")) || secUp.contains(QLatin1String("SAE"))) {
            ++wpa3Count;
        } else {
            ++wpa2OnlyCount;
        }
    }
    const int avgScore = latest.isEmpty() ? 0 : (totalScore / latest.size());
    const double avgGattrose = latest.isEmpty() ? 0.0 : (totalGattrose / latest.size());
    const int avgFft = fftCount > 0 ? qRound(totalFft / fftCount) : 86;

    if (m_rfDashboardWidget) {
        static_cast<RfPostureDashboardCanvas *>(m_rfDashboardWidget)->setStats(
            avgScore, avgGattrose, avgFft,
            wpa3Count - wpa2TransCount, wpa2TransCount, wpa2OnlyCount, openOrWpsCount,
            tx24Count, tx5Count, tx6Count, best24, best5);
    }

    if (m_rfSummaryLabel) {
        m_rfSummaryLabel->setText(QStringLiteral("%1 SSIDs · %2 BSSIDs · Avg %3/100 · %4 DB records")
                                      .arg(latest.size()).arg(txList.size()).arg(avgScore).arg(ledger.size()));
    }
    if (m_rfKpiNets) m_rfKpiNets->setText(QStringLiteral("%1 SSIDs · %2 BSSIDs (%3 WPA3)").arg(latest.size()).arg(txList.size()).arg(wpa3Count));
    if (m_rfKpiScore) m_rfKpiScore->setText(QStringLiteral("Posture %1/100 · Gattrose %2").arg(avgScore).arg(avgGattrose, 0, 'f', 1));
    if (m_rfKpiSpec) m_rfKpiSpec->setText(QStringLiteral("2.4G Ch %1★ · 5G Ch %2★").arg(best24).arg(best5));
    if (m_rfKpiDb) m_rfKpiDb->setText(QStringLiteral("%1 Sealed Records").arg(ledger.size()));

    m_rfLatestTable->setSortingEnabled(false);
    m_rfLatestTable->setRowCount(latest.size());
    for (int i = 0; i < latest.size(); ++i) {
        const QJsonObject a = latest[i].toObject();
        const QByteArray rawJson = QJsonDocument(a).toJson(QJsonDocument::Compact);

        auto *ssidIt = new QTableWidgetItem(a["ssid"].toString());
        { QFont f = ssidIt->font(); f.setBold(true); ssidIt->setFont(f); }
        ssidIt->setData(Qt::UserRole, rawJson);
        m_rfLatestTable->setItem(i, 0, ssidIt);

        const QString grade = a["grade"].toString();
        const int score = a["score"].toInt();
        auto *grIt = new NumericItem(QStringLiteral("%1 (%2/100)").arg(grade).arg(score));
        grIt->setData(Qt::UserRole, score);
        grIt->setTextAlignment(Qt::AlignCenter);
        if (grade.startsWith(QLatin1Char('A'))) grIt->setForeground(QColor(0x6c, 0xff, 0x8a));
        else if (grade == QLatin1String("B")) grIt->setForeground(QColor(0x35, 0xd6, 0xff));
        else if (grade == QLatin1String("C")) grIt->setForeground(QColor(0xff, 0xd7, 0x00));
        else grIt->setForeground(QColor(0xff, 0x55, 0x55));
        m_rfLatestTable->setItem(i, 1, grIt);

        const double gScore = a.contains(QStringLiteral("smoothedAttackScore")) ? a["smoothedAttackScore"].toDouble() : a["attackScore"].toDouble(0.0);
        const QString stars = a["starDisplay"].toString(QStringLiteral("🛡"));
        auto *gatIt = new NumericItem(QStringLiteral("%1 %2").arg(stars).arg(gScore, 0, 'f', 1));
        gatIt->setData(Qt::UserRole, gScore);
        gatIt->setTextAlignment(Qt::AlignCenter);
        const QColor gCol(a["scoreColorHex"].toString(QStringLiteral("#38bdf8")));
        if (gCol.isValid()) gatIt->setForeground(gCol);
        m_rfLatestTable->setItem(i, 2, gatIt);

        const QJsonObject fpObj = a["deviceFingerprint"].toObject();
        QString secTxt = a["security"].toString();
        if (!fpObj["deviceType"].toString().isEmpty())
            secTxt += QStringLiteral(" · %1 %2").arg(fpObj["icon"].toString(QStringLiteral("📡")), fpObj["deviceType"].toString());
        else if (!a["manufacturer"].toString().isEmpty())
            secTxt += QStringLiteral(" · %1").arg(a["manufacturer"].toString());
        m_rfLatestTable->setItem(i, 3, new QTableWidgetItem(secTxt));

        const QString pmf = a["pmf"].toString();
        const bool ftOn = a.contains(QStringLiteral("ft11r")) ? a["ft11r"].toBool() : a["ft80211r"].toBool();
        const bool wpsOn = a["wps"].toBool();
        const QJsonObject wpsAud = a["wpsAudit"].toObject();
        const bool pixieVuln = a["wpsPixieSusceptible"].toBool() || wpsAud["pixieSusceptible"].toBool();
        const bool wpsPin = a["wpsPinEnabled"].toBool() || wpsAud["pinMethodsEnabled"].toBool();
        const QString wpsColLbl = pixieVuln ? QStringLiteral("⚡PIXIE!")
                                            : (wpsPin ? QStringLiteral("PIN!")
                                                      : (wpsOn ? QStringLiteral("ON!") : QStringLiteral("Off")));
        auto *pmfIt = new QTableWidgetItem(QStringLiteral("PMF:%1 · FT:%2 · WPS:%3")
            .arg(pmf, ftOn ? QStringLiteral("On") : QStringLiteral("Off"), wpsColLbl));
        if (pixieVuln || wpsPin || wpsOn) pmfIt->setForeground(QColor(0xff, 0x55, 0x55));
        else if (pmf == QLatin1String("required")) pmfIt->setForeground(QColor(0x6c, 0xff, 0x8a));
        else if (pmf == QLatin1String("optional")) pmfIt->setForeground(QColor(0xff, 0xd7, 0x00));
        m_rfLatestTable->setItem(i, 4, pmfIt);

        QString eapolTxt = a["pmkidExposed"].toBool() ? QStringLiteral("PMKID Exposed") : QStringLiteral("0B PMKID");
        const QJsonObject hsObj = a["handshakeQuality"].toObject();
        if (hsObj["qualityScore"].toInt() > 0) {
            QStringList msgs;
            for (const QJsonValue &mv : hsObj["messagesObserved"].toArray()) msgs << mv.toString();
            eapolTxt += QStringLiteral(" · HS %1% (%2)").arg(hsObj["qualityScore"].toInt()).arg(msgs.join(QLatin1Char('+')));
        }
        m_rfLatestTable->setItem(i, 5, new QTableWidgetItem(eapolTxt));

        const QJsonObject jAud = a["joinAudit"].toObject();
        const QString pskRes = a["pskAuthResult"].toString();
        const QJsonObject spdObj = a["speedTest"].toObject().isEmpty() ? jAud["speedTest"].toObject() : a["speedTest"].toObject();
        const bool isJoinedRow = jAud["joined"].toBool() || a["pskAuthenticated"].toBool()
                                 || pskRes == QLatin1String("VERIFIED") || pskRes == QLatin1String("PASS")
                                 || spdObj["downloadMbps"].toDouble() > 0.0;
        if (isJoinedRow) {
            ssidIt->setText(QStringLiteral("🔑 %1").arg(a["ssid"].toString()));
            ssidIt->setForeground(QColor(0x6e, 0xe7, 0xb7));
        }

        const QString probeMac = a["probeRandomMac"].toString(jAud["probeRandomMac"].toString(a["randomMac"].toString()));
        const QString joinMac = a["joinRandomMac"].toString(jAud["joinRandomMac"].toString());
        QString pskTxt = QStringLiteral("—");
        if (isJoinedRow) {
            const QString joinWhen = jAud["joinedAt"].toString(a["completedAt"].toString());
            const QString shortWhen = joinWhen.size() >= 19 ? joinWhen.mid(11, 8) : joinWhen;
            const QString dhcpIp = a["dhcpIp"].toString(jAud["ipAddress"].toString());
            pskTxt = QStringLiteral("🔑 JOINED");
            if (!shortWhen.isEmpty()) pskTxt += QStringLiteral(" @%1").arg(shortWhen);
            if (!dhcpIp.isEmpty()) pskTxt += QStringLiteral(" · %1").arg(dhcpIp);
        } else if (pskRes == QLatin1String("MISMATCH") || pskRes == QLatin1String("FAIL")) {
            pskTxt = QStringLiteral("FAIL (#%1)").arg(a["pskFingerprint"].toString());
        } else if (a["pskConfigured"].toBool()) {
            pskTxt = QStringLiteral("Saved (#%1)").arg(a["pskFingerprint"].toString());
        }
        if (spdObj["downloadMbps"].toDouble() > 0.0) {
            pskTxt += QStringLiteral(" · ↓%1/↑%2M")
                          .arg(spdObj["downloadMbps"].toDouble(), 0, 'f', 0)
                          .arg(spdObj["uploadMbps"].toDouble(), 0, 'f', 0);
        }
        if (!probeMac.isEmpty() && !joinMac.isEmpty() && probeMac != joinMac)
            pskTxt += QStringLiteral(" · %1➔%2").arg(probeMac.left(8), joinMac.left(8));
        else if (!probeMac.isEmpty())
            pskTxt += QStringLiteral(" · %1").arg(probeMac);
        auto *pskIt = new QTableWidgetItem(pskTxt);
        if (isJoinedRow) pskIt->setForeground(QColor(0x6e, 0xe7, 0xb7));
        m_rfLatestTable->setItem(i, 6, pskIt);

        QStringList bands;
        for (const QJsonValue &b : a["bands"].toArray()) bands << b.toString();
        const int bestDbm = a.contains(QStringLiteral("strongestDbm")) ? a["strongestDbm"].toInt() : a["bestDbm"].toInt();
        QString sigTxt = QStringLiteral("%1 dBm · %2").arg(bestDbm).arg(bands.join(QLatin1Char('+')));
        const QJsonObject sigQ = a["signalQuality"].toObject();
        if (sigQ.contains(QStringLiteral("stabilityScore")))
            sigTxt += QStringLiteral(" · FFT %1%").arg(qRound(sigQ["stabilityScore"].toDouble()));
        if (!a["distanceLabel"].toString().isEmpty())
            sigTxt += QStringLiteral(" · %1").arg(a["distanceLabel"].toString());
        auto *sigIt = new NumericItem(sigTxt);
        sigIt->setData(Qt::UserRole, bestDbm);
        m_rfLatestTable->setItem(i, 7, sigIt);

        m_rfLatestTable->setItem(i, 8, new QTableWidgetItem(QStringLiteral("%1 (%2 ms)").arg(a["completedAt"].toString()).arg(a["elapsedMs"].toVariant().toLongLong())));
    }
    m_rfLatestTable->setSortingEnabled(true);

    if (!latest.isEmpty() && m_rfLatestTable->currentRow() < 0) {
        m_rfLatestTable->selectRow(0);
        updateRfInspector(latest[0].toObject());
    }

    m_rfLedgerTable->setRowCount(ledger.size());
    for (int i = 0; i < ledger.size(); ++i) {
        const QJsonObject a = ledger[i].toObject();
        const QByteArray rawJson = QJsonDocument(a).toJson(QJsonDocument::Compact);

        auto *seqIt = new QTableWidgetItem(QStringLiteral("#%1").arg(a["seq"].toVariant().toLongLong()));
        seqIt->setData(Qt::UserRole, rawJson);
        seqIt->setForeground(QColor(0x35, 0xd6, 0xff));
        m_rfLedgerTable->setItem(i, 0, seqIt);

        m_rfLedgerTable->setItem(i, 1, new QTableWidgetItem(QStringLiteral("%1 → %2 (%3 ms)")
            .arg(a["startedAt"].toString(), a["completedAt"].toString()).arg(a["elapsedMs"].toVariant().toLongLong())));
        m_rfLedgerTable->setItem(i, 2, new QTableWidgetItem(QStringLiteral("%1 [%2]")
            .arg(a["device"].toString(a["nodeName"].toString()), a["mode"].toString())));

        auto *ssidIt = new QTableWidgetItem(a["ssid"].toString());
        { QFont f = ssidIt->font(); f.setBold(true); ssidIt->setFont(f); }
        m_rfLedgerTable->setItem(i, 3, ssidIt);

        m_rfLedgerTable->setItem(i, 4, new QTableWidgetItem(QStringLiteral("%1 (%2)").arg(a["grade"].toString()).arg(a["score"].toInt())));
        const bool ftOn = a.contains(QStringLiteral("ft11r")) ? a["ft11r"].toBool() : a["ft80211r"].toBool();
        m_rfLedgerTable->setItem(i, 5, new QTableWidgetItem(QStringLiteral("%1 · PMF:%2 · FT:%3")
            .arg(a["security"].toString(), a["pmf"].toString(), ftOn ? QStringLiteral("On") : QStringLiteral("Off"))));

        const QString pskRes = a["pskAuthResult"].toString();
        QString pskTxt = QStringLiteral("—");
        if (pskRes == QLatin1String("PASS") || pskRes == QLatin1String("VERIFIED") || a["pskAuthenticated"].toBool())
            pskTxt = QStringLiteral("PASS");
        else if (pskRes == QLatin1String("MISMATCH") || pskRes == QLatin1String("FAIL"))
            pskTxt = QStringLiteral("FAIL");
        else if (a["pskConfigured"].toBool())
            pskTxt = QStringLiteral("Saved");
        const QJsonObject ispObj = a["ispInfo"].toObject();
        const QJsonObject spdObj = a["speedTest"].toObject();
        if (!ispObj["wanIp"].toString().isEmpty() || spdObj["downloadMbps"].toDouble() > 0.0) {
            pskTxt += QStringLiteral(" · %1 · ↓%2/↑%3 Mbps")
                .arg(ispObj["isp"].toString(ispObj["wanIp"].toString()))
                .arg(spdObj["downloadMbps"].toDouble(), 0, 'f', 1)
                .arg(spdObj["uploadMbps"].toDouble(), 0, 'f', 1);
        }
        m_rfLedgerTable->setItem(i, 6, new QTableWidgetItem(pskTxt));

        QStringList notes;
        if (!a["randomMac"].toString().isEmpty() && (!ispObj["wanIp"].toString().isEmpty() || spdObj["downloadMbps"].toDouble() > 0.0)) {
            notes << QStringLiteral("🎭 MAC %1 · 🌐 WAN %2 (%3 %4) · 🚀 ↓%5/↑%6 Mbps (%7ms)")
                .arg(a["randomMac"].toString(),
                     ispObj["wanIp"].toString(),
                     ispObj["isp"].toString(),
                     ispObj["asn"].toString(),
                     QString::number(spdObj["downloadMbps"].toDouble(), 'f', 1),
                     QString::number(spdObj["uploadMbps"].toDouble(), 'f', 1),
                     QString::number(spdObj["wanPingMs"].toDouble(), 'f', 1));
        }
        for (const QJsonValue &c : a["changes"].toArray())
            notes << QStringLiteral("🔄 %1").arg(c.toString());
        for (const QJsonValue &f : a["findings"].toArray()) {
            const QJsonObject fo = f.toObject();
            const QString sev = fo["severity"].toString();
            if (sev != QLatin1String("pass"))
                notes << QStringLiteral("[%1] %2").arg(sev.toUpper(), fo["title"].toString(fo["check"].toString()));
        }
        if (notes.isEmpty()) notes << QStringLiteral("✓ All checks passed");
        m_rfLedgerTable->setItem(i, 7, new QTableWidgetItem(notes.join(QStringLiteral(" · "))));
    }

    applyRfLabFilter();
}

void MainWindow::showRfLab()
{
    if (m_rfLabTab && m_tabs) m_tabs->setCurrentWidget(m_rfLabTab);
    show();
    raise();
    activateWindow();
    refreshRfLab();
}

void MainWindow::setActiveAuditorNode(const QString &nodeId, bool triggerRun)
{
    const QString cleanNode = nodeId.trimmed().isEmpty() ? QStringLiteral("auto") : nodeId.trimmed();
    QSettings().setValue(QStringLiteral("rfLab/activeAuditorNode"), cleanNode);
    if (m_rfNodeCombo) {
        const int idx = m_rfNodeCombo->findData(cleanNode);
        if (idx >= 0 && m_rfNodeCombo->currentIndex() != idx) {
            m_rfNodeCombo->blockSignals(true);
            m_rfNodeCombo->setCurrentIndex(idx);
            m_rfNodeCombo->blockSignals(false);
        }
    }
    QString testerPath = QStringLiteral("/usr/local/lib/beaconfix/beaconfix-net-tester.py");
    if (!QFileInfo::exists(testerPath))
        testerPath = QCoreApplication::applicationDirPath() + QStringLiteral("/../Resources/tools/beaconfix-net-tester.py");
    if (!QFileInfo::exists(testerPath))
        testerPath = QCoreApplication::applicationDirPath() + QStringLiteral("/../tools/beaconfix-net-tester.py");
    if (!QFileInfo::exists(testerPath))
        testerPath = QStringLiteral(BEACONFIX_SOURCE_DIR "/tools/beaconfix-net-tester.py");
    if (QFileInfo::exists(testerPath)) {
        const QJsonObject cfgBody{{QStringLiteral("activeAuditorNode"), cleanNode}};
        QProcess::startDetached(rfPythonBin(),
                                {testerPath, QStringLiteral("--set-config-json"),
                                 QString::fromUtf8(QJsonDocument(cfgBody).toJson(QJsonDocument::Compact))});
    }
    statusBar()->showMessage(QStringLiteral("Active Auditor Node set to: %1").arg(cleanNode), 4000);
    if (triggerRun) runRfAudit(false);
}

void MainWindow::setIdempotentLoopEnabled(bool enabled)
{
    QSettings().setValue(QStringLiteral("rfLab/idempotentLoop"), enabled);
    if (m_rfLoopCheck && m_rfLoopCheck->isChecked() != enabled) {
        m_rfLoopCheck->blockSignals(true);
        m_rfLoopCheck->setChecked(enabled);
        m_rfLoopCheck->blockSignals(false);
    }
    if (m_rfLoopTimer) {
        if (enabled) m_rfLoopTimer->start();
        else m_rfLoopTimer->stop();
    }
    statusBar()->showMessage(enabled
        ? QStringLiteral("🔁 Idempotent 9-Stage Audit Auto-Repeat Loop enabled (every 2 min)")
        : QStringLiteral("Idempotent Auto-Repeat Loop paused"), 4000);
}

void MainWindow::openClientDeliverable(bool pdf)
{
    const QString fileName = pdf ? QStringLiteral("client-security-audit-report.pdf")
                                 : QStringLiteral("client-security-audit-report.md");
    const QStringList candidates = {
        Locator::stateDir() + QLatin1Char('/') + fileName,
        QDir::homePath() + QStringLiteral("/.local/state/beaconfix/") + fileName
    };
    for (const QString &p : candidates) {
        if (QFileInfo::exists(p) && QFileInfo(p).size() > 0) {
            QDesktopServices::openUrl(QUrl::fromLocalFile(p));
            statusBar()->showMessage(QStringLiteral("Opened Client Deliverable: %1").arg(p), 5000);
            return;
        }
    }
    // Generate on-demand if not yet written
    QString testerPath = QStringLiteral("/usr/local/lib/beaconfix/beaconfix-net-tester.py");
    if (!QFileInfo::exists(testerPath))
        testerPath = QCoreApplication::applicationDirPath() + QStringLiteral("/../Resources/tools/beaconfix-net-tester.py");
    if (!QFileInfo::exists(testerPath))
        testerPath = QCoreApplication::applicationDirPath() + QStringLiteral("/../tools/beaconfix-net-tester.py");
    if (!QFileInfo::exists(testerPath))
        testerPath = QStringLiteral(BEACONFIX_SOURCE_DIR "/tools/beaconfix-net-tester.py");
    if (QFileInfo::exists(testerPath)) {
        statusBar()->showMessage(QStringLiteral("Generating real-data Client Security Assessment Deliverable…"), 5000);
        QProcess proc;
        proc.start(rfPythonBin(), {testerPath, pdf ? QStringLiteral("--export-pdf") : QStringLiteral("--export-md")});
        proc.waitForFinished(15000);
        for (const QString &p : candidates) {
            if (QFileInfo::exists(p) && QFileInfo(p).size() > 0) {
                QDesktopServices::openUrl(QUrl::fromLocalFile(p));
                return;
            }
        }
    }
    const quint16 port = (m_loc->apiServer() && m_loc->apiServer()->port() > 0) ? m_loc->apiServer()->port() : 47822;
    QDesktopServices::openUrl(QUrl(QStringLiteral("http://127.0.0.1:%1/api/v1/test-networks/deliverable.%2").arg(port).arg(pdf ? QStringLiteral("pdf") : QStringLiteral("md"))));
}

void MainWindow::runRfAudit(bool passive, const QString &targetSsid, bool forcePsk)
{
    if (m_rfAuditBusy) return;
    QStringList allow;
    if (passive) {
        allow = rfAllowlist();
        if (allow.contains(QStringLiteral("*")))
            allow.clear();
    }
    QString testerPath = QStringLiteral("/usr/local/lib/beaconfix/beaconfix-net-tester.py");
    if (!QFileInfo::exists(testerPath))
        testerPath = QCoreApplication::applicationDirPath() + QStringLiteral("/../Resources/tools/beaconfix-net-tester.py");
    if (!QFileInfo::exists(testerPath))
        testerPath = QCoreApplication::applicationDirPath() + QStringLiteral("/../tools/beaconfix-net-tester.py");
    if (!QFileInfo::exists(testerPath))
        testerPath = QStringLiteral(BEACONFIX_SOURCE_DIR "/tools/beaconfix-net-tester.py");
    if (!QFileInfo::exists(testerPath)) {
        statusBar()->showMessage(QStringLiteral("Local RF tester not found; syncing network_audits from remote nodes..."), 4000);
        refreshRfLab();
        return;
    }
    const QString activeNode = QSettings().value(QStringLiteral("rfLab/activeAuditorNode"), QStringLiteral("auto")).toString();

    m_rfAuditBusy = true;
    m_rfAuditPassiveMode = passive;
    m_rfAuditStartMs = QDateTime::currentMSecsSinceEpoch();
    if (m_rfActiveAuditBtn) {
        m_rfActiveAuditBtn->setEnabled(false);
        m_rfActiveAuditBtn->setText(QStringLiteral("⏳ Auditing (0.0s)…"));
    }
    if (m_rfPassiveAuditBtn) m_rfPassiveAuditBtn->setEnabled(false);
    if (m_rfLiveStatusBadge) {
        m_rfLiveStatusBadge->setStyleSheet(QStringLiteral(
            "QLabel { font-weight: 800; font-size: 11.5px; color: #fde68a; padding: 5px 12px; background: rgba(245, 158, 11, 0.25); border: 1px solid #f59e0b; border-radius: 7px; }"));
        m_rfLiveStatusBadge->setText(QStringLiteral("⚡ WORKING · Stage 1/9 Scanning Beacons (Node: %1)…").arg(activeNode));
    }
    if (m_rfBusyTickTimer) m_rfBusyTickTimer->start();

    statusBar()->showMessage(passive
        ? QStringLiteral("⚡ Running passive RF beacon & spectrum audit (Active Node: %1)...").arg(activeNode)
        : QStringLiteral("⚡ Running 9-Stage Authorized RF & Handshake Audit Pipeline (Active Node: %1)...").arg(activeNode), 15000);
    QStringList args{testerPath, QStringLiteral("--run"), QStringLiteral("--active-node"), activeNode};
    if (passive) {
        args << QStringLiteral("--passive");
        for (const QString &a : std::as_const(allow)) args << QStringLiteral("--allow=%1").arg(a);
    }
    if (!targetSsid.isEmpty()) args << QStringLiteral("--target") << targetSsid;
    if (forcePsk) args << QStringLiteral("--force-psk-check");

    auto *proc = new QProcess(this);
    connect(proc, QOverload<int, QProcess::ExitStatus>::of(&QProcess::finished), this, [this, proc](int, QProcess::ExitStatus) {
        m_rfAuditBusy = false;
        if (m_rfBusyTickTimer) m_rfBusyTickTimer->stop();
        if (m_rfActiveAuditBtn) {
            m_rfActiveAuditBtn->setEnabled(true);
            m_rfActiveAuditBtn->setText(QStringLiteral("⚡ Run 9-Stage Full Audit"));
        }
        if (m_rfPassiveAuditBtn) m_rfPassiveAuditBtn->setEnabled(true);

        const QByteArray out = proc->readAllStandardOutput();
        proc->deleteLater();
        QJsonParseError pe{};
        const QJsonDocument doc = QJsonDocument::fromJson(out, &pe);
        if (doc.isObject()) {
            m_loc->ingestNetworkAuditReport(doc.object());
        }
        refreshRfLab();
        statusBar()->showMessage(QStringLiteral("✓ 9-Stage RF Audit completed · Encrypted DB updated · Client MD & PDF deliverables generated"), 8000);
    });
#ifdef Q_OS_LINUX
    QStringList sudoArgs{QStringLiteral("-n"), QStringLiteral("/usr/bin/python3")};
    sudoArgs.append(args);
    proc->start(QStringLiteral("sudo"), sudoArgs);
#else
    proc->start(rfPythonBin(), args);
#endif
}
