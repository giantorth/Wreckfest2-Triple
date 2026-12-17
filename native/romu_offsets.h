#pragma once
#include <windows.h>
#include <bcrypt.h>
#include <cstdint>
#include <cstring>
#include <initializer_list>
#pragma comment(lib,"bcrypt.lib")

// Only the reviewed Wreckfest 2 renderer ABI is supported. No input addresses
// from configs, no learning from unknown executables and no fallback RVAs.
namespace wf2::romu {
struct Block {
    const char* name;
    unsigned length;
    const unsigned short* relocations;
    unsigned count;
    unsigned char sha[32];
};
struct Edge {unsigned from,to,field,next;};
#include "romu_signatures.inc"
static_assert(sizeof(blocks)/sizeof(blocks[0])==Renderer);
struct Offsets {
    unsigned rva[NodeCount]{};
    unsigned frameReturn=0,sceneReturn=0,updateReturn=0,destinationReturn=0,markerReturn=0,particleReturn=0;
};
struct Range {
    unsigned begin=0,length=0;
    bool Has(unsigned at,unsigned size) const {
        return begin && at>=begin && size<=length && at-begin<=length-size;
    }
};
struct Image {
    const unsigned char* bytes;
    Range text,data;
};
inline bool Sections(const unsigned char* base,Image& image){
    if(!base)return false;
    auto* dos=reinterpret_cast<const IMAGE_DOS_HEADER*>(base);
    if(dos->e_magic!=IMAGE_DOS_SIGNATURE || dos->e_lfanew<64 || dos->e_lfanew>0x100000)return false;
    auto* nt=reinterpret_cast<const IMAGE_NT_HEADERS64*>(base+dos->e_lfanew);
    if(nt->Signature!=IMAGE_NT_SIGNATURE || nt->FileHeader.Machine!=IMAGE_FILE_MACHINE_AMD64 ||
       nt->OptionalHeader.Magic!=IMAGE_NT_OPTIONAL_HDR64_MAGIC || nt->FileHeader.NumberOfSections>96 ||
       nt->OptionalHeader.SizeOfImage>0x40000000 || nt->FileHeader.SizeOfOptionalHeader!=sizeof(IMAGE_OPTIONAL_HEADER64))
        return false;
    image={base,{},{}};
    const auto* section=IMAGE_FIRST_SECTION(nt);
    for(unsigned i=0;i<nt->FileHeader.NumberOfSections;++i,++section){
        const Range range{section->VirtualAddress,section->Misc.VirtualSize};
        const auto limit=nt->OptionalHeader.SizeOfImage;
        if(!range.begin || range.begin>limit || range.length>limit-range.begin)return false;
        const auto flags=section->Characteristics;
        if(!memcmp(section->Name,".text\0\0\0",8)){
            if(image.text.begin || !(flags&IMAGE_SCN_MEM_EXECUTE) || flags&IMAGE_SCN_MEM_WRITE)return false;
            image.text=range;
        }
        if(!memcmp(section->Name,".data\0\0\0",8)){
            if(image.data.begin || !(flags&IMAGE_SCN_MEM_WRITE) || flags&IMAGE_SCN_MEM_EXECUTE)return false;
            image.data=range;
        }
    }
    return image.text.length>=largestBlock && image.data.length>=16 &&
           image.text.begin+image.text.length<=image.data.begin;
}
inline unsigned Word(const unsigned char* p){
    unsigned v;
    memcpy(&v,p,sizeof(v));
    return v;
}
inline bool Match(const unsigned char* source,const Block& block){
    unsigned char normalized[largestBlock],digest[32];
    memcpy(normalized,source,block.length);
    for(unsigned i=0;i<block.count;++i){
        const unsigned pos=block.relocations[i];
        if(pos+4>block.length)return false;
        memset(normalized+pos,0,4);
    }
    return BCryptHash(BCRYPT_SHA256_ALG_HANDLE,nullptr,0,normalized,block.length,digest,sizeof(digest))>=0 &&
           !memcmp(digest,block.sha,sizeof(digest));
}
inline bool CheckTables(const Image& image,const Offsets& found){
    const unsigned layout=found.rva[Layout],count=found.rva[Count];
    const auto* p=image.bytes;
    // Both dispatchers calculate RVAs from the image base.
    if(layout+55+Word(p+layout+51) || count+14+Word(p+count+10))return false;
    const unsigned views=Word(p+layout+60),index=Word(p+count+18),targets=Word(p+count+25);
    if(!image.text.Has(views,25*4) || !image.text.Has(index,25) || !image.text.Has(targets,16))return false;
    for(unsigned mode:{0u,1u,4u}){
        const unsigned bucket=p[index+mode];
        if(bucket>=4 || Word(p+targets+bucket*4)!=count+(mode?0x28:0x34) ||
           Word(p+views+mode*4)!=layout+(mode?0x58f:0x49))return false;
    }
    return true;
}
inline const char* Resolve(const Image& image,Offsets& result){
    // Unique stock render dispatch and HUD site. Follow verified links
    // from these two roots to every other function and global.
    constexpr unsigned char anchor[]={0x48,0x85,0xc9,0x74,0x17,0x4c,0x8b,0x40,0x58,0x48,0x8d,
        0x53,0x08,0x45,0x0f,0xb6,0x80,0xf8,0x02,0,0,0xe8};
    const auto* p=image.bytes;
    const auto* it=p+image.text.begin+7;
    const auto* end=p+image.text.begin+image.text.length;
    Offsets found{};
    while(end-it>=static_cast<ptrdiff_t>(sizeof(anchor))){
        it=static_cast<const unsigned char*>(memchr(it,anchor[0],end-it-sizeof(anchor)+1));
        if(!it)break;
        if(!memcmp(it,anchor,sizeof(anchor))){
            if(found.rva[Caller])return "ambiguous";
            found.rva[Caller]=static_cast<unsigned>(it-p-7);
        }
        ++it;
    }
    if(!found.rva[Caller])return "dispatch";
    // HUD markers are submitted outside the render call tree. Bind only
    // the car-label site, leaving other screen-space projections untouched.
    constexpr unsigned char marker[]={0x83,0xcb,1,0x4c,0x8d,0x44,0x24,0x78,0x48,0x8d,0x95,
        0x70,3,0,0,0x48,0x8b,0xc8,0xe8};
    it=p+image.text.begin;
    while(end-it>=static_cast<ptrdiff_t>(sizeof(marker))){
        it=static_cast<const unsigned char*>(memchr(it,marker[0],end-it-sizeof(marker)+1));
        if(!it)break;
        if(!memcmp(it,marker,sizeof(marker))){
            if(found.rva[Marker])return "ambiguous";
            found.rva[Marker]=static_cast<unsigned>(it-p);
        }
        ++it;
    }
    for(unsigned node=0;node<Renderer;++node){
        const unsigned at=found.rva[node];
        const auto& block=blocks[node];
        if(!image.text.Has(at,block.length) || !Match(p+at,block))return block.name;
        for(const auto& edge:edges){
            if(edge.from!=node)continue;
            if(edge.field+4>block.length || edge.next>block.length)return "manifest";
            const auto displacement=static_cast<std::int32_t>(Word(p+at+edge.field));
            const auto target=static_cast<std::int64_t>(at)+edge.next+displacement;
            if(target<=0 || target>0x40000000)return "range";
            const auto rva=static_cast<unsigned>(target);
            if(edge.to<Renderer ? !image.text.Has(rva,blocks[edge.to].length) :
               !image.data.Has(rva,edge.to==Renderer||edge.to==Effects?8:4))return "section";
            auto& previous=found.rva[edge.to];
            if(previous && previous!=rva)return "links";
            previous=rva;
        }
    }
    for(auto at:found.rva)if(!at)return "missing";
    const auto* a=found.rva;
    if(a[RequestedWidth]+4!=a[RequestedHeight] || a[RenderWidth]+4!=a[RenderHeight] ||
       (a[Renderer]&7) || (a[Effects]&7) || (a[RequestedWidth]&3) || (a[RenderWidth]&3))return "dimensions";
    for(unsigned i=Renderer;i<NodeCount;++i)
        for(unsigned j=i+1;j<NodeCount;++j)
            if(a[i]==a[j] || (i==Renderer && a[i]+4==a[j]) || (j==Effects && a[j]+4==a[i]))return "overlap";
    if(!CheckTables(image,found))return "layout";
    found.frameReturn=a[Caller]+FrameReturnOffset;
    found.sceneReturn=a[Frame]+SceneReturnOffset;
    found.updateReturn=a[Frame]+UpdateReturnOffset;
    found.destinationReturn=a[Post]+DestinationReturnOffset;
    found.markerReturn=a[Marker]+ProjectReturnOffset;
    found.particleReturn=a[Scene]+ParticleStageReturnOffset;
    result=found;
    return nullptr;
}
inline const char* CheckImage(const unsigned char* base,Offsets& result){
    __try {
        Image view{};
        if(!Sections(base,view))return "image";
        return Resolve(view,result);
    } __except(GetExceptionCode()==EXCEPTION_ACCESS_VIOLATION || GetExceptionCode()==EXCEPTION_IN_PAGE_ERROR
              ? EXCEPTION_EXECUTE_HANDLER : EXCEPTION_CONTINUE_SEARCH){return "read";}
}
// File-only preflight. The view is never executable and has no loader callbacks.
inline const char* CheckFile(const wchar_t* path,Offsets& result){
    const auto file=CreateFileW(path,GENERIC_READ,FILE_SHARE_READ,nullptr,OPEN_EXISTING,FILE_ATTRIBUTE_NORMAL,nullptr);
    if(file==INVALID_HANDLE_VALUE)return "read";
    const auto map=CreateFileMappingW(file,nullptr,PAGE_READONLY|SEC_IMAGE_NO_EXECUTE,0,0,nullptr);
    CloseHandle(file);
    if(!map)return "image";
    const auto* base=static_cast<const unsigned char*>(MapViewOfFile(map,FILE_MAP_READ,0,0,0));
    const char* reason=CheckImage(base,result);
    if(base)UnmapViewOfFile(base);
    CloseHandle(map);
    return reason;
}
}
