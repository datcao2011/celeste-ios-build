//
//  OverlayEditorView.swift
//  TRUE FULL-SCREEN WYSIWYG overlay editor (landscape).
//
//  Contract:
//  - The canvas fills the ENTIRE screen (ignoresSafeArea). No header rows,
//    no cards, no permanently-on-screen slider panel.
//  - Background = "EditorPreviewBG" asset (Celeste title screen), aspect
//    fill, darkened ~60% + slight blur; falls back to MountainArt when the
//    asset is absent. A thin-outlined 16:9 rect in the center shows where
//    the game really renders (letterbox bars stay dim outside it).
//  - Elements render at their REAL size/opacity via OverlayGeometry — the
//    exact formulas the native overlay applies. Positions stay NORMALIZED
//    to the SAFE-AREA rect (editor = OverlayGeometry = native overlay).
//  - Toolbar is HIDDEN by default. Tap empty canvas (or the invisible 44pt
//    strip at the top edge) to slide it in; it auto-hides after ~3s of no
//    interaction and NEVER hides while dragging/pinch/sliding/alerts.
//    Per-element Size/Opacity/Visible live in a compact popover that
//    appears only while an element is selected, on the OPPOSITE side of
//    the selected element so it never blocks dragging.
//  - Safe zones (notch/island insets + home strip, min margins 12pt sides /
//    20pt bottom) draw as hatched RED bands while an element is selected;
//    drops are clamped live to the nearest valid spot and the element
//    tints red when its frame touches an edge.
//  - All geometry is derived from GeometryReader (never UIScreen.main), so
//    landscapeLeft <-> landscapeRight flips re-layout automatically.
//  - Draft semantics: edits touch a LOCAL copy; Save commits into
//    LauncherConfig (layoutPreset="Custom" + snapshot), Cancel discards
//    (confirm only when dirty), Reset restores the Default preset (confirm).
//

import SwiftUI
import UIKit

struct OverlayEditorView: View {
    @Binding var config: LauncherConfig
    let onDone: () -> Void   // Save or Cancel

    // MARK: - Draft state (committed only on Save)

    @State private var draft = LauncherConfig()
    @State private var original = LauncherConfig()
    @State private var loaded = false

    // MARK: - Editor UI state

    @State private var selected: OverlayElement? = nil
    @State private var snapToGrid = true
    @State private var showGrid = true
    @State private var toolbarVisible = false
    @State private var hideToken = 0        // stale tokens never hide the bar
    @State private var interacting = false  // drag/pinch/slider in progress
    @State private var confirmReset = false
    @State private var confirmCancel = false

    // Gesture scratch
    @State private var dragStartNorm: Vec2?
    @State private var pinchStartSize: Float?

    private let overlapColor = Color(red: 1.00, green: 0.30, blue: 0.30)
    private let redZoneColor = Color(red: 1.00, green: 0.20, blue: 0.20)
    private let barBackground = Color.black.opacity(0.82)

    var body: some View {
        GeometryReader { geo in
            ZStack {
                editorBackground(geo)                       // tap = empty-canvas tap
                gameFrameOutline(geo).allowsHitTesting(false)
                if showGrid && snapToGrid {
                    gridLines(geo).allowsHitTesting(false)
                }

                topTapStrip(geo)                            // 44pt: reveal toolbar

                ForEach(OverlayElement.allCases) { element in
                    elementGhost(element, geo: geo)
                }

                if selected != nil {
                    safeZones(geo)
                        .allowsHitTesting(false)
                        .zIndex(5)
                        .transition(.opacity)
                }

                if toolbarVisible {
                    toolbar(geo)
                        .zIndex(10)
                        .transition(.move(edge: .top))
                }

                if let sel = selected, toolbarVisible {
                    elementPopover(sel, geo: geo)
                        .zIndex(11)
                        .transition(.opacity)
                }
            }
        }
        .ignoresSafeArea()   // full-screen WYSIWYG; insets come from geo.safeAreaInsets
        .onAppear { loadDraft() }
        .alert("Reset to default layout?", isPresented: $confirmReset) {
            Button("Cancel", role: .cancel) { keepToolbar() }
            Button("Reset", role: .destructive) { resetToDefault(); keepToolbar() }
        } message: {
            Text("All elements return to Default positions, sizes and opacity. Save to keep it.")
        }
        .alert("Discard unsaved changes?", isPresented: $confirmCancel) {
            Button("Keep editing", role: .cancel) { keepToolbar() }
            Button("Discard", role: .destructive) { onDone() }
        }
    }

