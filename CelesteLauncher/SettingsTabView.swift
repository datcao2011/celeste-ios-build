//
//  SettingsTabView.swift
//  Grouped settings: Performance / Display / On-screen controller / Audio / Data.
//

import SwiftUI

struct SettingsTabView: View {
    @Binding var config: LauncherConfig
    let onEditLayout: () -> Void
    @State private var confirmReset = false

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 10) {
                SectionTitle(text: "Performance")
                GlassCard(corner: 16) {
                    VStack(alignment: .leading, spacing: 12) {
                        HStack {
                            settingLabel("FPS lock")
                            Spacer()
                            Chip(title: "30", isOn: config.fpsCap == 30) { config.fpsCap = 30; config.save() }
                            Chip(title: "60", isOn: config.fpsCap == 60) { config.fpsCap = 60; config.save() }
                            if isProMotion { Chip(title: "120", isOn: config.fpsCap == 120) { config.fpsCap = 120; config.save() } }
                            Chip(title: "Unlimited", isOn: config.fpsCap == LauncherConfig.fpsUnlimited) { config.fpsCap = LauncherConfig.fpsUnlimited; config.save() }
                        }
                        ToggleRow(title: "VSync", isOn: $config.vsync) { config.save() }
                        ToggleRow(title: "Show FPS counter", isOn: $config.showFPSCounter) { config.save() }
                    }
                }

                SectionTitle(text: "Display")
                GlassCard(corner: 16) {
                    VStack(alignment: .leading, spacing: 12) {
                        VStack(alignment: .leading, spacing: 4) {
                            HStack {
                                settingLabel("Resolution scale")
                                Spacer()
                                Text("\(Int(config.resolutionScale * 100))% (\(Int(1080 * config.resolutionScale))p)")
                                    .font(.system(size: 12, design: .monospaced))
                                    .foregroundColor(.white.opacity(0.6))
                            }
                            Slider(value: Binding(
                                get: { Double(config.resolutionScale) },
                                set: { config.resolutionScale = Float($0); config.save() }
                            ), in: 0.5...1.0, step: 0.05)
                        }
                        HStack {
                            Chip(title: "Low", isOn: abs(config.resolutionScale - 0.5) < 0.01) { config.resolutionScale = 0.5; config.save() }
                            Chip(title: "Medium", isOn: abs(config.resolutionScale - 0.65) < 0.01) { config.resolutionScale = 0.65; config.save() }
                            Chip(title: "High", isOn: abs(config.resolutionScale - 0.85) < 0.01) { config.resolutionScale = 0.85; config.save() }
                            Chip(title: "Native", isOn: abs(config.resolutionScale - 1.0) < 0.01) { config.resolutionScale = 1.0; config.save() }
                        }
                        HStack {
                            settingLabel("Scaling filter")
                            Spacer()
                            Chip(title: "Pixel-perfect", isOn: config.filterMode == "Pixel-perfect") { config.filterMode = "Pixel-perfect"; config.save() }
                            Chip(title: "Smooth", isOn: config.filterMode == "Smooth") { config.filterMode = "Smooth"; config.save() }
                        }
                        HStack {
                            settingLabel("Fullscreen fit")
                            Spacer()
                            Chip(title: "Fit", isOn: config.fitMode == "Fit") { config.fitMode = "Fit"; config.save() }
                            Chip(title: "Fill", isOn: config.fitMode == "Fill") { config.fitMode = "Fill"; config.save() }
                            Chip(title: "Integer", isOn: config.fitMode == "Integer scale") { config.fitMode = "Integer scale"; config.save() }
                        }
                    }
                }

                SectionTitle(text: "On-screen controller")
                GlassCard(corner: 16) {
                    VStack(alignment: .leading, spacing: 12) {
                        ToggleRow(title: "Show overlay (auto-hides with physical controller)", isOn: $config.showOverlay) { config.save() }
                        SliderRow(title: "Size", value: Binding(get: { Double(config.overlayScale) }, set: { config.overlayScale = Float($0); config.save() }), range: 0.5...1.5)
                        SliderRow(title: "Opacity", value: Binding(get: { Double(config.overlayOpacity) }, set: { config.overlayOpacity = Float($0); config.save() }), range: 0.1...1.0)

                        HStack {
                            settingLabel("Preset")
                            Spacer()
                            ForEach(presetChoices, id: \.self) { preset in
                                Chip(title: preset, isOn: config.layoutPreset == preset) {
                                    applyPreset(preset)
                                }
                            }
                        }

                        GlowButton(title: "EDIT OVERLAY", color: Color(red: 0.37, green: 0.92, blue: 0.83)) {
                            onEditLayout()
                        }
                        .frame(height: 48)
                        .font(.system(size: 16))

                        HStack {
                            settingLabel("Joystick")
                            Spacer()
                            Chip(title: "Fixed", isOn: config.stickFixed) { config.stickFixed = true; config.save() }
                            Chip(title: "Floating", isOn: !config.stickFixed) { config.stickFixed = false; config.save() }
                        }
                        SliderRow(title: "Deadzone", value: Binding(get: { Double(config.deadzone) }, set: { config.deadzone = Float($0); config.save() }), range: 0.05...0.6)
                        ToggleRow(title: "Haptic feedback", isOn: $config.haptics) { config.save() }
                    }
                }

                SectionTitle(text: "Audio")
                GlassCard(corner: 16) {
                    VStack(alignment: .leading, spacing: 12) {
                        SliderRow(title: "Master", value: Binding(get: { Double(config.masterVolume) }, set: { config.masterVolume = Float($0); config.save() }), range: 0...1)
                        SliderRow(title: "Music", value: Binding(get: { Double(config.musicVolume) }, set: { config.musicVolume = Float($0); config.save() }), range: 0...1)
                        SliderRow(title: "SFX", value: Binding(get: { Double(config.sfxVolume) }, set: { config.sfxVolume = Float($0); config.save() }), range: 0...1)
                    }
                }

                SectionTitle(text: "Data")
                GlassCard(corner: 16) {
                    VStack(alignment: .leading, spacing: 10) {
                        HStack {
                            Chip(title: "Backup save", isOn: false) { backupSave() }
                            Chip(title: "Restore save", isOn: false) { restoreSave() }
                            Spacer()
                            Chip(title: "Reset all settings", isOn: false) { confirmReset = true }
                        }
                    }
                }
            }
            .padding(20)
        }
        .alert("Reset all settings to default?", isPresented: $confirmReset) {
            Button("Cancel", role: .cancel) {}
            Button("Reset", role: .destructive) {
                config = LauncherConfig()
                config.save()
                hapticsLight()
            }
        } message: {
            Text("Overlay layout, performance and audio settings return to defaults. Your save data is untouched.")
        }
    }

    private var isProMotion: Bool {
        UIScreen.main.maximumFramesPerSecond > 60
    }

    /// Default | Left-handed | Compact | Custom (+ any named custom presets).
    private var presetChoices: [String] {
        OverlayGeometry.builtInPresets + ["Custom"] +
        config.customPresets.keys.filter { $0 != "Custom" }.sorted()
    }

    private func applyPreset(_ name: String) {
        config.layoutPreset = name
        if name == "Custom" {
            // "Custom" holds the last layout saved from the editor. If the
            // slot is empty just mark the preset (current positions stay).
            if let preset = config.customPresets["Custom"] {
                config.positions = preset.positions
                config.elementSizes = preset.elementSizes
                config.elementOpacity = preset.elementOpacity
                config.elementEnabled = preset.elementEnabled
                config.overlayScale = preset.overlayScale
            }
        } else {
            let preset = config.customPresets[name] ?? OverlayGeometry.presetLayout(name)
            config.positions = preset.positions
            config.elementSizes = preset.elementSizes
            config.elementOpacity = preset.elementOpacity
            config.elementEnabled = preset.elementEnabled
            config.overlayScale = preset.overlayScale
        }
        config.save()
        hapticsLight()
    }

    private func settingLabel(_ text: String) -> some View {
        Text(text)
            .font(.system(size: 14, weight: .semibold, design: .rounded))
            .foregroundColor(.white.opacity(0.85))
            .lineLimit(1)
            .minimumScaleFactor(0.7)
    }

    private func backupSave() { /* hook: copy save file — see wiring notes */ }
    private func restoreSave() { /* hook: restore save file — see wiring notes */ }
}

