# Wiring the launcher config into the game

## 1. Where things live
- `CelesteLauncher/*.swift` — SwiftUI launcher (9 files + this doc).
- Config: one JSON blob in `UserDefaults` key **`CelesteLauncherConfig`**
  (`LauncherConfig.swift`, schemaVersion 2). Written by the launcher; read by
  C# and by the native SDL overlay. NSUserDefaults is shared app-wide.
- Sizing/position rules live in `OverlayGeometry.swift` and are mirrored 1:1
  in C inside `patches/SDL-virtualpad.patch` (`SDL_uikitmetalview.m`,
  functions `VPadEffectiveSize` / `VPadEffectiveOpacity` /
  `VPadCfgElementBool` / `VPadFrameForElement`).
  - effectiveSize = baseSize × overlayScale × elementSizes[element]
  - effectiveOpacity = elementOpacity[element] ?? overlayOpacity
  - isEnabled = elementEnabled[element] ?? true (false = hidden, no touches)
  - positions = normalized (0..1) SAFE-AREA coords = element CENTER, clamped
    to stay fully inside the safe area.
- Overlay layout editor: `OverlayEditorView.swift` (fullScreenCover from
  Settings "EDIT OVERLAY" / Play "Edit controls layout"). Edits are draft
  until Save, which sets `layoutPreset = "Custom"` and stores the snapshot in
  the reserved `customPresets["Custom"]` slot (chip in Settings re-applies it).
  Geometry math is shared via `OverlayGeometry` — normalized ↔ points, snap
  (1/20 of the safe rect), clamping, per-element effective size/opacity.

## 2. Game side (C#, `celestemeow/LauncherSettings.cs`)
Started from `Main.cs` before `SDL_UIKitRunApp`. A background thread waits
for `Celeste.Engine.Instance`, then applies via reflection (Celeste ships as
a compiled DLL, so no source edits possible):
- `fpsCap` → `Game.TargetElapsedTime` + `IsFixedTimeStep` (`-1` = uncapped).
- `vsync` → `Celeste.Settings.Instance.VSync` (plain field, thread-safe) +
  best-effort `GraphicsDeviceManager.SynchronizeWithVerticalRetrace`.
- `masterVolume/musicVolume/sfxVolume` → `Celeste.Settings.Instance.*Volume`,
  then `SaveSettings()` so it persists in Celeste's own settings file.
- `resolutionScale` → best-effort `GraphicsDeviceManager.PreferredBackBufferWidth`
  + `ApplyChanges()` (UNVERIFIED on device — see LAUNCHER_WIRING §7).
Everything is individually try/catch'd and logged with `[LauncherSettings]`.

## 3. Native overlay (SDL patch, `SDL_uikitmetalview.m`)
- `VPadOverlay` reads the same JSON (`VPadConfigCopy()`).
- `layoutSubviews` positions/size/fades every element from config using the
  shared geometry formula; safe area = `self.safeAreaInsets` (notch/home-bar
  proof). `NSUserDefaultsDidChangeNotification` re-reads config live when the
  user returns from the launcher and re-attaches/detaches the virtual
  controller when `showOverlay` toggles.
- Floating joystick: `hitTest` claims touches in the lower-left activation
  zone only when `stickFixed == false` AND the stick is not disabled via
  `elementEnabled[stick]`; otherwise touches fall through.
- `elementEnabled[element]` (launcher editor "Hidden" toggle) hides the
  element in `layoutSubviews` (`VPadCfgElementBool`, default YES).
- `deadzone` → radial deadzone in `VPadStick.applyAxesX:y:`.
- `haptics` → UIImpactFeedbackGenerator(.light) on button press.
- `showFPSCounter` → CADisplayLink-driven label, top-left in safe area.
- Press/hold flash: white 0.25 overlay (`VPadButton.flash`) — same look as
  the launcher's `FlashButton`.
- Unchanged invariants: hitTest passthrough, no exclusiveTouch, overlay only
  when no real GCController/GCKeyboard is connected (iOS 15+).

## 4. Launch handoff
`LauncherView.launchGame()`: (a) `config.save()`, (b) `lastPlayed = Date()`,
(c) `showingGame = true`. In the real app, `GameHandoffView` is replaced by
a `UIViewControllerRepresentable` presenting the FNA/SDL UIViewController
(the view SDL creates inside `UIKit_Metal_CreateView`); Celeste itself keeps
booting via `Celeste.Celeste.Main` (Main.cs) — the launcher is the app UI
root, the game view is presented on top. Because the game and the native
overlay read the saved config at boot/layout, saving here is the whole
handoff contract.

## 5. What is NOT wired (honest list)
- `filterMode` / `fitMode`: Celeste/FNA3D drive samplers and aspect scaling
  internally; no reflection hook without patching game code. Values are
  stored + displayed only.
- `chapterProgress/playTimeSeconds/strawberries`: display-only placeholders.
- `backupSave/restoreSave`: no-op hooks in Settings/Play tabs.

## 6. Adding the Swift files to an Xcode target
New Xcode project (iOS App, landscape only) or the existing app target:
add all `CelesteLauncher/*.swift`; `CelesteLauncherApp.swift` is the
`@main`. Info.plist needs `UISupportedInterfaceOrientations` =
LandscapeLeft/LandscapeRight only.

## 7. Unverified (no local Xcode; CI compiles)
- Swift files compile-clean (CI has no Swift target yet — launcher is added
  to the app bundle in a later step).
- C# reflection member names (`Celeste.Engine.Instance`,
  `Celeste.Settings.Instance.*Volume`, `SaveSettings`,
  `GraphicsDeviceManager`) are best-effort; each failure logs and skips.
- Live vsync + backbuffer resize from a non-main thread.
