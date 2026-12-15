//
//  OverlayEditorView.swift
//  Full-screen landscape editor over a game-preview (key art) background.
//
//  - Draggable elements: stick, ABXY (moves as a group), LT, RT, MENU, ENTER.
//  - Tap selects (glow + light haptic); drag moves with NO jump (translation-
//    based, finger offset preserved); pinch on the selected element or the
//    Size slider resizes; per-element Opacity + Visible controls.
//  - Snap-to-grid (1/20 of the safe rect) draws faint grid lines while on.
//  - Center alignment guides vs other elements / safe-area center; red tint
//    when the selected element overlaps another.
//  - Top bar: [Snap] [Reset] [Cancel] [Save]. Reset restores the Default
//    preset (confirm). Cancel discards (confirm only when dirty). Save
//    commits into LauncherConfig (layoutPreset = "Custom" + reserved
//    "Custom" snapshot) and dismisses.
//  - Draft semantics: edits touch the config binding live but nothing is
//    persisted until Save; Cancel restores the snapshot taken on appear.
//  - Positions are NORMALIZED to the safe-area rect (0..1, element CENTER),
//    clamped fully inside it — same math as OverlayGeometry, mirrored by the
//    native SDL overlay.
//

import SwiftUI

struct OverlayEditorView: View {
    @Binding var config: LauncherConfig
    let onDone: () -> Void   // Save or Cancel

    @State private var selected: OverlayElement = .stick
    @State private var snapToGrid = true
    @State private var original = LauncherConfig()   // snapshot for Cancel/dirty
    @State private var confirmReset = false
    @State private var confirmCancel = false

    @State private var dragStartNorm: Vec2?
    @State private var pinchStartSize: Float?

