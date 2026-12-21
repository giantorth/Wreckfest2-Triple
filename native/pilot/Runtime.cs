using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

sealed class Bundle {
    public readonly string Root;
    const string Module="wf2-triple-v54-native";
    public string Controller {get; private set;}
    public Bundle(string root){Root=root;}
    public static Stream Open(string name){
        var s=Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
        if(s==null)throw new IOException("Missing component "+name);
        return s;
    }
    static string Hash(byte[] b){
        using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(b)).Replace("-","");
    }
    static byte[] Bytes(string key){
        using(var s=Open(key))using(var b=new MemoryStream()){s.CopyTo(b);return b.ToArray();}
    }
    public static void AtomicWrite(string path,byte[] value){
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){f.Write(value,0,value.Length);f.Flush(true);}
            if(File.Exists(path))File.Replace(temp,path,null);
            else File.Move(temp,path);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    static void CheckFile(string path,byte[] bytes){
        if(!File.Exists(path) || new FileInfo(path).Length!=bytes.Length || !File.ReadAllBytes(path).SequenceEqual(bytes))
            AtomicWrite(path,bytes);
    }
    public void Prepare(){
        var c=Bytes("control");var m=Bytes("engine");
        string dir=Path.Combine(Root,"bin",Hash(c.Concat(m).ToArray()).Substring(0,20));
        Controller=Path.Combine(dir,Module+"-control.exe");
        CheckFile(Path.Combine(dir,"MinHook.txt"),Bytes("MinHook.txt"));
        CheckFile(Path.Combine(dir,Module+".dll"),m);
        CheckFile(Controller,c);
    }
#if QA
    public Func<int,string,string> TestController;
    public string Run(int pid,string verb){
        if(TestController==null || pid!=Process.GetCurrentProcess().Id)throw new InvalidOperationException("Unexpected test command");
        return TestController(pid,verb);
    }
#else
    public string Run(int pid,string verb){
        bool read=verb=="inspect"||verb=="preflight";
        if(!read && verb!="start-triple" && verb!="stop-triple")throw new InvalidOperationException();
        if(!read)Prepare();
        using(var p=new Process()){
            p.StartInfo=new ProcessStartInfo(Controller,pid+" "+verb){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,
                WorkingDirectory=Path.GetDirectoryName(Controller)
            };
            p.Start();
            var output=p.StandardOutput.ReadToEndAsync();
            var error=p.StandardError.ReadToEndAsync();
            if(read && !p.WaitForExit(9000)){
                try{p.Kill();}catch(InvalidOperationException){}
                return "read_timeout";
            }
            p.WaitForExit();
            string result=output.Result.Trim();
            if(p.ExitCode==0 || p.ExitCode==3 || p.ExitCode==4)return result;
            return "failure "+error.Result.Trim()+" "+result;
        }
    }
#endif
}

sealed class Preferences {
    public decimal Height,Pitch,Fov=50;
    public bool Own,Skip;
    static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    public void Save(string dir){
        string s=String.Join("\n",Height.ToString(Inv),Pitch.ToString(Inv),Fov.ToString(Inv),Own?"1":"0",Skip?"1":"0");
        Bundle.AtomicWrite(Path.Combine(dir,"profile.txt"),System.Text.Encoding.UTF8.GetBytes(s));
    }
    public static Preferences Load(string dir){
        var file=Path.Combine(dir,"profile.txt");
        // Keep the old 4K profile read-only. Save any subsequent edits only
        // inside the universal edition's own directory.
        if(!File.Exists(file) && Path.GetFileName(dir)=="Universal")
            file=Path.Combine(Path.GetDirectoryName(dir),"UHD","profile.txt");
        if(!File.Exists(file))return new Preferences();
        var lines=File.ReadAllLines(file);
        decimal h,p,f;
        if(lines.Length!=5 || !Decimal.TryParse(lines[0],NumberStyles.Float,Inv,out h) ||
            !Decimal.TryParse(lines[1],NumberStyles.Float,Inv,out p) || !Decimal.TryParse(lines[2],NumberStyles.Float,Inv,out f) ||
            h< -50 || h>50 || p< -30 || p>30 || f<30 || f>100)throw new FormatException("Check the saved camera profile.");
        return new Preferences{Height=h,Pitch=p,Fov=f,Own=lines[3]=="1",Skip=lines[4]=="1"};
    }
    public string Import(string path){
        if(!String.Equals(Path.GetExtension(path),".ini",StringComparison.OrdinalIgnoreCase))
            throw new FormatException("Select app.ini from the iRacing folder.");
        var file=IRacingCameraImport.Read(path,30,100);
        if(file.PitchDegrees.HasValue && Math.Abs(file.PitchDegrees.Value)>30)throw new FormatException("The tilt is outside ±30°. Set up the camera manually.");
        if(!file.HeightCentimetres.HasValue && !file.PitchDegrees.HasValue && !file.VerticalFov.HasValue)
            throw new FormatException(file.FovOutsideRange?"The vertical FOV is outside 30–100°.":"The [View] section has no camera settings. Select another app.ini.");
        Height=file.HeightCentimetres??Height;Pitch=file.PitchDegrees??Pitch;
        Fov=file.VerticalFov??Fov;Own=Own||file.VerticalFov.HasValue;
        var fields=new List<string>();
        if(!file.HeightCentimetres.HasValue)fields.Add("height");
        if(!file.PitchDegrees.HasValue)fields.Add("tilt");
        if(!file.VerticalFov.HasValue)fields.Add("FOV");
        if(fields.Count==0)return "Imported from iRacing. Tilt was calculated from the horizon position.";
        return "Partial import. Unchanged: "+String.Join(", ",fields)+"."+(file.FovOutsideRange?" FOV is outside 30–100°.":"");
    }
    public void Write(MemoryMappedViewAccessor s){
        int seq=s.ReadInt32(0);
        if((seq&1)!=0)seq++;
        s.Write(0,seq+1);
        Thread.MemoryBarrier();
        s.Write(4,(float)Height/100);s.Write(8,(float)Pitch);s.Write(12,(float)Fov);s.Write(16,Own?1:0);
        Thread.MemoryBarrier();s.Write(0,seq+2);
    }
}

