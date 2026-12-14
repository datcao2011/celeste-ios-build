//
//  OverlayEditorView.swift
//  Full-screen landscape editor over a game-preview background.
//
//  - Draggable elements: stick, ABXY, LT, RT, MENU, ENTER.
//  - Positions are NORMALIZED to the safe-area rect (0..1, element CENTER),
//    clamped fully inside it — same math as OverlayGeometry, mirrored by the
//    native SDL overlay.
//  - Per-element size + opacity sliders, pinch-to-resize, snap-to-grid
//    (1/20 of the safe rect), live preview.
//  - Save writes into LauncherConfig and calls config.save().
//  - Presets: Default / Left-handed / Compact + named custom presets.
//

import SwiftUI

struct OverlayEditorView: View {
    @Binding var config: LauncherConfig
    let onDone: () -> Void   // Save or Cancel

    @State private var selected: OverlayElement = .stick
    @State private var snapToGrid = true
    @State private var namingPreset = false
    @State private var presetName = ""

    var body: some View {
        ZStack {
            Color.black.ignoresSafeArea()

            VStack(spacing: 0) {
                toolbar
                editorCanvas
                    .clipShape(RoundedRectangle(cornerRadius: 18))
                    .overlay(RoundedRectangle(cornerRadius: 18)
                        .stroke(Color.white.opacity(0.15), lineWidth: 1))
                    .padding(.horizontal, 16)
                controls
            }
        }
        .alert("Save layout as…", isPresented: $namingPreset) {
            TextField("Preset name", text: $presetName)
            Button("Save") { savePreset() }
            Button("Cancel", role: .cancel) {}
        }
    }

    // MARK: - Toolbar

    private var toolbar: some View {
        HStack(spacing: 8) {
            pixelHeading("Edit layout", size: 17)
            Spacer()
            Chip(title: "Snap", isOn: snapToGrid) { snapToGrid.toggle() }
            Chip(title: "Reset", isOn: false) { resetToDefault() }
            Chip(title: "Save preset", isOn: false) { namingPreset = true }
            Chip(title: "Cancel", isOn: false) { onDone() }
            Chip(title: "Save", isOn: true) { save() }
        }
        .padding(.horizontal, 16)
        .frame(minHeight: 52)
    }

    // MARK: - Editor canvas (safe-area rect = live preview rect)

    private var editorCanvas: some View {
        GeometryReader { geo in
            let safeSize = geo.size   // respects safe area (no ignoresSafeArea here)
            ZStack {
                MountainArt().opacity(0.55)

                ForEach(OverlayElement.allCases) { element in
                    elementGhost(element, safeSize: safeSize)
                        .position(elementPoint(element, safeSize: safeSize))
                        .onTapGesture { selected = element }
                        .gesture(dragGesture(element, safeSize: safeSize))
                        .simultaneousGesture(pinchGesture(element))
                }
            }
        }
    }

    private func elementPoint(_ element: OverlayElement, safeSize: CGSize) -> CGPoint {
        let frame = OverlayGeometry.frame(of: element, in: CGRect(origin: .zero, size: safeSize), config: config)
        return CGPoint(x: frame.midX, y: frame.midY)
    }

    @ViewBuilder
    private func elementGhost(_ element: OverlayElement, safeSize: CGSize) -> some View {
        let frame = OverlayGeometry.frame(of: element, in: CGRect(origin: .zero, size: safeSize), config: config)
        let isSelected = selected == element
        Group {
            switch element {
            case .stick:
                Circle()
                    .stroke(Color.white.opacity(0.6), lineWidth: 2)
                    .background(Circle().fill(Color.white.opacity(0.12)))
            case .abxy:
                abxyCluster(d: frame.width * 0.34)
            case .lt, .rt:
                FlashButton(title: element.rawValue)
            case .menu, .enter:
                FlashButton(title: element.rawValue.uppercased())
            }
        }
        .frame(width: frame.width, height: frame.height)
        .opacity(Double(OverlayGeometry.effectiveOpacity(of: element, config: config)))
        .overlay(
            RoundedRectangle(cornerRadius: 12)
                .stroke(isSelected ? element.accent : Color.clear,
                        style: StrokeStyle(lineWidth: 2, dash: [6, 4]))
                .padding(-6)
        )
    }

