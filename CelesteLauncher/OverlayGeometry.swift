//
//  OverlayGeometry.swift
//  Shared overlay geometry — SINGLE SOURCE OF TRUTH.
//
//  The native SDL overlay (patches/SDL-virtualpad.patch, SDL_uikitmetalview.m)
//  reimplements these exact formulas in C; keep both in sync 1:1.
//
//  Rules:
//    - Positions are normalized (0..1) of the SAFE AREA rect and denote the
//      element CENTER (elements can never end up under notch / home bar).
//    - effectiveSize = baseSize * config.overlayScale * (elementSizes[e] ?? 1)
//    - effectiveOpacity = (elementOpacity[e] ?? config.overlayOpacity)
//    - isEnabled = (elementEnabled[e] ?? true)
//    - Snap-to-grid = 1/20 of the safe area rect.
//

import Foundation
import CoreGraphics
import SwiftUI

enum OverlayElement: String, CaseIterable, Identifiable {
    case stick, abxy, lt, rt, menu, enter
    var id: String { rawValue }

    var label: String {
        switch self {
        case .stick: return "Stick"
        case .abxy: return "A B X Y"
        case .lt: return "LT"
        case .rt: return "RT"
        case .menu: return "Menu"
        case .enter: return "Enter"
        }
    }

    var accent: Color {
        switch self {
        case .stick: return .white
        case .abxy: return Color(red: 1.00, green: 0.52, blue: 0.63)
        case .lt, .rt: return Color(red: 0.99, green: 0.88, blue: 0.28)
        case .menu, .enter: return Color(red: 0.37, green: 0.92, blue: 0.83)
        }
    }
}

enum OverlayGeometry {
    static let gridDivisions: Float = 20

    // Base sizes (pt) — mirror the native patch constants.
    static let baseStickSize: Float = 130
    static let baseButtonSize: Float = 52
    static let baseTriggerSize = CGSize(width: 130, height: 50)
    static let basePillSize = CGSize(width: 90, height: 34)

    /// Default normalized safe-area centers (same constants as the native patch).
    static func defaultPosition(of element: OverlayElement) -> Vec2 {
        switch element {
        case .stick: return Vec2(x: 0.10, y: 0.62)
        case .abxy: return Vec2(x: 0.88, y: 0.62)
        case .lt: return Vec2(x: 0.12, y: 0.10)
        case .rt: return Vec2(x: 0.88, y: 0.10)
        case .menu: return Vec2(x: 0.44, y: 0.10)
        case .enter: return Vec2(x: 0.56, y: 0.10)
        }
    }

    /// Base (unscaled) size in points.
    static func baseSize(of element: OverlayElement, config: LauncherConfig) -> CGSize {
        let s = config.overlayScale * (config.elementSizes[element.rawValue] ?? 1.0)
        switch element {
        case .stick:
            let side = baseStickSize * s
            return CGSize(width: side, height: side)
        case .abxy:
            // Cluster bounding square: 2 buttons + edge gap across the diagonal.
            let d = baseButtonSize * s
            let gap = config.buttonGap * s
            let side = 2 * d + gap
            return CGSize(width: side, height: side)
        case .lt, .rt:
            return CGSize(width: baseTriggerSize.width * s, height: baseTriggerSize.height * s)
        case .menu, .enter:
            return CGSize(width: basePillSize.width * s, height: basePillSize.height * s)
        }
    }

    /// effectiveSize = baseSize * overlayScale * per-element size (documented rule).
    static func effectiveSize(of element: OverlayElement, config: LauncherConfig) -> CGSize {
        baseSize(of: element, config: config)
    }

    static func effectiveOpacity(of element: OverlayElement, config: LauncherConfig) -> Float {
        config.elementOpacity[element.rawValue] ?? config.overlayOpacity
    }

    /// ENABLED RULE — elementEnabled[element] ?? true (false = hidden element).
    static func isEnabled(of element: OverlayElement, config: LauncherConfig) -> Bool {
        config.elementEnabled[element.rawValue] ?? true
    }

    static func position(of element: OverlayElement, config: LauncherConfig) -> Vec2 {
        config.positions[element.rawValue] ?? defaultPosition(of: element)
    }

    /// Convert normalized safe-area position + size into a point CGRect,
    /// clamped so the element stays fully inside the safe area rect.
    static func frame(of element: OverlayElement, in safeArea: CGRect, config: LauncherConfig) -> CGRect {
        let size = effectiveSize(of: element, config: config)
        let pos = position(of: element, config: config)
        let cx = CGFloat(pos.x) * safeArea.width + safeArea.minX
        let cy = CGFloat(pos.y) * safeArea.height + safeArea.minY
        let halfW = size.width / 2, halfH = size.height / 2
        let x = min(max(safeArea.minX + halfW, cx), safeArea.maxX - halfW)
        let y = min(max(safeArea.minY + halfH, cy), safeArea.maxY - halfH)
        return CGRect(x: x - halfW, y: y - halfH, width: size.width, height: size.height)
    }

    /// Snap a normalized coordinate to 1/20 of the safe rect.
    static func snap(_ value: Float) -> Float {
        (value * gridDivisions).rounded() / gridDivisions
    }

    /// Clamp a normalized center so the element stays fully inside the safe rect.
    static func clampNormalized(_ pos: Vec2, element: OverlayElement, in safeArea: CGSize, config: LauncherConfig) -> Vec2 {
        let size = effectiveSize(of: element, config: config)
        let halfW = Float(size.width / 2 / max(safeArea.width, 1))
        let halfH = Float(size.height / 2 / max(safeArea.height, 1))
        return Vec2(
            x: min(max(halfW, pos.x), 1 - halfW),
            y: min(max(halfH, pos.y), 1 - halfH)
        )
    }

    // MARK: - Built-in presets

    static let builtInPresets = ["Default", "Left-handed", "Compact"]

    static func presetLayout(_ name: String) -> OverlayLayout {
        switch name {
        case "Left-handed":
            return OverlayLayout(
                positions: [
                    OverlayElement.stick.rawValue: Vec2(x: 0.90, y: 0.62),
                    OverlayElement.abxy.rawValue: Vec2(x: 0.10, y: 0.62),
                    OverlayElement.lt.rawValue: Vec2(x: 0.88, y: 0.10),
                    OverlayElement.rt.rawValue: Vec2(x: 0.12, y: 0.10)
                ]
            )
        case "Compact":
            return OverlayLayout(overlayScale: 0.8)
        default: // "Default"
            return OverlayLayout()
        }
    }
}
