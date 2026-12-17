#pragma once
#include <windows.h>
#include <cmath>
#include <cstring>
struct SharedCameraSettings {
    volatile LONG sequence;
    float heightMetres,pitchDegrees,fovDegrees;
    unsigned overrideFov;
    float observedFov;
    unsigned rendererState,error;
    unsigned long long frames;
};
struct CameraAdjustments {float height=0,pitch=0,fov=0;bool overrideFov=false;};
class CameraSettingsChannel {
    HANDLE mapping=nullptr;SharedCameraSettings* shared=nullptr;
    CameraAdjustments lastValid;
public:
    void State(unsigned state,unsigned error){if(shared){shared->rendererState=state;shared->error=error;}}
    void Open(){
        if(shared)return;wchar_t name[96];swprintf_s(name,L"Local\\WF2TripleCamera-%lu",GetCurrentProcessId());
        mapping=CreateFileMappingW(INVALID_HANDLE_VALUE,nullptr,PAGE_READWRITE,0,sizeof(SharedCameraSettings),name);
        if(mapping)shared=static_cast<SharedCameraSettings*>(MapViewOfFile(mapping,FILE_MAP_ALL_ACCESS,0,0,sizeof(SharedCameraSettings)));
    }
    CameraAdjustments Read(){
        CameraAdjustments out;if(!shared)return lastValid;
        LONG before=InterlockedCompareExchange(&shared->sequence,0,0);if(before&1)return lastValid;
        float height=shared->heightMetres,pitch=shared->pitchDegrees,fov=shared->fovDegrees;unsigned enabled=shared->overrideFov;
        MemoryBarrier();if(before!=InterlockedCompareExchange(&shared->sequence,0,0))return lastValid;
        if(!std::isfinite(height)||height<-.5f||height>.5f||!std::isfinite(pitch)||pitch<-30||pitch>30)return lastValid;
        if(enabled && (!std::isfinite(fov)||fov<30||fov>100))return lastValid;
        out.height=height;out.pitch=pitch;out.fov=fov;out.overrideFov=enabled!=0;lastValid=out;return out;
    }
    void Status(float fov,unsigned state,unsigned error,unsigned long long frames){if(shared){shared->observedFov=fov;shared->rendererState=state;shared->error=error;shared->frames=frames;}}
};
