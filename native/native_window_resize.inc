// The game consumes pending graphics changes at the start of its frame.
// Let that path retire and recreate its own DXGI and engine resources.
#include "monitor_span.h"
#ifdef WF2_ROMU_MULTIVIEW
#include "romu_offsets.h"
#endif

extern "C" __declspec(dllexport) DWORD WINAPI NativeResizeWindow(void* arg);

namespace native_resize {
using Frame = void(__fastcall*)(void*, void*, bool);
#ifdef WF2_ROMU_MULTIVIEW
static wf2::romu::Offsets verified;
static const auto& kFrame = verified.rva[wf2::romu::Frame];
static const auto& kFrameReturn = verified.frameReturn;
static const auto& kRenderer = verified.rva[wf2::romu::Renderer];
static const auto& kRequestedSize = verified.rva[wf2::romu::RequestedWidth];
static const auto& kRenderSize = verified.rva[wf2::romu::RenderWidth];
static const auto& kGraphics = verified.rva[wf2::romu::Graphics];
constexpr size_t kResizeFlags = 0x18c;
constexpr unsigned char kFrameBytes[] = {
    0x48,0x89,0x5c,0x24,0x08,0x48,0x89,0x6c,0x24,0x10,0x48,0x89,0x74,0x24,0x18,0x57,0x48,0x83,0xec,0x40
};
#else
constexpr uintptr_t kFrame = 0xc6860;
constexpr uintptr_t kFrameReturn = 0xa83f1;
constexpr uintptr_t kRenderer = 0x15d3430;
constexpr uintptr_t kRequestedSize = 0x14c9418;
constexpr uintptr_t kGameWindow = 0x16232a0;
constexpr uintptr_t kRenderSize = 0x14cd6b8;
constexpr size_t kResizeFlags = 0x4c;
constexpr unsigned char kFrameBytes[] = {
    0x48,0x89,0x6c,0x24,0x18,0x56,0x57,0x41,0x56,0x48,0x83,0xec,0x20
};
#endif
constexpr unsigned kResizeInProgress = ~0u;

struct Dimensions {
    LONG width;
    LONG height;
};

static unsigned char* image;
static Frame originalFrame;
static std::atomic<unsigned> action{0};
static std::atomic<DWORD> result{ERROR_NOT_READY};
static HANDLE completed;
static std::atomic<HHOOK> installedWindowHook;
static RECT oldBounds{};
static LONG_PTR oldStyle;
static WINDOWPLACEMENT oldPlacement{sizeof(WINDOWPLACEMENT)};
static Dimensions oldSize{};
static HWND savedWindow;
static HWND requestWindow;
static UINT windowMessage;
static HMODULE resizeModule;
static RECT targetBounds{};
static LONG_PTR targetStyle;
static std::atomic<unsigned> queuedWindowAction{0};

#ifdef WF2_ROMU_MULTIVIEW
static BOOL CALLBACK FindGameWindow(HWND hwnd, LPARAM output) {
    DWORD pid=0;
    GetWindowThreadProcessId(hwnd,&pid);
    if(pid!=GetCurrentProcessId() || !IsWindowVisible(hwnd) || IsIconic(hwnd) ||
       GetWindow(hwnd,GW_OWNER) || (GetWindowLongPtrW(hwnd,GWL_EXSTYLE)&WS_EX_TOOLWINDOW)) return TRUE;
    RECT rect{};
    if(!GetClientRect(hwnd,&rect) || rect.right<640 || rect.bottom<360) return TRUE;
    auto& found=*reinterpret_cast<HWND*>(output);
    if(found) { found=nullptr;return FALSE; }
    found=hwnd;
    return TRUE;
}
#endif

static HWND FindWindow() {
    HWND window=nullptr;
#ifdef WF2_ROMU_MULTIVIEW
    EnumWindows(FindGameWindow,reinterpret_cast<LPARAM>(&window));
#else
    void* windowContext=nullptr;
    if(Read(image+kGameWindow,&windowContext,sizeof(windowContext)) && windowContext)
        Read(static_cast<unsigned char*>(windowContext)+0x2730,&window,sizeof(window));
#endif
    return window;
}

static DWORD SetWindowBounds(HWND window, LONG_PTR style, const RECT& rect) {
    SetLastError(ERROR_SUCCESS);
    if(!SetWindowLongPtrW(window,GWL_STYLE,style) && GetLastError()) return GetLastError();
    if(!SetWindowPos(window,nullptr,rect.left,rect.top,rect.right-rect.left,rect.bottom-rect.top,
                     SWP_NOZORDER|SWP_NOACTIVATE|SWP_FRAMECHANGED|SWP_ASYNCWINDOWPOS)) return GetLastError();
    return ERROR_SUCCESS;
}

static void Finish(DWORD status) {
    result.store(status,std::memory_order_release);
    if(HHOOK hook=installedWindowHook.exchange(nullptr))UnhookWindowsHookEx(hook);
    action.store(0,std::memory_order_release);
    SetEvent(completed);
}

static LRESULT CALLBACK OnWindowMessage(int code, WPARAM wParam, LPARAM lParam) {
    if(code==HC_ACTION && wParam==PM_REMOVE) {
        auto* message=reinterpret_cast<MSG*>(lParam);
        if(message->hwnd==requestWindow && message->message==windowMessage) {
            const unsigned requested=queuedWindowAction.exchange(0,std::memory_order_acq_rel);
            if(requested) {
                DWORD status=SetWindowBounds(savedWindow,targetStyle,targetBounds);
                if(status==ERROR_SUCCESS && requested==2 && !SetWindowPlacement(savedWindow,&oldPlacement))
                    status=GetLastError();
                if(status==ERROR_SUCCESS && requested==2) savedWindow=nullptr;
                Finish(status);
            }
            message->message=WM_NULL;
        }
    }
    return CallNextHookEx(nullptr,code,wParam,lParam);
}

static void __fastcall OnFrame(void* renderer, void* frame, bool option) {
    unsigned requested=action.load(std::memory_order_acquire);
    if(!requested || requested==kResizeInProgress || _ReturnAddress()!=image+kFrameReturn ||
       !action.compare_exchange_strong(requested,kResizeInProgress,std::memory_order_acq_rel)) {
#ifdef WF2_ROMU_MULTIVIEW
        RenderNativeMultiviewFrame(originalFrame,renderer,frame,option);
#else
        originalFrame(renderer,frame,option);
#endif
        return;
    }

    void* current=nullptr;
    HWND window=nullptr;
    DWORD windowPid=0;
    auto& flags=*reinterpret_cast<uint32_t*>(static_cast<unsigned char*>(renderer)+kResizeFlags);
    auto& requestedSize=*reinterpret_cast<Dimensions*>(image+kRequestedSize);
    RECT bounds{};
    Dimensions previous{};
    Dimensions desired{};
    Dimensions savedRequest{};
    LONG_PTR style=0;
    DWORD status=ERROR_NOT_READY;
    if(Read(image+kRenderer,&current,sizeof(current)) && current==renderer &&
       (window=FindWindow()) &&
       window && window==requestWindow &&
       GetWindowThreadProcessId(window,&windowPid) && windowPid==GetCurrentProcessId() &&
       !IsIconic(window) && IsWindowVisible(window) &&
       Read(image+kRenderSize,&previous,sizeof(previous)) && previous.width>0 && previous.height>0 &&
       !flags) {
        style=GetWindowLongPtrW(window,GWL_STYLE);
#ifdef WF2_ROMU_MULTIVIEW
        using CurrentGraphicsSettings=void*(__fastcall*)();
        const auto settings=static_cast<unsigned char*>(reinterpret_cast<CurrentGraphicsSettings>(image+kGraphics)());
        uint32_t mode=0;
        const bool windowed=settings && Read(settings+0x48,&mode,sizeof(mode)) && mode!=0;
        if(requested!=2 && !windowed) {
            status=ERROR_BAD_CONFIGURATION;
        }else if(requested!=2 && !savedWindow && Span(window,bounds) &&
#else
        using CurrentGraphicsSettings=void*(__fastcall*)();
        const auto settings=static_cast<unsigned char*>(reinterpret_cast<CurrentGraphicsSettings>(image+0xbc910)());
        uint32_t windowed=0;
        uint8_t reconstruct=0;
        if(requested!=2 && Read(static_cast<unsigned char*>(renderer)+0x1c8,&reconstruct,sizeof(reconstruct)) && reconstruct){
            status=ERROR_BAD_CONFIGURATION;
        }else if(requested!=2 && !savedWindow && settings &&
           Read(settings+0x48,&windowed,sizeof(windowed)) && windowed && Span(window,bounds) &&
#endif
           GetWindowRect(window,&oldBounds) && GetWindowPlacement(window,&oldPlacement)) {
            oldSize=previous;
            oldStyle=style;
            savedWindow=window;
            desired={bounds.right-bounds.left,bounds.bottom-bounds.top};
            status=ERROR_SUCCESS;
            if(requested==3){desired.width/=2;desired.height/=2;}
            if(!wf2::NativeRenderSize(desired.width,desired.height)) {
                savedWindow=nullptr;
                status=ERROR_BAD_LENGTH;
            }
        } else if(requested==2 && window==savedWindow) {
            desired=oldSize;
            status=ERROR_SUCCESS;
        } else {
            status=ERROR_NOT_SUPPORTED;
        }
    }

    if(status==ERROR_SUCCESS) {
        savedRequest=requestedSize;
        requestedSize=desired;
        flags=1;
    }
    originalFrame(renderer,frame,option);
    if(status==ERROR_SUCCESS) {
        Dimensions actual{};
        if(requestedSize.width==desired.width && requestedSize.height==desired.height) requestedSize=savedRequest;
        if(!Read(image+kRenderSize,&actual,sizeof(actual)) ||
           actual.width!=desired.width || actual.height!=desired.height) status=ERROR_BAD_LENGTH;
    }
    if(status==ERROR_SUCCESS) {
        targetStyle=requested!=2?(style&~(WS_CAPTION|WS_THICKFRAME|WS_MAXIMIZE))|WS_POPUP:oldStyle;
        targetBounds=requested!=2?bounds:oldBounds;
        // Changing a style synchronously here deadlocks when the UI thread
        // waits for this frame. Post the positioning step to the window owner.
        queuedWindowAction.store(requested,std::memory_order_release);
        if(PostMessageW(window,windowMessage,0,0)) return;
        queuedWindowAction.store(0,std::memory_order_release);
        status=GetLastError();
    }
    Finish(status);
}
static DWORD EnsureFrameHook() {
    if(!originalFrame) {
        image=reinterpret_cast<unsigned char*>(GetModuleHandleW(nullptr));
#ifdef WF2_ROMU_MULTIVIEW
        // Check the actual mapped renderer once under the management lock.
        // The controller already checked the installed file before loading us.
        if(wf2::romu::CheckImage(image,verified))return ERROR_REVISION_MISMATCH;
#endif
        if(memcmp(image+kFrame,kFrameBytes,sizeof(kFrameBytes)))
            return ERROR_REVISION_MISMATCH;
        completed=CreateEventW(nullptr,TRUE,FALSE,nullptr);
        windowMessage=RegisterWindowMessageW(L"WF2TripleNativeResizeWindow");
        if(!completed || !windowMessage ||
           !GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS|GET_MODULE_HANDLE_EX_FLAG_PIN,
            reinterpret_cast<LPCWSTR>(&NativeResizeWindow),&resizeModule)) {
            const DWORD error=GetLastError();
            if(completed) CloseHandle(completed);
            return error;
        }
        MH_STATUS status=MH_Initialize();
        if(status==MH_ERROR_ALREADY_INITIALIZED) status=MH_OK;
        if(status==MH_OK) status=MH_CreateHook(image+kFrame,reinterpret_cast<void*>(&OnFrame),reinterpret_cast<void**>(&originalFrame));
        if(status!=MH_OK) {
            CloseHandle(completed);
            return 1000+status;
        }
    }
    return ERROR_SUCCESS;
}
}