    // MARK: - Geometry helpers (full-screen coords; positions stay safe-normalized)

    /// The real safe-area rect inside the full-screen canvas — the exact
    /// rect element positions are normalized to (same as native overlay).
    private func safeRect(_ geo: GeometryProxy) -> CGRect {
        let ins = geo.safeAreaInsets
        return CGRect(x: ins.leading, y: ins.top,
                      width: max(0, geo.size.width - ins.leading - ins.trailing),
                      height: max(0, geo.size.height - ins.top - ins.bottom))
    }

    /// Drop-valid rect: safe area minus the minimum margins (12pt top/sides,
    /// 20pt bottom) — everything outside is drawn RED while editing.
    private func validRect(_ geo: GeometryProxy) -> CGRect {
        safeRect(geo).inset(by: UIEdgeInsets(top: 12, left: 12, bottom: 20, right: 12))
    }

    /// Largest centered 16:9 rect = where the game really renders.
    private func gameFrame(in size: CGSize) -> CGRect {
        let target: CGFloat = 16.0 / 9.0
        var w = size.width
        var h = w / target
        if h > size.height {
            h = size.height
            w = h * target
        }
        return CGRect(x: (size.width - w) / 2, y: (size.height - h) / 2, width: w, height: h)
    }

    // MARK: - Background, game frame, grid

    private func editorBackground(_ geo: GeometryProxy) -> some View {
        Group {
            if UIImage(named: "EditorPreviewBG") != nil {
                Image("EditorPreviewBG")
                    .resizable()
                    .aspectRatio(contentMode: .fill)
            } else {
                MountainArt()
            }
        }
        .frame(width: geo.size.width, height: geo.size.height)
        .clipped()
        .blur(radius: 2)
        .overlay(Color.black.opacity(0.60))
        .contentShape(Rectangle())
        .onTapGesture { canvasTapped() }
    }

    /// Dim letterbox bars around + dashed outline of the centered 16:9 game
    /// frame, so the user sees where the game really renders.
    private func gameFrameOutline(_ geo: GeometryProxy) -> some View {
        let f = gameFrame(in: geo.size)
        return ZStack {
            Rectangle()
                .fill(Color.black.opacity(0.35))
                .mask(
                    Rectangle()
                        .overlay(
                            Rectangle()
                                .frame(width: f.width, height: f.height)
                                .position(x: f.midX, y: f.midY)
                                .blendMode(.destinationOut)
                        )
                )
                .compositingGroup()

            Rectangle()
                .stroke(Color.white.opacity(0.30),
                        style: StrokeStyle(lineWidth: 1, dash: [6, 5]))
                .frame(width: f.width, height: f.height)
                .position(x: f.midX, y: f.midY)
        }
    }

    private func gridLines(_ geo: GeometryProxy) -> some View {
        let safe = safeRect(geo)
        return GridLines()
            .stroke(Color.white.opacity(0.10), lineWidth: 0.5)
            .frame(width: safe.width, height: safe.height)
            .position(x: safe.midX, y: safe.midY)
    }

    /// Invisible 44pt strip along the top edge — always-available way to
    /// reveal the toolbar. Declared BELOW the element layer, so elements
    /// near the top stay fully draggable.
    private func topTapStrip(_ geo: GeometryProxy) -> some View {
        VStack(spacing: 0) {
            Color.clear
                .frame(height: 44)
                .frame(maxWidth: .infinity)
                .contentShape(Rectangle())
                .onTapGesture { showToolbarNow() }
            Spacer(minLength: 0)
        }
    }

    // MARK: - Element ghosts (REAL size/opacity, native formulas)

