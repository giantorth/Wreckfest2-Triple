#pragma once
#include <windows.h>
#include <cstdint>
namespace wf2 {
struct ResourceFault {
    uint32_t version=1,stage=0,code=0,operation=0;
    uint64_t instruction=0,address=0,imageBase=0;
    uint32_t width=0,height=0,mips=0,format=0,flags=0,reserved=0;
};
bool GetResourceFault(ResourceFault&);
struct EngineViewResources {
    void* textures[3]{}; // color, depth, velocity; engine-owned wrappers
    void* contexts[2]{};
    void* slots[2][3]{};
    bool initialized[2]{};
    void* occlusion=nullptr;
    void* effects[2]{}; // Depth preprocessing (0x118), SSAO (0xF8).
    bool effectsInitialized[2]{};
};
struct EngineResourceApi {
    unsigned char* base=nullptr;
    DWORD ownerThread=0;
    static bool VerifyAmbientOcclusion(const unsigned char* image);
    bool Resolve(unsigned char* image,bool ambientOcclusionHookInstalled=false);
    DWORD Create(void* forwardContext,EngineViewResources& out,unsigned eyeWidth=0);
    DWORD Destroy(EngineViewResources& owned);
    DWORD RenderEffects(EngineViewResources&,void* view,void* camera);
};
}