// MARK: - Reusable rows

struct ToggleRow: View {
    let title: String
    @Binding var isOn: Bool
    var onChange: () -> Void = {}

    var body: some View {
        Toggle(isOn: $isOn) {
            Text(title)
                .font(.system(size: 14, weight: .semibold, design: .rounded))
                .foregroundColor(.white.opacity(0.85))
        }
        .tint(Color.white.opacity(0.8))
        .frame(minHeight: 44)
        .onChange(of: isOn) { _ in hapticsLight(); onChange() }
    }
}

struct SliderRow: View {
    let title: String
    @Binding var value: Double
    let range: ClosedRange<Double>
    var onChange: () -> Void = {}

    var body: some View {
        VStack(alignment: .leading, spacing: 2) {
            HStack {
                Text(title)
                    .font(.system(size: 14, weight: .semibold, design: .rounded))
                    .foregroundColor(.white.opacity(0.85))
                    .lineLimit(1)
                    .minimumScaleFactor(0.7)
                Spacer()
                Text("\(Int((value / (range.upperBound - range.lowerBound == 0 ? 1 : range.upperBound)) * 100))%")
                    .font(.system(size: 12, design: .monospaced))
                    .foregroundColor(.white.opacity(0.55))
            }
            Slider(value: $value, in: range)
                .tint(.white)
                .frame(minHeight: 44)
                .onChange(of: value) { _ in onChange() }
        }
    }
}
