# Changelog

All notable changes to this project are documented here.

## [1.7.3] - 2026-12-12

- Ask before exiting from the overlay's X, Alt+F4 or the tray menu. Cancel is the default in both languages. Relaunching while the prompt is open dismisses it and restores the overlay.

### Included from 1.7.2

- Repair empty or stale window regions even when the overlay size stays the same. Defer layout while minimized and recover positions lost after a display disconnects.
- Verify that the existing window can be displayed before confirming a relaunch. Allow a new process to take over when the previous instance exits during startup.
- Show the taskbar entry by default. Add `--tray-only` for the old behavior and `--diagnose` for a read-only window-state check.

### Included from 1.7.1

- Relaunching the executable or choosing Show overlay restores the existing window near the top center of the primary display, fits it to the working area and saves the new position. CLI status-line updates leave it in place.

## [1.7.0] - 2026-12-02

- Add a one-line weekly quota view. Distinguish Antigravity's independent pools when they differ.
- Select any view from Settings or the context menu, or cycle through all three by double-clicking.
- Choose Windows default, Traditional Chinese or English and preview 0–75% window transparency.
- Mark missing CLI context without reporting a fake percentage. Test both CLI context rows, all three layouts, language overrides and transparency.
- Bundle the bilingual [CTX setup guide](docs/CTX.md) and the three English execution screenshots in the Windows download.

### Included from 1.6.0 (not released separately)

- Show Codex, Claude Code and Antigravity together. Keep account and model-group quotas separate.
- Add manual refresh, background polling and service/path controls. Preserve existing position, scale and mode.
- Add an optional CLI status-line adapter to display session context independently of account usage.
- Add Chinese and English high-DPI layouts, a compact comparison table and scrollable expanded cards.
- Skip missing, expired or malformed quotas. Do not confuse Codex quota-only events with context updates.
- Check provider fixtures, legacy preferences and scaled layouts without querying real accounts.

## [1.5.0] - 2026-09-05

### Added

- Live account quota retrieval through Codex App Server
- General `limitId=codex` bucket selection
- Session-event fallback with an explicit source indicator
- Compact layouts that hide quota windows not currently reported
- Adjustable interface scale from 75% to 160%
- Multi-monitor position recovery and tray controls
- Synthetic verification for quota parsing, session selection, and layout scaling

### Changed

- Quota windows that are absent from the current response are no longer displayed as 100% remaining
- Settings icon uses a compact horizontal-sliders design
- Label and progress-bar spacing scales with the interface
