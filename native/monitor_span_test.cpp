// Read-only smoke test of the actual Win32 monitor selection. Test windows
// are never shown or activated and belong only to this test process.
#include "monitor_span.h"
#include <cstdio>
#include <vector>

static BOOL CALLBACK Collect(HMONITOR,HDC,LPRECT screen,LPARAM data){
    reinterpret_cast<std::vector<RECT>*>(data)->push_back(*screen);
    return TRUE;
}
int main(){
    SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
    std::vector<RECT> screens;
    if(!EnumDisplayMonitors(nullptr,nullptr,Collect,reinterpret_cast<LPARAM>(&screens)))return 1;
    unsigned matches=0;
    for(const RECT& anchor:screens){
        LONG width=anchor.right-anchor.left,height=anchor.bottom-anchor.top;
        HWND test=CreateWindowExW(WS_EX_NOACTIVATE|WS_EX_TOOLWINDOW,L"STATIC",L"",WS_POPUP,
            anchor.left+12,anchor.top+12,180,90,nullptr,nullptr,GetModuleHandleW(nullptr),nullptr);
        if(!test)return 2;
        RECT span{};
        const bool ok=native_resize::Span(test,span);
        DestroyWindow(test);
        // One monitor with the combined size is a complete group by itself.
        const bool merged=(width==5760 && height==1080)||(width==7680 && height==1440)||(width==11520 && height==2160);
        bool shouldMatch=merged;
        for(const RECT& c:screens){
            if(c.bottom!=anchor.bottom || c.top!=anchor.top || c.right-c.left!=width ||
               (c.left!=anchor.left && c.right!=anchor.left && c.left!=anchor.right))continue;
            if(!((width==1920 && height==1080)||(width==3840 && height==2160)||(width==2560 && height==1440)))continue;
            bool left=false,right=false;
            for(const RECT& s:screens){
                if(s.top!=c.top || s.bottom!=c.bottom || s.right-s.left!=width)continue;
                if(s.right==c.left)left=true;
                if(s.left==c.right)right=true;
            }
            if(left && right)shouldMatch=true;
        }
        if(ok!=shouldMatch)return 3;
        if(merged && !EqualRect(&span,&anchor))return 5;
        const LONG total=merged?width:3*width;
        printf("Desktop %ldx%ld @ (%ld,%ld) -> ",width,height,anchor.left,anchor.top);
        if(!ok){puts("excluded");continue;}
        ++matches;
        printf("%ldx%ld @ (%ld,%ld)\n",span.right-span.left,span.bottom-span.top,span.left,span.top);
        HWND full=CreateWindowExW(WS_EX_NOACTIVATE|WS_EX_TOOLWINDOW,L"STATIC",L"",WS_POPUP,
            span.left,span.top,total,height,nullptr,nullptr,GetModuleHandleW(nullptr),nullptr);
        RECT again{};
        if(!full || !native_resize::Span(full,again) || !EqualRect(&again,&span) ||
           !native_resize::CoversGroup(full,total,height,span) ||
           native_resize::CoversGroup(full,total,height-1,span))return 4;
        DestroyWindow(full);
    }
    printf("PASS physical monitor selection, %u of %zu anchors eligible\n",matches,screens.size());
}
