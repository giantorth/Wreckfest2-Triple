#include <windows.h>
#include <atomic>
#include <array>
#include <cmath>
#include <cstring>
#include <intrin.h>
#include "MinHook.h"
#include "camera_settings.h"
#include "camera_pose.h"
#include "protocol.h"
#include "romu_metrics.h"

using NativeFrame = void(__fastcall*)(void*,void*,bool);
static SRWLOCK management=SRWLOCK_INIT;
static std::atomic<unsigned> installed{0};
static bool Read(const void* ptr,void* out,size_t size){
    SIZE_T got=0;
    return ptr && ReadProcessMemory(GetCurrentProcess(),ptr,out,size,&got) && got==size;
}
static void RenderNativeMultiviewFrame(NativeFrame original,void* renderer,void* frame,bool option);
#include "native_window_resize.inc"

namespace {
static const auto& kUpdate=native_resize::verified.rva[wf2::romu::Update];
static const auto& kUpdateReturn=native_resize::verified.updateReturn;
static const auto& kScene=native_resize::verified.rva[wf2::romu::Scene];
static const auto& kSceneReturn=native_resize::verified.sceneReturn;
static const auto& kLayout=native_resize::verified.rva[wf2::romu::Layout];
static const auto& kDestination=native_resize::verified.rva[wf2::romu::Destination];
static const auto& kDestinationReturn=native_resize::verified.destinationReturn;
static const auto& kProject=native_resize::verified.rva[wf2::romu::Project];
static const auto& kMarkerReturn=native_resize::verified.markerReturn;
static const auto& kParticleStage=native_resize::verified.rva[wf2::romu::ParticleStage];
static const auto& kFinish=native_resize::verified.rva[wf2::romu::ParticleFinish];
static const auto& kMap=native_resize::verified.rva[wf2::romu::MapInstances];
static const auto& kEffects=native_resize::verified.rva[wf2::romu::Effects];
static const auto& kFoliageCount=native_resize::verified.rva[wf2::romu::FoliageCount];
static const auto& kFoliageViews=native_resize::verified.rva[wf2::romu::FoliageViews];
static const auto& kFoliageGenerate=native_resize::verified.rva[wf2::romu::FoliageGenerate];
static const auto& kTerrainView=native_resize::verified.rva[wf2::romu::TerrainView];
static const auto& kTerrainUpdate=native_resize::verified.rva[wf2::romu::TerrainUpdate];
static const auto& kTerrainSelect=native_resize::verified.rva[wf2::romu::TerrainSelect];
// In 27407152 both modes use the same three horizontal viewports. Only
// mode 1 runs the engine's common shadow cascade setup for adjacent cameras.
constexpr unsigned kSharedTriple=1, kIndependentTriple=4;
constexpr size_t kViews=0x10, kViewStride=0x38, kViewCount=0xf0;
constexpr size_t kGroupShared=0xf8, kGroupResource=0x100, kGroupStride=0x10;
constexpr size_t kRenderGroups=0x138, kAllocatedGroups=0x13c;
constexpr size_t kLayoutRequested=0x144, kLayoutCurrent=0x148;
constexpr size_t kCameraWorld=0x10, kCameraFov=0x88, kCameraAspect=0x8c, kCameraInverse=0xa0;
// Lens shift in half image sizes. The scene applies it to each camera's
// frustum before culling and projection. Temporal jitter is stored elsewhere.
constexpr size_t kCameraShift=0x54;
constexpr size_t kCameraOrtho=0x2ec, kCameraBytes=0x310;
// Output proportions are fixed for the duration of a session, independent
// of the internal DLSS render resolution and the placement of the HUD.
constexpr float kEyeAspect=16.f/9.f;
constexpr size_t kDrawingEye=0x3f8, kPostProcessor=0x420;

struct Viewport { unsigned x,y,width,height; };
// Engine viewport, not D3D12_VIEWPORT. The compositor converts XYWH to
// floats for the viewport and uses the same integers for the scissor.
struct OutputRect { Viewport pixels; float minDepth,maxDepth; };
static_assert(sizeof(OutputRect)==24);
using DestinationFn=void(__fastcall*)(void*,void*,const OutputRect*);
static DestinationFn originalDestination;
struct ParticleBatch {
    unsigned count,ranges;
    const void* world;
    unsigned first,length;
};
static_assert(sizeof(ParticleBatch)==24);
struct OutputScope {
    void* renderer; unsigned mask;
    void* particles=nullptr; bool staging=false;
    void* foliage=nullptr;
    unsigned generated=0;
    void* terrain=nullptr;
};
static thread_local OutputScope* outputScope;
struct View {
    void* camera;
    unsigned index,group;
    Viewport viewport;
    unsigned char frameData[0x18];
};
static_assert(sizeof(View)==kViewStride);
struct alignas(16) Camera { std::array<unsigned char,kCameraBytes> bytes; };
using Scene=void(__fastcall*)(void*,void*,bool);
using Update=void(__fastcall*)(void*);
using Layout=unsigned(__fastcall*)(unsigned,unsigned,unsigned,Viewport*);
static Scene originalScene;
static Update originalUpdate;
static Viewport outputs[4];
static std::atomic<unsigned> layoutMode{kSharedTriple};
static std::atomic<unsigned long long> rebuilds{0}, fallbacks{0}, cameraUpdates{0};
static std::atomic<unsigned long long> slowFrames{0},worstTicks{0};
static std::atomic<unsigned long long> intervals{0},sceneTicks{0},outsideTicks{0};
static std::atomic<unsigned long long> peakSceneTicks{0},peakOutsideTicks{0};
static long long frequency;
static long long lastSceneTick,lastSceneEnd;
static std::atomic<float> lastFov{0};
static std::atomic<bool> requested{false};
static std::atomic<unsigned> state{0}, errorCode{0}, viewsDrawn{0};
static std::atomic<unsigned long long> frames{0};
static CameraSettingsChannel settings;
static HANDLE stopped;
static thread_local void* layoutScope;
static void* layoutOwner;
static void* groupResource;
static Camera cameras[3];
static unsigned Groups(unsigned mode){return mode==kSharedTriple?1u:3u;}

template<class T> T& Field(void* object,size_t offset){
    return *reinterpret_cast<T*>(static_cast<unsigned char*>(object)+offset);
}

static void Status(unsigned value,unsigned error=0,float fov=0){
    if(value!=5)lastSceneTick=0;
    lastFov.store(fov,std::memory_order_relaxed);
    state.store(value,std::memory_order_release);
    errorCode.store(error,std::memory_order_release);
    settings.Status(fov,value,error,frames.load(std::memory_order_relaxed));
}

// Only publish a complete set after checking the engine's returned rectangles.
// The render hooks see it after installed.store and never re-enumerate screens.
static bool PrepareLayout(Layout layout,unsigned mode,unsigned width,unsigned height){
    if(!wf2::TripleOutput(width,height))return false;
    Viewport proposed[4]{};
    if(layout(mode,width,height,proposed)!=3)return false;
    for(unsigned eye=0;eye<3;++eye){
        const auto& v=proposed[eye];
        if(v.x!=eye*(width/3) || v.y || v.width!=width/3 || v.height!=height)return false;
    }
    memcpy(outputs,proposed,sizeof(outputs));
    return true;
}
static bool MatchesOutput(unsigned width,unsigned height){
    return width==3*outputs[0].width && height==outputs[0].height && height!=0;
}

static bool Ready(void* renderer,unsigned mode){
    if(Field<unsigned>(renderer,kAllocatedGroups)!=Groups(mode))return false;
    for(unsigned i=0;i<Groups(mode);++i)
        if(!Field<void*>(renderer,kGroupResource+i*kGroupStride))return false;
    return true;
}

// The shipping post path calls Destination(nullptr,nullptr) for EVERY
// camera. Without this rect each final pass fills the entire swapchain.
static void OutputForEye(void* post,void* target,const OutputRect* rect,OutputScope* scope){
    if(scope && !target && !rect && post && post==Field<void*>(scope->renderer,kPostProcessor)){
        const unsigned eye=Field<unsigned>(scope->renderer,kDrawingEye);
        if(eye<3){
            const OutputRect region{outputs[eye],0.f,1.f};
            originalDestination(post,nullptr,&region); // copies all 24 bytes synchronously
            scope->mask|=1u<<eye;
            return;
        }
    }
    originalDestination(post,target,rect);
}
static void __fastcall OnDestination(void* post,void* target,const OutputRect* rect){
    OutputForEye(post,target,rect,_ReturnAddress()==native_resize::image+kDestinationReturn ? outputScope : nullptr);
}

// The terrain virtual texture is updated only on eye zero. Preserve the
// native once-per-frame cache update and optional secondary (mode 2) view.
// The stock primary selection resets residency, mode 1 only adds tiles.
using TerrainViewFn=void(__fastcall*)(void*,void*,const Camera*,float,const void*);
using TerrainSelectFn=void(__fastcall*)(void*,void*,const Camera*,const float*,float,unsigned,unsigned);
static TerrainViewFn originalTerrainView;
static TerrainSelectFn originalTerrainSelect;
static std::atomic<unsigned long long> terrainFrames{0};
static void __fastcall OnTerrainView(void* owner,void* context,const Camera* view,float speed,const void* extra){
    auto* scope=outputScope;
    if(!scope || !owner || scope->terrain || view!=&cameras[0] ||
       _ReturnAddress()!=native_resize::image+kScene+wf2::romu::TerrainViewReturnOffset){
        originalTerrainView(owner,context,view,speed,extra);
        return;
    }
    scope->terrain=owner;
    __try {originalTerrainView(owner,context,&cameras[1],speed,extra);}
    __finally {scope->terrain=nullptr;}
}
static void SelectTerrain(void* owner,void* context,const Camera* view,const float* origin,float speed,
                          unsigned mode,unsigned flags,OutputScope* scope){
    originalTerrainSelect(owner,context,view,origin,speed,mode,flags);
    if(!scope || !owner || scope->terrain!=owner || mode || flags || !origin ||
       reinterpret_cast<const unsigned char*>(view)!=static_cast<unsigned char*>(owner)+0x60)return;
    // All three eyes share one origin, so the distance sort is consistent.
    // Leave the game's tile counts, upload budget and mip distances intact.
    for(unsigned eye:{0u,2u})originalTerrainSelect(owner,context,&cameras[eye],origin,speed,1,0);
    terrainFrames.fetch_add(1,std::memory_order_relaxed);
}
static void __fastcall OnTerrainSelect(void* owner,void* context,const Camera* view,const float* origin,
                                      float speed,unsigned mode,unsigned flags){
    SelectTerrain(owner,context,view,origin,speed,mode,flags,
        _ReturnAddress()==native_resize::image+kTerrainUpdate+wf2::romu::TerrainSelectReturnOffset ? outputScope : nullptr);
}

// The scene sends the complete camera array but forces the procedural
// foliage grid down to one frustum. The native allocator supports four.
// Only widen inside the verified scene, and give the grid back to the
// single-player renderer before leaving it. The game owns all buffers.
using FoliageCountFn=void(__fastcall*)(void*,unsigned);
using FoliageViewsFn=void(__fastcall*)(void*,void*,void* const*,unsigned);
using FoliageGenerateFn=void(__fastcall*)(void*,void*,unsigned,bool);
static FoliageViewsFn originalFoliageViews;
static FoliageGenerateFn originalFoliageGenerate;
static std::atomic<unsigned long long> foliageFrames{0},foliageIncomplete{0};
static bool BindFoliage(OutputScope* scope,void* owner,void* const* eyes,unsigned count){
    if(!scope || !owner || scope->foliage || count!=3 || !eyes ||
       eyes[0]!=&cameras[0] || eyes[1]!=&cameras[1] || eyes[2]!=&cameras[2] ||
       Field<unsigned>(owner,0x58)!=1 || !Field<unsigned char>(owner,0x54) ||
       !Field<unsigned char>(owner,0x55))return false;
    scope->foliage=owner;
    return true;
}
static void __fastcall OnFoliageViews(void* owner,void* ctx,void* const* eyes,unsigned count){
    if(_ReturnAddress()==native_resize::image+kScene+wf2::romu::FoliageViewsReturnOffset &&
       BindFoliage(outputScope,owner,eyes,count))
        reinterpret_cast<FoliageCountFn>(native_resize::image+kFoliageCount)(owner,3);
    originalFoliageViews(owner,ctx,eyes,count);
}
static unsigned FoliageMask(OutputScope* scope,void* owner,unsigned mask,unsigned eye,bool later,bool shared){
    if(!scope || !owner || scope->foliage!=owner || mask!=1 || eye>=3 || later!=(eye!=0))return mask;
    const unsigned selected=shared ? 7u : (1u<<eye);
    scope->generated|=selected;
    return selected;
}
static void __fastcall OnFoliageGenerate(void* owner,void* ctx,unsigned mask,bool later){
    auto* scope=outputScope;
    if(scope && _ReturnAddress()==native_resize::image+kScene+wf2::romu::FoliageGenerateReturnOffset){
        mask=FoliageMask(scope,owner,mask,Field<unsigned>(scope->renderer,kDrawingEye),later,
            Field<unsigned char>(scope->renderer,kGroupShared)!=0);
    }
    originalFoliageGenerate(owner,ctx,mask,later);
}

// One local player produces a single immutable world-space simulation list.
// The native worker builds billboard instances for each view from its own
// descriptor. The constructor allocated 8192 x 32 bytes total on this build.
constexpr size_t kBatchBase=0x2700,kBatchStep=0x830,kInstanceStride=0x4898;
constexpr unsigned kParticleCapacity=8192,kEyeCapacity=kParticleCapacity/3;
using ParticleFn=void(__fastcall*)(void*,void*,unsigned,void* const*,float,unsigned);
static ParticleFn originalParticles;
using FinishFn=void(__fastcall*)(void*,void*);
using MapFn=void*(__fastcall*)(void*,void*);
static FinishFn originalFinish;
struct Instance { unsigned char data[32]; };
struct InstanceRanges { unsigned base[4],count[4]; };
static_assert(sizeof(Instance)==32 && sizeof(InstanceRanges)==32);
// Only the render thread submits ParticleStage. Its workers write disjoint
// spans and join before ParticleFinish. No per-frame heap or GPU allocation.
alignas(256) static Instance staging[3][kParticleCapacity];
static std::atomic<unsigned long long> packedFrames{0},visiblePeak{0};
static std::atomic<unsigned long long> particleFrames{0},particleRejected{0},particleLimit{0},particlePeak{0};
static std::atomic<unsigned long long> particleCounts[3]{};

static InstanceRanges& Ranges(void* a,unsigned eye,unsigned slot){
    return Field<InstanceRanges>(a,0xd0+eye*0x190+slot*32);
}
static bool PackInstances(void* a,unsigned slot,Instance* mapped){
    unsigned total=0;
    for(unsigned eye=0;eye<3;++eye){
        const auto& r=Ranges(a,eye,slot);
        unsigned perEye=0;
        for(unsigned j=0;j<4;++j){
            if(!r.count[j])continue;
            if(r.count[j]>kParticleCapacity || r.base[j]>kParticleCapacity-r.count[j])return false;
            perEye+=r.count[j];
        }
        if(perEye>kParticleCapacity)return false;
        total+=perEye;
    }
    if(total>visiblePeak.load(std::memory_order_relaxed))visiblePeak.store(total,std::memory_order_relaxed);
    if(total>kParticleCapacity)particleLimit.fetch_add(1,std::memory_order_relaxed);
    // At seams a particle may be visible twice. Distribute the physical
    // capacity proportionally only if the *visible* instances exceed it.
    unsigned cursor=0,seen=0;
    for(unsigned eye=0;eye<3;++eye){
        auto& r=Ranges(a,eye,slot);
        for(int j=3;j>=0;--j){
            seen+=r.count[j];
            const unsigned end=total>kParticleCapacity ? seen*kParticleCapacity/total : seen;
            const unsigned n=end-cursor;
            if(n)memcpy(mapped+cursor,staging[eye]+r.base[j],n*sizeof(Instance));
            r.base[j]=cursor;
            r.count[j]=n;
            cursor=end;
        }
    }
    Field<unsigned>(a,kInstanceStride)=0; // now bases are absolute, not per-eye
    packedFrames.fetch_add(1,std::memory_order_relaxed);
    return true;
}

static void __fastcall OnFinish(void* a,void* context){
    auto* scope=outputScope;
    if(scope && scope->staging && a==scope->particles &&
       _ReturnAddress()==native_resize::image+kParticleStage+wf2::romu::ParticleFinishReturnOffset){
        // Stock setup skips its map when the CPU destination is provided.
        // Map the real rotating upload buffer exactly once after the join.
        auto& data=Field<void*>(a,0x59b0);
        const auto slot=Field<unsigned>(a,0x59b8);
        data=reinterpret_cast<MapFn>(native_resize::image+kMap)(Field<void*>(a,0x59a0),context);
        if(!data || slot>=3 || !PackInstances(a,slot,static_cast<Instance*>(data))){
            particleRejected.fetch_add(1,std::memory_order_relaxed);
            if(slot<3)for(unsigned i=0;i<3;i++)Ranges(a,i,slot)={};
        }
    }
    originalFinish(a,context);
}

static bool BindParticles(void* system,OutputScope& scope,ParticleBatch (&saved)[3]){
    if(scope.particles || !system || !Field<unsigned char>(system,0x28) ||
       Field<unsigned>(system,0x48)!=1)return false;
    auto* a=Field<void*>(system,0x10);
    if(!a || Field<unsigned>(a,0x4890)!=kParticleCapacity ||
       Field<unsigned>(a,kInstanceStride)!=kParticleCapacity || !Field<void*>(a,0x59a0) ||
       Field<void*>(a,0x59b0) || Field<unsigned>(a,0x59b8)>=3)return false;
    for(unsigned i=0;i<3;i++)saved[i]=Field<ParticleBatch>(a,kBatchBase+i*kBatchStep);
    ParticleBatch batch=saved[0];
    if(saved[1].ranges || saved[2].ranges || !batch.count || batch.count>kParticleCapacity ||
       batch.ranges!=1 || !batch.world || batch.world!=Field<void*>(a,0x47c0) ||
       batch.first || batch.length!=batch.count)return false;
    if(batch.count>particlePeak.load(std::memory_order_relaxed))particlePeak.store(batch.count,std::memory_order_relaxed);
    scope.particles=a;
    scope.staging=batch.count>kEyeCapacity;
    if(scope.staging)Field<void*>(a,0x59b0)=staging;
    else Field<unsigned>(a,kInstanceStride)=kEyeCapacity;
    for(unsigned i=0;i<3;++i)Field<ParticleBatch>(a,kBatchBase+i*kBatchStep)=batch;
    return true;
}

static void __fastcall OnParticles(void* system,void* context,unsigned count,void* const* eyes,float nearZ,unsigned flags){
    auto* scope=outputScope;
    if(!scope || _ReturnAddress()!=native_resize::image+native_resize::verified.particleReturn ||
       count!=3 || !eyes || eyes[0]!=&cameras[0] || eyes[1]!=&cameras[1] || eyes[2]!=&cameras[2] ||
       !system || system!=Field<void*>(native_resize::image,kEffects)){
        originalParticles(system,context,count,eyes,nearZ,flags);
        return;
    }
    ParticleBatch saved[3];
    if(!BindParticles(system,*scope,saved)){
        auto* a=Field<void*>(system,0x10);
        if(a && Field<unsigned>(a,kBatchBase))particleRejected.fetch_add(1,std::memory_order_relaxed);
        originalParticles(system,context,count,eyes,nearZ,flags);
        return;
    }
    void* a=scope->particles;
    const unsigned slot=Field<unsigned>(a,0x59b8);
    __try {
        // ParticleStage waits for all its culling jobs before returning.
        originalParticles(system,context,count,eyes,nearZ,flags);
        for(unsigned i=0;i<3;++i){
            const auto* amounts=Ranges(a,i,slot).count;
            particleCounts[i].fetch_add(amounts[0]+amounts[1]+amounts[2]+amounts[3],std::memory_order_relaxed);
        }
        particleFrames.fetch_add(1,std::memory_order_relaxed);
    }
    __finally {
        if(scope->staging && Field<void*>(a,0x59b0)==staging){
            Field<void*>(a,0x59b0)=nullptr;
            for(unsigned i=0;i<3;i++)Ranges(a,i,slot)={};
            particleRejected.fetch_add(1,std::memory_order_relaxed);
        }
        for(unsigned i=0;i<3;++i)Field<ParticleBatch>(a,kBatchBase+i*kBatchStep)=saved[i];
    }
}

// d9840 runs before stock view initialization on normal frames. It compares
// the layout-dependent AA/post settings with those used for allocation, and
// may rebuild immediately (d9a16), without setting the outer resize flags.
static void UpdateResources(void* renderer){
    auto& pending=Field<unsigned>(renderer,kLayoutRequested);
    auto& current=Field<unsigned>(renderer,kLayoutCurrent);
    const unsigned mode=layoutMode.load(std::memory_order_relaxed);
    pending=current=mode;
    __try { originalUpdate(renderer); }
    __finally {
        // d8f40 will write a zero request and d5e97 compares it to current.
        pending=current=0;
    }
    const auto resource=Field<void*>(renderer,kGroupResource);
    if(resource!=groupResource && Ready(renderer,mode)){
        groupResource=resource;
        rebuilds.fetch_add(1,std::memory_order_relaxed);
        lastSceneTick=0;
    }
}

static void __fastcall OnUpdate(void* renderer){
    if(layoutScope==renderer && _ReturnAddress()==native_resize::image+kUpdateReturn){
        UpdateResources(renderer);
    }else{
        originalUpdate(renderer);
    }
}

static bool PrepareViews(void* renderer,unsigned mode,View (&views)[3]){
    const auto& stock=Field<View>(renderer,kViews);
    if(Field<unsigned>(renderer,kViewCount)!=1 || Field<unsigned>(renderer,kRenderGroups)!=1 ||
       !Ready(renderer,mode) || !stock.camera || stock.viewport.x ||
       stock.viewport.y || !MatchesOutput(stock.viewport.width,stock.viewport.height))return false;
    for(unsigned eye=0;eye<3;++eye){
        views[eye]=stock;
        views[eye].camera=&cameras[eye];
        views[eye].index=eye;
        views[eye].group=mode==kSharedTriple?0:eye;
        views[eye].viewport=outputs[eye];
    }
    return true;
}

// The source belongs to the current render thread. Keep the fault guard
// local to this one copy in case a scene teardown invalidates the pointer.
static bool SnapshotCamera(const void* source,Camera& destination){
    if(!source)return false;
    __try { memcpy(&destination,source,sizeof(Camera)); }
    __except(GetExceptionCode()==EXCEPTION_ACCESS_VIOLATION || GetExceptionCode()==EXCEPTION_IN_PAGE_ERROR
             ? EXCEPTION_EXECUTE_HANDLER : EXCEPTION_CONTINUE_SEARCH){return false;}
    return true;
}

struct CameraRotations {
    float pitch=0,fov=0;
    bool screens=false;
    float sideFov=0,sideYaw=0,sideShift=0;
    unsigned revision=0;
    float eyeFov[3]{},shift[3]{};
    DirectX::XMFLOAT4X4 local[3];
    void Refresh(const CameraAdjustments& pose,float radians,float aspect){
        if(pitch==pose.pitch && fov==radians && screens==pose.screens &&
           (!screens || (sideFov==pose.sideFov && sideYaw==pose.sideYaw && sideShift==pose.sideShift)))return;
        using namespace DirectX;
        pitch=pose.pitch;
        fov=radians;
        screens=pose.screens;
        sideFov=pose.sideFov;sideYaw=pose.sideYaw;sideShift=pose.sideShift;
        ++revision;
        // Without a layout, equal lenses meet at the seams. With one, each
        // camera faces its screen squarely and the shift aims it at the image.
        const float yaw=screens?XMConvertToRadians(sideYaw):2.f*std::atan(std::tan(fov*.5f)*aspect);
        eyeFov[0]=eyeFov[2]=screens?XMConvertToRadians(sideFov):fov;
        eyeFov[1]=fov;
        // The engine moves the frustum centre by minus the shift.
        shift[0]=screens?sideShift:0.f;
        shift[1]=0;
        shift[2]=-shift[0];
        const auto tilt=XMMatrixRotationX(-XMConvertToRadians(pitch));
        XMStoreFloat4x4(&local[0],XMMatrixRotationY(-yaw)*tilt);
        XMStoreFloat4x4(&local[1],tilt);
        XMStoreFloat4x4(&local[2],XMMatrixRotationY(yaw)*tilt);
        cameraUpdates.fetch_add(1,std::memory_order_relaxed);
    }
};
static CameraRotations rotations;

// HUD data is produced separately from scene submission. Share only the
// lens and local transforms, never last frame's vehicle pose or camera pointers.
struct MarkerLens {
    float height,fov[3],shift[3];
    DirectX::XMFLOAT4X4 local[3];
};
static SRWLOCK lensLock=SRWLOCK_INIT;
static MarkerLens markerLens{};
static std::atomic<unsigned long long> markerCounts[3]{};
using ProjectFn=float*(__fastcall*)(void*,float*,const float*);
static ProjectFn originalProject;

static void PublishLens(float height){
    // rotations is written only on the rendering thread.
    static unsigned revision=0;
    if(markerLens.height==height && revision==rotations.revision)return;
    revision=rotations.revision;
    AcquireSRWLockExclusive(&lensLock);
    markerLens.height=height;
    memcpy(markerLens.fov,rotations.eyeFov,sizeof(markerLens.fov));
    memcpy(markerLens.shift,rotations.shift,sizeof(markerLens.shift));
    memcpy(markerLens.local,rotations.local,sizeof(markerLens.local));
    ReleaseSRWLockExclusive(&lensLock);
}

static float* ProjectMarker(void* stock,float* out,const float* point){
    using namespace DirectX;
    Camera copy;
    if(!out || !point || !SnapshotCamera(stock,copy) || copy.bytes[kCameraOrtho])
        return originalProject(stock,out,point);
    const auto width=Field<float>(&copy,0x2f0),height=Field<float>(&copy,0x2f4);
    if(!(width>0 && height>0 && width<=16384 && height<=16384))
        return originalProject(stock,out,point);
    AcquireSRWLockShared(&lensLock);
    const auto lens=markerLens;
    ReleaseSRWLockShared(&lensLock);
    if(!lens.fov[1])return originalProject(stock,out,point);
    auto& world=Field<XMFLOAT4X4>(&copy,kCameraWorld);
    auto origin=XMLoadFloat4x4(&world);
    origin.r[3]=XMVectorSetW(XMVectorMultiplyAdd(origin.r[1],XMVectorReplicate(lens.height),origin.r[3]),1);
    Field<float>(&copy,kCameraAspect)=kEyeAspect;
    const float stockShift=Field<float>(&copy,kCameraShift);
    Field<float>(&copy,0x2f8)=0; // the HUD lens override would bypass the actual render FOV
    // Use the unmodified game's depth and pixel convention. Check the
    // center first and accept the first in-frustum anchor only.
    for(unsigned eye:{1u,0u,2u}){
        XMStoreFloat4x4(&world,XMLoadFloat4x4(&lens.local[eye])*origin);
        Field<float>(&copy,kCameraFov)=lens.fov[eye];
        Field<float>(&copy,kCameraShift)=stockShift+lens.shift[eye];
        float p[3]{};
        originalProject(&copy,p,point);
        if(!(p[0]>=0 && p[0]<=width && p[1]>=0 && p[1]<=height && p[2]>0 && p[2]<=1))continue;
        out[0]=(p[0]+eye*width)/3.f;
        out[1]=p[1];
        out[2]=p[2];
        markerCounts[eye].fetch_add(1,std::memory_order_relaxed);
        return out;
    }
    out[0]=-1;out[1]=out[2]=0;
    return out;
}

static float* __fastcall OnProject(void* stock,float* out,const float* point){
    if(_ReturnAddress()!=native_resize::image+kMarkerReturn || state.load(std::memory_order_acquire)!=5 ||
       !requested.load(std::memory_order_acquire))
        return originalProject(stock,out,point);
    return ProjectMarker(stock,out,point);
}

static bool MakeCameras(const void* source,float& fov){
    if(!SnapshotCamera(source,cameras[0]) || cameras[0].bytes[kCameraOrtho])return false;
    using namespace DirectX;
    XMFLOAT4X4 world;
    memcpy(&world,cameras[0].bytes.data()+kCameraWorld,sizeof(world));
    memcpy(&fov,cameras[0].bytes.data()+kCameraFov,sizeof(fov));
    if(!std::isfinite(fov)||fov<.1f||fov>2.5f||std::abs(world._44-1)>.001f)return false;
    const auto input=XMLoadFloat4x4(&world);
    for(const auto& row:input.r)if(XMVector4IsNaN(row)||XMVector4IsInfinite(row))return false;
    auto pose=settings.Read();
    if(pose.overrideFov)fov=XMConvertToRadians(pose.fov);
    constexpr float aspect=kEyeAspect;
    rotations.Refresh(pose,fov,aspect);
    PublishLens(pose.height);
    auto origin=input;
    origin.r[3]=XMVectorSetW(XMVectorMultiplyAdd(input.r[1],XMVectorReplicate(pose.height),input.r[3]),world._44);
    XMVECTOR determinant;
    const auto inverseOrigin=XMMatrixInverse(&determinant,origin);
    const float det=XMVectorGetX(determinant);
    if(!std::isfinite(det)||std::abs(det)<1e-6f)return false;
    cameras[1]=cameras[2]=cameras[0];
    for(unsigned eye=0;eye<3;++eye){
        const auto local=XMLoadFloat4x4(&rotations.local[eye]);
        XMFLOAT4X4 adjusted,inverse;
        XMStoreFloat4x4(&adjusted,local*origin);
        // The local matrices are pure rotations. Invert the moving base once.
        XMStoreFloat4x4(&inverse,inverseOrigin*XMMatrixTranspose(local));
        auto* bytes=cameras[eye].bytes.data();
        memcpy(bytes+kCameraWorld,&adjusted,sizeof(adjusted));
        memcpy(bytes+kCameraInverse,&inverse,sizeof(inverse));
        memcpy(bytes+kCameraFov,&rotations.eyeFov[eye],sizeof(fov));
        Field<float>(bytes,kCameraShift)+=rotations.shift[eye];
        memcpy(bytes+kCameraAspect,&aspect,sizeof(aspect));
    }
    return true;
}

// Pair adjacent calls only, excluding resource preparation / stock fallback.
// One render-thread writer, readers poll only the atomic aggregates.
static void RecordInterval(long long now){
    if(lastSceneTick && lastSceneEnd>=lastSceneTick && now>=lastSceneEnd){
        const auto inside=static_cast<unsigned long long>(lastSceneEnd-lastSceneTick);
        const auto outside=static_cast<unsigned long long>(now-lastSceneEnd);
        const auto elapsed=inside+outside;
        using std::memory_order_relaxed;
        if(elapsed>static_cast<unsigned long long>(frequency/60))
            slowFrames.fetch_add(1,memory_order_relaxed);
        if(elapsed>worstTicks.load(memory_order_relaxed))worstTicks.store(elapsed,memory_order_relaxed);
        if(inside>peakSceneTicks.load(memory_order_relaxed))peakSceneTicks.store(inside,memory_order_relaxed);
        if(outside>peakOutsideTicks.load(memory_order_relaxed))peakOutsideTicks.store(outside,memory_order_relaxed);
        sceneTicks.fetch_add(inside,memory_order_relaxed);
        outsideTicks.fetch_add(outside,memory_order_relaxed);
        intervals.fetch_add(1,memory_order_relaxed);
    }
    lastSceneTick=now;
}

static void RenderScene(void* renderer,void* frame,bool option){
    View views[3];
    float fov=0;
    const unsigned mode=layoutMode.load(std::memory_order_relaxed);
    auto& pending=Field<unsigned>(renderer,kLayoutRequested);
    auto& current=Field<unsigned>(renderer,kLayoutCurrent);
    auto& shared=Field<unsigned char>(renderer,kGroupShared);
    if(pending || current || !PrepareViews(renderer,mode,views) ||
       !MakeCameras(Field<View>(renderer,kViews).camera,fov)){
        // Setup is still being rebuilt, or the game is drawing a non-race camera.
        fallbacks.fetch_add(1,std::memory_order_relaxed);
        viewsDrawn.store(0,std::memory_order_relaxed);
        Status(8);
        originalScene(renderer,frame,option);
        return;
    }
    View previous[3];
    auto* slots=&Field<View>(renderer,kViews);
    memcpy(previous,slots,sizeof(previous));
    const unsigned char oldShared=shared;
    memcpy(slots,views,sizeof(views));
    // d5db0 already compared the stock layout fields. Keep them consistent
    // with the allocated resources throughout d6840, including postprocessing.
    pending=current=mode;
    shared=static_cast<unsigned char>(mode==kSharedTriple);
    Field<unsigned>(renderer,kViewCount)=3;
    Field<unsigned>(renderer,kRenderGroups)=Groups(mode);
    LARGE_INTEGER tick;
    QueryPerformanceCounter(&tick);
    RecordInterval(tick.QuadPart);
    OutputScope output{renderer,0};
    outputScope=&output;
    __try {
        originalScene(renderer,frame,option);
        QueryPerformanceCounter(&tick);
        lastSceneEnd=tick.QuadPart;
    }
    __finally {
        outputScope=nullptr;
        if(output.foliage){
            reinterpret_cast<FoliageCountFn>(native_resize::image+kFoliageCount)(output.foliage,1);
            (output.generated==7?foliageFrames:foliageIncomplete).fetch_add(1,std::memory_order_relaxed);
        }
        // The native draws after ParticleStage still need the same stride.
        if(output.particles)Field<unsigned>(output.particles,kInstanceStride)=kParticleCapacity;
        shared=oldShared;
        pending=current=0;
        Field<unsigned>(renderer,kViewCount)=1;
        Field<unsigned>(renderer,kRenderGroups)=1;
        memcpy(slots,previous,sizeof(previous));
    }
    frames.fetch_add(1,std::memory_order_relaxed);
    if(output.mask!=7){
        viewsDrawn.store(0,std::memory_order_relaxed);
        fallbacks.fetch_add(1,std::memory_order_relaxed);
        Status(8);
        return;
    }
    viewsDrawn.store(3,std::memory_order_relaxed);
    Status(5,0,DirectX::XMConvertToDegrees(fov));
}

static void __fastcall OnScene(void* renderer,void* frame,bool option){
    if(layoutScope!=renderer || _ReturnAddress()!=native_resize::image+kSceneReturn){
        originalScene(renderer,frame,option);
        return;
    }
    layoutScope=nullptr;
    RenderScene(renderer,frame,option);
}

static void RequestRebuild(void* renderer){
    // d0470 consumes the requested dimensions only for a real resize (bit 0).
    // A resources-only pass must not overwrite the game's queued window size.
    Field<unsigned>(renderer,native_resize::kResizeFlags)|=4;
}
}

