using System;
using System.Collections.Generic;
using System.Diagnostics;

// The DLL counts source scenes before Present. Generated frames do not go
// through this callback. Reject track transitions instead of mixing runs.
sealed class SceneSample {
    public readonly List<string> Results=new List<string>();
    public string Label="Частота кадров сцены";
    public bool Running {get;private set;}
    long delayUntil,started;
    ulong first;
    string output="";
    public void Begin(long now,string resolution=""){
        output=resolution;
        started=-1;delayUntil=now+5*Stopwatch.Frequency;Running=true;
        Label="Начало через 5 секунд";
    }
    public void Abort(string reason){Running=false;Label=reason;}
    public void Tick(long now,bool triple,ulong frames){
        if(!Running)return;
        if(!triple){Abort("Сцена сменилась. Повтори замер.");return;}
        if(now<delayUntil){
            Label=String.Format("До начала {0:0} с",Math.Ceiling((double)(delayUntil-now)/Stopwatch.Frequency));return;
        }
        if(started<0){started=now;first=frames;}
        if(frames<first){Abort("Счётчик сброшен. Повтори замер.");return;}
        double duration=(double)(now-started)/Stopwatch.Frequency;
        if(duration<30){Label=String.Format("Идёт замер · осталось {0:0} с",Math.Ceiling(30-duration));return;}
        if(frames==first){Abort("Нет новых кадров. Проверь игру.");return;}
        Label=String.Format("Замер {0} · {1:0.0} FPS сцены за {2:0.0} с",Results.Count+1,(frames-first)/duration,duration);
        Results.Add(output.Length==0?Label:Label+" · "+output);Running=false;
    }
}
