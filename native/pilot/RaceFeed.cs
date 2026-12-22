using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32;

// The game ships telemetry/TelemetryDataFormatPino.h, packed revision 7.
// Ignore the other packet families and unknown revisions instead of guessing.
sealed class RaceGate {
    public const int MainSize=1218,StatusOffset=1063,PlayerOffset=1090;
    // Pino game flags. A network role is independent of the local driver's state.
    const int Paused=1, Client=8, Server=16, OnTrack=32, PlayerOnTrack=1;
    public enum Phase {Unknown, Menu, Lobby, Race, Other}
    public Phase Current {get;private set;}
    long since,last;
    int count,prevSession,prevTime;
    public bool Attempted {get;private set;}
    public bool Managed {get;set;}
    public bool TriedStop {get;set;}
    public void Hold(){Attempted=true;}
    public void Reset(){Current=Phase.Unknown;count=prevSession=prevTime=0;last=since=0;Attempted=Managed=TriedStop=false;}
    public bool Fresh(long now){return count>0 && now>=last && now-last<1700;}
    public bool MayStart(long now){
        return Fresh(now) && Current==Phase.Race && !Attempted && count>=2 && last-since>=250;
    }
    public bool MayStop(long now){
        return Managed && !TriedStop && Fresh(now) && Current==Phase.Menu && count>=2 && last-since>=900;
    }
    public void Packet(byte[] b,int length,long ms){
        if(length!=MainSize || b.Length<length || BitConverter.ToUInt32(b,0)!=1869769584u || b[4]!=0)return;
        int flags=b[5],stage=b[StatusOffset],player=b[PlayerOffset];
        int time=BitConverter.ToInt32(b,6);
        // Replays, spectator mode and unknown flags never trigger either command.
        Phase next=(flags&~(Paused|Client|Server|OnTrack))!=0?Phase.Other:
            stage==0 && (flags&OnTrack)==0?((flags&(Client|Server))==0?Phase.Menu:Phase.Lobby):
            (flags&OnTrack)!=0 && (player&PlayerOnTrack)!=0 && stage>=1 && stage<=3?Phase.Race:Phase.Other;
        bool newRun=next==Phase.Race &&
            ((prevSession>=3 && stage<=2) || (stage==3 && prevSession==3 && time>=0 && time<2500 && prevTime>time+3500));
        if(newRun || stage==4 || stage==5)Attempted=false;
        if(!Fresh(ms) || next!=Current || newRun){since=ms;count=0;Current=next;}
        count++;last=ms;prevTime=time;prevSession=stage;
        if((Current==Phase.Menu || Current==Phase.Lobby) && count>=2 && last-since>=500)Attempted=false;
    }
}

sealed class RaceFeed : IDisposable {
    public const int Port=32154;
    readonly Socket socket=new Socket(AddressFamily.InterNetwork,SocketType.Dgram,ProtocolType.Udp);
    readonly byte[] data=new byte[8192];
    public readonly RaceGate Gate=new RaceGate();
    public int BoundPort {get{return ((IPEndPoint)socket.LocalEndPoint).Port;}}
    [DllImport("kernel32.dll")]static extern bool SetHandleInformation(IntPtr handle,int mask,int flags);
    public RaceFeed(int port=Port){
        try{
            // A controller process would otherwise inherit the socket and keep
            // the port busy after the panel closes it.
            SetHandleInformation(socket.Handle,1,0);
            socket.ExclusiveAddressUse=true;
            socket.ReceiveBufferSize=1024*1024;
            socket.Bind(new IPEndPoint(IPAddress.Loopback,port));socket.Blocking=false;
        }catch{socket.Dispose();throw;}
    }
    public void Drain(long ms,bool accept){
        // Bounded work even if another local program floods the port.
        for(int i=0;i<512 && socket.Poll(0,SelectMode.SelectRead);i++){
            try{
                int n=socket.Receive(data);
                if(accept)Gate.Packet(data,n,ms);
            }catch(SocketException ex){
                if(ex.SocketErrorCode==SocketError.WouldBlock)break;
                if(ex.SocketErrorCode!=SocketError.MessageSize)throw;
            }
        }
    }
    public void Dispose(){socket.Dispose();}
}