static void RenderNativeMultiviewFrame(NativeFrame original,void* renderer,void* frame,bool option){
    if(!installed.load(std::memory_order_acquire) ||
       renderer!=Field<void*>(native_resize::image,native_resize::kRenderer)){
        original(renderer,frame,option);
        return;
    }
    const auto size=Field<native_resize::Dimensions>(native_resize::image,native_resize::kRenderSize);
    auto& flags=Field<unsigned>(renderer,native_resize::kResizeFlags);
    const auto target=(flags&1)?Field<native_resize::Dimensions>(native_resize::image,native_resize::kRequestedSize):size;
    const bool enabled=requested.load(std::memory_order_acquire);
    const bool active=enabled && MatchesOutput(target.width,target.height);
    const unsigned mode=layoutMode.load(std::memory_order_relaxed);
    auto& pending=Field<unsigned>(renderer,kLayoutRequested);
    auto& current=Field<unsigned>(renderer,kLayoutCurrent);
    const unsigned oldPending=pending,oldCurrent=current;
    bool rebuild=false;
    if(!active && layoutOwner==renderer){
        layoutOwner=nullptr;
        groupResource=nullptr;
        if(!(flags&1))RequestRebuild(renderer);
    }
    if(!active && enabled && !errorCode.load(std::memory_order_acquire)){
        viewsDrawn.store(0,std::memory_order_relaxed);
        Status(8);
    }
    if(active && !errorCode.load(std::memory_order_acquire)){
        if(oldPending || oldCurrent){
            Status(9,ERROR_INVALID_STATE);
        }else if(layoutOwner!=renderer || (flags&5) || !Ready(renderer,mode) ||
                 Field<void*>(renderer,kGroupResource)!=groupResource){
            if(!(flags&1))RequestRebuild(renderer);
            pending=current=mode;
            layoutOwner=renderer;
            rebuild=true;
            rebuilds.fetch_add(1,std::memory_order_relaxed);
            viewsDrawn.store(0,std::memory_order_relaxed);
            Status(2);
        }
    }
    // Leave the stock layout comparison alone to avoid a rebuild every frame.
    layoutScope=active && !rebuild && layoutOwner==renderer && !errorCode.load(std::memory_order_acquire)
        ? renderer : nullptr;
    __try { original(renderer,frame,option); }
    __finally {
        layoutScope=nullptr;
        if(rebuild){
            pending=oldPending;
            current=oldCurrent;
        }
    }
    if(rebuild){
        groupResource=Field<void*>(renderer,kGroupResource);
        if(!Ready(renderer,mode))Status(9,ERROR_NOT_READY);
    }
    if(!enabled && stopped){
        layoutOwner=groupResource=nullptr;
        viewsDrawn.store(0,std::memory_order_relaxed);
        Status(6);
        SetEvent(stopped);
    }
}