sealed class DesktopLayout {
    [StructLayout(LayoutKind.Sequential)]
    public struct Bounds {
        public int Left,Top,Right,Bottom;
        public Bounds(int x,int y,int w,int h){Left=x;Top=y;Right=x+w;Bottom=y+h;}
        public int Width {get{return Right-Left;}}
        public int Height {get{return Bottom-Top;}}
        public bool Supported {get{return (Width==1920 && Height==1080) || (Width==2560 && Height==1440) || (Width==3840 && Height==2160);}}
        // A Wine virtual desktop or merged display with room for all three views.
        public bool Merged {get{return Width%3==0 && Third(1).Supported;}}
        public Bounds Third(int i){return new Bounds(Left+i*(Width/3),Top,Width/3,Height);}
        public bool SameRow(Bounds b){return Top==b.Top && Bottom==b.Bottom && Width==b.Width;}
        public bool Member(Bounds b){return SameRow(b) && (Left==b.Left || Left==b.Right || Right==b.Left);}
    }
    delegate bool Callback(IntPtr monitor,IntPtr dc,ref Bounds bounds,IntPtr user);
    [DllImport("user32.dll")]static extern bool EnumDisplayMonitors(IntPtr dc,IntPtr rect,Callback callback,IntPtr data);
    [DllImport("user32.dll")]static extern IntPtr MonitorFromWindow(IntPtr window,uint flags);
    public readonly bool Ready;
    public readonly string Title,Info;
    public readonly Bounds Center;
    public string Name {get{return !Ready?"":Center.Height==1080?"Full HD":Center.Height==1440?"2K":"4K";}}
    public string Eye {get{return Ready?Center.Width+" × "+Center.Height:"";}}
    public string Output {get{return !Ready?"":(Center.Width==3840?"11520":(3*Center.Width).ToString())+" × "+Center.Height;}}
    public bool SameGroup(DesktopLayout other){
        return other!=null && Ready && other.Ready && Center.Equals(other.Center);
    }
    public DesktopLayout(params Bounds[] screens):this(null,screens){}
    // Same preference order as native_resize::Span. When possible the game
    // monitor is the centre, otherwise use it as the right or left panel.
    public DesktopLayout(Bounds? game,Bounds[] screens){
        // Treat a merged desktop as its three views, as native_resize::Span does.
        if(game.HasValue && game.Value.Merged)game=game.Value.Third(1);
        screens=screens.SelectMany(b=>b.Merged?new[]{b.Third(0),b.Third(1),b.Third(2)}:new[]{b}).ToArray();
        var candidates=screens.Where(c=>c.Supported &&
            screens.Any(l=>l.Right==c.Left && c.SameRow(l)) &&
            screens.Any(r=>r.Left==c.Right && c.SameRow(r))).Distinct().ToArray();
        if(candidates.Length==0){
            Title=screens.GroupBy(b=>new {b.Width,b.Height}).Any(g=>g.First().Supported && g.Count()>=3)?
                "The screens do not form a single row":"Three matching screens not found";
            Info=screens.Length==0?"Could not read the monitor layout.":
                "Windows reports "+String.Join("  /  ",screens.OrderBy(b=>b.Left).Select(b=>b.Width+"×"+b.Height));
            return;
        }
        if(game.HasValue){
            Bounds current=game.Value;
            var matching=candidates.Where(c=>c.Member(current)).OrderBy(c=>c.Left==current.Left?0:c.Left<current.Left?1:2).ToArray();
            if(matching.Length==0){
                Title="Game window is outside the group";
                Info="Move the Wreckfest 2 window to any of the three adjacent monitors.";
                return;
            }
            Center=matching[0];
        }else if(candidates.Length==1)Center=candidates[0];
        else{
            Title="Several monitor groups qualify";
            Info="Open the game on the centre monitor of the group you want.";
            return;
        }
        Ready=true;
        Title="Three screens ready";
        Info="Each screen: "+Eye+". Combined window: "+Output+".";
    }
    public static DesktopLayout Read(IntPtr window){
        var screens=new List<Bounds>();
        var monitor=window==IntPtr.Zero?IntPtr.Zero:MonitorFromWindow(window,0);
        Bounds? anchor=window==IntPtr.Zero?(Bounds?)null:default(Bounds);
        bool ok=EnumDisplayMonitors(IntPtr.Zero,IntPtr.Zero,delegate(IntPtr m,IntPtr dc,ref Bounds b,IntPtr x){
            screens.Add(b);
            if(m==monitor)anchor=b;
            return true;
        },IntPtr.Zero);
        return new DesktopLayout(anchor,ok?screens.ToArray():new Bounds[0]);
    }
}

