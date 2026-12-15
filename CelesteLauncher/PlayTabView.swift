//
//  PlayTabView.swift
//  PLAY tab: key art, LAUNCH, info row, save slot card.
//
//  Layout contract (small/old 16:9 iPhones in landscape — iPhone 8 / SE 2/3,
//  ~667x375pt, zero side safe area):
//  - Everything lives in ONE VStack inside a GeometryReader — elements are
//    laid out relative to each other and can never overlap.
//  - geo.size.height < 400 switches to the COMPACT layout: no in-content
//    title (CELESTE stays in the sidebar), smaller LAUNCH button (~52pt,
//    still ≥44pt touch target), info pills collapsed to one summary line,
//    save card as a slim row with Backup/Edit controls in a Menu (ellipsis).
//  - A ScrollView is the last-resort fallback: when content exceeds the
//    viewport nothing becomes unreachable.
//  - Sizing uses GeometryReader only — never UIScreen.main.bounds.
//

import SwiftUI

struct PlayTabView: View {
    @Binding var config: LauncherConfig
    let onLaunch: () -> Void
    let onEditControls: () -> Void

    @State private var pulse = false

    var body: some View {
        GeometryReader { geo in
            let compact = geo.size.height < 400
            ZStack {
                // Key art: layered mountain silhouettes with slow drift
                MountainArt()
                    .ignoresSafeArea()
                    .allowsHitTesting(false)

                ScrollView(.vertical, showsIndicators: false) {
                    VStack(alignment: .trailing, spacing: compact ? 10 : 14) {
                        if !compact {
                            // Regular heights only: title in the content area.
                            // Compact keeps CELESTE in the sidebar exclusively.
                            HStack(spacing: 8) {
                                pixelHeading("CELESTE", size: 26)
                                    .lineLimit(1)
                                    .minimumScaleFactor(0.7)
                                Spacer()
                            }
                            .frame(maxWidth: .infinity, alignment: .leading)
                        }

                        Spacer(minLength: compact ? 6 : 16)

                        // Primary LAUNCH button — glowing, pulsing
                        GlowButton(title: "LAUNCH",
                                   color: Color(red: 1.0, green: 0.52, blue: 0.63),
                                   compact: compact) {
                            onLaunch()
                        }
                        .scaleEffect(pulse ? 1.03 : 1.0)
                        .animation(.easeInOut(duration: 1.4).repeatForever(autoreverses: true), value: pulse)
                        .onAppear { pulse = true }

                        // Info row: pills (regular) or one summary line (compact)
                        if compact {
                            HStack {
                                Spacer()
                                infoPill(summaryLine, fillWidth: true)
                            }
                        } else {
                            HStack(spacing: 10) {
                                infoPill(fpsLabel)
                                infoPill(resolutionLabel)
                                infoPill("Controls: \(config.layoutPreset)")
                                if let last = config.lastPlayed {
                                    infoPill("Last played: \(RelativeDateTimeFormatter().localizedString(for: last, relativeTo: Date()))")
                                }
                            }
                            .font(.system(size: 12, design: .monospaced))
                        }

                        // Save slot card + quick actions
                        if compact {
                            compactSaveRow
                        } else {
                            regularSaveRow
                        }
                    }
                    .padding(24)
                    .frame(maxWidth: .infinity, minHeight: geo.size.height, alignment: .bottom)
                }
            }
        }
    }

    // MARK: - Derived labels

    private var fpsLabel: String {
        config.fpsCap == LauncherConfig.fpsUnlimited ? "Unlimited FPS" : "\(config.fpsCap) FPS"
    }

    /// Compact single-line summary, e.g. "60 FPS · 1080p · Default".
    private var summaryLine: String {
        var parts = [fpsLabel, resolutionLabel, config.layoutPreset]
        if let last = config.lastPlayed {
            parts.append("Last: \(RelativeDateTimeFormatter().localizedString(for: last, relativeTo: Date()))")
        }
        return parts.joined(separator: " · ")
    }

    // MARK: - Save rows

    private var regularSaveRow: some View {
        HStack(spacing: 12) {
            GlassCard(corner: 16) {
                saveCardContent
            }

            VStack(spacing: 10) {
                smallAction("arrow.up.doc", "Backup save") { backupSave() }
                smallAction("slider.horizontal.3", "Edit controls layout") { onEditControls() }
            }
        }
        .padding(.bottom, 18)
    }

    /// Slim row + compact overflow menu so nothing overlaps on 375pt heights.
    private var compactSaveRow: some View {
        HStack(spacing: 10) {
            GlassCard(corner: 12) {
                saveCardContent
                    .frame(maxWidth: .infinity, alignment: .leading)
            }

            Menu {
                Button("Backup save") { backupSave() }
                Button("Edit controls layout") { onEditControls() }
            } label: {
                Image(systemName: "ellipsis.circle.fill")
                    .font(.system(size: 22))
                    .foregroundColor(.white)
                    .frame(minWidth: 44, minHeight: 44)
                    .background(
                        Circle().fill(Color.white.opacity(0.12))
                            .overlay(Circle().stroke(Color.white.opacity(0.3), lineWidth: 1))
                    )
                    .contentShape(Circle())
            }
            .accessibilityLabel("More save and controls actions")
        }
        .padding(.bottom, 8)
    }

