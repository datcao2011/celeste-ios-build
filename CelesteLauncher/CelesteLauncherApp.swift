//
//  CelesteLauncherApp.swift
//  App entry point: dark theme, landscape-only (Info.plist
//  UISupportedInterfaceOrientations = LandscapeLeft/Right), loads
//  LauncherConfig at boot so settings are validated before first UI use.
//

import SwiftUI

@main
struct CelesteLauncherApp: App {
    init() {
        // Eager-load + re-save once: normalizes any config written by an
        // older schema (tolerant decode fills missing fields with defaults).
        let config = LauncherConfig.load()
        config.save()
    }

    var body: some Scene {
        WindowGroup {
            LauncherView()
                .preferredColorScheme(.dark)
        }
    }
}