extern "C" __declspec(dllexport) DWORD WINAPI FovConfigure(void* arg){
    const auto* config=static_cast<FovConfig*>(arg);
    return config && config->version==ProtocolVersion && !config->enabled &&
        (config->reserved==wf2::tripleRequest || config->reserved==wf2::independentRequest)
        ? ERROR_SUCCESS : ERROR_NOT_SUPPORTED;
}

extern "C" __declspec(dllexport) DWORD WINAPI FovStart(void* arg){
    if(FovConfigure(arg))return ERROR_NOT_SUPPORTED;
    AcquireSRWLockExclusive(&management);
    if(installed.load()) { ReleaseSRWLockExclusive(&management);return ERROR_ALREADY_EXISTS; }
    DWORD error=native_resize::EnsureFrameHook();
    auto* image=native_resize::image;
    constexpr unsigned char updateBytes[]={0x48,0x89,0x6c,0x24,0x10,0x48,0x89,0x74,0x24,0x18,0x48,0x89,0x7c,0x24,0x20};
    constexpr unsigned char sceneBytes[]={0x48,0x8b,0xc4,0x48,0x89,0x58,0x18,0x55,0x56,0x57,0x41,0x54,0x41,0x55};
    constexpr unsigned char layoutBytes[]={0x48,0x83,0xec,0x08,0xc4,0xc1,0x79,0x6e,0xd0,0xc5,0xf9,0x6e,0xe2};
    if(!error && (memcmp(image+kUpdate,updateBytes,sizeof(updateBytes)) ||
                  memcmp(image+kScene,sceneBytes,sizeof(sceneBytes)) ||
                  memcmp(image+kLayout,layoutBytes,sizeof(layoutBytes)))) error=ERROR_REVISION_MISMATCH;
    native_resize::Dimensions size{};
    if(!error){
        size=Field<native_resize::Dimensions>(image,native_resize::kRenderSize);
        if(!wf2::TripleOutput(size.width,size.height)) error=ERROR_BAD_LENGTH;
#ifdef WF2_AUTO_TRIPLE
        // A pre-spanned game may skip NativeResizeWindow. Check the real monitor
        // group as well as the render buffer before installing the cameras.
        RECT span{};
        HWND window=native_resize::FindWindow();
        if(!error && (!window || !native_resize::Span(window,span) ||
           span.right-span.left!=size.width || span.bottom-span.top!=size.height))
            error=ERROR_NOT_SUPPORTED;
#endif
    }
    if(!error){
        if(!stopped)stopped=CreateEventW(nullptr,TRUE,FALSE,nullptr);
        if(!stopped)error=GetLastError();
    }
    const unsigned mode=static_cast<FovConfig*>(arg)->reserved==wf2::independentRequest?kIndependentTriple:kSharedTriple;
    if(!error && !PrepareLayout(reinterpret_cast<Layout>(image+kLayout),mode,size.width,size.height))error=ERROR_INVALID_DATA;
    if(!error){
        MH_STATUS result=MH_OK;
        if(!originalScene)result=MH_CreateHook(image+kScene,reinterpret_cast<void*>(&OnScene),reinterpret_cast<void**>(&originalScene));
        if(result==MH_OK && !originalUpdate)result=MH_CreateHook(image+kUpdate,reinterpret_cast<void*>(&OnUpdate),reinterpret_cast<void**>(&originalUpdate));
        if(result==MH_OK && !originalDestination)result=MH_CreateHook(image+kDestination,reinterpret_cast<void*>(&OnDestination),reinterpret_cast<void**>(&originalDestination));
        if(result==MH_OK && !originalProject)result=MH_CreateHook(image+kProject,reinterpret_cast<void*>(&OnProject),reinterpret_cast<void**>(&originalProject));
        if(result==MH_OK && !originalParticles)result=MH_CreateHook(image+kParticleStage,reinterpret_cast<void*>(&OnParticles),reinterpret_cast<void**>(&originalParticles));
        if(result==MH_OK && !originalFinish)result=MH_CreateHook(image+kFinish,reinterpret_cast<void*>(&OnFinish),reinterpret_cast<void**>(&originalFinish));
        if(result==MH_OK && !originalFoliageViews)result=MH_CreateHook(image+kFoliageViews,reinterpret_cast<void*>(&OnFoliageViews),reinterpret_cast<void**>(&originalFoliageViews));
        if(result==MH_OK && !originalFoliageGenerate)result=MH_CreateHook(image+kFoliageGenerate,reinterpret_cast<void*>(&OnFoliageGenerate),reinterpret_cast<void**>(&originalFoliageGenerate));
        if(result==MH_OK && !originalTerrainView)result=MH_CreateHook(image+kTerrainView,reinterpret_cast<void*>(&OnTerrainView),reinterpret_cast<void**>(&originalTerrainView));
        if(result==MH_OK && !originalTerrainSelect)result=MH_CreateHook(image+kTerrainSelect,reinterpret_cast<void*>(&OnTerrainSelect),reinterpret_cast<void**>(&originalTerrainSelect));
        for(auto address:{kTerrainView,kTerrainSelect,kFoliageViews,kFoliageGenerate,kFinish,kParticleStage,kProject,kDestination,kUpdate,kScene,native_resize::kFrame}){
            if(result!=MH_OK)break;
            result=MH_QueueEnableHook(image+address);
        }
        if(result==MH_OK)result=MH_ApplyQueued();
        if(result==MH_OK){
            ResetEvent(stopped);
            settings.Open();
            layoutMode.store(mode);
            frames.store(0);
            viewsDrawn.store(0);
            rebuilds.store(0);
            fallbacks.store(0);
            cameraUpdates.store(0);
            for(auto& n:markerCounts)n.store(0);
            for(auto& n:particleCounts)n.store(0);
            particleLimit.store(0);particlePeak.store(0);particleFrames.store(0);particleRejected.store(0);
            packedFrames.store(0);visiblePeak.store(0);
            foliageFrames.store(0);foliageIncomplete.store(0);
            terrainFrames.store(0);
            slowFrames.store(0);
            worstTicks.store(0);
            intervals.store(0);
            sceneTicks.store(0);
            outsideTicks.store(0);
            peakSceneTicks.store(0);
            peakOutsideTicks.store(0);
            LARGE_INTEGER hz;
            QueryPerformanceFrequency(&hz);
            frequency=hz.QuadPart;
            rotations.fov=0;
            Status(1);
            requested.store(true,std::memory_order_release);
            installed.store(1,std::memory_order_release);
        }else{
            for(auto address:{kTerrainView,kTerrainSelect,kFoliageViews,kFoliageGenerate,kFinish,kParticleStage,kProject,kDestination,kUpdate,kScene,native_resize::kFrame})MH_QueueDisableHook(image+address);
            MH_ApplyQueued();
            error=1000+result;
        }
    }
    ReleaseSRWLockExclusive(&management);
    return error;
}