    @ViewBuilder
    private func elementGhost(_ element: OverlayElement, geo: GeometryProxy) -> some View {
        let safe = safeRect(geo)
        let valid = validRect(geo)
        let frame = OverlayGeometry.frame(of: element, in: safe, config: draft)
        let isSelected = selected == element
        let isHidden = !OverlayGeometry.isEnabled(of: element, config: draft)
        let isOverlapping = isSelected && overlaps(element, safe: safe)
        let edgeTinted = isSelected && touchesValidEdge(element, safe: safe, valid: valid)

        Group {
            switch element {
            case .stick:
                Circle()
                    .stroke(Color.white.opacity(0.6), lineWidth: 2)
                    .background(Circle().fill(Color.white.opacity(0.12)))
            case .abxy:
                abxyCluster(s: draft.overlayScale * (draft.elementSizes[element.rawValue] ?? 1.0))
            case .lt, .rt:
                FlashButton(title: element.rawValue)
            case .menu, .enter:
                FlashButton(title: element.rawValue.uppercased())
            }
        }
        .frame(width: frame.width, height: frame.height)
        .opacity(Double(OverlayGeometry.effectiveOpacity(of: element, config: draft)) * (isHidden ? 0.18 : 1.0))
        .overlay(
            // ONE stroke only: self-styled previews (ABXY, FlashButtons) get
            // the ghost outline just when it carries meaning.
            Group {
                if showsGhostOutline(element, isSelected: isSelected,
                                     isOverlapping: isOverlapping, isHidden: isHidden) {
                    RoundedRectangle(cornerRadius: 12)
                        .stroke(outlineColor(selected: isSelected, hidden: isHidden,
                                             overlapping: isOverlapping, accent: element.accent),
                                style: StrokeStyle(lineWidth: isSelected ? 2 : 1.5,
                                                   dash: isSelected ? [] : [6, 4]))
                }
            }
        )
        .shadow(color: (isSelected && !isOverlapping) ? element.accent.opacity(0.8) : .clear,
                radius: 12)
        .overlay(
            // Red tint while the element presses against a safe-zone edge.
            RoundedRectangle(cornerRadius: 12)
                .stroke(edgeTinted ? redZoneColor.opacity(0.9) : .clear, lineWidth: 3)
        )
        .onTapGesture { select(element) }
        .gesture(dragGesture(element, safe: safe, valid: valid))
        .simultaneousGesture(pinchGesture(element))
        .position(x: frame.midX, y: frame.midY)
    }

    private func showsGhostOutline(_ element: OverlayElement, isSelected: Bool,
                                   isOverlapping: Bool, isHidden: Bool) -> Bool {
        if element == .stick { return true }
        return isSelected || isOverlapping || isHidden
    }

    private func outlineColor(selected: Bool, hidden: Bool, overlapping: Bool, accent: Color) -> Color {
        if overlapping { return overlapColor }
        if selected { return accent }
        if hidden { return Color.white.opacity(0.3) }
        return Color.white.opacity(0.14)
    }

    /// ABXY with the EXACT native geometry: button d = 52·s, edge gap
    /// 32·s (buttonGap), center offset (d+gap)/2, cluster side 2d+gap.
    /// No group background — the four buttons ARE the cluster; a thin
    /// outline appears only while the cluster is selected (ghost outline
    /// above, drawn around the cluster bounding box).
    private func abxyCluster(s: Float) -> some View {
        let d = CGFloat(OverlayGeometry.baseButtonSize * s)
        let gap = CGFloat(config.buttonGap * s)
        let o = (d + gap) / 2
        return ZStack {
            FlashButton(title: "Y").offset(y: -o)
            FlashButton(title: "A").offset(y: o)
            FlashButton(title: "X").offset(x: -o)
            FlashButton(title: "B").offset(x: o)
        }
    }

    // MARK: - Gestures (canvas + elements ONLY — never the root)

    private func dragGesture(_ element: OverlayElement, safe: CGRect, valid: CGRect) -> some Gesture {
        // Translation-based: finger offset preserved, no jump on start.
        // Rects are captured by VALUE at build time (never the GeometryProxy).
        DragGesture(minimumDistance: 4)
            .onChanged { value in
                interacting = true
                if selected != element { selected = element }
                if dragStartNorm == nil {
                    dragStartNorm = OverlayGeometry.position(of: element, config: draft)
                }
                guard let start = dragStartNorm else { return }
                var nx = start.x + Float(value.translation.width) / max(safe.width, 1)
                var ny = start.y + Float(value.translation.height) / max(safe.height, 1)
                if snapToGrid {
                    nx = OverlayGeometry.snap(nx)
                    ny = OverlayGeometry.snap(ny)
                }
                setPos(Vec2(x: nx, y: ny), element: element, safe: safe, valid: valid)
            }
            .onEnded { _ in
                dragStartNorm = nil
                interacting = false
                LauncherHaptics.light()
                keepToolbar()
            }
    }