    private func abxyCluster(d: CGFloat) -> some View {
        let o = (d + CGFloat(config.buttonGap) * config.overlayScale) / 2
        return ZStack {
            FlashButton(title: "Y").offset(y: -o)
            FlashButton(title: "A").offset(y: o)
            FlashButton(title: "X").offset(x: -o)
            FlashButton(title: "B").offset(x: o)
        }
        .frame(width: d, height: d)
    }

    // MARK: - Gestures

    private func dragGesture(_ element: OverlayElement, safeSize: CGSize) -> some Gesture {
        DragGesture()
            .onChanged { value in
                selected = element
                var nx = Float(value.location.x / max(safeSize.width, 1))
                var ny = Float(value.location.y / max(safeSize.height, 1))
                if snapToGrid {
                    nx = OverlayGeometry.snap(nx)
                    ny = OverlayGeometry.snap(ny)
                }
                setNormalized(Vec2(x: nx, y: ny), element: element, safeSize: safeSize)
            }
            .onEnded { _ in LauncherHaptics.light() }
    }

    @State private var pinchStartSize: Float?

    private func pinchGesture(_ element: OverlayElement) -> some Gesture {
        // MagnificationGesture's value is cumulative from gesture start.
        MagnificationGesture()
            .onChanged { value in
                selected = element
                if pinchStartSize == nil {
                    pinchStartSize = config.elementSizes[element.rawValue] ?? 1.0
                }
                config.elementSizes[element.rawValue] =
                    min(2.0, max(0.4, (pinchStartSize ?? 1.0) * Float(value)))
            }
            .onEnded { _ in
                pinchStartSize = nil
                LauncherHaptics.light()
            }
    }

    private func setNormalized(_ pos: Vec2, element: OverlayElement, safeSize: CGSize) {
        let clamped = OverlayGeometry.clampNormalized(pos, element: element, in: safeSize, config: config)
        config.positions[element.rawValue] = clamped
    }

    // MARK: - Controls (element chips + per-element sliders)

    private var controls: some View {
        VStack(spacing: 6) {
            ScrollView(.horizontal, showsIndicators: false) {
                HStack(spacing: 8) {
                    ForEach(OverlayElement.allCases) { element in
                        Chip(title: element.label, isOn: selected == element) { selected = element }
                    }
                }
                .padding(.horizontal, 16)
            }
            HStack(spacing: 14) {
                VStack(alignment: .leading, spacing: 0) {
                    sliderLabel("Size")
                    Slider(value: Binding(
                        get: { Double(config.elementSizes[selected.rawValue] ?? 1.0) },
                        set: { config.elementSizes[selected.rawValue] = Float($0) }
                    ), in: 0.4...2.0).tint(.white)
                }
                VStack(alignment: .leading, spacing: 0) {
                    sliderLabel("Opacity")
                    Slider(value: Binding(
                        get: { Double(OverlayGeometry.effectiveOpacity(of: selected, config: config)) },
                        set: { config.elementOpacity[selected.rawValue] = Float($0) }
                    ), in: 0.1...1.0).tint(.white)
                }
            }
            .padding(.horizontal, 20)
            .padding(.bottom, 10)
        }
    }

    private func sliderLabel(_ text: String) -> some View {
        Text("\(text) · \(selected.label)")
            .font(.system(size: 11, design: .monospaced))
            .foregroundColor(.white.opacity(0.6))
    }

    // MARK: - Actions

    private func save() {
        config.layoutPreset = "Custom"
        config.save()
        LauncherHaptics.light()
        onDone()
    }

    private func savePreset() {
        let name = presetName.trimmingCharacters(in: .whitespaces)
        guard !name.isEmpty else { return }
        config.customPresets[name] = currentLayout()
        config.layoutPreset = name
        config.save()
        presetName = ""
        LauncherHaptics.light()
    }

    private func resetToDefault() {
        let preset = OverlayGeometry.presetLayout("Default")
        config.positions = preset.positions
        config.elementSizes = preset.elementSizes
        config.elementOpacity = preset.elementOpacity
        config.overlayScale = preset.overlayScale
        config.layoutPreset = "Default"
        config.save()
        LauncherHaptics.light()
    }

    private func currentLayout() -> OverlayLayout {
        OverlayLayout(
            positions: config.positions,
            elementSizes: config.elementSizes,
            elementOpacity: config.elementOpacity,
            overlayScale: config.overlayScale
        )
    }
}
