using System;
using System.Diagnostics;
using System.Net.Sockets;
using System.Threading.Tasks;

sealed partial class Pilot {
    RaceFeed feed;
    bool pendingConfig,feedConfigured,portBusy;
    long retryConfigAt;
    // Clicking the button is independent of UDP, session type, pause and game focus.
    bool CanStart {get{return layout.Ready && link!=null && link.Compatible && !link.Blocked && !Active && installError.Length==0;}}
    enum RaceAction { Wait, Enable, Disable }
    RaceAction Decide(long now){
        if(closed || commanding || polling || link==null || !link.Compatible || !options.Auto || feed==null || !feedConfigured)return RaceAction.Wait;
        if(Active)return feed.Gate.MayStop(now) && link.Error==0 && link.State!=9?RaceAction.Disable:RaceAction.Wait;
        return CanStart && !binding && feed.Gate.MayStart(now) && GameFocused()?RaceAction.Enable:RaceAction.Wait;
    }
    void DisconnectFeed(){
        if(feed!=null)feed.Dispose();
        feed=null;feedConfigured=false;
    }
    static bool RunningGame(){
        var games=Process.GetProcessesByName("Wreckfest2");
        foreach(var p in games)p.Dispose();
        return games.Length>0;
    }
    void SetupFeed(){
        pendingConfig=portBusy=false;feedNote="";feedConfigured=false;
        if(!options.Auto)DisconnectFeed();
        retryConfigAt=clock.ElapsedMilliseconds+12000;
        try{
            if(options.Auto && feed==null)feed=new RaceFeed();
            string path=TelemetrySettings.Locate();
            if(path==null){
                if(options.Auto){
                    pendingConfig=true;
                    feedNote="Telemetry profile not found. Start the game and close it once. Manual activation is available.";
                }
                return;
            }
            bool canEdit=!RunningGame();
            bool enabled=TelemetrySettings.Configure(path,package.Root,options.Auto,canEdit);
            pendingConfig=enabled!=options.Auto;
            feedConfigured=enabled && options.Auto;
            if(pendingConfig)feedNote=options.Auto?
                "Keep the panel open and restart the game to use auto-start. Manual activation is available now.":
                "Auto-start is off. To restore the original config, close the game before exiting the panel.";
        }catch(SocketException){
            portBusy=true;retryConfigAt=clock.ElapsedMilliseconds+3000;
            feedNote="Another program is using local port 32154, so auto-start is waiting for it. Manual activation still works.";
        }catch(InvalidOperationException ex){
            feedNote=ex.Message;
        }catch{
            feedNote="No local telemetry. You can enable Triple manually from the game menu.";
        }finally{ShowBinding();}
    }
    async Task DriveRace(){
        switch(Decide(clock.ElapsedMilliseconds)){
            case RaceAction.Enable:await Command(true,true);break;
            case RaceAction.Disable:
                feed.Gate.TriedStop=true;
                await Command(false,true);break;
        }
    }
    void NoteCommand(bool start,bool automatic){
        ReleaseKeys();
        if(feed==null)return;
        var gate=feed.Gate;
        // A start/stop pair before the first race packet must not consume
        // the next race. A stop on track must suppress an immediate restart.
        if((start && automatic) || (!automatic && gate.Current==RaceGate.Phase.Race))gate.Hold();
        // Only a session started by telemetry may be stopped by telemetry.
        gate.Managed=start && automatic;
        if(start)gate.TriedStop=false;
    }
    void UpdateAutoStatus(ref string status,ref string detail){
        if(!options.Auto || feed==null || !feedConfigured || !RacePage || !CanStart)return;
        var gate=feed.Gate;
        if(!gate.Fresh(clock.ElapsedMilliseconds))return;
        if(gate.Current==RaceGate.Phase.Lobby){
            status="Online lobby";
            detail="Enable it now or wait for the race to start.";
        }else if(gate.Attempted && gate.Current==RaceGate.Phase.Race){
            status="Manual activation available";
            detail="Auto-start resumes in the next race.";
        }
    }
}