extern "C" __declspec(dllexport) DWORD WINAPI FovStop(void*){
    if(!installed.load())return ERROR_SUCCESS;
    requested.store(false,std::memory_order_release);
    if(WaitForSingleObject(stopped,7000)!=WAIT_OBJECT_0)return ERROR_BUSY;
    AcquireSRWLockExclusive(&management);
    auto* image=native_resize::image;
    for(auto address:{kTerrainView,kTerrainSelect,kFoliageViews,kFoliageGenerate,kFinish,kParticleStage,kProject,kDestination,kUpdate,kScene,native_resize::kFrame})MH_QueueDisableHook(image+address);
    const auto result=MH_ApplyQueued();
    if(result==MH_OK)installed.store(0);
    ReleaseSRWLockExclusive(&management);
    return result==MH_OK?ERROR_SUCCESS:1000+result;
}

extern "C" __declspec(dllexport) DWORD WINAPI FovStatus(void* arg){
    if(!arg)return ERROR_INVALID_PARAMETER;
    ProbeStatus out;
    out.installed=installed.load();
    out.enabled=state.load();
    out.error=errorCode.load();
    out.calls=frames.load();
    out.overrides=viewsDrawn.load();
    out.observed=lastFov.load();
    out.aspect=kEyeAspect;
    memcpy(arg,&out,sizeof(out));
    return ERROR_SUCCESS;
}

extern "C" __declspec(dllexport) DWORD WINAPI GetRomuMetrics(void* arg){
    if(!arg)return ERROR_INVALID_PARAMETER;
    const unsigned mode=layoutMode.load();
    wf2::RomuMetrics out{rebuilds.load(),fallbacks.load(),cameraUpdates.load(),slowFrames.load(),
        worstTicks.load(),static_cast<unsigned long long>(frequency),mode,Groups(mode),
        intervals.load(),sceneTicks.load(),outsideTicks.load(),peakSceneTicks.load(),peakOutsideTicks.load(),
        {markerCounts[0].load(),markerCounts[1].load(),markerCounts[2].load()},
        {particleCounts[0].load(),particleCounts[1].load(),particleCounts[2].load()},
        particleFrames.load(),particlePeak.load(),particleLimit.load(),particleRejected.load(),packedFrames.load(),visiblePeak.load(),
        foliageFrames.load(),foliageIncomplete.load(),terrainFrames.load()};
    memcpy(arg,&out,sizeof(out));
    return ERROR_SUCCESS;
}

BOOL WINAPI DllMain(HINSTANCE,DWORD,LPVOID){return TRUE;}
