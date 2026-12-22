using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

sealed class PanelOptions {
    public bool Auto=true;
    public int KeyCode=45,Mods;
    public static bool ValidKey(int vk){
        return vk>=8 && vk<=254 && vk!=16 && vk!=17 && vk!=18 && vk!=91 && vk!=92 && (vk<160 || vk>165)
            && KeyInterop.KeyFromVirtualKey(vk)!=Key.None;
    }
    public static string Describe(int key,int mods){
        string name=KeyInterop.KeyFromVirtualKey(key).ToString();
        if(key>=48 && key<=57)name=((char)key).ToString();
        if(key==13)name="Enter";if(key==27)name="Esc";if(key==33)name="Page Up";if(key==34)name="Page Down";
        return ((mods&2)!=0?"Ctrl + ":"")+((mods&1)!=0?"Alt + ":"")+((mods&4)!=0?"Shift + ":"")+((mods&8)!=0?"Win + ":"")+name;
    }
    public string Shortcut {get{return Describe(KeyCode,Mods);}}
    public void Save(string root){
        string text=(Auto?"1":"0")+"\n"+KeyCode+"\n"+Mods;
        Bundle.AtomicWrite(Path.Combine(root,"options.txt"),Encoding.UTF8.GetBytes(text));
    }
    public static PanelOptions Load(string root){
        string file=Path.Combine(root,"options.txt");
        if(!File.Exists(file))return new PanelOptions();
        var data=File.ReadAllLines(file);
        int key,mods;
        if(data.Length!=3 || (data[0]!="1" && data[0]!="0") || !Int32.TryParse(data[1],out key) ||
            !Int32.TryParse(data[2],out mods) || !ValidKey(key) || mods<0 || mods>15)throw new FormatException();
        return new PanelOptions{Auto=data[0]=="1",KeyCode=key,Mods=mods};
    }
}

