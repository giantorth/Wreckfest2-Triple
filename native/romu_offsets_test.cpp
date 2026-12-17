// Read-only compatibility test. Rebuild a non-executable graph in a byte vector.
#include "romu_offsets.h"
#include <cstdio>
#include <cstdlib>
#include <vector>
using namespace wf2::romu;

static void check(bool ok,const char* message){
    if(!ok){fprintf(stderr,"FAIL: %s\n",message);exit(1);}
}
static void put(unsigned char* at,unsigned word){memcpy(at,&word,sizeof(word));}
static void expect(const Image& image,const char* error){
    Offsets out{};
    const auto* why=Resolve(image,out);
    check(why && !strcmp(why,error) && !out.rva[Frame],error);
}
int wmain(int argc,wchar_t** argv){
    if(argc!=2)return 2;
    Offsets original;
    check(!CheckFile(argv[1],original),"read-only compatibility");
    const auto file=CreateFileW(argv[1],GENERIC_READ,FILE_SHARE_READ,nullptr,OPEN_EXISTING,0,nullptr);
    check(file!=INVALID_HANDLE_VALUE,"file");
    const auto map=CreateFileMappingW(file,nullptr,PAGE_READONLY|SEC_IMAGE_NO_EXECUTE,0,0,nullptr);
    check(map!=nullptr,"image");
    const auto* bytes=static_cast<const unsigned char*>(MapViewOfFile(map,FILE_MAP_READ,0,0,0));
    check(bytes!=nullptr,"mapping");
    const unsigned reference[]={0xd5db0,0xd9840,0xd6840,0x47f5a0,0xcb240,0x1ba1540,0x1a82438,0x1a880e0};
    const unsigned keys[]={Frame,Update,Scene,Layout,Graphics,Renderer,RequestedWidth,RenderWidth};
    for(unsigned i=0;i<8;++i)check(original.rva[keys[i]]==reference[i],"reviewed addresses changed");
    check(original.frameReturn==0xb4ef1 && original.updateReturn==0xd5e44 && original.sceneReturn==0xd5edf,"return sites");
    check(original.rva[Destination]==0x4e1720 && original.destinationReturn==0xd674f,"post output");
    std::vector<unsigned char> data(0x90000);
    static_assert(Renderer*0x2200+0x1000<=0x72000 && largestBlock<=0x2200);
    auto* p=data.data();
    const Image image{p,{0x1000,0x7f000},{0x80000,0x10000}};
    unsigned loc[NodeCount]{};
    for(unsigned i=0;i<Renderer;++i){
        loc[i]=0x1000+((i*(Renderer-1))%Renderer)*0x2200;
        memcpy(p+loc[i],bytes+original.rva[i],blocks[i].length);
    }
    loc[Renderer]=0x80100;
    loc[Effects]=0x80200;
    loc[RenderWidth]=0x81000;loc[RenderHeight]=loc[RenderWidth]+4;
    loc[RequestedWidth]=0x84028;loc[RequestedHeight]=loc[RequestedWidth]+4;
    for(const auto& edge:edges)
        put(p+loc[edge.from]+edge.field,loc[edge.to]-loc[edge.from]-edge.next);
    const auto* oldLayout=bytes+original.rva[Layout];
    const auto* oldCount=bytes+original.rva[Count];
    put(p+loc[Layout]+51,0u-loc[Layout]-55);
    put(p+loc[Layout]+60,0x76000);
    put(p+loc[Count]+10,0u-loc[Count]-14);
    put(p+loc[Count]+18,0x77000);
    put(p+loc[Count]+25,0x78000);
    for(unsigned i=0;i<25;++i){
        put(p+0x76000+i*4,Word(bytes+Word(oldLayout+60)+i*4)-original.rva[Layout]+loc[Layout]);
        p[0x77000+i]=bytes[Word(oldCount+18)+i];
    }
    for(unsigned i=0;i<4;++i)
        put(p+0x78000+i*4,Word(bytes+Word(oldCount+25)+i*4)-original.rva[Count]+loc[Count]);
    UnmapViewOfFile(bytes);CloseHandle(map);CloseHandle(file);
    Offsets moved{};
    check(!Resolve(image,moved) && !memcmp(moved.rva,loc,sizeof(loc)),"reordered renderer");
    check(moved.frameReturn==loc[Caller]+33 && moved.updateReturn==loc[Frame]+148 &&
          moved.sceneReturn==loc[Frame]+303,"relocated return sites");
    check(moved.destinationReturn==loc[Post]+0x16f,"relocated output");
    check(moved.markerReturn==loc[Marker]+23 && original.markerReturn==0x75c77a &&
          original.rva[Project]==0xfec380,"marker projection");
    p[loc[Project]+0x13]^=1;expect(image,"Project");p[loc[Project]+0x13]^=1;
    memcpy(p+0x72000,p+loc[Marker],blocks[Marker].length);expect(image,"ambiguous");
    memset(p+0x72000,0,blocks[Marker].length);
    check(original.particleReturn==0xd6e64 && original.rva[Effects]==0x1ba1a00 &&
        original.rva[ParticleStage]==0x455880 && moved.particleReturn==loc[Scene]+0x624,"particle stage");
    check(original.rva[ParticleStage]+ParticleFinishReturnOffset==0x455cdd &&
          original.rva[MapInstances]==0x596ba0 && original.rva[ParticleFinish]==0x548fb0,"particle upload");
    check(original.rva[Scene]+FoliageViewsReturnOffset==0xd7285 &&
          original.rva[Scene]+FoliageGenerateReturnOffset==0xd7299 &&
          original.rva[FoliageCount]==0x4d3970 && original.rva[GridCount]==0x56b300,"foliage view ABI");
    p[loc[GridCount]+3]^=8;expect(image,"GridCount");p[loc[GridCount]+3]^=8;
    check(original.rva[Scene]+TerrainViewReturnOffset==0xd7bbc &&
          original.rva[TerrainUpdate]+TerrainSelectReturnOffset==0x477d72,"terrain sites");
    p[loc[TerrainCollect]+3]^=8;expect(image,"TerrainCollect");p[loc[TerrainCollect]+3]^=8;
    printf("PASS reference, %u relocated blocks, 6 data addresses and all return sites\n",unsigned(Renderer));
    p[loc[Destination]+3]^=8;expect(image,"Destination");p[loc[Destination]+3]^=8;
    p[loc[ViewportState]+30]^=1;expect(image,"ViewportState");p[loc[ViewportState]+30]^=1;
    p[loc[Caller]+7]^=1;expect(image,"dispatch");p[loc[Caller]+7]^=1;
    memcpy(p+0x72000,p+loc[Caller],blocks[Caller].length);expect(image,"ambiguous");
    memset(p+0x72000,0,blocks[Caller].length);
    p[loc[Scene]+0x7f]^=8;expect(image,"Scene");p[loc[Scene]+0x7f]^=8;
    p[loc[Frame]+278]^=4;expect(image,"links");p[loc[Frame]+278]^=4;
    p[loc[Frame]+116]^=8;expect(image,"dimensions");p[loc[Frame]+116]^=8;
    p[0x76004]^=1;expect(image,"layout");p[0x76004]^=1;
    p[loc[Height]+2]^=4;expect(image,"dimensions");p[loc[Height]+2]^=4;
    put(p+loc[Caller]+3,loc[Frame]-loc[Caller]-7);expect(image,"section");
    put(p+loc[Caller]+3,0x7fffffff);expect(image,"range");
    puts("PASS rejection of missing, ambiguous, changed ABI, conflicting links, dimensions, layout and invalid targets");
}