    private func pinchGesture(_ element: OverlayElement) -> some Gesture {
        MagnificationGesture()
            .onChanged { value in
                interacting = true
                if selected != element { selected = element }
                if pinchStartSize == nil {
                    pinchStartSize = draft.elementSizes[element.rawValue] ?? 1.0
                }
                draft.elementSizes[element.rawValue] =
                    min(2.0, max(0.4, (pinchStartSize ?? 1.0) * Float(value)))
            }
            .onEnded { _ in
                pinchStartSize = nil
                interacting = false
                LauncherHaptics.light()
                keepToolbar()
            }
    }

    /// Clamp live to the valid rect (safe area + margins) so an element can
    /// never be dropped inside a red zone.
    private func setPos(_ pos: Vec2, element: OverlayElement, safe: CGRect, valid: CGRect) {
        let size = OverlayGeometry.effectiveSize(of: element, config: draft)
        var cx = safe.minX + CGFloat(pos.x) * safe.width
        var cy = safe.minY + CGFloat(pos.y) * safe.height
        cx = min(max(valid.minX + size.width / 2, cx), valid.maxX - size.width / 2)
        cy = min(max(valid.minY + size.height / 2, cy), valid.maxY - size.height / 2)
        draft.positions[element.rawValue] =
            Vec2(x: Float((cx - safe.minX) / max(safe.width, 1)),
                 y: Float((cy - safe.minY) / max(safe.height, 1)))
    }

    private func touchesValidEdge(_ element: OverlayElement, safe: CGRect, valid: CGRect) -> Bool {
        let f = OverlayGeometry.frame(of: element, in: safe, config: draft)
        return f.minX <= valid.minX + 1 || f.maxX >= valid.maxX - 1 ||
               f.minY <= valid.minY + 1 || f.maxY >= valid.maxY - 1
    }

    private func select(_ element: OverlayElement) {
        if selected != element {
            selected = element
            LauncherHaptics.light()
        }
        keepToolbar()
    }

    private func overlaps(_ element: OverlayElement, safe: CGRect) -> Bool {
        let f = OverlayGeometry.frame(of: element, in: safe, config: draft)
        return OverlayElement.allCases.contains { other in
            other != element && f.intersects(OverlayGeometry.frame(of: other, in: safe, config: draft))
        }
    }

    // MARK: - Red safe zones (notch/island + home strip + min margins)

    @ViewBuilder
    private func safeZones(_ geo: GeometryProxy) -> some View {
        let s = geo.size
        let v = validRect(geo)
        ZStack {
            zoneBand(CGRect(x: 0, y: 0, width: s.width, height: v.minY))
            zoneBand(CGRect(x: 0, y: v.maxY, width: s.width, height: s.height - v.maxY))
            if v.minX > 0 {
                zoneBand(CGRect(x: 0, y: v.minY, width: v.minX, height: v.height))
            }
            if v.maxX < s.width {
                zoneBand(CGRect(x: v.maxX, y: v.minY, width: s.width - v.maxX, height: v.height))
            }
        }
    }

    private func zoneBand(_ frame: CGRect) -> some View {
        HatchLines(spacing: 9)
            .stroke(redZoneColor.opacity(0.40),
                    style: StrokeStyle(lineWidth: 1, dash: [3, 4]))
            .background(Rectangle().fill(redZoneColor.opacity(0.14)))
            .frame(width: frame.width, height: frame.height)
            .position(x: frame.midX, y: frame.midY)
            .overlay(
                Group {
                    if frame.height >= 18 && frame.width > 90 {
                        Text("UNSAFE")
                            .font(.system(size: 9, weight: .bold, design: .monospaced))
                            .foregroundColor(redZoneColor.opacity(0.75))
                            .position(x: frame.midX, y: frame.midY)
                    }
                }
            )
    }

    // MARK: - Toolbar (auto-hide, top-most)