    private var saveCardContent: some View {
        VStack(alignment: .leading, spacing: 4) {
            Text("Save slot")
                .font(.system(size: 11, weight: .bold, design: .rounded))
                .foregroundColor(Color.white.opacity(0.5))
            Text("Chapter \(max(config.chapterProgress, 1)) · \(formatPlayTime(config.playTimeSeconds)) · \(config.strawberries) ★")
                .font(.system(size: 14, weight: .semibold, design: .rounded))
                .foregroundColor(.white)
                .lineLimit(1)
                .minimumScaleFactor(0.7)
        }
        .frame(maxWidth: 320, alignment: .leading)
    }

    // MARK: - Bits

    private func infoPill(_ text: String, fillWidth: Bool = false) -> some View {
        Text(text)
            .font(.system(size: 12, design: .monospaced))
            .lineLimit(1)
            .minimumScaleFactor(0.7)
            .padding(.horizontal, 10)
            .frame(minHeight: 30, alignment: .center)
            .frame(maxWidth: fillWidth ? .infinity : nil, alignment: fillWidth ? .trailing : .center)
            .background(Capsule().fill(Color.black.opacity(0.35)))
            .overlay(Capsule().stroke(Color.white.opacity(0.18), lineWidth: 1))
            .foregroundColor(Color.white.opacity(0.85))
    }

    private func smallAction(_ icon: String, _ title: String, action: @escaping () -> Void) -> some View {
        Button {
            hapticsLight()
            action()
        } label: {
            HStack(spacing: 8) {
                Image(systemName: icon)
                Text(title)
                    .font(.system(size: 13, weight: .semibold, design: .rounded))
                    .lineLimit(1)
                    .minimumScaleFactor(0.7)
            }
            .foregroundColor(.white)
            .frame(minHeight: 44)
            .padding(.horizontal, 14)
            .background(
                Capsule().fill(Color.white.opacity(0.12))
                    .overlay(Capsule().stroke(Color.white.opacity(0.3), lineWidth: 1))
            )
            .contentShape(Capsule())
        }
        .buttonStyle(PlainButtonStyle())
    }

    private var resolutionLabel: String {
        let scale = config.resolutionScale
        let base = 1080
        return "\(Int((Float(base) * scale).rounded()))p"
    }

    private func formatPlayTime(_ seconds: Int) -> String {
        let h = seconds / 3600, m = (seconds % 3600) / 60
        return h > 0 ? "\(h)h \(m)m" : "\(m)m"
    }

    private func backupSave() {
        // Copy save file to Documents/Backups (wiring note: real save lives in
        // XamarinEssentials/AppData; hook into C# via UserDefaults command).
    }
}

// MARK: - Previews (small/old-device test matrix)

struct PlayTabView_Previews: PreviewProvider {
    struct Wrapper: View {
        @State private var config = LauncherConfig()
        var body: some View {
            PlayTabView(config: $config, onLaunch: {}, onEditControls: {})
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
            sized(568, 320, "SE 1st gen landscape 568x320")
            sized(812, 375, "Notch landscape 812x375")
            sized(932, 430, "Pro Max landscape 932x430")
            sized(1194, 834, "iPad portrait 1194x834")
        }
    }
}

// MARK: - Mountain key art (placeholder; replace with real art asset)
struct MountainArt: View {
    var body: some View {
        GeometryReader { geo in
            let w = geo.size.width, h = geo.size.height
            ZStack {
                // stars
                ParticleView(count: 26)

                // far mountain
                MountainShape(peaks: 5, height: 0.42)
                    .fill(Color(red: 0.16, green: 0.14, blue: 0.34))
                    .frame(width: w, height: h, alignment: .bottom)
                    .offset(x: -20)
                // mid mountain
                MountainShape(peaks: 3, height: 0.55)
                    .fill(Color(red: 0.12, green: 0.10, blue: 0.26))
                    .frame(width: w, height: h, alignment: .bottom)
                // near mountain
                MountainShape(peaks: 2, height: 0.68)
                    .fill(Color(red: 0.07, green: 0.06, blue: 0.18))
                    .frame(width: w, height: h, alignment: .bottom)
                    .offset(x: 30)
            }
        }
    }
}

struct MountainShape: Shape {
    var peaks: Int
    var height: CGFloat

    func path(in rect: CGRect) -> Path {
        var path = Path()
        let baseY = rect.height
        let topY = rect.height * (1 - height)
        path.move(to: CGPoint(x: 0, y: baseY))
        let step = rect.width / CGFloat(peaks)
        for i in 0...peaks {
            let x = CGFloat(i) * step + (i % 2 == 0 ? 0 : step * 0.25)
            let y = i % 2 == 0 ? topY + CGFloat.random(in: 0...(rect.height * 0.1)) : baseY - rect.height * 0.05
            path.addLine(to: CGPoint(x: min(x, rect.width), y: y))
        }
        path.addLine(to: CGPoint(x: rect.width, y: baseY))
        path.closeSubpath()
        return path
    }
}
