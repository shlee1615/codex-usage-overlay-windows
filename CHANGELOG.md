# Changelog

All notable changes to this project are documented here.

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
