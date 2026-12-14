//
//  WhatsNewTabView.swift + AboutTabView.swift
//  Changelog cards (newest first, pinned latest) + About page.
//

import SwiftUI

struct ChangelogEntry: Identifiable {
    let id = UUID()
    let version: String
    let date: String
    let title: String
    let bullets: [String]
    let badges: [Badge]
    let pinned: Bool

    enum Badge: String {
        case new = "New", fix = "Fix", improved = "Improved"
        var color: Color {
            switch self {
            case .new: return Color(red: 0.37, green: 0.92, blue: 0.83)
            case .fix: return Color(red: 1.00, green: 0.52, blue: 0.63)
            case .improved: return Color(red: 0.99, green: 0.88, blue: 0.28)
            }
        }
    }

    static let demo: [ChangelogEntry] = [
        ChangelogEntry(version: "1.1.0", date: "14 Dec 2026",
                       title: "Virtual gamepad + launcher",
                       bullets: [
                           "Overlay is now a real SDL game controller (remappable)",
                           "Launcher with layout editor, presets, opacity control",
                           "Multi-touch: move + jump simultaneously",
                       ],
                       badges: [.new, .improved], pinned: true),
        ChangelogEntry(version: "1.0.2", date: "13 Dec 2026",
                       title: "Build pipeline fixes",
                       bullets: ["Xamarin.iOS installed in CI", "FNA cache removed (submodule conflict)"],
                       badges: [.fix], pinned: false),
        ChangelogEntry(version: "1.0.0", date: "12 Dec 2026",
                       title: "Initial iOS port",
                       bullets: ["Celeste boots on iPhone via FNA3D + Metal"],
                       badges: [.new], pinned: false),
    ]
}

struct WhatsNewTabView: View {
    @State private var knownIssuesExpanded = false

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                SectionTitle(text: "Changelog — newest first")
                ForEach(ChangelogEntry.demo) { entry in
                    changelogCard(entry)
                }

                SectionTitle(text: "Known issues")
                GlassCard(corner: 16) {
                    VStack(alignment: .leading, spacing: 8) {
                        Button {
                            hapticsLight()
                            withAnimation { knownIssuesExpanded.toggle() }
                        } label: {
                            HStack {
                                Image(systemName: knownIssuesExpanded ? "chevron.down" : "chevron.right")
                                Text("Show known issues")
                                    .font(.system(size: 14, weight: .semibold, design: .rounded))
                            }
                            .foregroundColor(.white.opacity(0.8))
                            .frame(minHeight: 44)
                        }
                        .buttonStyle(PlainButtonStyle())
                        if knownIssuesExpanded {
                            Text("• Overlay may shift on notch devices when safe-area insets change mid-game.\n• 120 FPS mode requires a ProMotion display.")
                                .font(.system(size: 13, design: .rounded))
                                .foregroundColor(.white.opacity(0.7))
                        }
                    }
                }
            }
            .padding(20)
        }
    }

    private func changelogCard(_ entry: ChangelogEntry) -> some View {
        GlassCard(corner: 16) {
            VStack(alignment: .leading, spacing: 8) {
                HStack {
                    Text("v\(entry.version) · \(entry.date)")
                        .font(.system(size: 12, weight: .bold, design: .monospaced))
                        .foregroundColor(.white.opacity(0.6))
                    Spacer()
                    if entry.pinned {
                        Image(systemName: "pin.fill")
                            .font(.system(size: 12))
                            .foregroundColor(.yellow)
                    }
                    ForEach(entry.badges, id: \.rawValue) { badge in
                        Text(badge.rawValue)
                            .font(.system(size: 10, weight: .heavy, design: .rounded))
                            .padding(.horizontal, 8)
                            .padding(.vertical, 4)
                            .background(Capsule().fill(badge.color.opacity(0.9)))
                            .foregroundColor(.black)
                    }
                }
                Text(entry.title)
                    .font(.system(size: 17, weight: .bold, design: .rounded))
                    .foregroundColor(.white)
                ForEach(entry.bullets, id: \.self) { bullet in
                    HStack(alignment: .top, spacing: 8) {
                        Circle().fill(Color.white.opacity(0.4)).frame(width: 5, height: 5).padding(.top, 6)
                        Text(bullet)
                            .font(.system(size: 13, design: .rounded))
                            .foregroundColor(.white.opacity(0.8))
                    }
                }
            }
        }
        .overlay(
            entry.pinned ? RoundedRectangle(cornerRadius: 16).stroke(Color.yellow.opacity(0.35), lineWidth: 1.5) : nil
        )
    }
}

