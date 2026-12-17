// Check the production resources, not the QA assembly. Never start Steam or the game.
using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows.Input;

static class SmokeTest {
    static object Instance(Type type,params object[] args){return Activator.CreateInstance(type,args);}
    static void Check(bool success,string msg){if(!success)throw new Exception(msg);}
    static void Press(Window window,string key){
        var b=(Button)window.FindName(key);
        Check(b.IsEnabled,key+" disabled");
        b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }
    static void Pump(Window win){
        win.UpdateLayout();
        win.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(()=>{}));
    }
    [STAThread] static int Main(string[] args){
        try{
            var qa=Path.GetFullPath(@"research\universal-qa");
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            var dir=Path.Combine(qa,"smoke-"+Guid.NewGuid().ToString("N").Substring(0,6));
            Directory.CreateDirectory(dir);
            var exe=Path.Combine(dir,"Тест триплы.exe");
            File.Copy(@"build\universal\Wreckfest2-Triple.exe",exe);
            Check(Directory.GetFiles(dir).Length==1,"unexpected adjacent files");
            var target=Assembly.LoadFile(exe);
            var bundle=target.GetType("Bundle",true);
            var pilot=target.GetType("Pilot",true);
            var folder=Path.Combine(dir,"Чистый профиль");
            var pack=Instance(bundle,folder);
            bundle.GetMethod("Prepare").Invoke(pack,null);
            var control=(string)bundle.GetProperty("Controller").GetValue(pack,null);
            foreach(string path in Directory.GetFiles(Path.GetDirectoryName(control))){
                var local=Path.Combine(@"build\universal",Path.GetFileName(path));
                if(path.EndsWith(".txt"))local=@"vendor\minhook\LICENSE.txt";
                Check(File.ReadAllBytes(path).SequenceEqual(File.ReadAllBytes(local)),"resource differs "+path);
            }
            Check(Directory.GetFiles(Path.GetDirectoryName(control)).Length==3,"missing files");
            Console.WriteLine("PASS production package in an empty folder, embedded files match and license present");
            if(args.Length>0){
                using(var p=Process.Start(new ProcessStartInfo(control,"check-build \""+args[0]+"\""){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true})){
                    var s=p.StandardOutput.ReadToEnd();
                    p.WaitForExit();Check(s.StartsWith("compatible ") && p.ExitCode==0,"build "+s);
                    Console.WriteLine("PASS installed game compatible");
                }
            }
            for(int i=0;i<2;i++){
                var test=Instance(pilot,pack);
                var w=(Window)pilot.GetField("host",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(test);
                w.ShowInTaskbar=false;w.ShowActivated=false;w.Opacity=0;
                w.Show();Pump(w);
                var next=(Button)w.FindName("Next");
                var skip=(Button)w.FindName("Skip");
                Check(next.Focusable && skip.Focusable && next.IsVisible,"keyboard navigation");
                FocusManager.SetFocusedElement(w,next);
                Check(FocusManager.GetFocusedElement(w)==next,"focus");
                if(i==0){
                    Check(((FrameworkElement)w.FindName("Screens")).IsVisible,"first launch");
                    Press(w,"Next");Pump(w);
                    Check(((FrameworkElement)w.FindName("Camera")).IsVisible,"camera tab");
                    Press(w,"Skip");Pump(w);
                }else{
                    Check(!((FrameworkElement)w.FindName("Steps")).IsVisible && ((FrameworkElement)w.FindName("Camera")).IsVisible,"skip persisted");
                    Press(w,"Skip");Pump(w);
                    Check(((FrameworkElement)w.FindName("Screens")).IsVisible,"guide reopened");
                    w.Width=680;w.Height=520;Pump(w);
                    Check(((FrameworkElement)w.FindName("Hero")).Height==118,"height adjustment");
                }
                w.Close();Pump(w);
            }
            app.Shutdown();
            Console.WriteLine("PASS WPF shell, focus, camera, skip, reopen, compact layout");
            return 0;
        }catch(Exception e){Console.WriteLine(e);return 1;}
    }
}
