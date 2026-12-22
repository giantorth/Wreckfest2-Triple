#if QA
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO.MemoryMappedFiles;
using B=DesktopLayout.Bounds;
sealed partial class Pilot {
    static readonly string QAPath=Path.GetFullPath(@"research\universal-qa");
    static void Assert(bool ok,string what){if(!ok)throw new Exception("FAIL "+what);}
    void Capture(string name,int w=916,int h=714,double scale=1){
        host.Width=w;host.Height=h;
        var root=El<Grid>("Shell");
        root.Measure(new Size(w,h));root.Arrange(new Rect(0,0,w,h));root.UpdateLayout();
        SizeLayout(w,h);
        root.Measure(new Size(w,h));root.Arrange(new Rect(0,0,w,h));root.UpdateLayout();
        var bitmap=new RenderTargetBitmap((int)(w*scale),(int)(h*scale),96*scale,96*scale,PixelFormats.Pbgra32);
        bitmap.Render(root);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using(var file=File.Create(Path.Combine(QAPath,name+".png")))encoder.Save(file);
        Console.WriteLine("{0} {1}x{2} scrollable {3}",name,w,h,El<ScrollViewer>("Scroll").ScrollableHeight);
    }
    void Press(string key){var b=Btn(key);Assert(b.IsEnabled,key+" disabled");b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));}
    DesktopLayout testGroup;
    void AwaitCommand(string button){
        var deadline=Stopwatch.StartNew();
        Press(button);
        while((commanding || polling) && deadline.ElapsedMilliseconds<4000)
            host.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(()=>{}));
        Assert(!commanding && !polling && actionError=="","button command "+button+" "+actionError);
    }
    void MenuButtons(DesktopLayout group,MemoryMappedViewAccessor ch){
        int starts=0,stops=0;
        testGroup=group;
        package.TestController=(pid,verb)=>{
            if(verb=="inspect")return "loaded wf2-triple-v54-native.dll";
            if(verb=="start-triple"){starts++;ch.Write(24,8u);}
            else if(verb=="stop-triple"){stops++;ch.Write(24,6u);}
            else throw new Exception("unexpected action "+verb);
            return "installed=1";
        };
        var prior=System.Threading.SynchronizationContext.Current;
        System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(host.Dispatcher));
        try{
            options.Auto=false;Check("Auto").IsChecked=false;
            Go(0);AwaitCommand("Quick");
            Assert(Active && !Drawing && page==4 && starts==1 && link.Loaded && !Btn("Measure").IsEnabled,"quick while no camera");
            ch.Write(24,5u);ch.Write(32,42UL);link.Sample();Update();
            Assert(Drawing && starts==1 && Btn("Measure").IsEnabled,"three views after menu start");
            AwaitCommand("Next");Assert(CanStart && !Active && stops==1,"stop on dashboard");
            AwaitCommand("Next");Assert(Active && starts==2 && !Drawing,"restart from menu without telemetry");
            AwaitCommand("Next");Assert(!Active && CanStart && stops==2,"stop before first race");
            Console.WriteLine("PASS WPF button events, menu start, wait for camera, race, stop, restart and stop during loading (simulated controller)");
        }finally{
            System.Threading.SynchronizationContext.SetSynchronizationContext(prior);
            testGroup=null;package.TestController=null;
            options.Auto=true;Check("Auto").IsChecked=true;
        }
    }
    static bool Near(double a,double b,double tolerance){return Math.Abs(a-b)<tolerance;}
    void ScreenTests(){
        // Screens turned so that all three are equally far away match the
        // classic projection: same FOV, no shift, turned by one horizontal FOV.
        double w=27*2.54*16/Math.Sqrt(337),h=w*9/16,even=2*Math.Atan(w/2/70)*180/Math.PI;
        var wrap=new ScreenSetup(27,70,even,0);
        Assert(wrap.Valid && Near(wrap.Center,2*Math.Atan(h/2/70)*180/Math.PI,1e-9) && Near(wrap.Side,wrap.Center,1e-9) &&
            Near(wrap.Shift,0,1e-9) && Near(wrap.Total,3*even,1e-9),"evenly wrapped screens");
        // Flat screens in one row share a lens. Each side image is one image further out.
        var flat=new ScreenSetup(27,70,0,0);
        Assert(flat.Valid && Near(flat.Side,flat.Center,1e-9) && Near(flat.Shift,2,1e-9) &&
            Near(flat.Total,2*Math.Atan(1.5*w/70)*180/Math.PI,1e-9),"flat row");
        var bezel=new ScreenSetup(27,70,0,20);
        Assert(Near(bezel.Shift,2+2/(w/2),1e-9),"gap widens a flat row");
        Assert(!new ScreenSetup(15,200,90,0).Valid,"side screens seen edge-on");
        var dir=Path.Combine(package.Root,"screens");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir,"profile.txt"),"-8\n1.9\n36\n1\n1");
        var old=Preferences.Load(dir);
        Assert(old.Height==-8 && old.Own && old.Skip && !old.Screens && old.Distance==70,"profile without measurements");
        old.Screens=true;old.Size=31.5m;old.Distance=62;old.Angle=55;old.Gap=12;old.Save(dir);
        var saved=Preferences.Load(dir);
        Assert(saved.Screens && saved.Size==31.5m && saved.Distance==62 && saved.Angle==55 && saved.Gap==12 && saved.Fov==36,"saved measurements");
        foreach(var bad in new[]{"0\n0\n50\n0\n0\n1\n27\n70\n95\n0","0\n0\n50\n0\n0\n1\n15\n200\n90\n0","0\n0\n50\n0\n0\n1"}){
            File.WriteAllText(Path.Combine(dir,"profile.txt"),bad);
            bool rejected=false;
            try{Preferences.Load(dir);}catch(FormatException){rejected=true;}
            Assert(rejected,"invalid measurements");
        }
        Console.WriteLine("PASS screen geometry, limits, saved measurements and older profiles");
    }
    void ScreenEditorTests(){
        var before=profile;
        Assert(El<UniformGrid>("ScreenEditors").Visibility==Visibility.Collapsed && fields[2].IsEnabled,"measurements off");
        Check("UseScreens").IsChecked=true;ToggleScreens();
        Assert(profile.Screens && El<UniformGrid>("ScreenEditors").Visibility==Visibility.Visible && !fields[2].IsEnabled &&
            !Check("Override").IsEnabled && T("ScreenNote").Text.Contains("sides"),"measurements on");
        values[4].Text="65";Commit(4);values[5].Text="50";Commit(5);
        Assert(profile.Distance==65 && profile.Angle==50 && Preferences.Load(package.Root).Distance==65,"measurement fields");
        Capture("measure-screens");Capture("measure-screens-compact",662,620);
        values[3].Text="15";Commit(3);values[4].Text="200";Commit(4);
        Assert(profile.Distance==65 && values[4].Text=="65" && T("Info").Text.Contains("cannot be shown"),"impossible measurements");
        Check("UseScreens").IsChecked=false;ToggleScreens();
        Assert(!profile.Screens && fields[2].IsEnabled && profile.Fov==before.Fov && profile.Own==before.Own,"own FOV kept");
        profile=before;Info("");SyncFields();Persist();
        Console.WriteLine("PASS screen measurement fields");
    }
    void Exercise(){
        RaceTests();
        ScreenTests();
        Assert(page==0 && !profile.Skip,"first use");
        long hz=Stopwatch.Frequency;
        var metric=new SceneSample();metric.Begin(0);
        metric.Tick(5*hz,true,120);metric.Tick(35*hz,true,1920);
        Assert(!metric.Running && metric.Results.Count==1 && metric.Results[0].Contains("60"),"sample average");
        metric.Begin(36*hz);metric.Tick(44*hz,false,1920);
        Assert(!metric.Running && metric.Results.Count==1,"discard invalid sample");
        Console.WriteLine("Desktop: "+layout.Title+" | "+layout.Info+" | "+layout.Output);
        Capture("detected");
        var oldDir=Path.Combine(package.Root,"UHD");
        var newDir=Path.Combine(package.Root,"Universal");
        new Preferences{Height=12,Pitch=3,Fov=41,Own=true}.Save(oldDir);
        var saved=Preferences.Load(newDir);
        Assert(saved.Height==12 && saved.Own,"legacy UHD preferences");
        saved.Height=5;saved.Save(newDir);
        Assert(Preferences.Load(oldDir).Height==12 && Preferences.Load(newDir).Height==5,"old profile unchanged");
        var qhd=new[]{new B(274,-1080,1920,1080),new B(2560,0,2560,1440),new B(-2560,0,2560,1440),new B(0,0,2560,1440)};
        var local=new DesktopLayout(qhd);
        Assert(local.Ready && local.Center.Equals(qhd[3]) && local.Output=="7680 × 1440","extra 1080p screen above QHD group");
        foreach(var b in qhd.Skip(1))Assert(new DesktopLayout(b,qhd).SameGroup(local),"window on each QHD panel");
        var offGroup=new DesktopLayout(qhd[0],qhd);
        Assert(!offGroup.Ready,"wrong game monitor");ApplyLayout(offGroup);Update();Capture("outside");
        ApplyLayout(local);Update();
        Assert(T("Title").Text.Contains("2K") && T("Status").Text.Contains("7680"),"dynamic QHD header");
        Capture("qhd");Capture("qhd-small",662,540);
        var fullHd=new[]{new B(1920,200,1920,1080),new B(-1920,200,1920,1080),new B(0,200,1920,1080)};
        var hd=new DesktopLayout(fullHd);
        foreach(var b in fullHd)Assert(new DesktopLayout(b,fullHd).SameGroup(hd),"Full HD anchor");
        ApplyLayout(hd);Update();
        Assert(hd.Output=="5760 × 1080" && T("Title").Text.Contains("Full HD") && T("Status").Text.Contains("5760"),"Full HD output");
        Capture("fullhd");Capture("fullhd-compact",662,540);
        Assert(!new DesktopLayout(fullHd[0],fullHd[1],new B(0,200,1920,1200)).Ready,"inconsistent heights");
        Console.WriteLine("PASS Full HD trio, side anchors, 5760x1080 and mismatched panel");
        var monitors=new[]{new B(-3840,0,3840,2160),new B(0,0,3840,2160),new B(3840,0,3840,2160)};
        var ready=new DesktopLayout(monitors);
        Assert(ready.Ready && !new DesktopLayout(monitors[0],monitors[1],new B(3840,1,3840,2160)).Ready &&
            !new DesktopLayout(monitors[0],monitors[1],new B(3840,0,2560,1440)).Ready,"topology");
        foreach(var h in new[]{1080,1440,2160}){
            int w=h/9*16;
            var desktop=new B(100,50,3*w,h);
            var alone=new DesktopLayout(desktop);
            Assert(alone.Ready && alone.Center.Equals(new B(100+w,50,w,h)) && new DesktopLayout(desktop,new[]{desktop}).SameGroup(alone) &&
                new DesktopLayout(desktop,new[]{new B(100+3*w,50,1920,1200),desktop}).SameGroup(alone),"merged desktop "+h);
        }
        Assert(!new DesktopLayout(new B(0,0,7680,1080)).Ready && !new DesktopLayout(new B(0,0,5120,1440)).Ready &&
            !new DesktopLayout(new B(0,0,3840,2160)).Ready,"other single screens");
        Console.WriteLine("PASS merged 5760x1080, 7680x1440 and 11520x2160 desktops");
        var second=monitors.Select(b=>new B(b.Left,3000,3840,2160)).ToArray();
        var rows=second.Concat(qhd).ToArray();
        Assert(!new DesktopLayout(rows).Ready && new DesktopLayout(second[2],rows).Center.Equals(second[1]) &&
            new DesktopLayout(qhd[1],rows).SameGroup(local),"two separate triples");
        Assert(!new DesktopLayout(new B(0,0,2560,1440), new B(2561,0,2560,1440),new B(5121,0,2560,1440)).Ready,"gaps");
        ApplyLayout(ready);Update();
        Assert(T("Title").Text.Contains("4K") && T("Status").Text.Contains("11520"),"dynamic 4K header");
        Console.WriteLine("PASS 2K and 4K groups, separate monitor, disjoint rows, gaps, mixed screens and wrong anchor");
        Capture("welcome");Capture("small",662,540);Capture("dpi200",916,714,2);Capture("wide",1440,810);
        Press("Next");Assert(page==1,"camera");Capture("camera");
        string ini=Path.Combine(package.Root,"app.ini");
        string src="[View]\r\ndriverHeightAdj=-0.08\r\ndrivingCamFOV=180\r\nDrivingVanishY=-0.1";
        File.WriteAllText(ini,src);ImportFile(ini);
        // 180 degrees across three screens = 60 horizontal per panel. 16:9 vertical = 35.9834 degrees.
        Assert(profile.Height==-8 && profile.Fov==36m && profile.Own && profile.Pitch==1.9m && File.ReadAllText(ini)==src,"ini");
        Capture("import");Capture("compact-camera",662,620);
        File.WriteAllText(ini,"[View]\ndrivingCamFOV=XXX");ImportFile(ini);
        Assert(profile.Fov==36m && T("Info").Text.Contains("drivingCamFOV"),"reject invalid");Capture("invalid");
        values[0].Text="2,6";Commit(0);Assert(profile.Height==2.6m,"typed decimal");
        values[0].Text="-65";Commit(0);Assert(profile.Height==2.6m,"reject invalid field");
        File.WriteAllText(ini,src);ImportFile(ini);
        ScreenEditorTests();
        Press("Next");Assert(page==2,"game");Capture("steam");
        Capture("compact-steam",662,480);
        Go(3);Assert(!CanStart,"no game");Capture("race");
        Press("Skip");Assert(page==4 && Preferences.Load(package.Root).Skip,"remember skip");Capture("dashboard");
        Press("Skip");Assert(page==0 && !Preferences.Load(package.Root).Skip,"reopen");
        ApplyLayout(ready);
        link=new GameLink(Process.GetCurrentProcess());
        link.Accept("conflict wf2-triple-old.dll",profile);Go(3);Assert(!CanStart,"conflict");Capture("conflict");
        link.Accept("can_span wf2-triple-v54-native.dll",profile);
        options.Auto=false;Check("Auto").IsChecked=false;
        Go(0);ApplyLayout(local);Update();
        Assert(CanStart && Btn("Quick").IsEnabled && Btn("Quick").Visibility==Visibility.Visible,"quick start in menu without feed");
        Capture("menu-quick");Capture("menu-small",662,480);
        Go(4);
        Assert(Btn("Next").IsEnabled && Btn("Next").Content.ToString()=="Enable Triple" && CanStart,"dashboard manual without UDP");
        Capture("menu-ready");Capture("menu-compact",662,540);
        options.Auto=true;Check("Auto").IsChecked=true;
        link.Accept("loaded wf2-triple-v54-native.dll",profile);Go(3);Assert(CanStart,"module already present but stopped");
        AutoTests();
        Assert(!GameLink.Explain("native_resize=1610").Contains("DLSS"),"do not confuse window mode and DLSS");
        ApplyLayout(ready);Update();Assert(CanStart && Btn("Next").IsEnabled,"ready");Capture("ready");
        ApplyLayout(offGroup);Update();Assert(!CanStart && !Btn("Next").IsEnabled && !Btn("Quick").IsEnabled,"topology guard");
        ApplyLayout(ready);Update();
        using(var map=MemoryMappedFile.OpenExisting(@"Local\WF2TripleCamera-"+link.Id))
        using(var ch=map.CreateViewAccessor()){
            Assert(Math.Abs(ch.ReadSingle(4)+.08f)<.001f && ch.ReadInt32(16)==1,"camera handshake");
            MenuButtons(ready,ch);
            ch.Write(24,8u);link.Sample();Go(4);
            Assert(Active && !Drawing && Btn("Next").IsEnabled && Btn("Next").Content.ToString()=="Disable Triple" && !Btn("Measure").IsEnabled,"menu pending can stop");
            Capture("menu-wait");
            ch.Write(24,5u);ch.Write(32,101UL);link.Sample();
            Assert(Active && Drawing && !CanStart,"three views");
            Go(4);
            Assert(T("Sub").Text.Contains("3840") && T("Status").Text.Contains("11520"),"4K active");
            Capture("active");Capture("compact",662,540);
            sample.Begin(0);sample.Tick(5*hz,true,120);sample.Tick(35*hz,true,1920);
            Update();Capture("sample");
            ApplyLayout(local);Update();
            Assert(T("Status").Text.Contains("changed") && Btn("Next").IsEnabled,"topology change during play");
            ch.Write(24,6u);link.Sample();Update();
            ch.Write(24,5u);link.Sample();Update();
            Assert(T("Sub").Text.Contains("2560") && T("Status").Text.Contains("7680"),"QHD after UHD");
            Capture("qhd-active");
            HudTests(ch);
            ch.Write(24,6u);link.Sample();Update();
            ApplyLayout(hd);
            ch.Write(24,5u);link.Sample();Update();
            Assert(T("Sub").Text.Contains("1920") && T("Status").Text.Contains("5760"),"Full HD after QHD");
            Capture("fullhd-active");
            ch.Write(24,8u);link.Sample();Update();Assert(Active && !Drawing,"scene switch");
            ch.Write(24,9u);ch.Write(28,24u);link.Sample();Update();Assert(Active && Btn("Next").IsEnabled,"error allows stop");Capture("error");
            ch.Write(24,6u);ch.Write(28,0u);link.Sample();Assert(!Active,"stop");
        }
        Release();Press("Reset");Assert(profile.Fov==50 && profile.Height==0 && profile.Pitch==0 && !profile.Own,"reset");
        host.Close();Console.WriteLine("PASS UI navigation, import, profile, screen detection, shared settings, stop/error");
    }
    [STAThread] public static int Main(){
        try{
            var b=new Bundle(Path.Combine(QAPath,"sandbox-"+Guid.NewGuid().ToString("N").Substring(0,6)));
            b.Prepare();b.Prepare();
            var pilot=new Pilot(b);pilot.Exercise();return 0;
        }catch(Exception e){Console.WriteLine(e);return 1;}
    }
}
#endif
