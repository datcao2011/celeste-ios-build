//
//  LauncherView.swift
//  Root of the launcher: sidebar (left) + content (right), landscape-first.
//

import SwiftUI

enum SidebarTab: String, CaseIterable, Identifiable {
    case play, whatsNew, settings, about
    var id: String { rawValue }

    var icon: String {
        switch self {
        case .play: return "play.circle.fill"
        case .whatsNew: return "sparkles"
        case .settings: return "gearshape.fill"
        case .about: return "info.circle.fill"
        }
    }

    var title: String {
        switch self {
        case .play: return "Play"
        case .whatsNew: return "News"
        case .settings: return "Settings"
        case .about: return "About"
        }
    }

    var accent: Color {
        switch self {
        case .play: return Color(red: 1.00, green: 0.52, blue: 0.63)   // pink
        case .whatsNew: return Color(red: 0.37, green: 0.92, blue: 0.83) // teal
        case .settings: return Color(red: 0.99, green: 0.88, blue: 0.28) // yellow
        case .about: return Color(red: 0.62, green: 0.63, blue: 0.95)  // lavender
        }
    }
}

struct LauncherView: View {
    @State private var config = LauncherConfig.load()
    @State private var selectedTab: SidebarTab = .play
    @State private var showingGame = false
    @Environment(\.horizontalSizeClass) private var hSizeClass

    var body: some View {
        ZStack {
            // Dark mountain-night gradient
            LinearGradient(
                colors: [
                    Color(red: 0.06, green: 0.05, blue: 0.16),
                    Color(red: 0.19, green: 0.17, blue: 0.39),
                    Color(red: 0.14, green: 0.14, blue: 0.24)
                ],
                startPoint: .top, endPoint: .bottom
            )
            .ignoresSafeArea()

            if showingGame {
                GameHandoffView(config: $config, onExit: {
                    showingGame = false
                    config.save()
                })
                .transition(.opacity)
            } else {
                launcherChrome
                    .transition(.opacity)
            }
        }
        .animation(.easeInOut(duration: 0.25), value: showingGame)
        .animation(.easeInOut(duration: 0.2), value: selectedTab)
        .fullScreenCover(isPresented: $showingEditor) {
            OverlayEditorView(config: $config) {
                showingEditor = false
            }
        }
    }

    @ViewBuilder
    private var launcherChrome: some View {
        if hSizeClass == .regular {
            // iPad: labeled sidebar
            HStack(spacing: 0) {
                SidebarView(selected: $selectedTab, config: config)
                    .frame(width: 300)
                Divider().background(Color.white.opacity(0.15))
                contentArea
            }
        } else {
            // iPhone landscape: icon-only rail (SE/mini friendly), labels in content
            HStack(spacing: 0) {
                SidebarRailView(selected: $selectedTab)
                    .frame(width: 72)
                Divider().background(Color.white.opacity(0.15))
                contentArea
            }
        }
    }

    @ViewBuilder
    private var contentArea: some View {
        switch selectedTab {
        case .play:
            PlayTabView(config: $config, onLaunch: launchGame, onEditControls: { selectedTab = .settings })
        case .whatsNew:
            WhatsNewTabView()
        case .settings:
            SettingsTabView(config: $config, onEditLayout: { showingEditor = true })
        case .about:
            AboutTabView(config: config)
        }
    }

    @State private var showingEditor = false

    // MARK: - Launch handoff
    //
    // (a) persist config, (b) stamp lastPlayed, (c) swap to the game view.
    // In the final app, GameHandoffView is replaced by a
    // UIViewControllerRepresentable wrapping the FNA/SDL UIViewController
    // (see LAUNCHER_WIRING.md §4). The game side reads the same
    // "CelesteLauncherConfig" UserDefaults blob at boot (LauncherSettings.cs)
    // and the native overlay reads it in layoutSubviews, so saving here is
    // the complete handoff contract.
    private func launchGame() {
        config.lastPlayed = Date()
        config.save()
        withAnimation { showingGame = true }
    }
}

// MARK: - Sidebar (iPad / regular width: labeled)
struct SidebarView: View {
    @Binding var selected: SidebarTab
    let config: LauncherConfig
    @Environment(\.verticalSizeClass) private var vSizeClass

