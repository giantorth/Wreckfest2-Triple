#if QA
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;

sealed partial class Pilot {
    bool? testForeground;
    [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr hwnd,out DesktopLayout.Bounds bounds);
    [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr hwnd,int message,IntPtr wp,IntPtr lp);
    void HudShot(string name,double scale){
        var root=H<Border>("HudBody");
        root.UpdateLayout();
        root.Measure(new Size(462,1000));var size=root.DesiredSize;
        root.Arrange(new Rect(size));root.UpdateLayout();
        var bitmap=new RenderTargetBitmap((int)Math.Ceiling(size.Width*scale),(int)Math.Ceiling(size.Height*scale),96*scale,96*scale,PixelFormats.Pbgra32);
        bitmap.Render(root);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using(var file=File.Create(Path.Combine(QAPath,name+".png")))encoder.Save(file);
    }
    void HudTests(MemoryMappedViewAccessor ch){
        Assert(options.Auto && options.KeyCode==45 && options.Mods==0 && options.Shortcut=="Insert","defaults");
        var keydir=Path.Combine(package.Root,"keys");
        new PanelOptions{KeyCode=75,Mods=6,Auto=false}.Save(keydir);
        var loaded=PanelOptions.Load(keydir);
        Assert(loaded.Shortcut=="Ctrl + Shift + K" && !loaded.Auto && !PanelOptions.ValidKey(16) && PanelOptions.ValidKey(113),"options");
        options=loaded;Update();Capture("hud-binding");Press("Bind");Capture("hud-record");Press("Bind");
        options=new PanelOptions();Update();
        var original=profile;
        var oldBytes=File.ReadAllBytes(Path.Combine(package.Root,"profile.txt"));
        for(int i=0;i<6;i++)navMods[i]=0;
        BeginPreview();HudShot("hud-open",1);
        Assert(selected==2 && draft.Fov==36,"default selected FOV");
        Navigate(4);Navigate(2);Navigate(3);Navigate(2);Navigate(4);
        Assert(ch.ReadSingle(12)==37 && Math.Abs(ch.ReadSingle(4)+.085f)<.0001 && Math.Abs(ch.ReadSingle(8)-2.4f)<.001f,"live 3-axis preview");
        HudShot("hud-nudge",1.5);
        Assert(oldBytes.SequenceEqual(File.ReadAllBytes(Path.Combine(package.Root,"profile.txt"))),"preview does not save");
        Navigate(6);
        Assert(draft==null && profile==original && ch.ReadSingle(12)==36 && Math.Abs(ch.ReadSingle(4)+.08f)<.001,"Esc rollback");
        BeginPreview();
        for(int i=0;i<110;i++)Nudge(2,1);
        Assert(draft.Fov==100 && !hudSteps[2,1].IsEnabled,"max FOV");
        for(int i=0;i<110;i++)Nudge(0,-1);
        for(int i=0;i<140;i++)Nudge(1,-1);
        Assert(draft.Height==-50 && draft.Pitch==-30 && !hudSteps[0,0].IsEnabled && !hudSteps[1,0].IsEnabled,"height and pitch limits");
        Navigate(5);var stored=Preferences.Load(package.Root);
        Assert(stored.Fov==100 && stored.Height==-50 && stored.Pitch==-30 && stored.Own && ch.ReadSingle(12)==100 && values[2].Text=="100","save and sync");
        profile.Own=false;link.Lens=48;BeginPreview();
        Assert(draft.Fov==48 && !draft.Own,"inherit game FOV");Nudge(2,-1);
        Assert(draft.Own && ch.ReadSingle(12)==47,"override game lens");ReleaseKeys();
        Assert(ch.ReadInt32(16)==0 && draft==null,"deactivation undo");
        profile=original;profile.Save(package.Root);SyncFields();link.Write(profile);Update();
        Console.WriteLine("PASS Insert, modified/single key persistence, live preview, bounds, save, rollback, inherited FOV");
        profile=original.Copy();profile.Screens=true;link.Write(profile);
        Assert(ch.ReadInt32(40)==1 && ch.ReadInt32(16)==1 && Near(ch.ReadSingle(12),profile.Setup().Center,.001) &&
            Near(ch.ReadSingle(44),profile.Setup().Side,.001) && ch.ReadSingle(48)==45 && Near(ch.ReadSingle(52),profile.Setup().Shift,.001),"shared screen layout");
        BeginPreview();HudShot("hud-screens",1);
        Assert(HudCount==4 && hudNames[2].Text=="Eye distance" && hudRows[3].Visibility==Visibility.Visible,"screen rows");
        Navigate(4);Navigate(2);Navigate(4);
        Assert(draft.Distance==71 && draft.Angle==46 && ch.ReadSingle(48)==46 && Near(ch.ReadSingle(12),draft.Setup().Center,.001),"live screen preview");
        Navigate(2);Assert(selected==0,"wrap around four rows");Navigate(1);Assert(selected==3,"wrap back");
        Navigate(6);
        Assert(profile.Angle==45 && ch.ReadSingle(48)==45,"discard screen preview");
        profile=original;link.Write(profile);
        Assert(ch.ReadInt32(40)==0 && ch.ReadSingle(12)==36,"screen layout off");
        BeginPreview();Assert(HudCount==3 && hudRows[3].Visibility==Visibility.Collapsed && hudNames[2].Text=="Vertical FOV","FOV row returns");ReleaseKeys();
        Console.WriteLine("PASS shared screen layout and live measurements");
        var before=GetForegroundWindow();
        hud.Opacity=0;
        var hwnd=new WindowInteropHelper(hud).EnsureHandle();
        hud.Show();hud.UpdateLayout();
        var result=SendMessage(hwnd,0x21,IntPtr.Zero,IntPtr.Zero);
        Assert(result.ToInt32()==3 && (StyleOf(hwnd,-20).ToInt64()&0x08000080L)==0x08000080L && !hud.ShowActivated && !hud.Focusable,"noactivate");
        Assert(GetForegroundWindow()!=hwnd && before==GetForegroundWindow(),"focus preserved");
        hud.Hide();
        panelHandle=new WindowInteropHelper(host).EnsureHandle();
        SetBinding(0x86,6);
        Assert(options.KeyCode==0x86 && options.Mods==6,"set Ctrl Shift F23");
        Assert(RegisterHotKey(panelHandle,0x4931,6,0x85),"fake conflict");
        try{
            SetBinding(0x85,6);
            Assert(keyError!="" && PanelOptions.Load(package.Root).KeyCode==0x86,"already registered");
            Capture("hud-conflict");
        }finally{UnregisterHotKey(panelHandle,0x4931);}
        // The real panel may already own Insert during a live session.
        SetBinding(45,0);
        if(options.KeyCode!=45){
            Assert(keyError!="","Insert conflict not reported");
            Console.WriteLine("Insert occupied, exercising hotkey dispatch with F23");
            SetBinding(0x86,0);
        }
        int testedKey=options.KeyCode;
        Assert((testedKey==45 || testedKey==0x86) && PanelOptions.Load(package.Root).Mods==0 && keyError=="","plain binding");
        options.KeyCode=13;NavOn();
        Assert(navMods[4]!=0 && navMods[4]>=0,"Enter binding keeps alternate save");
        NavOff();options.KeyCode=testedKey;Update();
        HwndSource.FromHwnd(panelHandle).AddHook(HotMessage);
        testForeground=false;Pulse();Assert(!toggleRegistered,"no global hotkey away from game");
        testForeground=true;Pulse();Assert(toggleRegistered,"foreground binding");
        SendMessage(panelHandle,0x312,new IntPtr(ToggleId),new IntPtr(testedKey<<16));
        Assert(hud.IsVisible && draft!=null && GetForegroundWindow()==before,"WM_HOTKEY opens without focus change "+keyError);
        DesktopLayout.Bounds pos;
        var center=sessionLayout.Center;
        Assert(GetWindowRect(hwnd,out pos) && pos.Left==center.Left+center.Height/20 && pos.Top==center.Top+center.Height/20 &&
            pos.Right<center.Right && pos.Bottom<center.Bottom && pos.Width>=460,"central monitor placement");
        SendMessage(panelHandle,0x312,new IntPtr(ToggleId+4),IntPtr.Zero);
        Assert(ch.ReadSingle(12)==37,"hotkey right-arrow changes shared FOV");
        testForeground=false;Pulse();
        Assert(!toggleRegistered && !hud.IsVisible && draft==null && ch.ReadSingle(12)==36 && navMods.All(n=>n<0),"blur releases, hides & rolls back");
        testForeground=true;Pulse();
        SendMessage(panelHandle,0x312,new IntPtr(ToggleId),IntPtr.Zero);
        hudSteps[0,1].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        H<Button>("SaveHud").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert(Preferences.Load(package.Root).Height==-7.5m && !hud.IsVisible,"save via mouse button");
        // Without three views yet, the shortcut must still lead back to the panel.
        host.Opacity=0;host.Show();host.WindowState=WindowState.Minimized;
        ReleaseKeys();link.State=8;Pulse();
        Assert(Active && !Drawing && toggleRegistered,"shortcut while waiting for a camera");
        SendMessage(panelHandle,0x312,new IntPtr(ToggleId),IntPtr.Zero);
        Assert(host.WindowState==WindowState.Normal && !hud.IsVisible && draft==null && !toggleRegistered && host.Topmost,"shortcut raises the panel");
        link.State=5;Pulse();
        SendMessage(panelHandle,0x312,new IntPtr(ToggleId),IntPtr.Zero);
        Assert(hud.IsVisible,"overlay with three views");
        H<Button>("PanelHud").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert(!hud.IsVisible && draft==null,"overlay leads to the panel");
        link.State=6;Update();
        Assert(!Active && !host.Topmost,"panel released after Triple stops");
        link.State=5;Update();
        host.Hide();host.Opacity=1;
        Console.WriteLine("PASS overlay shortcut and button return to the panel");
        ReleaseKeys();testForeground=null;
        profile=original;profile.Save(package.Root);SyncFields();link.Write(profile);Update();
        Console.WriteLine("PASS WM_HOTKEY dispatch, open, centre placement, focus loss release, mouse buttons");
        Console.WriteLine("PASS real Win32 hotkey registration, conflict, plain binding, navigation collision, nonactivating HUD & mouse activation response");
    }
    static byte[] Packet(int flags,int stage,int car){
        byte[] b=new byte[1218];
        BitConverter.GetBytes(1869769584u).CopyTo(b,0);b[5]=(byte)flags;b[1063]=(byte)stage;b[1090]=(byte)car;return b;
    }
    void PortTests(){
        // A helper started while the port is open must not keep it busy.
        var start=new System.Diagnostics.ProcessStartInfo("ping","-n 4 127.0.0.1"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true};
        int port;System.Diagnostics.Process child;
        using(var first=new RaceFeed(0)){port=first.BoundPort;child=System.Diagnostics.Process.Start(start);}
        using(child){
            using(var again=new RaceFeed(port))Assert(!child.HasExited && again.BoundPort==port,"port reopened beside a helper");
            child.Kill();
        }
        Console.WriteLine("PASS helper processes do not hold the telemetry port");
    }
    void AutoTests(){
        PortTests();
        feed=new RaceFeed(0);feedConfigured=true;testForeground=true;
        var g=feed.Gate;var race=Packet(32,3,1);var menu=Packet(0,0,0);
        var client=Packet(40,3,15);var lobby=Packet(8,0,0);
        Assert(CanStart && Decide(0)==RaceAction.Wait,"manual before first telemetry");
        NoteCommand(true,false);NoteCommand(false,false);
        Assert(!g.Attempted,"start and stop before UDP must not consume next race");
        g.Packet(lobby,1218,0);g.Packet(lobby,1218,500);
        Assert(CanStart && Decide(500)==RaceAction.Wait,"manual lobby start");
        NoteCommand(true,false);link.State=8;
        long stamp=500;
        foreach(var b in new[]{menu,lobby,client,Packet(56,3,15),lobby,menu,race,menu}){
            g.Packet(b,1218,stamp+=100);g.Packet(b,1218,stamp+=1100);
            Assert(Decide(stamp)==RaceAction.Wait && !g.Managed,"manual activation survives menus and network role changes");
        }
        NoteCommand(false,false);link.State=0;g.Reset();
        long now=clock.ElapsedMilliseconds;
        g.Packet(lobby,1218,now-500);g.Packet(lobby,1218,now);Update();
        Assert(T("Status").Text.Contains("lobby") && Btn("Next").IsEnabled,"lobby UI");Capture("lobby-ready");
        g.Reset();
        g.Packet(race,1218,100);g.Packet(race,1218,500);
        Assert(CanStart && Decide(500)==RaceAction.Enable,"telemetry start without manual confirmation");
        testForeground=false;Assert(Decide(500)==RaceAction.Wait,"background game");
        testForeground=true;link.Compatible=false;Assert(Decide(500)==RaceAction.Wait,"incompatible");
        link.Compatible=true;options.Auto=false;Assert(CanStart && Decide(500)==RaceAction.Wait,"auto disabled");
        options.Auto=true;commanding=true;Assert(Decide(500)==RaceAction.Wait,"single flight");
        commanding=false;NoteCommand(true,true);Assert(Decide(500)==RaceAction.Wait,"no retry storm");
        link.State=5;g.Packet(menu,1218,600);g.Packet(menu,1218,1600);
        Assert(Decide(1600)==RaceAction.Disable,"auto exit");
        NoteCommand(false,true);link.State=6;
        g.Packet(race,1218,1700);g.Packet(race,1218,2200);
        Assert(Decide(2200)==RaceAction.Enable,"second race automatic");
        NoteCommand(true,true);NoteCommand(false,false);g.Packet(race,1218,2600);
        Assert(Decide(2600)==RaceAction.Wait,"respect manual stop");
        g.Packet(client,1218,2800);g.Packet(client,1218,3400);
        Assert(Decide(3400)==RaceAction.Wait,"role change does not clear manual stop");
        g.Packet(lobby,1218,3500);g.Packet(lobby,1218,4500);
        g.Packet(client,1218,4600);g.Packet(client,1218,5000);
        Assert(Decide(5000)==RaceAction.Enable,"client race automatic");
        NoteCommand(true,true);link.State=5;
        g.Packet(lobby,1218,5100);g.Packet(lobby,1218,6300);
        Assert(Decide(6300)==RaceAction.Wait && g.Managed,"remain across online lobby");
        g.Packet(menu,1218,6400);g.Packet(menu,1218,7500);
        Assert(Decide(7500)==RaceAction.Disable,"auto exit only after stable main menu");
        link.State=0;testForeground=null;DisconnectFeed();
        Console.WriteLine("PASS menu manual without telemetry, sticky manual across lobby and race, client autostart, automatic exit, manual stop");
    }
    void RaceTests(){
        var race=Packet(32,3,1);var menu=Packet(0,0,0);
        foreach(int roles in new[]{0,8,16,24}){
            foreach(int paused in new[]{0,1})for(int stage=1;stage<=3;stage++){
                var b=Packet(roles|paused|32,stage,15);
                var gate=new RaceGate();gate.Packet(b,b.Length,1);gate.Packet(b,b.Length,500);
                Assert(gate.MayStart(500) && !gate.MayStop(500),"offline, client, host, combined roles");
            }
            foreach(var b in new[]{Packet(roles,0,0),Packet(roles|34,3,1),Packet(roles|36,3,1),Packet(roles|96,3,1),Packet(roles|32,3,0),Packet(roles|32,4,1),Packet(roles|32,5,1),Packet(roles,3,1),Packet(roles|32,0,1),Packet(roles|32,9,1)}){
                var gate=new RaceGate();gate.Packet(b,b.Length,1);gate.Packet(b,b.Length,500);Assert(!gate.MayStart(500),"no driving session");
            }
        }
        var invalid=Packet(32,3,1);
        var a=new RaceGate();a.Packet(invalid,50,0);invalid[4]=1;a.Packet(invalid,1218,1);invalid[4]=0;invalid[0]=0;a.Packet(invalid,1218,600);
        Assert(!a.Fresh(600),"signature/type/length");
        using(var r=new RaceFeed(0))using(var send=new UdpClient()){
            send.Connect(IPAddress.Loopback,r.BoundPort);
            var g=r.Gate;
            send.Send(race,race.Length);System.Threading.Thread.Sleep(12);r.Drain(1000,true);
            Assert(g.Fresh(1000) && !g.MayStart(1000),"need more samples");
            send.Send(race,race.Length);System.Threading.Thread.Sleep(12);r.Drain(1400,true);
            Assert(g.MayStart(1400) && !g.MayStart(4000),"loopback and stale");
            g.Hold();g.Managed=true;
            g.Packet(race,1218,1500);Assert(!g.MayStart(1500),"once per race");
            g.Packet(menu,1218,1600);Assert(!g.MayStop(1600),"transient menu");
            g.Packet(menu,1218,2600);Assert(g.MayStop(2600) && !g.Attempted,"return to menu");
            var paused=Packet(33,2,1);
            g.Packet(paused,1218,2700);g.Packet(paused,1218,3100);
            Assert(g.MayStart(3100),"next race paused");
            g.Hold();g.Managed=false;g.Packet(race,1218,3400);g.Packet(race,1218,3800);
            Assert(!g.MayStart(3800),"manual stop prevents re-enable");
            g.Packet(paused,1218,4000);g.Packet(paused,1218,4500);
            Assert(g.MayStart(4500),"direct next countdown");
            g.Managed=true;g.Packet(Packet(40,3,1),1218,4600);Assert(!g.MayStop(4600),"keep active on multiplayer");
            g.Reset();
            var client=Packet(40,3,15);
            send.Send(client,client.Length);System.Threading.Thread.Sleep(12);r.Drain(5100,true);
            send.Send(client,client.Length);System.Threading.Thread.Sleep(12);r.Drain(5500,true);
            Assert(g.MayStart(5500) && !g.MayStop(5500),"client via UDP");
        }
        Console.WriteLine("PASS local UDP, validation, paused/countdown, menu, replay, spectate, multiplayer, stale, next race, manual hold");
        string path=Path.Combine(package.Root,"config.json");
        string text="{\"udp\":[{\"enabled\":1,\"ip\":\"127.0.0.1\",\"port\":\"23123\"}],\"logging\":[{\"format\":\"none\"}],\"server\":[{\"enabled\":0}]}";
        File.WriteAllText(path,text,System.Text.Encoding.UTF8);var orig=File.ReadAllBytes(path);
        Assert(!TelemetrySettings.Configure(path,package.Root,true,false) && File.ReadAllBytes(path).SequenceEqual(orig),"read only while game running");
        Assert(TelemetrySettings.Configure(path,package.Root,true,true),"configure");
        var configured=File.ReadAllBytes(path);
        Assert(File.ReadAllText(path).Contains(text.Substring(8)) && File.ReadAllText(path).Contains("32154"),"preserve other endpoints");
        Assert(TelemetrySettings.Configure(path,package.Root,true,true) && File.ReadAllBytes(path).SequenceEqual(configured),"idempotent");
        Assert(!TelemetrySettings.Configure(path,package.Root,false,true) && File.ReadAllBytes(path).SequenceEqual(orig),"restore exact bytes");
        File.WriteAllBytes(path,configured);File.AppendAllText(path," ");
        try{TelemetrySettings.Configure(path,package.Root,false,true);Assert(false,"changed backup");}catch(InvalidOperationException){}
        Console.WriteLine("PASS telemetry backup, enable, idempotency, exact restore, external edit protection");
        string actual=TelemetrySettings.Locate();
        if(actual!=null){
            string other=Path.Combine(package.Root,"game-copy.json");
            File.Copy(actual,other);
            var before=File.ReadAllBytes(other);
            TelemetrySettings.Configure(other,package.Root,true,true);
            TelemetrySettings.Configure(other,package.Root,false,true);
            Assert(before.SequenceEqual(File.ReadAllBytes(other)),"installed profile clone");
            Console.WriteLine("PASS active Steam profile located; checked on an isolated copy");
        }
    }
}
#endif