struct AboutTabView: View {
    let config: LauncherConfig

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                SectionTitle(text: "About")
                GlassCard(corner: 16) {
                    VStack(alignment: .leading, spacing: 10) {
                        pixelHeading("Celeste iOS", size: 22)
                        Text("Unofficial port of Celeste (Maddy Makes Games) running on FNA + FNA3D/Metal via Xamarin.iOS.")
                            .font(.system(size: 14, design: .rounded))
                            .foregroundColor(.white.opacity(0.8))
                        Divider().background(Color.white.opacity(0.15))
                        row("Version", "v\(config.appVersion) build \(config.buildNumber)")
                        row("Engine", "FNA · FNA3D · SDL2 (patched)")
                        row("Controller", config.showOverlay ? "Celeste Virtual Pad (on-screen)" : "Off")
                        row("Source", "github.com/datcao2011/celeste-ios-build")
                    }
                }
                GlassCard(corner: 16) {
                    VStack(alignment: .leading, spacing: 10) {
                        SectionTitle(text: "Credits")
                        creditRow("Celeste", "Maddy Makes Games & Noel Berry (Extremely OK Games)")
                        creditRow("MonoGame-era engine", "FNA — Ethan Lee (flibitijibibo), MIT")
                        creditRow("Renderer", "FNA3D (Metal) · SDL2, MIT")
                        linkRow("Buy the game", "https://celestegame.com")
                        linkRow("Extremely OK Games", "https://www.exok.com")
                        linkRow("Build repo", "https://github.com/datcao2011/celeste-ios-build")
                    }
                }
                GlassCard(corner: 16) {
                    Text("This port is unofficial and for personal use only. Celeste © Maddy Makes Games / Extremely OK Games — all rights belong to them. Support the developers by buying the game.")
                        .font(.system(size: 12, design: .rounded))
                        .foregroundColor(.white.opacity(0.55))
                }
            }
            .padding(20)
        }
    }

    private func row(_ key: String, _ value: String) -> some View {
        HStack {
            Text(key).font(.system(size: 13, weight: .semibold, design: .rounded)).foregroundColor(.white.opacity(0.55))
            Spacer()
            Text(value).font(.system(size: 13, design: .monospaced)).foregroundColor(.white.opacity(0.85))
        }
        .frame(minHeight: 30)
    }

    private func creditRow(_ name: String, _ detail: String) -> some View {
        VStack(alignment: .leading, spacing: 2) {
            Text(name).font(.system(size: 13, weight: .semibold, design: .rounded)).foregroundColor(.white.opacity(0.85))
            Text(detail).font(.system(size: 12, design: .rounded)).foregroundColor(.white.opacity(0.55))
        }
        .frame(minHeight: 30, alignment: .leading)
    }

    private func linkRow(_ title: String, _ urlString: String) -> some View {
        HStack {
            Text(title).font(.system(size: 13, weight: .semibold, design: .rounded)).foregroundColor(.white.opacity(0.85))
            Spacer()
            if let url = URL(string: urlString) {
                Link(urlString, destination: url)
                    .font(.system(size: 12, design: .monospaced))
                    .foregroundColor(Color(red: 0.37, green: 0.92, blue: 0.83))
                    .frame(minHeight: 44)
            }
        }
    }
}
