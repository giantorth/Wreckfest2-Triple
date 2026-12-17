#pragma once
#include <cstdint>

namespace wf2 {
constexpr std::uint32_t tripleRequest=0x54524950;
constexpr std::uint32_t independentRequest=0x53455033;

// Read on demand by the matching controller. No logging or file I/O in a frame.
struct RomuMetrics {
    std::uint64_t rebuilds, fallbacks, cameraUpdates, slowFrames, worstTicks, frequency;
    std::uint32_t layout, groups;
    std::uint64_t intervals, sceneTicks, outsideTicks, peakSceneTicks, peakOutsideTicks;
    std::uint64_t markers[3];
    std::uint64_t particles[3], particleFrames, peakParticles, limited, rejected, packed, packedPeak;
    std::uint64_t foliage, foliageIncomplete;
    std::uint64_t terrain;
};
}