    private let overlapColor = Color(red: 1.00, green: 0.30, blue: 0.30)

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
        .onAppear { original = config }
        .alert("Reset to default layout?", isPresented: $confirmReset) {
            Button("Cancel", role: .cancel) {}
            Button("Reset", role: .destructive) { resetToDefault() }
        } message: {
            Text("All elements return to Default positions, sizes and opacity. Save to keep it.")
        }
        .alert("Discard unsaved changes?", isPresented: $confirmCancel) {
            Button("Keep editing", role: .cancel) {}
            Button("Discard", role: .destructive) { discardChanges() }
        }
    }

    // MARK: - Toolbar ([Snap] [Reset] [Cancel] [Save])

    private var toolbar: some View {
        HStack(spacing: 8) {
            pixelHeading("Edit overlay", size: 17)
            Spacer()
            Chip(title: "Snap", isOn: snapToGrid) { snapToGrid.toggle() }
            Chip(title: "Reset", isOn: false) { confirmReset = true }
            Chip(title: "Cancel", isOn: false) { cancelEdit() }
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
                // Static game-preview / key art so placement looks realistic.
                MountainArt().opacity(0.7).allowsHitTesting(false)

                if snapToGrid {
                    GridLines()
                        .stroke(Color.white.opacity(0.07), lineWidth: 0.5)
                        .allowsHitTesting(false)
                }

                alignmentGuides(safeSize: safeSize)

                ForEach(OverlayElement.allCases) { element in
                    elementGhost(element, safeSize: safeSize)
                        .position(elementPoint(element, safeSize: safeSize))
                        .onTapGesture { select(element) }
                        .gesture(dragGesture(element, safeSize: safeSize))
                        .simultaneousGesture(pinchGesture(element))
                }
            }
        }
    }

    private func select(_ element: OverlayElement) {
        if selected != element {
            selected = element
            LauncherHaptics.light()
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
        let isHidden = !OverlayGeometry.isEnabled(of: element, config: config)
        let isOverlapping = isSelected && overlaps(element, safeSize: safeSize)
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
        .opacity(Double(OverlayGeometry.effectiveOpacity(of: element, config: config)) * (isHidden ? 0.18 : 1.0))
        .background(
            RoundedRectangle(cornerRadius: 12)
                .fill(isOverlapping ? overlapColor.opacity(0.20) : Color.clear)
                .padding(-6)
        )
        .overlay(
            RoundedRectangle(cornerRadius: 12)
                .stroke(outlineColor(selected: isSelected, hidden: isHidden, overlapping: isOverlapping, accent: element.accent),
                        style: StrokeStyle(lineWidth: isSelected ? 2 : 1.5, dash: isSelected ? [] : [6, 4]))
                .padding(-6)
        )
        .shadow(color: (isSelected && !isOverlapping) ? element.accent.opacity(0.8) : .clear,
                radius: 12, x: 0, y: 0)
    }

    private func outlineColor(selected: Bool, hidden: Bool, overlapping: Bool, accent: Color) -> Color {
        if overlapping { return overlapColor }
        if selected { return accent }
        if hidden { return Color.white.opacity(0.3) }
        return Color.white.opacity(0.14)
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
        // Translation-based: the element keeps its finger offset — no jump
        // when the drag starts away from the element center.
        DragGesture(minimumDistance: 4)
            .onChanged { value in
                if selected != element { selected = element }
                if dragStartNorm == nil {
                    dragStartNorm = OverlayGeometry.position(of: element, config: config)
                }
                guard let start = dragStartNorm else { return }
                var nx = start.x + Float(value.translation.width) / max(safeSize.width, 1)
                var ny = start.y + Float(value.translation.height) / max(safeSize.height, 1)
                if snapToGrid {
                    nx = OverlayGeometry.snap(nx)
                    ny = OverlayGeometry.snap(ny)
                }
                setNormalized(Vec2(x: nx, y: ny), element: element, safeSize: safeSize)
            }
            .onEnded { _ in
                dragStartNorm = nil
                LauncherHaptics.light()
            }
    }

    private func pinchGesture(_ element: OverlayElement) -> some Gesture {
        // MagnificationGesture's value is cumulative from gesture start.
        MagnificationGesture()
            .onChanged { value in
                if selected != element { selected = element }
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

    // MARK: - Overlap + alignment guides

    private func frameOf(_ element: OverlayElement, safeSize: CGSize) -> CGRect {
        OverlayGeometry.frame(of: element, in: CGRect(origin: .zero, size: safeSize), config: config)
    }

    private func overlaps(_ element: OverlayElement, safeSize: CGSize) -> Bool {
        let f = frameOf(element, safeSize: safeSize)
        return OverlayElement.allCases.contains { other in
            other != element && f.intersects(frameOf(other, safeSize: safeSize))
        }
    }

    /// Vertical/horizontal guide when the selected center aligns (±0.012 of
    /// the safe rect) with another element's center or the safe-area center.
    @ViewBuilder
    private func alignmentGuides(safeSize: CGSize) -> some View {
        let me = OverlayGeometry.position(of: selected, config: config)
        let eps: Float = 0.012
        var vx: CGFloat? = abs(me.x - 0.5) < eps ? safeSize.width * 0.5 : nil
        var hy: CGFloat? = abs(me.y - 0.5) < eps ? safeSize.height * 0.5 : nil
        for e in OverlayElement.allCases where e != selected {
            let p = OverlayGeometry.position(of: e, config: config)
            if vx == nil && abs(me.x - p.x) < eps { vx = CGFloat(p.x) * safeSize.width }
            if hy == nil && abs(me.y - p.y) < eps { hy = CGFloat(p.y) * safeSize.height }
        }
        let guide = Color(red: 0.37, green: 0.92, blue: 0.83).opacity(0.55)
        ZStack {
            if let x = vx {
                Path { p in
                    p.move(to: CGPoint(x: x, y: 0))
                    p.addLine(to: CGPoint(x: x, y: safeSize.height))
                }
                .stroke(guide, style: StrokeStyle(lineWidth: 1, dash: [4, 6]))
            }
            if let y = hy {
                Path { p in
                    p.move(to: CGPoint(x: 0, y: y))
                    p.addLine(to: CGPoint(x: safeSize.width, y: y))
                }
                .stroke(guide, style: StrokeStyle(lineWidth: 1, dash: [4, 6]))
            }
        }
        .allowsHitTesting(false)
    }

    // MARK: - Controls (element chips + per-element sliders + visible)

    private var controls: some View {
        VStack(spacing: 6) {
            ScrollView(.horizontal, showsIndicators: false) {
                HStack(spacing: 8) {
                    ForEach(OverlayElement.allCases) { element in
                        Chip(title: element.label, isOn: selected == element) { select(element) }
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
                VStack(alignment: .leading, spacing: 0) {
                    sliderLabel("Element")
                    Chip(title: OverlayGeometry.isEnabled(of: selected, config: config) ? "Visible" : "Hidden",
                         isOn: OverlayGeometry.isEnabled(of: selected, config: config)) {
                        let key = selected.rawValue
                        config.elementEnabled[key] = !(config.elementEnabled[key] ?? true)
                    }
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

    // MARK: - Actions (draft semantics: nothing persists until Save)

    private var isDirty: Bool {
        config.positions != original.positions ||
        config.elementSizes != original.elementSizes ||
        config.elementOpacity != original.elementOpacity ||
        config.elementEnabled != original.elementEnabled ||
        config.overlayScale != original.overlayScale
    }

    private func save() {
        config.layoutPreset = "Custom"
        config.customPresets["Custom"] = currentLayout()   // reserved slot for the preset chip
        config.save()
        LauncherHaptics.light()
        onDone()
    }

    private func cancelEdit() {
        if isDirty {
            confirmCancel = true
        } else {
            onDone()
        }
    }

    private func discardChanges() {
        config.positions = original.positions
        config.elementSizes = original.elementSizes
        config.elementOpacity = original.elementOpacity
        config.elementEnabled = original.elementEnabled
        config.overlayScale = original.overlayScale
        onDone()
    }

    private func resetToDefault() {
        let preset = OverlayGeometry.presetLayout("Default")
        config.positions = preset.positions
        config.elementSizes = preset.elementSizes
        config.elementOpacity = preset.elementOpacity
        config.elementEnabled = preset.elementEnabled
        config.overlayScale = preset.overlayScale
        LauncherHaptics.medium()
    }

    private func currentLayout() -> OverlayLayout {
        OverlayLayout(
            positions: config.positions,
            elementSizes: config.elementSizes,
            elementOpacity: config.elementOpacity,
            elementEnabled: config.elementEnabled,
            overlayScale: config.overlayScale
        )
    }
}

// MARK: - Snap grid (1/20 of the safe rect, matches OverlayGeometry.snap)

private struct GridLines: Shape {
    func path(in rect: CGRect) -> Path {
        var p = Path()
        for i in 0...20 {
            let x = rect.width * CGFloat(i) / 20.0
            p.move(to: CGPoint(x: x, y: 0))
            p.addLine(to: CGPoint(x: x, y: rect.height))
            let y = rect.height * CGFloat(i) / 20.0
            p.move(to: CGPoint(x: 0, y: y))
            p.addLine(to: CGPoint(x: rect.width, y: y))
        }
        return p
    }
}