    private func toolbar(_ geo: GeometryProxy) -> some View {
        VStack(spacing: 0) {
            ScrollView(.horizontal, showsIndicators: false) {
                HStack(spacing: 8) {
                    Chip(title: "Snap", isOn: snapToGrid) { snapToGrid.toggle(); keepToolbar() }
                    Chip(title: "Grid", isOn: showGrid) { showGrid.toggle(); keepToolbar() }
                    Chip(title: "Reset", isOn: false) { confirmReset = true; keepToolbar() }
                    Chip(title: "Cancel", isOn: false) { cancelEdit() }
                    Chip(title: "Save", isOn: true) { save() }

                    Rectangle()
                        .fill(Color.white.opacity(0.25))
                        .frame(width: 1, height: 26)

                    ForEach(OverlayElement.allCases) { element in
                        Chip(title: element.label, isOn: selected == element) { select(element) }
                    }
                }
                .padding(.horizontal, 12)
            }
            .frame(height: 56)
        }
        .padding(.top, geo.safeAreaInsets.top)   // inside the safe area
        .frame(maxWidth: .infinity, alignment: .top)
        .background(
            barBackground
                .ignoresSafeArea(edges: .top)
                .overlay(
                    Rectangle().fill(Color.white.opacity(0.14)).frame(height: 1),
                    alignment: .bottom
                )
        )
    }

    /// Compact per-element controls, on the OPPOSITE side of the selected
    /// element so they never block dragging it.
    @ViewBuilder
    private func elementPopover(_ element: OverlayElement, geo: GeometryProxy) -> some View {
        let f = OverlayGeometry.frame(of: element, in: safeRect(geo), config: draft)
        let elementNearTop = f.midY < geo.size.height / 2
        let enabled = OverlayGeometry.isEnabled(of: element, config: draft)
        VStack(spacing: 6) {
            Text(element.label)
                .font(.system(size: 11, design: .monospaced))
                .foregroundColor(.white.opacity(0.65))
                .lineLimit(1)
                .minimumScaleFactor(0.7)
            HStack(spacing: 14) {
                VStack(alignment: .leading, spacing: 0) {
                    Text("Size")
                        .font(.system(size: 10, design: .monospaced))
                        .foregroundColor(.white.opacity(0.6))
                    Slider(value: sizeBinding(element), in: 0.4...2.0,
                           onEditingChanged: sliderEditingChanged).tint(.white)
                }
                VStack(alignment: .leading, spacing: 0) {
                    Text("Opacity")
                        .font(.system(size: 10, design: .monospaced))
                        .foregroundColor(.white.opacity(0.6))
                    Slider(value: opacityBinding(element), in: 0.1...1.0,
                           onEditingChanged: sliderEditingChanged).tint(.white)
                }
                VStack(alignment: .leading, spacing: 0) {
                    Text("Visible")
                        .font(.system(size: 10, design: .monospaced))
                        .foregroundColor(.white.opacity(0.6))
                    Chip(title: enabled ? "Visible" : "Hidden", isOn: enabled) {
                        let key = element.rawValue
                        draft.elementEnabled[key] = !(draft.elementEnabled[key] ?? true)
                        keepToolbar()
                    }
                }
            }
        }
        .padding(12)
        .background(
            RoundedRectangle(cornerRadius: 14)
                .fill(barBackground)
                .overlay(RoundedRectangle(cornerRadius: 14).stroke(Color.white.opacity(0.18), lineWidth: 1))
        )
        .frame(maxWidth: 430)
        .padding(.horizontal, 16)
        .frame(maxWidth: .infinity, maxHeight: .infinity,
               alignment: elementNearTop ? .bottom : .top)
        .padding(.bottom, elementNearTop ? geo.safeAreaInsets.bottom + 12 : 0)
        .padding(.top, elementNearTop ? 0 : geo.safeAreaInsets.top + 64)
    }

    private func sizeBinding(_ element: OverlayElement) -> Binding<Double> {
        Binding(
            get: { Double(draft.elementSizes[element.rawValue] ?? 1.0) },
            set: { draft.elementSizes[element.rawValue] = Float($0); keepToolbar() }
        )
    }

    private func opacityBinding(_ element: OverlayElement) -> Binding<Double> {
        Binding(
            get: { Double(OverlayGeometry.effectiveOpacity(of: element, config: draft)) },
            set: { draft.elementOpacity[element.rawValue] = Float($0); keepToolbar() }
        )
    }

