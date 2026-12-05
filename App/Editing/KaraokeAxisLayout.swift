import Foundation

enum KaraokeAxisPart {
    case start, end
}

struct KaraokeAxisHit {
    let clip: SubtitleKaraokeClip
    let part: KaraokeAxisPart
}

struct KaraokeAxisBox {
    let body: CGRect
    let left: CGFloat
    let right: CGFloat
}

struct KaraokeAxisViewport: Equatable {
    var zoom = 1.0
    var scroll = 0.0
}

struct KaraokeAxisLayout {
    static let laneHeight = 52.0
    static let padding = 24.0
    let width: CGFloat
    let minimum: Double
    let extent: Double
    let scale: Double
    let origin: Double
    let lanes: [String: Int]
    let laneCount: Int

    init(width: CGFloat, clips: [SubtitleKaraokeClip], offset: Double, duration: Double, viewport: KaraokeAxisViewport) {
        self.width = width
        minimum = min(0, offset)
        extent = max(0.001, max(offset + duration, clips.map(\.end.seconds).max() ?? 0) - minimum)
        scale = max(1, width - Self.padding * 2) * viewport.zoom / extent
        origin = minimum + min(extent, max(0, viewport.scroll))
        var ends: [MediaTimestamp] = []
        var assignment: [String: Int] = [:]
        let ordered = clips.sorted { first, second in
            if first.start.precedes(second.start) { return true }
            if second.start.precedes(first.start) { return false }
            if first.end.precedes(second.end) { return true }
            if second.end.precedes(first.end) { return false }
            return (first.startIndex, first.id) < (second.startIndex, second.id)
        }
        for clip in ordered {
            if let lane = ends.firstIndex(where: { !clip.start.precedes($0) }) {
                assignment[clip.id] = lane
                ends[lane] = clip.end
            } else {
                assignment[clip.id] = ends.count
                ends.append(clip.end)
            }
        }
        lanes = assignment
        laneCount = max(1, ends.count)
    }

    func x(_ time: Double) -> Double { Self.padding + (time - origin) * scale }

    func box(_ clip: SubtitleKaraokeClip, adjustment: (start: Double, end: Double) = (0, 0)) -> KaraokeAxisBox {
        let start = x(clip.start.seconds + adjustment.start)
        let end = x(clip.end.seconds + adjustment.end)
        let body = CGRect(x: start, y: Double(lanes[clip.id] ?? 0) * Self.laneHeight + 4,
                          width: max(1, end - start), height: Self.laneHeight - 8)
        return KaraokeAxisBox(body: body, left: body.minX, right: body.maxX)
    }

    func hit(_ point: CGPoint, clips: [SubtitleKaraokeClip]) -> KaraokeAxisHit? {
        let lane = Int(floor(point.y / Self.laneHeight))
        let row = clips.filter { lanes[$0.id] == lane }
        guard let clip = row.first(where: { box($0).body.contains(point) }) else { return nil }
        let body = box(clip).body
        return KaraokeAxisHit(clip: clip, part: point.x < body.midX ? .start : .end)
    }

    func zoomed(by factor: Double, at x: Double, viewport: KaraokeAxisViewport) -> KaraokeAxisViewport {
        let next = min(max(1, 48_000 * extent / max(1, width - Self.padding * 2)), max(0.25, viewport.zoom * factor))
        let anchor = (x - Self.padding) / scale
        let scroll = origin - minimum + anchor * (1 - viewport.zoom / next)
        return KaraokeAxisViewport(zoom: next, scroll: min(extent, max(0, scroll)))
    }
}

enum KaraokeTimeMath {
    static let zero = MediaTimestamp(numerator: 0, denominator: 1)

    static func combine(_ lhs: MediaTimestamp, _ rhs: MediaTimestamp, subtract: Bool = false) -> MediaTimestamp? {
        guard lhs.denominator > 0, rhs.denominator > 0 else { return nil }
        let denominator = Int128(lhs.denominator) * Int128(rhs.denominator)
        let left = Int128(lhs.numerator) * Int128(rhs.denominator)
        let right = Int128(rhs.numerator) * Int128(lhs.denominator)
        let numerator = subtract ? left - right : left + right
        var a = abs(numerator)
        var b = denominator
        while b != 0 { (a, b) = (b, a % b) }
        guard let n = Int64(exactly: numerator / a), let d = Int64(exactly: denominator / a) else { return nil }
        return MediaTimestamp(numerator: n, denominator: d)
    }
}

struct KaraokeAxisDrag {
    let hit: KaraokeAxisHit
    let clips: [SubtitleKaraokeClip]
    let offset: MediaTimestamp
    let linked: Bool
    let snap: Bool
    let scale: Double
    let boundaries: [MediaTimestamp]
    private let earliestMovingStart: MediaTimestamp?
    private let duration: MediaTimestamp
    private let minimumLength: MediaTimestamp

