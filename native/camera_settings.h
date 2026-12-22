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
    // Physical screen layout, solved by the panel. fovDegrees is the centre
    // screen. sideShift is the offset of a side image from the point straight
    // ahead of its camera, in half image widths, positive away from the centre.
    unsigned screens;
    float sideFovDegrees,sideYawDegrees,sideShift;
};
static_assert(sizeof(SharedCameraSettings)==56);
struct CameraAdjustments {
    float height=0,pitch=0,fov=0;bool overrideFov=false;
    bool screens=false;float sideFov=0,sideYaw=0,sideShift=0;
};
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
        const bool screens=shared->screens!=0;const float sideFov=shared->sideFovDegrees,sideYaw=shared->sideYawDegrees,sideShift=shared->sideShift;
        MemoryBarrier();if(before!=InterlockedCompareExchange(&shared->sequence,0,0))return lastValid;
        if(!std::isfinite(height)||height<-.5f||height>.5f||!std::isfinite(pitch)||pitch<-30||pitch>30)return lastValid;
        if(screens){
            if(!std::isfinite(fov)||fov<5||fov>150||!std::isfinite(sideFov)||sideFov<5||sideFov>150||
               !std::isfinite(sideYaw)||sideYaw<0||sideYaw>90||!std::isfinite(sideShift)||std::abs(sideShift)>4)return lastValid;
            out.screens=true;out.sideFov=sideFov;out.sideYaw=sideYaw;out.sideShift=sideShift;enabled=1;
        }
        else if(enabled && (!std::isfinite(fov)||fov<30||fov>100))return lastValid;
        out.height=height;out.pitch=pitch;out.fov=fov;out.overrideFov=enabled!=0;lastValid=out;return out;
    }
    void Status(float fov,unsigned state,unsigned error,unsigned long long frames){if(shared){shared->observedFov=fov;shared->rendererState=state;shared->error=error;shared->frames=frames;}}
};
