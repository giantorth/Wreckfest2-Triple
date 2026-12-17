#pragma once
#include <cstdint>
constexpr uint32_t ProtocolVersion=1;
struct FovConfig { uint32_t version=ProtocolVersion; uint32_t enabled=0; float degrees=50; uint32_t reserved=0; };
static_assert(sizeof(FovConfig)==16);
struct ProbeStatus {
    uint32_t version=ProtocolVersion, installed=0, enabled=0, error=0;
    uint64_t calls=0, overrides=0, camera=0, caller=0;
    float requested=50, observed=0, aspect=0, nearPlane=0, farPlane=0;
};