sealed partial class Pilot {
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr window,out int process);
    [DllImport("user32.dll")]static extern bool RegisterHotKey(IntPtr hwnd,int id,int mods,int vk);
    [DllImport("user32.dll")]static extern bool UnregisterHotKey(IntPtr hwnd,int id);
    [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW")]static extern IntPtr StyleOf(IntPtr hwnd,int index);
    [DllImport("user32.dll",EntryPoint="SetWindowLongPtrW")]static extern IntPtr ApplyStyle(IntPtr hwnd,int index,IntPtr value);
    [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int w,int h,uint flags);
    const int ToggleId=0x4650,TestId=0x465F;
    static readonly int[] NavKeys={38,40,37,39,13,27};
    readonly int[] navMods={-1,-1,-1,-1,-1,-1};
    readonly DispatcherTimer pulse=new DispatcherTimer(DispatcherPriority.Background);
    readonly Stopwatch clock=Stopwatch.StartNew();
    IntPtr panelHandle;
    PanelOptions options;
    bool binding,toggleRegistered;
    string keyError="",feedNote="";
    long registerAfter;
    Window hud;
    Preferences draft;
    int selected;
    readonly Border[] hudRows=new Border[4];
    readonly TextBlock[] hudValues=new TextBlock[4],hudNames=new TextBlock[4];
    readonly Button[,] hudSteps=new Button[4,2];
    readonly string[] hudLabels={"Seat height","Horizon tilt","Vertical FOV","","Eye distance","Side angle"};
    // Measured screens replace the FOV row with the two values worth tuning by eye.
    int HudCount {get{return draft!=null && draft.Screens?4:3;}}
    int HudField(int row){return draft!=null && draft.Screens && row>=2?row+2:row;}
    T H<T>(string id) where T:FrameworkElement {return (T)hud.FindName(id);}
    bool GameFocused(){
#if QA
        if(testForeground.HasValue)return testForeground.Value;
#endif
        if(link==null)return false;
        int pid;IntPtr window=GetForegroundWindow();
        return window!=IntPtr.Zero && GetWindowThreadProcessId(window,out pid)!=0 && pid==link.Id;
    }
    void InitControls(){
        try{options=PanelOptions.Load(package.Root);}
        catch{options=new PanelOptions{Auto=false};Info("Could not read the shortcut. It was set to Insert and auto-start was turned off.");}
        Check("Auto").IsChecked=options.Auto;
        Check("Auto").Click+=(s,e)=>{
            var next=new PanelOptions{KeyCode=options.KeyCode,Mods=options.Mods,Auto=Check("Auto").IsChecked==true};
            if(SaveOptions(next))SetupFeed();
            Check("Auto").IsChecked=options.Auto;Update();
        };
        Btn("Bind").Click+=(s,e)=>{ReleaseKeys();binding=!binding;keyError="";ShowBinding();};
        Btn("RestoreKey").Click+=(s,e)=>SetBinding(45,0);
        host.PreviewKeyDown+=(s,e)=>{
            if(!binding)return;
            e.Handled=true;
            if(e.IsRepeat)return;
            Key key=e.Key==Key.System?e.SystemKey:e.Key==Key.ImeProcessed?e.ImeProcessedKey:e.Key;
            int vk=KeyInterop.VirtualKeyFromKey(key);
            if(!PanelOptions.ValidKey(vk))return;
            SetBinding(vk,(int)Keyboard.Modifiers);
        };
        host.Deactivated+=(s,e)=>{if(binding){binding=false;ShowBinding();}};
        host.Activated+=(s,e)=>ReleaseKeys();
        ShowBinding();
    }
    bool SaveOptions(PanelOptions choice){
        try{choice.Save(package.Root);options=choice;return true;}
        catch{keyError="Could not save the settings. Check access to the app folder.";ShowBinding();return false;}
    }
    void SetBinding(int key,int mods){
        ReleaseKeys();binding=false;keyError="";
        if(panelHandle==IntPtr.Zero || !RegisterHotKey(panelHandle,TestId,mods|0x4000,key)){
            keyError=PanelOptions.Describe(key,mods)+" is in use or reserved by Windows. The previous shortcut was kept.";
        }else{
            UnregisterHotKey(panelHandle,TestId);
            SaveOptions(new PanelOptions{KeyCode=key,Mods=mods,Auto=options.Auto});registerAfter=0;
        }
        ShowBinding();
    }
    void ShowBinding(){
        Btn("Bind").Content=binding?"Press a key…":options.Shortcut;
        Btn("Bind").Background=binding?Red:Black;
        Btn("RestoreKey").Visibility=Show(!binding && (options.KeyCode!=45 || options.Mods!=0));
        var note=T("AutoNote");
        note.Foreground=keyError!=""?Error:Dim;
        note.Text=binding?"Press a key, or a combination with Ctrl, Alt, Shift or Win. Click the button again to cancel.":
            keyError!=""?keyError:feedNote!=""?feedNote:
            Drawing?"Press "+options.Shortcut+" in the game to adjust the cameras or return to this panel. Click the button to change the key.":
            Active?"Press "+options.Shortcut+" in the game to return to this panel. The camera overlay opens once three views are drawn.":
            options.Auto?"Triple turns on automatically on track. In the menu and lobby you can enable it manually.":"Manual activation is available in the menu, in the lobby and on track.";
    }
    void EnableControls(){
        panelHandle=new WindowInteropHelper(host).Handle;
        HwndSource.FromHwnd(panelHandle).AddHook(HotMessage);
        SetupFeed();
        pulse.Interval=TimeSpan.FromMilliseconds(85);
        pulse.Tick+=(s,e)=>Pulse();
        pulse.Start();
    }
    void Pulse(){
        if(closed)return;
        if(showRequest!=null && showRequest.WaitOne(0))ShowPanel();
        if(feed!=null){
            try{feed.Drain(clock.ElapsedMilliseconds,link!=null);}
            catch{DisconnectFeed();feedNote="No telemetry signal. Enable Triple manually.";ShowBinding();}
        }
        if(draft!=null && !Drawing)Dismiss(false);
        if(binding || commanding || !Active || !GameFocused() || !(sessionLayout??layout).Ready){
            if(toggleRegistered || draft!=null)ReleaseKeys();
            return;
        }
        if(!toggleRegistered && clock.ElapsedMilliseconds>=registerAfter){
            toggleRegistered=RegisterHotKey(panelHandle,ToggleId,options.Mods|0x4000,options.KeyCode);
            registerAfter=clock.ElapsedMilliseconds+2500;
            keyError=toggleRegistered?"":options.Shortcut+" is unavailable. Assign another key to the overlay.";
            ShowBinding();
        }
    }
    void NavOn(){
        for(int i=0;i<NavKeys.Length;i++){
            // Keep the user's choice even when it's an arrow, Enter or Escape.
            foreach(int mods in new[]{0,2,4,6}){
                if(options.KeyCode==NavKeys[i] && options.Mods==mods)continue;
                if(RegisterHotKey(panelHandle,ToggleId+1+i,mods|(i==2||i==3?0:0x4000),NavKeys[i])){
                    navMods[i]=mods;break;
                }
            }
        }
    }
    void NavOff(){
        for(int i=0;i<NavKeys.Length;i++){
            if(navMods[i]>=0)UnregisterHotKey(panelHandle,ToggleId+1+i);
            navMods[i]=-1;
        }
    }
    void ReleaseKeys(){
        if(draft!=null)Dismiss(false);else NavOff();
        if(toggleRegistered)UnregisterHotKey(panelHandle,ToggleId);
        toggleRegistered=false;registerAfter=0;
    }
    IntPtr HotMessage(IntPtr hwnd,int message,IntPtr wp,IntPtr lp,ref bool handled){
        if(message!=0x312 || !toggleRegistered)return IntPtr.Zero;
        int id=wp.ToInt32()-ToggleId;
        if(id<0 || id>6)return IntPtr.Zero;
        handled=true;
        if(!GameFocused() || !Active || commanding || closed){ReleaseKeys();return IntPtr.Zero;}
        try{
            if(id==0){if(draft!=null)Dismiss(false);else if(Drawing)OpenHud();else ShowPanel();}
            else if(draft!=null && navMods[id-1]>=0)Navigate(id);
        }catch{
            ReleaseKeys();keyError="Could not open the in-game overlay. Use the camera panel instead.";ShowBinding();
        }
        return IntPtr.Zero;
    }
    void Navigate(int id){
        if(id==5 || id==6){Dismiss(id==5);return;}
        if(id==1 || id==2){selected=(selected+(id==1?HudCount-1:1))%HudCount;RefreshHud();return;}
        if(id==3 || id==4)Nudge(selected,id==3?-1:1);
    }
    static IntPtr NoActivate(IntPtr hwnd,int msg,IntPtr w,IntPtr l,ref bool handled){
        if(msg==0x21){handled=true;return new IntPtr(3);} // WM_MOUSEACTIVATE: MA_NOACTIVATE
        return IntPtr.Zero;
    }
    void BuildHud(){
        using(var stream=Bundle.Open("Hud.xaml"))hud=(Window)XamlReader.Load(stream);
        hud.SourceInitialized+=(s,e)=>{
            var hwnd=new WindowInteropHelper(hud).Handle;
            ApplyStyle(hwnd,-20,new IntPtr(StyleOf(hwnd,-20).ToInt64()|0x08000080L));
            if((StyleOf(hwnd,-20).ToInt64()&0x08000000L)==0)throw new InvalidOperationException();
            HwndSource.FromHwnd(hwnd).AddHook(NoActivate);
        };
        for(int i=0;i<4;i++)BuildHudRow(i);
        H<Button>("PanelHud").Click+=(s,e)=>ShowPanel();
        H<Button>("SaveHud").Click+=(s,e)=>Dismiss(true);
        H<Button>("CancelHud").Click+=(s,e)=>Dismiss(false);
    }
    void BuildHudRow(int i){
        var dock=new DockPanel();
        var row=hudRows[i]=new Border{CornerRadius=new CornerRadius(14),Padding=new Thickness(10,7,7,7),
            BorderThickness=new Thickness(1),Margin=new Thickness(0,0,0,6),Child=dock};
        H<StackPanel>("HudRows").Children.Add(row);
        var label=hudNames[i]=new TextBlock{FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center,Width=177};
        dock.Children.Add(label);
        foreach(int sign in new[]{-1,1}){
            int dir=sign;
            var step=hudSteps[i,dir<0?0:1]=new Button{Content=dir<0?"−":"+",FontSize=22,Width=44};
            DockPanel.SetDock(step,dir<0?Dock.Left:Dock.Right);
            step.Click+=(s,e)=>Nudge(i,dir);
            dock.Children.Add(step);
        }
        hudValues[i]=new TextBlock{FontSize=21,FontWeight=FontWeights.Bold,VerticalAlignment=VerticalAlignment.Center,TextAlignment=TextAlignment.Center};
        dock.Children.Add(hudValues[i]);
        row.PreviewMouseLeftButtonDown+=(s,e)=>{if(draft!=null){selected=i;RefreshHud();}};
    }
    void BeginPreview(){
        if(hud==null)BuildHud();
        selected=2;
        draft=profile.Copy();
        if(!profile.Own && link!=null && link.Lens>=30 && link.Lens<=100)draft.Fov=Math.Round((decimal)link.Lens,1);
        RefreshHud();
    }
    void OpenHud(){
        NavOn();BeginPreview();
        var screen=(sessionLayout??layout).Center;
        int pad=screen.Height/20;
        IntPtr hwnd=new WindowInteropHelper(hud).EnsureHandle();
        // Establish the target monitor's DPI before arranging the visible content.
        const uint noSizeNoActivate=0x11;
        IntPtr top=new IntPtr(-1);
        if(!SetWindowPos(hwnd,top,screen.Left+pad,screen.Top+pad,0,0,noSizeNoActivate))throw new InvalidOperationException();
        double dpi=HwndSource.FromHwnd(hwnd).CompositionTarget.TransformToDevice.M11;
        double scale=Math.Max(1,screen.Height/1250.0)/dpi;
        H<Border>("HudBody").LayoutTransform=new ScaleTransform(scale,scale);
        hud.UpdateLayout();
        if(!GameFocused()){ReleaseKeys();return;}
        hud.Show();
        if(!SetWindowPos(hwnd,top,screen.Left+pad,screen.Top+pad,0,0,noSizeNoActivate))throw new InvalidOperationException();
    }
    decimal DraftValue(int row){return draft[HudField(row)];}
    void Nudge(int i,int dir){
        if(draft==null)return;
        selected=i;
        int field=HudField(i);
        var next=draft.Copy();
        next[field]=Math.Max(lo[field],Math.Min(hi[field],draft[field]+dir*StepOf(field)));
        if(field==2)next.Own=true;
        if(!next.Screens || next.Setup().Valid)draft=next;
        if(link!=null)link.Write(draft);
        RefreshHud();
    }
    string NavName(int i){
        int mods=navMods[i];
        if(mods<0)return "";
        return (mods==0?"":mods==2?"Ctrl+":mods==4?"Shift+":"Ctrl+Shift+")+new[]{"↑","↓","←","→","Enter","Esc"}[i];
    }
    void RefreshHud(){
        for(int i=0;i<4;i++){
            hudRows[i].Visibility=Show(i<HudCount);
            if(i>=HudCount)continue;
            int field=HudField(i);
            hudNames[i].Text=hudLabels[field];
            for(int s=0;s<2;s++)AutomationProperties.SetName(hudSteps[i,s],(s==0?"Decrease — ":"Increase — ")+hudLabels[field]);
            hudRows[i].BorderBrush=i==selected?ColorOf("#FF526D"):Brushes.Transparent;
            hudRows[i].Background=i==selected?ColorOf("#421923"):ColorOf("#222329");
            hudValues[i].Text=Num(DraftValue(i))+(field==0||field==4?" cm":"°");
            hudSteps[i,0].IsEnabled=DraftValue(i)>lo[field];
            hudSteps[i,1].IsEnabled=DraftValue(i)<hi[field];
        }
        H<TextBlock>("HudKey").Text=options.Shortcut;
        H<Button>("SaveHud").Content="Save"+(navMods[4]<0?"":"  ·  "+NavName(4));
        H<Button>("CancelHud").Content="Cancel"+(navMods[5]<0?"":"  ·  "+NavName(5));
        H<TextBlock>("HudHint").Text=navMods.Take(4).Any(x=>x<0)?"Use the − and + buttons to adjust the camera.":
            NavName(0)+" "+NavName(1)+"   Select     "+NavName(2)+" "+NavName(3)+"   Adjust"+(draft.Own||draft.Screens?"":"     FOV from game");
    }
    void Dismiss(bool save){
        if(draft==null)return;
        if(save){
            if(link==null || !Drawing || !link.Alive)save=false;
            else try{
                if(!draft.Own)draft.Fov=profile.Fov;
                draft.Save(package.Root);profile=draft;SyncFields();
            }catch{H<TextBlock>("HudHint").Text="Could not save. Try again or press Cancel.";return;}
        }
        draft=null;NavOff();
        if(hud!=null && hud.IsVisible)hud.Hide();
        if(link!=null)link.Write(profile);
        if(save)Update();
    }
    void CloseControls(){
        pulse.Stop();ReleaseKeys();DisconnectFeed();
        if(hud!=null){hud.Close();hud=null;}
    }
}
