# Changelog

All notable changes to this project are documented here.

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