    init?(hit: KaraokeAxisHit, cue: SubtitleCue, linked: Bool, snap: Bool, scale: Double) {
        let clips = cue.karaoke ?? []
        let offset = cue.animationOffset ?? KaraokeTimeMath.zero
        guard let duration = KaraokeTimeMath.combine(hit.clip.end, hit.clip.start, subtract: true),
              let cueLength = KaraokeTimeMath.combine(cue.end, cue.start, subtract: true),
              let cueEnd = KaraokeTimeMath.combine(offset, cueLength) else { return nil }
        self.hit = hit
        self.clips = clips
        self.offset = offset
        self.linked = linked
        self.snap = snap
        self.scale = scale
        self.duration = duration
        let tick = MediaTimestamp(numerator: 1, denominator: 10_000_000)
        minimumLength = duration.precedes(tick) ? duration : tick
        let others = clips.filter { $0.id != hit.clip.id }
        func moves(_ clip: SubtitleKaraokeClip) -> Bool {
            linked && (hit.part == .start ? clip.startIndex < hit.clip.startIndex : clip.startIndex > hit.clip.startIndex)
        }
        var starts = others.filter(moves).map(\.start)
        if hit.part != .end { starts.append(hit.clip.start) }
        earliestMovingStart = starts.min { $0.precedes($1) }
        boundaries = (others.filter { !moves($0) }.flatMap { [$0.start, $0.end] } + [KaraokeTimeMath.zero, offset, cueEnd])
            .filter { $0.numerator >= 0 }.sorted { $0.precedes($1) }
    }

    func delta(for translation: Double) -> MediaTimestamp? {
        guard translation != 0 else { return KaraokeTimeMath.zero }
        let edge = hit.part == .end ? hit.clip.end : hit.clip.start
        var delta = MediaTimestamp(seconds: translation / scale)
        var lower = earliestMovingStart.flatMap { KaraokeTimeMath.combine(KaraokeTimeMath.zero, $0, subtract: true) }
        var upper: MediaTimestamp?
        if hit.part == .start { upper = KaraokeTimeMath.combine(duration, minimumLength, subtract: true) }
        if hit.part == .end, let min = KaraokeTimeMath.combine(minimumLength, duration, subtract: true),
           lower?.precedes(min) ?? true { lower = min }
        if snap {
            let centiseconds = ((edge.seconds + delta.seconds) * 100).rounded()
            guard let ticks = Int64(exactly: centiseconds),
                  let quantized = KaraokeTimeMath.combine(.init(numerator: ticks, denominator: 100), edge, subtract: true) else { return nil }
            delta = quantized
            var nearest: (distance: Double, shift: MediaTimestamp)?
            let proposed = edge.seconds + quantized.seconds
            for boundary in boundaries {
                let distance = abs(boundary.seconds - proposed) * scale
                guard distance <= 8, distance < (nearest?.distance ?? .infinity),
                      let shift = KaraokeTimeMath.combine(boundary, edge, subtract: true),
                      lower.map({ !shift.precedes($0) }) ?? true,
                      upper.map({ !$0.precedes(shift) }) ?? true else { continue }
                nearest = (distance, shift)
            }
            if let nearest { delta = nearest.shift }
        }
        if let lower, delta.precedes(lower) { return lower }
        if let upper, upper.precedes(delta) { return upper }
        return delta
    }

    func adjustment(for clip: SubtitleKaraokeClip, delta: MediaTimestamp) -> (start: Double, end: Double) {
        if clip.id == hit.clip.id {
            return (hit.part == .end ? 0 : delta.seconds, hit.part == .start ? 0 : delta.seconds)
        }
        guard linked else { return (0, 0) }
        let follows = clip.startIndex < hit.clip.startIndex ? hit.part == .start : hit.part == .end
        return follows ? (delta.seconds, delta.seconds) : (0, 0)
    }

    func command(for cueID: String, delta: MediaTimestamp) -> EngineCommand? {
        guard delta.numerator != 0 else { return nil }
        var command = EngineCommand(kind: "updateKaraokeClip", id: cueID, karaokeClipId: hit.clip.id)
        if hit.part != .end {
            guard let start = KaraokeTimeMath.combine(hit.clip.start, delta),
                  let relative = KaraokeTimeMath.combine(start, offset, subtract: true) else { return nil }
            command.start = relative
        }
        if hit.part != .start {
            guard let end = KaraokeTimeMath.combine(hit.clip.end, delta),
                  let relative = KaraokeTimeMath.combine(end, offset, subtract: true) else { return nil }
            command.end = relative
        }
        command.linked = linked
        return command
    }
}
