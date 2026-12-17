#include <cstddef>
#include <cstdio>
#include "TelemetryDataFormatPino.h"
using namespace romu::GameTelemetry::Pino;
static_assert(sizeof(Packet::Main)==1218);
static_assert(offsetof(Packet::Main,header)==0 && offsetof(Packet::Header,packetType)==4 &&
              offsetof(Packet::Header,statusFlags)==5 && offsetof(Packet::Header,sessionTime)==6);
static_assert(offsetof(Packet::Main,session)+offsetof(Session,status)==1063);
static_assert(offsetof(Packet::Main,playerStatusFlags)==1090);
static_assert(PACKET_TYPE_MAIN==0 && GAME_STATUS_IN_RACE==32 && GAME_STATUS_PAUSED==1 &&
              GAME_STATUS_MULTIPLAYER_CLIENT==8 && GAME_STATUS_MULTIPLAYER_SERVER==16 &&
              GAME_STATUS_REPLAY==2 && GAME_STATUS_SPECTATE==4 && PLAYER_STATUS_IN_RACE==1);
static_assert(SESSION_STATUS_NONE==0 && SESSION_STATUS_PRE_RACE==1 && SESSION_STATUS_COUNTDOWN==2 &&
              SESSION_STATUS_RACING==3 && SESSION_STATUS_ABANDONED==4 && SESSION_STATUS_POST_RACE==5);
int main(){
    if(Packet::Header{}.signature!=1869769584u)return 1;
    std::puts("PASS installed Pino packet format and flags");
    return 0;
}