static class TelemetrySettings {
    const string Entry="{\"enabled\":1,\"ip\":\"127.0.0.1\",\"port\":\"32154\"}";
    static readonly UTF8Encoding utf8=new UTF8Encoding(false,true);
    public static string Locate(){
        var user=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var roots=new List<string>{Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),Path.Combine(user,"Documents")};
        foreach(var cloud in new[]{Environment.GetEnvironmentVariable("OneDrive"),Path.Combine(user,"OneDrive")}){
            if(String.IsNullOrEmpty(cloud))continue;
            roots.Add(Path.Combine(cloud,"Документы"));roots.Add(Path.Combine(cloud,"Documents"));
        }
        string active="";
        try{
            object value=Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam\ActiveProcess","ActiveUser",null);
            if(value is int && (int)value!=0)active=(76561197960265728L+unchecked((uint)(int)value)).ToString(CultureInfo.InvariantCulture);
        }catch{}
        var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var docs in roots){
            if(String.IsNullOrEmpty(docs))continue;
            string folder=Path.Combine(docs,"My Games","Wreckfest 2");
            if(!Directory.Exists(folder))continue;
            foreach(string account in Directory.GetDirectories(folder)){
                string name=Path.GetFileName(account);
                if(!Regex.IsMatch(name,@"^\d{17}$") || (active!="" && name!=active))continue;
                string file=Path.Combine(account,"savegame","telemetry","config.json");
                if(File.Exists(file))paths.Add(file);
            }
        }
        // A second Documents tree can be an unrelated backup.
        return paths.Count==1?paths.First():null;
    }
    static object[] Outputs(string text){
        var json=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(text.TrimStart('\uFEFF'));
        if(json==null || !json.ContainsKey("udp") || !(json["udp"] is System.Collections.IList))throw new FormatException();
        return ((System.Collections.IList)json["udp"]).Cast<object>().ToArray();
    }
    static string Backup(string root,string path){
        string id;
        using(var hash=System.Security.Cryptography.SHA256.Create())
            id=BitConverter.ToString(hash.ComputeHash(utf8.GetBytes(path.ToLowerInvariant())),0,8).Replace("-","");
        return Path.Combine(root,"telemetry-"+id+".bak");
    }
    static string Insert(string source){
        var pos=Regex.Matches(source,"\"udp\"\\s*:\\s*\\[");
        if(pos.Count!=1)throw new FormatException();
        int at=pos[0].Index+pos[0].Length;
        var list=Outputs(source);
        string text=source.Insert(at,"\n        "+Entry+(list.Length>0?",":""));
        if(Outputs(text).Length!=list.Length+1)throw new FormatException();
        return text;
    }
    public static bool Configure(string path,string root,bool enable,bool writable){
        if(path==null || !File.Exists(path) || new FileInfo(path).Length>262144)throw new IOException();
        byte[] before=File.ReadAllBytes(path);
        string original=utf8.GetString(before);
        var list=Outputs(original);
        string backup=Backup(root,path);
        if(!enable){
            if(!File.Exists(backup))return false;
            var saved=File.ReadAllBytes(backup);
            if(before.SequenceEqual(saved))return false;
            if(Insert(utf8.GetString(saved))!=original){
                if(!original.Contains(Entry))return false;
                throw new InvalidOperationException("The config was changed externally. The local output was left as is.");
            }
            if(!writable)return true;
            if(!File.ReadAllBytes(path).SequenceEqual(before))throw new IOException();
            Bundle.AtomicWrite(path,saved);return false;
        }
        foreach(var o in list){
            var output=o as Dictionary<string,object>;
            if(output==null)throw new FormatException();
            if(output.ContainsKey("ip") && Convert.ToString(output["ip"])=="127.0.0.1" &&
               output.ContainsKey("port") && Convert.ToString(output["port"])==RaceFeed.Port.ToString() &&
               output.ContainsKey("enabled") && (Convert.ToString(output["enabled"])=="1" || Convert.ToString(output["enabled"])=="True"))return true;
        }
        if(!writable)return false;
        string next=Insert(original);
        if(File.Exists(backup) && !before.SequenceEqual(File.ReadAllBytes(backup)))
            File.Copy(backup,backup+"."+Guid.NewGuid().ToString("N"));
        Bundle.AtomicWrite(backup,before);
        if(!File.ReadAllBytes(path).SequenceEqual(before))throw new IOException();
        Bundle.AtomicWrite(path,utf8.GetBytes(next));
        return true;
    }
}