// One handle for the lifetime of a particular game, including across track changes.
sealed class GameLink : IDisposable {
    public readonly Process Game;
    public readonly int Id;
    public bool Compatible,Loaded,Blocked;
    public string Problem="";
    public uint State,Error;
    public ulong Frames;
    public double Rate;
    public float Lens;
    MemoryMappedFile map;
    MemoryMappedViewAccessor channel;
    long startSample;
    ulong baseFrames;
    public long Checked;
    public bool Alive {get{try{return !Game.HasExited;}catch{return false;}}}
    public bool Active {get{return (State>=1 && State<=5)||State==8||State==9||Error!=0;}}
    public bool Drawing {get{return State==5 && Error==0 && Frames!=0;}}
    public GameLink(Process p){Game=p;Id=p.Id;}
    public static GameLink Find(out bool many){
        var games=Process.GetProcessesByName("Wreckfest2");
        many=games.Length>1;
        if(games.Length==1)return new GameLink(games[0]);
        foreach(var p in games)p.Dispose();return null;
    }
    public void Accept(string response, Preferences profile){
        string word=response.Split(' ')[0];
        Compatible=word=="ready"||word=="can_span"||word=="loaded";
        Loaded=word=="loaded";
        Problem=Compatible?"":Explain(response);
        Blocked=word=="conflict" || word=="multiple" || (word=="incompatible" && response!="incompatible read");
        if(!Compatible)return;
        if(channel==null){
            map=MemoryMappedFile.CreateOrOpen(@"Local\WF2TripleCamera-"+Id,40);
            channel=map.CreateViewAccessor(0,40);
            profile.Write(channel);
        }
        Sample();
    }
    public void Write(Preferences p){if(Compatible && channel!=null)p.Write(channel);}
    public void Sample(){
        if(channel==null || !Compatible)return;
        State=channel.ReadUInt32(24);Error=channel.ReadUInt32(28);
        Frames=channel.ReadUInt64(32);Lens=channel.ReadSingle(20);
        long now=Stopwatch.GetTimestamp();
        if(!Drawing || startSample==0 || Frames<baseFrames){
            Rate=0;startSample=Drawing?now:0;baseFrames=Frames;
        }else if(now-startSample>=Stopwatch.Frequency*1.5){
            Rate=(double)(Frames-baseFrames)*Stopwatch.Frequency/(now-startSample);
            startSample=now;baseFrames=Frames;
        }
    }
    public void Dispose(){
        if(channel!=null)channel.Dispose();
        if(map!=null)map.Dispose();
        Game.Dispose();
    }
    public static string Explain(string result){
        if(result.StartsWith("conflict")||result.StartsWith("multiple"))return "Another triple-screen mod is already loaded in the game. Restart the game.";
        if(result.StartsWith("incompatible read"))return "The game file is not accessible yet. Checking again.";
        if(result.StartsWith("incompatible") || result.Contains("native_resize=1306"))return "This game build failed the compatibility check. The mod was not enabled.";
        if(result.Contains("native_restore="))return "Could not restore the window. Restart the game in windowed mode.";
        if(result.StartsWith("missing"))return "Mod files are missing. Restart the app to restore them.";
        if(result.Contains("native_resize=1610"))return "Select windowed mode in the game and try again.";
        if(result=="monitor_layout" || result.Contains("native_resize=50") || result.Contains("module returned error 50"))return "Move the game to any screen in the selected group and check the monitor layout.";
        if(result.Contains("native_resize=24")||result.Contains("module returned error 24"))return "The game rejected the combined resolution. Check windowed mode and try without DLSS.";
        if(result.StartsWith("window_size")||result.Contains("native_resize=21"))return "Restore the Wreckfest 2 window and wait for the game to load.";
        if(result=="busy")return "Wait for the previous command to finish.";
        if(result.Contains("native_resize=1460")||result.Contains("timed out"))return "The game is taking too long to respond. Wait for it to load and check its window.";
        if(result.StartsWith("failure") && result.Contains("open game"))return "Run the game and this app with the same privileges.";
        if(result.StartsWith("native_resize="))return "Could not expand the game window. Check windowed mode and the screen layout.";
        if(result.StartsWith("failure"))return "The command failed. Check that the game is in windowed mode and try again.";
        return "Cannot check the game. Reconnecting.";
    }
}
