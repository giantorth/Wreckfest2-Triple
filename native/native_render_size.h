#pragma once

#include <cstdint>

namespace wf2 {
constexpr std::uint64_t nativeMaxEyeWidth = 3840;
constexpr std::uint64_t nativeMaxEyeHeight = 2160;

#ifdef WF2_UHD
inline constexpr unsigned targetEyeWidth=3840, targetEyeHeight=2160;
#else
inline constexpr unsigned targetEyeWidth=2560, targetEyeHeight=1440;
#endif

// Only exact 16:9 triples are accepted. A squeezed desktop, or a mixture of
// two different panel sizes, must not be interpreted as a camera layout.
inline constexpr bool TripleOutput(std::uint64_t width, std::uint64_t height) {
#ifdef WF2_AUTO_TRIPLE
    return (width==5760 && height==1080) || (width==7680 && height==1440) || (width==11520 && height==2160);
#else
    return width==3*targetEyeWidth && height==targetEyeHeight;
#endif
}

inline constexpr bool NativeRenderSize(std::uint64_t width, std::uint64_t height) {
#if defined(WF2_UHD) || defined(WF2_AUTO_TRIPLE)
    // The portable UHD edition must never span a smaller desktop and
    // then discover the mismatch after reallocating the game's buffers.
    return TripleOutput(width,height);
#else
    return height > 0 && height <= nativeMaxEyeHeight &&
        width <= 3 * nativeMaxEyeWidth && width % 3 == 0 && width >= 4 * height;
#endif
}
}
