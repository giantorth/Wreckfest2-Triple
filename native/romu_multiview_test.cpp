// Exercise the actual adapter with stand-in engine callbacks, no game or window.
#include "romu_multiview.cpp"
#include <algorithm>
#include <cstdio>
#include <cstdlib>
#include <limits>
using namespace DirectX;

static void check(bool ok,const char* text){
    if(!ok){fprintf(stderr,"FAIL: %s\n",text);exit(1);}
}
alignas(16) static unsigned char engine[64];
alignas(16) static unsigned char renderers[2][0x600];
static Camera source;
static SharedCameraSettings* controls;
static int resources[4];
static unsigned layoutCalls,scenes,singles,resourcePasses;
static bool recreateInsideUpdate;
static bool menuWithoutCamera;
constexpr unsigned menuFrames=60;
static float expectedFov=36;
// Expected dimensions belong to the test, not to the render implementation.
static unsigned eyeWidth=0,eyeHeight=0;
static void CheckParticles(){
    alignas(16) static unsigned char fx[96]{},manager[0x5a00]{};
    Field<void*>(fx,0x10)=manager;
    Field<unsigned char>(fx,0x28)=1;
    Field<unsigned>(fx,0x48)=1;
    Field<unsigned>(manager,0x4890)=Field<unsigned>(manager,kInstanceStride)=8192;
    Field<void*>(manager,0x59a0)=Field<void*>(manager,0x47c0)=engine;
    ParticleBatch saved[3];
    auto& batch=Field<ParticleBatch>(manager,kBatchBase);
    for(unsigned count:{0u,1u,2000u,2730u,2731u,8192u,8193u}){
        OutputScope scope{renderers[0],0};
        batch={count,1,engine,0,count};
        bool ok=BindParticles(fx,scope,saved);
        check(ok==(count>0 && count<=8192),"particle count");
        if(!ok)continue;
        const auto stride=Field<unsigned>(manager,kInstanceStride);
        check((scope.staging ? (stride==8192 && Field<void*>(manager,0x59b0)==staging) :
              stride*3<=8192) && saved[0].count==count,"particle capacity");
        for(unsigned i=0;i<3;i++){
            auto& current=Field<ParticleBatch>(manager,kBatchBase+i*kBatchStep);
            check(current.world==engine && current.ranges==1 && current.count<=stride && current.count==count &&
                current.length==current.count && current.first==0,"independent particle inputs");
            current=saved[i];
        }
        Field<unsigned>(manager,kInstanceStride)=8192;
        Field<void*>(manager,0x59b0)=nullptr;
    }
    alignas(256) static Instance output[8193]{};
    for(unsigned eye=0;eye<3;eye++)memset(staging[eye],eye+1,sizeof(staging[eye]));
    for(unsigned slot=0;slot<3;slot++){
        output[8192].data[0]=201;
        Ranges(manager,0,slot)={{151,0,0,0},{4500,151,0,0}};
        Ranges(manager,1,slot)={{0,0,0,0},{0,0,2510,0}};
        Ranges(manager,2,slot)={{0,0,0,0},{0,0,0,1031}};
        check(PackInstances(manager,slot,output) && !Field<unsigned>(manager,kInstanceStride),"pack upload");
        check(Ranges(manager,0,slot).count[0]==4500 && Ranges(manager,1,slot).base[2]==4651 &&
              Ranges(manager,2,slot).base[3]==7161 && output[4650].data[0]==1 &&
              output[4651].data[0]==2 && output[8191].data[0]==3 && output[8192].data[0]==201,"packed boundaries");
        for(unsigned i=0;i<3;i++)Ranges(manager,i,slot)={{0,0,0,0},{8192,0,0,0}};
        check(PackInstances(manager,slot,output) && output[8192].data[0]==201 &&
              Ranges(manager,2,slot).base[0]+Ranges(manager,2,slot).count[0]==8192,"full upload");
        Ranges(manager,0,slot)={{8191,0,0,0},{2,0,0,0}};
        check(!PackInstances(manager,slot,output),"overrun rejected");
    }
    Field<unsigned>(manager,kInstanceStride)=8192;
    batch={5,1,engine,2,5};
    OutputScope scope{renderers[0],0};
    check(!BindParticles(fx,scope,saved),"invalid particle range");
    batch.first=0;Field<unsigned>(fx,0x48)=2;
    check(!BindParticles(fx,scope,saved),"multiple live simulations");
    puts("PASS shared world particles, per-eye bounds, invalid ranges, capacity and restore");
}
static float* __fastcall ProjectDouble(void* camera,float* out,const float* point){
    const auto world=XMLoadFloat4x4(&Field<XMFLOAT4X4>(camera,kCameraWorld));
    auto v=XMVectorSet(point[0],point[1],point[2],1);
    auto a=XMVector3TransformCoord(v,XMMatrixInverse(nullptr,world));
    const float z=XMVectorGetZ(a),w=z*std::tan(Field<float>(camera,kCameraFov)*.5f);
    out[0]=Field<float>(camera,0x2f0)*.5f*(1+XMVectorGetX(a)/(w*Field<float>(camera,kCameraAspect))+Field<float>(camera,kCameraShift));
    out[1]=Field<float>(camera,0x2f4)*.5f*(1-XMVectorGetY(a)/w);
    out[2]=z>0?.5f:-1.f;
    return out;
}
static void CheckMarkersAt(unsigned w,unsigned h){
    Field<float>(&source,0x2f0)=float(3*w);
    Field<float>(&source,0x2f4)=float(h);
    Camera before=source;
    for(unsigned i=0;i<3;i++){
        auto world=XMLoadFloat4x4(&Field<XMFLOAT4X4>(&cameras[i],kCameraWorld));
        for(float u:{-.998f,0.f,.998f}){
            float t=std::tan(Field<float>(&cameras[i],kCameraFov)*.5f);
            auto v=XMVectorSet(u*10*t*(16.f/9),t*2,10,1);
            float point[4],actual[3]{};
            XMStoreFloat4(reinterpret_cast<XMFLOAT4*>(point),XMVector3TransformCoord(v,world));
            check(ProjectMarker(&source,actual,point)==actual && actual[2]>.0f &&
                std::abs(actual[0]-(w*i+w*.5f*(1+u)))<.03f &&
                std::abs(actual[1]-h*.4f)<.03f,"marker anchor near seam");
        }
    }
    check(!memcmp(&source,&before,sizeof(source)),"modified HUD camera");
}
static void CheckMarkers(){
    CheckMarkersAt(eyeWidth/2,eyeHeight/2);
    CheckMarkersAt(2560,1440);
    CheckMarkersAt(eyeWidth,eyeHeight);
}
static OutputRect copied;
static void* lastTarget;
static void __fastcall DestinationDouble(void*,void* target,const OutputRect* rect){
    copied=rect?*rect:OutputRect{};
    lastTarget=target;
}

