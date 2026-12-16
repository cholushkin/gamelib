# Changelog

All notable changes to this package will be documented in this file.

## [Unreleased]
### Added
- `SceneFlowSettings.DebugProfile`: the startup profile when the `CONSOLE` define is set, or in a development build (`DEBUG`).

### Changed
- `DebugOverlayBase.BlocksInput` is now public and set by a `Blocks Input` checkbox, off by default (it was always on). Tick it on overlays that need input.
- Replaced DOTween with [LitMotion](https://github.com/annulusgames/LitMotion) across `ProceduralAnimation/` and `GUI/` (`ScreenFaderSingleton`, `ScreenTransitionProcessor`) — DOTween is no longer a dependency.
- Removed the hard dependency on `com.qcat.versionhistory`: `DebugWidgetVersionHistory` and its demo prefabs moved to the VersionHistory package's own optional `Integrations/GameLib` assembly.
- README: documented the UPM-window install flow for each manual dependency, added minimal ZLogger/VitalRouter (NuGet-based) install steps, added LitMotion.

## [1.0.0] - 2026-10-30
### Added
- Initial UPM package release.
