//
//  LauncherConfig.swift
//  Celeste iOS - launcher configuration
//
//  Single source of truth for launcher + in-game overlay settings.
//  Stored as one JSON blob in UserDefaults under "CelesteLauncherConfig";
//  both the SwiftUI launcher, the C#/Xamarin game side and the native SDL
//  overlay read the same blob (NSUserDefaults is shared app-wide).
//
//  SIZING RULE (must stay in sync with the native overlay):
//      effectiveSize(element) = baseSize(element) * overlayScale * elementSizes[element]
//  where elementSizes defaults to 1.0. See OverlayGeometry.swift.
//
//  OPACITY RULE:
//      effectiveOpacity(element) = elementOpacity[element] ?? overlayOpacity
//
//  ENABLED RULE:
//      elementEnabled[element] ?? true (false = element hidden, no touches)
//
//  POSITION RULE:
//      positions are normalized (0..1) of the SAFE AREA rect and denote the
//      element CENTER; each element is clamped to stay fully inside it.
//      See OverlayGeometry.swift.
//

import Foundation
import UIKit

struct Vec2: Codable, Equatable {
    var x: Float
    var y: Float
}

/// Snapshot of one overlay layout (used by named custom presets and the
/// reserved "Custom" slot written by the overlay editor).
struct OverlayLayout: Codable, Equatable {
    var positions: [String: Vec2] = [:]
    var elementSizes: [String: Float] = [:]
    var elementOpacity: [String: Float] = [:]
    var elementEnabled: [String: Bool] = [:]
    var overlayScale: Float = 1.0
}

struct LauncherConfig: Codable, Equatable {
    var schemaVersion: Int = 2

    // MARK: - On-screen controller overlay
    var showOverlay: Bool = true
    var overlayOpacity: Float = 0.35          // 0..1 (default per-element opacity)
    var overlayScale: Float = 1.0             // 0.5..1.5 (global multiplier)
    var stickSize: Float = 130                // pt, base (before scale factors)
    var buttonSize: Float = 52                // pt, base ABXY button
    var buttonGap: Float = 32                 // pt, base ABXY edge gap (scales with overlayScale)
    var stickFixed: Bool = true               // fixed vs floating joystick
    var deadzone: Float = 0.30                // 0..1
    var haptics: Bool = true
    var layoutPreset: String = "Default"      // Default | Left-handed | Compact | <custom name>
    var positions: [String: Vec2] = [:]       // normalized safe-area coords (missing = default)
    var elementSizes: [String: Float] = [:]   // per-element multiplier, default 1.0
    var elementOpacity: [String: Float] = [:] // per-element, default overlayOpacity
    var elementEnabled: [String: Bool] = [:]  // per-element, default true (false = hidden)
    var customPresets: [String: OverlayLayout] = [:]

    // MARK: - Performance
    var fpsCap: Int = 60                      // 30 | 60 | 120 | fpsUnlimited
    var vsync: Bool = true
    var showFPSCounter: Bool = false

    // MARK: - Display
    var resolutionScale: Float = 1.0          // 0.5 .. 1.0
    var filterMode: String = "Pixel-perfect"  // Pixel-perfect | Smooth
    var fitMode: String = "Fit"               // Fit | Fill | Integer scale

    // MARK: - Audio
    var masterVolume: Float = 1.0
    var musicVolume: Float = 0.80
    var sfxVolume: Float = 1.00

    // MARK: - Save / meta
    var chapterProgress: Int = 0
    var playTimeSeconds: Int = 0
    var strawberries: Int = 0
    var lastPlayed: Date? = nil
    var appVersion: String = "1.0.0"
    var buildNumber: Int = 42

    static let fpsUnlimited = -1
    static let defaultsKey = "CelesteLauncherConfig"

    // MARK: - Persistence (tolerant: new fields never wipe saved settings)

    static func load() -> LauncherConfig {
        guard let data = UserDefaults.standard.data(forKey: defaultsKey) else {
            return LauncherConfig()
        }
        let decoder = JSONDecoder()
        decoder.dateDecodingStrategy = .iso8601
        guard let config = try? decoder.decode(LauncherConfig.self, from: data) else {
            return LauncherConfig()
        }
        return config
    }

