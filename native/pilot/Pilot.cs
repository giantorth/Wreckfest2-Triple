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
[assembly:System.Reflection.AssemblyDescription("Три независимые проекции для Full HD, 2K и 4K")]

sealed partial class Pilot {
    const string ImportHelp="Выбери или перетащи app.ini из папки «Документы\\iRacing». Подойдёт профиль трёх экранов 16:9. Можно настроить вручную.";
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
    readonly TextBox[] values=new TextBox[3];
    readonly Button[] tabs=new Button[4];
    readonly decimal[] lo={-50,-30,30},hi={50,30,100};
    readonly string[] labels={"Высота, см","Наклон, °","FOV, °"};
    readonly string[] navigation={"Экраны","Камера","Игра","Трипла"};
    readonly string[] titles={"Три экрана","Камера и FOV","Запуск игры","Запуск триплы","Управление"};
    readonly string[] subtitles={"Full HD, 2K или 4K на каждом мониторе","Одна настройка для всех трёх камер","Оконный режим, DLSS и генерация кадров","Вручную в меню или автоматически на трассе","Автоопределение Full HD, 2K и 4K"};
    [DllImport("user32.dll")]static extern bool SetForegroundWindow(IntPtr window);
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
    static string Num(decimal n){return n.ToString("0.#",CultureInfo.GetCultureInfo("ru-RU"));}
    void AddLine(string group,int index,string body){
        var dock=new DockPanel{Margin=new Thickness(0,14,0,0)};
        dock.Children.Add(new TextBlock{Text=index.ToString("00"),Foreground=Red,FontSize=15,FontFamily=new FontFamily("Consolas"),Width=35,Margin=new Thickness(0,4,0,0)});
        dock.Children.Add(new TextBlock{Text=body,Style=(Style)host.FindResource("Body"),Foreground=Black});
        El<StackPanel>(group+"List").Children.Add(dock);
    }
    void BuildEditor(int i){
        var field=new StackPanel{Margin=new Thickness(i==0?0:6,0,i==2?0:6,0)};
        field.Children.Add(new TextBlock{Text=labels[i],FontWeight=FontWeights.SemiBold,FontSize=14,Margin=new Thickness(0,0,0,7)});
        var row=new DockPanel();
        field.Children.Add(new Border{Background=Soft,CornerRadius=new CornerRadius(14),Padding=new Thickness(3),Child=row});
        foreach(int s in new[]{-1,1}){
            int dir=s;
            Button step=new Button{Content=dir<0?"−":"+",FontSize=20,Padding=new Thickness(0),Width=42,Height=42,Background=Brushes.White};
            AutomationProperties.SetName(step,(dir<0?"Уменьшить — ":"Увеличить — ")+labels[i]);
            DockPanel.SetDock(step,dir<0?Dock.Left:Dock.Right);
            step.Click+=(sender,e)=>Adjust(i,dir);
            row.Children.Add(step);
        }
        var input=new TextBox{FontFamily=new FontFamily("Segoe UI"),FontSize=18,FontWeight=FontWeights.SemiBold,
            Background=Brushes.Transparent,TextAlignment=TextAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center,
            BorderThickness=new Thickness(0,0,0,2),BorderBrush=Brushes.Transparent,
            ToolTip=String.Format("От {0} до {1}. Стрелки вверх и вниз меняют значение.",lo[i],hi[i])};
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
        row.Children.Add(input);El<UniformGrid>("Editors").Children.Add(field);
    }
    decimal Get(int i){return i==0?profile.Height:i==1?profile.Pitch:profile.Fov;}
    void Commit(int i){
        if(sync || values[i].Text==Num(Get(i)))return;
        decimal value;
        if(!Decimal.TryParse(values[i].Text.Replace(',','.'),NumberStyles.AllowDecimalPoint|NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out value)||
            value<lo[i] || value>hi[i]){
            Info(labels[i]+" — введи от "+lo[i]+" до "+hi[i]+". Сохранено прежнее значение.");
            SyncFields();return;
        }
        Set(i,Math.Round(value,1,MidpointRounding.AwayFromZero));
    }
    void Adjust(int i,int delta){
        Set(i,Math.Max(lo[i],Math.Min(hi[i],Get(i)+delta*(i==2?1m:.5m))));
    }
    void Set(int i,decimal value){
        if(i==0)profile.Height=value;
        else if(i==1)profile.Pitch=value;
        else{profile.Fov=value;profile.Own=true;}
        Info("");SyncFields();Persist();
    }
    void SyncFields(){
        sync=true;
        for(int i=0;i<3;i++)values[i].Text=Num(Get(i));
        Check("Override").IsChecked=profile.Own;
        values[2].Foreground=profile.Own?Black:Dim;
        sync=false;
    }
    void Persist(){
        if(link!=null)link.Write(profile);
        Update();
        try{profile.Save(package.Root);}
        catch(Exception){Info("Не удалось сохранить профиль в папке приложения. Проверь доступ к LocalAppData.");}
    }
    void Info(string text){
        T("Info").Foreground=Error;
        T("Info").Text=text;T("Info").Visibility=Show(text.Length>0);
    }
    void ImportFile(string path){
        if(commanding)return;
        T("Hint").Text="Текущие параметры сохранены. Выбери другой файл или настрой камеру вручную.";
        T("Hint").Foreground=Dim;
        try{
            T("Hint").Text=profile.Import(path);
            T("Hint").Foreground=Ok;Info("");SyncFields();Persist();
        }catch(FormatException ex){Info(ex.Message);}
         catch(Exception){Info("Не удалось прочитать файл. Выбери доступную копию app.ini.");}
    }
    void Pick(){
        var dlg=new OpenFileDialog{Title="Импорт камеры из iRacing",FileName="app.ini",Filter="Файлы iRacing (*.ini)|*.ini",CheckFileExists=true};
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
        T("Kicker").Text=page==4?"ПАНЕЛЬ ТРИПЛЫ":"НАСТРОЙКА  /  0"+(page+1)+" ИЗ 04";
        Btn("Skip").Content=page==4?"Открыть обучение":"Пропустить обучение";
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
        T("Title").Text=page==0 && target.Ready?"Три экрана в "+target.Name:titles[page];
        T("Sub").Text=page==0 && target.Ready?target.Eye+" на каждом мониторе":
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
        for(int i=0;i<3;i++)BuildEditor(i);
        AddLine("Game",1,"Запусти игру кнопкой внизу или открой её в Steam. Дождись главного меню.");
        AddLine("Game",2,"Выбери оконный режим на одном из трёх экранов. Оставь штатную триплу и разделённый экран выключенными.");
        AddLine("Game",3,"Выбери режим DLSS и генерации кадров, если они доступны. Примени настройки. Перед сменой графики выключай триплу.");
        AddLine("Race",1,"В меню игры или в лобби вернись в панель через Alt + Tab и нажми «Включить триплу». Она останется включённой между заездами.");
        AddLine("Race",2,"Для автоматического включения оставь панель открытой и выйди на трассу. В сетевой игре учитывай правила сервера.");
        AddLine("Race",3,"В кабине открой оверлей и настрой камеру стрелками. Enter сохраняет изменения, Esc отменяет.");
        try{profile=Preferences.Load(b.Root);}catch{profile=new Preferences();Info("Профиль не прочитан. Используются исходные настройки.");}
        SyncFields();T("Hint").Text=ImportHelp;
        Btn("Skip").Click+=(s,e)=>ToggleGuide();
        Btn("Scan").Click+=(s,e)=>{Scan();Update();};
        Btn("Reset").Click+=(s,e)=>{profile=new Preferences{Skip=profile.Skip};Info("");SyncFields();Persist();T("Hint").Text=ImportHelp;T("Hint").Foreground=Dim;};
        Btn("Import").Click+=(s,e)=>Pick();
        Btn("Measure").Click+=(s,e)=>{
            if(sample.Running)sample.Abort("Замер отменён");
            else if(Drawing && link.Alive){
                sample.Begin(Stopwatch.GetTimestamp(),(sessionLayout??layout).Output);
                try{link.Game.Refresh();SetForegroundWindow(link.Game.MainWindowHandle);}catch{sample.Abort("Игра закрылась");}
            }
            Update();
        };
        Check("Override").Click+=(s,e)=>{if(!sync){profile.Own=Check("Override").IsChecked==true;SyncFields();Persist();}};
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
            if(files.Length==1)ImportFile(files[0]);else Info("Перетащи один файл app.ini.");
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
        if(sample.Running)sample.Abort("Игра закрылась");
        if(link!=null){link.Dispose();link=null;}
        sessionLayout=null;Scan();
        actionError="";notice="";
    }
    void Update(){
        ShowBinding();
        bool running=link!=null;
        bool usable=running && link.Compatible;
        bool active=Active;
        if(!active && !commanding)sessionLayout=null;
        else if(sessionLayout==null && layout.Ready)sessionLayout=layout;
        var target=sessionLayout??layout;
        UpdateHeader(target);
        bool race=RacePage;
        bool waiting=launched && !running && DateTime.UtcNow-launchTime<TimeSpan.FromSeconds(25);
        bool changing=commanding;
        El<Border>("TestRow").Visibility=Show(page==4 && (active||sample.Results.Count>0));
        Btn("Measure").IsEnabled=Drawing || sample.Running;
        Btn("Measure").Content=sample.Running?"Отменить":"Замерить 30 с";
        T("SampleLabel").Text=sample.Label;
        T("SampleHint").Text=sample.Running?"FPS с генерацией запиши отдельно со счётчика NVIDIA.":Drawing?"Замер начнётся через 5 секунд после нажатия.":"Результаты доступны в отчёте до закрытия панели.";
        string label=Drawing?"Трипла включена":active?"Трипла подключена":usable?"Игра запущена":running?"Проверка игры":waiting?"Запуск Steam":"Игра закрыта";
        T("GameLabel").Text=label;
        El<System.Windows.Shapes.Ellipse>("Light").Fill=usable?Green:Pale;
        Btn("Skip").IsEnabled=!changing;
        El<StackPanel>("Steps").IsEnabled=!changing;
        El<StackPanel>("Page").IsEnabled=!changing;
        Btn("Back").Visibility=Show(page!=0);
        Btn("Back").Content=page==4?"Скопировать отчёт":"Назад";
        Btn("Back").IsEnabled=!changing;
        Btn("Quick").Visibility=Show(page==0 && (active || usable));
        Btn("Quick").Content=active?"Выключить триплу":"Включить триплу";
        Btn("Quick").IsEnabled=!changing && (active || CanStart);
        Btn("Next").Content=changing?notice:
            page==0?"Настроить камеру":page==1?"К запуску игры":active?"Выключить триплу":
            !running?waiting?"Запускаю…":"Запустить игру":page==2?"К трипле":"Включить триплу";
        Btn("Next").IsEnabled=!changing && (page<2 || active || (!running && !ambiguous && !waiting && installError.Length==0) ||
            (page==2 && usable) || (race && CanStart));
        string status=page==0?"Окно "+layout.Output:page==1?"Параметры камеры":!running?"Ожидание игры":"Проверяю игру…";
        string detail=page==0?"Дальше — импорт из iRacing или ручная настройка.":page==1?
            (profile.Own?"Высота, наклон и FOV общие для трёх видов.":"Сейчас угол обзора задаёт игра."):
            waiting?"Жду окно Wreckfest 2.":"Открой игру через Steam в оконном режиме.";
        bool warning=false;
        if(page>=2 && usable){
            status=page==2?"Игра найдена":"Можно включить уже в меню";
            detail=page==2?"Примени настройки графики и переходи к трипле.":"Окно игры займёт все три экрана.";
            UpdateAutoStatus(ref status,ref detail);
        }
        if(page==0 && CanStart)detail="Можно включить триплу прямо в меню игры.";
        if(page>=2 && !layout.Ready && !active){
            status=layout.Title;detail=layout.Info;warning=true;
        }
        if(page==0 && !layout.Ready){status="Можно продолжить настройку";detail="Для включения нужны три экрана Full HD, 2K или 4K.";}
        if(!running && !layout.Ready && page>=2 && !ambiguous){
            status="Выбор экранов";detail="Открой игру на центральном экране нужной тройки.";
        }
        if(active){
            status=Drawing?"Три вида · "+target.Output:link.State==8?"Трипла включена":"Подготовка трёх камер…";
            detail=Drawing?(link.Rate>0?String.Format("Сцена ≈ {0:0.0} FPS без сгенерированных кадров.",link.Rate):"Проверяю частоту кадров сцены…"):
                "Три вида появятся, когда игра загрузит камеру.";
            if(!layout.SameGroup(sessionLayout)){
                status="Расположение экранов изменилось";detail="Отключи триплу и запусти её снова для нового разрешения.";warning=true;
            }
            if(link.Error!=0 || link.State==9){warning=true;status="Ошибка рендера";detail="Выключи триплу и перезапусти игру. Попробуй без DLSS и генерации.";}
        }
        if(ambiguous){warning=true;status="Открыто несколько копий игры";detail="Оставь один процесс Wreckfest 2.";}
        if(running && !usable && link.Problem!=""){warning=true;status="Игра не готова";detail=link.Problem;}
        if(installError!=""){warning=true;status="Ошибка подготовки";detail=installError;}
        if(actionError!=""){warning=true;status="Проверь подключение";detail=actionError;}
        if(changing){warning=false;status=notice;detail="Дождись ответа игры.";}
        T("Status").Foreground=warning?Error:Drawing?Ok:Black;
        T("Status").Text=status;T("Detail").Text=detail;
    }
    async Task Poll(){
        if(polling||commanding||closed||installError!="")return;
        polling=true;
        try{
            if(link!=null&&!link.Alive){Release();retryConfigAt=0;}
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
            if(link!=null){link.Compatible=false;link.Loaded=false;link.Problem="Не удалось проверить игру. Повторяю подключение.";}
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
        }catch(Exception){actionError="Не удалось открыть Steam. Запусти Wreckfest 2 вручную.";}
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
        if(!start && sample.Running)sample.Abort("Трипла отключена");
        if(!session.Alive){Release();Update();return;}
        actionError="";commanding=true;
        notice=start?"Включаю триплу…":"Возвращаю окно…";Update();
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
                    actionError="Нет ответа от игры. Перед повторным включением перезапусти Wreckfest 2.";
                }
            }else{
                session.Loaded=true;
            }
            session.Sample();
        }catch(Exception){actionError="Проверь, что игра запущена и доступны файлы приложения.";}
        finally{
            commanding=false;
            if(link!=null){link.Checked=0;link.Loaded=false;}
            Update();
        }
        if(start && actionError=="" && Active){
            Go(4);profile.Skip=true;Persist();
        }
        await Poll();
    }
    void CopyReport(){
        var target=sessionLayout??layout;
        var text="Wreckfest 2 · Triple\r\n"+target.Title+" · "+target.Info+"\r\n"+
            String.Format("Высота {0} см, наклон {1}°, FOV {2}\r\n",Num(profile.Height),Num(profile.Pitch),profile.Own?Num(profile.Fov)+"°":"игровой")+
            T("Status").Text+" · "+T("Detail").Text;
        if(link!=null)text+=String.Format("\r\nСостояние {0}, код 0x{1:X8}, кадров сцены {2}",link.State,link.Error,link.Frames);
        if(Drawing)text+=String.Format(", текущий FOV {0:0.#}°",link.Lens);
        if(sample.Results.Count>0)text+="\r\nКадры сцены измерены до генерации.";
        foreach(var result in sample.Results)text+="\r\n"+result;
        text+="\r\nДопиши трассу, видеокарту, режим DLSS, генерацию и FPS вывода из счётчика NVIDIA для каждого замера.";
        try{Clipboard.SetText(text);Info("Отчёт скопирован. Добавь режим DLSS и FPS со счётчика NVIDIA.");T("Info").Foreground=Ok;}
        catch(Exception){Info("Не удалось скопировать отчёт. Повтори попытку.");}
    }
    void OnClosing(object sender,CancelEventArgs e){
        if(commanding){e.Cancel=true;return;}
        if(!Active || link==null || !link.Alive)return;
        e.Cancel=MessageBox.Show(host,"Трипла останется включённой до выхода из игры. Чтобы вернуть обычное окно сейчас, нажми «Нет» и выключи триплу в панели. Закрыть панель?",
            "Triple",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes;
    }
    void Start(){
        try{package.Prepare();}
        catch(Exception){installError="Не удалось подготовить компоненты в LocalAppData. Проверь доступ к папке и перезапусти приложение.";}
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
                if(!first){MessageBox.Show("Уже открыта панель триплы. Вернись к ней через Alt + Tab.","Triple");return;}
                string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WF2Triple","Universal");
                new Application();
                new Pilot(new Bundle(root)).Start();
            }
        }catch(Exception ex){MessageBox.Show("Не удалось открыть панель. "+ex.Message,"Triple",MessageBoxButton.OK,MessageBoxImage.Error);}
    }
#endif
}
