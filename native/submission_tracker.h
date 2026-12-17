#pragma once
#include <d3d12.h>
#include <cstdint>
namespace wf2 {
HRESULT StartSubmissionTracker(ID3D12Device*);
void TrackPrivateCopy(ID3D12GraphicsCommandList*);
void SealTrackedSubmission();
bool TrackedSubmissionComplete();
bool PrivateResourcesIdle();
bool TrackedSubmissionQueued();
unsigned TrackedListCount();
bool IsOnlyTrackedList(ID3D12GraphicsCommandList*);
bool TrackOrderedConsumer(ID3D12GraphicsCommandList*,ID3D12CommandQueue*);
struct SceneSurface;
void WatchAtlasDestinations(ID3D12Resource* const (&resources)[3]);
HRESULT ScheduleAtlas(ID3D12GraphicsCommandList*,ID3D12CommandQueue*,
                      const SceneSurface (&sources)[3][3],const SceneSurface (&destinations)[3],UINT eyeWidth);
HRESULT AtlasSubmissionStatus();
bool ConsumeAtlasSubmission();
struct SubmissionAudit {
    uint64_t consumer=0;
    uint64_t expectedQueue=0;
    uint64_t consumerOrder=0;
    uint64_t consumerQueue=0;
    uint32_t count=0;
    uint32_t insertionBatch=0;
    uint32_t consumerIndex=0;
    uint32_t notQueued=0;
    uint32_t queueMismatch=0;
    struct Producer {
        uint64_t list=0;
        uint64_t fenceAtConsumer=0;
        uint64_t submitOrder=0;
        uint64_t submitQueue=0;
        uint32_t type=0;
    } producers[32]{};
    uint64_t replacedForward=0;
    uint64_t sceneGenerations=0;
    uint64_t skippedStockAmbientOcclusion=0;
    uint64_t projectedCarMarkers=0;
};
void GetSubmissionAudit(SubmissionAudit*);
HRESULT SubmissionTrackingError();
void StopSubmissionTracker();
bool GetTrackedSubmission(ID3D12CommandQueue**,ID3D12Fence**,uint64_t*);
bool ResetTrackedSubmission();
}
