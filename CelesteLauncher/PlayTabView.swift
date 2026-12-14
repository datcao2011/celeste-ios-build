//
//  PlayTabView.swift
//  PLAY tab: key art, LAUNCH, info row, save slot card.
//

import SwiftUI

struct PlayTabView: View {
    @Binding var config: LauncherConfig
    let onLaunch: () -> Void
    let onEditControls: () -> Void

    @State private var pulse = false

    var body: some View {
        GeometryReader { geo in
            ZStack {
                // Key art: layered mountain silhouettes with slow drift
                MountainArt()
                    .ignoresSafeArea()
                    .allowsHitTesting(false)

                VStack(alignment: .trailing, spacing: 14) {
                    Spacer()

                    // Primary LAUNCH button — glowing, pulsing
                    GlowButton(title: "LAUNCH", color: Color(red: 1.0, green: 0.52, blue: 0.63)) {
                        onLaunch()
                    }
                    .scaleEffect(pulse ? 1.03 : 1.0)
                    .animation(.easeInOut(duration: 1.4).repeatForever(autoreverses: true), value: pulse)
                    .onAppear { pulse = true }

                    // Info row
                    HStack(spacing: 10) {
                        infoPill("\(config.fpsCap == LauncherConfig.fpsUnlimited ? "Unlimited" : "\(config.fpsCap)") FPS")
                        infoPill(resolutionLabel)
                        infoPill("Controls: \(config.layoutPreset)")
                        if let last = config.lastPlayed {
                            infoPill("Last played: \(RelativeDateTimeFormatter().localizedString(for: last, relativeTo: Date()))")
                        }
                    }
                    .font(.system(size: 12, design: .monospaced))

                    // Save slot card + quick actions
                    HStack(spacing: 12) {
                        GlassCard(corner: 16) {
                            VStack(alignment: .leading, spacing: 6) {
                                Text("Save slot")
                                    .font(.system(size: 12, weight: .bold, design: .rounded))
                                    .foregroundColor(Color.white.opacity(0.5))
                                Text("Chapter \(max(config.chapterProgress, 1)) · \(formatPlayTime(config.playTimeSeconds)) · \(config.strawberries) ★")
                                    .font(.system(size: 15, weight: .semibold, design: .rounded))
                                    .foregroundColor(.white)
                            }
                            .frame(maxWidth: 320, alignment: .leading)
                        }

                        VStack(spacing: 10) {
                            smallAction("arrow.up.doc", "Backup save") { backupSave() }
                            smallAction("slider.horizontal.3", "Edit controls layout") { onEditControls() }
                        }
                    }
                    .padding(.bottom, 18)
                }
                .padding(24)
                .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .trailing)
            }
        }
    }

    private var resolutionLabel: String {
        let scale = config.resolutionScale
        let base = 1080
        return "\(Int((Float(base) * scale).rounded()))p"
    }

    private func infoPill(_ text: String) -> some View {
        Text(text)
            .lineLimit(1)
            .padding(.horizontal, 10)
            .frame(minHeight: 30)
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
                Text(title).font(.system(size: 13, weight: .semibold, design: .rounded))
            }
            .foregroundColor(.white)
            .frame(minHeight: 44)
            .padding(.horizontal, 14)
            .background(
                Capsule().fill(Color.white.opacity(0.12))
                    .overlay(Capsule().stroke(Color.white.opacity(0.3), lineWidth: 1))
            )
        }
        .buttonStyle(PlainButtonStyle())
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
