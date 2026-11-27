#include "webdashboard.h"

namespace WebDashboard {

QByteArray html()
{
    return QByteArrayLiteral(R"html(<!DOCTYPE html>
<html lang="en">
<head>
  <meta charset="UTF-8">
  <meta name="viewport" content="width=device-width, initial-scale=1.0">
  <title>BeaconFix · ALPR & Surveillance Radar</title>
  <link rel="icon" type="image/png" sizes="32x32" href="/favicon.ico">
  <link rel="apple-touch-icon" href="/api/v1/icon/medium">
  <link rel="stylesheet" href="https://unpkg.com/leaflet@1.9.4/dist/leaflet.css" integrity="sha256-p4NxAoJBhIIN+hmNHrzRCf9tD/miZyoHS5obTRR9BMY=" crossorigin=""/>
  <script src="https://unpkg.com/leaflet@1.9.4/dist/leaflet.js" integrity="sha256-20nQCchB9co0qIjJZRGuk2/Z9VM+kNiyxNV1lvTlZBo=" crossorigin=""></script>
  <style>
    :root {
      --bg: #090d16;
      --card-bg: #131c2e;
      --card-border: #1e293b;
      --text: #f1f5f9;
      --text-muted: #94a3b8;
      --accent: #38bdf8;
      --accent-glow: rgba(56, 189, 248, 0.25);
      --danger: #ef4444;
      --danger-glow: rgba(239, 68, 68, 0.35);
      --warning: #f59e0b;
      --success: #10b981;
      --success-glow: rgba(16, 185, 129, 0.25);
      --surface: #1e293b;
    }
    * { box-sizing: border-box; margin: 0; padding: 0; }
    body {
      background: var(--bg);
      color: var(--text);
      font-family: -apple-system, BlinkMacSystemFont, "Geist", "Plus Jakarta Sans", "Segoe UI", sans-serif;
      min-height: 100vh;
      min-height: 100dvh;
      display: flex;
      flex-direction: column;
      -webkit-font-smoothing: antialiased;
      text-rendering: optimizeLegibility;
    }
    code, pre, .stat-value, .badge, td {
      font-variant-numeric: tabular-nums;
    }
    h1, h2, h3, h4 {
      text-wrap: balance;
    }
    p {
      text-wrap: pretty;
    }
    header {
      background: rgba(15, 23, 42, 0.88);
      backdrop-filter: blur(16px);
      -webkit-backdrop-filter: blur(16px);
      border-bottom: 1px solid rgba(255, 255, 255, 0.08);
      box-shadow: inset 0 -1px 0 rgba(56, 189, 248, 0.12), 0 8px 24px -6px rgba(0, 0, 0, 0.45);
      padding: 12px 24px;
      display: flex;
      align-items: center;
      justify-content: space-between;
      position: sticky;
      top: 0;
      z-index: 1000;
    }
    .brand {
      display: flex;
      align-items: center;
      gap: 12px;
    }
    .brand-icon {
      width: 32px;
      height: 32px;
      background: #0284c7;
      border-radius: 8px;
      display: flex;
      align-items: center;
      justify-content: center;
      box-shadow: inset 0 1px 0 rgba(255, 255, 255, 0.25);
    }
    .brand-icon svg { width: 20px; height: 20px; fill: white; }
    .brand h1 { font-size: 1.15rem; font-weight: 700; letter-spacing: -0.02em; }
    .brand span { font-size: 0.75rem; color: var(--accent); background: rgba(56,189,248,0.12); border: 1px solid rgba(56,189,248,0.28); padding: 2px 8px; border-radius: 9999px; margin-left: 8px; font-weight: 600; font-variant-numeric: tabular-nums; }
    .nav-tabs {
      display: flex;
      gap: 6px;
      background: rgba(9, 13, 22, 0.75);
      padding: 4px;
      border-radius: 11px;
      border: 1px solid rgba(255, 255, 255, 0.08);
      box-shadow: inset 0 1px 0 rgba(255, 255, 255, 0.05);
    }
    .nav-btn {
      background: transparent;
      border: 1px solid transparent;
      color: var(--text-muted);
      padding: 7px 15px;
      border-radius: 8px;
      font-size: 0.84rem;
      font-weight: 600;
      cursor: pointer;
      transition: transform 150ms cubic-bezier(0.16, 1, 0.3, 1), background-color 150ms ease, color 150ms ease, border-color 150ms ease;
      display: flex;
      align-items: center;
      gap: 6px;
    }
    .nav-btn.active {
      background: var(--surface);
      color: var(--text);
      border-color: rgba(56, 189, 248, 0.32);
      box-shadow: inset 0 1px 0 rgba(255, 255, 255, 0.1), 0 2px 8px rgba(0,0,0,0.35);
    }
    .nav-btn:hover:not(.active) { color: var(--text); background: rgba(255,255,255,0.05); }
    .nav-btn:active, .btn:active, .rf-subbtn:active { transform: scale(0.98); }
    .nav-btn:focus-visible, .btn:focus-visible, .rf-subbtn:focus-visible, select:focus-visible, input:focus-visible {
      outline: 2px solid var(--accent);
      outline-offset: 2px;
    }
    .header-actions {
      display: flex;
      align-items: center;
      gap: 10px;
    }
    .btn {
      background: var(--surface);
      color: var(--text);
      border: 1px solid rgba(255, 255, 255, 0.1);
      box-shadow: inset 0 1px 0 rgba(255, 255, 255, 0.08);
      padding: 7px 14px;
      border-radius: 8px;
      font-size: 0.82rem;
      font-weight: 600;
      cursor: pointer;
      transition: transform 150ms cubic-bezier(0.16, 1, 0.3, 1), background-color 150ms ease, border-color 150ms ease;
      display: inline-flex;
      align-items: center;
      gap: 6px;
    }
    .btn:hover { background: #273549; border-color: #38bdf8; }
    .btn:disabled { opacity: 0.6; cursor: not-allowed; transform: none; }
    .btn-primary { background: #0284c7; border-color: #38bdf8; color: white; box-shadow: inset 0 1px 0 rgba(255, 255, 255, 0.22); }
    .btn-primary:hover { background: #0369a1; }
    .btn-danger { background: #dc2626; border-color: #f87171; color: white; }
    .btn-danger:hover { background: #b91c1c; }
    .badge {
      display: inline-flex;
      align-items: center;
      gap: 4px;
      padding: 3px 8px;
      border-radius: 6px;
      font-size: 0.75rem;
      font-weight: 600;
    }
    .badge-danger { background: rgba(239, 68, 68, 0.18); color: #fca5a5; border: 1px solid rgba(239, 68, 68, 0.35); }
    .badge-success { background: rgba(16, 185, 129, 0.18); color: #6ee7b7; border: 1px solid rgba(16, 185, 129, 0.35); }
    .badge-accent { background: rgba(56, 189, 248, 0.18); color: #7dd3fc; border: 1px solid rgba(56, 189, 248, 0.35); }
    .badge-warning { background: rgba(245, 158, 11, 0.18); color: #fcd34d; border: 1px solid rgba(245, 158, 11, 0.35); }

    /* Alert Banner */
    #alertBanner {
      display: none;
      background: #b91c1c;
      border-bottom: 1px solid rgba(255, 255, 255, 0.2);
      color: white;
      padding: 10px 24px;
      font-size: 0.9rem;
      font-weight: 600;
      align-items: center;
      justify-content: space-between;
      animation: slideDown 0.2s cubic-bezier(0.16, 1, 0.3, 1);
    }
    @keyframes slideDown { from { transform: translateY(-100%); opacity: 0; } to { transform: translateY(0); opacity: 1; } }

    /* Stat Cards — Double-Bezel Refraction */
    .stats-grid {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(200px, 1fr));
      gap: 14px;
      padding: 18px 24px 8px 24px;
    }
    .stat-card {
      background: var(--card-bg);
      border: 1px solid rgba(255, 255, 255, 0.08);
      box-shadow: inset 0 1px 0 rgba(255, 255, 255, 0.07), 0 10px 24px -8px rgba(0, 0, 0, 0.4);
      border-radius: 12px;
      padding: 14px 18px;
      display: flex;
      flex-direction: column;
      gap: 4px;
      position: relative;
      overflow: hidden;
      transition: transform 150ms cubic-bezier(0.16, 1, 0.3, 1), border-color 150ms ease;
    }
    .stat-card:hover { border-color: rgba(56, 189, 248, 0.35); }
    .stat-card::before {
      content: "";
      position: absolute;
      top: 0; left: 0; right: 0; height: 2px;
      background: var(--card-border);
    }
    .stat-card.alert::before { background: var(--danger); }
    .stat-card.active-plate::before { background: var(--accent); }
    .stat-card.success::before { background: var(--success); }
    .stat-label { font-size: 0.75rem; text-transform: uppercase; letter-spacing: 0.05em; color: var(--text-muted); font-weight: 700; }
    .stat-value { font-size: 1.6rem; font-weight: 800; color: var(--text); font-variant-numeric: tabular-nums; }
    .stat-sub { font-size: 0.75rem; color: var(--text-muted); font-variant-numeric: tabular-nums; }

    /* Content Area */
    main { flex: 1; padding: 16px 24px 24px 24px; display: flex; flex-direction: column; gap: 16px; }
    .tab-content { display: none; flex-direction: column; gap: 16px; flex: 1; }
    .tab-content.active { display: flex; }

    /* Map Tab */
    #mapContainer {
      position: relative;
      height: 600px;
      border-radius: 14px;
      overflow: hidden;
      border: 1px solid rgba(255, 255, 255, 0.09);
      box-shadow: inset 0 1px 0 rgba(255, 255, 255, 0.08), 0 14px 32px -10px rgba(0,0,0,0.5);
    }
    #map { width: 100%; height: 100%; }
    .map-overlay-card {
      position: absolute;
      top: 16px;
      right: 16px;
      z-index: 800;
      background: rgba(15, 23, 42, 0.92);
      backdrop-filter: blur(12px);
      border: 1px solid rgba(255, 255, 255, 0.1);
      box-shadow: inset 0 1px 0 rgba(255, 255, 255, 0.08), 0 8px 24px rgba(0,0,0,0.5);
      border-radius: 12px;
      padding: 14px;
      max-width: 320px;
      font-size: 0.82rem;
    }
    .map-legend { display: flex; flex-direction: column; gap: 8px; margin-top: 8px; }
    .legend-item { display: flex; align-items: center; gap: 8px; }
    .legend-dot { width: 12px; height: 12px; border-radius: 50%; }

    /* Tables & Double-Bezel Containers */
    .table-container {
      background: var(--card-bg);
      border: 1px solid rgba(255, 255, 255, 0.08);
      border-radius: 12px;
      overflow: hidden;
      box-shadow: inset 0 1px 0 rgba(255, 255, 255, 0.06), 0 10px 26px -8px rgba(0,0,0,0.38);
    }
    .table-header {
      padding: 14px 18px;
      border-bottom: 1px solid var(--card-border);
      display: flex;
      justify-content: space-between;
      align-items: center;
    }
    .table-header h2 { font-size: 1.05rem; font-weight: 700; }
    table { width: 100%; border-collapse: collapse; text-align: left; font-size: 0.85rem; }
    th {
      background: rgba(15, 23, 42, 0.7);
      color: var(--text-muted);
      font-weight: 600;
      padding: 10px 16px;
      border-bottom: 1px solid var(--card-border);
    }
    td { padding: 12px 16px; border-bottom: 1px solid rgba(30, 41, 59, 0.6); }
    tr:last-child td { border-bottom: none; }
    tr:hover td { background: rgba(255, 255, 255, 0.025); }

    /* RF Lab Redesign & Smooth Scroll Containers */
    .rf-subnav {
      display: flex;
      gap: 6px;
      flex-wrap: wrap;
      background: rgba(9, 13, 22, 0.82);
      border: 1px solid rgba(255, 255, 255, 0.08);
      box-shadow: inset 0 1px 0 rgba(255, 255, 255, 0.05);
      padding: 5px;
      border-radius: 11px;
    }
    .rf-subbtn {
      background: transparent;
      border: 1px solid transparent;
      color: var(--text-muted);
      padding: 7px 14px;
      border-radius: 8px;
      font-size: 0.8rem;
      font-weight: 700;
      cursor: pointer;
      transition: transform 150ms cubic-bezier(0.16, 1, 0.3, 1), background-color 150ms ease, color 150ms ease, border-color 150ms ease;
    }
    .rf-subbtn.active {
      background: rgba(56, 189, 248, 0.16);
      color: #7dd3fc;
      border-color: rgba(56, 189, 248, 0.42);
      box-shadow: inset 0 1px 0 rgba(255, 255, 255, 0.08);
    }
    .rf-subbtn:hover:not(.active) { color: var(--text); background: rgba(255,255,255,0.05); }
    @media (prefers-reduced-motion: reduce) {
      *, *::before, *::after {
        animation-duration: 0.01ms !important;
        animation-iteration-count: 1 !important;
        transition-duration: 0.01ms !important;
      }
    }
    .rf-scroll-box {
      max-height: calc(100dvh - 250px);
      min-height: 440px;
      overflow-y: auto;
      padding-right: 6px;
      scrollbar-width: thin;
      scrollbar-color: #334155 #090d16;
    }
    .rf-table-scroll {
      max-height: 480px;
      overflow-y: auto;
      scrollbar-width: thin;
      scrollbar-color: #334155 #090d16;
    }
    .rf-table-scroll thead th {
      position: sticky;
      top: 0;
      z-index: 5;
      background: #0f172a;
    }
    details.rf-details {
      background: rgba(9, 13, 22, 0.75);
      border: 1px solid var(--card-border);
      border-radius: 8px;
      overflow: hidden;
    }
    details.rf-details > summary {
      padding: 7px 12px;
      font-size: 0.76rem;
      font-weight: 700;
      color: #cbd5e1;
      cursor: pointer;
      user-select: none;
      display: flex;
      justify-content: space-between;
      align-items: center;
      background: rgba(15, 23, 42, 0.65);
    }
    details.rf-details > summary:hover { color: #38bdf8; }
    details.rf-details[open] > summary { border-bottom: 1px solid var(--card-border); }

    /* Plates Grid */
    .plates-grid {
      display: grid;
      grid-template-columns: repeat(auto-fill, minmax(320px, 1fr));
      gap: 16px;
    }
    .plate-card {
      background: var(--card-bg);
      border: 1px solid var(--card-border);
      border-radius: 12px;
      padding: 18px;
      display: flex;
      flex-direction: column;
      gap: 12px;
      position: relative;
    }
    .plate-card.active {
      border-color: #0284c7;
      box-shadow: 0 0 20px rgba(2, 132, 199, 0.2);
    }
    .plate-card-header {
      display: flex;
      justify-content: space-between;
      align-items: center;
    }
    .plate-emblem {
      background: #1e293b;
      border: 2px solid #cbd5e1;
      color: #0f172a;
      border-radius: 6px;
      padding: 6px 14px;
      display: inline-flex;
      flex-direction: column;
      align-items: center;
      font-weight: 800;
      letter-spacing: 0.08em;
      box-shadow: 0 3px 6px rgba(0,0,0,0.3);
      position: relative;
      background: linear-gradient(180deg, #f8fafc, #e2e8f0);
    }
    .plate-state { font-size: 0.65rem; color: #475569; text-transform: uppercase; margin-bottom: -2px; }
    .plate-number { font-size: 1.25rem; font-family: monospace; font-weight: 900; }
    .vehicle-details { font-size: 0.85rem; color: var(--text-muted); display: flex; flex-direction: column; gap: 4px; }
    .vehicle-title { font-size: 1rem; font-weight: 700; color: var(--text); }
    .plate-actions { display: flex; gap: 8px; margin-top: auto; padding-top: 8px; border-top: 1px solid var(--card-border); }

    /* Modal */
    .modal-overlay {
      display: none;
      position: fixed;
      top: 0; left: 0; right: 0; bottom: 0;
      background: rgba(0, 0, 0, 0.7);
      backdrop-filter: blur(5px);
      z-index: 2000;
      align-items: center;
      justify-content: center;
    }
    .modal-card {
      background: var(--card-bg);
      border: 1px solid var(--card-border);
      border-radius: 12px;
      width: 100%;
      max-width: 480px;
      padding: 24px;
      box-shadow: 0 12px 32px rgba(0,0,0,0.6);
      display: flex;
      flex-direction: column;
      gap: 16px;
    }
    .form-group { display: flex; flex-direction: column; gap: 6px; }
    .form-group label { font-size: 0.8rem; font-weight: 600; color: var(--text-muted); }
    .form-group input, .form-group textarea, .form-group select {
      background: #0f172a;
      border: 1px solid var(--card-border);
      color: var(--text);
      padding: 9px 12px;
      border-radius: 7px;
      font-size: 0.88rem;
    }
    .form-group input:focus, .form-group textarea:focus {
      outline: none;
      border-color: var(--accent);
      box-shadow: 0 0 0 2px var(--accent-glow);
    }
    .form-row { display: grid; grid-template-columns: 1fr 1fr; gap: 12px; }

    /* Custom Leaflet Marker Styling */
    .cam-pin {
      width: 24px;
      height: 24px;
      border-radius: 50%;
      background: #0284c7;
      border: 2px solid white;
      box-shadow: 0 0 10px rgba(0,0,0,0.6);
      display: flex;
      align-items: center;
      justify-content: center;
      color: white;
      font-size: 10px;
      font-weight: bold;
    }
    .cam-pin.passed {
      background: #dc2626;
      border-color: #fca5a5;
      box-shadow: 0 0 14px rgba(220, 38, 38, 0.8);
      animation: pulseAlert 2s infinite;
    }
    @keyframes pulseAlert {
      0% { box-shadow: 0 0 0 0 rgba(220, 38, 38, 0.7); }
      70% { box-shadow: 0 0 0 12px rgba(220, 38, 38, 0); }
      100% { box-shadow: 0 0 0 0 rgba(220, 38, 38, 0); }
    }
    .user-pin {
      width: 16px;
      height: 16px;
      border-radius: 50%;
      background: #38bdf8;
      border: 2px solid white;
      box-shadow: 0 0 12px #38bdf8;
    }
    /* ── RF Lab live audit animations ─────────────────────────────── */
    @keyframes bfxRadarSweep { from { transform: rotate(0deg); } to { transform: rotate(360deg); } }
    @keyframes bfxBlipPulse { 0% { opacity: 0.25; r: 3; } 50% { opacity: 1; r: 6; } 100% { opacity: 0.25; r: 3; } }
    @keyframes bfxScanline { 0% { top: -10%; opacity: 0; } 12% { opacity: 0.9; } 100% { top: 110%; opacity: 0; } }
    @keyframes bfxStagePulse { 0%,100% { box-shadow: 0 0 6px rgba(245,158,11,0.25); } 50% { box-shadow: 0 0 18px rgba(245,158,11,0.75); } }
    @keyframes bfxShimmer { 0% { background-position: -200% 0; } 100% { background-position: 200% 0; } }
    .bfx-radar-sweep { transform-origin: 110px 110px; animation: bfxRadarSweep 3.2s linear infinite; }
    .bfx-blip { animation: bfxBlipPulse 2.4s ease-in-out infinite; }
    .bfx-scanline { position: absolute; left: 0; right: 0; height: 34%; pointer-events: none;
      background: linear-gradient(180deg, transparent, rgba(56,189,248,0.14), rgba(56,189,248,0.32), transparent);
      animation: bfxScanline 2.8s linear infinite; }
    .bfx-stage-active { animation: bfxStagePulse 1.1s ease-in-out infinite; }
    .bfx-shimmer { background: linear-gradient(90deg, rgba(255,255,255,0.04) 25%, rgba(56,189,248,0.18) 50%, rgba(255,255,255,0.04) 75%);
      background-size: 200% 100%; animation: bfxShimmer 2.4s linear infinite; }
  </style>
</head>
<body>

  <!-- Top Real-time Alert Banner -->
  <div id="alertBanner">
    <div style="display:flex; align-items:center; gap:10px;">
      <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.5"><circle cx="12" cy="12" r="10"/><line x1="12" y1="8" x2="12" y2="12"/><line x1="12" y1="16" x2="12.01" y2="16"/></svg>
      <span id="alertBannerText">Camera Encounter Detected</span>
    </div>
    <button class="btn" style="padding:4px 10px; font-size:0.75rem; background:rgba(0,0,0,0.3);" onclick="dismissAlert()">Dismiss</button>
  </div>

  <header>
    <div class="brand">
      <img src="/api/v1/icon/medium" alt="BeaconFix" style="width:38px; height:38px; border-radius:50%; box-shadow:0 0 12px rgba(56,189,248,0.5); object-fit:contain; flex-shrink:0;">
      <div>
        <h1>BeaconFix · ALPR Intelligence</h1>
      </div>
      <span>v3.9</span>
    </div>

    <nav class="nav-tabs">
      <button class="nav-btn active" onclick="switchTab('mapTab', this)">
        <svg width="15" height="15" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2"><polygon points="1 6 1 22 8 18 16 22 23 18 23 2 16 6 8 2 1 6"/><line x1="8" y1="2" x2="8" y2="18"/><line x1="16" y1="6" x2="16" y2="22"/></svg>
        Map
      </button>
      <button class="nav-btn" onclick="switchTab('testNetsTab', this); fetchTestNetworks();">
        <svg width="15" height="15" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2"><path d="M12 22s8-4 8-10V5l-8-3-8 3v7c0 6 8 10 8 10z"/></svg>
        🛡️ RF Security Lab
      </button>
      <button class="nav-btn" onclick="switchTab('platesTab', this)">
        <svg width="15" height="15" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2"><rect x="2" y="5" width="20" height="14" rx="2"/><line x1="2" y1="10" x2="22" y2="10"/></svg>
        Vehicles &amp; Plates
      </button>
      <button class="nav-btn" onclick="switchTab('encountersTab', this)">
        <svg width="15" height="15" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2"><circle cx="12" cy="12" r="10"/><polyline points="12 6 12 12 14 14"/></svg>
        Pass Encounters
      </button>
      <button class="nav-btn" onclick="switchTab('auditsTab', this)">
        <svg width="15" height="15" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2"><path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z"/><polyline points="14 2 14 8 20 8"/><line x1="16" y1="13" x2="8" y2="13"/><line x1="16" y1="17" x2="8" y2="17"/></svg>
        Plate Events
      </button>
      <button class="nav-btn" onclick="switchTab('telegramTab', this)">
        <svg width="15" height="15" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2"><line x1="22" y1="2" x2="11" y2="13"/><polygon points="22 2 15 22 11 13 2 9 22 2"/></svg>
        Telegram
      </button>
      <button class="nav-btn" onclick="switchTab('nodesTab', this); loadEspPorts();">
        <svg width="15" height="15" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2"><path d="M5 12.55a11 11 0 0 1 14.08 0"/><path d="M1.42 9a16 16 0 0 1 21.16 0"/><path d="M8.53 16.11a6 6 0 0 1 6.95 0"/><line x1="12" y1="20" x2="12.01" y2="20"/></svg>
        ESP32 Nodes
      </button>
    </nav>

    <div class="header-actions">
      <button class="btn" id="audioToggleBtn" onclick="toggleAudio()">
        <span id="audioIcon">🔊</span> Audio: ON
      </button>
      <button class="btn" id="syncUsBtn" onclick="triggerSyncUs()" title="Download and synchronize all accessible Flock and ALPR cameras across the entire United States">
        <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2"><path d="M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4"/><polyline points="7 10 12 15 17 10"/><line x1="12" y1="15" x2="12" y2="3"/></svg>
        <span id="syncUsBtnText">Sync Nationwide (US)</span>
      </button>
      <button class="btn" onclick="triggerRecalculate()" title="Recompute passes using your stored route points">
        <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2"><polyline points="23 4 23 10 17 10"/><polyline points="1 20 1 14 7 14"/><path d="M3.51 9a9 9 0 0 1 14.85-3.36L23 10M1 14l4.64 4.36A9 9 0 0 0 20.49 15"/></svg>
        Recalculate Passes
      </button>
      <button class="btn btn-primary" onclick="triggerCrossref()" title="Cross-reference with open ALPR and transparency databases">
        <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2"><circle cx="11" cy="11" r="8"/><line x1="21" y1="21" x2="16.65" y2="16.65"/></svg>
        Cross-Ref Open DB
      </button>
    </div>
  </header>

  <!-- Summary Stats Bar -->
  <section class="stats-grid">
    <div class="stat-card alert">
      <span class="stat-label">Cameras Passed</span>
      <span class="stat-value" id="statPassedCams">0</span>
      <span class="stat-sub" id="statPassedSub">Unique ALPRs encountered</span>
    </div>
    <div class="stat-card">
      <span class="stat-label">Total Passes Logged</span>
      <span class="stat-value" id="statTotalEncounters">0</span>
      <span class="stat-sub">Recorded drive-by passes</span>
    </div>
    <div class="stat-card active-plate">
      <span class="stat-label">Active Vehicle</span>
      <span class="stat-value" style="font-size:1.3rem; font-family:monospace;" id="statActivePlate">—</span>
      <span class="stat-sub" id="statActiveVehicle">no plate registered</span>
    </div>
    <div class="stat-card">
      <span class="stat-label">Public Cameras Tracked</span>
      <span class="stat-value" id="statTotalCams">0</span>
      <span class="stat-sub" id="statVettedCams">0 vetted cameras</span>
    </div>
    <div class="stat-card success" style="cursor:pointer;" onclick="document.querySelector('[onclick*=&quot;testNetsTab&quot;]').click();">
      <span class="stat-label">Test Networks Posture</span>
      <span class="stat-value" id="statTestNets">—</span>
      <span class="stat-sub" id="statTestNetsSub">4 Clean-Room RF Radios</span>
    </div>
  </section>

  <main>
    <!-- Tab 1: Interactive Map -->
    <div id="mapTab" class="tab-content active">
      <div id="mapContainer">
        <div id="map"></div>
        <div class="map-overlay-card">
          <h3 style="font-size:0.95rem; font-weight:700; margin-bottom:4px;">Surveillance Camera Map</h3>
          <p style="color:var(--text-muted); font-size:0.75rem;">Showing ALPR cameras, capture zones, and your real-time vehicle route.</p>
          <div class="map-legend">
            <div class="legend-item">
              <div class="legend-dot" style="background:#dc2626; box-shadow:0 0 8px #dc2626;"></div>
              <span><strong>Encountered ALPR</strong> (Pass Count &gt; 0)</span>
            </div>
            <div class="legend-item">
              <div class="legend-dot" style="background:#0284c7;"></div>
              <span>Open Database / DeFlock Camera</span>
            </div>
            <div class="legend-item">
              <div class="legend-dot" style="background:#38bdf8; box-shadow:0 0 8px #38bdf8;"></div>
              <span>Current GPS Location</span>
            </div>
          </div>
        </div>
      </div>
    </div>

    <!-- Tab 2: Vehicle & License Plate Management -->
    <div id="platesTab" class="tab-content">
      <div style="display:flex; justify-content:space-between; align-items:center;">
        <div>
          <h2 style="font-size:1.15rem; font-weight:700;">Registered Vehicles & License Plates</h2>
          <p style="font-size:0.8rem; color:var(--text-muted); margin-top:2px;">
            Manage the license plates cross-referenced against public camera sightings and route passes.
          </p>
        </div>
        <button class="btn btn-primary" onclick="openAddPlateModal()">
          <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.5"><line x1="12" y1="5" x2="12" y2="19"/><line x1="5" y1="12" x2="19" y2="12"/></svg>
          Add License Plate
        </button>
      </div>

      <div class="plates-grid" id="platesGrid">
        <!-- Rendered dynamically -->
      </div>
    </div>

    <!-- Tab 3: ALPR Pass Encounters -->
    <div id="encountersTab" class="tab-content">
      <div class="table-container">
        <div class="table-header">
          <div>
            <h2>Camera Pass Encounters</h2>
            <p style="font-size:0.78rem; color:var(--text-muted); margin-top:2px;">
              Every logged drive-by pass within camera capture proximity (65 m threshold).
            </p>
          </div>
          <button class="btn" onclick="fetchEncounters()">
            <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2"><polyline points="23 4 23 10 17 10"/><polyline points="1 20 1 14 7 14"/><path d="M3.51 9a9 9 0 0 1 14.85-3.36L23 10M1 14l4.64 4.36A9 9 0 0 0 20.49 15"/></svg>
            Refresh
          </button>
        </div>
        <table>
          <thead>
            <tr>
              <th>Time</th>
              <th>Camera Operator & Model</th>
              <th>Pass Number</th>
              <th>Distance</th>
              <th>Plate & Vehicle</th>
              <th>Coordinates</th>
            </tr>
          </thead>
          <tbody id="encountersTableBody">
            <tr><td colspan="6" style="text-align:center; color:var(--text-muted);">Loading encounters...</td></tr>
          </tbody>
        </table>
      </div>
    </div>

    <!-- Tab 4: Plate events (docs/SIGHTINGS.md): ALPR passes and plate searches -->
    <div id="auditsTab" class="tab-content">
      <div class="table-container">
        <div class="table-header">
          <div>
            <h2>Plate events</h2>
            <p style="font-size:0.78rem; color:var(--text-muted); margin-top:2px;">
              Camera passes from your own route (near an ALPR your plate was likely read; traffic cameras do not read plates) and
              searches for your plate in Flock audit logs released through public-records requests (via HaveIBeenFlocked).
            </p>
          </div>
          <div style="display:flex; gap:8px;">
            <button class="btn btn-primary" onclick="triggerCrossref()">Check audit logs now</button>
            <button class="btn" onclick="fetchAudits()">Refresh</button>
          </div>
        </div>
        <table>
          <thead>
            <tr>
              <th>Time</th>
              <th>Kind</th>
              <th>Plate</th>
              <th>Camera / agency</th>
              <th>Confidence</th>
              <th>What it means</th>
            </tr>
          </thead>
          <tbody id="auditsTableBody">
            <tr><td colspan="6" style="text-align:center; color:var(--text-muted);">Loading plate events...</td></tr>
          </tbody>
        </table>
      </div>
    </div>

    <!-- Tab 5: Telegram bot (own token, paired by a one-time code) -->
    <div id="telegramTab" class="tab-content">
      <div class="table-container">
        <div class="table-header">
          <div>
            <h2>Telegram Alerts</h2>
            <p style="font-size:0.78rem; color:var(--text-muted); margin-top:2px;">
              Camera-pass alerts and /status on your own bot. Create one with @BotFather, paste its token, then pair your chat.
            </p>
          </div>
          <button class="btn" onclick="fetchTelegram()">Refresh</button>
        </div>
        <div style="padding:16px 18px; display:flex; flex-direction:column; gap:14px; font-size:0.85rem;">
          <div><strong>Status:</strong> <span id="tgStatus">Loading...</span></div>
          <div id="tgPair" style="display:none; background:rgba(56,189,248,0.08); border:1px solid var(--card-border); border-radius:8px; padding:10px 12px;">
            Pair your chat: send <code id="tgPairCmd" style="font-size:0.95rem; font-weight:700;"></code> to
            <a id="tgPairLink" target="_blank" rel="noopener" style="color:#38bdf8;">your bot</a> from your Telegram account.
            Messages from any other chat are ignored.
          </div>
          <form onsubmit="saveTelegramToken(event)" style="display:flex; gap:10px; align-items:flex-end; flex-wrap:wrap;">
            <div class="form-group" style="flex:1; min-width:240px;">
              <label>Bot token</label>
              <input type="password" id="tgToken" autocomplete="off" placeholder="123456:ABC... (leave empty to switch the bot off)">
            </div>
            <button type="submit" class="btn btn-primary">Save Token</button>
            <button type="button" class="btn btn-danger" id="tgUnpairBtn" style="display:none;" onclick="unpairTelegram()">Unpair Chat</button>
          </form>
        </div>
      </div>
    </div>

    <!-- ESP32 Nodes Tab -->
    <div id="nodesTab" class="tab-content" style="padding: 20px; max-width: 1000px; margin: 0 auto; width: 100%;">
      <div style="display:flex; justify-content:space-between; align-items:center; margin-bottom: 20px; flex-wrap:wrap; gap:12px;">
        <div>
          <h2 style="font-size:1.4rem; font-weight:700;">ESP32 Sniffer & Monitor Nodes</h2>
          <p style="font-size:0.85rem; color:var(--text-muted); margin-top:4px;">Manage wireless promiscuous monitor nodes, 3.7V vape battery telemetry, and network flashing.</p>
        </div>
        <button class="btn btn-primary" onclick="flashEspNode()" id="btnFlashEsp" style="display:flex; align-items:center; gap:8px;">
          ⚡ Flash Connected ESP32
        </button>
      </div>

      <div style="display:grid; grid-template-columns: repeat(auto-fit, minmax(300px, 1fr)); gap: 16px; margin-bottom: 24px;">
        <div class="card" style="padding:16px;">
          <h3 style="font-size:1rem; font-weight:600; margin-bottom:12px; color:var(--accent);">Connected Serial Ports</h3>
          <div id="espPortsList" style="font-family:monospace; font-size:0.85rem; color:var(--text-muted);">Scanning ports...</div>
          <button class="btn" style="margin-top:12px; font-size:0.8rem; padding:4px 10px;" onclick="loadEspPorts()">🔄 Refresh Ports</button>
        </div>
        <div class="card" style="padding:16px;">
          <h3 style="font-size:1rem; font-weight:600; margin-bottom:12px; color:var(--success);">Telemetry & Auto-Naming</h3>
          <p style="font-size:0.85rem; color:var(--text-muted); line-height:1.6;">
            • <b>Reddit-Style Name:</b> e.g. <code>SwiftFalconRanger4821</code> (auto-seeded from MAC, customizable in NVS)<br>
            • <b>Wi-Fi SoftAP:</b> SSID matches Node Name @ <code>192.168.4.1</code><br>
            • <b>Web OTA & Config:</b> <a href="http://192.168.4.1/" target="_blank" style="color:var(--accent);">http://192.168.4.1/</a><br>
            • <b>UDP Broadcast:</b> Port <code>47824</code> | <b>BLE NUS:</b> UUID <code>6E400001-...</code><br>
            • <b>Vape Battery:</b> Pin GPIO 35 (2:1 divider, 100kΩ/100kΩ)
          </p>
        </div>
      </div>

      <!-- Node Battery Capacity & Runtime Estimation Card -->
      <div class="card" style="padding:18px; margin-bottom:24px;">
        <div style="display:flex; justify-content:space-between; align-items:center; margin-bottom:12px; flex-wrap:wrap; gap:10px;">
          <div>
            <h3 style="font-size:1.1rem; font-weight:700; color:var(--success);">🔋 Node Battery Volume & Runtime Estimation</h3>
            <p style="font-size:0.82rem; color:var(--text-muted); margin-top:2px;">
              Configure battery volume (mAh) for each node (e.g. 240 mAh for Heltec V3) to compute accurate runtime estimation and drain telemetry.
            </p>
          </div>
          <button class="btn" onclick="loadNodeBatteries()" style="font-size:0.8rem; padding:4px 10px;">🔄 Refresh Batteries</button>
        </div>
        <div id="nodeBatteriesList" style="display:grid; grid-template-columns:repeat(auto-fit, minmax(280px, 1fr)); gap:12px;">
          <div style="color:var(--text-muted); font-size:0.85rem;">Scanning active nodes...</div>
        </div>
      </div>

      <!-- 3D Nameplate Generator & Node Minting Card (NAMEPLATE_SPEC.md) -->
      <div class="card" style="padding:18px; margin-bottom:24px;">
        <div style="display:flex; justify-content:space-between; align-items:center; margin-bottom:12px; flex-wrap:wrap; gap:10px;">
          <div>
            <h3 style="font-size:1.1rem; font-weight:700; color:var(--accent);">🏷 3D Nameplate Generator & Node Minting (NAMEPLATE_SPEC.md)</h3>
            <p style="font-size:0.82rem; color:var(--text-muted); margin-top:2px;">
              Generate slide-and-clip 3D-printable nameplate STLs for Heltec V3 and ESP32 enclosure retention rails.
            </p>
          </div>
          <button class="btn btn-primary" onclick="mintNewNodeWeb()" style="display:flex; align-items:center; gap:6px;">
            ✨ Mint New Node & 3D STL
          </button>
        </div>

        <div style="background:#090d16; border:1px solid var(--card-border); border-radius:8px; padding:14px; margin-bottom:16px;">
          <div style="display:grid; grid-template-columns:repeat(auto-fit, minmax(180px, 1fr)); gap:12px; align-items:end;">
            <div>
              <label style="display:block; font-size:0.75rem; color:var(--text-muted); margin-bottom:4px;">Node / Plate Text</label>
              <input type="text" id="nameplateInputName" placeholder="e.g. CosmicFalconMaster9463" style="width:100%; padding:8px 12px; background:var(--surface); border:1px solid var(--card-border); border-radius:6px; color:#fff; font-family:monospace; font-size:0.85rem;">
            </div>
            <div>
              <label style="display:block; font-size:0.75rem; color:var(--text-muted); margin-bottom:4px;">Rail Width / Units</label>
              <select id="nameplateInputUnits" style="width:100%; padding:8px 12px; background:var(--surface); border:1px solid var(--card-border); border-radius:6px; color:#fff; font-size:0.85rem;">
                <option value="4" selected>4U (31.7 mm) — Full Span</option>
                <option value="3">3U (23.7 mm) — 3-Unit Tile</option>
                <option value="2">2U (15.7 mm) — 2-Unit Tile</option>
                <option value="1">1U (7.7 mm) — 1-Unit Tile</option>
              </select>
            </div>
            <div>
              <label style="display:block; font-size:0.75rem; color:var(--text-muted); margin-bottom:4px;">Text Style</label>
              <select id="nameplateInputMode" style="width:100%; padding:8px 12px; background:var(--surface); border:1px solid var(--card-border); border-radius:6px; color:#fff; font-size:0.85rem;">
                <option value="false" selected>Full Name (Debossed)</option>
                <option value="true">Short Callsign (e.g. CF94)</option>
              </select>
            </div>
            <div>
              <button class="btn" onclick="generateNameplateWeb()" style="width:100%; padding:8px 14px; display:flex; align-items:center; justify-content:center; gap:6px;">
                🖨 Generate Nameplate STL
              </button>
            </div>
          </div>
          <div id="nameplateResult" style="display:none; margin-top:12px; padding:10px 14px; background:rgba(56,189,248,0.1); border:1px solid rgba(56,189,248,0.3); border-radius:6px; font-size:0.82rem;"></div>
        </div>

        <div>
          <div style="display:flex; justify-content:space-between; align-items:center; margin-bottom:8px;">
            <h4 style="font-size:0.9rem; font-weight:600; color:var(--text);">Minted 3D Nameplates Library</h4>
            <button class="btn" style="font-size:0.75rem; padding:3px 8px;" onclick="loadNameplatesWeb()">🔄 Refresh STLs</button>
          </div>
          <div id="nameplatesList" style="display:grid; grid-template-columns:repeat(auto-fill, minmax(280px, 1fr)); gap:10px;">
            <div style="color:var(--text-muted); font-size:0.8rem;">Loading nameplates...</div>
          </div>
        </div>
      </div>

      <!-- Hardware & Wiring Guide Card -->
      <div class="card" style="padding:18px; margin-bottom:24px;">
        <h3 style="font-size:1.1rem; font-weight:700; color:var(--accent); margin-bottom:8px;">📐 Hardware Wiring & Pinout Safety Matrix</h3>
        <p style="font-size:0.82rem; color:var(--text-muted); margin-bottom:14px;">
          Where to wire and <b>where NOT to wire</b> external LEDs and 3.7V vape Li-ion batteries.
        </p>

        <table style="width:100%; border-collapse:collapse; margin-bottom:16px; font-size:0.82rem;">
          <thead>
            <tr style="border-bottom:1px solid var(--card-border); text-align:left; color:var(--text-muted);">
              <th style="padding:8px;">Category</th>
              <th style="padding:8px;">GPIO Pins</th>
              <th style="padding:8px;">Designated Function</th>
              <th style="padding:8px;">Safety Instructions</th>
            </tr>
          </thead>
          <tbody>
            <tr style="border-bottom:1px solid rgba(255,255,255,0.05);">
              <td style="padding:8px; color:var(--success); font-weight:600;">✅ Safe LED Outputs</td>
              <td style="padding:8px; font-family:monospace;">GPIO 2, 4, 16, 17, 18, 19, 21, 22, 23, 25, 26, 27, 32, 33</td>
              <td style="padding:8px;">Single LEDs & 4-Pin RGB (R, G, B)</td>
              <td style="padding:8px;">Always use 220Ω - 330Ω current limiting resistor!</td>
            </tr>
            <tr style="border-bottom:1px solid rgba(255,255,255,0.05);">
              <td style="padding:8px; color:#f59e0b; font-weight:600;">⚡ Input-Only (ADC)</td>
              <td style="padding:8px; font-family:monospace;">GPIO 34, 35, 36 (VP), 39 (VN)</td>
              <td style="padding:8px;">Battery Voltage Monitoring (GPIO 35 default)</td>
              <td style="padding:8px;"><b>Input ONLY!</b> Cannot output high/low for LEDs.</td>
            </tr>
            <tr style="border-bottom:1px solid rgba(255,255,255,0.05);">
              <td style="padding:8px; color:#ef4444; font-weight:600;">❌ Boot Strapping</td>
              <td style="padding:8px; font-family:monospace;">GPIO 0, 12, 15</td>
              <td style="padding:8px;">Internal Boot Control</td>
              <td style="padding:8px;">Do not pull LOW at boot or board enters ROM download mode.</td>
            </tr>
            <tr style="border-bottom:1px solid rgba(255,255,255,0.05);">
              <td style="padding:8px; color:#ef4444; font-weight:600;">❌ USB Serial Port</td>
              <td style="padding:8px; font-family:monospace;">GPIO 1 (TX0), GPIO 3 (RX0)</td>
              <td style="padding:8px;">USB CP2102 Serial Bridge</td>
              <td style="padding:8px;">Wiring LEDs here interferes with flashing & telemetry!</td>
            </tr>
            <tr>
              <td style="padding:8px; color:#ef4444; font-weight:600;">❌ SPI Flash Memory</td>
              <td style="padding:8px; font-family:monospace;">GPIO 6, 7, 8, 9, 10, 11</td>
              <td style="padding:8px;">Internal SPI Flash Bus</td>
              <td style="padding:8px;"><b>NEVER CONNECT!</b> Causes instant board freeze or flash brick.</td>
            </tr>
          </tbody>
        </table>

        <!-- Visual Wiring ASCII Schematics -->
        <div style="display:grid; grid-template-columns:repeat(auto-fit, minmax(280px, 1fr)); gap:12px;">
          <div style="background:#090d16; border:1px dashed var(--card-border); border-radius:8px; padding:12px; font-family:monospace; font-size:0.75rem; color:#38bdf8; overflow-x:auto;">
<b>🔋 3.7V Vape Battery Divider (GPIO 35)</b>
[3.7V Vape Pouch Cell]
  (+) Red Wire   ──> TP4056 B+ ──> OUT+ ──> ESP32 VIN (5V)
  (-) Black Wire ──> TP4056 B- ──> OUT- ──> ESP32 GND

[100kΩ/100kΩ Precision Divider]:
  Vape (+) ──[100kΩ]──┬──> ESP32 GPIO 35
                      │
                  [100kΩ]
                      │
  ESP32 GND ──────────┴─────────────────
          </div>

          <div style="background:#090d16; border:1px dashed var(--card-border); border-radius:8px; padding:12px; font-family:monospace; font-size:0.75rem; color:#38bdf8; overflow-x:auto;">
<b>💡 Single LED (Waterproof Case Satellite)</b>
ESP32 GPIO 4 ──[ 330Ω Resistor ]──> Anode (+) [Long leg]
                                    Cathode (-) [Flat edge]
ESP32 GND    ─────────────────────> Ground

<b>Multi-LED Roles:</b>
• <b>Mirror:</b> Mirrors internal status/heartbeat
• <b>Battery-Only:</b> Full-time battery level gauge
• <b>Sniffer:</b> Wi-Fi probe/beacon strobe
• <b>Tracker:</b> BLE AirTag/Tile alarm
          </div>

          <div style="background:#090d16; border:1px dashed var(--card-border); border-radius:8px; padding:12px; font-family:monospace; font-size:0.75rem; color:#38bdf8; overflow-x:auto;">
<b>🌈 4-Pin RGB LED (Common Cathode / Anode)</b>
[Common Cathode (GND Common)]:
  Pin 1 (Red)   ──[ 330Ω ]──> ESP32 GPIO 18
  Pin 2 (Common)────────────> ESP32 GND
  Pin 3 (Green) ──[ 220Ω ]──> ESP32 GPIO 19
  Pin 4 (Blue)  ──[ 220Ω ]──> ESP32 GPIO 23

[RGB Full-Time Battery Indication]:
  • Full: Solid Green  • Dying: Rapid Red
  • Half: Solid Yellow • Charge: Cyan Breath
  • USB (No Batt): Soft Ice Blue Dual-Tick
          </div>
        </div>
      </div>

      <!-- Battery Diagnostic Troubleshooter Card -->
      <div class="card" style="padding:18px; margin-bottom:24px;">
        <h3 style="font-size:1.1rem; font-weight:700; color:var(--accent); margin-bottom:8px;">🔍 Battery Diagnostics & Troubleshooter</h3>
        <p style="font-size:0.82rem; color:var(--text-muted); margin-bottom:12px;">
          Troubleshoot "Why can't the ESP see my battery?" when wiring recovered 3.7V vape pouch cells.
        </p>
        <div style="background:#090d16; border:1px solid var(--card-border); border-radius:8px; padding:14px; font-size:0.82rem; line-height:1.6;">
          <b style="color:var(--accent);">Diagnosis & Checklist:</b>
          <ol style="margin:8px 0 0 18px; color:var(--text-muted);">
            <li><b style="color:#f8fafc;">Common Ground (GND):</b> The ESP32 GND and TP4056 GND <i>must</i> be physically tied together. If grounds are isolated, the ADC has no voltage reference and floats near 0V.</li>
            <li><b style="color:#f8fafc;">Precision Voltage Divider:</b> Check resistor 1 (100kΩ) between Battery Positive (+) and GPIO 35, and resistor 2 (100kΩ) between GPIO 35 and ESP32 GND.</li>
            <li><b style="color:#f8fafc;">Vape Cell Protection Tripped:</b> Single-cell vape batteries have safety protection chips that disconnect the cell if depleted below ~2.5V. Plug the TP4056 into USB-C for 15 minutes to awaken the cell.</li>
            <li><b style="color:#f8fafc;">USB-Only Operation:</b> If the node is powered via USB 5V without a battery attached, the firmware automatically detects this (< 1.2V), sets <code>batt_state: "no_battery"</code>, and plays a calm dual-tick pattern instead of false dying alarms.</li>
          </ol>
        </div>
      </div>

      <div class="card" style="padding:16px;">
        <div style="display:flex; justify-content:space-between; align-items:center; margin-bottom:10px;">
          <h3 style="font-size:1rem; font-weight:600;">Flashing & Telemetry Console</h3>
          <span id="flashStatusBadge" class="badge" style="display:none; background:var(--surface); padding:2px 8px; border-radius:4px; font-size:0.75rem;"></span>
        </div>
        <pre id="espConsole" style="background:#090d16; border:1px solid var(--card-border); border-radius:8px; padding:12px; font-family:monospace; font-size:0.8rem; color:#38bdf8; max-height:280px; overflow-y:auto; white-space:pre-wrap;">Ready to flash or monitor ESP32 nodes.</pre>
      </div>
    </div>

    <!-- Tab 7: Test Networks & Clean-Room RF Lab -->
    <div id="testNetsTab" class="tab-content" style="max-width:1380px; margin:0 auto; width:100%;">
      <!-- Guided 1-2-3 Command Header & Live Engine Status Pill -->
      <div style="display:flex; flex-direction:column; gap:12px; background:var(--card-bg); border:1px solid rgba(56,189,248,0.38); border-radius:14px; padding:16px 20px; box-shadow:0 8px 28px rgba(0,0,0,0.32);">
        <div style="display:flex; justify-content:space-between; align-items:center; flex-wrap:wrap; gap:12px;">
          <div>
            <div style="display:flex; align-items:center; gap:10px; flex-wrap:wrap;">
              <h2 style="font-size:1.25rem; font-weight:800; color:#f8fafc;">🛡️ RF Security Lab &amp; Gattrose-NG 9-Stage Auditor</h2>
            </div>
            <p style="font-size:0.8rem; color:var(--text-muted); margin-top:3px;">
              Guided 9-Stage Idempotent Workflow · Dual Random-MAC Posture &amp; Join Audit · Monitor-Mode Node Orchestrator · Real-Data Client PDF &amp; MD Deliverables
            </p>
          </div>
          <div id="testNetsLastRunBadge" style="background:rgba(16,185,129,0.16); color:#6ee7b7; border:1px solid rgba(16,185,129,0.55); border-radius:9px; padding:7px 14px; font-size:0.82rem; font-weight:800; font-family:monospace; letter-spacing:0.2px;">
            🟢 ENGINE READY · Waiting for scan…
          </div>
        </div>

        <!-- Guided Step ① -> ② -> ③ Cards -->
        <div style="display:grid; grid-template-columns:repeat(auto-fit, minmax(290px, 1fr)); gap:12px;">
          <!-- Step 1 -->
          <div style="background:#090d16; border:1px solid rgba(56,189,248,0.32); border-radius:10px; padding:10px 14px; display:flex; flex-direction:column; gap:6px;">
            <div style="font-size:0.7rem; font-weight:800; color:#38bdf8; text-transform:uppercase; letter-spacing:0.6px;">① Select Active Auditor Node</div>
            <div style="display:flex; align-items:center; gap:8px;">
              <select id="webActiveNodeSelect" onchange="setWebActiveAuditorNode(this.value)" style="flex:1; background:#0f172a; border:1px solid rgba(56,189,248,0.45); color:#f8fafc; padding:7px 10px; border-radius:7px; font-size:0.8rem; font-weight:600;">
                <option value="auto">🤖 Auto Multi-Radio Orchestrator</option>
                <option value="ax210">🦅 Intel AX210 [wlp1s0 / mon0]</option>
                <option value="rt3070">🎯 Ralink RT3070 [wlx0024 / mon1]</option>
                <option value="macos_corewlan">🍎 macOS CoreWLAN [en1 / en0]</option>
                <option value="esp32_mesh">🕸️ ESP32 + BW16 Mesh</option>
              </select>
            </div>
          </div>

          <!-- Step 2 -->
          <div style="background:#090d16; border:1px solid rgba(16,185,129,0.38); border-radius:10px; padding:10px 14px; display:flex; flex-direction:column; gap:6px;">
            <div style="font-size:0.7rem; font-weight:800; color:#34d399; text-transform:uppercase; letter-spacing:0.6px;">② Run &amp; Automate 9-Stage Audit</div>
            <div style="display:flex; gap:8px; align-items:center; flex-wrap:wrap;">
              <button class="btn btn-primary" id="btnActiveAudit" onclick="runTestNetworksAudit('', false)" style="flex:1; justify-content:center; font-weight:800;">
                ⚡ Run 9-Stage Full Audit
              </button>
              <button class="btn" id="btnPassiveAudit" onclick="runTestNetworksAudit('', true)" title="Quick passive beacon &amp; RSN IE scan">
                📡 Quick Scan
              </button>
              <button type="button" class="btn" id="btnIdempotentLoop" onclick="toggleWebIdempotentLoop()" title="Repeat the 9-stage audit pipeline every 2 minutes idempotently">
                🔁 Auto-Loop: Off
              </button>
            </div>
          </div>

          <!-- Step 3 -->
          <div style="background:#090d16; border:1px solid rgba(167,139,250,0.38); border-radius:10px; padding:10px 14px; display:flex; flex-direction:column; gap:6px;">
            <div style="font-size:0.7rem; font-weight:800; color:#c4b5fd; text-transform:uppercase; letter-spacing:0.6px;">③ View &amp; Export Client Deliverables</div>
            <div style="display:flex; gap:8px; align-items:center; flex-wrap:wrap;">
              <a href="/api/v1/test-networks/deliverable.pdf" target="_blank" class="btn" style="flex:1; justify-content:center; background:rgba(16,185,129,0.18); border:1px solid #10b981; color:#6ee7b7; text-decoration:none; font-weight:700;">
                📄 Client PDF
              </a>
              <a href="/api/v1/test-networks/deliverable.md" target="_blank" class="btn" style="flex:1; justify-content:center; background:rgba(56,189,248,0.16); border:1px solid #38bdf8; color:#7dd3fc; text-decoration:none; font-weight:700;">
                📝 Client MD
              </a>
              <button type="button" class="btn" onclick="switchRfSubView('deliverables')" style="padding:6px 10px; font-size:0.76rem;" title="Inspect 9-stage log &amp; preview report">
                🔎 Inspect Log
              </button>
            </div>
          </div>
        </div>
      </div>

      <!-- 9-Stage Idempotent Workflow Pipeline Strip -->
      <div id="rfWorkflowPipelineBar" style="background:rgba(9,13,22,0.95); border:1px solid rgba(16,185,129,0.42); border-radius:12px; padding:11px 16px; font-size:0.78rem; color:#e2e8f0;"></div>

      <!-- Live Graphic Radial Gauges & Security/Band Distribution Strip -->
      <div id="rfGraphicDashboard" style="background:var(--card-bg); border:1px solid var(--card-border); border-radius:12px; padding:12px 18px;"></div>

      <!-- Live animated audit radar + infographic strip -->
      <div id="rfLiveRadar" style="position:relative; overflow:hidden; background:linear-gradient(180deg, rgba(9,13,22,0.9), rgba(15,23,42,0.92)); border:1px solid rgba(56,189,248,0.35); border-radius:12px; padding:10px 16px; min-height:96px;">
        <div class="bfx-scanline"></div>
      </div>

      <!-- Pretty RF Audit Alert Banner (shown when PSK / router settings change or high findings appear) -->
      <div id="rfAuditAlertBox" style="display:none; background:linear-gradient(135deg, rgba(245,158,11,0.18), rgba(56,189,248,0.14)); border:1px solid rgba(245,158,11,0.55); border-radius:12px; padding:14px 18px; box-shadow:0 8px 24px rgba(0,0,0,0.35);">
        <div style="display:flex; justify-content:space-between; align-items:flex-start; gap:12px;">
          <div>
            <div style="display:flex; align-items:center; gap:8px; font-weight:800; color:#fcd34d; font-size:0.92rem;">
              <span>🔔 Live RF Security &amp; Configuration Alert</span>
              <span id="rfAuditAlertTime" class="badge badge-warning" style="font-family:monospace;">Just now</span>
            </div>
            <div id="rfAuditAlertItems" style="margin-top:6px; font-size:0.81rem; color:#f8fafc; line-height:1.45;"></div>
          </div>
          <button class="btn" style="padding:4px 10px; font-size:0.75rem;" onclick="document.getElementById('rfAuditAlertBox').style.display='none'">Dismiss</button>
        </div>
      </div>

      <!-- Sub-Navigation & Quick Tools Bar -->
      <div style="display:flex; justify-content:space-between; align-items:center; flex-wrap:wrap; gap:10px;">
        <div class="rf-subnav">
          <button type="button" class="rf-subbtn active" id="rfSubBtnNetworks" onclick="switchRfSubView('networks')">🛡️ 1. Audited Networks</button>
          <button type="button" class="rf-subbtn" id="rfSubBtnDeliverables" onclick="switchRfSubView('deliverables')">📄 2. Client Deliverables &amp; 9-Stage Log</button>
          <button type="button" class="rf-subbtn" id="rfSubBtnSpectrum" onclick="switchRfSubView('spectrum')">📊 3. Spectrum &amp; Hardware</button>
          <button type="button" class="rf-subbtn" id="rfSubBtnLedger" onclick="switchRfSubView('ledger')">🔐 4. Encrypted Audit Ledger</button>
          <button type="button" class="rf-subbtn" id="rfSubBtnAll" onclick="switchRfSubView('all')">📋 Show All Panels</button>
        </div>
        <div style="display:flex; gap:8px; align-items:center; flex-wrap:wrap;">
          <form onsubmit="checkPskLookup(event)" style="display:flex; gap:6px; align-items:center;">
            <input type="password" id="pskLookupInput" autocomplete="off" minlength="8" maxlength="63" placeholder="🔑 Check PSK in history…" style="background:#0f172a; border:1px solid var(--card-border); color:var(--text); padding:6px 10px; border-radius:6px; font-size:0.78rem; width:185px;">
            <button type="submit" class="btn" style="padding:5px 10px; font-size:0.76rem;">Check</button>
          </form>
          <form onsubmit="addTestPattern(event)" style="display:flex; gap:6px; align-items:center;">
            <input type="text" id="newPatternInput" placeholder="+ Track SSID glob…" style="background:#0f172a; border:1px solid var(--card-border); color:var(--text); padding:6px 10px; border-radius:6px; font-size:0.78rem; width:155px;">
            <button type="submit" class="btn" style="padding:5px 10px; font-size:0.76rem;">Add</button>
          </form>
        </div>
      </div>
      <div id="pskLookupResult" style="font-size:0.8rem;"></div>

      <!-- Section 1: Audited Networks (Default Active) -->
      <div id="rfSectionNetworks" style="display:flex; flex-direction:column; gap:12px;">
        <!-- Search, Filter, Sort & Expand Toolbar -->
        <div class="table-container" style="padding:12px 16px; display:flex; justify-content:space-between; align-items:center; flex-wrap:wrap; gap:10px;">
          <div style="display:flex; gap:8px; align-items:center; flex:1; min-width:260px; flex-wrap:wrap;">
            <input type="text" id="rfWebSearchInput" oninput="applyRfWebFilters()" placeholder="🔍 Filter by SSID, BSSID, vendor, device type, security, or finding…" style="flex:1; min-width:220px; background:#090d16; border:1px solid var(--card-border); color:var(--text); padding:7px 12px; border-radius:7px; font-size:0.82rem;">
            <select id="rfWebFilterSelect" onchange="applyRfWebFilters()" style="background:#090d16; border:1px solid var(--card-border); color:var(--text); padding:7px 10px; border-radius:7px; font-size:0.8rem;">
              <option value="all">All Networks</option>
              <option value="wpa3">WPA3 / SAE</option>
              <option value="wpa2">WPA2 / Transition</option>
              <option value="open">Open / WPS / Warn</option>
              <option value="gradeA">Grade A / A+</option>
              <option value="gradeLow">Grade C / D / F</option>
              <option value="clients">Has Active Clients</option>
            </select>
            <select id="rfWebSortSelect" onchange="applyRfWebFilters()" style="background:#090d16; border:1px solid var(--card-border); color:var(--text); padding:7px 10px; border-radius:7px; font-size:0.8rem;">
              <option value="signal">Sort: Strongest Signal</option>
              <option value="gattrose">Sort: Gattrose Attack Score</option>
              <option value="posture">Sort: Posture Score</option>
              <option value="ssid">Sort: SSID (A → Z)</option>
            </select>
          </div>
          <div style="display:flex; gap:8px; align-items:center;">
            <span id="rfWebFilteredCountBadge" class="badge badge-accent">0 shown</span>
            <button type="button" class="btn" id="btnToggleExpandCards" style="padding:6px 11px; font-size:0.76rem;" onclick="toggleAllRfDetails()">↕ Expand All Details</button>
          </div>
        </div>

        <!-- Scrollable Audited Test Networks Grid -->
        <div class="rf-scroll-box">
          <div id="testNetworksGrid" style="display:grid; grid-template-columns:repeat(auto-fit, minmax(520px, 1fr)); gap:14px;">
            <div class="table-container" style="padding:24px; text-align:center; color:var(--text-muted);">
              Loading audited test networks...
            </div>
          </div>
        </div>
      </div>

      <!-- Section 1B: Client Deliverables & 9-Stage Pipeline Execution Log -->
      <div id="rfSectionDeliverables" style="display:none; flex-direction:column; gap:14px;">
        <div class="table-container" style="padding:16px 20px;">
          <div style="display:flex; justify-content:space-between; align-items:center; flex-wrap:wrap; gap:12px; margin-bottom:12px;">
            <div>
              <h3 style="font-size:1.05rem; font-weight:800; color:#f8fafc;">🔁 9-Stage Idempotent Workflow Pipeline Execution Log</h3>
              <p style="font-size:0.78rem; color:var(--text-muted); margin-top:2px;">
                Every stage of the Gattrose-NG pipeline (Scan ➔ Log ➔ Prioritize ➔ Log ➔ Audit w/ Random MAC #1 ➔ Log ➔ Join &amp; Speed/ISP Audit w/ Random MAC #2 ➔ Client MD &amp; PDF Deliverable ➔ Idempotent Repeat).
              </p>
            </div>
            <div style="display:flex; gap:8px; align-items:center; flex-wrap:wrap;">
              <a href="/api/v1/test-networks/deliverable.pdf" target="_blank" class="btn" style="background:rgba(16,185,129,0.2); border:1px solid #10b981; color:#6ee7b7; text-decoration:none; font-weight:800;">
                📄 Open Client Deliverable (.PDF)
              </a>
              <a href="/api/v1/test-networks/deliverable.md" target="_blank" class="btn" style="background:rgba(56,189,248,0.18); border:1px solid #38bdf8; color:#7dd3fc; text-decoration:none; font-weight:800;">
                📝 Open Client Deliverable (.MD)
              </a>
              <button type="button" class="btn" onclick="loadWebDeliverablePreview()">🔄 Refresh Report</button>
            </div>
          </div>
          <div class="rf-table-scroll" style="max-height:340px;">
            <table>
              <thead>
                <tr>
                  <th style="width:70px;">Stage</th>
                  <th style="width:210px;">Stage ID &amp; Name</th>
                  <th style="width:110px;">Status</th>
                  <th style="width:190px;">Timestamp (UTC)</th>
                  <th>Real-Data Execution Summary</th>
                </tr>
              </thead>
              <tbody id="rfWebPipelineTableBody">
                <tr><td colspan="5" style="text-align:center; color:var(--text-muted);">Loading 9-stage pipeline execution log...</td></tr>
              </tbody>
            </table>
          </div>
        </div>

        <div class="table-container" style="padding:16px 20px;">
          <div style="display:flex; justify-content:space-between; align-items:center; flex-wrap:wrap; gap:10px; margin-bottom:10px;">
            <div>
              <h3 style="font-size:1.02rem; font-weight:800; color:#6ee7b7;">📄 Live Client Deliverable Report Preview (<code>beaconfix-client-deliverable-latest.md</code>)</h3>
              <p id="rfWebDeliverableMeta" style="font-size:0.76rem; color:var(--text-muted); margin-top:2px;">Real-data wireless posture, WPS Pixie Dust, dual random-MAC join/ISP/speed &amp; remediation deliverable.</p>
            </div>
          </div>
          <pre id="rfWebDeliverablePreview" style="background:#090d16; border:1px solid var(--card-border); border-radius:8px; padding:14px; font-family:monospace; font-size:0.78rem; color:#e2e8f0; max-height:460px; overflow-y:auto; white-space:pre-wrap; line-height:1.45;">Loading client deliverable report preview…</pre>
        </div>
      </div>

      <!-- Section 2: Spectrum Analyzer & Clean-Room Hardware Matrix -->
      <div id="rfSectionSpectrum" style="display:none; flex-direction:column; gap:14px;">
        <!-- Live Wi-Fi Spectrum & Channel Occupancy Analyzer -->
        <div class="table-container" style="padding:18px 22px;">
          <div style="display:flex; justify-content:space-between; align-items:center; flex-wrap:wrap; gap:12px; margin-bottom:14px;">
            <div>
              <div style="display:flex; align-items:center; gap:10px; flex-wrap:wrap;">
                <h3 style="font-size:1.05rem; font-weight:800; color:#f8fafc;">📊 Live Wi-Fi Spectrum &amp; Channel Occupancy Analyzer</h3>
                <span id="specBandCountsBadge" class="badge badge-accent">Scanning spectrum…</span>
                <span id="specCleanRecBadge" class="badge badge-success">Cleanest: —</span>
                <span id="specAciWarnBadge" class="badge badge-warning" style="display:none;"></span>
              </div>
              <p style="font-size:0.78rem; color:var(--text-muted); margin-top:3px;">
                Real-time 2.4 GHz ISM (Ch 1–14) &amp; 5 GHz U-NII-1/2A/2C/3 (Ch 36–165) OFDM spectral masks (20/40/80/160 MHz), Co-Channel (CCI) &amp; Adjacent-Channel (ACI) interference, and clean-channel recommendations.
              </p>
            </div>
            <div style="display:flex; gap:6px; flex-wrap:wrap;">
              <button type="button" class="btn btn-primary" id="btnSpecModeDual" style="padding:5px 11px; font-size:0.76rem;" onclick="setSpectrumBandMode('dual')">Dual-Band (2.4 + 5 GHz)</button>
              <button type="button" class="btn" id="btnSpecMode24" style="padding:5px 11px; font-size:0.76rem;" onclick="setSpectrumBandMode('2.4')">2.4 GHz Only</button>
              <button type="button" class="btn" id="btnSpecMode5" style="padding:5px 11px; font-size:0.76rem;" onclick="setSpectrumBandMode('5')">5 GHz Only</button>
            </div>
          </div>
          <div id="wifiSpectrumContainer" style="display:flex; flex-direction:column; gap:16px;">
            <div style="padding:20px; text-align:center; color:var(--text-muted); font-size:0.82rem;">Loading Wi-Fi spectrum occupancy…</div>
          </div>
        </div>

        <!-- 4 Clean-Room Hardware Devices Status Matrix -->
        <div class="table-container" style="padding:16px 20px;">
          <div style="display:flex; justify-content:space-between; align-items:center; margin-bottom:12px; flex-wrap:wrap; gap:8px;">
            <h3 style="font-size:1rem; font-weight:700; color:var(--accent);">🛡️ Clean-Room Passthrough RF &amp; BLE Hardware Matrix</h3>
            <span id="rfHwSummaryBadge" class="badge badge-success">4 / 4 Clean-Room Drivers Active</span>
          </div>
          <div id="rfHardwareGrid" style="display:grid; grid-template-columns:repeat(auto-fit, minmax(260px, 1fr)); gap:12px;">
            <div style="color:var(--text-muted); font-size:0.85rem;">Loading RF hardware state...</div>
          </div>
          <div style="margin-top:10px; display:flex; align-items:center; gap:8px; flex-wrap:wrap; font-size:0.78rem;">
            <strong style="color:var(--text-muted);">Tracked SSID Patterns:</strong>
            <div id="testNetPatternsList" style="display:flex; gap:6px; flex-wrap:wrap;"></div>
          </div>
        </div>
      </div>

      <!-- Section 3: Encrypted SQLite Database Audit Ledger & Run History -->
      <div id="rfSectionLedger" style="display:none; flex-direction:column; gap:14px;">
        <div class="table-container">
          <div class="table-header" style="display:flex; justify-content:space-between; align-items:center; flex-wrap:wrap; gap:10px;">
            <div>
              <h2>🔐 Encrypted Database Audit Ledger (<code>beaconfix.db</code> · <code>network_audits</code>)</h2>
              <p style="font-size:0.78rem; color:var(--text-muted); margin-top:2px;">
                AES-256-GCM encrypted, monotonic-sequence audit records with millisecond-precision timestamps synchronized across all BeaconFix desktop, node, hub, and phone devices.
              </p>
            </div>
            <span id="dbAuditCountBadge" class="badge badge-accent">0 DB records</span>
          </div>
          <div class="rf-table-scroll">
            <table>
              <thead>
                <tr>
                  <th>Seq</th>
                  <th>Timestamps (Started → Completed UTC)</th>
                  <th>Node &amp; Mode</th>
                  <th>SSID</th>
                  <th>Posture</th>
                  <th>Security / PMF / FT</th>
                  <th>PSK Auth</th>
                  <th>Logged Findings &amp; Config Diffs</th>
                </tr>
              </thead>
              <tbody id="dbAuditLedgerBody">
                <tr><td colspan="8" style="text-align:center; color:var(--text-muted);">Loading encrypted database audit ledger...</td></tr>
              </tbody>
            </table>
          </div>
        </div>

        <div class="table-container">
          <div class="table-header">
            <div>
              <h2>Audit Run Summary History</h2>
              <p style="font-size:0.78rem; color:var(--text-muted); margin-top:2px;">
                Every automated and manual test batch run, including detected changes when you modify PSKs, WPA2/WPA3 modes, PMF, or 802.11r.
              </p>
            </div>
          </div>
          <div class="rf-table-scroll" style="max-height:300px;">
            <table>
              <thead>
                <tr>
                  <th>Timestamp (UTC)</th>
                  <th>Mode</th>
                  <th>Networks</th>
                  <th>Avg Score</th>
                  <th>Detected Changes (PSK / Security / PMF / 802.11r / Channel)</th>
                </tr>
              </thead>
              <tbody id="testHistoryBody">
                <tr><td colspan="5" style="text-align:center; color:var(--text-muted);">No history yet.</td></tr>
              </tbody>
            </table>
          </div>
        </div>
      </div>
    </div>
  </main>

  <!-- Add License Plate Modal -->
  <div class="modal-overlay" id="addPlateModal">
    <div class="modal-card">
      <div style="display:flex; justify-content:space-between; align-items:center;">
        <h3 style="font-size:1.1rem; font-weight:700;">Add License Plate</h3>
        <button style="background:transparent; border:none; color:var(--text-muted); font-size:1.2rem; cursor:pointer;" onclick="closeAddPlateModal()">&times;</button>
      </div>
      <form id="addPlateForm" onsubmit="submitAddPlate(event)">
        <div class="form-row">
          <div class="form-group">
            <label>State / Region</label>
            <input type="text" id="inputState" placeholder="e.g. TX or Texas" required value="Texas">
          </div>
          <div class="form-group">
            <label>License Plate #</label>
            <input type="text" id="inputPlate" placeholder="e.g. ABC-1234" required style="font-family:monospace; text-transform:uppercase;">
          </div>
        </div>
        <div class="form-row">
          <div class="form-group">
            <label>Make</label>
            <input type="text" id="inputMake" placeholder="e.g. Jeep">
          </div>
          <div class="form-group">
            <label>Model</label>
            <input type="text" id="inputModel" placeholder="e.g. Corolla">
          </div>
        </div>
        <div class="form-row">
          <div class="form-group">
            <label>Color</label>
            <input type="text" id="inputColor" placeholder="e.g. Grey">
          </div>
          <div class="form-group">
            <label>Vehicle Description</label>
            <input type="text" id="inputDesc" placeholder="e.g. Blue Toyota Corolla">
          </div>
        </div>
        <div class="form-group">
          <label>Notes</label>
          <input type="text" id="inputNotes" placeholder="Optional notes">
        </div>
        <div style="display:flex; align-items:center; gap:8px; margin-top:4px;">
          <input type="checkbox" id="inputActive" checked style="width:16px; height:16px;">
          <label for="inputActive" style="font-size:0.85rem; font-weight:600; cursor:pointer;">Set as Primary Active Vehicle</label>
        </div>
        <div style="display:flex; justify-content:flex-end; gap:10px; margin-top:12px;">
          <button type="button" class="btn" onclick="closeAddPlateModal()">Cancel</button>
          <button type="submit" class="btn btn-primary">Save Vehicle</button>
        </div>
      </form>
    </div>
  </div>

  <script>
    let map = null;
    let cameraLayer = null;
    let userMarker = null;
    let audioEnabled = true;
    let lastEncounterCount = -1;
    let audioCtx = null;

    function initAudio() {
      if (!audioCtx) {
        audioCtx = new (window.AudioContext || window.webkitAudioContext)();
      }
    }

    function playRadarChime() {
      if (!audioEnabled) return;
      try {
        initAudio();
        if (audioCtx.state === 'suspended') audioCtx.resume();
        const now = audioCtx.currentTime;
        
        // High ping
        const osc1 = audioCtx.createOscillator();
        const gain1 = audioCtx.createGain();
        osc1.type = 'sine';
        osc1.frequency.setValueAtTime(880, now);
        osc1.frequency.exponentialRampToValueAtTime(1760, now + 0.15);
        gain1.gain.setValueAtTime(0.3, now);
        gain1.gain.exponentialRampToValueAtTime(0.001, now + 0.3);
        osc1.connect(gain1);
        gain1.connect(audioCtx.destination);
        osc1.start(now);
        osc1.stop(now + 0.3);

        // Confirmation tone
        const osc2 = audioCtx.createOscillator();
        const gain2 = audioCtx.createGain();
        osc2.type = 'triangle';
        osc2.frequency.setValueAtTime(1320, now + 0.18);
        gain2.gain.setValueAtTime(0.25, now + 0.18);
        gain2.gain.exponentialRampToValueAtTime(0.001, now + 0.45);
        osc2.connect(gain2);
        gain2.connect(audioCtx.destination);
        osc2.start(now + 0.18);
        osc2.stop(now + 0.45);
      } catch (e) {
        console.warn('Audio chime error:', e);
      }
    }

    function toggleAudio() {
      audioEnabled = !audioEnabled;
      const btn = document.getElementById('audioToggleBtn');
      if (audioEnabled) {
        btn.innerHTML = '<span id="audioIcon">🔊</span> Audio: ON';
        initAudio();
      } else {
        btn.innerHTML = '<span id="audioIcon">🔇</span> Audio: OFF';
      }
    }

    function switchTab(tabId, el) {
      document.querySelectorAll('.tab-content').forEach(t => t.classList.remove('active'));
      document.querySelectorAll('.nav-btn').forEach(b => b.classList.remove('active'));
      document.getElementById(tabId).classList.add('active');
      if (el) el.classList.add('active');
      if (tabId === 'mapTab' && map) {
        setTimeout(() => map.invalidateSize(), 150);
      }
      if (tabId === 'telegramTab') fetchTelegram();
    }

    function showAlert(text) {
      const banner = document.getElementById('alertBanner');
      document.getElementById('alertBannerText').textContent = text;
      banner.style.display = 'flex';
      playRadarChime();
    }

    function dismissAlert() {
      document.getElementById('alertBanner').style.display = 'none';
    }

    function initMap() {
      map = L.map('map', { zoomControl: true, preferCanvas: true }).setView([32.7767, -96.7970], 11);
      // CARTO basemaps: attribution required; free for non-commercial use only (carto.com/basemaps)
      L.tileLayer('https://{s}.basemaps.cartocdn.com/dark_all/{z}/{x}/{y}{r}.png', {
        attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a> contributors &copy; <a href="https://carto.com/attributions">CARTO</a>',
        subdomains: 'abcd',
        maxZoom: 20
      }).addTo(map);

      cameraLayer = L.layerGroup().addTo(map);
      // The camera data's licences ask for credit: DeFlock's OpenStreetMap-derived ALPR list ODbL, flocklocations.com community reports CC BY 4.0
      map.attributionControl.addAttribution('Cameras: <a href="https://deflock.me">DeFlock</a> / <a href="https://www.openstreetmap.org/copyright">OpenStreetMap contributors</a> (ODbL), <a href="https://flocklocations.com">flocklocations.com</a> community reports (CC BY 4.0)');
      map.on('moveend', () => fetchCameras(false));
    }

    // Keys as MapDb::alprSummary sends them: passedCameras, totalPasses, totalCameras, vettedCameras, plates[] (active flag)
    async function fetchSummary() {
      try {
        const res = await fetch('/api/v1/flock/summary');
        if (!res.ok) return;
        const data = await res.json();
        const passes = data.totalPasses || 0;

        document.getElementById('statPassedCams').textContent = (data.passedCameras || 0).toLocaleString();
        document.getElementById('statTotalEncounters').textContent = passes.toLocaleString();
        document.getElementById('statTotalCams').textContent = (data.totalCameras || 0).toLocaleString();
        document.getElementById('statVettedCams').textContent = (data.vettedCameras || 0).toLocaleString() + ' vetted cameras';

        const ap = (data.plates || []).find(p => p.active);
        document.getElementById('statActivePlate').textContent = ap ? ((ap.state ? ap.state.toUpperCase() + ' · ' : '') + (ap.displayPlate || ap.plate)) : 'None';
        document.getElementById('statActiveVehicle').textContent = ap ? (ap.vehicleDesc || [ap.color, ap.make, ap.model].filter(Boolean).join(' ')) : 'No active vehicle set';

        // A new pass since the last poll
        if (lastEncounterCount !== -1 && passes > lastEncounterCount) {
          const delta = passes - lastEncounterCount;
          showAlert('Camera pass recorded! ' + delta + (delta === 1 ? ' new pass' : ' new passes') + ' logged.');
          fetchEncounters();
          fetchAudits();
        }
        lastEncounterCount = passes;
      } catch (e) {
        console.error('fetchSummary failed:', e);
      }
    }

    async function fetchLocation() {
      try {
        const res = await fetch('/api/v1/location');
        if (!res.ok) return;
        const data = await res.json();
        if (data.valid && data.lat && data.lon) {
          const pos = [data.lat, data.lon];
          if (!userMarker) {
            const icon = L.divIcon({
              className: 'user-pin',
              iconSize: [16, 16],
              iconAnchor: [8, 8]
            });
            userMarker = L.marker(pos, { icon }).addTo(map);
            userMarker.bindPopup('');
            map.setView(pos, 13);
          } else {
            userMarker.setLatLng(pos);
          }
          // The place name is Nominatim / IP-geolocation text (OSM names are editable by anyone): escaped
          userMarker.setPopupContent('<strong>Your Current Position</strong><br>' + esc(data.place || ''));
        }
      } catch (e) {
        console.error('fetchLocation failed:', e);
      }
    }

    // Camera fields come from OSM tags and community datasets: escaped before they go into HTML
    function esc(v) {
      return String(v == null ? '' : v).replace(/[&<>"']/g, c => ({'&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;'}[c]));
    }

    function camPopup(cam) {
      const isPassed = (cam.passCount && cam.passCount > 0);
      return `
            <div style="font-family:sans-serif; min-width:200px; color:#0f172a;">
              <h4 style="margin:0 0 4px 0; font-size:14px; color:${isPassed ? '#b91c1c' : '#0369a1'};">
                ${esc(cam.model || (cam.manufacturer ? cam.manufacturer + ' camera' : 'Camera'))}
              </h4>
              <p style="margin:0 0 6px 0; font-size:12px; font-weight:600;">${esc(cam.operator || 'Unknown Agency')}</p>
              ${isPassed ? `<div style="background:#fee2e2; color:#991b1b; padding:4px 8px; border-radius:4px; font-weight:bold; font-size:12px; margin-bottom:6px;">⚠️ Encountered ${esc(cam.passCount)} time(s)</div>` : ''}
              <div style="font-size:11px; color:#475569; line-height:1.4;">
                <strong>Camera ID:</strong> ${esc(cam.id || 'N/A')}<br>
                <strong>Coordinates:</strong> ${cam.lat.toFixed(5)}, ${cam.lon.toFixed(5)}<br>
                <strong>Source:</strong> ${esc(cam.source || 'DeFlock')}<br>
                <strong>Confidence:</strong> ${esc(cam.confidence)}%
              </div>
            </div>
          `;
    }

    // After a nationwide sync there are ~136k cameras: one DOM marker each froze the page. Only the cameras in
    // view (padded) are drawn, plain ones as canvas dots, and redrawn when the map stops moving.
    let allCameras = [];
    function drawCameras() {
      if (!map || !cameraLayer) return;
      cameraLayer.clearLayers();
      const view = map.getBounds().pad(0.25);
      let plain = 0;
      for (const cam of allCameras) {
        if (!view.contains([cam.lat, cam.lon])) continue;
        const isPassed = (cam.passCount && cam.passCount > 0);
        let m;
        if (isPassed) {
          m = L.marker([cam.lat, cam.lon], { icon: L.divIcon({ className: 'cam-pin passed', html: esc(cam.passCount) + 'x', iconSize: [26, 26], iconAnchor: [13, 13] }) });
        } else {
          if (++plain > 4000) continue;
          m = L.circleMarker([cam.lat, cam.lon], { radius: 5, color: '#38bdf8', weight: 1.5, fillColor: '#0369a1', fillOpacity: 0.85 });
        }
        m.bindPopup(() => camPopup(cam));
        cameraLayer.addLayer(m);
      }
    }

    // Fetched by area (the padded view): the server keeps ~136k after a nationwide sync, far too many to ship.
    // A move inside the last area only redraws; a truncated answer (dense area, zoomed out) refetches on every move.
    // Only the latest request may land: a new one aborts the one in flight, and a stale answer that still
    // resolves (seq moved on) is dropped, so an older area's cameras never replace the current view's.
    let camBox = null, camSeq = 0, camAbort = null;
    async function fetchCameras(force = true) {
      if (!map) return;
      if (!force && camBox && camBox.contains(map.getBounds())) {
        if (camAbort) { camAbort.abort(); camAbort = null; ++camSeq; }   // a fetch for an area we left must not land
        drawCameras(); return;
      }
      const seq = ++camSeq;
      if (camAbort) camAbort.abort();
      const ctl = camAbort = new AbortController();
      try {
        const b = map.getBounds().pad(0.5);
        const q = [b.getSouth(), b.getWest(), b.getNorth(), b.getEast()].map(v => v.toFixed(5)).join(',');
        const res = await fetch('/api/v1/flock?limit=8000&bbox=' + q, { signal: ctl.signal });
        if (!res.ok || seq !== camSeq) return;
        const data = await res.json();
        if (seq !== camSeq || !data.cameras) return;
        allCameras = data.cameras.filter(cam => cam.lat && cam.lon);
        camBox = data.truncated ? null : b;
        drawCameras();
      } catch (e) {
        if (e.name !== 'AbortError') console.error('fetchCameras failed:', e);
      } finally {
        if (camAbort === ctl) camAbort = null;
      }
    }

    async function fetchPlates() {
      try {
        const res = await fetch('/api/v1/plates');
        if (!res.ok) return;
        const data = await res.json();
        const grid = document.getElementById('platesGrid');
        grid.innerHTML = '';

        if (!data.plates || data.plates.length === 0) {
          grid.innerHTML = '<p style="color:var(--text-muted);">No license plates registered yet.</p>';
          return;
        }

        data.plates.forEach(p => {
          const card = document.createElement('div');
          card.className = 'plate-card' + (p.active ? ' active' : '');
          card.innerHTML = `
            <div class="plate-card-header">
              <div class="plate-emblem">
                <span class="plate-state">${esc(p.state || 'TEXAS')}</span>
                <span class="plate-number">${esc(p.displayPlate || p.plate)}</span>
              </div>
              ${p.active ? '<span class="badge badge-success">ACTIVE VEHICLE</span>' : '<button class="btn" data-act="active" style="padding:3px 8px; font-size:0.75rem;">Set Active</button>'}
            </div>
            <div class="vehicle-details">
              <span class="vehicle-title">${esc(p.vehicleDesc || [p.make, p.model].filter(Boolean).join(' '))}</span>
              <span><strong>Make/Model:</strong> ${esc(p.make || '-')} ${esc(p.model || '-')} (${esc(p.color || '-')})</span>
              <span><strong>Added:</strong> ${p.addedAt ? new Date(p.addedAt).toLocaleDateString() : 'Active'}</span>
              ${p.notes ? `<span><strong>Notes:</strong> ${esc(p.notes)}</span>` : ''}
            </div>
            <div class="plate-actions">
              <button class="btn btn-danger" data-act="delete" style="margin-left:auto; padding:4px 10px; font-size:0.75rem;">
                Delete
              </button>
            </div>
          `;
          // Handlers get the plate as a value, not spliced into inline JS
          const act = card.querySelector('[data-act="active"]');
          if (act) act.addEventListener('click', () => setActivePlate(p.plate));
          card.querySelector('[data-act="delete"]').addEventListener('click', () => deletePlate(p.plate));
          grid.appendChild(card);
        });
      } catch (e) {
        console.error('fetchPlates failed:', e);
      }
    }

    async function fetchEncounters() {
      try {
        const res = await fetch('/api/v1/flock/encounters');
        if (!res.ok) return;
        const data = await res.json();
        const tbody = document.getElementById('encountersTableBody');
        tbody.innerHTML = '';

        if (!data.encounters || data.encounters.length === 0) {
          tbody.innerHTML = '<tr><td colspan="6" style="text-align:center; color:var(--text-muted); padding:24px;">No pass encounters logged yet. Historical passes will be calculated automatically when recalculating.</td></tr>';
          return;
        }

        data.encounters.forEach(enc => {
          const tr = document.createElement('tr');
          const timeStr = enc.time ? new Date(enc.time).toLocaleString() : '-';
          const distStr = enc.distanceM ? enc.distanceM.toFixed(1) + ' m' : '-';
          tr.innerHTML = `
            <td>${timeStr}</td>
            <td><strong>${esc(enc.cameraId || 'ALPR')}</strong></td>
            <td><span class="badge badge-danger">Encounter #${esc(enc.encounterNum || 1)}</span></td>
            <td>${distStr}</td>
            <td><strong>${esc(enc.plate || '—')}</strong> <span style="color:var(--text-muted); font-size:0.78rem;">(${esc(enc.vehicleDesc || '')})</span></td>
            <td style="font-family:monospace; font-size:0.8rem;">${Number(enc.lat || 0).toFixed(5)}, ${Number(enc.lon || 0).toFixed(5)}</td>
          `;
          tbody.appendChild(tr);
        });
      } catch (e) {
        console.error('fetchEncounters failed:', e);
      }
    }

    async function fetchAudits() {
      try {
        const res = await fetch('/api/v1/plate-events?latest=1&limit=200');
        if (!res.ok) return;
        const data = await res.json();
        const tbody = document.getElementById('auditsTableBody');
        tbody.innerHTML = '';

        if (!data.events || data.events.length === 0) {
          tbody.innerHTML = '<tr><td colspan="6" style="text-align:center; color:var(--text-muted); padding:24px;">No plate events yet. Passes come from your route history; plate searches from released Flock audit logs.</td></tr>';
          return;
        }

        data.events.forEach(e => {
          const tr = document.createElement('tr');
          const timeStr = e.time ? new Date(e.time).toLocaleString() : '-';
          const search = e.kind === 'plate_search';
          const alpr = e.camera_type === 'alpr';
          const kind = search ? '<span class="badge badge-warning">Plate search</span>'
                     : alpr ? '<span class="badge badge-danger">ALPR pass</span>' : '<span class="badge">' + esc((e.camera_type || 'camera') + ' (no plate reading)') + '</span>';
          const who = search ? (e.agency || 'Agency') : [e.operator, e.model].filter(Boolean).join(' ');
          const url = /^https?:\/\//.test(e.source_url || '') ? e.source_url : '';
          const link = url ? ` <a href="${esc(url)}" target="_blank" rel="noopener noreferrer" title="${esc(e.source_name || 'source')}">source</a>` : '';
          tr.innerHTML = `
            <td>${timeStr}</td>
            <td>${kind}</td>
            <td><span class="badge badge-accent">${esc(e.plate || '')}</span></td>
            <td><strong>${esc(who)}</strong>${search ? '' : ` <span style="font-size:0.75rem; color:var(--text-muted);">(${esc(Math.round(e.distance_m || 0))} m)</span>`}</td>
            <td>${esc(e.confidence)}%</td>
            <td>${esc(e.details || '')}${link}</td>
          `;
          tbody.appendChild(tr);
        });
      } catch (e) {
        console.error('fetchAudits failed:', e);
      }
    }

    async function triggerCrossref() {
      try {
        const res = await fetch('/api/v1/flock/crossref', { method: 'POST' });
        const data = await res.json();
        alert('Audit-log check started (HaveIBeenFlocked, hashed plate prefixes only). Plate searches stored so far: ' + (data.matches || 0) + '.');
        fetchAudits();
        fetchSummary();
      } catch (e) {
        alert('Audit-log check failed: ' + e);
      }
    }

    async function triggerSyncUs() {
      const btn = document.getElementById('syncUsBtn');
      const txt = document.getElementById('syncUsBtnText');
      if (btn) btn.disabled = true;
      if (txt) txt.textContent = 'Starting Sync...';
      try {
        const res = await fetch('/api/v1/flock/sync-us', { method: 'POST' });
        const data = await res.json();
        pollSyncUs();
      } catch (e) {
        if (btn) btn.disabled = false;
        if (txt) txt.textContent = 'Sync Nationwide (US)';
        alert('Failed to start nationwide sync: ' + e);
      }
    }

    function pollSyncUs() {
      const timer = setInterval(async () => {
        try {
          const res = await fetch('/api/v1/flock/sync-us');
          const data = await res.json();
          const btn = document.getElementById('syncUsBtn');
          const txt = document.getElementById('syncUsBtnText');
          if (data.active) {
            if (txt) txt.textContent = `Syncing (${(data.sector || 0) + 1}/${data.totalSectors || 17})...`;
          } else {
            clearInterval(timer);
            if (btn) btn.disabled = false;
            if (txt) txt.textContent = 'Sync Nationwide (US)';
            alert(data.status || 'Nationwide US ALPR camera sync finished!');
            fetchSummary();
            fetchCameras();
            fetchEncounters();
            fetchAudits();
          }
        } catch (e) {
          clearInterval(timer);
          const btn = document.getElementById('syncUsBtn');
          const txt = document.getElementById('syncUsBtnText');
          if (btn) btn.disabled = false;
          if (txt) txt.textContent = 'Sync Nationwide (US)';
        }
      }, 2000);
    }

    async function triggerRecalculate() {
      try {
        const res = await fetch('/api/v1/flock/recalculate', { method: 'POST' });
        const data = await res.json();
        alert('Route history pass recalculation completed! Correlated ' + (data.encounters || 0) + ' passes.');
        fetchSummary();
        fetchCameras();
        fetchEncounters();
      } catch (e) {
        alert('Recalculation failed: ' + e);
      }
    }

    function openAddPlateModal() {
      document.getElementById('addPlateModal').style.display = 'flex';
    }

    function closeAddPlateModal() {
      document.getElementById('addPlateModal').style.display = 'none';
      document.getElementById('addPlateForm').reset();
    }

    async function submitAddPlate(e) {
      e.preventDefault();
      const state = document.getElementById('inputState').value.trim();
      const plate = document.getElementById('inputPlate').value.trim();
      const make = document.getElementById('inputMake').value.trim();
      const model = document.getElementById('inputModel').value.trim();
      const color = document.getElementById('inputColor').value.trim();
      const desc = document.getElementById('inputDesc').value.trim();
      const notes = document.getElementById('inputNotes').value.trim();
      const active = document.getElementById('inputActive').checked;

      const body = {
        plate: plate,
        displayPlate: plate,
        state: state,
        make: make,
        model: model,
        color: color,
        vehicleDesc: desc || (color + ' ' + make + ' ' + model),
        notes: notes,
        active: active
      };

      try {
        const res = await fetch('/api/v1/plates', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify(body)
        });
        if (res.ok) {
          closeAddPlateModal();
          fetchPlates();
          fetchSummary();
        } else {
          alert('Failed to save license plate.');
        }
      } catch (err) {
        alert('Error: ' + err);
      }
    }

    async function setActivePlate(plate) {
      try {
        await fetch('/api/v1/plates', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ plate: plate, active: true })
        });
        fetchPlates();
        fetchSummary();
      } catch (e) {
        console.error('setActivePlate failed:', e);
      }
    }

    async function deletePlate(plate) {
      if (!confirm('Remove license plate ' + plate + '?')) return;
      try {
        await fetch('/api/v1/plates/' + encodeURIComponent(plate), { method: 'DELETE' });
        fetchPlates();
        fetchSummary();
      } catch (e) {
        console.error('deletePlate failed:', e);
      }
    }

    function renderTelegram(t) {
      document.getElementById('tgStatus').textContent = !t.configured ? 'Off (no bot token)'
        : (t.paired ? 'Paired with chat ' + t.chatId : 'Waiting for pairing')
          + (t.botUsername ? ' · @' + t.botUsername : '') + (t.polling ? '' : ' · not polling (token rejected?)');
      const pair = document.getElementById('tgPair');
      pair.style.display = t.pairCode ? 'block' : 'none';
      if (t.pairCode) {
        document.getElementById('tgPairCmd').textContent = '/start ' + t.pairCode;
        const a = document.getElementById('tgPairLink');
        a.textContent = t.botUsername ? '@' + t.botUsername : 'your bot';
        if (t.pairLink) a.href = t.pairLink; else a.removeAttribute('href');
      }
      document.getElementById('tgUnpairBtn').style.display = t.paired ? '' : 'none';
    }

    async function fetchTelegram() {
      try {
        const res = await fetch('/api/v1/telegram');
        if (!res.ok) { document.getElementById('tgStatus').textContent = 'Unavailable (HTTP ' + res.status + ')'; return; }
        renderTelegram(await res.json());
      } catch (e) {
        console.error('fetchTelegram failed:', e);
      }
    }

    async function postTelegram(body) {
      const res = await fetch('/api/v1/telegram', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) });
      if (!res.ok) { alert('Telegram settings were not saved (HTTP ' + res.status + ').'); return; }
      renderTelegram(await res.json());
      setTimeout(fetchTelegram, 1500);                 // the bot's @username arrives from Telegram a moment later
    }

    async function saveTelegramToken(e) {
      e.preventDefault();
      const input = document.getElementById('tgToken');
      const token = input.value.trim();
      if (!token && !confirm('Switch the Telegram bot off (remove its token)?')) return;
      try { await postTelegram({ token }); input.value = ''; } catch (err) { alert('Error: ' + err); }
    }

    async function unpairTelegram() {
      if (!confirm('Unpair the Telegram chat? It stops getting alerts until it pairs again with the new code.')) return;
      try { await postTelegram({ unpair: true }); } catch (err) { alert('Error: ' + err); }
    }

    async function loadEspPorts() {
      const el = document.getElementById('espPortsList');
      if (!el) return;
      try {
        const res = await fetch('/api/v1/esp/ports');
        if (!res.ok) throw new Error('HTTP ' + res.status);
        const data = await res.json();
        if (!data.ports || data.ports.length === 0) {
          el.innerHTML = '<span style="color:var(--warning);">No ESP32 serial devices detected.</span>';
        } else {
          el.innerHTML = data.ports.map(p => `<div>🔌 <b>${p.id}</b> → <span style="color:var(--accent);">${p.target || p.path}</span></div>`).join('');
        }
      } catch (e) {
        el.innerHTML = `<span style="color:var(--danger);">Error loading ports: ${e.message}</span>`;
      }
    }

    async function flashEspNode() {
      const btn = document.getElementById('btnFlashEsp');
      const con = document.getElementById('espConsole');
      const badge = document.getElementById('flashStatusBadge');
      if (btn) btn.disabled = true;
      if (badge) { badge.style.display = 'inline'; badge.textContent = 'Flashing...'; badge.style.color = 'var(--warning)'; }
      if (con) con.textContent = 'Starting firmware flash...\nUploading signed binary to connected ESP32...';

      try {
        const res = await fetch('/api/v1/esp/flash', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({})
        });
        const data = await res.json();
        if (data.ok) {
          if (badge) { badge.textContent = 'Flashed Successfully'; badge.style.color = 'var(--success)'; }
          if (con) con.textContent = '⚡ ESP32 flashed successfully!\n\n' + (data.output || 'Upload verified.');
        } else {
          if (badge) { badge.textContent = 'Flash Failed'; badge.style.color = 'var(--danger)'; }
          if (con) con.textContent = '❌ Flash error: ' + (data.error || 'Failed') + '\n\n' + (data.details || '');
        }
      } catch (e) {
        if (badge) { badge.textContent = 'Error'; badge.style.color = 'var(--danger)'; }
        if (con) con.textContent = 'Network error: ' + e.message;
      } finally {
        if (btn) btn.disabled = false;
        loadEspPorts();
      }
    }

    async function loadNodeBatteries() {
      const el = document.getElementById('nodeBatteriesList');
      if (!el) return;
      try {
        const res = await fetch('/api/v1/nodes');
        const data = await res.json();
        const nodes = data.nodes || [];
        if (nodes.length === 0) {
          el.innerHTML = '<div style="color:var(--text-muted); font-size:0.85rem;">No mesh nodes discovered yet.</div>';
          return;
        }
        // Names go through esc() and data- attributes: USB/bridge names aren't limited to letters and digits
        el.innerHTML = nodes.map((n, i) => {
          const mah = n.battMah || 240;
          const seen = n.ageS >= 0;
          const state = n.online ? '<span style="color:var(--success);">● online</span>'
                      : seen ? `<span style="color:#ff5555;">● offline · ${Math.round(n.ageS / 60)} min ago</span>`
                      : '<span style="color:var(--text-muted);">● never seen</span>';
          // A node without a battery still reports 0 % and a floating ~0.3 V
          let power;
          if (!seen) power = '—';
          else if (!n.hasBattery) power = 'No battery (USB 5V)';
          else {
            power = n.battPct >= 0 ? `<span style="color:#fff; font-weight:600;">${n.battPct}%</span>` : '';
            if (n.battMv > 0) power += ` (${n.battMv} mV)`;
            power += ' · ' + (n.estRuntimeMins > 0 ? `<span style="color:var(--success);">~${(n.estRuntimeMins/60).toFixed(1)}h remaining</span>` : (n.charging ? 'Charging' : ''));
          }
          return `
            <div style="background:#090d16; border:1px solid var(--card-border); border-radius:8px; padding:12px;">
              <div style="display:flex; justify-content:space-between; align-items:center; margin-bottom:6px;">
                <b style="color:var(--accent); font-family:monospace; font-size:0.85rem;">${esc(n.name)}</b>
                <span style="font-size:0.75rem; background:rgba(255,255,255,0.06); padding:2px 6px; border-radius:4px;">${n.role === 'base_station' ? 'base' : esc(n.role || 'node')}</span>
              </div>
              <div style="font-size:0.8rem; color:var(--text-muted); margin-bottom:4px;">${state}${n.link && seen ? ' · ' + esc(n.link) : ''}${n.fwVersion ? ' · v' + esc(n.fwVersion) : ''}</div>
              <div style="font-size:0.8rem; color:var(--text-muted); margin-bottom:8px;">Power: ${power}</div>
              <div style="display:flex; gap:6px; align-items:center;">
                <input type="number" id="battInput_${i}" value="${mah}" min="50" max="50000" step="10" style="width:90px; padding:4px 8px; background:var(--surface); border:1px solid var(--card-border); border-radius:4px; color:#fff; font-size:0.8rem;">
                <span style="font-size:0.75rem; color:var(--text-muted);">mAh</span>
                <button class="btn" style="padding:4px 8px; font-size:0.75rem;" data-name="${esc(n.name)}" onclick="saveNodeBattery(this.dataset.name, document.getElementById('battInput_${i}').value)">Save</button>
                <button class="btn" style="padding:4px 8px; font-size:0.75rem;" data-name="${esc(n.name)}" onclick="saveNodeBattery(this.dataset.name, 240)" title="Set Heltec V3 stock LiPo capacity">240mAh</button>
              </div>
            </div>
          `;
        }).join('');
      } catch (e) {
        el.innerHTML = '<div style="color:var(--danger); font-size:0.85rem;">Error loading nodes: ' + e.message + '</div>';
      }
    }

    async function saveNodeBattery(name, mah) {
      try {
        const res = await fetch('/api/v1/nodes/battery', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ name: name, mah: parseInt(mah, 10) })
        });
        const data = await res.json();
        if (data.ok) {
          loadNodeBatteries();
        } else {
          alert('Failed to set battery capacity: ' + (data.error || 'error'));
        }
      } catch (e) {
        alert('Network error: ' + e.message);
      }
    }

    async function loadNameplatesWeb() {
      const el = document.getElementById('nameplatesList');
      if (!el) return;
      try {
        const res = await fetch('/api/v1/nodes/nameplate');
        const data = await res.json();
        const plates = data.nameplates || [];
        if (plates.length === 0) {
          el.innerHTML = '<div style="color:var(--text-muted); font-size:0.8rem;">No nameplates generated yet. Click "Mint New Node" or "Generate" above!</div>';
          return;
        }
        el.innerHTML = plates.map(p => {
          const kb = (p.sizeBytes / 1024).toFixed(0);
          return `
            <div style="background:#090d16; border:1px solid var(--card-border); border-radius:6px; padding:10px; display:flex; justify-content:space-between; align-items:center;">
              <div>
                <b style="font-size:0.8rem; font-family:monospace; color:#fff;">${p.fileName}</b>
                <div style="font-size:0.72rem; color:var(--text-muted);">${kb} KB · 45° retention rail STL</div>
              </div>
              <a href="/api/v1/nodes/nameplate/download?file=${encodeURIComponent(p.fileName)}" class="btn" style="padding:4px 10px; font-size:0.75rem; text-decoration:none;" download>
                ⬇ STL
              </a>
            </div>
          `;
        }).join('');
      } catch (e) {
        el.innerHTML = '<div style="color:var(--danger); font-size:0.8rem;">Error loading nameplates: ' + e.message + '</div>';
      }
    }

    async function generateNameplateWeb() {
      const name = document.getElementById('nameplateInputName').value.trim();
      const units = parseInt(document.getElementById('nameplateInputUnits').value, 10);
      const shortMode = document.getElementById('nameplateInputMode').value === 'true';
      const resEl = document.getElementById('nameplateResult');

      if (resEl) { resEl.style.display = 'block'; resEl.textContent = 'Generating 3D nameplate STL with OpenSCAD...'; }
      try {
        const res = await fetch('/api/v1/nodes/nameplate', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ name: name, units: units, short: shortMode })
        });
        const data = await res.json();
        if (data.ok) {
          if (resEl) {
            resEl.innerHTML = `✅ Generated <b>${data.stlFileName}</b> (${data.width_mm}×${data.height_mm}×${data.thickness_mm} mm) · Plate text: <code>${data.text}</code> — <a href="/api/v1/nodes/nameplate/download?file=${encodeURIComponent(data.stlFileName)}" style="color:var(--accent); font-weight:600;" download>Download STL</a>`;
          }
          loadNameplatesWeb();
        } else {
          if (resEl) resEl.textContent = '❌ Generation failed: ' + (data.error || 'Unknown error');
        }
      } catch (e) {
        if (resEl) resEl.textContent = '❌ Error: ' + e.message;
      }
    }

    async function mintNewNodeWeb() {
      const resEl = document.getElementById('nameplateResult');
      if (resEl) { resEl.style.display = 'block'; resEl.textContent = 'Minting new node name from dictionaries and building 3D nameplate STL...'; }
      try {
        const res = await fetch('/api/v1/nodes/mint', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ role: 'mobile', units: 4 })
        });
        const data = await res.json();
        if (data.ok) {
          if (resEl) {
            resEl.innerHTML = `🎉 Minted node <b>${data.name}</b> (Callsign: <code>${data.callsign}</code>)! 3D Nameplate saved: <b>${data.stlFileName}</b> — <a href="/api/v1/nodes/nameplate/download?file=${encodeURIComponent(data.stlFileName)}" style="color:var(--accent); font-weight:600;" download>Download STL</a>`;
          }
          document.getElementById('nameplateInputName').value = data.name;
          loadNameplatesWeb();
          loadNodeBatteries();
        } else {
          if (resEl) resEl.textContent = '❌ Minting failed: ' + (data.error || 'Unknown error');
        }
      } catch (e) {
        if (resEl) resEl.textContent = '❌ Error: ' + e.message;
      }
    }

    let lastTestNetData = null;
    let spectrumBandMode = 'dual';

    function setSpectrumBandMode(mode) {
      spectrumBandMode = mode;
      const bDual = document.getElementById('btnSpecModeDual');
      const b24 = document.getElementById('btnSpecMode24');
      const b5 = document.getElementById('btnSpecMode5');
      if (bDual) bDual.className = mode === 'dual' ? 'btn btn-primary' : 'btn';
      if (b24) b24.className = mode === '2.4' ? 'btn btn-primary' : 'btn';
      if (b5) b5.className = mode === '5' ? 'btn btn-primary' : 'btn';
      if (lastTestNetData) renderWifiSpectrum(lastTestNetData);
    }

    function txColorFor(tx, idx) {
      const palette = ['#38bdf8', '#10b981', '#a78bfa', '#f59e0b', '#ec4899', '#22d3ee', '#84cc16', '#f97316', '#60a5fa', '#e879f9'];
      const sec = String(tx.security || '').toLowerCase();
      if (sec.includes('open') || sec.includes('wep')) return '#ef4444';
      const s = String(tx.ssid || tx.bssid || '');
      let h = 0;
      for (let i = 0; i < s.length; i++) h = ((h << 5) - h + s.charCodeAt(i)) | 0;
      return palette[Math.abs(h + idx) % palette.length];
    }

    function renderBandSpectrumSvg(title, subtitle, txs, chList, minMhz, maxMhz, recCh) {
      const W = 980, H = 225, padL = 48, padR = 18, padT = 20, padB = 34;
      const plotW = W - padL - padR, plotH = H - padT - padB;
      const xOf = (mhz) => padL + ((mhz - minMhz) / Math.max(1, maxMhz - minMhz)) * plotW;
      const yOf = (dbm) => {
        const clamped = Math.max(-96, Math.min(-25, Number(dbm || -90)));
        return padT + ((clamped - (-25)) / (-96 - (-25))) * plotH;
      };
      const baseY = yOf(-95);

      let gridSvg = '';
      for (const db of [-30, -45, -60, -75, -90]) {
        const y = yOf(db).toFixed(1);
        gridSvg += `<line x1="${padL}" y1="${y}" x2="${W - padR}" y2="${y}" stroke="rgba(148,163,184,0.14)" stroke-dasharray="3,3"/>`;
        gridSvg += `<text x="${padL - 6}" y="${(Number(y) + 3).toFixed(1)}" text-anchor="end" fill="#64748b" font-size="9.5" font-family="monospace">${db}dBm</text>`;
      }
      gridSvg += `<line x1="${padL}" y1="${baseY.toFixed(1)}" x2="${W - padR}" y2="${baseY.toFixed(1)}" stroke="rgba(148,163,184,0.35)" stroke-width="1"/>`;

      let chTicksSvg = '';
      for (const c of (chList || [])) {
        const cx = xOf(c.freqMhz);
        if (cx < padL || cx > W - padR) continue;
        const isRec = Number(c.channel) === Number(recCh);
        const col = isRec ? '#10b981' : (c.isStandardNonOverlapping ? '#38bdf8' : '#64748b');
        chTicksSvg += `<line x1="${cx.toFixed(1)}" y1="${baseY.toFixed(1)}" x2="${cx.toFixed(1)}" y2="${(baseY + 5).toFixed(1)}" stroke="${col}" stroke-width="${isRec ? 2 : 1}"/>`;
        chTicksSvg += `<text x="${cx.toFixed(1)}" y="${(baseY + 16).toFixed(1)}" text-anchor="middle" fill="${col}" font-size="${isRec ? '10' : '9'}" font-weight="${isRec || c.isStandardNonOverlapping ? '700' : '400'}" font-family="monospace">Ch${c.channel}</text>`;
        chTicksSvg += `<text x="${cx.toFixed(1)}" y="${(baseY + 26).toFixed(1)}" text-anchor="middle" fill="#475569" font-size="8" font-family="monospace">${c.freqMhz}</text>`;
      }

      // Draw weakest first so strongest peaks sit in front
      const sorted = [...(txs || [])].sort((a, b) => (a.dbm || -95) - (b.dbm || -95));
      let curvesSvg = '';
      sorted.forEach((tx, idx) => {
        const col = txColorFor(tx, idx);
        const lowX = Math.max(padL, xOf(tx.lowFreqMhz || (tx.centerFreqMhz - 10)));
        const highX = Math.min(W - padR, xOf(tx.highFreqMhz || (tx.centerFreqMhz + 10)));
        const midX = (lowX + highX) / 2;
        const topW = Math.max(8, (highX - lowX) * 0.56);
        const topL = midX - topW / 2;
        const topR = midX + topW / 2;
        const peakY = yOf(tx.dbm || -85);
        const shoulderY = Math.min(baseY, peakY + 6);
        const dPath = `M ${lowX.toFixed(1)} ${baseY.toFixed(1)} Q ${(lowX + topL) / 2} ${shoulderY.toFixed(1)} ${topL.toFixed(1)} ${peakY.toFixed(1)} L ${topR.toFixed(1)} ${peakY.toFixed(1)} Q ${(highX + topR) / 2} ${shoulderY.toFixed(1)} ${highX.toFixed(1)} ${baseY.toFixed(1)} Z`;
        const tip = `${tx.ssid || tx.bssid} (${tx.bssid}) · Ch ${tx.primaryChannel} (${tx.widthMhz || 20} MHz) · ${tx.dbm} dBm · CCI:${tx.cciCount || 0} ACI:${tx.aciCount || 0}`;
        curvesSvg += `<g><title>${esc(tip)}</title><path d="${dPath}" fill="${col}" fill-opacity="0.16" stroke="${col}" stroke-width="1.8"/></g>`;
      });

      // Label top 10 strongest non-overlapping peaks so text stays crisp
      const topLabels = [...(txs || [])].sort((a, b) => (b.dbm || -95) - (a.dbm || -95)).slice(0, 10);
      const placed = [];
      let labelsSvg = '';
      topLabels.forEach((tx, idx) => {
        const col = txColorFor(tx, idx);
        const cx = Math.max(padL + 30, Math.min(W - padR - 30, xOf(tx.centerFreqMhz || tx.primaryFreqMhz)));
        let ly = Math.max(padT + 10, yOf(tx.dbm || -85) - 6);
        for (const p of placed) {
          if (Math.abs(p.x - cx) < 68 && Math.abs(p.y - ly) < 12) ly = Math.max(padT + 9, p.y - 12);
        }
        placed.push({ x: cx, y: ly });
        const shortName = String(tx.ssid || tx.bssid).replace(/^<Hidden:\s*/i, '').replace(/>$/, '').slice(0, 16);
        labelsSvg += `<text x="${cx.toFixed(1)}" y="${ly.toFixed(1)}" text-anchor="middle" fill="${col}" font-size="9.5" font-weight="700" font-family="monospace">${esc(shortName)} (${Math.round(tx.dbm)}dBm)</text>`;
      });

      // Channel congestion pill strip
      const chStrip = (chList || []).map(c => {
        const cong = Number(c.congestionPct || 0);
        const barCol = cong >= 75 ? '#ef4444' : (cong >= 45 ? '#f59e0b' : (cong >= 20 ? '#38bdf8' : '#10b981'));
        const isRec = Number(c.channel) === Number(recCh);
        const dfsTag = c.isDfs ? '<span style="color:#a78bfa; font-size:0.63rem;">DFS</span>' : '';
        const prim = Number(c.primaryApCount || 0);
        const ov = Number(c.adjacentOverlapApCount || c.bondedOverlapApCount || 0);
        return `
          <div title="${esc((c.ssids || []).join(', ') || 'Clean channel')}" style="background:#090d16; border:1px solid ${isRec ? 'rgba(16,185,129,0.65)' : 'var(--card-border)'}; border-radius:6px; padding:5px 7px; min-width:62px; flex:1;">
            <div style="display:flex; justify-content:space-between; align-items:center; font-size:0.72rem; font-family:monospace;">
              <strong style="color:${isRec ? '#6ee7b7' : '#f8fafc'};">Ch ${c.channel}${isRec ? '★' : ''}</strong>
              ${dfsTag}
              <span style="color:${barCol}; font-weight:700;">${cong}%</span>
            </div>
            <div style="height:4px; background:rgba(255,255,255,0.07); border-radius:2px; margin:4px 0; overflow:hidden;">
              <div style="width:${Math.min(100, cong)}%; height:100%; background:${barCol};"></div>
            </div>
            <div style="font-size:0.66rem; color:var(--text-muted); font-family:monospace;">${prim} AP${prim === 1 ? '' : 's'}${ov > 0 ? ' · +' + ov + ' ovlp' : ''}</div>
          </div>
        `;
      }).join('');

      return `
        <div style="background:#060911; border:1px solid var(--card-border); border-radius:10px; padding:12px 14px;">
          <div style="display:flex; justify-content:space-between; align-items:center; flex-wrap:wrap; gap:8px; margin-bottom:6px;">
            <div>
              <strong style="font-size:0.88rem; color:#f8fafc;">${esc(title)}</strong>
              <span style="font-size:0.75rem; color:var(--text-muted); margin-left:8px;">${esc(subtitle)}</span>
            </div>
            <span class="badge badge-success" style="font-family:monospace; font-size:0.72rem;">★ Best Channel: Ch ${esc(recCh)}</span>
          </div>
          <svg viewBox="0 0 ${W} ${H}" style="width:100%; height:auto; display:block; background:#090d16; border-radius:8px; border:1px solid rgba(255,255,255,0.05);">
            ${gridSvg}
            ${curvesSvg}
            ${labelsSvg}
            ${chTicksSvg}
          </svg>
          <div style="display:flex; flex-wrap:wrap; gap:6px; margin-top:8px;">
            ${chStrip}
          </div>
        </div>
      `;
    }

    function renderWifiSpectrum(data) {
      const container = document.getElementById('wifiSpectrumContainer');
      if (!container) return;
      const spec = (data && data.spectrum) || {};
      const txs = spec.transmitters || [];
      const ch24 = spec.channels24G || [];
      const ch5 = spec.channels5G || [];
      const recs = spec.recommendations || {};
      const counts = spec.bandCounts || {};
      const c24 = counts['2.4 GHz'] != null ? counts['2.4 GHz'] : txs.filter(t => t.band === '2.4 GHz').length;
      const c5 = counts['5 GHz'] != null ? counts['5 GHz'] : txs.filter(t => t.band === '5 GHz').length;
      const c6 = counts['6 GHz'] != null ? counts['6 GHz'] : txs.filter(t => t.band === '6 GHz').length;

      const bcBadge = document.getElementById('specBandCountsBadge');
      if (bcBadge) bcBadge.textContent = `${txs.length} BSSIDs (${c24} × 2.4G · ${c5} × 5G${c6 > 0 ? ' · ' + c6 + ' × 6G' : ''})`;

      const rec24 = recs.best24GhzChannel || 1;
      const rec5 = recs.best5Ghz20MhzChannel || 36;
      const blk80 = recs.best5Ghz80MhzBlock ? ` (80MHz Ch ${recs.best5Ghz80MhzBlock.channels})` : '';
      const recBadge = document.getElementById('specCleanRecBadge');
      if (recBadge) recBadge.textContent = `★ Cleanest: 2.4G Ch ${rec24} · 5G Ch ${rec5}${blk80}`;

      const aciWarn = document.getElementById('specAciWarnBadge');
      const nonStd = spec.nonStandard24GhzAps || [];
      if (aciWarn) {
        if (nonStd.length > 0) {
          aciWarn.style.display = 'inline-flex';
          aciWarn.textContent = `⚠ ${nonStd.length} Non-Standard 2.4G ACI AP${nonStd.length === 1 ? '' : 's'} (Ch ${[...new Set(nonStd.map(a => a.channel))].join(',')})`;
          aciWarn.title = nonStd.map(a => `${a.ssid} (Ch ${a.channel}, ${a.dbm} dBm)`).join(' · ');
        } else {
          aciWarn.style.display = 'none';
        }
      }

      if (txs.length === 0) {
        container.innerHTML = '<div style="padding:18px; text-align:center; color:var(--text-muted);">No RF transmitters in spectrum cache yet. Click "Quick Beacon Scan" or "Re-Test All Networks".</div>';
        return;
      }

      const tx24 = txs.filter(t => t.band === '2.4 GHz');
      const tx5 = txs.filter(t => t.band === '5 GHz');
      let html = '';
      if (spectrumBandMode === 'dual' || spectrumBandMode === '2.4') {
        html += renderBandSpectrumSvg(
          '2.4 GHz ISM Band Spectrum (2400–2484 MHz · Channels 1–11)',
          `${tx24.length} transmitters · Standard non-overlapping: Ch 1, 6, 11 (22 MHz OFDM/DSSS masks)`,
          tx24, ch24, 2400, 2484, rec24
        );
      }
      if (spectrumBandMode === 'dual' || spectrumBandMode === '5') {
        html += renderBandSpectrumSvg(
          '5 GHz U-NII-1 / 2A (DFS) / 2C (DFS) / 3 Spectrum (5160–5845 MHz · Channels 36–165)',
          `${tx5.length} transmitters · 20/40/80/160 MHz VHT/HE bonded channel envelopes`,
          tx5, ch5, 5160, 5845, rec5
        );
      }
      container.innerHTML = html;
    }

    function gradeBadgeStyle(grade) {
      if (grade === 'A+' || grade === 'A') return 'background:rgba(16,185,129,0.22); color:#6ee7b7; border:1px solid rgba(16,185,129,0.45);';
      if (grade === 'B') return 'background:rgba(56,189,248,0.22); color:#7dd3fc; border:1px solid rgba(56,189,248,0.45);';
      if (grade === 'C') return 'background:rgba(245,158,11,0.22); color:#fcd34d; border:1px solid rgba(245,158,11,0.45);';
      return 'background:rgba(239,68,68,0.22); color:#fca5a5; border:1px solid rgba(239,68,68,0.45);';
    }

    function sevColor(sev) {
      if (sev === 'pass') return '#10b981';
      if (sev === 'info') return '#38bdf8';
      if (sev === 'warning') return '#f59e0b';
      if (sev === 'high' || sev === 'critical') return '#ef4444';
      return '#94a3b8';
    }

    let rfAuditInFlight = false;
    let rfAuditStartMs = 0;
    let rfAuditTimer = null;
    let expandedSsidsSet = new Set();
    let lastRenderedTimestamp = '';
    let deliverablePreviewLoadedTs = '';

    const RF_STAGE_DEFS = [
      { stage: 1, id: 'SCAN', title: 'Multi-Radio Scan' },
      { stage: 2, id: 'LOG_SCAN', title: 'Log Scan Telemetry' },
      { stage: 3, id: 'PRIORITIZE', title: 'Gattrose Prioritize' },
      { stage: 4, id: 'LOG_PRIORITIZE', title: 'Log Priority Queue' },
      { stage: 5, id: 'AUDIT_RANDOM_MAC', title: 'Audit (Random MAC #1)' },
      { stage: 6, id: 'LOG_AUDIT', title: 'Log Posture & WPS/PMKID' },
      { stage: 7, id: 'JOIN_NEW_RANDOM_MAC', title: 'Join & Speed (MAC #2)' },
      { stage: 8, id: 'DELIVERABLE_MD_PDF', title: 'Build Client MD & PDF' },
      { stage: 9, id: 'IDEMPOTENT_REPEAT', title: 'Idempotent Verify' }
    ];

    function startWebAuditTicker(labelPrefix) {
      rfAuditInFlight = true;
      rfAuditStartMs = Date.now();
      if (rfAuditTimer) clearInterval(rfAuditTimer);
      const tick = () => {
        const elapsedS = ((Date.now() - rfAuditStartMs) / 1000).toFixed(1);
        const stageIdx = Math.min(8, Math.floor((Date.now() - rfAuditStartMs) / 650));
        const curStage = RF_STAGE_DEFS[stageIdx];
        const badge = document.getElementById('testNetsLastRunBadge');
        if (badge) {
          badge.style.background = 'rgba(245,158,11,0.22)';
          badge.style.color = '#fcd34d';
          badge.style.border = '1px solid rgba(245,158,11,0.75)';
          badge.textContent = `⚡ WORKING · Stage ${curStage.stage}/9: ${curStage.title} (${elapsedS}s elapsed)…`;
        }
        const btnAct = document.getElementById('btnActiveAudit');
        if (btnAct) {
          btnAct.textContent = `⏳ Stage ${curStage.stage}/9 (${elapsedS}s)…`;
        }
        const wfBar = document.getElementById('rfWorkflowPipelineBar');
        if (wfBar) {
          wfBar.style.borderColor = 'rgba(245,158,11,0.75)';
          const pills = RF_STAGE_DEFS.map((s, idx) => {
            if (idx < stageIdx) {
              return `<span style="background:rgba(16,185,129,0.18); color:#6ee7b7; border:1px solid rgba(16,185,129,0.45); padding:3px 8px; border-radius:6px; font-weight:700;">✓ ${s.stage}.${s.id}</span>`;
            } else if (idx === stageIdx) {
              return `<span style="background:rgba(245,158,11,0.28); color:#fde68a; border:1px solid #f59e0b; padding:3px 9px; border-radius:6px; font-weight:800; box-shadow:0 0 10px rgba(245,158,11,0.35);">⚡ ${s.stage}.${s.id} (${elapsedS}s)</span>`;
            } else {
              return `<span style="background:rgba(255,255,255,0.04); color:#64748b; border:1px solid rgba(255,255,255,0.08); padding:3px 8px; border-radius:6px;">○ ${s.stage}.${s.id}</span>`;
            }
          }).join(' <span style="color:#475569;">➔</span> ');
          wfBar.innerHTML = `<div style="display:flex; align-items:center; justify-content:space-between; flex-wrap:wrap; gap:8px;"><div><strong style="color:#fcd34d;">⚡ EXECUTING 9-STAGE PIPELINE (${esc(labelPrefix)}):</strong> &nbsp;${pills}</div></div>`;
        }
      };
      tick();
      rfAuditTimer = setInterval(tick, 250);
    }

    function stopWebAuditTicker() {
      rfAuditInFlight = false;
      if (rfAuditTimer) {
        clearInterval(rfAuditTimer);
        rfAuditTimer = null;
      }
      const btnAct = document.getElementById('btnActiveAudit');
      if (btnAct) {
        btnAct.textContent = '⚡ Run 9-Stage Full Audit';
      }
    }

    async function loadWebDeliverablePreview() {
      const pre = document.getElementById('rfWebDeliverablePreview');
      const meta = document.getElementById('rfWebDeliverableMeta');
      if (!pre) return;
      try {
        const res = await fetch('/api/v1/test-networks/deliverable.md');
        if (!res.ok) {
          pre.textContent = 'Client deliverable report not generated yet. Click "⚡ Run 9-Stage Full Audit" above.';
          return;
        }
        const text = await res.text();
        pre.textContent = text;
        if (meta && lastTestNetData && lastTestNetData.deliverables) {
          const d = lastTestNetData.deliverables;
          const pdfKb = d.pdfBytes ? Math.round(d.pdfBytes / 1024) : 0;
          const mdKb = d.markdownBytes ? Math.round(d.markdownBytes / 1024) : Math.round(text.length / 1024);
          meta.textContent = `Generated at ${lastTestNetData.completedAt || lastTestNetData.timestamp || 'latest run'} · PDF: ${pdfKb} KB · Markdown: ${mdKb} KB`;
        }
      } catch (e) {
        pre.textContent = 'Error loading deliverable preview: ' + e.message;
      }
    }

    async function fetchTestNetworks(force = false) {
      if (rfAuditInFlight && !force) return;
      try {
        const res = await fetch('/api/v1/test-networks');
        if (!res.ok) return;
        const data = await res.json();
        lastTestNetData = data;
        renderTestNetworks(data, force);
      } catch (e) {
        console.error('fetchTestNetworks failed:', e);
      }
    }

    let rfAllDetailsExpanded = false;
    function switchRfSubView(view) {
      const sNet = document.getElementById('rfSectionNetworks');
      const sDel = document.getElementById('rfSectionDeliverables');
      const sSpec = document.getElementById('rfSectionSpectrum');
      const sLed = document.getElementById('rfSectionLedger');
      if (sNet) sNet.style.display = (view === 'networks' || view === 'all') ? 'flex' : 'none';
      if (sDel) sDel.style.display = (view === 'deliverables' || view === 'all') ? 'flex' : 'none';
      if (sSpec) sSpec.style.display = (view === 'spectrum' || view === 'all') ? 'flex' : 'none';
      if (sLed) sLed.style.display = (view === 'ledger' || view === 'all') ? 'flex' : 'none';
      ['Networks', 'Deliverables', 'Spectrum', 'Ledger', 'All'].forEach(k => {
        const b = document.getElementById('rfSubBtn' + k);
        if (b) b.classList.toggle('active', k.toLowerCase() === view);
      });
      if (view === 'deliverables' || view === 'all') {
        loadWebDeliverablePreview();
      }
    }

    function toggleAllRfDetails() {
      rfAllDetailsExpanded = !rfAllDetailsExpanded;
      const btn = document.getElementById('btnToggleExpandCards');
      if (btn) btn.textContent = rfAllDetailsExpanded ? '↕ Collapse All Details' : '↕ Expand All Details';
      document.querySelectorAll('#testNetworksGrid details.rf-details').forEach(d => {
        d.open = rfAllDetailsExpanded;
        const ssid = d.getAttribute('data-ssid');
        if (ssid) {
          if (rfAllDetailsExpanded) expandedSsidsSet.add(ssid);
          else expandedSsidsSet.delete(ssid);
        }
      });
    }

    function applyRfWebFilters() {
      if (lastTestNetData) renderTestNetworks(lastTestNetData, true);
    }

    function countUp(el, target, suffix = '', duration = 700) {
      if (!el) return;
      const start = performance.now();
      const from = 0;
      const step = (ts) => {
        const p = Math.min(1, (ts - start) / duration);
        const eased = 1 - Math.pow(1 - p, 3);
        el.textContent = Math.round(from + (target - from) * eased) + suffix;
        if (p < 1) requestAnimationFrame(step);
      };
      requestAnimationFrame(step);
    }

    let lastRadarTimestamp = '';
    function renderLiveRadar(nets, data) {
      const host = document.getElementById('rfLiveRadar');
      if (!host) return;
      const ts = data.timestamp || data.completedAt || '';
      if (ts && ts === lastRadarTimestamp && document.getElementById('bfxRadarAps')) return;
      lastRadarTimestamp = ts;
      const summary = data.summary || {};
      const blips = nets.slice(0, 26).map(n => {
        const b = (n.primaryBssid || (n.bssids && n.bssids[0] && n.bssids[0].bssid) || n.ssid || 'x');
        let h = 0;
        for (let i = 0; i < b.length; i++) h = (h * 31 + b.charCodeAt(i)) >>> 0;
        const angle = h % 360;
        const score = Math.max(0, Math.min(100, Number(n.score || 0)));
        const rad = 18 + (score / 100) * 76;
        const x = 110 + rad * Math.cos(angle * Math.PI / 180);
        const y = 110 + rad * Math.sin(angle * Math.PI / 180);
        const col = score >= 85 ? '#10b981' : (score >= 70 ? '#38bdf8' : (score >= 50 ? '#f59e0b' : '#ef4444'));
        return `<circle class="bfx-blip" cx="${x.toFixed(1)}" cy="${y.toFixed(1)}" r="4" fill="${col}" style="animation-delay:${(h % 2400) / 1000}s" opacity="0.85"><title>${esc(n.ssid || b)} · score ${score}</title></circle>`;
      }).join('');
      const wpa3 = Number(summary.wpa3Count || 0);
      const wps = Number(summary.wpsEnabledCount || 0);
      const pskOk = Number(summary.pskPassedCount || 0);
      const clients = Number(summary.totalClientsCount || 0);
      const apCount = nets.length;
      host.innerHTML = `
        <div style="position:relative; z-index:1; display:flex; align-items:center; gap:22px; flex-wrap:wrap;">
          <svg width="220" height="220" viewBox="0 0 220 220" style="flex:0 0 auto; filter:drop-shadow(0 0 10px rgba(56,189,248,0.25));">
            <circle cx="110" cy="110" r="96" fill="rgba(9,13,22,0.55)" stroke="rgba(56,189,248,0.35)" stroke-width="1"/>
            <circle cx="110" cy="110" r="70" fill="none" stroke="rgba(56,189,248,0.22)" stroke-width="1"/>
            <circle cx="110" cy="110" r="44" fill="none" stroke="rgba(56,189,248,0.18)" stroke-width="1"/>
            <line x1="110" y1="14" x2="110" y2="206" stroke="rgba(56,189,248,0.10)"/>
            <line x1="14" y1="110" x2="206" y2="110" stroke="rgba(56,189,248,0.10)"/>
            <g class="bfx-radar-sweep">
              <path d="M110,110 L110,14 A96,96 0 0 1 206,110 Z" fill="rgba(56,189,248,0.16)" stroke="rgba(56,189,248,0.6)" stroke-width="1"/>
            </g>
            ${blips}
            <circle cx="110" cy="110" r="5" fill="#f8fafc"><animate attributeName="r" values="4;7;4" dur="1.8s" repeatCount="indefinite"/></circle>
          </svg>
          <div style="flex:1; min-width:250px;">
            <div style="display:flex; align-items:center; gap:8px; font-weight:800; color:#7dd3fc; font-size:0.82rem; letter-spacing:0.4px;">
              <span style="width:9px; height:9px; border-radius:50%; background:#38bdf8; box-shadow:0 0 8px #38bdf8;"></span>
              LIVE RF AUDIT — ${esc(data.activeMode || 'all')} mode · ${esc(data.activeAuditorNode || 'auto')} node
            </div>
            <div style="display:flex; gap:22px; margin-top:10px; flex-wrap:wrap; font-family:monospace;">
              <div><div style="font-size:1.5rem; font-weight:900; color:#f8fafc;" id="bfxRadarAps">0</div><div style="font-size:0.62rem; color:#94a3b8; text-transform:uppercase;">APs on scope</div></div>
              <div><div style="font-size:1.5rem; font-weight:900; color:#10b981;" id="bfxRadarWpa3">0</div><div style="font-size:0.62rem; color:#94a3b8; text-transform:uppercase;">WPA3</div></div>
              <div><div style="font-size:1.5rem; font-weight:900; color:#f59e0b;" id="bfxRadarWps">0</div><div style="font-size:0.62rem; color:#94a3b8; text-transform:uppercase;">WPS on</div></div>
              <div><div style="font-size:1.5rem; font-weight:900; color:#a78bfa;" id="bfxRadarPsk">0</div><div style="font-size:0.62rem; color:#94a3b8; text-transform:uppercase;">PSK verified</div></div>
              <div><div style="font-size:1.5rem; font-weight:900; color:#38bdf8;" id="bfxRadarClients">0</div><div style="font-size:0.62rem; color:#94a3b8; text-transform:uppercase;">Clients</div></div>
            </div>
          </div>
        </div>`;
      countUp(document.getElementById('bfxRadarAps'), apCount);
      countUp(document.getElementById('bfxRadarWpa3'), wpa3);
      countUp(document.getElementById('bfxRadarWps'), wps);
      countUp(document.getElementById('bfxRadarPsk'), pskOk);
      countUp(document.getElementById('bfxRadarClients'), clients);
    }

    function renderTestNetworks(data, forceRenderGrid = false) {
      if (!data) return;
      const summary = data.summary || {};
      const nets = data.networks || [];
      const hw = data.hardware || {};
      renderLiveRadar(nets, data);

      // Top summary stat card
      const statVal = document.getElementById('statTestNets');
      const statSub = document.getElementById('statTestNetsSub');
      if (statVal) {
        statVal.textContent = nets.length + ' SSIDs · Avg ' + (summary.averageScore != null ? summary.averageScore : '—');
      }
      if (statSub) {
        const wpa3 = summary.wpa3Count || 0;
        const chg = summary.changedCount || 0;
        statSub.textContent = `${wpa3} WPA3 · ${summary.pmfRequiredCount || 0} PMF-Req${chg > 0 ? ' · ' + chg + ' changed!' : ''}`;
      }

      const lastBadge = document.getElementById('testNetsLastRunBadge');
      if (lastBadge && !rfAuditInFlight) {
        const dtStr = data.timestamp ? new Date(data.timestamp).toLocaleTimeString() : 'just now';
        const secElapsed = data.elapsedMs ? (data.elapsedMs / 1000).toFixed(1) + 's' : '0.4s';
        lastBadge.style.background = 'rgba(16,185,129,0.16)';
        lastBadge.style.color = '#6ee7b7';
        lastBadge.style.border = '1px solid rgba(16,185,129,0.55)';
        lastBadge.textContent = `🟢 ENGINE READY · Last Run: ${dtStr} (${secElapsed}) · ${nets.length} SSIDs · Deliverables Ready`;
      }

      // Render Hardware Matrix
      const hwGrid = document.getElementById('rfHardwareGrid');
      const hwBadge = document.getElementById('rfHwSummaryBadge');
      if (hwGrid) {
        const items = [hw.ax210, hw.rt3070, hw.bt_hci0, hw.bt_hci1].filter(Boolean);
        const okCount = items.filter(x => x.ok).length;
        if (hwBadge) {
          hwBadge.textContent = `${okCount} / ${items.length || 4} Clean-Room Drivers Active`;
          hwBadge.className = 'badge ' + (okCount === items.length && items.length > 0 ? 'badge-success' : 'badge-warning');
        }
        const wcMap = {};
        ((data.wirelessCards && data.wirelessCards.cards) || []).forEach(c => { wcMap[c.id] = c; });
        hwGrid.innerHTML = items.map(d => {
          const isWifi = !!d.monInterface;
          const statusDot = d.ok ? '<span style="color:var(--success);">● PASS</span>' : '<span style="color:var(--danger);">● CHECK</span>';
          const mods = (d.cleanroomModules || []).join(', ') || 'none';
          const wc = wcMap[d.interface === 'wlp1s0' ? 'ax210' : (d.interface === 'wlx0024a5219bbb' ? 'rt3070' : '')];
          const roleLine = wc
            ? `<div style="font-size:0.72rem; color:#fcd34d; margin-top:3px;">Role: <strong>${esc(wc.role)}</strong> (Cap ${esc(wc.capabilityScore)}/100) · ${wc.uplinkProtected ? '<span style="color:#38bdf8;">🛡 Uplink Protected</span>' : '<span style="color:#6ee7b7;">✓ Dedicated Auditor</span>'}</div>`
            : '';
          const detail = isWifi
            ? `Managed: <code>${esc(d.interface)}</code> · Monitor: <code>${esc(d.monInterface)}</code> (${d.monUp ? 'UP/803' : 'DOWN'})`
            : `HCI: <code>${esc(d.interface)}</code> · Address: <code>${esc(d.address || 'N/A')}</code> (${d.up ? 'UP RUNNING' : 'DOWN'})`;
          return `
            <div style="background:#090d16; border:1px solid var(--card-border); border-radius:8px; padding:12px;">
              <div style="display:flex; justify-content:space-between; align-items:center; margin-bottom:4px;">
                <strong style="font-size:0.84rem; color:#f8fafc;">${esc(d.name || d.interface)}</strong>
                <span style="font-size:0.75rem; font-weight:700;">${statusDot}</span>
              </div>
              <div style="font-size:0.76rem; color:var(--text-muted); margin-bottom:4px;">${detail}</div>
              <div style="font-size:0.73rem; color:var(--accent); font-family:monospace;">ko: ${esc(mods)}</div>
              ${roleLine}
            </div>
          `;
        }).join('');
      }

      // Render Tracked Patterns
      const patList = document.getElementById('testNetPatternsList');
      const patterns = (data.config && data.config.patterns) || [];
      if (patList) {
        patList.innerHTML = patterns.map(p => `<span class="badge" style="background:#090d16; border:1px solid var(--card-border); font-family:monospace;">${esc(p)}</span>`).join('');
      }

      // Render Wi-Fi Spectrum Analyzer
      renderWifiSpectrum(data);

      // Render Graphic Radial Gauges & Security/Band Distribution Strip
      const gDash = document.getElementById('rfGraphicDashboard');
      if (gDash) {
        let totPost = 0, totGat = 0, totFft = 0, fftCnt = 0;
        let wpa3Only = 0, wpa2Trans = 0, wpa2Only = 0, openWps = 0;
        nets.forEach(n => {
          totPost += Number(n.score || 0);
          totGat += Number(n.smoothedAttackScore != null ? n.smoothedAttackScore : (n.attackScore || 0));
          if (n.signalQuality && n.signalQuality.stabilityScore != null) {
            totFft += Number(n.signalQuality.stabilityScore);
            fftCnt++;
          }
          const s = String(n.security || '').toUpperCase();
          if (s.includes('OPEN') || s.includes('WEP') || n.wps) openWps++;
          else if (s.includes('WPA3') && s.includes('WPA2')) wpa2Trans++;
          else if (s.includes('WPA3') || s.includes('SAE')) wpa3Only++;
          else wpa2Only++;
        });
        const avgP = nets.length ? Math.round(totPost / nets.length) : 0;
        const avgG = nets.length ? (totGat / nets.length).toFixed(1) : '0.0';
        const avgF = fftCnt ? Math.round(totFft / fftCnt) : 86;
        const spec = data.spectrum || {};
        const bc = spec.bandCounts || {};
        const tx24 = bc['2.4 GHz'] != null ? bc['2.4 GHz'] : 0;
        const tx5 = bc['5 GHz'] != null ? bc['5 GHz'] : 0;
        const tx6 = bc['6 GHz'] != null ? bc['6 GHz'] : 0;
        const recs = spec.recommendations || {};
        const best24 = recs.best24GhzChannel || 1;
        const best5 = recs.best5Ghz20MhzChannel || 36;

        const svgRadial = (val, textVal, label, col) => {
          const r = 26, c = 2 * Math.PI * r;
          const pct = Math.max(0, Math.min(100, Number(val))) / 100;
          const dash = (c * 0.75 * pct).toFixed(1);
          const totalArc = (c * 0.75).toFixed(1);
          return `
            <div style="display:flex; flex-direction:column; align-items:center; min-width:88px;">
              <svg width="72" height="66" viewBox="0 0 72 66">
                <circle cx="36" cy="36" r="${r}" fill="none" stroke="#1e293b" stroke-width="6" stroke-dasharray="${totalArc} ${c.toFixed(1)}" stroke-linecap="round" transform="rotate(135 36 36)"/>
                <circle cx="36" cy="36" r="${r}" fill="none" stroke="${col}" stroke-width="6" stroke-dasharray="${dash} ${c.toFixed(1)}" stroke-linecap="round" transform="rotate(135 36 36)"/>
                <text x="36" y="40" text-anchor="middle" fill="#f8fafc" font-size="13" font-weight="800" font-family="monospace">${esc(textVal)}</text>
              </svg>
              <span style="font-size:0.65rem; font-weight:700; color:#94a3b8; text-transform:uppercase; margin-top:-4px;">${esc(label)}</span>
            </div>
          `;
        };
        const pCol = avgP >= 85 ? '#10b981' : (avgP >= 70 ? '#38bdf8' : (avgP >= 50 ? '#f59e0b' : '#ef4444'));
        const gCol = Number(avgG) >= 65 ? '#ef4444' : (Number(avgG) >= 35 ? '#f59e0b' : '#38bdf8');
        const totSec = Math.max(1, wpa3Only + wpa2Trans + wpa2Only + openWps);
        const totBand = Math.max(1, tx24 + tx5 + tx6);

        gDash.innerHTML = `
          <div style="display:flex; align-items:center; justify-content:space-between; flex-wrap:wrap; gap:18px;">
            <div style="display:flex; align-items:center; gap:14px;">
              ${svgRadial(avgP, avgP, 'Avg Posture', pCol)}
              ${svgRadial(avgG, avgG, 'Gattrose', gCol)}
              ${svgRadial(avgF, avgF + '%', 'FFT Stability', '#34d399')}
            </div>
            <div style="flex:1; min-width:280px; display:flex; flex-direction:column; gap:10px;">
              <div>
                <div style="display:flex; justify-content:space-between; font-size:0.74rem; color:#cbd5e1; margin-bottom:4px; font-weight:600;">
                  <span>🔐 Security Posture Distribution</span>
                  <span style="font-family:monospace; font-size:0.71rem;">
                    <span style="color:#10b981;">● WPA3: ${wpa3Only}</span> &nbsp;
                    <span style="color:#38bdf8;">● WPA2/3: ${wpa2Trans}</span> &nbsp;
                    <span style="color:#6366f1;">● WPA2: ${wpa2Only}</span> &nbsp;
                    <span style="color:#ef4444;">● Open/WPS: ${openWps}</span>
                  </span>
                </div>
                <div style="display:flex; height:11px; background:#090d16; border-radius:6px; overflow:hidden; border:1px solid rgba(255,255,255,0.06);">
                  <div style="width:${(wpa3Only / totSec * 100).toFixed(1)}%; background:#10b981;" title="WPA3-SAE: ${wpa3Only}"></div>
                  <div style="width:${(wpa2Trans / totSec * 100).toFixed(1)}%; background:#38bdf8;" title="WPA2/WPA3 Transition: ${wpa2Trans}"></div>
                  <div style="width:${(wpa2Only / totSec * 100).toFixed(1)}%; background:#6366f1;" title="WPA2-PSK: ${wpa2Only}"></div>
                  <div style="width:${(openWps / totSec * 100).toFixed(1)}%; background:#ef4444;" title="Open / WPS: ${openWps}"></div>
                </div>
              </div>
              <div>
                <div style="display:flex; justify-content:space-between; font-size:0.74rem; color:#cbd5e1; margin-bottom:4px; font-weight:600;">
                  <span>📻 Tri-Band Radio Occupancy</span>
                  <span style="font-family:monospace; font-size:0.71rem;">
                    <span style="color:#38bdf8;">● 2.4G: ${tx24} (★Ch ${best24})</span> &nbsp;
                    <span style="color:#a78bfa;">● 5G: ${tx5} (★Ch ${best5})</span> &nbsp;
                    <span style="color:#10b981;">● 6G: ${tx6}</span>
                  </span>
                </div>
                <div style="display:flex; height:11px; background:#090d16; border-radius:6px; overflow:hidden; border:1px solid rgba(255,255,255,0.06);">
                  <div style="width:${(tx24 / totBand * 100).toFixed(1)}%; background:#38bdf8;"></div>
                  <div style="width:${(tx5 / totBand * 100).toFixed(1)}%; background:#a78bfa;"></div>
                  <div style="width:${(tx6 / totBand * 100).toFixed(1)}%; background:#10b981;"></div>
                </div>
              </div>
            </div>
          </div>
        `;
      }

      // Render 9-Stage Idempotent Workflow Pipeline Strip & Populate 9-Stage Pipeline Table
      const wfBar = document.getElementById('rfWorkflowPipelineBar');
      const wfRaw = data.workflowPipeline;
      const stagesList = Array.isArray(wfRaw) ? wfRaw : ((wfRaw && wfRaw.stages) || RF_STAGE_DEFS);
      const wcObj = data.wirelessCards || {};
      const delivObj = data.deliverables || {};
      const activeNodeVal = (!Array.isArray(wfRaw) && wfRaw && wfRaw.activeAuditorNode) || wcObj.activeAuditorNode || (data.config && data.config.activeAuditorNode) || 'auto';
      const nodeSel = document.getElementById('webActiveNodeSelect');
      if (nodeSel && nodeSel.value !== activeNodeVal) nodeSel.value = activeNodeVal;

      if (wfBar && !rfAuditInFlight) {
        wfBar.style.borderColor = 'rgba(16,185,129,0.42)';
        const stageHtml = stagesList.map((s, sIdx) => {
          const stNum = s.stage || s.step || (sIdx + 1);
          const stId = s.id || s.name || '';
          const tip = s.summary || s.detail || s.title || stId;
          return `<span title="${esc(tip)}" style="background:rgba(16,185,129,0.14); color:#6ee7b7; border:1px solid rgba(16,185,129,0.4); padding:3px 8px; border-radius:6px; font-weight:700; cursor:help;">✓ ${esc(stNum)}.${esc(stId)}</span>`;
        }).join(' <span style="color:#64748b;">➔</span> ');
        const pdfKb = delivObj.pdfBytes ? Math.round(delivObj.pdfBytes / 1024) : 0;
        const mdKb = delivObj.markdownBytes ? Math.round(delivObj.markdownBytes / 1024) : 0;
        const delivBadge = (pdfKb > 0 || mdKb > 0)
          ? ` &nbsp;·&nbsp; <a href="/api/v1/test-networks/deliverable.pdf" target="_blank" style="color:#6ee7b7; font-weight:700; text-decoration:underline;">📄 PDF (${pdfKb} KB)</a> &amp; <a href="/api/v1/test-networks/deliverable.md" target="_blank" style="color:#7dd3fc; font-weight:700; text-decoration:underline;">📝 MD (${mdKb} KB)</a>`
          : '';
        const joinedNetsList = nets.filter(n => (n.joinAudit && n.joinAudit.dhcpOk) || n.pskAuthResult === 'VERIFIED' || n.pskAuthResult === 'PASS');
        const liveJoinsBanner = joinedNetsList.length > 0 ? `
          <div style="margin-top:8px; padding-top:8px; border-top:1px solid rgba(16,185,129,0.28); display:flex; flex-direction:column; gap:5px;">
            ${joinedNetsList.map(jn => {
              const ja = jn.joinAudit || {};
              const dh = ja.dhcp || jn.dhcpInfo || {};
              const sp = ja.speedTest || jn.speedTest || {};
              const is = ja.isp || jn.ispInfo || {};
              const whenTs = ja.testedAt || jn.completedAt || data.completedAt || 'Live';
              const pMac = ja.probeRandomMac || jn.probeRandomMac || '—';
              const jMac = ja.joinRandomMac || jn.joinRandomMac || ja.randomMac || '—';
              return `<div style="font-size:0.76rem; color:#f8fafc;">
                <span class="badge badge-success" style="margin-right:6px;">🔑 LIVE PSK JOIN VERIFIED</span>
                <strong style="color:#6ee7b7; font-size:0.84rem;">${esc(jn.ssid)}</strong>
                &nbsp;·&nbsp; <strong>When:</strong> <code style="color:#7dd3fc;">${esc(whenTs)}</code>
                &nbsp;·&nbsp; <strong>Radio:</strong> <code>${esc(ja.interface || 'en1')}</code> (<code>${esc(ja.bssid || '—')}</code> @ ${esc(ja.freq || 5745)} MHz)
                &nbsp;·&nbsp; <strong>MACs:</strong> <code>${esc(pMac)}</code> ➔ <code style="color:#6ee7b7;">${esc(jMac)}</code>
                &nbsp;·&nbsp; <strong>DHCP IP:</strong> <code>${esc(dh.ip || '—')}</code> (GW <code>${esc(dh.gateway || '—')}</code>)
                &nbsp;·&nbsp; <strong>Speed:</strong> <strong style="color:#38bdf8;">↓ ${esc(sp.downloadMbps != null ? sp.downloadMbps : '—')} / ↑ ${esc(sp.uploadMbps != null ? sp.uploadMbps : '—')} Mbps</strong> (${esc(sp.wanPingMs || '—')} ms)
                &nbsp;·&nbsp; <strong>WAN:</strong> <strong style="color:#6ee7b7;">${esc(is.wanIp || '—')}</strong> (${esc(is.isp || is.org || 'ISP')})
              </div>`;
            }).join('')}
          </div>
        ` : '';
        wfBar.innerHTML = `
          <div style="display:flex; justify-content:space-between; align-items:center; flex-wrap:wrap; gap:8px;">
            <div style="line-height:1.8;"><strong>📡 Active Node:</strong> <span style="color:#38bdf8; font-weight:700;">${esc(wcObj.activeAuditorNodeLabel || activeNodeVal)}</span> &nbsp;|&nbsp; <strong>🔁 9-Stage Pipeline:</strong> ${stageHtml}${delivBadge}</div>
          </div>
          ${liveJoinsBanner}
        `;
      }

      // Populate 9-Stage Pipeline Table in Deliverables Sub-View
      const pipeTbody = document.getElementById('rfWebPipelineTableBody');
      if (pipeTbody) {
        pipeTbody.innerHTML = stagesList.map((s, sIdx) => {
          const stNum = s.stage || s.step || (sIdx + 1);
          const tsOrSer = s.timestamp || (s.serial ? `${s.serial} · ${s.elapsedMs != null ? s.elapsedMs + ' ms' : ''}` : (data.completedAt || data.timestamp || '-'));
          return `
            <tr>
              <td style="font-family:monospace; font-weight:800; color:#38bdf8;">Stage #${esc(stNum)}</td>
              <td><strong>${esc(s.title || s.id || '')}</strong><div style="font-size:0.7rem; font-family:monospace; color:var(--text-muted);">${esc(s.id || '')}</div></td>
              <td><span class="badge badge-success">✓ ${esc((s.status || 'completed').toUpperCase())}</span></td>
              <td style="font-family:monospace; font-size:0.75rem; color:var(--text-muted);">${esc(tsOrSer)}</td>
              <td style="font-size:0.79rem; color:#f8fafc;">${esc(s.summary || s.detail || 'Completed')}</td>
            </tr>
          `;
        }).join('');
      }
      if (data.timestamp && data.timestamp !== deliverablePreviewLoadedTs) {
        deliverablePreviewLoadedTs = data.timestamp;
        loadWebDeliverablePreview();
      }

      // Filter & Sort Audited Networks
      const searchVal = ((document.getElementById('rfWebSearchInput') && document.getElementById('rfWebSearchInput').value) || '').trim().toLowerCase();
      const filterMode = (document.getElementById('rfWebFilterSelect') && document.getElementById('rfWebFilterSelect').value) || 'all';
      const sortMode = (document.getElementById('rfWebSortSelect') && document.getElementById('rfWebSortSelect').value) || 'signal';

      const filteredNets = nets.filter(n => {
        if (searchVal) {
          const hay = [
            n.ssid, n.security, n.grade, n.manufacturer,
            (n.deviceFingerprint && n.deviceFingerprint.deviceType) || '',
            ...((n.bssids || []).map(b => b.bssid)),
            ...((n.findings || []).map(f => (f.title || '') + ' ' + (f.detail || '')))
          ].join(' ').toLowerCase();
          if (!hay.includes(searchVal)) return false;
        }
        const secUp = (n.security || '').toUpperCase();
        const grUp = (n.grade || '').toUpperCase();
        if (filterMode === 'wpa3') return secUp.includes('WPA3') || secUp.includes('SAE');
        if (filterMode === 'wpa2') return secUp.includes('WPA2');
        if (filterMode === 'open') return secUp.includes('OPEN') || secUp.includes('WEP') || !!n.wps;
        if (filterMode === 'gradeA') return grUp.startsWith('A');
        if (filterMode === 'gradeLow') return grUp === 'C' || grUp === 'D' || grUp === 'F';
        if (filterMode === 'clients') return (n.clients && n.clients.length > 0) || (n.associatedClientCount > 0);
        return true;
      }).slice();

      filteredNets.sort((a, b) => {
        const aJoined = ((a.joinAudit && a.joinAudit.dhcpOk) || a.pskAuthResult === 'VERIFIED' || a.pskAuthResult === 'PASS') ? 1 : 0;
        const bJoined = ((b.joinAudit && b.joinAudit.dhcpOk) || b.pskAuthResult === 'VERIFIED' || b.pskAuthResult === 'PASS') ? 1 : 0;
        if (aJoined !== bJoined) return bJoined - aJoined;
        if (sortMode === 'gattrose') {
          const ga = a.smoothedAttackScore != null ? a.smoothedAttackScore : (a.attackScore || 0);
          const gb = b.smoothedAttackScore != null ? b.smoothedAttackScore : (b.attackScore || 0);
          return gb - ga;
        }
        if (sortMode === 'posture') return (b.score || 0) - (a.score || 0);
        if (sortMode === 'ssid') return String(a.ssid || '').localeCompare(String(b.ssid || ''));
        const sa = a.bestDbm != null ? a.bestDbm : (a.strongestDbm != null ? a.strongestDbm : -100);
        const sb = b.bestDbm != null ? b.bestDbm : (b.strongestDbm != null ? b.strongestDbm : -100);
        return sb - sa;
      });

      const countBadge = document.getElementById('rfWebFilteredCountBadge');
      if (countBadge) countBadge.textContent = `${filteredNets.length} / ${nets.length} SSIDs`;

      // Render Audited Networks Cards (skip background re-render if user is typing in an input inside #testNetworksGrid)
      const grid = document.getElementById('testNetworksGrid');
      const activeEl = document.activeElement;
      const userTypingInGrid = grid && activeEl && grid.contains(activeEl) && (activeEl.tagName === 'INPUT' || activeEl.tagName === 'SELECT');
      const dataUnchanged = !forceRenderGrid && data.timestamp && data.timestamp === lastRenderedTimestamp && grid && grid.children.length > 1;

      if (grid && !userTypingInGrid && !dataUnchanged) {
        lastRenderedTimestamp = data.timestamp || '';
        // Record currently open <details> before replacing HTML
        grid.querySelectorAll('details.rf-details').forEach(d => {
          const s = d.getAttribute('data-ssid');
          if (s) {
            if (d.open) expandedSsidsSet.add(s);
            else expandedSsidsSet.delete(s);
          }
        });

        if (filteredNets.length === 0) {
          grid.innerHTML = '<div class="table-container" style="padding:24px; text-align:center; color:var(--text-muted);">No matching networks found. Adjust your search/filter or click "⚡ Run 9-Stage Full Audit".</div>';
        } else {
          grid.innerHTML = filteredNets.map((n, idx) => {
            const changes = n.changes || [];
            const changesHtml = changes.length > 0 ? `
              <div style="background:rgba(245,158,11,0.14); border:1px solid rgba(245,158,11,0.45); border-radius:8px; padding:8px 12px; font-size:0.78rem; color:#fcd34d;">
                <strong>🔄 Changes Detected Since Previous Test:</strong>
                <ul style="margin:4px 0 0 18px;">
                  ${changes.map(c => `<li>${esc(c)}</li>`).join('')}
                </ul>
              </div>
            ` : '';

            const pmfBadge = n.pmf === 'required'
              ? '<span class="badge badge-success">PMF: Required</span>'
              : n.pmf === 'optional'
                ? '<span class="badge badge-warning">PMF: Optional</span>'
                : '<span class="badge badge-danger">PMF: Disabled</span>';

            const ftBadge = n.ft80211r
              ? `<span class="badge badge-accent">802.11r FT: On</span>`
              : `<span class="badge" style="background:rgba(255,255,255,0.06); color:var(--text-muted);">802.11r: Off</span>`;

            const wpsAuditObj = n.wpsAudit || {};
            const wpsPixie = !!(n.wpsPixieSusceptible || wpsAuditObj.pixieSusceptible);
            const wpsPin = !!(n.wpsPinEnabled || wpsAuditObj.pinMethodsEnabled);
            const wpsBadge = wpsPixie
              ? `<span class="badge badge-danger" title="${esc(wpsAuditObj.pixieMode || 'CVE-2014-8361')}">⚡ WPS PIXIE DUST!</span>`
              : wpsPin
                ? `<span class="badge badge-danger" title="${esc(wpsAuditObj.configMethodsLabel || 'PIN')}">WPS PIN Unlocked!</span>`
                : n.wps
                  ? '<span class="badge badge-warning">WPS: Enabled</span>'
                  : '<span class="badge badge-success">WPS: Off</span>';

            const pmkidObj = n.activePmkidProbe || {};
            const pmkidBadge = pmkidObj.tested
              ? (pmkidObj.pmkidExposed
                  ? `<span class="badge badge-warning">M1 PMKID Exposed</span>`
                  : `<span class="badge badge-success">M1: 0B PMKID</span>`)
              : `<span class="badge" style="background:rgba(255,255,255,0.06); color:var(--text-muted);">M1: Passive</span>`;

            const pskObj = n.pskVerification || n.pskAudit || {};
            const joinObj = n.joinAudit || {};
            const isVerifiedJoin = pskObj.authenticated || n.pskAuthResult === 'PASS' || n.pskAuthResult === 'VERIFIED' || pskObj.authResult === 'PASS' || !!joinObj.dhcpOk;
            const fpTag = n.pskFingerprint || pskObj.fingerprint || (isVerifiedJoin ? 'ACTIVE-UPLINK' : '');
            const joinWhen = joinObj.testedAt || n.completedAt || '';
            let pskBadge = '<span class="badge" style="background:rgba(255,255,255,0.06); color:var(--text-muted);">PSK: Not Set</span>';
            if (isVerifiedJoin) {
              pskBadge = `<span class="badge badge-success">🔑 PSK VERIFIED &amp; JOINED (${esc(fpTag)}${joinWhen ? ' · ' + esc(joinWhen.slice(11, 19)) + 'Z' : ''})</span>`;
            } else if ((pskObj.tested && pskObj.status === 'AUTH_FAILED') || n.pskAuthResult === 'MISMATCH' || pskObj.authResult === 'MISMATCH') {
              pskBadge = `<span class="badge badge-danger">🔑 PSK Rejected (#${esc(fpTag)})</span>`;
            } else if (n.pskConfigured || pskObj.configured) {
              pskBadge = `<span class="badge badge-accent">🔑 PSK Saved (#${esc(fpTag)})</span>`;
            }

            const ispObj = n.ispInfo || joinObj.isp || joinObj.ispInfo || {};
            const spdObj = n.speedTest || joinObj.speedTest || {};
            const dhcpObj = n.dhcpInfo || joinObj.dhcp || {};
            const probeMac = n.probeRandomMac || joinObj.probeRandomMac || pmkidObj.randomMac || n.randomMac || '';
            const joinMac = n.joinRandomMac || joinObj.joinRandomMac || joinObj.randomMac || '';
            const randMacBadge = (probeMac && joinMac && probeMac !== joinMac)
              ? `<span class="badge badge-accent" style="font-family:monospace;">🎭 MAC#1 ${esc(probeMac)} ➔ MAC#2 ${esc(joinMac)}</span>`
              : (probeMac || joinMac)
                ? `<span class="badge badge-accent" style="font-family:monospace;">🎭 ${esc(probeMac || joinMac)}</span>`
                : '';
            const ispBadge = ispObj.wanIp
              ? `<span class="badge badge-success">🌐 ${esc(ispObj.wanIp)} · ${esc(ispObj.isp || ispObj.org || 'ISP')}</span>`
              : '';
            const spdBadge = (spdObj.downloadMbps > 0 || spdObj.uploadMbps > 0)
              ? `<span class="badge badge-accent">🚀 ↓${esc(spdObj.downloadMbps)} / ↑${esc(spdObj.uploadMbps != null ? spdObj.uploadMbps : '—')} Mbps</span>`
              : '';

            const joinSpeedIspHtml = (isVerifiedJoin || ispObj.wanIp || spdObj.downloadMbps > 0 || dhcpObj.ip) ? `
              <div style="background:rgba(16,185,129,0.12); border:1.5px solid rgba(16,185,129,0.5); border-radius:8px; padding:10px 12px; font-size:0.76rem; display:grid; grid-template-columns:repeat(auto-fit, minmax(185px, 1fr)); gap:10px;">
                <div>
                  <div style="color:#6ee7b7; font-size:0.68rem; text-transform:uppercase; font-weight:800;">🔑 Live Join &amp; Timestamp</div>
                  <div style="font-family:monospace; color:#f8fafc;"><strong>${esc(n.ssid)}</strong> on <code>${esc(joinObj.interface || 'en1')}</code> (<code>${esc(joinObj.bssid || '—')}</code>)<br>When: <strong style="color:#7dd3fc;">${esc(joinWhen || 'Live')}</strong></div>
                </div>
                <div>
                  <div style="color:var(--text-muted); font-size:0.68rem; text-transform:uppercase; font-weight:700;">🎭 Dual Random-MAC &amp; DHCP</div>
                  <div style="font-family:monospace; color:#f8fafc;">MAC#1: <strong>${esc(probeMac || '—')}</strong> ➔ MAC#2: <strong style="color:#6ee7b7;">${esc(joinMac || '—')}</strong><br>IP: <strong>${esc(dhcpObj.ip || n.dhcpIp || '—')}</strong> (GW ${esc(dhcpObj.gateway || '—')})</div>
                </div>
                <div>
                  <div style="color:var(--text-muted); font-size:0.68rem; text-transform:uppercase; font-weight:700;">🌐 WAN IP &amp; Upstream ISP</div>
                  <div style="color:#6ee7b7; font-weight:700;">${esc(ispObj.isp || ispObj.org || '—')} (${esc(ispObj.wanIp || '—')})<br><span style="font-size:0.7rem; color:#cbd5e1;">${esc(ispObj.asn || '')} · ${esc(ispObj.city || '')}, ${esc(ispObj.region || '')}</span></div>
                </div>
                <div>
                  <div style="color:var(--text-muted); font-size:0.68rem; text-transform:uppercase; font-weight:700;">🚀 Speed &amp; Latency</div>
                  <div style="color:#38bdf8; font-weight:800;">↓ ${esc(spdObj.downloadMbps != null ? spdObj.downloadMbps : '—')} / ↑ ${esc(spdObj.uploadMbps != null ? spdObj.uploadMbps : '—')} Mbps<br><span style="font-size:0.7rem; color:#cbd5e1;">WAN Ping: ${esc(spdObj.wanPingMs || '—')}ms · GW: ${esc(spdObj.gatewayPingMs || '—')}ms</span></div>
                </div>
              </div>
            ` : '';

            const bssidList = n.bssids || [];
            const bssidRows = bssidList.map(b => {
              const sigs = b.signalsByInterface || b.radios || {};
              const axSig = sigs['wlp1s0'] != null ? `${sigs['wlp1s0']} dBm` : (b.dbm != null ? `${b.dbm} dBm` : '—');
              const rtSig = sigs['wlx0024a5219bbb'] != null ? `${sigs['wlx0024a5219bbb']} dBm` : '—';
              const pr = b.probe || {};
              const hsq = b.handshakeQuality || pr.handshakeQuality || {};
              const hsqTag = hsq.qualityScore > 0 ? ` · <span style="color:#a78bfa;">HS ${esc(hsq.qualityScore)}%</span>` : '';
              const gTag = b.smoothedAttackScore != null ? ` · <span style="color:${esc(b.scoreColorHex || '#10b981')};">${esc(b.starDisplay || '🛡')} ${esc(b.smoothedAttackScore)}</span>` : '';
              const probeStr = pr.eapolM1Seen
                ? `<span style="color:#6ee7b7;">M1 ANonce ✓ (${esc(pr.m1KeyDataBytes != null ? pr.m1KeyDataBytes + 'B' : '0B')})</span>`
                : pr.saeCommitSeen
                  ? `<span style="color:#7dd3fc;">SAE Commit ✓</span>`
                  : pr.macAclFiltered
                    ? `<span style="color:#fcd34d;">Auth Reject</span>`
                    : pr.probed
                      ? `<span style="color:var(--text-muted);">No Reply</span>`
                      : `<span style="color:var(--text-muted);">Passive</span>`;
              const bClients = (b.clients || []).length;
              return `
                <tr>
                  <td style="font-family:monospace; font-size:0.75rem; padding:5px 8px;">${esc(b.bssid)}</td>
                  <td style="font-size:0.75rem; padding:5px 8px;">${esc(b.band)} · Ch ${esc(b.channel)} (${esc(b.channelWidth || (b.widthMhz ? b.widthMhz + ' MHz' : '20 MHz'))})</td>
                  <td style="font-size:0.75rem; padding:5px 8px;">${esc((b.phyModes || [b.phy || '']).filter(Boolean).join('/'))}</td>
                  <td style="font-family:monospace; font-size:0.75rem; padding:5px 8px; color:#38bdf8;">${esc(axSig)}</td>
                  <td style="font-family:monospace; font-size:0.75rem; padding:5px 8px; color:#a78bfa;">${esc(rtSig)}</td>
                  <td style="font-family:monospace; font-size:0.73rem; padding:5px 8px;">${probeStr}${hsqTag}${gTag}${bClients > 0 ? ' · <strong style="color:#fcd34d;">' + bClients + ' STA</strong>' : ''}</td>
                </tr>
              `;
            }).join('');

            const netClients = n.clients || [];
            const clientsHtml = netClients.length > 0 ? `
              <div style="background:rgba(56,189,248,0.07); border:1px solid rgba(56,189,248,0.28); border-radius:8px; padding:7px 10px;">
                <div style="font-size:0.71rem; font-weight:700; color:#7dd3fc; text-transform:uppercase; margin-bottom:4px;">
                  📱 Observed 802.11 Clients (${netClients.length} Station${netClients.length === 1 ? '' : 's'} · ${esc(n.associatedClientCount || 0)} Associated)
                </div>
                <div style="display:flex; flex-direction:column; gap:4px;">
                  ${netClients.map(c => `
                    <div style="display:flex; justify-content:space-between; align-items:center; gap:8px; font-size:0.74rem; font-family:monospace; background:#090d16; padding:4px 8px; border-radius:5px; border:1px solid rgba(255,255,255,0.06);">
                      <span>${esc(c.icon || '📱')} <strong style="color:#f8fafc;">${esc(c.mac)}</strong> · <span style="color:#c4b5fd; font-family:sans-serif;">${esc(c.vendor || 'Unknown OUI')}</span>${c.deviceType ? ` <span style="color:#94a3b8;">(${esc(c.deviceType)})</span>` : ''}${c.randomizedMac ? ' <span style="color:#fcd34d;">[Rand]</span>' : ''}</span>
                      <span style="color:var(--text-muted);">${esc(c.band || '')} Ch ${esc(c.channel || '?')} · <strong style="color:#38bdf8;">${esc(c.dbm)} dBm</strong>${c.clientScore != null ? ` · <strong style="color:#a78bfa;">${esc(c.starDisplay || '')} ${esc(c.clientScore)}</strong>` : ''}</span>
                    </div>
                  `).join('')}
                </div>
              </div>
            ` : '';

            const eoa = n.easeOfAccess || {};
            const eoaBadge = eoa.tier
              ? `<span class="badge ${eoa.easeScore >= 70 ? 'badge-danger' : (eoa.easeScore >= 45 ? 'badge-warning' : 'badge-success')}">🎯 Ease: ${esc(eoa.easeScore)}/100</span>`
              : '';
            const gScoreVal = n.smoothedAttackScore != null ? n.smoothedAttackScore : n.attackScore;
            const gattroseBadge = gScoreVal != null
              ? `<span class="badge" style="background:rgba(15,23,42,0.85); color:${esc(n.scoreColorHex || '#10b981')}; border:1px solid ${esc(n.scoreColorHex || '#10b981')};">${esc(n.starDisplay || '🛡')} Gattrose: ${esc(gScoreVal)}/100</span>`
              : '';
            const fpObj = n.deviceFingerprint || {};
            const fpBadge = fpObj.deviceType
              ? `<span class="badge" style="background:rgba(148,163,184,0.14); color:#e2e8f0; border:1px solid rgba(148,163,184,0.35);">${esc(fpObj.icon || '📡')} ${esc(fpObj.deviceType)} (${esc(fpObj.confidence || 60)}%)</span>`
              : '';
            const sigQ = n.signalQuality || {};
            const fftBadge = sigQ.stabilityScore != null
              ? `<span class="badge" style="background:rgba(56,189,248,0.14); color:#7dd3fc; border:1px solid rgba(56,189,248,0.35);">📈 FFT ${esc(Math.round(sigQ.stabilityScore))}% (SNR ${esc(sigQ.snrDb || 20)} dB)</span>`
              : '';
            const hsQ = n.handshakeQuality || {};
            const hsQualityBadge = hsQ.qualityScore > 0
              ? `<span class="badge badge-accent">🤝 EAPOL ${esc(hsQ.qualityScore)}% (${esc((hsQ.messagesObserved || ['M1']).join('+'))})</span>`
              : '';
            const clientBadge = netClients.length > 0
              ? `<span class="badge badge-warning">📱 ${netClients.length} STA</span>`
              : '';

            const sc = n.scoreComponents || {};
            const gattroseMathHtml = sc.encryption != null ? `
              <div style="background:#090d16; border:1px solid rgba(167,139,250,0.3); border-radius:6px; padding:7px 10px; font-size:0.73rem; font-family:monospace; color:#cbd5e1;">
                <div style="color:#c4b5fd; font-weight:800; font-family:sans-serif; font-size:0.71rem; text-transform:uppercase; margin-bottom:4px;">② Gattrose-NG Mathematical Score Breakdown (${esc(n.starDisplay || '🛡')} ${esc(gScoreVal)}/100 · Vec: ${esc(n.recommendedVector || 'NONE')})</div>
                Enc: <strong>${esc(sc.encryption)}</strong> · WPS: <strong>${esc(sc.wps)}</strong> · Signal: <strong>${esc(sc.signal)}</strong> · Clients: <strong>${esc(sc.clients)}</strong> · PMF/M1: <strong>${esc(sc.pmfPmkid)}</strong> · Vendor: <strong>${esc(sc.vendor)}</strong> · Stability: <strong>${esc(sc.stability)}</strong>
              </div>
            ` : '';

            const findingsList = n.findings || [];
            const nonPassCount = findingsList.filter(f => f.severity && f.severity !== 'pass').length;
            const findingsHtml = findingsList.map(f => `
              <div style="display:flex; gap:8px; align-items:flex-start; font-size:0.76rem; line-height:1.38; padding:4px 0; border-bottom:1px solid rgba(255,255,255,0.04);">
                <span style="color:${sevColor(f.severity)}; font-weight:800; text-transform:uppercase; font-size:0.66rem; min-width:52px; padding-top:2px;">[${esc(f.severity)}]</span>
                <div style="flex:1;">
                  <strong style="color:#f8fafc;">${esc(f.title || f.check || 'Check')}:</strong>
                  <span style="color:var(--text-muted);"> ${esc(f.detail)}</span>
                  ${f.recommendation ? `<div style="color:#7dd3fc; font-size:0.72rem; margin-top:2px;">↳ Fix: ${esc(f.recommendation)}</div>` : ''}
                </div>
              </div>
            `).join('');

            const tsEnd = n.completedAt || data.completedAt || data.timestamp || '';
            const tsElapsed = n.elapsedMs != null ? n.elapsedMs : (data.elapsedMs || 0);
            const bestSig = n.bestDbm != null ? n.bestDbm : (n.strongestDbm != null ? n.strongestDbm : '—');
            const numSig = Number(bestSig);
            const sigCol = numSig >= -55 ? '#10b981' : (numSig >= -68 ? '#38bdf8' : (numSig >= -78 ? '#f59e0b' : '#ef4444'));
            const activeBars = numSig >= -52 ? 5 : (numSig >= -62 ? 4 : (numSig >= -72 ? 3 : (numSig >= -82 ? 2 : 1)));
            const barsSvg = `<svg width="24" height="14" viewBox="0 0 24 14" style="vertical-align:middle; margin-right:3px;">` +
              [0,1,2,3,4].map(b => `<rect x="${b*4.6}" y="${11 - b*2.2}" width="3.2" height="${3 + b*2.2}" rx="1" fill="${b < activeBars ? sigCol : '#334155'}"/>`).join('') +
              `</svg>`;
            const mfgBadge = n.manufacturer ? `<span class="badge" style="background:rgba(167,139,250,0.18); color:#c4b5fd; border:1px solid rgba(167,139,250,0.4);">🏭 ${esc(n.manufacturer)}</span>` : '';
            const distBadge = n.distanceLabel ? `<span class="badge" style="background:rgba(56,189,248,0.16); color:#7dd3fc; border:1px solid rgba(56,189,248,0.38);">📏 ${esc(n.distanceLabel)}</span>` : '';
            const isExpanded = rfAllDetailsExpanded || expandedSsidsSet.has(n.ssid);
            const openAttr = isExpanded ? 'open' : '';
            const postScore = Math.max(0, Math.min(100, Number(n.score || 0)));
            const gatScore = Math.max(0, Math.min(100, Number(gScoreVal != null ? gScoreVal : 0)));
            const postBarCol = postScore >= 85 ? '#10b981' : (postScore >= 70 ? '#38bdf8' : (postScore >= 50 ? '#f59e0b' : '#ef4444'));

            return `
              <div class="table-container" style="padding:14px 16px; display:flex; flex-direction:column; gap:9px;">
                <div style="display:flex; justify-content:space-between; align-items:flex-start; gap:10px;">
                  <div>
                    <div style="display:flex; align-items:center; gap:7px; flex-wrap:wrap;">
                      <h3 style="font-size:1.05rem; font-weight:800; color:#fff;">${esc(n.ssid)}</h3>
                      <span class="badge badge-accent">${esc(n.security)}</span>
                      ${mfgBadge}
                      ${fpBadge}
                      ${distBadge}
                      ${clientBadge}
                    </div>
                    <div style="font-size:0.73rem; color:var(--text-muted); font-family:monospace; margin-top:4px;">
                      ${barsSvg}<strong style="color:${sigCol};">${esc(bestSig)} dBm</strong> · ${(n.bands || []).map(esc).join('+')} · ⏱ ${esc(tsEnd)} (${esc(tsElapsed)} ms)
                    </div>
                  </div>
                  <div style="display:flex; align-items:center; gap:8px;">
                    <div style="text-align:right;">
                      <div style="font-size:0.66rem; color:var(--text-muted); text-transform:uppercase;">Posture</div>
                      <div style="font-size:0.86rem; font-weight:800;">${esc(n.score)}/100</div>
                    </div>
                    <span style="padding:5px 10px; border-radius:8px; font-size:1rem; font-weight:900; ${gradeBadgeStyle(n.grade)}">${esc(n.grade)}</span>
                  </div>
                </div>

                <!-- Graphic Posture & Gattrose Dual Meter Strip -->
                <div style="display:grid; grid-template-columns:1fr 1fr; gap:10px; background:#090d16; border:1px solid rgba(255,255,255,0.05); border-radius:7px; padding:6px 10px;">
                  <div>
                    <div style="display:flex; justify-content:space-between; font-size:0.68rem; color:#94a3b8; margin-bottom:3px; font-family:monospace;">
                      <span>🛡 POSTURE SCORE</span>
                      <strong style="color:${postBarCol};">${postScore}/100</strong>
                    </div>
                    <div style="height:5px; background:#1e293b; border-radius:3px; overflow:hidden;">
                      <div style="width:${postScore}%; height:100%; background:${postBarCol};"></div>
                    </div>
                  </div>
                  <div>
                    <div style="display:flex; justify-content:space-between; font-size:0.68rem; color:#94a3b8; margin-bottom:3px; font-family:monospace;">
                      <span>${esc(n.starDisplay || '🛡')} GATTROSE SCORE</span>
                      <strong style="color:${esc(n.scoreColorHex || '#38bdf8')};">${gatScore.toFixed(1)}/100</strong>
                    </div>
                    <div style="height:5px; background:#1e293b; border-radius:3px; overflow:hidden;">
                      <div style="width:${gatScore}%; height:100%; background:${esc(n.scoreColorHex || '#38bdf8')};"></div>
                    </div>
                  </div>
                </div>

                ${changesHtml}

                <div style="display:flex; gap:5px; flex-wrap:wrap;">
                  ${gattroseBadge}
                  ${fftBadge}
                  ${hsQualityBadge}
                  ${eoaBadge}
                  ${pmfBadge}
                  ${ftBadge}
                  ${wpsBadge}
                  ${pmkidBadge}
                  ${pskBadge}
                  ${randMacBadge}
                  ${ispBadge}
                  ${spdBadge}
                </div>

                ${joinSpeedIspHtml}
                ${clientsHtml}

                <!-- Collapsible BSSIDs, Findings & PSK Config Drawer -->
                <details class="rf-details" data-ssid="${esc(n.ssid)}" ${openAttr} ontoggle="if(this.open) expandedSsidsSet.add(this.getAttribute('data-ssid')); else expandedSsidsSet.delete(this.getAttribute('data-ssid'));">
                  <summary>
                    <span>📻 ${bssidList.length} BSSID${bssidList.length === 1 ? '' : 's'} &nbsp;·&nbsp; 🔍 ${findingsList.length} Checks (${nonPassCount > 0 ? `<span style="color:#fcd34d;">${nonPassCount} Advisory</span>` : '<span style="color:#6ee7b7;">All Pass</span>'}) &nbsp;·&nbsp; 🔑 Test PSK &amp; Full Telemetry</span>
                    <span style="font-size:0.7rem; color:#7dd3fc;">Click to expand / collapse ▾</span>
                  </summary>
                  <div style="padding:10px 12px; display:flex; flex-direction:column; gap:10px;">
                    <div style="background:#090d16; border:1px solid var(--card-border); border-radius:6px; overflow-x:auto;">
                      <div style="padding:6px 10px; font-size:0.7rem; font-weight:800; color:#38bdf8; text-transform:uppercase; border-bottom:1px solid var(--card-border);">① Observed Radio BSSIDs &amp; Active Probe Telemetry</div>
                      <table style="width:100%; border-collapse:collapse;">
                        <thead>
                          <tr>
                            <th style="padding:5px 8px; font-size:0.7rem;">BSSID</th>
                            <th style="padding:5px 8px; font-size:0.7rem;">Band / Ch / Width</th>
                            <th style="padding:5px 8px; font-size:0.7rem;">PHY</th>
                            <th style="padding:5px 8px; font-size:0.7rem;">Primary Radio</th>
                            <th style="padding:5px 8px; font-size:0.7rem;">Aux Radio</th>
                            <th style="padding:5px 8px; font-size:0.7rem;">Probe &amp; Gattrose</th>
                          </tr>
                        </thead>
                        <tbody>${bssidRows}</tbody>
                      </table>
                    </div>

                    ${gattroseMathHtml}

                    <div style="background:rgba(15,23,42,0.55); border:1px solid var(--card-border); border-radius:6px; padding:6px 10px;">
                      <div style="font-size:0.7rem; font-weight:800; color:#fcd34d; text-transform:uppercase; margin-bottom:4px;">③ Security Posture Checks &amp; Remediation Guidance</div>
                      ${findingsHtml}
                    </div>

                    <div style="background:#090d16; border:1px solid rgba(16,185,129,0.35); border-radius:6px; padding:8px 10px; display:flex; flex-direction:column; gap:6px;">
                      <div style="font-size:0.7rem; font-weight:800; color:#6ee7b7; text-transform:uppercase;">④ Live WPA2/WPA3 PSK Verification &amp; Dual Random-MAC Join Test</div>
                      <div style="display:flex; gap:6px; align-items:center; flex-wrap:wrap;">
                        <input type="password" id="pskInput_${idx}" placeholder="${n.pskConfigured ? 'Update PSK (saved #' + esc(n.pskFingerprint) + ')...' : 'Enter Test PSK to verify live handshake & speed test...'}" style="flex:1; min-width:170px; background:var(--surface); border:1px solid var(--card-border); color:#fff; padding:5px 9px; border-radius:6px; font-size:0.78rem;">
                        <select id="expSec_${idx}" style="background:var(--surface); border:1px solid var(--card-border); color:#fff; padding:5px 8px; border-radius:6px; font-size:0.76rem;">
                          <option value="">Expected Security (Auto)</option>
                          <option value="WPA3-SAE">Expect WPA3-SAE Only</option>
                          <option value="WPA2/WPA3">Expect WPA2/WPA3 Transition</option>
                          <option value="WPA2-PSK">Expect WPA2-PSK</option>
                        </select>
                        <button class="btn btn-primary" style="padding:5px 10px; font-size:0.76rem;" data-ssid="${esc(n.ssid)}" data-idx="${idx}" onclick="saveAndTestNetwork(this.dataset.ssid, this.dataset.idx)">
                          🔑 Save &amp; Test
                        </button>
                        <button class="btn" style="padding:5px 9px; font-size:0.76rem;" data-ssid="${esc(n.ssid)}" onclick="runTestNetworksAudit(this.dataset.ssid, false)">
                          🔄 Re-Test
                        </button>
                      </div>
                    </div>
                  </div>
                </details>
              </div>
            `;
          }).join('');
        }
      }

      // Render Live Alerts Banner if alerts are present
      const alerts = data.alerts || [];
      if (alerts.length > 0) {
        showRfAuditAlerts(alerts);
      }

      // Render Encrypted SQLite Database Audit Ledger (network_audits)
      const dbBody = document.getElementById('dbAuditLedgerBody');
      const dbBadge = document.getElementById('dbAuditCountBadge');
      const dbAudits = data.dbAudits || [];
      if (dbBadge) {
        dbBadge.textContent = `${dbAudits.length} DB records`;
      }
      if (dbBody) {
        if (dbAudits.length === 0) {
          dbBody.innerHTML = '<tr><td colspan="8" style="text-align:center; color:var(--text-muted);">No encrypted database audit records yet.</td></tr>';
        } else {
          dbBody.innerHTML = dbAudits.slice(0, 60).map(a => {
            const chgs = a.changes || [];
            const finds = (a.findings || []).filter(f => f.severity && f.severity !== 'pass');
            const summaryItems = [];
            const isp = a.ispInfo || {};
            const spd = a.speedTest || {};
            const rMac = a.randomMac || (a.joinAudit && a.joinAudit.randomMac) || '';
            if (rMac || isp.wanIp || spd.downloadMbps > 0) {
              summaryItems.push(`<div style="color:#6ee7b7; font-weight:700;">🎭 MAC <code>${esc(rMac || 'rand')}</code> · 🌐 ${esc(isp.isp || isp.org || 'ISP')} (${esc(isp.wanIp || '—')} ${esc(isp.asn || '')}) · 🚀 ↓${esc(spd.downloadMbps || 0)} / ↑${esc(spd.uploadMbps || 0)} Mbps (${esc(spd.wanPingMs || spd.gatewayPingMs || '—')}ms)</div>`);
            }
            chgs.forEach(c => summaryItems.push(`<div style="color:#fcd34d; font-weight:600;">🔄 ${esc(c)}</div>`));
            finds.forEach(f => summaryItems.push(`<div style="color:${sevColor(f.severity)};">[${esc(f.severity)}] <strong>${esc(f.title || f.check || 'Check')}:</strong> ${esc(f.detail)}</div>`));
            if (summaryItems.length === 0) {
              summaryItems.push('<span style="color:#10b981;">✓ All posture checks passed; no changes from prior run</span>');
            }
            const isPass = a.pskAuthResult === 'PASS' || a.pskAuthResult === 'VERIFIED' || a.pskAuthenticated;
            const isFail = a.pskAuthResult === 'MISMATCH' || a.pskAuthResult === 'FAIL' || (a.pskTested && !a.pskAuthenticated);
            const pskState = isPass
              ? `<span class="badge badge-success">PASS #${esc(a.pskFingerprint || '')}</span>`
              : isFail
                ? `<span class="badge badge-danger">FAIL #${esc(a.pskFingerprint || '')}</span>`
                : (a.pskConfigured ? `<span class="badge badge-accent">Saved #${esc(a.pskFingerprint || '')}</span>` : '<span style="color:var(--text-muted);">—</span>');
            const dbDbm = a.strongestDbm != null ? a.strongestDbm : (a.bestDbm != null ? a.bestDbm : '—');
            const dbFt = a.ft11r != null ? a.ft11r : a.ft80211r;
            return `
              <tr>
                <td style="font-family:monospace; font-size:0.75rem; color:var(--accent);">#${esc(a.seq || 0)}</td>
                <td style="font-family:monospace; font-size:0.74rem; white-space:nowrap;">
                  <div><strong>Start:</strong> ${esc(a.startedAt || '-')}</div>
                  <div><strong>Done:</strong> ${esc(a.completedAt || '-')} (${esc(a.elapsedMs || 0)} ms)</div>
                </td>
                <td style="font-size:0.76rem;">
                  <div><strong>${esc(a.device || a.nodeName || a.nodeId || 'beaconfix')}</strong></div>
                  <span class="badge ${a.mode === 'active' ? 'badge-accent' : ''}">${esc(a.mode || 'active')}</span>
                </td>
                <td style="font-weight:700; color:#fff;">${esc(a.ssid)}<div style="font-size:0.72rem; color:var(--text-muted); font-family:monospace;">${esc(dbDbm)} dBm · ${(a.bands || []).map(esc).join('+')}</div></td>
                <td><span style="padding:3px 8px; border-radius:6px; font-weight:800; font-size:0.8rem; ${gradeBadgeStyle(a.grade)}">${esc(a.grade)} (${esc(a.score)})</span></td>
                <td style="font-size:0.76rem;">
                  <div><strong>${esc(a.security)}</strong></div>
                  <div style="color:var(--text-muted);">PMF: ${esc(a.pmf)} · FT: ${dbFt ? 'On' : 'Off'} · PMKID: ${a.pmkidExposed ? 'Exposed' : '0B'}</div>
                </td>
                <td>${pskState}</td>
                <td style="font-size:0.76rem; line-height:1.35;">${summaryItems.join('')}</td>
              </tr>
            `;
          }).join('');
        }
      }

      // Render History Table
      const histBody = document.getElementById('testHistoryBody');
      const history = data.history || [];
      if (histBody) {
        if (history.length === 0) {
          histBody.innerHTML = '<tr><td colspan="5" style="text-align:center; color:var(--text-muted);">No test runs logged yet.</td></tr>';
        } else {
          histBody.innerHTML = history.map(h => {
            const dt = h.timestamp ? new Date(h.timestamp).toLocaleString() : '-';
            const chgs = h.changes || [];
            const chgText = chgs.length === 0
              ? '<span style="color:var(--text-muted);">No config/PSK changes from prior run</span>'
              : chgs.map(c => `<div style="color:#fcd34d;">• <strong>${esc(c.ssid)}:</strong> ${(c.changes || []).map(esc).join('; ')}</div>`).join('');
            return `
              <tr>
                <td style="white-space:nowrap; font-size:0.8rem;">${esc(dt)}</td>
                <td><span class="badge ${h.mode === 'active' ? 'badge-accent' : ''}">${esc(h.mode || 'active')}</span></td>
                <td>${esc(h.networkCount || 0)} SSIDs</td>
                <td><strong>${esc(h.averageScore != null ? h.averageScore : '—')}</strong> / 100</td>
                <td style="font-size:0.79rem;">${chgText}</td>
              </tr>
            `;
          }).join('');
        }
      }
    }

    let lastRfAlertKey = '';
    function showRfAuditAlerts(alerts) {
      if (!alerts || alerts.length === 0) return;
      const box = document.getElementById('rfAuditAlertBox');
      const itemsEl = document.getElementById('rfAuditAlertItems');
      const timeEl = document.getElementById('rfAuditAlertTime');
      const key = alerts.map(a => `${a.ssid}:${a.completedAt}:${(a.changes || []).join(',')}`).join('|');
      if (box && itemsEl) {
        if (timeEl) timeEl.textContent = alerts[0].completedAt || new Date().toISOString();
        itemsEl.innerHTML = alerts.map(a => {
          const chgs = (a.changes || []).map(c => `<span style="color:#fcd34d;">🔄 ${esc(c)}</span>`).join(' · ');
          const crits = (a.notableFindings || a.criticalFindings || []).map(c => `<span style="color:#fca5a5;">⚠️ ${esc(c)}</span>`).join(' · ');
          const isp = a.ispInfo || {};
          const spd = a.speedTest || {};
          const speedStr = (isp.wanIp || spd.downloadMbps > 0)
            ? `<span style="color:#6ee7b7;">🎭 MAC ${esc(a.randomMac || 'rand')} · 🌐 ${esc(isp.isp || isp.wanIp || '')} (${esc(isp.wanIp || '')} ${esc(isp.asn || '')}) · 🚀 ↓${esc(spd.downloadMbps || 0)} / ↑${esc(spd.uploadMbps || 0)} Mbps (${esc(spd.wanPingMs || '—')}ms)</span>`
            : '';
          return `<div style="padding:3px 0;"><strong>${esc(a.ssid)}</strong> [Grade ${esc(a.grade)} · ${esc(a.score)}/100 · ${esc(a.security)}]: ${[speedStr, chgs, crits].filter(Boolean).join(' — ')}</div>`;
        }).join('');
        box.style.display = 'block';
      }
      if (key && key !== lastRfAlertKey) {
        lastRfAlertKey = key;
        const first = alerts[0];
        const msg = first.title
          ? `${first.title} — ${first.summary || ''}`
          : (first.changes && first.changes.length > 0)
            ? `RF Audit Change on ${first.ssid}: ${first.changes.join('; ')}`
            : `RF Audit Finding on ${first.ssid} (${first.grade} · ${first.score}/100): ${(first.notableFindings || first.criticalFindings || []).join('; ')}`;
        showAlert(msg);
      }
    }

    let webIdempotentLoopTimer = null;

    async function setWebActiveAuditorNode(nodeId) {
      startWebAuditTicker(`Node: ${nodeId}`);
      try {
        const res = await fetch('/api/v1/test-networks/config', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ activeAuditorNode: nodeId, runNow: true, passive: false })
        });
        const data = await res.json();
        stopWebAuditTicker();
        lastTestNetData = data;
        renderTestNetworks(data, true);
      } catch (e) {
        stopWebAuditTicker();
        alert('Failed to switch Active Auditor Node: ' + e.message);
      }
    }

    function toggleWebIdempotentLoop() {
      const btn = document.getElementById('btnIdempotentLoop');
      if (webIdempotentLoopTimer) {
        clearInterval(webIdempotentLoopTimer);
        webIdempotentLoopTimer = null;
        if (btn) {
          btn.textContent = '🔁 Auto-Loop: Off';
          btn.className = 'btn';
        }
      } else {
        webIdempotentLoopTimer = setInterval(() => {
          runTestNetworksAudit('', false);
        }, 120000);
        if (btn) {
          btn.textContent = '🔁 Auto-Loop: ON (2m)';
          btn.className = 'btn btn-primary';
        }
        runTestNetworksAudit('', false);
      }
    }

    async function runTestNetworksAudit(targetSsid = '', passive = false) {
      const btnAct = document.getElementById('btnActiveAudit');
      const btnPas = document.getElementById('btnPassiveAudit');
      const nodeSel = document.getElementById('webActiveNodeSelect');
      const activeNode = (nodeSel && nodeSel.value) || 'auto';
      if (btnAct) btnAct.disabled = true;
      if (btnPas) btnPas.disabled = true;
      startWebAuditTicker(targetSsid ? `SSID: ${targetSsid}` : (passive ? 'Quick Scan' : `Node: ${activeNode}`));
      try {
        const res = await fetch('/api/v1/test-networks/run', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ target: targetSsid, passive: !!passive, activeAuditorNode: activeNode })
        });
        const data = await res.json();
        stopWebAuditTicker();
        lastTestNetData = data;
        renderTestNetworks(data, true);
      } catch (e) {
        stopWebAuditTicker();
        alert('Test network audit failed: ' + e.message);
      } finally {
        stopWebAuditTicker();
        if (btnAct) btnAct.disabled = false;
        if (btnPas) btnPas.disabled = false;
      }
    }

    async function saveAndTestNetwork(ssid, idx) {
      const pskEl = document.getElementById('pskInput_' + idx);
      const secEl = document.getElementById('expSec_' + idx);
      const payload = { ssid: ssid, runNow: true };
      if (pskEl && pskEl.value.trim() !== '') {
        payload.psk = pskEl.value;
      }
      if (secEl && secEl.value !== '') {
        payload.expectedSecurity = secEl.value;
      }
      startWebAuditTicker(`PSK Audit: ${ssid}`);
      try {
        const res = await fetch('/api/v1/test-networks/config', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify(payload)
        });
        const data = await res.json();
        stopWebAuditTicker();
        if (pskEl) pskEl.value = '';
        lastTestNetData = data;
        renderTestNetworks(data, true);
      } catch (e) {
        stopWebAuditTicker();
        alert('Failed to update & test network: ' + e.message);
      }
    }

    async function checkPskLookup(e) {
      e.preventDefault();
      const inp = document.getElementById('pskLookupInput');
      const out = document.getElementById('pskLookupResult');
      const psk = inp ? inp.value : '';
      if (inp) inp.value = '';
      if (!out) return;
      if (psk.length < 8 || psk.length > 63) {
        out.innerHTML = '<span style="color:var(--text-muted);">A WPA passphrase is 8–63 characters.</span>';
        return;
      }
      out.innerHTML = '<span style="color:var(--text-muted);">Checking recorded audits…</span>';
      try {
        // PSK goes in the POST body only, never in the URL
        const res = await fetch('/api/v1/test-networks/psk-lookup', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ psk })
        });
        const data = await res.json();
        if (!res.ok || !data.ok) throw new Error(data.error || ('HTTP ' + res.status));
        if (!data.detected) {
          out.innerHTML = `<span class="badge badge-accent">Not recorded</span> <span style="color:var(--text-muted);">No tracked test network has this passphrase on record (#${esc(data.fingerprint)}).</span>`;
          return;
        }
        const rows = (data.matches || []).map(m => {
          if (m.source === 'config') return `<li>${esc(m.ssid)} — <span class="badge badge-success">configured test PSK</span></li>`;
          const r = (m.pskAuthResult === 'PASS' || m.pskAuthResult === 'VERIFIED') ? 'badge-success' : (m.pskAuthResult === 'MISMATCH' ? 'badge-danger' : 'badge-accent');
          return `<li>${esc(m.ssid)} <span style="color:var(--text-muted);">${esc(m.primaryBssid || '')}</span> — <span class="badge ${r}">${esc(m.pskAuthResult || 'recorded')}</span><br><span style="color:var(--text-muted); font-size:0.75rem;">serial ${esc(m.serial || '')} · tested ${esc(m.testedAt || '')}</span></li>`;
        }).join('');
        out.innerHTML = `<span class="badge badge-success">Recorded</span> <span style="color:var(--text-muted);">Passphrase #${esc(data.fingerprint)} matches:</span><ul style="margin:6px 0 0 18px;">${rows}</ul>`;
      } catch (err) {
        out.innerHTML = `<span style="color:var(--danger, #f87171);">Lookup failed: ${esc(err.message)}</span>`;
      }
    }

    async function addTestPattern(e) {
      e.preventDefault();
      const inp = document.getElementById('newPatternInput');
      const val = inp ? inp.value.trim() : '';
      if (!val) return;
      const cur = (lastTestNetData && lastTestNetData.config && lastTestNetData.config.patterns) ? [...lastTestNetData.config.patterns] : [];
      if (!cur.includes(val)) cur.push(val);
      if (inp) inp.value = '';
      try {
        const res = await fetch('/api/v1/test-networks/config', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ patterns: cur, runNow: true, passive: true })
        });
        const data = await res.json();
        lastTestNetData = data;
        renderTestNetworks(data);
      } catch (err) {
        alert('Failed to add SSID pattern: ' + err.message);
      }
    }

    // Startup
    window.addEventListener('DOMContentLoaded', () => {
      initMap();
      fetchSummary();
      fetchLocation();
      fetchCameras();
      fetchPlates();
      fetchEncounters();
      fetchAudits();
      loadNodeBatteries();
      loadNameplatesWeb();
      fetchTestNetworks();

      // Connect SSE stream for instant distributed RF audit alerts
      try {
        const es = new EventSource('/api/v1/stream');
        es.addEventListener('rf_audit', (ev) => {
          try {
            const payload = JSON.parse(ev.data || '{}');
            if (payload.alerts && payload.alerts.length > 0) {
              showRfAuditAlerts(payload.alerts);
            }
            fetchTestNetworks();
          } catch (err) {
            console.warn('SSE rf_audit parse error:', err);
          }
        });
      } catch (err) {
        console.warn('EventSource unavailable:', err);
      }

      // Poll every 4 seconds for real-time updates
      setInterval(() => {
        fetchSummary();
        fetchLocation();
        if (document.getElementById('telegramTab').classList.contains('active')) fetchTelegram();
        if (document.getElementById('testNetsTab').classList.contains('active')) fetchTestNetworks();
      }, 4000);
    });
  </script>
</body>
</html>
)html");
}

} // namespace WebDashboard