static unsigned __fastcall LayoutDouble(unsigned mode,unsigned width,unsigned height,Viewport* out){
    ++layoutCalls;
    check(mode==1 || mode==4,"unknown layout");
    for(unsigned i=0;i<3;++i)out[i]={i*(width/3),0,width/3,height};
    return 3;
}
static void SetBase(float x){
    auto& w=Field<XMFLOAT4X4>(&source,kCameraWorld);
    XMStoreFloat4x4(&w,XMMatrixRotationRollPitchYaw(.12f,.4f,-.08f)*XMMatrixTranslation(x,4,-21));
    Field<float>(&source,kCameraFov)=XMConvertToRadians(50);
}
static void SetControls(float height,float pitch,float fov,bool own=true){
    InterlockedIncrement(&controls->sequence);
    controls->heightMetres=height; controls->pitchDegrees=pitch; controls->fovDegrees=fov; controls->overrideFov=own;
    InterlockedIncrement(&controls->sequence);
    expectedFov=own?fov:50;
}
static void __fastcall SceneDouble(void* r,void*,bool){
    const unsigned mode=layoutMode.load();
    auto* slots=&Field<View>(r,kViews);
    if(Field<unsigned>(r,kViewCount)==1){
        ++singles;
        check(slots->camera==(menuWithoutCamera?nullptr:&source) && !Field<unsigned>(r,kLayoutCurrent),"incorrect single view fallback");
        return;
    }
    ++scenes;
    check(outputScope && outputScope->renderer==r && !outputScope->mask,"output scope");
    auto post=Field<void*>(r,kPostProcessor)=&resources[3];
    check(Field<unsigned>(r,kLayoutRequested)==mode && Field<unsigned>(r,kLayoutCurrent)==mode,"layout mismatch");
    check(Field<unsigned>(r,kViewCount)==3 && Field<unsigned>(r,kRenderGroups)==Groups(mode),"view count");
    check(Field<unsigned char>(r,kGroupShared)==(mode==1),"shared group bit");
    for(unsigned i=0;i<3;++i){
        Field<unsigned>(r,kDrawingEye)=i;
        OutputForEye(post,nullptr,nullptr,outputScope);
        check(copied.pixels.x==i*eyeWidth && !copied.pixels.y && copied.pixels.width==eyeWidth &&
            copied.pixels.height==eyeHeight && copied.minDepth==0 && copied.maxDepth==1 && !lastTarget,"final viewport");
        const auto& v=slots[i];
        check(v.viewport.width==eyeWidth && v.viewport.height==eyeHeight && v.viewport.x==eyeWidth*i && !v.viewport.y,"viewport");
        check(v.camera==&cameras[i] && v.index==i && v.group==(mode==1?0:i),"camera or group");
        if(controls->screens)continue; // CheckScreens follows rays through the physical layout
        auto fov=Field<float>(v.camera,kCameraFov);
        check(!Field<float>(v.camera,kCameraShift),"unexpected lens shift");
        check(std::abs(XMConvertToDegrees(fov)-expectedFov)<1.e-4f && Field<float>(v.camera,kCameraAspect)==16.f/9,"lens");
        auto& world=Field<XMFLOAT4X4>(v.camera,kCameraWorld);
        auto& inv=Field<XMFLOAT4X4>(v.camera,kCameraInverse);
        auto oldWorld=wf2::EyeWorld(Field<XMFLOAT4X4>(&source,kCameraWorld),i,controls->heightMetres,controls->pitchDegrees,fov,16.f/9);
        auto diff=XMLoadFloat4x4(&world)-XMLoadFloat4x4(&oldWorld);
        auto residual=XMLoadFloat4x4(&world)*XMLoadFloat4x4(&inv)-XMMatrixIdentity();
        for(unsigned j=0;j<4;++j){
            check(XMVector4InBounds(diff.r[j],XMVectorReplicate(.00001f)),"old/new world disagreement");
            check(XMVector4InBounds(residual.r[j],XMVectorReplicate(.0001f)),"matrix inverse");
        }
    }
}
static void __fastcall UpdateDouble(void* r){
    const auto mode=layoutMode.load();
    check(Field<unsigned>(r,kLayoutRequested)==mode && Field<unsigned>(r,kLayoutCurrent)==mode,"preparation saw a single screen");
    if(recreateInsideUpdate){
        recreateInsideUpdate=false;
        Field<void*>(r,kGroupResource)=&resources[3];
    }
}
static void __fastcall FrameDouble(void* r,void* frame,bool option){
    auto& flags=Field<unsigned>(r,native_resize::kResizeFlags);
    auto& size=Field<native_resize::Dimensions>(engine,native_resize::kRenderSize);
    if(flags&5){
        ++resourcePasses;
        if(flags&1)size=Field<native_resize::Dimensions>(engine,native_resize::kRequestedSize);
        const unsigned mode=Field<unsigned>(r,kLayoutRequested);
        check(!layoutScope && Field<unsigned>(r,kLayoutCurrent)==mode,"rebuild layout");
        const unsigned count=mode==4?3:1;
        for(unsigned i=0;i<count;++i)Field<void*>(r,kGroupResource+i*kGroupStride)=&resources[i];
        Field<unsigned>(r,kAllocatedGroups)=count;
        flags=0;
        return;
    }
    if(layoutScope==r)UpdateResources(r);
    check(!Field<unsigned>(r,kLayoutCurrent) && !Field<unsigned>(r,kLayoutRequested),"rebuild loop");
    auto* slots=&Field<View>(r,kViews);
    slots[0]={menuWithoutCamera?nullptr:&source,0,0,{0,0,static_cast<unsigned>(size.width),static_cast<unsigned>(size.height)},{}};
    Field<unsigned>(r,kViewCount)=Field<unsigned>(r,kRenderGroups)=1;
    if(layoutScope==r){
        View saved[3];memcpy(saved,slots,sizeof(saved));
        RenderScene(r,frame,option);
        check(!memcmp(saved,slots,sizeof(saved)) && !Field<unsigned char>(r,kGroupShared) &&
              Field<unsigned>(r,kViewCount)==1 && Field<unsigned>(r,kRenderGroups)==1,"restored stock views");
    }
}
static void Step(void* r){
    Field<void*>(engine,native_resize::kRenderer)=r;
    RenderNativeMultiviewFrame(FrameDouble,r,nullptr,false);
    check(!layoutScope && !outputScope && !Field<unsigned>(r,kLayoutCurrent) && !Field<unsigned>(r,kLayoutRequested),"layout leaked");
}
// Follow rays from the eye through points on each physical screen. Every ray
// must land on the matching pixel of that screen's own image.
static void CheckScreens(void* r,float inches,float distance,float angle,float gapMm){
    const float diagonal=inches*2.54f,w=diagonal*16/std::sqrt(337.f),h=diagonal*9/std::sqrt(337.f);
    const float gap=gapMm*.05f,a=XMConvertToRadians(angle); // half the gap, in cm
    const float hingeX=w/2+gap,normal=hingeX*std::sin(a)+distance*std::cos(a);
    const float middle=hingeX*std::cos(a)-distance*std::sin(a)+gap+w/2;
    InterlockedIncrement(&controls->sequence);
    controls->heightMetres=.03f;controls->pitchDegrees=2;controls->overrideFov=1;
    controls->fovDegrees=XMConvertToDegrees(2*std::atan(h/2/distance));
    controls->screens=1;
    controls->sideFovDegrees=XMConvertToDegrees(2*std::atan(h/2/normal));
    controls->sideYawDegrees=angle;
    controls->sideShift=middle/(w/2);
    InterlockedIncrement(&controls->sequence);
    Field<float>(&source,0x2f0)=3840;Field<float>(&source,0x2f4)=1080;
    Step(r);
    check(state.load()==5,"layout stopped rendering");
    auto base=XMLoadFloat4x4(&Field<XMFLOAT4X4>(&source,kCameraWorld));
    base.r[3]=XMVectorSetW(XMVectorMultiplyAdd(base.r[1],XMVectorReplicate(.03f),base.r[3]),1);
    const auto rig=XMMatrixRotationX(-XMConvertToRadians(2))*base;
    for(unsigned eye=0;eye<3;++eye)for(float u:{-1.f,-.5f,0.f,.99f})for(float v:{-1.f,0.f,.7f}){
        float x=u*w/2,z=distance;
        if(eye!=1){
            // Distance along the side screen from its hinge, outwards.
            const float s=gap+w/2+(eye==2?u:-u)*w/2;
            x=(hingeX+s*std::cos(a))*(eye==2?1:-1);
            z=distance-s*std::sin(a);
        }
        float point[4],pixel[3]{};
        // Any point further along the ray belongs to the same pixel.
        XMStoreFloat4(reinterpret_cast<XMFLOAT4*>(point),XMVector3TransformCoord(XMVectorSet(x*.2f,v*h/2*.2f,z*.2f,1),rig));
        cameras[eye].bytes[kCameraOrtho]=0;
        ProjectDouble(&cameras[eye],pixel,point);
        check(std::abs(pixel[0]/1920-1-u)<.002f && std::abs(1-pixel[1]/540-v)<.002f,"ray through a physical screen");
        if(std::abs(u)<.98f && std::abs(v)<.98f){
            float marker[3]{};
            ProjectMarker(&source,marker,point);
            check(std::abs(marker[0]-1280*eye-640*(1+u))<1.f,"marker on a physical screen");
        }
    }
}
static void CheckScreenLayouts(void* r){
    const auto before=resourcePasses;
    CheckScreens(r,27,70,45,10);
    CheckScreens(r,32,60,60,0);
    CheckScreens(r,27,90,0,12);
    CheckScreens(r,49,120,25,30);
    // A layout wrapped evenly around the eye equals the stock projection.
    const float even=2*XMConvertToDegrees(std::atan(27*2.54f*16/std::sqrt(337.f)/2/70));
    CheckScreens(r,27,70,even,0);
    check(std::abs(rotations.shift[0])<1e-4f && std::abs(rotations.eyeFov[0]-rotations.eyeFov[1])<1e-4f,"even layout");
    const float good=rotations.shift[0];
    InterlockedIncrement(&controls->sequence);controls->sideShift=9;InterlockedIncrement(&controls->sequence);
    Step(r);
    check(rotations.shift[0]==good,"invalid layout accepted");
    InterlockedIncrement(&controls->sequence);controls->screens=0;controls->sideShift=0;InterlockedIncrement(&controls->sequence);
    SetControls(0,0,36);Step(r);
    check(!Field<float>(&cameras[0],kCameraShift) && !Field<float>(&cameras[2],kCameraShift) && resourcePasses==before,"layout off");
}
static void Run(unsigned mode,unsigned width,unsigned height){
    eyeWidth=width/3;eyeHeight=height;
    printf("Target %ux%u, x=0/%u/%u\n",width,height,eyeWidth,2*eyeWidth);
    auto* r=renderers[0];
    auto& size=Field<native_resize::Dimensions>(engine,native_resize::kRenderSize);
    size={LONG(width),LONG(height)};
    auto& queued=Field<native_resize::Dimensions>(engine,native_resize::kRequestedSize);
    queued={2560,1440};
    check(PrepareLayout(LayoutDouble,mode,width,height),"prepare layout");
    check(MatchesOutput(width,height) && !MatchesOutput(width,height/2),"session dimensions");
    check(!PrepareLayout(LayoutDouble,mode,width,height/2) && MatchesOutput(width,height),"rejected size changed layout");
    check(!PrepareLayout([](unsigned,unsigned w,unsigned h,Viewport* v)->unsigned{
        for(unsigned n=0;n<3;n++)v[n]={n*w/3,0,w/3,h};
        v[2].x-=1;
        return 3;
    },mode,width,height) && outputs[2].x==eyeWidth*2,"bad viewport changed active layout");
    layoutMode.store(mode);
    installed.store(1); requested.store(true); Status(1);
    rotations.fov=0;
    const auto initial=scenes,basePasses=resourcePasses;
    const auto initialUpdates=cameraUpdates.load();
    SetControls(-.08f,6,36);
    Step(r);
    check(queued.width==2560 && queued.height==1440,"rebuild overwrote the queued window size");
    // Arm at the menu before any driving camera exists. The loading screen
    // then supplies a 2D camera. Both should pass through without rebuilding.
    const auto menuStart=singles;
    menuWithoutCamera=true;
    for(unsigned i=0;i<menuFrames;++i)Step(r);
    menuWithoutCamera=false;
    source.bytes[kCameraOrtho]=1;
    for(unsigned i=0;i<menuFrames;++i)Step(r);
    source.bytes[kCameraOrtho]=0;
    check(singles==menuStart+2*menuFrames && scenes==initial && state.load()==8 && !errorCode.load() &&
          requested.load() && resourcePasses==basePasses+1,"menu/loading changed or latched an error");
    for(unsigned i=0;i<10000;++i){
        SetBase(float(i%100));
        Step(r);
    }
    check(scenes==initial+10000 && resourcePasses==basePasses+1,"unexpected resource pass in stable frames");
    check(cameraUpdates.load()==initialUpdates+1,"recomputed constant camera rotations");
    CheckMarkers();
    SetControls(.025f,6,36);Step(r);
    CheckMarkers();
    check(cameraUpdates.load()==initialUpdates+1,"height invalidated rotations");
    for(float h:{-.5f,.025f,.5f})for(float pitch:{-30.f,0.f,.9f,30.f})for(float fov:{30.f,35.3f,36.f,50.f,100.f}){
        SetControls(h,pitch,fov);Step(r);
    }
    CheckScreenLayouts(r);
    SetControls(0,0,0,false);Step(r);
    check(resourcePasses==basePasses+1,"settings triggered a rebuild");
    source.bytes[kCameraOrtho]=1;Step(r);
    check(state.load()==8 && viewsDrawn.load()==0,"fallback not reported");
    source.bytes[kCameraOrtho]=0;Step(r);
    check(state.load()==5 && viewsDrawn.load()==3,"render did not resume");
    recreateInsideUpdate=true;
    const auto previousRebuilds=rebuilds.load();
    Step(r);Step(r);
    check(!recreateInsideUpdate && resourcePasses==basePasses+1 && rebuilds.load()==previousRebuilds+1 &&
          state.load()==5,"second rebuild after internal graphics update");
    Field<void*>(r,kGroupResource)=&resources[1];Step(r);Step(r);
    check(resourcePasses==basePasses+2,"replacement resources not detected");
    Field<unsigned>(r,native_resize::kResizeFlags)=4;Step(r);Step(r);
    check(resourcePasses==basePasses+3,"native rebuild not coalesced");
    Field<native_resize::Dimensions>(engine,native_resize::kRequestedSize)={2560,1440};
    Field<unsigned>(r,native_resize::kResizeFlags)=1;Step(r);Step(r);
    check(state.load()==8 && size.width==2560,"lost requested size");
    Field<native_resize::Dimensions>(engine,native_resize::kRequestedSize)={LONG(width),LONG(height)};
    Field<unsigned>(r,native_resize::kResizeFlags)=1;Step(r);Step(r);
    check(resourcePasses==basePasses+5 && state.load()==5,"resize caused extra resource pass");
    r=renderers[1];Step(r);Step(r);
    check(resourcePasses==basePasses+6 && state.load()==5,"renderer change");
    requested.store(false);Step(r);
    check(resourcePasses==basePasses+7 && state.load()==6 && !layoutOwner,"stop");
    installed.store(0);
    printf("PASS mode %u: %u triple frames, 1 initial preparation in 10000 moving frames, camera changes, physical screen layouts, restore, scene changes\n",mode,scenes-initial);
}
int main(){
#ifdef WF2_AUTO_TRIPLE
    static_assert(wf2::NativeRenderSize(7680,1440) && wf2::NativeRenderSize(11520,2160));
    static_assert(!wf2::NativeRenderSize(7680,2160) && !wf2::NativeRenderSize(11520,1440));
    static_assert(!wf2::NativeRenderSize(3840,2160) && wf2::NativeRenderSize(5760,1080) && !wf2::NativeRenderSize(7680,1080));
#elif defined(WF2_UHD)
    static_assert(wf2::targetEyeWidth==3840 && wf2::targetEyeHeight==2160 && wf2::NativeRenderSize(11520,2160));
    static_assert(!wf2::NativeRenderSize(7680,1440) && !wf2::NativeRenderSize(11520,1440));
#endif
    native_resize::image=engine;
    native_resize::verified.rva[wf2::romu::Renderer]=16;
    native_resize::verified.rva[wf2::romu::RequestedWidth]=32;
    native_resize::verified.rva[wf2::romu::RenderWidth]=48;
    LARGE_INTEGER hz;QueryPerformanceFrequency(&hz);frequency=hz.QuadPart;
    originalScene=SceneDouble;
    originalDestination=DestinationDouble;
    originalProject=ProjectDouble;
    originalUpdate=UpdateDouble;
    stopped=CreateEventW(nullptr,TRUE,FALSE,nullptr);
    settings.Open();
    wchar_t name[96];swprintf_s(name,L"Local\\WF2TripleCamera-%lu",GetCurrentProcessId());
    HANDLE map=OpenFileMappingW(FILE_MAP_ALL_ACCESS,FALSE,name);
    controls=static_cast<SharedCameraSettings*>(MapViewOfFile(map,FILE_MAP_ALL_ACCESS,0,0,sizeof(SharedCameraSettings)));
    check(controls && stopped,"test shared controls");
#ifdef WF2_AUTO_TRIPLE
    constexpr unsigned runs=6;
    Run(4,5760,1080);Run(4,7680,1440);Run(4,11520,2160);
    Run(1,11520,2160);Run(1,7680,1440);Run(1,5760,1080);
#else
    constexpr unsigned runs=2;
    Run(1,3*wf2::targetEyeWidth,wf2::targetEyeHeight);
    Run(4,3*wf2::targetEyeWidth,wf2::targetEyeHeight);
#endif
    CheckParticles();
    {
        static unsigned n=0;
        static const Camera* submitted[6]{};
        static unsigned kinds[6]{};
        originalTerrainSelect=[](void*,void*,const Camera* view,const float*,float,unsigned mode,unsigned){
            check(n<6,"unexpected terrain selection");
            submitted[n]=view;kinds[n++]=mode;
        };
        alignas(16) unsigned char owner[0x400]{};
        const auto* mainView=reinterpret_cast<Camera*>(owner+0x60);
        OutputScope scope{renderers[0],0};
        scope.terrain=owner;
        float pos[3]{};
        SelectTerrain(owner,engine,mainView,pos,12,0,0,&scope);
        check(n==3 && !kinds[0] && kinds[1]==1 && kinds[2]==1 && submitted[0]==mainView &&
              submitted[1]==&cameras[0] && submitted[2]==&cameras[2],"terrain reset and additive sides");
        SelectTerrain(owner,engine,mainView,pos,12,2,0,&scope);
        SelectTerrain(owner,engine,mainView,pos,12,0,0,nullptr);
        SelectTerrain(owner,engine,&cameras[0],pos,12,0,0,&scope);
        check(n==6 && terrainFrames==1 && kinds[3]==2,"terrain secondary cameras unchanged");
        puts("PASS primary terrain and two additional views, secondary and foreign views untouched");
    }
    {
        OutputScope scope{renderers[0],0};
        alignas(16) unsigned char field[96]{};
        Field<unsigned char>(field,0x54)=Field<unsigned char>(field,0x55)=1;
        Field<unsigned>(field,0x58)=1;
        void* eyes[3]={&cameras[0],&cameras[1],&cameras[2]};
        check(!BindFoliage(nullptr,field,eyes,3) && !BindFoliage(&scope,field,eyes,2),"stock foliage");
        check(BindFoliage(&scope,field,eyes,3) && !BindFoliage(&scope,field,eyes,3),"foliage ownership");
        check(FoliageMask(&scope,engine,1,1,true,false)==1 && FoliageMask(&scope,field,1,3,true,false)==1 &&
              FoliageMask(&scope,field,1,1,false,false)==1 && !scope.generated,"foreign foliage pass");
        for(unsigned i=0;i<3;i++)check(FoliageMask(&scope,field,1,i,i!=0,false)==(1u<<i),"foliage mask");
        check(scope.generated==7 && FoliageMask(&scope,field,1,0,false,true)==7,"all foliage buffers");
    }
    OutputScope isolated{renderers[0],0};
    auto post=Field<void*>(renderers[0],kPostProcessor);
    const OutputRect explicitRect{{11,12,100,200},0,1};
    OutputForEye(post,nullptr,&explicitRect,&isolated);
    check(copied.pixels.x==11 && !isolated.mask,"explicit region");
    OutputForEye(post,engine,nullptr,&isolated);
    check(lastTarget==engine && !isolated.mask,"custom target");
    OutputForEye(post,nullptr,nullptr,nullptr);
    OutputForEye(engine,nullptr,nullptr,&isolated);
    Field<unsigned>(renderers[0],kDrawingEye)=3;
    OutputForEye(post,nullptr,nullptr,&isolated);
    check(!copied.pixels.width && !isolated.mask,"unrelated output");
    puts("PASS final viewport, explicit regions and scoped output");
    float fov;
    check(!MakeCameras(nullptr,fov),"null camera");
    Field<float>(&source,kCameraWorld)=std::numeric_limits<float>::quiet_NaN();
    check(!MakeCameras(&source,fov),"nonfinite matrix");
    SetBase(1);
    Field<XMFLOAT4X4>(&source,kCameraWorld)._44=0;
    check(!MakeCameras(&source,fov),"invalid camera");
    wf2::RomuMetrics metrics{};
    check(!GetRomuMetrics(&metrics) && metrics.fallbacks==runs*(2*menuFrames+1) &&
          singles==metrics.fallbacks && layoutCalls==runs,"adapter metrics");
    puts("PASS menu without camera, orthographic loading, three views, transition and resume");
    check(metrics.intervals>=20000 && metrics.intervals<scenes && metrics.sceneTicks && metrics.outsideTicks,"timed intervals");
    frequency=1000000;
    const auto slowBefore=slowFrames.load(),insideBefore=sceneTicks.load(),outsideBefore=outsideTicks.load();
    Status(8);RecordInterval(1000);
    lastSceneEnd=11000;RecordInterval(17666);
    lastSceneEnd=24666;RecordInterval(34333);
    Status(2);RecordInterval(1000000);
    check(slowFrames.load()==slowBefore+1 && sceneTicks.load()==insideBefore+17000 &&
          outsideTicks.load()==outsideBefore+6666+9667,"16.67 ms threshold and rebuild separation");
    UnmapViewOfFile(controls);CloseHandle(map);CloseHandle(stopped);
    puts("PASS validation, per-camera world/inverse and adapter counters");
}
