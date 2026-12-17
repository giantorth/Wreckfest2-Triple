#include <windows.h>
#include <tlhelp32.h>
#include <bcrypt.h>
#include <cstdio>
#include <cwchar>
#include <string>
#include <vector>
#include <stdexcept>
#include <cmath>
#include "protocol.h"
#include "render_protocol.h"
#include "engine_resources.h"
#include "submission_tracker.h"
#include "native_render_size.h"
#ifdef WF2_AUTO_TRIPLE
#include "monitor_span.h"
#endif
#ifdef WF2_ROMU_MULTIVIEW
#include "romu_metrics.h"
#include "romu_offsets.h"
#endif
#pragma comment(lib,"bcrypt.lib")
#ifdef WF2_NATIVE_WINDOW
#pragma comment(lib,"user32.lib")
struct GameWindowSize {
    DWORD pid;
    LONG width=0,height=0;
    HWND window=nullptr;
};
static BOOL CALLBACK ReadGameWindowSize(HWND hwnd,LPARAM value){
    auto& size=*reinterpret_cast<GameWindowSize*>(value);
    DWORD pid=0;GetWindowThreadProcessId(hwnd,&pid);
    if(pid!=size.pid||!IsWindowVisible(hwnd)||IsIconic(hwnd)||GetWindow(hwnd,GW_OWNER)||
       (GetWindowLongPtrW(hwnd,GWL_EXSTYLE)&WS_EX_TOOLWINDOW))return TRUE;
    RECT rect{};
    if(GetClientRect(hwnd,&rect)&&rect.right>rect.left&&rect.bottom>rect.top){
        const LONG width=rect.right-rect.left,height=rect.bottom-rect.top;
        if(int64_t(width)*height>int64_t(size.width)*size.height){size.width=width;size.height=height;size.window=hwnd;}
    }
    return TRUE;
}
#endif
#ifndef WF2_DLL_NAME
#define WF2_DLL_NAME L"wf2-camera.dll"
#endif
struct Handle {
    HANDLE h=nullptr;
    explicit Handle(HANDLE value):h(value){}
    ~Handle(){if(h && h!=INVALID_HANDLE_VALUE)CloseHandle(h);}
    Handle(const Handle&)=delete;
};
struct CommandLock {
    Handle mutex;
    bool acquired=false;
    explicit CommandLock(HANDLE value):mutex(value){}
    ~CommandLock(){if(acquired)ReleaseMutex(mutex.h);}
};
static void check(bool ok,const char* msg){if(!ok)throw std::runtime_error(std::string(msg)+" ("+std::to_string(GetLastError())+")");}
static bool isWf2Module(const wchar_t* name) {
    const size_t size=wcslen(name);
    return size>8 && !_wcsnicmp(name,L"wf2-",4) && !_wcsicmp(name+size-4,L".dll");
}
struct LoadedModule {
    uintptr_t base=0;
    std::wstring name;
    unsigned count=0;
};
static LoadedModule inspectModules(DWORD pid,const std::wstring& expectedPath) {
    HANDLE snapshot=INVALID_HANDLE_VALUE;
    for(unsigned attempt=0;attempt<4;attempt++){
        snapshot=CreateToolhelp32Snapshot(TH32CS_SNAPMODULE,pid);
        if(snapshot!=INVALID_HANDLE_VALUE || GetLastError()!=ERROR_BAD_LENGTH)break;
    }
    Handle snap(snapshot);
    check(snap.h!=INVALID_HANDLE_VALUE,"module snapshot");
    MODULEENTRY32W e{sizeof(e)};
    check(Module32FirstW(snap.h,&e)!=FALSE,"read module snapshot");
    LoadedModule found;
    do {
        if(!isWf2Module(e.szModule))continue;
        if(++found.count==1){
            found.name=e.szModule;
            if(!_wcsicmp(e.szExePath,expectedPath.c_str()))
                found.base=reinterpret_cast<uintptr_t>(e.modBaseAddr);
        }
    } while(Module32NextW(snap.h,&e));
    check(GetLastError()==ERROR_NO_MORE_FILES,"enumerate modules");
    if(found.count!=1)found.base=0;
    return found;
}
static uintptr_t module(DWORD pid,const wchar_t* name,std::wstring* path=nullptr) {
    Handle snap(CreateToolhelp32Snapshot(TH32CS_SNAPMODULE|TH32CS_SNAPMODULE32,pid));
    check(snap.h!=INVALID_HANDLE_VALUE,"module snapshot");
    MODULEENTRY32W e{sizeof(e)};
    for(BOOL ok=Module32FirstW(snap.h,&e);ok;ok=Module32NextW(snap.h,&e))
        if(!_wcsicmp(e.szModule,name)){
            if(path)*path=e.szExePath;
            return reinterpret_cast<uintptr_t>(e.modBaseAddr);
        }
    return 0;
}
#ifndef WF2_ROMU_MULTIVIEW
static bool supported(const std::wstring& path) {
    const wchar_t* name=wcsrchr(path.c_str(),L'\\');
    if(!name || _wcsicmp(name+1,L"Wreckfest2.exe"))return false;
    Handle file(CreateFileW(path.c_str(),GENERIC_READ,FILE_SHARE_READ,nullptr,OPEN_EXISTING,0,nullptr));
    check(file.h!=INVALID_HANDLE_VALUE,"open game for checksum");
    BCRYPT_ALG_HANDLE alg=nullptr;BCRYPT_HASH_HANDLE hash=nullptr;
    if(BCryptOpenAlgorithmProvider(&alg,BCRYPT_SHA256_ALGORITHM,nullptr,0)<0)throw std::runtime_error("SHA256 provider");
    DWORD size=0,used=0;BCryptGetProperty(alg,BCRYPT_OBJECT_LENGTH,reinterpret_cast<PUCHAR>(&size),4,&used,0);
    std::vector<unsigned char> object(size),buffer(1024*1024);unsigned char digest[32];
    auto status=BCryptCreateHash(alg,&hash,object.data(),size,nullptr,0,0);
    bool ok=status>=0;DWORD bytes=0;
    while(ok) {
        if(!ReadFile(file.h,buffer.data(),static_cast<DWORD>(buffer.size()),&bytes,nullptr)){ok=false;break;}
        if(!bytes)break;
        ok=BCryptHashData(hash,buffer.data(),bytes,0)>=0;
    }
    if(ok)ok=BCryptFinishHash(hash,digest,32,0)>=0;
    if(hash)BCryptDestroyHash(hash);BCryptCloseAlgorithmProvider(alg,0);
    if(!ok)throw std::runtime_error("SHA256 failed");
    char hex[65]={};for(int i=0;i<32;i++)sprintf_s(hex+2*i,3,"%02x",digest[i]);
    return !strcmp(hex,"fda7a6e8f5a16e8a113eae8212c7125c1af2f0105a85f291c4b5d1d8915eee23");
}
#endif
static DWORD invoke(HANDLE process,uintptr_t address,void* data,size_t size,bool readBack=false) {
    void* remote=VirtualAllocEx(process,nullptr,size,MEM_COMMIT|MEM_RESERVE,PAGE_READWRITE);
    check(remote!=nullptr,"allocate argument");
    SIZE_T written=0;
    if(!WriteProcessMemory(process,remote,data,size,&written) || written!=size) {
        VirtualFreeEx(process,remote,0,MEM_RELEASE);throw std::runtime_error("write argument failed");
    }
    Handle thread(CreateRemoteThread(process,nullptr,0,reinterpret_cast<LPTHREAD_START_ROUTINE>(address),remote,0,nullptr));
    if(!thread.h){VirtualFreeEx(process,remote,0,MEM_RELEASE);throw std::runtime_error("create remote call failed");}
    DWORD waited=WaitForSingleObject(thread.h,10000);
    // On timeout retain the small argument allocation: an outstanding call may still read it.
    if(waited!=WAIT_OBJECT_0)throw std::runtime_error("call timed out; argument retained; do not retry until game exits");
    DWORD result=0;BOOL got=GetExitCodeThread(thread.h,&result);
    SIZE_T received=0;BOOL read=TRUE;
    if(readBack)read=ReadProcessMemory(process,remote,data,size,&received);
    VirtualFreeEx(process,remote,0,MEM_RELEASE);
    check(got && (!readBack || (read && received==size)),"read remote result");
    return result;
}
static uintptr_t remoteLoadLibrary(DWORD pid) {
    auto local=GetProcAddress(GetModuleHandleW(L"kernel32.dll"),"LoadLibraryW");
    MEMORY_BASIC_INFORMATION memory{};
    check(local && VirtualQuery(reinterpret_cast<void*>(local),&memory,sizeof(memory)),"resolve loader");
    wchar_t owner[MAX_PATH];check(GetModuleFileNameW(static_cast<HMODULE>(memory.AllocationBase),owner,MAX_PATH)!=0,"loader owner");
    const wchar_t* name=wcsrchr(owner,L'\\');uintptr_t base=module(pid,name?name+1:owner);
    check(base!=0,"remote loader owner");
    return base+reinterpret_cast<uintptr_t>(local)-reinterpret_cast<uintptr_t>(memory.AllocationBase);
}
int wmain(int argc,wchar_t** argv) {
#if defined(WF2_UHD) || defined(WF2_AUTO_TRIPLE)
    SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
#endif
    if(argc<3 || argc>4) {
        puts("Experimental Wreckfest2 module; available features depend on the DLL build.\n"
             "wf2-control.exe PID inspect | probe | status | visibility | triple | off | fov DEGREES\n"
             "No automatic game start, window changes, or display configuration.");return 2;
    }
    try {
#ifdef WF2_ROMU_MULTIVIEW
        // Offline compatibility report. This command never opens a process.
        if(argc==3 && !wcscmp(argv[1],L"check-build")){
            wf2::romu::Offsets detected;
            if(auto reason=wf2::romu::CheckFile(argv[2],detected)){
                printf("incompatible %s\n",reason);return 3;
            }
            const auto* a=detected.rva;
            printf("compatible frame=%x update=%x scene=%x layout=%x graphics=%x renderer=%x requested=%x size=%x\n",
                a[wf2::romu::Frame],a[wf2::romu::Update],a[wf2::romu::Scene],a[wf2::romu::Layout],
                a[wf2::romu::Graphics],a[wf2::romu::Renderer],a[wf2::romu::RequestedWidth],a[wf2::romu::RenderWidth]);
            return 0;
        }
#endif
        wchar_t* end=nullptr;unsigned long numeric=wcstoul(argv[1],&end,10);
        check(numeric && end && !*end,"invalid PID");DWORD pid=static_cast<DWORD>(numeric);
        bool probe=!wcscmp(argv[2],L"probe"),off=!wcscmp(argv[2],L"off"),status=!wcscmp(argv[2],L"status"),fov=!wcscmp(argv[2],L"fov");
        bool dump=!wcscmp(argv[2],L"dump"),resources=!wcscmp(argv[2],L"resource-test"),triple=!wcscmp(argv[2],L"triple");
        bool visibility=!wcscmp(argv[2],L"visibility");
        bool prepare=!wcscmp(argv[2],L"prepare");
        bool capture=!wcscmp(argv[2],L"capture");
        bool inspect=!wcscmp(argv[2],L"inspect");
#ifdef WF2_ROMU_MULTIVIEW
        const bool preflight=!wcscmp(argv[2],L"preflight");
        inspect=inspect||preflight;
#endif
        bool audit=!wcscmp(argv[2],L"submission-audit");
#ifdef WF2_NATIVE_RESIZE
        bool spanForTriple=!wcscmp(argv[2],L"start-triple");
#ifdef WF2_ROMU_MULTIVIEW
        const bool independent=spanForTriple||!wcscmp(argv[2],L"start-independent");
        spanForTriple=independent||!wcscmp(argv[2],L"start-shared");
#endif
        bool restoreAfterStop=!wcscmp(argv[2],L"stop-triple");
        unsigned resize=!wcscmp(argv[2],L"span")?1:!wcscmp(argv[2],L"restore-span")?2:!wcscmp(argv[2],L"span-half")?3:0;
#else
        bool spanForTriple=false,restoreAfterStop=false;
        unsigned resize=0;
#endif
        triple=triple||spanForTriple;
        off=off||restoreAfterStop;
        if(!(probe||off||status||fov||dump||resources||triple||visibility||prepare||capture||inspect||resize||audit) || ((fov||dump)?argc!=4:argc!=3))throw std::runtime_error("invalid command");
        FovConfig config;
        if(resources)config.reserved=0x52455354;
#ifdef WF2_ROMU_MULTIVIEW
        if(triple)config.reserved=independent?wf2::independentRequest:wf2::tripleRequest;
#else
        if(triple)config.reserved=0x54524950;
#endif
        if(prepare)config.reserved=0x50524550;
        if(fov){config.degrees=wcstof(argv[3],&end);config.enabled=1;
            if(!end || *end || !std::isfinite(config.degrees) || config.degrees<10 || config.degrees>150)
                throw std::runtime_error("FOV must be finite and between 10 and 150 degrees");}
        const DWORD access=inspect?PROCESS_QUERY_LIMITED_INFORMATION:
            PROCESS_QUERY_INFORMATION|PROCESS_CREATE_THREAD|PROCESS_VM_OPERATION|PROCESS_VM_WRITE|PROCESS_VM_READ;
        Handle process(OpenProcess(access,FALSE,pid));
        check(process.h!=nullptr,"open game process");
        wchar_t path[32768];DWORD length=32768;
        check(QueryFullProcessImageNameW(process.h,0,path,&length)!=0,"game path");
        const wchar_t* gameName=wcsrchr(path,L'\\');
        if(!gameName || _wcsicmp(gameName+1,L"Wreckfest2.exe"))throw std::runtime_error("not Wreckfest2.exe");
#ifdef WF2_ROMU_MULTIVIEW
        if(preflight || (!inspect && !off && !status)){
            wf2::romu::Offsets detected;
            if(auto reason=wf2::romu::CheckFile(path,detected)){
                printf("incompatible %s\n",reason);return 3;
            }
        }
#else
        if(!inspect && !supported(path))throw std::runtime_error("unsupported executable; nothing injected");
#endif
        // Serialize commands from current controllers. Keep the process handle
        // open across the snapshot and action so it cannot bind to a reused PID.
        CommandLock commandLock(inspect?nullptr:CreateMutexW(nullptr,FALSE,
            (L"Local\\WF2TripleCommand-"+std::to_wstring(pid)).c_str()));
        if(!inspect){
            check(commandLock.mutex.h!=nullptr,"create command lock");
            DWORD wait=WaitForSingleObject(commandLock.mutex.h,0);
            if(wait==WAIT_TIMEOUT){puts("busy");return 4;}
            check(wait==WAIT_OBJECT_0||wait==WAIT_ABANDONED,"acquire command lock");
            commandLock.acquired=true;
        }
        GetModuleFileNameW(nullptr,path,32768);wchar_t* sep=wcsrchr(path,L'\\');check(sep!=nullptr,"controller path");sep[1]=0;
        std::wstring dll=std::wstring(path)+WF2_DLL_NAME;
        LoadedModule loaded=inspectModules(pid,dll);
        if(loaded.count && !loaded.base){
            printf("%s %ls\n",loaded.count==1?"conflict":"multiple",loaded.name.c_str());
            return inspect?0:3;
        }
        const DWORD attributes=GetFileAttributesW(dll.c_str());
        if(attributes==INVALID_FILE_ATTRIBUTES || (attributes&FILE_ATTRIBUTE_DIRECTORY)){
            printf("missing %ls\n",WF2_DLL_NAME);
            return inspect?0:3;
        }
        uintptr_t remote=loaded.base;
        bool needsSpan=false;
#ifdef WF2_NATIVE_WINDOW
        if((inspect&&!remote)||triple||prepare){
            GameWindowSize size{pid};
            EnumWindows(ReadGameWindowSize,reinterpret_cast<LPARAM>(&size));
            bool aligned=wf2::NativeRenderSize(size.width,size.height);
#ifdef WF2_AUTO_TRIPLE
            // A 7680-wide window on a UHD desktop can itself be a valid QHD
            // size. Match the actual monitor group, including client origin.
            if(spanForTriple && size.window){
                RECT group{};
                if(!native_resize::Span(size.window,group)){
                    puts("monitor_layout");return 3;
                }
                aligned=native_resize::CoversGroup(size.window,size.width,size.height,group);
            }
#endif
            if(!aligned){
#ifdef WF2_NATIVE_RESIZE
                if(inspect && size.width>0 && size.height>0){
                    printf("can_span %ls\n",WF2_DLL_NAME);return 0;
                }
#endif
                if(spanForTriple && size.width>0 && size.height>0)needsSpan=true;
                else {
                printf("window_size %ldx%ld\n",size.width,size.height);
                return inspect?0:3;
                }
            }
        }
#endif
        if(inspect){printf("%s %ls\n",remote?"loaded":"ready",WF2_DLL_NAME);return 0;}
        if(!remote && (off||status||visibility||capture||audit)){puts("Module is not loaded.");return 0;}
        // DllMain has no side effects; map locally only to resolve our exported RVAs.
        HMODULE local=LoadLibraryExW(dll.c_str(),nullptr,LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR|LOAD_LIBRARY_SEARCH_SYSTEM32);
        check(local!=nullptr,"load local module");
        if(!remote) {
            invoke(process.h,remoteLoadLibrary(pid),const_cast<wchar_t*>(dll.c_str()),(dll.size()+1)*sizeof(wchar_t));
            remote=module(pid,WF2_DLL_NAME);check(remote!=0,"remote module load");
        }
        auto entry=[&](const char* name){auto p=GetProcAddress(local,name);check(p!=nullptr,"resolve export");return remote+reinterpret_cast<uintptr_t>(p)-reinterpret_cast<uintptr_t>(local);};
        if(needsSpan){
            unsigned action=1;
            DWORD result=invoke(process.h,entry("NativeResizeWindow"),&action,sizeof(action));
            if(result){
                printf("native_resize=%lu\n",result);
#if defined(WF2_UHD) || defined(WF2_AUTO_TRIPLE)
                // A failed resize may already have saved the previous game window.
                // Do not race a request that is still in flight.
                if(result!=ERROR_TIMEOUT && result!=ERROR_BUSY && result!=ERROR_BAD_CONFIGURATION &&
                   result!=ERROR_NOT_SUPPORTED){
                    action=2;
                    DWORD restored=invoke(process.h,entry("NativeResizeWindow"),&action,sizeof(action));
                    if(restored && restored!=ERROR_NOT_SUPPORTED)printf("native_restore=%lu\n",restored);
                }
#endif
                FreeLibrary(local);
                return 3;
            }
        }
        if(resize){
            DWORD result=invoke(process.h,entry("NativeResizeWindow"),&resize,sizeof(resize));
            FreeLibrary(local);
            printf("native_resize=%lu\n",result);
            return result?1:0;
        }
        if(audit){
            wf2::SubmissionAudit submission;
            check(invoke(process.h,entry("GetNativeSubmissionAudit"),&submission,sizeof(submission),true)==0,"submission audit");
            printf("consumer=%llx queue=%llx order=%llu expected=%llx producers=%u\n",submission.consumer,
                   submission.consumerQueue,submission.consumerOrder,submission.expectedQueue,submission.count);
            printf("insert_batch=%u consumer_index=%u not_queued=0x%08x queue_mismatch=%u\n",
                   submission.insertionBatch,submission.consumerIndex,submission.notQueued,submission.queueMismatch);
            printf("stock_forward_replaced=%llu\n",submission.replacedForward);
            printf("scene_generations=%llu\n",submission.sceneGenerations);
            printf("stock_ao_skipped=%llu\n",submission.skippedStockAmbientOcclusion);
            printf("projected_car_markers=%llu\n",submission.projectedCarMarkers);
            for(unsigned i=0;i<submission.count;i++){
                const auto& p=submission.producers[i];
                printf("producer=%llx queue=%llx order=%llu already=%llu type=%u\n",
                       p.list,p.submitQueue,p.submitOrder,p.fenceAtConsumer,p.type);
            }
            FreeLibrary(local);
            return 0;
        }
        if(capture){check(invoke(process.h,entry("CaptureTripleOutput"),&config,sizeof(config))==0,"request capture");FreeLibrary(local);puts("Capture requested beside the module as triple-capture-TICK-EYE.bmp.");return 0;}
        if(visibility){
            unsigned long long stats[4]{};
            check(invoke(process.h,entry("GetVisibilitySnapshot"),stats,sizeof(stats),true)==0,"visibility status");
            printf("visibility_jobs=%llu geometry_queries=%llu added_objects=%llu fallbacks=%llu\n",stats[0],stats[1],stats[2],stats[3]);
            FreeLibrary(local);return 0;
        }
        if(dump){
            RenderSnapshot snapshot;
            DWORD result=invoke(process.h,entry("GetRenderSnapshot"),&snapshot,sizeof(snapshot),true);
            if(result)throw std::runtime_error("snapshot returned "+std::to_string(result));
            Handle file(CreateFileW(argv[3],GENERIC_WRITE,0,nullptr,CREATE_NEW,FILE_ATTRIBUTE_NORMAL,nullptr));
            check(file.h!=INVALID_HANDLE_VALUE,"create snapshot file");DWORD written=0;
            check(WriteFile(file.h,&snapshot,sizeof(snapshot),&written,nullptr) && written==sizeof(snapshot),"write snapshot");
            printf("Saved %zu bytes; depth=%llu forward=%llu read masks=%u,%u\n",sizeof(snapshot),snapshot.stages[0].calls,snapshot.stages[1].calls,snapshot.stages[0].readMask,snapshot.stages[1].readMask);
            FreeLibrary(local);return 0;
        }
        ProbeStatus state;
        check(invoke(process.h,entry("FovStatus"),&state,sizeof(state),true)==0,"status call");
#ifdef WF2_ROMU_MULTIVIEW
        if(status){
            wf2::RomuMetrics metrics{};
            check(invoke(process.h,entry("GetRomuMetrics"),&metrics,sizeof(metrics),true)==0,"native frame statistics");
            printf("markers_left=%llu markers_center=%llu markers_right=%llu\n",
                metrics.markers[0],metrics.markers[1],metrics.markers[2]);
            printf("packed_frames=%llu packed_visible_peak=%llu\n",metrics.packed,metrics.packedPeak);
            printf("foliage_frames=%llu incomplete=%llu\n",metrics.foliage,metrics.foliageIncomplete);
            printf("terrain_triples=%llu\n",metrics.terrain);
            printf("particles=%llu/%llu/%llu frames=%llu peak=%llu limited=%llu rejected=%llu\n",
                metrics.particles[0],metrics.particles[1],metrics.particles[2],metrics.particleFrames,
                metrics.peakParticles,metrics.limited,metrics.rejected);
            printf("layout=%u groups=%u rebuilds=%llu fallbacks=%llu rotation_updates=%llu over_16_67ms=%llu max_scene_gap_ms=%.3f\n",
                metrics.layout,metrics.groups,metrics.rebuilds,metrics.fallbacks,metrics.cameraUpdates,
                metrics.slowFrames,metrics.frequency?1000.0*metrics.worstTicks/metrics.frequency:0.0);
            if(metrics.intervals && metrics.frequency){
                const double ms=1000.0/metrics.frequency;
                printf("cpu_intervals=%llu scene_total_ms=%.3f outside_total_ms=%.3f scene_peak_ms=%.3f outside_peak_ms=%.3f\n",
                    metrics.intervals,metrics.sceneTicks*ms,metrics.outsideTicks*ms,
                    metrics.peakSceneTicks*ms,metrics.peakOutsideTicks*ms);
            }
        }
#endif
        if(state.error && GetProcAddress(local,"GetResourceFault")){
            wf2::ResourceFault fault;
            if(invoke(process.h,entry("GetResourceFault"),&fault,sizeof(fault),true)==0)
                printf("resource_fault stage=%u code=0x%08X instruction=0x%llX gameRVA=0x%llX access=%u address=0x%llX texture=%ux%u mips=%u format=%u flags=0x%X\n",
                    fault.stage,fault.code,fault.instruction,fault.instruction-fault.imageBase,fault.operation,fault.address,fault.width,fault.height,fault.mips,fault.format,fault.flags);
        }
        if(triple && state.installed && state.enabled==9)
            throw std::runtime_error("Previous initialization/render failed: "+std::to_string(state.error)+". Stop the module before retrying; start was not repeated.");
        if(triple && state.installed && ((state.enabled>=1 && state.enabled<=5)||state.enabled==8)){
            printf("Triple is already active; state=%u error=%u. Start was not repeated.\n",state.enabled,state.error);
            FreeLibrary(local);return state.error?1:0;
        }
        DWORD result=0;
        if(off)result=invoke(process.h,entry("FovStop"),&config,sizeof(config));
        else if(!status)result=invoke(process.h,entry(state.installed?"FovConfigure":"FovStart"),&config,sizeof(config));
#ifdef WF2_ROMU_MULTIVIEW
        if(result && needsSpan){
            unsigned action=2;
            const DWORD restore=invoke(process.h,entry("NativeResizeWindow"),&action,sizeof(action));
            if(restore)printf("native_restore=%lu\n",restore);
        }
        if(result==ERROR_REVISION_MISMATCH && !off){
            puts("incompatible memory");
            FreeLibrary(local);
            return 3;
        }
#endif
        if(result)throw std::runtime_error("module returned error "+std::to_string(result));
        if(restoreAfterStop){
            unsigned action=2;
            DWORD restore=invoke(process.h,entry("NativeResizeWindow"),&action,sizeof(action));
            if(restore!=ERROR_SUCCESS && restore!=ERROR_NOT_SUPPORTED){
                printf("native_restore=%lu\n",restore);
                FreeLibrary(local);
                return 3;
            }
        }
        if(!status)check(invoke(process.h,entry("FovStatus"),&state,sizeof(state),true)==0,"status call");
        printf("installed=%u enabled=%u calls=%llu overrides=%llu error=%u\nrequested=%.3f observed=%.3f aspect=%.4f near=%.5f far=%.2f\ncamera=0x%llx callerRVA=0x%llx\n",
            state.installed,state.enabled,state.calls,state.overrides,state.error,state.requested,state.observed,state.aspect,state.nearPlane,state.farPlane,state.camera,state.caller);
        FreeLibrary(local);return 0;
    }catch(const std::exception& e){fprintf(stderr,"ERROR: %s\n",e.what());return 1;}
}
