<p align="center">
  <img src="https://avatars.githubusercontent.com/u/209633456?v=4" width="160" alt="RedTail Indicators Logo"/>
</p>

<h1 align="center">RedTail Quick Alert</h1>

<p align="center">
  <b>A hotkey-driven price alert tool for NinjaTrader 8.</b><br>
  Hover at a price, press a key, get an alert when price arrives. No dialogs, no menus — just point and set.
</p>

<p align="center">
  <a href="https://buymeacoffee.com/dmwyzlxstj">
    <img src="https://img.shields.io/badge/☕_Buy_Me_a_Coffee-FFDD00?style=flat-square&logo=buy-me-a-coffee&logoColor=black" alt="Buy Me a Coffee"/>
  </a>
</p>

---

## Overview

RedTail Quick Alert lets you set price alerts instantly by hovering your cursor at a price level and pressing a hotkey. Alerts are rendered directly on the chart with SharpDX for pixel-perfect accuracy, complete with interactive Edit and Remove buttons that appear when you hover near an alert line, price tags on the Y-axis, a crosshair preview line, an active alert count badge, and a status toast for feedback.

---

## How It Works

1. Move your cursor to the price level where you want an alert
2. Press the hotkey (default: **Ctrl+A**)
3. An alert line appears at that price — when price touches it, you get a sound alert and optional popup
4. Hover near any alert line to reveal **Edit** and **Remove** buttons
5. Press **Ctrl+Shift+Delete** to remove all alerts at once

---

## Trigger Modes

- **Cross** — Triggers when price crosses through the alert level in either direction, or when a bar's range spans the level
- **Touch From Above** — Triggers only when price approaches the level from above (previous close was above, current low touches the level)
- **Touch From Below** — Triggers only when price approaches the level from below (previous close was below, current high touches the level)

---

## Persistent Alerts

When enabled, alerts remain active and keep firing on each subsequent cross instead of being removed after the first trigger. The alert's direction resets after each trigger so it can fire again from the new side.

When disabled (default), alerts are one-time — they are removed from the chart immediately after triggering.

---

## Hotkeys

All hotkeys are fully configurable with independent key and modifier settings.

**Set Alert**
- Default: Ctrl+A
- Key: Any letter (A–Z), function key (F1–F12), or named key (Space, Delete, etc.)
- Modifier: None, Ctrl, Shift, or Ctrl+Shift

**Remove All Alerts**
- Default: Ctrl+Shift+Delete
- Same key and modifier options as above

---

## Interactive Alert Management

When your mouse hovers within 20 pixels of an alert line, the line highlights and two buttons appear:

**✎ Edit** — Opens a popup dialog where you can enter a precise price to move the alert to. The price is rounded to the instrument's tick size.

**✕ Remove** — Instantly removes the individual alert.

Both buttons have hover highlighting and are rendered with rounded corners via SharpDX.

---

## On-Chart UI

**Crosshair Preview Line** — A dotted line at the current mouse position showing exactly where an alert would be placed. Helps with precision placement. Configurable color, can be disabled.

**Price Axis Tags** — Each active alert gets a colored tag on the Y-axis price panel with an arrow pointing into the chart, showing the exact alert price. Makes alerts visible even when scrolled away.

**Active Alert Count Badge** — A badge in the top-right corner showing the number of active alerts (e.g., "⚠ 3 Alerts").

**Status Toast** — A brief notification in the top-left corner that appears for 3 seconds when alerts are set, triggered, edited, or removed. Color-coded: green for set, yellow for triggered, red for removed/cleared.

---

## Alert Output

When triggered, the alert produces:

- A configurable .wav sound file (from NinjaTrader's sounds folder)
- An optional NinjaTrader alert popup with the instrument name, direction arrow, alert price, and last price
- Output window log entry

---

## Visual Settings

- **Alert Line Color** — Color of active alert lines. Default: Yellow.
- **Triggered Line Color** — Color for triggered alerts (persistent mode). Default: Gray.
- **Alert Line Style** — Solid, Dash, Dot, DashDot, or DashDotDot. Default: Dash.
- **Alert Line Width** — 1 to 5 pixels. Default: 1.
- **Label Font Size** — 8 to 24. Default: 12.
- **Show Price Label** — Toggle Y-axis price tags on or off.
- **Crosshair Preview Color** — Color of the mouse position preview line. Default: Cyan.
- **Show Crosshair Preview** — Toggle the preview line on or off.

---

## Installation

1. Download the .cs file from the indicator's repository
2. Copy the .cs to documents\Ninja Trader 8\bin\custom\indicators
3. Open Ninja Trader (if not already open) 
4. In control center, go to New --> Ninja Script Editor
5. Expand the Indicator Tree, find your new indicator, double click to open it
6. At the top of the Editor window, click the "Compile" button
7. That's it!

---

## Part of the RedTail Indicators Suite

This indicator is part of the [RedTail Indicators](https://github.com/3astbeast/RedTailIndicators) collection — free NinjaTrader 8 tools built for futures traders who demand precision.

---

<p align="center">
  <a href="https://buymeacoffee.com/dmwyzlxstj">
    <img src="https://img.shields.io/badge/☕_Buy_Me_a_Coffee-Support_My_Work-FFDD00?style=for-the-badge&logo=buy-me-a-coffee&logoColor=black" alt="Buy Me a Coffee"/>
  </a>
</p>
