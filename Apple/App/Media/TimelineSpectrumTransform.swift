import Accelerate
import Foundation

final class TimelineSpectrumTransform {
    private let setup: FFTSetup
    private let logarithm: vDSP_Length
    private let window: [Float]
    private let rows: [Int]
    private let minimumDecibels: Float
    private let decibelScale: Float
    private var real: [Float]
    private var imaginary: [Float]
    private var power: [Float]

    init(recipe: MobileAudioAnalysisRecipe) throws {
        let size = recipe.fftSize
        guard size > 1, size.nonzeroBitCount == 1,
              recipe.frequencyBins > 0, recipe.minimumFrequency > 0,
              recipe.maximumFrequency > recipe.minimumFrequency,
              recipe.maximumDecibels > recipe.minimumDecibels else {
            throw MediaError.unableToRead
        }
        let exponent = vDSP_Length(size.trailingZeroBitCount)
        guard let setup = vDSP_create_fftsetup(exponent, FFTRadix(kFFTRadix2)) else {
            throw MediaError.unableToRead
        }
        self.setup = setup
        logarithm = exponent
        window = (0..<size).map { index in
            let angle = 2 * Double.pi * Double(index) / Double(size - 1)
            switch recipe.window {
            case .hann: return Float(0.5 - 0.5 * cos(angle))
            case .hamming: return Float(0.54 - 0.46 * cos(angle))
            case .blackman: return Float(0.42 - 0.5 * cos(angle) + 0.08 * cos(angle * 2))
            }
        }
        let sampleRate = Double(recipe.spectrumSampleRate)
        let span = log(recipe.maximumFrequency / recipe.minimumFrequency)
        rows = (0...size / 2).map { index in
            let frequency = Double(index) * sampleRate / Double(size)
            guard frequency <= recipe.maximumFrequency else { return -1 }
            let row = Int(log(max(recipe.minimumFrequency, frequency) / recipe.minimumFrequency) /
                          span * Double(recipe.frequencyBins))
            return min(recipe.frequencyBins - 1, row)
        }
        minimumDecibels = Float(recipe.minimumDecibels)
        decibelScale = Float(255 / (recipe.maximumDecibels - recipe.minimumDecibels))
        real = [Float](repeating: 0, count: size)
        imaginary = [Float](repeating: 0, count: size)
        power = [Float](repeating: 0, count: recipe.frequencyBins)
    }

    deinit {
        vDSP_destroy_fftsetup(setup)
    }

    func readColumn(samples: [Float], start: Int, into column: inout [UInt8]) {
        let count = window.count
        for index in 0..<count {
            real[index] = samples[start + index] * window[index]
            imaginary[index] = 0
        }
        real.withUnsafeMutableBufferPointer { realBuffer in
            imaginary.withUnsafeMutableBufferPointer { imaginaryBuffer in
                guard let realAddress = realBuffer.baseAddress, let imaginaryAddress = imaginaryBuffer.baseAddress else {
                    return
                }
                var split = DSPSplitComplex(realp: realAddress, imagp: imaginaryAddress)
                vDSP_fft_zip(setup, &split, 1, logarithm, FFTDirection(FFT_FORWARD))
            }
        }
        for row in power.indices {
            power[row] = 0
        }
        let scale = 1 / Float(count * count)
        for bin in 1...count / 2 where rows[bin] >= 0 {
            let value = (real[bin] * real[bin] + imaginary[bin] * imaginary[bin]) * scale
            power[rows[bin]] = max(power[rows[bin]], value)
        }
        for row in power.indices {
            let decibels = 10 * log10(max(power[row], 1e-20))
            column[row] = UInt8(max(0, min(255, (decibels - minimumDecibels) * decibelScale)))
        }
    }

    static func decimationFilter(spectrumRate: Int) -> [Float] {
        let cutoff = 0.875 * Double(spectrumRate) / (2 * Double(TimelineAudioAnalysis.sampleRate))
        let filter = (-31...31).map { offset -> Double in
            let distance = Double(offset)
            let sinc = offset == 0 ? 2 * cutoff : sin(2 * .pi * cutoff * distance) / (.pi * distance)
            return sinc * (0.54 - 0.46 * cos(2 * .pi * (distance + 31) / 62))
        }
        let sum = filter.reduce(0, +)
        return filter.map { Float($0 / sum) }
    }
}
