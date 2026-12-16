//
//  Components.swift
//  Shared UI bits for the Celeste launcher
//

import SwiftUI
import UIKit

// MARK: - Haptics shortcut
func hapticsLight() { LauncherHaptics.light() }

// MARK: - Flash button (bonus, spec-approved: "overlay buttons flash white")
// Press/hold → subtle white lit state (kept in sync with the native overlay:
// native uses a white 0.25 overlay, no scale). Light haptic on tap.
struct FlashButton: View {
    let title: String
    var action: () -> Void = {}
    @State private var active = false

    var body: some View {
        ZStack {
            RoundedRectangle(cornerRadius: 12)
                .fill(active ? Color.white.opacity(0.85) : Color.white.opacity(0.18))
                .overlay(
                    RoundedRectangle(cornerRadius: 12)
                        .stroke(Color.white.opacity(active ? 0.9 : 0.5), lineWidth: 1.5)
                )
                .shadow(color: active ? Color.white.opacity(0.5) : .clear, radius: active ? 8 : 0, x: 0, y: 0)
                .scaleEffect(active ? 1.02 : 1.0)
                .animation(.easeInOut(duration: 0.12), value: active)

            Text(title)
                .font(.system(size: 16, weight: .bold, design: .rounded))
                .lineLimit(1)
                .minimumScaleFactor(0.7)
                .foregroundColor(active ? Color.black : Color.white)
                .opacity(active ? 1.0 : 0.9)
        }
        .frame(minWidth: 56, minHeight: 56)
        .contentShape(RoundedRectangle(cornerRadius: 12))
        .gesture(
            SimultaneousGesture(
                TapGesture().onEnded {
                    hapticsLight()
                    action()
                },
                LongPressGesture(minimumDuration: 0.06)
                    .onChanged { _ in active = true }
                    .onEnded { _ in active = false }
            )
        )
        .accessibilityLabel(title)
    }
}

// MARK: - Glow primary button (LAUNCH etc.)
struct GlowButton: View {
    let title: String
    var color: Color = .pink
    /// Compact variant for short landscape screens (~52pt tall, still a
    /// ≥44pt touch target).
    var compact: Bool = false
    var action: () -> Void = {}
    @State private var pressed = false

    var body: some View {
        Button {
            hapticsLight()
            pressed = true
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.12) { pressed = false }
            action()
        } label: {
            Text(title)
                .font(.system(size: compact ? 18 : 22, weight: .black, design: .rounded))
                .lineLimit(1)
                .minimumScaleFactor(0.7)
                .foregroundColor(.white)
                .frame(minWidth: compact ? 200 : 260, minHeight: compact ? 52 : 64)
                .background(
                    RoundedRectangle(cornerRadius: 20)
                        .fill(color.opacity(pressed ? 1.0 : 0.85))
                        .overlay(
                            RoundedRectangle(cornerRadius: 20)
                                .stroke(Color.white.opacity(0.6), lineWidth: 2)
                        )
                        .shadow(
                            color: color.opacity(pressed ? 0.7 : 0.45),
                            radius: pressed ? 24 : 14,
                            x: 0, y: pressed ? 6 : 2
                        )
                )
                .scaleEffect(pressed ? 0.94 : 1.0)
        }
        .buttonStyle(PlainButtonStyle())
        .contentShape(RoundedRectangle(cornerRadius: 20))
    }
}

// MARK: - Pill toggle / segmented style chip
//
// Pressed state comes from the ButtonStyle (configuration.isPressed) — a
// simultaneous DragGesture(minimumDistance: 0) here used to take over the
// touch sequence on touch-down and cancel the Button's tap recognition,
// which made chips (Snap/Reset/Cancel/Save…) unreliable to tap.
struct Chip: View {
    let title: String
    var isOn: Bool
    var action: () -> Void

    var body: some View {
        Button {
            hapticsLight()
            action()
        } label: {
            Text(title)
        }
        .buttonStyle(ChipButtonStyle(isOn: isOn))
    }
}

struct ChipButtonStyle: ButtonStyle {
    var isOn: Bool

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(.system(size: 14, weight: .semibold, design: .rounded))
            .foregroundColor(isOn ? Color.black : Color.white.opacity(0.8))
            .frame(minHeight: 44)   // ≥44pt touch target
            .padding(.horizontal, 12)
            .background(
                Capsule()
                    .fill(isOn ? Color.white : Color.white.opacity(0.12))
                    .overlay(Capsule().stroke(Color.white.opacity(0.35), lineWidth: 1))
                    .shadow(color: isOn ? Color.white.opacity(0.4) : .clear, radius: 8, x: 0, y: 0)
                    .scaleEffect(configuration.isPressed ? 0.96 : 1.0)
            )
            .contentShape(Rectangle())
    }
}

// MARK: - Soft card background
struct GlassCard<Content: View>: View {
    let corner: CGFloat
    @ViewBuilder let content: Content
    var body: some View {
        content
            .padding(16)
            .background(
                RoundedRectangle(cornerRadius: corner)
                    .fill(Color.white.opacity(0.08))
                    .overlay(RoundedRectangle(cornerRadius: corner).stroke(Color.white.opacity(0.2), lineWidth: 1))
                    .shadow(color: Color.black.opacity(0.35), radius: 16, x: 0, y: 8)
            )
    }
}

// MARK: - Section header
struct SectionTitle: View {
    let text: String
    var body: some View {
        Text(text.uppercased())
            .font(.system(size: 11, weight: .bold, design: .rounded))
            .foregroundColor(Color.white.opacity(0.5))
            .tracking(1.2)
            .padding(.horizontal, 4)
            .padding(.top, 8)
    }
}

// MARK: - Floating snow / particles (soft ambient motion)
struct ParticleView: View {
    let count: Int
    @State private var offsets: [CGFloat] = Array(repeating: 0, count: 20)

    var body: some View {
        ZStack {
            ForEach(0..<count, id: \.self) { i in
                Circle()
                    .fill(Color.white.opacity(Double.random(in: 0.04...0.18)))
                    .frame(width: CGFloat.random(in: 2...5), height: CGFloat.random(in: 2...5))
                    .position(
                        x: CGFloat.random(in: 0...400),
                        y: offsets[i]
                    )
                    .animation(
                        .linear(duration: Double.random(in: 6...12))
                        .repeatForever(autoreverses: false),
                        value: offsets[i]
                    )
                    .onAppear { offsets[i] = 400 }
            }
        }
        .clipped()
    }
}

// MARK: - Pixel-ish heading helper
func pixelHeading(_ text: String, size: CGFloat = 26) -> some View {
    Text(text)
        .font(.system(size: size, weight: .black, design: .rounded))
        .foregroundColor(.white)
        .shadow(color: Color.white.opacity(0.15), radius: 2, x: 0, y: 1)
}