extern "C" __declspec(dllexport) DWORD WINAPI NativeResizeWindow(void* arg) {
    using namespace native_resize;
    if(!arg || installed.load()) return ERROR_INVALID_STATE;
    const unsigned requested=*static_cast<unsigned*>(arg);
    if(requested<1 || requested>3) return ERROR_INVALID_PARAMETER;

    AcquireSRWLockExclusive(&management);
    if(action.load(std::memory_order_acquire)) {
        ReleaseSRWLockExclusive(&management);
        return ERROR_BUSY;
    }
    if(const DWORD error=EnsureFrameHook()) {
        ReleaseSRWLockExclusive(&management);
        return error;
    }
    DWORD pid=0, owner=0;
    if(!(requestWindow=FindWindow()) ||
       !(owner=GetWindowThreadProcessId(requestWindow,&pid)) || pid!=GetCurrentProcessId()) {
        ReleaseSRWLockExclusive(&management);
        return ERROR_NOT_READY;
    }
    HHOOK windowHook=SetWindowsHookExW(WH_GETMESSAGE,OnWindowMessage,resizeModule,owner);
    if(!windowHook) {
        const DWORD error=GetLastError();
        ReleaseSRWLockExclusive(&management);
        return error;
    }
    installedWindowHook.store(windowHook);
    ResetEvent(completed);
    action.store(requested,std::memory_order_release);
    MH_STATUS hook=MH_EnableHook(image+kFrame);
    DWORD error=1000+hook;
    if(hook==MH_OK || hook==MH_ERROR_ENABLED) {
        DWORD wait=WaitForSingleObject(completed,8000);
        error=wait==WAIT_OBJECT_0?result.load(std::memory_order_acquire):ERROR_TIMEOUT;
        unsigned queued=requested;
        action.compare_exchange_strong(queued,0,std::memory_order_acq_rel);
        MH_DisableHook(image+kFrame);
    } else {
        action.store(0,std::memory_order_release);
    }
    if(!action.load(std::memory_order_acquire))
        if(HHOOK hookToRemove=installedWindowHook.exchange(nullptr))UnhookWindowsHookEx(hookToRemove);
    ReleaseSRWLockExclusive(&management);
    return error;
}
