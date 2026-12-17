#pragma once
#include <cstdint>
struct RenderStageSnapshot {
    uint64_t calls;
    uint32_t threadId,readMask;
    uint64_t arguments[5];
    uint64_t slots[3];
    unsigned char context[0x180],viewList[0x40],view[0x800],camera[0x300];
};
struct RenderSnapshot {uint32_t version=1,reserved=0;uint64_t imageBase=0;RenderStageSnapshot stages[2]{};};
