using System;
using System.Collections.Generic;
using System.Diagnostics;

// The DLL counts source scenes before Present. Generated frames do not go
// through this callback. Reject track transitions instead of mixing runs.
sealed class SceneSample {
    public readonly List<string> Results=new List<string>();
    public string Label="Scene frame rate";
    public bool Running {get;private set;}
    long delayUntil,started;
    ulong first;
    string output="";
    public void Begin(long now,string resolution=""){
        output=resolution;
        started=-1;delayUntil=now+5*Stopwatch.Frequency;Running=true;
        Label="Starting in 5 seconds";
    }
    public void Abort(string reason){Running=false;Label=reason;}
    public void Tick(long now,bool triple,ulong frames){
        if(!Running)return;
        if(!triple){Abort("The scene changed. Measure again.");return;}
        if(now<delayUntil){
            Label=String.Format("Starting in {0:0} s",Math.Ceiling((double)(delayUntil-now)/Stopwatch.Frequency));return;
        }
        if(started<0){started=now;first=frames;}
        if(frames<first){Abort("The counter was reset. Measure again.");return;}
        double duration=(double)(now-started)/Stopwatch.Frequency;
        if(duration<30){Label=String.Format("Measuring · {0:0} s left",Math.Ceiling(30-duration));return;}
        if(frames==first){Abort("No new frames. Check the game.");return;}
        Label=String.Format("Run {0} · {1:0.0} scene FPS over {2:0.0} s",Results.Count+1,(frames-first)/duration,duration);
        Results.Add(output.Length==0?Label:Label+" · "+output);Running=false;
    }
}