    /// Not mutating: only serializes `self` into UserDefaults.
    func save() {
        let encoder = JSONEncoder()
        encoder.dateEncodingStrategy = .iso8601
        if let data = try? encoder.encode(self) {
            UserDefaults.standard.set(data, forKey: Self.defaultsKey)
        }
    }

    /// Tolerant decoding: every field falls back to its default when missing,
    /// so adding a field in a later build keeps the user's saved settings.
    init() {}

    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        schemaVersion    = try c.decodeIfPresent(Int.self, forKey: .schemaVersion) ?? 2
        showOverlay      = try c.decodeIfPresent(Bool.self, forKey: .showOverlay) ?? true
        overlayOpacity   = try c.decodeIfPresent(Float.self, forKey: .overlayOpacity) ?? 0.35
        overlayScale     = try c.decodeIfPresent(Float.self, forKey: .overlayScale) ?? 1.0
        stickSize        = try c.decodeIfPresent(Float.self, forKey: .stickSize) ?? 130
        buttonSize       = try c.decodeIfPresent(Float.self, forKey: .buttonSize) ?? 52
        buttonGap        = try c.decodeIfPresent(Float.self, forKey: .buttonGap) ?? 32
        stickFixed       = try c.decodeIfPresent(Bool.self, forKey: .stickFixed) ?? true
        deadzone         = try c.decodeIfPresent(Float.self, forKey: .deadzone) ?? 0.30
        haptics          = try c.decodeIfPresent(Bool.self, forKey: .haptics) ?? true
        layoutPreset     = try c.decodeIfPresent(String.self, forKey: .layoutPreset) ?? "Default"
        positions        = try c.decodeIfPresent([String: Vec2].self, forKey: .positions) ?? [:]
        elementSizes     = try c.decodeIfPresent([String: Float].self, forKey: .elementSizes) ?? [:]
        elementOpacity   = try c.decodeIfPresent([String: Float].self, forKey: .elementOpacity) ?? [:]
        elementEnabled   = try c.decodeIfPresent([String: Bool].self, forKey: .elementEnabled) ?? [:]
        customPresets    = try c.decodeIfPresent([String: OverlayLayout].self, forKey: .customPresets) ?? [:]
        fpsCap           = try c.decodeIfPresent(Int.self, forKey: .fpsCap) ?? 60
        vsync            = try c.decodeIfPresent(Bool.self, forKey: .vsync) ?? true
        showFPSCounter   = try c.decodeIfPresent(Bool.self, forKey: .showFPSCounter) ?? false
        resolutionScale  = try c.decodeIfPresent(Float.self, forKey: .resolutionScale) ?? 1.0
        filterMode       = try c.decodeIfPresent(String.self, forKey: .filterMode) ?? "Pixel-perfect"
        fitMode          = try c.decodeIfPresent(String.self, forKey: .fitMode) ?? "Fit"
        masterVolume     = try c.decodeIfPresent(Float.self, forKey: .masterVolume) ?? 1.0
        musicVolume      = try c.decodeIfPresent(Float.self, forKey: .musicVolume) ?? 0.80
        sfxVolume        = try c.decodeIfPresent(Float.self, forKey: .sfxVolume) ?? 1.00
        chapterProgress  = try c.decodeIfPresent(Int.self, forKey: .chapterProgress) ?? 0
        playTimeSeconds  = try c.decodeIfPresent(Int.self, forKey: .playTimeSeconds) ?? 0
        strawberries     = try c.decodeIfPresent(Int.self, forKey: .strawberries) ?? 0
        lastPlayed       = try c.decodeIfPresent(Date.self, forKey: .lastPlayed)
        appVersion       = try c.decodeIfPresent(String.self, forKey: .appVersion) ?? "1.0.0"
        buildNumber      = try c.decodeIfPresent(Int.self, forKey: .buildNumber) ?? 42
    }
}

// MARK: - Shared haptics

enum LauncherHaptics {
    static func light() {
        let g = UIImpactFeedbackGenerator(style: .light)
        g.prepare()
        g.impactOccurred()
    }

    static func medium() {
        let g = UIImpactFeedbackGenerator(style: .medium)
        g.prepare()
        g.impactOccurred()
    }
}