    var body: some View {
        // Compact height (short landscape): tighter rows/spacing so all four
        // tabs + the version fit without scrolling.
        let compactH = vSizeClass == .compact
        VStack(alignment: .leading, spacing: compactH ? 2 : 6) {
            pixelHeading("CELESTE", size: compactH ? 20 : 24)
                .lineLimit(1)
                .minimumScaleFactor(0.7)
            if !compactH {
                Text("launcher")
                    .font(.system(size: 12, weight: .semibold, design: .rounded))
                    .foregroundColor(Color.white.opacity(0.45))
                    .padding(.bottom, 18)
            }

            ForEach(SidebarTab.allCases) { tab in
                SidebarRow(tab: tab, isSelected: selected == tab, compactHeight: compactH)
                    .contentShape(Rectangle())
                    .onTapGesture {
                        hapticsLight()
                        withAnimation(.spring(response: 0.3, dampingFraction: 0.8)) {
                            selected = tab
                        }
                    }
            }

            Spacer()

            Text("v\(config.appVersion)  build \(config.buildNumber)")
                .font(.system(size: compactH ? 10 : 11, weight: .medium, design: .monospaced))
                .foregroundColor(Color.white.opacity(0.35))
                .padding(.bottom, compactH ? 4 : 8)
        }
        .padding(compactH ? 12 : 20)
        .frame(maxHeight: .infinity, alignment: .topLeading)
        .background(Color.black.opacity(0.25))
    }
}

struct SidebarRow: View {
    let tab: SidebarTab
    let isSelected: Bool
    var compactHeight: Bool = false

    var body: some View {
        HStack(spacing: 12) {
            Image(systemName: tab.icon)
                .font(.system(size: 18, weight: .semibold))
                .foregroundColor(isSelected ? tab.accent : Color.white.opacity(0.6))
                .frame(width: 30)
            Text(tab.title)
                .font(.system(size: 16, weight: .semibold, design: .rounded))
                .foregroundColor(isSelected ? .white : Color.white.opacity(0.7))
                .lineLimit(1)
                .minimumScaleFactor(0.7)
            Spacer()
        }
        .frame(minHeight: compactHeight ? 44 : 48)   // ≥44pt touch target
        .padding(.horizontal, 12)
        .background(
            RoundedRectangle(cornerRadius: 14)
                .fill(isSelected ? Color.white.opacity(0.12) : Color.clear)
                .overlay(
                    RoundedRectangle(cornerRadius: 14)
                        .stroke(isSelected ? tab.accent.opacity(0.5) : Color.clear, lineWidth: 1.5)
                )
                .shadow(color: isSelected ? tab.accent.opacity(0.35) : .clear, radius: 10, x: 0, y: 0)
        )
    }
}

// MARK: - Sidebar (iPhone landscape: icon-only rail, ≥44pt targets)
struct SidebarRailView: View {
    @Binding var selected: SidebarTab
    @Environment(\.verticalSizeClass) private var vSizeClass

    var body: some View {
        let compactH = vSizeClass == .compact
        VStack(spacing: compactH ? 2 : 6) {
            Image(systemName: "mountain.2.fill")
                .font(.system(size: 20, weight: .bold))
                .foregroundColor(Color(red: 1.00, green: 0.52, blue: 0.63))
                .frame(minHeight: compactH ? 40 : 44)
            ForEach(SidebarTab.allCases) { tab in
                let isSelected = selected == tab
                Image(systemName: tab.icon)
                    .font(.system(size: 20, weight: .semibold))
                    .foregroundColor(isSelected ? tab.accent : Color.white.opacity(0.6))
                    .frame(minWidth: 44, minHeight: 44)
                    .background(
                        RoundedRectangle(cornerRadius: 12)
                            .fill(isSelected ? Color.white.opacity(0.12) : Color.clear)
                            .overlay(
                                RoundedRectangle(cornerRadius: 12)
                                    .stroke(isSelected ? tab.accent.opacity(0.5) : Color.clear, lineWidth: 1.5)
                            )
                    )
                    .accessibilityLabel(tab.title)
                    .contentShape(Rectangle())
                    .onTapGesture {
                        LauncherHaptics.light()
                        withAnimation(.spring(response: 0.3, dampingFraction: 0.8)) {
                            selected = tab
                        }
                    }
            }
            Spacer()
        }
        .frame(maxHeight: .infinity, alignment: .top)
        .padding(.vertical, 12)
        .background(Color.black.opacity(0.25))
    }
}

// MARK: - Game handoff placeholder (replaced by real FNA view)
struct GameHandoffView: View {
    @Binding var config: LauncherConfig
    let onExit: () -> Void

    var body: some View {
        ZStack {
            Color.black.ignoresSafeArea()
            VStack(spacing: 16) {
                Text("Celeste — game view")
                    .font(.system(size: 20, weight: .bold, design: .rounded))
                    .foregroundColor(.white)
                Text("FPS cap: \(config.fpsCap == LauncherConfig.fpsUnlimited ? "Unlimited" : "\(config.fpsCap)") · Filter: \(config.filterMode) · Overlay: \(config.showOverlay ? "ON \(Int(config.overlayOpacity * 100))%" : "OFF")")
                    .font(.system(size: 13, design: .monospaced))
                    .foregroundColor(Color.white.opacity(0.6))
                Button("Return to launcher") { onExit() }
                    .font(.system(size: 15, weight: .semibold, design: .rounded))
                    .foregroundColor(.black)
                    .padding(.horizontal, 20)
                    .frame(minHeight: 48)
                    .background(Capsule().fill(Color.white))
            }
        }
    }
}