    private func sliderEditingChanged(_ editing: Bool) {
        interacting = editing
        if !editing {
            LauncherHaptics.light()
            keepToolbar()
        }
    }

    // MARK: - Toolbar show / auto-hide (never while interacting or alerts)

    private func canvasTapped() {
        if selected != nil {
            withAnimation(.easeInOut(duration: 0.15)) { selected = nil }
            keepToolbar()
        } else if toolbarVisible {
            withAnimation(.easeInOut(duration: 0.25)) { toolbarVisible = false }
        } else {
            showToolbarNow()
        }
    }

    private func showToolbarNow() {
        guard !toolbarVisible else { keepToolbar(); return }
        withAnimation(.easeInOut(duration: 0.25)) { toolbarVisible = true }
        keepToolbar()
    }

    /// Re-arm the ~3s auto-hide timer. Any interaction bumps the token so
    /// stale timers become no-ops; hide is skipped while a gesture, slider
    /// edit or confirm dialog is active.
    private func keepToolbar() {
        guard toolbarVisible else { return }
        hideToken += 1
        let token = hideToken
        DispatchQueue.main.asyncAfter(deadline: .now() + 3.0) {
            if hideToken == token, toolbarVisible, !interacting, !confirmReset, !confirmCancel {
                withAnimation(.easeInOut(duration: 0.25)) { toolbarVisible = false }
            }
        }
    }

    // MARK: - Draft actions (commit only on Save)

    private func loadDraft() {
        guard !loaded else { return }
        draft = config
        original = config
        loaded = true
    }

    private var isDirty: Bool {
        draft.positions != original.positions ||
        draft.elementSizes != original.elementSizes ||
        draft.elementOpacity != original.elementOpacity ||
        draft.elementEnabled != original.elementEnabled ||
        draft.overlayScale != original.overlayScale
    }

    private func save() {
        config.positions = draft.positions
        config.elementSizes = draft.elementSizes
        config.elementOpacity = draft.elementOpacity
        config.elementEnabled = draft.elementEnabled
        config.overlayScale = draft.overlayScale
        config.layoutPreset = "Custom"
        config.customPresets["Custom"] = currentLayout()
        config.save()
        LauncherHaptics.light()
        onDone()
    }

    private func cancelEdit() {
        if isDirty {
            confirmCancel = true
            keepToolbar()
        } else {
            onDone()
        }
    }

    private func resetToDefault() {
        let preset = OverlayGeometry.presetLayout("Default")
        draft.positions = preset.positions
        draft.elementSizes = preset.elementSizes
        draft.elementOpacity = preset.elementOpacity
        draft.elementEnabled = preset.elementEnabled
        draft.overlayScale = preset.overlayScale
        LauncherHaptics.medium()
    }

    private func currentLayout() -> OverlayLayout {
        OverlayLayout(
            positions: draft.positions,
            elementSizes: draft.elementSizes,
            elementOpacity: draft.elementOpacity,
            elementEnabled: draft.elementEnabled,
            overlayScale: draft.overlayScale
        )
    }
}

// MARK: - Hatch pattern for the red safe-zone bands

private struct HatchLines: Shape {
    var spacing: CGFloat = 9

    func path(in rect: CGRect) -> Path {
        var p = Path()
        var x = -rect.height
        while x < rect.width {
            p.move(to: CGPoint(x: x, y: rect.maxY))
            p.addLine(to: CGPoint(x: x + rect.height, y: rect.minY))
            x += spacing
        }
        return p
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

// MARK: - Previews (small/old-device test matrix)

struct OverlayEditorView_Previews: PreviewProvider {
    struct Wrapper: View {
        @State private var config = LauncherConfig()
        var body: some View {
            OverlayEditorView(config: $config) {}
        }
    }

    static func sized(_ width: CGFloat, _ height: CGFloat, _ name: String) -> some View {
        Wrapper()
            .previewLayout(.fixed(width: width, height: height))
            .previewDisplayName(name)
    }

    static var previews: some View {
        Group {
            sized(667, 375, "iPhone 8 landscape 667x375")
            sized(812, 375, "Notch landscape 812x375")
            sized(932, 430, "Pro Max landscape 932x430")
            sized(1194, 834, "iPad landscape 1194x834")
        }
    }
}
