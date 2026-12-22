using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using Microsoft.Win32;

[assembly:System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
[assembly:System.Reflection.AssemblyProduct("Triple • Wreckfest 2")]
[assembly:System.Reflection.AssemblyTitle("Triple")]
[assembly:System.Reflection.AssemblyDescription("Three independent projections for Full HD, 2K and 4K")]

sealed partial class Pilot {
    const string ImportHelp="Select or drag in app.ini from Documents\\iRacing. Use a profile for three 16:9 screens. You can also set the values manually.";
    readonly Window host;
    readonly Bundle package;
    Preferences profile;
    readonly DispatcherTimer timer=new DispatcherTimer();
    GameLink link;
    DesktopLayout layout,sessionLayout;
    long lastScan;
    bool closed,commanding,polling,sync,ambiguous,launched;
    int page;
    DateTime launchTime;
    string notice="",actionError="",installError="";
    readonly SceneSample sample=new SceneSample();
    readonly TextBox[] values=new TextBox[7];
    readonly Button[] tabs=new Button[4];
    readonly decimal[] lo=Preferences.Low,hi=Preferences.High;
    readonly string[] labels={"Height, cm","Tilt, °","FOV, °","Diagonal, in","Eye distance, cm","Side angle, °","Gap, mm"};
    readonly StackPanel[] fields=new StackPanel[7];
    readonly string[] navigation={"Screens","Camera","Game","Triple"};
    readonly string[] titles={"Three screens","Camera and FOV","Start the game","Enable Triple","Controls"};
    readonly string[] subtitles={"Full HD, 2K or 4K on each monitor","One setting for all three cameras","Windowed mode, DLSS and frame generation","Manually in the menu or automatically on track","Automatic detection of Full HD, 2K and 4K"};
    [DllImport("user32.dll")]static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")]static extern bool AllowSetForegroundWindow(int process);
    static EventWaitHandle showRequest;
    T El<T>(string id) where T:FrameworkElement {return (T)host.FindName(id);}
    Button Btn(string name){return El<Button>(name);}
    TextBlock T(string name){return El<TextBlock>(name);}
    CheckBox Check(string name){return El<CheckBox>(name);}
    static Brush ColorOf(string hex){var b=new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));b.Freeze();return b;}
    static readonly Brush Red=ColorOf("#DB1136"),Black=ColorOf("#16171A"),Dim=ColorOf("#515967"),Soft=ColorOf("#EFF3F7"),Ok=ColorOf("#117250"),Error=ColorOf("#AB1830"),Green=ColorOf("#68E8B1"),Pale=ColorOf("#D4BCC2");
    static Visibility Show(bool v){return v?Visibility.Visible:Visibility.Collapsed;}
    bool Active {get{return link!=null && link.Active;}}
    bool Drawing {get{return link!=null && link.Drawing;}}
    bool RacePage {get{return page==3||page==4;}}
    static string Num(decimal n){return n.ToString("0.#",CultureInfo.InvariantCulture);}
    void AddLine(string group,int index,string body){
        var dock=new DockPanel{Margin=new Thickness(0,14,0,0)};
        dock.Children.Add(new TextBlock{Text=index.ToString("00"),Foreground=Red,FontSize=15,FontFamily=new FontFamily("Consolas"),Width=35,Margin=new Thickness(0,4,0,0)});
        dock.Children.Add(new TextBlock{Text=body,Style=(Style)host.FindResource("Body"),Foreground=Black});
        El<StackPanel>(group+"List").Children.Add(dock);
    }
    void BuildEditor(int i){
        var field=fields[i]=new StackPanel{Margin=new Thickness(i==0||i==3?0:6,0,i==2||i==6?0:6,0)};
        field.Children.Add(new TextBlock{Text=labels[i],FontWeight=FontWeights.SemiBold,FontSize=14,Margin=new Thickness(0,0,0,7)});
        var row=new DockPanel();
        field.Children.Add(new Border{Background=Soft,CornerRadius=new CornerRadius(14),Padding=new Thickness(3),Child=row});
        foreach(int s in new[]{-1,1}){
            int dir=s;
            Button step=new Button{Content=dir<0?"−":"+",FontSize=20,Padding=new Thickness(0),Width=42,Height=42,Background=Brushes.White};
            AutomationProperties.SetName(step,(dir<0?"Decrease — ":"Increase — ")+labels[i]);
            DockPanel.SetDock(step,dir<0?Dock.Left:Dock.Right);
            step.Click+=(sender,e)=>Adjust(i,dir);
            row.Children.Add(step);
        }
        var input=new TextBox{FontFamily=new FontFamily("Segoe UI"),FontSize=18,FontWeight=FontWeights.SemiBold,
            Background=Brushes.Transparent,TextAlignment=TextAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center,
            BorderThickness=new Thickness(0,0,0,2),BorderBrush=Brushes.Transparent,
            ToolTip=String.Format("From {0} to {1}. The up and down arrows change the value.",lo[i],hi[i])};
        AutomationProperties.SetName(input,labels[i]);
        values[i]=input;
        input.GotKeyboardFocus+=(s,e)=>{input.BorderBrush=Red;input.SelectAll();};
        input.LostKeyboardFocus+=(s,e)=>{input.BorderBrush=Brushes.Transparent;Commit(i);};
        input.PreviewKeyDown+=(s,e)=>{
            if(e.Key==Key.Enter){Commit(i);input.SelectAll();}
            else if(e.Key==Key.Escape){SyncFields();input.SelectAll();}
            else if(e.Key==Key.Up||e.Key==Key.Down){Commit(i);Adjust(i,e.Key==Key.Up?1:-1);input.SelectAll();}
            else return;
            e.Handled=true;
        };
        row.Children.Add(input);El<UniformGrid>(i<3?"Editors":"ScreenEditors").Children.Add(field);
    }
    void Commit(int i){
        if(sync || values[i].Text==Num(profile[i]))return;
        decimal value;
        if(!Decimal.TryParse(values[i].Text.Replace(',','.'),NumberStyles.AllowDecimalPoint|NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out value)||
            value<lo[i] || value>hi[i]){
            Info(labels[i]+": enter a value from "+lo[i]+" to "+hi[i]+". The previous value was kept.");
            SyncFields();return;
        }
        Set(i,Math.Round(value,1,MidpointRounding.AwayFromZero));
    }
    void Adjust(int i,int delta){
        Set(i,Math.Max(lo[i],Math.Min(hi[i],profile[i]+delta*StepOf(i))));
    }
    void Set(int i,decimal value){
        var next=profile.Copy();
        next[i]=value;
        if(i==2)next.Own=true;
        if(next.Screens && !next.Setup().Valid){
            Info(labels[i]+": these measurements cannot be shown together. The previous value was kept.");
            SyncFields();return;
        }
        profile=next;
        Info("");SyncFields();Persist();
    }
    static decimal StepOf(int i){return i<2||i==3?.5m:1m;}
    void SyncFields(){
        sync=true;
        for(int i=0;i<7;i++)values[i].Text=Num(profile[i]);
        Check("UseScreens").IsChecked=profile.Screens;
        El<UniformGrid>("ScreenEditors").Visibility=Show(profile.Screens);
        fields[2].IsEnabled=Check("Override").IsEnabled=!profile.Screens;
        fields[2].Opacity=Check("Override").Opacity=profile.Screens?.4:1;
        T("ScreenNote").Text=profile.Screens?DescribeSetup(profile):
            "Enter the size, distance and angle of your screens to calculate the FOV of each view.";
        Check("Override").IsChecked=profile.Own;
        values[2].Foreground=profile.Own?Black:Dim;
        sync=false;
    }
    static string DescribeSetup(Preferences p){
        var view=p.Setup();
        return String.Format(CultureInfo.InvariantCulture,"Vertical FOV: {0:0.#}° centre, {1:0.#}° sides. Total horizontal view: {2:0}°.",view.Center,view.Side,view.Total);
    }
    void ToggleScreens(){
        if(sync)return;
        var next=profile.Copy();
        next.Screens=Check("UseScreens").IsChecked==true;
        if(next.Screens && !next.Setup().Valid)Info("These measurements cannot be shown together. Reset the camera to start again.");
        else{profile=next;Info("");Persist();}
        SyncFields();
    }
    // Stay above the spanned game until Triple stops or the user minimises the panel.
    // The game covers the panel once it spans every screen. A Wine virtual
    // desktop has no taskbar or Alt + Tab, so raise the window ourselves.
    void ShowPanel(){
        ReleaseKeys();
        if(closed)return;
        if(host.WindowState==WindowState.Minimized)host.WindowState=WindowState.Normal;
        host.Topmost=true;
        if(!Active)host.Topmost=false; // otherwise Update releases it when Triple stops
        host.Activate();
        SetForegroundWindow(new WindowInteropHelper(host).Handle);
    }
    void Persist(){
        if(link!=null)link.Write(profile);
        Update();
        try{profile.Save(package.Root);}
        catch(Exception){Info("Could not save the profile in the app folder. Check access to LocalAppData.");}
    }
    void Info(string text){
        T("Info").Foreground=Error;
        T("Info").Text=text;T("Info").Visibility=Show(text.Length>0);
    }
    void ImportFile(string path){
        if(commanding)return;
        T("Hint").Text="Your current settings were kept. Select another file or set up the camera manually.";
        T("Hint").Foreground=Dim;
        try{
            T("Hint").Text=profile.Import(path);
            T("Hint").Foreground=Ok;Info("");SyncFields();Persist();
        }catch(FormatException ex){Info(ex.Message);}
         catch(Exception){Info("Could not read the file. Select an accessible copy of app.ini.");}
    }
    void Pick(){
        var dlg=new OpenFileDialog{Title="Import camera from iRacing",FileName="app.ini",Filter="iRacing files (*.ini)|*.ini",CheckFileExists=true};
        string docs=Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string dir=Path.Combine(docs,"iRacing");dlg.InitialDirectory=Directory.Exists(dir)?dir:docs;
        if(dlg.ShowDialog(host)==true)ImportFile(dlg.FileName);
    }
    void Go(int target){
        if(commanding)return;
        page=target;Info("");
        for(int i=0;i<4;i++){
            int n=i;
            tabs[n].Foreground=n==page?Brushes.White:n<page?Black:Dim;
            tabs[n].Background=n==page?Black:Brushes.Transparent;
            tabs[n].Content=(n+1).ToString("00")+"  "+navigation[n];
        }
        El<StackPanel>("Steps").Visibility=Show(page<4);
        T("PanelLabel").Visibility=Show(page==4);
        El<StackPanel>("Screens").Visibility=Show(page==0);
        El<StackPanel>("Camera").Visibility=Show(page==1 || page==4);
        El<StackPanel>("Game").Visibility=Show(page==2);
        El<StackPanel>("Race").Visibility=Show(page==3);
        El<StackPanel>("Controls").Visibility=Show(page!=2);
        binding=false;ShowBinding();
        T("Kicker").Text=page==4?"TRIPLE PANEL":"SETUP  /  0"+(page+1)+" OF 04";
        Btn("Skip").Content=page==4?"Open tutorial":"Skip tutorial";
        if(page==0)Scan();
        El<ScrollViewer>("Scroll").ScrollToHome();
        var body=El<StackPanel>("Page");
        if(host.IsVisible && SystemParameters.ClientAreaAnimation){
            body.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(.55,1,TimeSpan.FromMilliseconds(145)){FillBehavior=FillBehavior.Stop});
        }
        Update();
    }
    void Scan(){
#if QA
        if(testGroup!=null){ApplyLayout(testGroup);return;}
#endif
        IntPtr hwnd=IntPtr.Zero;
        if(link!=null && link.Alive){
            try{
                link.Game.Refresh();
                hwnd=link.Game.MainWindowHandle;
            }catch(InvalidOperationException){}
        }
        ApplyLayout(DesktopLayout.Read(hwnd));
        lastScan=Stopwatch.GetTimestamp();
    }
    void ApplyLayout(DesktopLayout detected){
        layout=detected;
        T("LayoutTitle").Text=layout.Title;
        T("LayoutInfo").Text=layout.Info;
        T("LayoutTitle").Foreground=layout.Ready?Ok:Error;
    }
    void UpdateHeader(DesktopLayout target){
        T("Title").Text=page==0 && target.Ready?"Three "+target.Name+" screens":titles[page];
        T("Sub").Text=page==0 && target.Ready?target.Eye+" on each monitor":
            page==4 && target.Ready?"3 × "+target.Eye+"   /   "+target.Output:subtitles[page];
    }
    void ToggleGuide(){
        bool skip=page!=4;
        Go(skip?4:0);profile.Skip=skip;Persist();
    }
    void SizeLayout(double width,double height){
        bool small=width<795, compact=height<665;
        bool low=height<590;
        El<Border>("Hero").Height=low?118:compact?140:small?166:186;
        T("Title").FontSize=low?25:compact?30:small?36:44;
        T("Kicker").Visibility=Show(!compact);
        T("Sub").Visibility=Show(!compact);
        T("Sub").FontSize=small?14:15;
        Btn("Next").Padding=new Thickness(small?14:23,12,small?14:23,12);
        Btn("Back").Padding=new Thickness(small?10:18,9,small?10:18,9);
        foreach(var tab in tabs){
            tab.Padding=new Thickness(small?6:14,8,small?6:14,8);
            tab.FontSize=small?12:14;
        }
        Btn("Skip").FontSize=small?12:14;
        Btn("Skip").Padding=new Thickness(small?4:12,7,small?4:12,7);
    }
    void Zoom(){host.WindowState=host.WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;}
    public Pilot(Bundle b){
        package=b;
        using(var stream=Bundle.Open("Shell.xaml"))host=(Window)XamlReader.Load(stream);
        WindowChrome.SetWindowChrome(host,new WindowChrome{CaptionHeight=0,ResizeBorderThickness=new Thickness(6),GlassFrameThickness=new Thickness(0),CornerRadius=new CornerRadius(0),UseAeroCaptionButtons=false});
        host.Height=Math.Min(host.Height,SystemParameters.WorkArea.Height-12);
        host.Width=Math.Min(host.Width,SystemParameters.WorkArea.Width-12);
        host.SizeChanged+=(s,e)=>SizeLayout(e.NewSize.Width,e.NewSize.Height);
        El<Image>("Rig").Source=RigArt.Make();
        El<Grid>("Bar").MouseLeftButtonDown+=(s,e)=>{
            if(e.OriginalSource is DependencyObject && e.Source is Button)return;
            if(e.ClickCount==2)Zoom();else if(e.LeftButton==MouseButtonState.Pressed)host.DragMove();
        };
        Btn("Exit").Click+=(s,e)=>host.Close();
        Btn("Minimize").Click+=(s,e)=>host.WindowState=WindowState.Minimized;
        Btn("Maximize").Click+=(s,e)=>Zoom();
        for(int i=0;i<4;i++){
            int n=i;
            var tab=tabs[n]=new Button{Style=(Style)host.FindResource("Plain")};
            tab.Click+=(s,e)=>Go(n);El<StackPanel>("Steps").Children.Add(tab);
        }
        for(int i=0;i<7;i++)BuildEditor(i);
        AddLine("Game",1,"Start the game with the button below or open it in Steam. Wait for the main menu.");
        AddLine("Game",2,"Select windowed mode on one of the three screens. Leave the game's own triple-screen and split-screen modes disabled.");
        AddLine("Game",3,"Choose DLSS and frame generation modes if available. Apply the settings. Disable Triple before changing graphics settings.");
        AddLine("Race",1,"From the game menu or lobby, return to the panel with Alt + Tab and click Enable Triple. The panel stays on top of the game. Minimise it to drive and press the overlay key in the game to bring it back.");
        AddLine("Race",2,"For automatic activation, keep the panel open and go out on track. Follow the server rules when playing online.");
        AddLine("Race",3,"In the cockpit, open the overlay and adjust the camera with the arrow keys. Enter saves the changes, Esc cancels them.");
        try{profile=Preferences.Load(b.Root);}catch{profile=new Preferences();Info("Could not read the profile. Default settings are in use.");}
        SyncFields();T("Hint").Text=ImportHelp;
        Btn("Skip").Click+=(s,e)=>ToggleGuide();
        Btn("Scan").Click+=(s,e)=>{Scan();Update();};
        Btn("Reset").Click+=(s,e)=>{profile=new Preferences{Skip=profile.Skip};Info("");SyncFields();Persist();T("Hint").Text=ImportHelp;T("Hint").Foreground=Dim;};
        Btn("Import").Click+=(s,e)=>Pick();
        Btn("Measure").Click+=(s,e)=>{
            if(sample.Running)sample.Abort("Measurement cancelled");
            else if(Drawing && link.Alive){
                sample.Begin(Stopwatch.GetTimestamp(),(sessionLayout??layout).Output);
                try{link.Game.Refresh();SetForegroundWindow(link.Game.MainWindowHandle);}catch{sample.Abort("The game closed");}
            }
            Update();
        };
        Check("Override").Click+=(s,e)=>{if(!sync){profile.Own=Check("Override").IsChecked==true;SyncFields();Persist();}};
        Check("UseScreens").Click+=(s,e)=>ToggleScreens();
        Btn("Quick").Click+=async (s,e)=>await Command(!Active);
        Btn("Back").Click+=(s,e)=>{if(page==4)CopyReport();else Go(page-1);};
        Btn("Next").Click+=async (s,e)=>await Next();
        host.AllowDrop=true;
        host.PreviewDragOver+=(s,e)=>{e.Effects=!commanding && e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;};
        host.PreviewDrop+=(s,e)=>{
            e.Handled=true;
            var files=e.Data.GetData(DataFormats.FileDrop) as string[];
            if(commanding || files==null)return;
            if(page!=1 && page!=4)Go(1);
            if(files.Length==1)ImportFile(files[0]);else Info("Drag in a single app.ini file.");
        };
        host.Closing+=OnClosing;
        InitControls();
        host.Closed+=(s,e)=>{closed=true;timer.Stop();CloseControls();SystemEvents.DisplaySettingsChanged-=OnDisplays;Release();};
        Scan();Go(profile.Skip?4:0);
        timer.Interval=TimeSpan.FromSeconds(1);timer.Tick+=async (s,e)=>await Poll();
    }
    void OnDisplays(object sender,EventArgs e){
        if(!closed)host.Dispatcher.BeginInvoke(new Action(()=>{if(!closed){Scan();Update();}}));
    }
    void Release(){
        ReleaseKeys();
        if(feed!=null)feed.Gate.Reset();
        if(sample.Running)sample.Abort("The game closed");
        if(link!=null){link.Dispose();link=null;}
        sessionLayout=null;Scan();
        actionError="";notice="";
    }
    void Update(){
        ShowBinding();
        bool running=link!=null;
        bool usable=running && link.Compatible;
        bool active=Active;
        if(!active && !commanding && host.Topmost)host.Topmost=false;
        if(!active && !commanding)sessionLayout=null;
        else if(sessionLayout==null && layout.Ready)sessionLayout=layout;
        var target=sessionLayout??layout;
        UpdateHeader(target);
        bool race=RacePage;
        bool waiting=launched && !running && DateTime.UtcNow-launchTime<TimeSpan.FromSeconds(25);
        bool changing=commanding;
        El<Border>("TestRow").Visibility=Show(page==4 && (active||sample.Results.Count>0));
        Btn("Measure").IsEnabled=Drawing || sample.Running;
        Btn("Measure").Content=sample.Running?"Cancel":"Measure 30 s";
        T("SampleLabel").Text=sample.Label;
        T("SampleHint").Text=sample.Running?"Note the FPS with frame generation separately from the NVIDIA counter.":Drawing?"Measurement starts 5 seconds after you click.":"Results stay in the report until you close the panel.";
        string label=Drawing?"Triple enabled":active?"Triple connected":usable?"Game running":running?"Checking game":waiting?"Starting Steam":"Game closed";
        T("GameLabel").Text=label;
        El<System.Windows.Shapes.Ellipse>("Light").Fill=usable?Green:Pale;
        Btn("Skip").IsEnabled=!changing;
        El<StackPanel>("Steps").IsEnabled=!changing;
        El<StackPanel>("Page").IsEnabled=!changing;
        Btn("Back").Visibility=Show(page!=0);
        Btn("Back").Content=page==4?"Copy report":"Back";
        Btn("Back").IsEnabled=!changing;
        Btn("Quick").Visibility=Show(page==0 && (active || usable));
        Btn("Quick").Content=active?"Disable Triple":"Enable Triple";
        Btn("Quick").IsEnabled=!changing && (active || CanStart);
        Btn("Next").Content=changing?notice:
            page==0?"Set up camera":page==1?"Continue to game":active?"Disable Triple":
            !running?waiting?"Starting…":"Start game":page==2?"Continue to Triple":"Enable Triple";
        Btn("Next").IsEnabled=!changing && (page<2 || active || (!running && !ambiguous && !waiting && installError.Length==0) ||
            (page==2 && usable) || (race && CanStart));
        string status=page==0?"Window "+layout.Output:page==1?"Camera settings":!running?"Waiting for the game":"Checking the game…";
        string detail=page==0?"Next: import from iRacing or set up manually.":page==1?
            (profile.Screens?"The FOV of each view comes from your screen measurements.":profile.Own?"Height, tilt and FOV are shared by all three views.":"The game currently controls the field of view."):
            waiting?"Waiting for the Wreckfest 2 window.":"Open the game through Steam in windowed mode.";
        bool warning=false;
        if(page>=2 && usable){
            status=page==2?"Game found":"Ready to enable from the menu";
            detail=page==2?"Apply your graphics settings, then continue to Triple.":"This panel stays on top. Minimise it to drive, then press "+options.Shortcut+" in the game to return.";
            UpdateAutoStatus(ref status,ref detail);
        }
        if(page==0 && CanStart)detail="You can enable Triple right from the game menu.";
        if(page>=2 && !layout.Ready && !active){
            status=layout.Title;detail=layout.Info;warning=true;
        }
        if(page==0 && !layout.Ready){status="You can continue the setup";detail="Triple needs three Full HD, 2K or 4K screens.";}
        if(!running && !layout.Ready && page>=2 && !ambiguous){
            status="Screen selection";detail="Open the game on the centre screen of the group you want.";
        }
        if(active){
            status=Drawing?"Three views · "+target.Output:link.State==8?"Triple enabled":"Preparing three cameras…";
            detail=Drawing?(link.Rate>0?String.Format("Scene ≈ {0:0.0} FPS excluding generated frames.",link.Rate):"Checking the scene frame rate…"):
                "The three views appear once the game loads a camera. "+options.Shortcut+" in the game opens this panel.";
            if(!layout.SameGroup(sessionLayout)){
                status="The screen layout changed";detail="Disable Triple and enable it again for the new resolution.";warning=true;
            }
            if(link.Error!=0 || link.State==9){warning=true;status="Rendering error";detail="Disable Triple and restart the game. Try without DLSS and frame generation.";}
        }
        if(ambiguous){warning=true;status="Several copies of the game are open";detail="Keep only one Wreckfest 2 process running.";}
        if(running && !usable && link.Problem!=""){warning=true;status="Game not ready";detail=link.Problem;}
        if(installError!=""){warning=true;status="Setup error";detail=installError;}
        if(actionError!=""){warning=true;status="Check the connection";detail=actionError;}
        if(changing){warning=false;status=notice;detail="Wait for the game to respond.";}
        T("Status").Foreground=warning?Error:Drawing?Ok:Black;
        T("Status").Text=status;T("Detail").Text=detail;
    }
    async Task Poll(){
        if(polling||commanding||closed||installError!="")return;
        polling=true;
        try{
            if(link!=null&&!link.Alive){Release();retryConfigAt=0;}
            if(portBusy && clock.ElapsedMilliseconds>=retryConfigAt)SetupFeed();
            if(link==null){
                if(pendingConfig && clock.ElapsedMilliseconds>=retryConfigAt)SetupFeed();
                link=GameLink.Find(out ambiguous);
                if(link==null)return;
                if(feed!=null){feed.Drain(clock.ElapsedMilliseconds,false);feed.Gate.Reset();}
                launched=false;actionError="";Scan();
            }
            var current=link;
            if(!Active && Stopwatch.GetTimestamp()-lastScan>Stopwatch.Frequency)Scan();
            if(!current.Loaded && !current.Blocked && (current.Checked==0 || Stopwatch.GetTimestamp()-current.Checked>Stopwatch.Frequency*2)){
                Update();
                string cmd=current.Compatible?"inspect":"preflight";
                var result=await Task.Run(()=>package.Run(current.Id,cmd));
                if(closed || current!=link || commanding)return;
                if(!current.Alive){Release();return;}
                current.Accept(result,profile);current.Checked=Stopwatch.GetTimestamp();
            }else current.Sample();
        }catch(Exception){
            if(link!=null){link.Compatible=false;link.Loaded=false;link.Problem="Could not check the game. Reconnecting.";}
        }finally{
            polling=false;
            if(!closed){
                if(sample.Running)sample.Tick(Stopwatch.GetTimestamp(),Drawing,link==null?0:link.Frames);
                Update();
            }
        }
        await DriveRace();
    }
    void Launch(){
        if(link!=null || ambiguous || closed)return;
        try{
            Process.Start(new ProcessStartInfo("steam://rungameid/1203190"){UseShellExecute=true});
            launchTime=DateTime.UtcNow;launched=true;actionError="";
        }catch(Exception){actionError="Could not open Steam. Start Wreckfest 2 manually.";}
        Update();
    }
    async Task Next(){
        if(commanding)return;
        if(page<2){Go(page+1);return;}
        if(link==null){Launch();return;}
        if(Active){await Command(false);return;}
        if(page==2){Go(3);return;}
        await Command(true);
    }
    async Task Command(bool start,bool automatic=false){
        if(commanding || link==null || !link.Compatible || closed)return;
        if(start){
            Scan();
            if(automatic ? Decide(clock.ElapsedMilliseconds)!=RaceAction.Enable : !CanStart){Update();return;}
            sessionLayout=layout;
        }
        NoteCommand(start,automatic);
        var session=link;
        if(!start && sample.Running)sample.Abort("Triple disabled");
        if(!session.Alive){Release();Update();return;}
        actionError="";commanding=true;
        notice=start?"Enabling Triple…":"Restoring window…";Update();
        try{
#if !QA
            if(start && !automatic){
                session.Game.Refresh();
                var hwnd=session.Game.MainWindowHandle;
                if(hwnd!=IntPtr.Zero)SetForegroundWindow(hwnd);
            }
#endif
            string result=await Task.Run(()=>package.Run(session.Id,start?"start-triple":"stop-triple"));
            if(!session.Alive){Release();return;}
            if(!result.StartsWith("installed=")){
                actionError=GameLink.Explain(result);
                if(result.Contains("timed out")){
                    session.Blocked=true;session.Compatible=false;
                    actionError="No response from the game. Restart Wreckfest 2 before enabling Triple again.";
                }
            }else{
                session.Loaded=true;
            }
            session.Sample();
        }catch(Exception){actionError="Check that the game is running and the app files are accessible.";}
        finally{
            commanding=false;
            if(link!=null){link.Checked=0;link.Loaded=false;}
            Update();
        }
        if(start && actionError=="" && Active){
            Go(4);profile.Skip=true;Persist();
#if !QA
            if(!automatic)ShowPanel();
#endif
        }
        await Poll();
    }
    void CopyReport(){
        var target=sessionLayout??layout;
        var text="Wreckfest 2 · Triple\r\n"+target.Title+" · "+target.Info+"\r\n"+
            String.Format("Height {0} cm, tilt {1}°, FOV {2}\r\n",Num(profile.Height),Num(profile.Pitch),profile.Screens?"from screens":profile.Own?Num(profile.Fov)+"°":"set by game")+
            (profile.Screens?String.Format("Screens {0} in, distance {1} cm, side angle {2}°, gap {3} mm. ",Num(profile.Size),Num(profile.Distance),Num(profile.Angle),Num(profile.Gap))+DescribeSetup(profile)+"\r\n":"")+
            T("Status").Text+" · "+T("Detail").Text;
        if(link!=null)text+=String.Format("\r\nState {0}, code 0x{1:X8}, scene frames {2}",link.State,link.Error,link.Frames);
        if(Drawing)text+=String.Format(", current FOV {0:0.#}°",link.Lens);
        if(sample.Results.Count>0)text+="\r\nScene frames were measured before frame generation.";
        foreach(var result in sample.Results)text+="\r\n"+result;
        text+="\r\nFor each run, add the track, GPU, DLSS mode, frame generation setting and displayed FPS from the NVIDIA counter.";
        try{Clipboard.SetText(text);Info("Report copied. Add the DLSS mode and the FPS from the NVIDIA counter.");T("Info").Foreground=Ok;}
        catch(Exception){Info("Could not copy the report. Try again.");}
    }
    void OnClosing(object sender,CancelEventArgs e){
        if(commanding){e.Cancel=true;return;}
        if(!Active || link==null || !link.Alive)return;
        e.Cancel=MessageBox.Show(host,"Triple stays enabled until you exit the game. To restore the normal window now, click No and disable Triple in the panel. Close the panel?",
            "Triple",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes;
    }
    void Start(){
        try{package.Prepare();}
        catch(Exception){installError="Could not prepare the components in LocalAppData. Check access to the folder and restart the app.";}
        Update();SystemEvents.DisplaySettingsChanged+=OnDisplays;
        host.Loaded+=async (s,e)=>{if(installError=="")EnableControls();timer.Start();await Poll();};
        host.ContentRendered+=(s,e)=>{if(host.IsActive){if(page==0)Btn("Next").Focus();else Btn("Import").Focus();}};
        if(Environment.GetCommandLineArgs().Contains("--minimized")){
            host.ShowActivated=false;host.WindowState=WindowState.Minimized;
        }
        Application.Current.Run(host);
    }
#if !QA
    [STAThread] public static void Main(){
        try{
            bool first;
            using(var mutex=new Mutex(true,@"Local\WF2TripleCameraPanel",out first)){
                showRequest=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\WF2TripleCameraPanel-show");
                if(!first){
                    // Opening the app again raises the panel that is already running.
                    AllowSetForegroundWindow(-1);showRequest.Set();
                    return;
                }
                string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WF2Triple","Universal");
                new Application();
                new Pilot(new Bundle(root)).Start();
            }
        }catch(Exception ex){MessageBox.Show("Could not open the panel. "+ex.Message,"Triple",MessageBoxButton.OK,MessageBoxImage.Error);}
    }
#endif
}
