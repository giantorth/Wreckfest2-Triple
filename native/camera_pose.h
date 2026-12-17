#pragma once
#include <DirectXMath.h>
#include <cmath>
namespace wf2 {
inline DirectX::XMFLOAT4X4 EyeWorld(const DirectX::XMFLOAT4X4& input,unsigned eye,float height,float pitch,float fov,float aspect){
    using namespace DirectX;
    XMFLOAT4X4 world=input;
    world._41+=world._21*height;world._42+=world._22*height;world._43+=world._23*height;
    float yaw=(eye==0?-1.f:eye==2?1.f:0.f)*2.f*std::atan(std::tan(fov*.5f)*aspect);
    XMStoreFloat4x4(&world,XMMatrixRotationY(yaw)*XMMatrixRotationX(-pitch*.01745329252f)*XMLoadFloat4x4(&world));
    return world;
}
}
