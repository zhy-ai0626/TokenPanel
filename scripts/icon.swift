import AppKit
// Draws the app icon: three stacked bars on a dark rounded square.
let folder = URL(fileURLWithPath: CommandLine.arguments[1])
func rgb(_ v: Int) -> NSColor { NSColor(srgbRed: CGFloat(v >> 16) / 255, green: CGFloat(v >> 8 & 255) / 255, blue: CGFloat(v & 255) / 255, alpha: 1) }
for base in [16, 32, 128, 256, 512] { for scale in [1, 2] {
    let n = base * scale
    let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: n, pixelsHigh: n, bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
    NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
    let t = NSAffineTransform(); t.scale(by: CGFloat(n) / 1024); t.concat()
    rgb(0x1b1b1e).setFill(); NSBezierPath(roundedRect: NSRect(x: 100, y: 100, width: 824, height: 824), xRadius: 185, yRadius: 185).fill()
    for (i, bars) in [[(0x338ced, 150)], [(0x338ced, 190), (0xe76624, 130)], [(0x338ced, 170), (0xe76624, 220), (0x00a888, 110)]].enumerated() {
        var y = 280
        for (color, h) in bars { rgb(color).setFill(); NSBezierPath(roundedRect: NSRect(x: 272 + i * 175, y: y, width: 130, height: h), xRadius: 24, yRadius: 24).fill(); y += h + 18 }
    }
    try rep.representation(using: .png, properties: [:])!.write(to: folder.appendingPathComponent("icon_\(base)x\(base)\(scale == 2 ? "@2x" : "").png"))
} }
