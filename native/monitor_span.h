#pragma once
#include <windows.h>
#include "native_render_size.h"

// Shared by the controller and the game adapter. Reads only display geometry.
// A fourth screen above the centre is not part of the horizontal group.
namespace native_resize {
struct Monitors {
    RECT center{};
    bool left=false;
    bool right=false;
};

static BOOL CALLBACK FindNeighbors(HMONITOR, HDC, LPRECT rect, LPARAM param) {
    auto& monitors=*reinterpret_cast<Monitors*>(param);
    if(rect->top!=monitors.center.top || rect->bottom!=monitors.center.bottom) return TRUE;
    LONG width=monitors.center.right-monitors.center.left;
    if(rect->right-rect->left!=width) return TRUE;
    if(rect->right==monitors.center.left) monitors.left=true;
    if(rect->left==monitors.center.right) monitors.right=true;
    return TRUE;
}

static bool Span(HWND window, RECT& bounds) {
    MONITORINFO info{sizeof(MONITORINFO)};
    if(!GetMonitorInfoW(MonitorFromWindow(window,MONITOR_DEFAULTTONULL),&info)) return false;
    const LONG width=info.rcMonitor.right-info.rcMonitor.left;
    // A Wine virtual desktop or a merged display is one monitor that already
    // covers all three views. It is the whole group and needs no neighbours.
    if(width>0 && wf2::TripleOutput(width,info.rcMonitor.bottom-info.rcMonitor.top)) {
        bounds=info.rcMonitor;
        return true;
    }
    if(width<=0 || !wf2::NativeRenderSize(3ull*width,info.rcMonitor.bottom-info.rcMonitor.top)) return false;
#ifdef WF2_ROMU_MULTIVIEW
    const LONG candidates[]={0,-width,width};
#else
    const LONG candidates[]={0};
#endif
    for(LONG offset:candidates){
        Monitors monitors{info.rcMonitor};
        OffsetRect(&monitors.center,offset,0);
        if(!EqualRect(&monitors.center,&info.rcMonitor)){
            MONITORINFO candidate{sizeof(MONITORINFO)};
            if(!GetMonitorInfoW(MonitorFromRect(&monitors.center,MONITOR_DEFAULTTONULL),&candidate) ||
               !EqualRect(&monitors.center,&candidate.rcMonitor)) continue;
        }
        if(!EnumDisplayMonitors(nullptr,nullptr,FindNeighbors,reinterpret_cast<LPARAM>(&monitors)) ||
           !monitors.left || !monitors.right) continue;
        bounds=monitors.center;
        bounds.left-=width;
        bounds.right+=width;
        return true;
    }
    return false;
}


inline bool CoversGroup(HWND window,LONG width,LONG height,const RECT& span){
    if(span.right-span.left!=width || span.bottom-span.top!=height)return false;
    POINT origin{};
    return ClientToScreen(window,&origin) && origin.x==span.left && origin.y==span.top;
}
}
