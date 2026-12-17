using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace CodexKit {
public static class InitializationFlowTests {
    const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
    static readonly Type WindowType=typeof(MainWindow);
    static object Field(MainWindow window,string name){return WindowType.GetField(name,Private).GetValue(window);}
    static void Set(MainWindow window,string name,object value){WindowType.GetField(name,Private).SetValue(window,value);}
    static object Call(MainWindow window,string name,params object[] args){return WindowType.GetMethod(name,Private).Invoke(window,args);}
    static void Assert(bool value,string message){if(!value)throw new InvalidDataException(message);}
    static void Navigate(MainWindow window,string page){Call(window,"Navigate",page);}
    static void Click(Button button){button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
    static Button OverviewStart(MainWindow window){
        var content=(StackPanel)Field(window,"content");var hero=(StackPanel)((Border)content.Children[0]).Child;
        return hero.Children.OfType<Grid>().First().Children.OfType<Button>().First();
    }
    sealed class Scenario:IDisposable {
        internal readonly MainWindow Window;internal readonly Task Task;internal readonly string Root,Log;
        internal Process Worker;
        readonly SynchronizationContext prior;
        internal Scenario(int exitCode){
            prior=SynchronizationContext.Current;SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            Root=Path.Combine(Path.GetTempPath(),"CodexKit-init-ui-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Root);Log=Path.Combine(Root,"operation.log");
            Window=new MainWindow(true){WindowStartupLocation=WindowStartupLocation.Manual,Left=-20000,Top=-20000,Opacity=0,ShowInTaskbar=false};Window.Show();Window.OperationLogPath=id=>Log;
            Window.StartOperation=(op,id,drive,port,guard,options)=>{
                var info=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"cmd.exe"),"/d /c \"set /p codex_test_signal= & exit /b "+exitCode+"\""){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
                Worker=Process.Start(info);return Worker;
            };
            Set(Window,"wizard",2);Navigate(Window,"初始化");
            Task=(Task)Call(Window,"Run","initialize","初始化",false,null,null);
            Assert((bool)Field(Window,"busy")&&Worker!=null,"Simulated initialization did not start");
        }
        internal void Complete(string logText){File.WriteAllText(Log,logText,new UTF8Encoding(false));Worker.StandardInput.WriteLine("continue");Worker.StandardInput.Close();Wait();}
        internal void Wait(){
            var frame=new DispatcherFrame();var timeout=new DispatcherTimer{Interval=TimeSpan.FromSeconds(15)};timeout.Tick+=(s,e)=>{timeout.Stop();frame.Continue=false;};timeout.Start();
            Task.ContinueWith(t=>Dispatcher.CurrentDispatcher.BeginInvoke(new Action(()=>frame.Continue=false)),TaskScheduler.FromCurrentSynchronizationContext());
            if(!Task.IsCompleted)Dispatcher.PushFrame(frame);timeout.Stop();
            if(!Task.IsCompleted)throw new TimeoutException("Simulated initialization did not finish");
            Task.GetAwaiter().GetResult();
        }
        public void Dispose(){
            if(Worker!=null&&!Task.IsCompleted){try{Worker.StandardInput.WriteLine("continue");Worker.StandardInput.Close();Wait();}catch{if(!Worker.HasExited)Worker.Kill();}}
            Set(Window,"busy",false);Window.Close();SynchronizationContext.SetSynchronizationContext(prior);Directory.Delete(Root,true);
        }
    }
    public static void OverviewDuringInitialization(){
        using(var s=new Scenario(0)){
            Navigate(s.Window,"概览");Click(OverviewStart(s.Window));
            Assert((int)Field(s.Window,"wizard")==2,"Overview start reset the running initialization");
        }
    }
    public static void ReturnAfterInitialization(){
        using(var s=new Scenario(0)){
            Navigate(s.Window,"概览");s.Complete("模拟运行日志\r\n@@INIT_RESULT@@{\"state\":\"complete\",\"summary\":\"重建配置：完成\"}\r\n");
            Assert(Convert.ToString(Field(s.Window,"page"))=="初始化"&&(int)Field(s.Window,"wizard")==2,"Finished initialization did not return to its results page");
        }
    }
    static void PresentAndConfirm(MainWindow window,Window dialog,string expectedTitle,string expectedBody){
        Assert(!(bool)Field(window,"busy")&&Convert.ToString(Field(window,"page"))=="初始化"&&(int)Field(window,"wizard")==2,"Result dialog opened before the operation state or page was restored");
        Assert(dialog.Owner==window,"Result dialog lost its owner");
        Exception error=null;bool loaded=false;
        dialog.WindowStartupLocation=WindowStartupLocation.Manual;dialog.Left=-20000;dialog.Top=-20000;dialog.Opacity=0;
        dialog.Loaded+=(s,e)=>dialog.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(()=>{
            try{
                dialog.UpdateLayout();var panel=(Grid)((Border)dialog.Content).Child;
                var title=panel.Children.OfType<TextBlock>().First();var body=(TextBlock)panel.Children.OfType<ScrollViewer>().Single().Content;
                var buttons=Descendants<Button>(panel).ToArray();
                bool success=expectedTitle=="已完成初始化";
                var button=success?buttons.Single(b=>Equals(b.Content,"关闭")):buttons.Single();
                Assert(success?buttons.Length==2&&buttons.Any(b=>Equals(b.Content,"启动 Codex")):Equals(button.Content,"确认"),"Unexpected result actions");
                Assert(title.Text==expectedTitle&&dialog.Title==expectedTitle&&title.IsVisible&&title.ActualHeight>0,"Result dialog title was not visible");
                var ink=body.Foreground as SolidColorBrush;var background=((((Border)dialog.Content).Background is SolidColorBrush)?((Border)dialog.Content).Background:MorandiTheme.Dark) as SolidColorBrush;
                Assert(body.Text.Contains(expectedBody)&&body.IsVisible&&body.ActualHeight>0&&body.ActualWidth>0&&ink!=null&&ink.Color.A>0&&background!=null&&ink.Color!=background.Color,"Result details for "+expectedTitle+" were empty or hidden: expected="+expectedBody+", text="+body.Text+", visible="+body.IsVisible+", height="+body.ActualHeight);
                Assert(button.IsVisible&&(success?button.IsCancel:button.IsDefault),"Result dismiss button was unavailable");
                loaded=true;Click(button);
            }catch(Exception ex){error=ex;dialog.Close();}
        }));
        var accepted=dialog.ShowDialog();if(error!=null)throw error;
        Assert(loaded&&accepted==(expectedTitle!="已完成初始化")&&window.IsVisible,"Closing the result dialog did not keep the results window open");
    }
    static void Sidebar(MainWindow window,string page){
        var buttons=(List<Button>)Field(window,"navigation");Click(buttons.Single(b=>Convert.ToString(b.Content)==page));
        Assert(Convert.ToString(Field(window,"page"))==page,"Sidebar navigation failed: "+page);
    }
    static string Fixture(string state,string summary){
        var record=new Dictionary<string,object>{{"state",state},{"summary",summary}};
        return "模拟运行日志\r\n@@INIT_RESULT@@"+Core.Json.Serialize(record)+"\r\n";
    }
    static void VerifyOutcome(int exitCode,string finalPage,string logText,string expectedTitle,string expectedBody){
        using(var s=new Scenario(exitCode)){
            bool presented=false;
            s.Window.PresentInitializationDialog=dialog=>{presented=true;PresentAndConfirm(s.Window,dialog,expectedTitle,expectedBody);};
            foreach(var page in new[]{"概览","连接与修复","CLI 管理","备份与回滚","更新与下载","日志","初始化"}){
                Sidebar(s.Window,page);Assert((bool)Field(s.Window,"busy"),"Navigation ended the active operation");
                if(page=="初始化")Assert((int)Field(s.Window,"wizard")==2,"Navigation lost the running results page");
            }
            Sidebar(s.Window,finalPage);s.Complete(logText);
            Assert(presented&&!(bool)Field(s.Window,"busy"),"Result dialog was not presented after the operation finished");
            Assert(Convert.ToString(Field(s.Window,"page"))=="初始化"&&(int)Field(s.Window,"wizard")==2,"Result did not return to initialization");
            Assert(Convert.ToString(Field(s.Window,"lastLog"))==s.Log&&File.ReadAllText(s.Log,Encoding.UTF8)==logText,"Navigation or result dialog replaced the initialization log");
            foreach(var page in new[]{"概览","日志","初始化"})Sidebar(s.Window,page);
            var content=(StackPanel)Field(s.Window,"content");var panel=(StackPanel)((Border)content.Children[0]).Child;
            var reset=panel.Children.OfType<WrapPanel>().SelectMany(x=>x.Children.OfType<Button>()).Single(x=>Convert.ToString(x.Content)=="重新设置");Click(reset);
            Assert((int)Field(s.Window,"wizard")==0,"Initialization settings could not be reopened");
        }
    }
    static void VerifyReadingPosition(){
        using(var s=new Scenario(2)){
            var lines=String.Join("\r\n",Enumerable.Range(1,240).Select(i=>"日志 "+i+" "+new string('x',180)))+"\r\n";
            File.WriteAllText(s.Log,lines,new UTF8Encoding(false));Call(s.Window,"ReadLog");Sidebar(s.Window,"日志");Call(s.Window,"PumpLogLayout");
            var log=(TextBox)Field(s.Window,"log");log.ScrollToVerticalOffset(160);log.ScrollToHorizontalOffset(90);Call(s.Window,"PumpLogLayout");
            log.Select(80,12);log.ScrollToVerticalOffset(160);log.ScrollToHorizontalOffset(90);Call(s.Window,"PumpLogLayout");
            var viewport=Field(s.Window,"logViewport");var following=viewport.GetType().GetProperty("Following",Private);double top=log.VerticalOffset,left=log.HorizontalOffset;int start=log.SelectionStart,length=log.SelectionLength;
            Assert(!(bool)following.GetValue(viewport,null)&&top>0&&left>0,"Log fixture did not pause at a readable position");
            Sidebar(s.Window,"概览");s.Window.PresentInitializationDialog=dialog=>PresentAndConfirm(s.Window,dialog,"初始化部分完成","更新桌面版：未完成");
            s.Complete(lines+"@@INIT_RESULT@@"+Core.Json.Serialize(new Dictionary<string,object>{{"state","partial"},{"summary","更新桌面版：未完成"}})+"\r\n");
            Call(s.Window,"PumpLogLayout");
            Assert(!(bool)following.GetValue(viewport,null)&&Math.Abs(log.VerticalOffset-top)<2&&Math.Abs(log.HorizontalOffset-left)<2&&log.SelectionStart==start&&log.SelectionLength==length,"Result navigation changed the reader's log position or selection");
        }
    }
    static void VerifyAuthorizationCancellation(){
        var window=new MainWindow(true){WindowStartupLocation=WindowStartupLocation.Manual,Left=-20000,Top=-20000,Opacity=0,ShowInTaskbar=false};window.Show();
        var prior=SynchronizationContext.Current;SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try{
            var logPath=Path.Combine(Path.GetTempPath(),"CodexKit-cancel-"+Guid.NewGuid().ToString("N")+".log");window.OperationLogPath=id=>logPath;
            window.StartOperation=(op,id,drive,port,guard,options)=>{throw new System.ComponentModel.Win32Exception(1223);};
            bool presented=false;window.PresentInitializationDialog=dialog=>{presented=true;PresentAndConfirm(window,dialog,"已取消初始化","已取消管理员授权");};
            Set(window,"wizard",2);Navigate(window,"初始化");var task=(Task)Call(window,"Run","initialize","初始化",false,null,null);task.GetAwaiter().GetResult();
            Assert(presented&&!(bool)Field(window,"busy")&&!File.Exists(logPath),"Authorization cancellation was not reported safely");
        }finally{Set(window,"busy",false);window.Close();SynchronizationContext.SetSynchronizationContext(prior);}
    }
    static void VerifyCliDetectionFromStatus(){
        var window=new MainWindow(true){WindowStartupLocation=WindowStartupLocation.Manual,Left=-20000,Top=-20000,Opacity=0,ShowInTaskbar=false};window.Show();
        var root=Path.Combine(Path.GetTempPath(),"CodexKit-cli-status-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);var path=Path.Combine(root,"status.log");
        try{
            Set(window,"lastLog",path);Set(window,"logInputComplete",true);Navigate(window,"初始化");
            File.WriteAllText(path,"@@STATUS@@{\"runtimeMode\":\"OfficialStandalone\"}\r\n",new UTF8Encoding(false));Call(window,"ReadLog");
            var native=(RadioButton)Field(window,"cliNative");var standalone=(RadioButton)Field(window,"cliStandalone");
            Assert(standalone.IsChecked==true&&native.IsChecked!=true&&Convert.ToString(((Dictionary<string,object>)Call(window,"Options"))["cliMode"])=="auto","Status output did not select the existing standalone CLI");
            native.IsChecked=true;File.WriteAllText(path,"@@STATUS@@{\"runtimeMode\":\"DesktopNative\"}\r\n",new UTF8Encoding(false));Call(window,"ReadLog");
            File.WriteAllText(path,"@@STATUS@@{\"runtimeMode\":\"OfficialStandalone\"}\r\n",new UTF8Encoding(false));Call(window,"ReadLog");
            Assert(native.IsChecked==true&&Convert.ToString(((Dictionary<string,object>)Call(window,"Options"))["cliMode"])=="desktop-native","A late status result replaced the manual CLI choice");
            File.WriteAllText(path,"@@STATUS@@{\"runtimeMode\":\"Unknown\"}\r\n",new UTF8Encoding(false));Call(window,"ReadLog");Call(window,"ResetCliChoice");
            Assert(native.IsChecked!=true&&standalone.IsChecked!=true,"Unknown CLI mode selected a default");
            bool blocked=false;try{Call(window,"RequireCliChoice");}catch(TargetInvocationException ex){blocked=ex.InnerException is InvalidOperationException;}
            Assert(blocked,"Unknown CLI mode allowed initialization to proceed automatically");
        }finally{Set(window,"busy",false);window.Close();Directory.Delete(root,true);}
    }
    static void Pump(Task task) {
        var watch=Stopwatch.StartNew();
        while(!task.IsCompleted){
            if(watch.Elapsed.TotalSeconds>15)throw new TimeoutException("Preflight UI did not complete");
            var frame=new DispatcherFrame();Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>frame.Continue=false));Dispatcher.PushFrame(frame);Thread.Sleep(10);
        }
        task.GetAwaiter().GetResult();
    }
    static bool? AppCloseDialog(Window dialog,bool accept) {
        dialog.WindowStartupLocation=WindowStartupLocation.Manual;dialog.Left=-20000;dialog.Top=-20000;dialog.Opacity=0;
        Exception error=null;
        dialog.Loaded+=(s,e)=>dialog.Dispatcher.BeginInvoke(new Action(()=>{
            try {
                var panel=(Grid)((Border)dialog.Content).Child;var buttons=Descendants<Button>(panel).ToArray();
                var cancel=buttons.Single(b=>Convert.ToString(b.Content)=="取消");
                Assert(cancel.IsDefault&&cancel.IsCancel,"Application closure did not default to cancellation");
                Assert(Descendants<TextBlock>(panel).Any(t=>t.Text.Contains("请先保存工作")&&t.ActualHeight>0),"Application closure did not show the interruption warning");
                Click(accept?buttons.Single(b=>Convert.ToString(b.Content)=="关闭并继续"):cancel);
            }catch(Exception ex){error=ex;dialog.Close();}
        }));
        var result=dialog.ShowDialog();if(error!=null)throw error;return result;
    }
    internal static IEnumerable<T> Descendants<T>(DependencyObject root) where T:DependencyObject {
        foreach(var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>()){
            var match=child as T;if(match!=null)yield return match;
            foreach(var nested in Descendants<T>(child))yield return nested;
        }
    }
    static void VerifyWorkRulePreferences() {
        string subkey=@"Software\CodexInitKit\Tests\"+Guid.NewGuid().ToString("N");
        string path=@"HKEY_CURRENT_USER\"+subkey;
        var keys=new[]{"folderManagement","antiOverDefense","workJournal","commandLineFirst","memories","openSourceReference"};
        try {
            for(int pass=0;pass<3;pass++){
                var window=new MainWindow(true);
                try {
                    Call(window,"BindWorkRulePreferences",path);
                    var options=(Dictionary<string,object>)Call(window,"Options");
                    for(int i=0;i<keys.Length;i++){
                        bool expected=pass==0||(pass==1?i%2==0:i%2!=0);
                        Assert((bool)options[keys[i]]==expected,"Reopening lost "+keys[i]);
                        if(pass<2)((CheckBox)Field(window,keys[i])).IsChecked=pass==0?i%2==0:i%2!=0;
                    }
                }finally{window.Close();}
            }
        }finally{Microsoft.Win32.Registry.CurrentUser.DeleteSubKey(subkey,false);}
    }
    static void VerifyInitializationGroups() {
        var window=new MainWindow(true){Left=-20000,Top=-20000,Opacity=0,ShowInTaskbar=false};window.Show();
        var browserFixture=Path.Combine(Path.GetTempPath(),"InitKit-browser-options-"+Guid.NewGuid().ToString("N"));
        try {
            Set(window,"configurationTab",1);Navigate(window,"初始化");window.UpdateLayout();
            var content=(StackPanel)Field(window,"content");var features=(StackPanel)((Border)content.Children[0]).Child;
            var labels=Descendants<TextBlock>(features).Select(t=>t.Text).ToArray();
            Assert(!labels.Contains("记忆"),"Memory still occupies a separate card");
            foreach(var title in new[]{"工作习惯","开发习惯","修复与连接","组件更新"})Assert(labels.Contains(title),"Initialization feature category missing: "+title);
            var choices=Descendants<CheckBox>(features).ToArray();
            var workChoices=new[]{"文件夹管理功能","本机凭证管理","按需笔记与文档管理","启用 Codex 记忆","防止过度防御","优先使用命令行","开发时参考开源案例"};
            Assert(choices.Take(7).Select(c=>Convert.ToString(c.Content)).SequenceEqual(workChoices),"Work rule order or grouping changed");
            Assert(choices.Take(4).All(c=>c.Parent==choices[0].Parent)&&choices.Skip(4).Take(3).All(c=>c.Parent==choices[4].Parent)&&choices[0].Parent!=choices[4].Parent,"Work and development habits must use separate cards");
            Assert(choices.Take(7).All(c=>c.IsChecked==true),"New habit selections must default on");
            Assert(UiIcons.For("工作习惯")!=null&&UiIcons.For("开发习惯")!=null&&UiIcons.For("工作习惯")!=UiIcons.For("开发习惯"),"Habit icons must be distinct");
            Assert(choices.Length==16&&choices.Distinct().Count()==16&&choices.Skip(13).Cast<object>().SequenceEqual(new[]{Field(window,"subagents"),Field(window,"playwrightCli"),Field(window,"chromeDevToolsMcp")}),"Feature grouping duplicated, lost or misplaced a checkbox");
            var autoUpdate=(CheckBox)Field(window,"officialCliAutoUpdate");
            Assert(autoUpdate.IsChecked==true&&autoUpdate.Parent==((CheckBox)Field(window,"officialCliUpdate")).Parent,"Automatic updates must default on inside component updates");
            Assert(choices.All(choice=>choice.ToolTip is ToolTip)&&choices.Skip(14).All(choice=>choice.IsChecked==false),"Feature tooltips or browser-tool defaults are missing");
            Call(window,"ApplyOfficialCliAutoUpdateStatus",new Dictionary<string,object>{{"officialCliAutoUpdateEnabled",false},{"officialCliAutoUpdatePreference",false}});
            Assert(autoUpdate.IsChecked==false,"Saved opt-out was not inherited");
            Navigate(window,"CLI 管理");
            var toggle=Descendants<Button>(content).Single(b=>b.Name=="OfficialCliAutoUpdateToggle");
            Assert(Convert.ToString(toggle.Content)=="官方独立 CLI 自动更新：已停用"&&toggle.Background==MorandiTheme.Danger,"Disabled state label or color is wrong");
            toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            toggle=Descendants<Button>(content).Single(b=>b.Name=="OfficialCliAutoUpdateToggle");
            Assert(Convert.ToString(toggle.Content)=="官方独立 CLI 自动更新：已启用"&&toggle.Background==MorandiTheme.SuccessAction&&autoUpdate.IsChecked==true,"Enabled state did not update both controls");
            toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(autoUpdate.IsChecked==false,"Disabling from CLI management did not update the initialization choice");
            Navigate(window,"初始化");
            ((CheckBox)Field(window,"playwrightCli")).IsChecked=true;
            var journal=(CheckBox)Field(window,"workJournal");journal.IsChecked=false;Navigate(window,"概览");Navigate(window,"初始化");
            var options=(Dictionary<string,object>)Call(window,"Options");
            Assert(journal.IsChecked==false&&(bool)options["memories"]&&(bool)options["credentialManagement"]&&(bool)options["playwrightCli"]&&!(bool)options["chromeDevToolsMcp"],"Grouping or navigation reset feature choices");
            foreach(var width in new[]{1000.0,1120.0}){window.Width=width;window.UpdateLayout();Assert(choices.All(c=>c.ActualWidth>0&&c.ActualHeight>0),"Grouped feature control was hidden at supported window width");}
            var tools=new NativeBrowserTools(NativeDesktopTests.BrowserToolsFiles(browserFixture),new CodexKit.Native.NativeServices(),null);
            window.InspectBrowserTools=()=>tools;
            Navigate(window,"初始化");window.UpdateLayout();
            features=(StackPanel)((Border)content.Children[0]).Child;
            Assert(Descendants<TextBlock>(features).Count(text=>text.Text=="已安装")==2,"Installed states not shown");
            Assert(Descendants<Button>(features).Count(button=>Equals(button.Content,"卸载")&&button.IsEnabled)==2,"Missing installed tool removal controls");
            Assert(!Descendants<CheckBox>(features).Any(check=>Equals(check.Content,"Playwright CLI")||Equals(check.Content,"Chrome DevTools MCP")),"Installed options kept their checkboxes");
            options=(Dictionary<string,object>)Call(window,"Options");
            Assert((bool)options["playwrightCli"]&&!(bool)options["chromeDevToolsMcp"],"Only the previously enabled Playwright rules should update");
            tools.UninstallPlaywright();
            Navigate(window,"初始化");window.UpdateLayout();
            features=(StackPanel)((Border)content.Children[0]).Child;
            Assert(Descendants<CheckBox>(features).Any(check=>Equals(check.Content,"Playwright CLI")&&check.IsChecked==false)
                &&Descendants<Button>(features).Count(button=>Equals(button.Content,"卸载"))==1,"Removed tool checkbox was not restored");
        }finally{window.Close();if(Directory.Exists(browserFixture))Directory.Delete(browserFixture,true);}
    }
    static void VerifyPreflight(bool running,bool accept,bool fail) {
        var previous=SynchronizationContext.Current;SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var window=new MainWindow(true){Left=-20000,Top=-20000,Opacity=0,ShowInTaskbar=false};window.Show();
        var root=Path.Combine(Path.GetTempPath(),"CodexKit-preflight-ui-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        try {
            Assert(Convert.ToString(Call(window,"InitSummary")).Contains("原有权限、自定义配置、登录和用户资料保留"),"Confirmation did not explain preserved settings");
            var response=new TaskCompletionSource<Dictionary<string,object>>();int checks=0,dialogs=0,workers=0;
            window.InitializationPreflight=()=>{checks++;return response.Task;};
            window.PresentAppCloseDialog=dialog=>{Assert(window.IsEnabled&&!window.OwnedWindows.Cast<Window>().Any(w=>w.IsVisible&&w.Title=="正在准备初始化"),"Wait dialog obscured the close confirmation");dialogs++;return AppCloseDialog(dialog,accept);};
            window.OperationLogPath=id=>Path.Combine(root,"init.log");
            window.StartOperation=(op,id,drive,port,guard,options)=>{
                Assert(op=="initialize"&&(bool)options["allowCloseRunningApp"]==(running&&accept),"One-time close authorization was missing or persisted incorrectly");workers++;
                Assert(running&&accept?Core.Value(options,"closeApprovedProcesses","")=="123:639298120645079230":!options.ContainsKey("closeApprovedProcesses"),"Close approval did not name the detected process instance");
                return Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"cmd.exe"),"/d /c exit 0"){UseShellExecute=false,CreateNoWindow=true});
            };
            Set(window,"wizard",1);Navigate(window,"初始化");
            var task=(Task)Call(window,"BeginInitialization");Pump((Task)Call(window,"BeginInitialization"));
            Assert(checks==1&&workers==0,"Repeated clicks bypassed the pending preflight");
            var wait=window.OwnedWindows.Cast<Window>().Single(w=>w.Title=="正在准备初始化");
            wait.UpdateLayout();
            if(!running&&!fail)VerifyDialogEdges(wait);
            Assert(wait.IsVisible&&wait.IsEnabled&&!window.IsEnabled&&!Descendants<Button>(wait).Any(),"Pending preflight was dismissible or did not block the owner");
            Assert(Descendants<ActivityIndicator>(wait).Single().State=="running"&&Descendants<TextBlock>(wait).Any(x=>x.Text.Contains("检查完成后会自动继续")),"Wait note or indicator missing");
            wait.Close();Assert(wait.IsVisible,"User closed a pending preflight");Navigate(window,"概览");
            if(fail)response.SetException(new InvalidDataException("fixture permission read failure"));
            else response.SetResult(new Dictionary<string,object>{{"processes",running?new object[]{new Dictionary<string,object>{{"Id",123},{"Started","639298120645079230"}}}:new object[0]}});
            Pump(task);
            Assert(!wait.IsVisible&&window.IsEnabled,"Preflight left its owner blocked");
            bool started=!fail&&(!running||accept);
            Assert(workers==(started?1:0)&&dialogs==(!fail&&running?1:0),"Preflight cancellation or failure started initialization");
            Assert(!(bool)Field(window,"busy")&&Convert.ToString(Field(window,"page"))=="初始化"&&(int)Field(window,"wizard")== (started?2:1),"Preflight did not restore the correct initialization page");
            Assert(!((Dictionary<string,object>)Call(window,"Options")).ContainsKey("allowCloseRunningApp"),"Preflight kept closure consent");
        }finally{Set(window,"busy",false);window.Close();Directory.Delete(root,true);SynchronizationContext.SetSynchronizationContext(previous);}
    }
    static void VerifyDesktopUpdateDefersInitialization() {
        var previous=SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var window=new MainWindow(true){Left=-20000,Top=-20000,Opacity=0,ShowInTaskbar=false};
        var log=Path.Combine(Path.GetTempPath(),"CodexKit-upgrade-ui-"+Guid.NewGuid().ToString("N")+".log");
        window.Show();
        try {
            int notices=0,closePrompts=0,workers=0;
            window.InitializationPreflight=()=>Task.FromResult(new Dictionary<string,object>{
                {"desktopUpdatePending",true},
                {"processes",new object[]{new Dictionary<string,object>{{"Id",123},{"Started","639298120645079230"}}}}
            });
            window.PresentAppCloseDialog=dialog=>{closePrompts++;dialog.Close();return false;};
            window.OperationLogPath=id=>log;
            window.StartOperation=(op,id,drive,port,guard,options)=>{
                workers++;
                Assert(op=="initialize"&&!Convert.ToBoolean(options["allowCloseRunningApp"])&&Convert.ToBoolean(options["deferDesktopComponents"]),"Updating ChatGPT was marked for closure");
                File.WriteAllText(log,"@@INIT_RESULT@@{\"state\":\"partial\",\"summary\":\"基础配置已保存\",\"desktopUpdatePending\":true,\"steps\":[{\"stageId\":\"desktop\",\"state\":\"incomplete\"}]}\r\n");
                return Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"cmd.exe"),"/d /c exit /b 2"){UseShellExecute=false,CreateNoWindow=true});
            };
            window.PresentInitializationDialog=dialog=>{
                notices++;
                Assert(dialog.Title=="Codex 正在升级"&&dialog.Owner==window,"Upgrade notice was not owned by Init Kit");
                var panel=(Grid)((Border)dialog.Content).Child;
                var body=(TextBlock)panel.Children.OfType<ScrollViewer>().Single().Content;
                Assert(body.Text.Contains("左下角")&&body.Text.Contains("安装器里点「更新」")&&body.Text.Contains("完成后"),"Upgrade notice did not explain how to finish an update loop");
                Assert(Descendants<Button>(panel).Any(button=>Equals(button.Content,"更新桌面版原生CLI")),"Upgrade notice lost the official installer");
                dialog.Close();
            };
            Set(window,"wizard",1);Navigate(window,"初始化");
            Pump((Task)Call(window,"BeginInitialization"));
            Assert(notices==1&&closePrompts==0&&workers==1,"Pending upgrade stopped independent configuration or requested app closure");
            Assert((int)Field(window,"wizard")==2&&!(bool)Field(window,"busy"),"The results page was not retained");
            Navigate(window,"CLI 管理");
            var installer=Descendants<Button>(window).Single(button=>Equals(button.Content,"更新桌面版原生CLI"));
            window.PresentInitializationDialog=dialog=>{
                Assert(dialog.Title=="更新 ChatGPT 桌面版"&&Descendants<Button>((DependencyObject)dialog.Content).Any(button=>Equals(button.Content,"重新检查")&&!button.IsEnabled),"Installer must open with a disabled version check until starting");
                dialog.Close();
            };
            Click(installer);
        } finally {window.Close();SynchronizationContext.SetSynchronizationContext(previous);File.Delete(log);}
    }
    static void VerifyUnavailableDesktopNotice(){
        using(var s=new Scenario(2)){
            int notices=0;
            s.Window.PresentInitializationDialog=dialog=>{
                notices++;
                var panel=(DependencyObject)dialog.Content;
                Assert(dialog.Title=="桌面组件暂不可用"&&Descendants<TextBlock>(panel).Any(t=>t.Text.Contains("左下角")&&t.Text.Contains("下载箭头")&&t.Text.Contains("重试")),"Missing desktop update guidance without an active update");
                Assert(!Descendants<Button>(panel).Any(b=>Equals(b.Content,"启动 Codex")),"Unavailable desktop offered a launch");
                dialog.Close();
            };
            var result=new{state="partial",summary="桌面组件暂不可用",desktopUpdatePending=false,desktopComponentsDeferred=true,steps=new[]{new{stageId="cli",state="incomplete",message="已保留现有设置"}}};
            s.Complete("@@INIT_RESULT@@"+Core.Json.Serialize(result)+"\r\n");
            Assert(notices==1&&Descendants<TextBlock>(s.Window).Any(t=>t.Text.Contains("左下角")),"Missing persistent result-page guidance");
        }
    }
    static void VerifyLastDesktopUpdateReplacesLaunch(){
        using(var s=new Scenario(2)){
            int dialogs=0,launches=0;
            s.Window.LaunchCodexDesktop=()=>launches++;
            s.Window.PresentInitializationDialog=dialog=>{
                dialogs++;
                Assert(dialog.Title=="更新 ChatGPT 桌面版"&&!Descendants<Button>((DependencyObject)dialog.Content).Any(b=>Equals(b.Content,"启动 Codex")),"Desktop update must replace the normal launch prompt");
                var confirmed=new OfficialDesktopInstaller.Result(true,"ChatGPT 已更新 · 26.1.0.0 → 26.2.0.0");
                ((Task)Call(s.Window,"FinishInitializationDesktopUpdate",confirmed,System.Threading.CancellationToken.None)).GetAwaiter().GetResult();
                var panel=(Grid)((Border)dialog.Content).Child;
                var buttons=Descendants<Button>(panel).ToArray();
                var check=buttons.Single(b=>Equals(b.Content,"重新检查"));
                var browser=buttons.Single(b=>Equals(b.Content,"用浏览器下载"));
                var close=buttons.Single(b=>Equals(b.Content,"关闭"));
                Call(s.Window,"ShowOfficialDesktopInstallerCompletion",dialog,check,browser,close,true);
                var heading=panel.Children.OfType<TextBlock>().Single();
                Assert(dialog.Title=="初始化与更新已完成"&&heading.Text==dialog.Title&&check.Visibility==Visibility.Collapsed
                    &&browser.Visibility==Visibility.Collapsed&&close.Visibility==Visibility.Visible&&close.IsDefault,"Successful update retained a running title or retry controls: "+dialog.Title+" / "+heading.Text);
                Set(s.Window,"initializationState","partial");
                Call(s.Window,"ShowOfficialDesktopInstallerCompletion",dialog,check,browser,close,true);
                Assert(dialog.Title=="桌面版已更新，部分项目待处理","Partial initialization showed a complete title");
                Set(s.Window,"initializationState","complete");
                dialog.Close();
            };
            var stages=((InitializationProgress)Field(s.Window,"initializationProgress")).Stages;
            var steps=stages.Select(stage=>new{stageId=stage.Id,state=stage.Id=="desktop"?"incomplete":"complete"}).ToArray();
            s.Complete("@@INIT_RESULT@@"+Core.Json.Serialize(new{state="partial",summary="发现新版",desktopInstallerVersion="26.1.0.0",steps=steps})+"\r\n");
            Assert(dialogs==1&&launches==0&&stages.Single(x=>x.Id=="desktop").State=="complete","Verified desktop update did not finish its stage or launched ChatGPT again");
        }
        using(var s=new Scenario(2)){
            s.Window.PresentInitializationDialog=dialog=>dialog.Close();
            s.Complete("@@INIT_RESULT@@{\"state\":\"partial\",\"summary\":\"配置已保存\",\"desktopInstallerVersion\":\"26.1.0.0\",\"steps\":[{\"stageId\":\"base\",\"state\":\"complete\"},{\"stageId\":\"desktop\",\"state\":\"incomplete\"}]}\r\n");
            var stages=((InitializationProgress)Field(s.Window,"initializationProgress")).Stages;
            Assert(stages.Single(x=>x.Id=="base").State=="complete"&&stages.Single(x=>x.Id=="desktop").State=="incomplete","Closing the installer changed completed configuration or reported success");
        }
    }
    static void VerifyDialogEdges(Window dialog){
        var card=(FrameworkElement)dialog.Content;
        int width=(int)Math.Ceiling(dialog.ActualWidth),height=(int)Math.Ceiling(dialog.ActualHeight);
        var image=new System.Windows.Media.Imaging.RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
        image.Render(dialog);
        var pixels=new byte[width*height*4];image.CopyPixels(pixels,width*4,0);
        Func<int,int,byte> alpha=(x,y)=>pixels[(y*width+x)*4+3];
        Assert(dialog.AllowsTransparency&&alpha(0,0)==0&&alpha(width-1,0)==0&&alpha(0,height-1)==0&&alpha(width-1,height-1)==0,"Dialog corners were opaque");
        var bottom=card.TranslatePoint(new Point(card.ActualWidth/2,card.ActualHeight),dialog);
        var near=alpha((int)bottom.X,(int)bottom.Y+2);
        Assert(near>alpha((int)bottom.X,(int)bottom.Y+12)&&near<255,"Dialog shadow was missing or solid");
    }
    static void VerifyCliSelectionIsInitializationOnly(){
        var window=new MainWindow(true);
        try{
            foreach(var mode in new[]{"DesktopNative","OfficialStandalone","Unknown"}){
                Set(window,"status",new Dictionary<string,object>{{"runtimeMode",mode}});
                foreach(var page in new[]{"概览","CLI 管理"}){
                    Navigate(window,page);
                    var buttons=Descendants<Button>((StackPanel)Field(window,"content"));
                    Assert(!buttons.Any(button=>(Convert.ToString(button.Content)??"").Contains("切换")),"Standalone CLI switch still appears on "+page);
                }
            }
            Set(window,"configurationTab",1);Navigate(window,"初始化");
            var choices=Descendants<RadioButton>((StackPanel)Field(window,"content"));
            Assert(choices.Contains((RadioButton)Field(window,"cliNative"))&&choices.Contains((RadioButton)Field(window,"cliStandalone")),"Initialization lost a CLI choice");
            Set(window,"incompleteInitializationStages",new[]{"cli"});
            Assert((bool)Call(window,"RequiresFullInitializationRetry"),"CLI retry skipped full initialization");
            Set(window,"incompleteInitializationStages",new[]{"browser"});
            Assert(!(bool)Call(window,"RequiresFullInitializationRetry"),"Browser retry unnecessarily required full initialization");
        }finally{window.Close();}
    }
    static void VerifyInitializationDesignPreview(){
        var registryPath=@"Software\CodexInitKit-Test-"+Guid.NewGuid().ToString("N");
        var preferences=@"HKEY_CURRENT_USER\"+registryPath;
        MainWindow window=null;
        try{
            window=new MainWindow(true,true,preferences);
            var folder=(CheckBox)Field(window,"folderManagement");
            var credentials=(CheckBox)Field(window,"credentialManagement");
            var drive=(ComboBox)Field(window,"drive");
            var next=(Button)Field(window,"featuresContinue");
            Assert(folder.IsChecked==true&&credentials.IsEnabled&&credentials.IsChecked==true&&drive.SelectedItem==null,"Preview initial settings");
            folder.IsChecked=false;
            Assert(!credentials.IsEnabled&&credentials.IsChecked==false&&Equals(next.Content,"下一步：模型设置"),"Hiding the workspace did not disable credentials");
            Assert(Equals(((Button)Field(window,"modelTab")).Content,"3  模型设置")&&Equals(Field(window,"configurationTab"),1),"Removing workspace changed the current step");
            folder.IsChecked=true;
            Assert(credentials.IsEnabled&&credentials.IsChecked==true&&Equals(next.Content,"下一步：工作区与目录"),"Restoring workspace did not restore credentials and next step");
            credentials.IsChecked=false;
            credentials.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Click(next);
            Assert(Equals(Field(window,"configurationTab"),3)&&!((Button)Field(window,"workspaceContinue")).IsEnabled,"Missing drive did not block advancement");
            drive.SelectedIndex=0;
            var chosen=Convert.ToString(drive.SelectedItem);
            var workspaceNext=(Button)Field(window,"workspaceContinue");
            var hint=(TextBlock)Field(window,"workspaceDriveHint");
            Assert(chosen.Length>0&&workspaceNext.IsEnabled&&hint.Text.Contains(chosen+@":\Codex"),"Confirmed drive did not enable the next step");
            Click(workspaceNext);
            Assert(Equals(Field(window,"configurationTab"),2),"Workspace did not lead to model settings");
            folder.IsChecked=false;window.Close();
            window=new MainWindow(true,true,preferences);
            folder=(CheckBox)Field(window,"folderManagement");credentials=(CheckBox)Field(window,"credentialManagement");
            Assert(folder.IsChecked==false&&!credentials.IsEnabled&&Convert.ToString(((ComboBox)Field(window,"drive")).SelectedItem)==chosen,"Preview preferences did not survive reopening");
            folder.IsChecked=true;
            Assert(credentials.IsEnabled&&credentials.IsChecked==false,"Enabling folder management forgot the saved independent credential choice");
        }finally{
            if(window!=null)window.Close();
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(registryPath,false);
        }
    }
    sealed class PressableButton:Button {
        internal void Press(bool value){IsPressed=value;}
    }
    static void VerifyButtonShadows(){
        var window=new MainWindow(true){Opacity=0,ShowInTaskbar=false,Left=-20000,Top=-20000};
        var test=new PressableButton{Style=(Style)window.Resources["KitButton"]};Motion.Button(test,true);
        var panel=new StackPanel();panel.Children.Add(test);
        var nav=new Button{Style=(Style)window.Resources["KitNavigation"]};Motion.Button(nav,true);panel.Children.Add(nav);
        var choice=new RadioButton{Style=(Style)window.Resources["KitCliChoice"]};Motion.Button(choice,true);panel.Children.Add(choice);
        window.Content=panel;
        try{
            window.Show();window.UpdateLayout();
            foreach(var control in panel.Children.OfType<System.Windows.Controls.Primitives.ButtonBase>()){
                var layer=(Border)control.Template.FindName("ShadowLayer",control);
                Assert(layer.Effect!=null&&layer.Effect==Motion.GetButtonShadow(control)&&layer.Child==null&&control.Effect==null,"Shadow must sit beneath the control content");
            }
            var shadow=Motion.GetButtonShadow(test);double rest=shadow.ShadowDepth;
            test.Press(true);Assert(shadow.ShadowDepth<rest&&!shadow.HasAnimatedProperties&&Motion.GetButtonShadow(nav).ShadowDepth==rest,"Static pressed shadow affected another button");
            test.Press(false);Assert(shadow.ShadowDepth==rest,"Released shadow did not recover");
            test.IsEnabled=false;Assert(shadow.Opacity==0,"Disabled button kept its shadow");
        }finally{window.Close();}
    }
    static void VerifyAnimatedCancel(){
        var window=new MainWindow(true);
        try{
            Set(window,"preview",false);
            var dialog=(Window)Call(window,"CreateActionDialog","确认操作","测试取消",true);
            dialog.WindowStartupLocation=WindowStartupLocation.Manual;dialog.Left=-20000;dialog.Top=-20000;
            dialog.ContentRendered+=(s,e)=>{
                var cancel=Descendants<Button>(dialog).Single(button=>button.IsCancel);
                typeof(Button).GetMethod("OnClick",Private).Invoke(cancel,null);
            };
            Assert(dialog.ShowDialog()==false,"Cancel did not dismiss the confirmation");
            Pump(Task.Delay(350));
        }finally{window.Close();}
    }
    static void VerifyLaunchRetry(){
        using(var scenario=new Scenario(0)){
            int attempts=0,foregroundRequests=0;
            scenario.Window.BringInitializationWindowForward=()=>foregroundRequests++;
            scenario.Window.LaunchCodexDesktop=()=>{if(++attempts==1)throw new InvalidOperationException("启动测试");};
            scenario.Window.PresentInitializationDialog=dialog=>{
                Exception failure=null;
                dialog.Loaded+=(s,e)=>dialog.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(()=>{
                    try{
                        var launch=Descendants<Button>(dialog).Single(b=>Equals(b.Content,"启动 Codex"));
                        Click(launch);
                        Assert(dialog.IsVisible&&launch.IsEnabled&&Descendants<TextBlock>(dialog).Any(t=>t.Text.Contains("可以重试")),"Launch failure did not permit retry");
                        Click(launch);
                    }catch(Exception ex){failure=ex;dialog.Close();}
                }));
                var result=dialog.ShowDialog();if(failure!=null)throw failure;
                Assert(result==true,"Successful launch did not dismiss the dialog");
            };
            scenario.Complete(Fixture("complete","初始化完成"));
            Assert(attempts==2&&foregroundRequests==1,"Successful launch brought Init Kit back to the foreground");
        }
    }
    static void VerifyWorkspaceDriveInheritance(){
        string home=Path.Combine(Path.GetTempPath(),"InitKit-workspace-drive-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(home);
        try {
            var available=new[]{"C","D","E"};
            Assert(MainWindow.SavedWorkspaceDrive(home,available)==null,"A fresh setup inferred a workspace disk.");
            var config=Path.Combine(home,"config.toml");
            File.WriteAllText(config,"[desktop]\nprojectlessWorkspaceRoot = 'E:\\Codex\\Conversations'\n");
            Assert(MainWindow.SavedWorkspaceDrive(home,available)=="E","The saved workspace disk was ignored.");
            Assert(MainWindow.SavedWorkspaceDrive(home,new[]{"C","D"})==null,"An unavailable workspace disk was selected.");
            File.WriteAllText(config,"[desktop]\nprojectlessWorkspaceRoot = 'D:\\Custom\\Conversations'\n");
            Assert(MainWindow.SavedWorkspaceDrive(home,available)==null,"A custom path was treated as the standard workspace.");
        }finally{Directory.Delete(home,true);}
    }
    public static void Run(){
        VerifyWorkspaceDriveInheritance();
        OverviewDuringInitialization();ReturnAfterInitialization();
        VerifyOutcome(0,"概览",Fixture("complete","重建配置：完成"),"已完成初始化","现在可以打开 Codex");
        VerifyLaunchRetry();VerifyAnimatedCancel();
        VerifyOutcome(2,"连接与修复",Fixture("partial","更新桌面版：未完成"),"初始化部分完成","更新桌面版：未完成");
        VerifyOutcome(2,"更新与下载","模拟运行日志\r\n","初始化部分完成","请查看下方日志");
        VerifyOutcome(1,"CLI 管理",Fixture("failed","重建配置：未完成"),"初始化未完成","重建配置：未完成");
        VerifyOutcome(1,"日志","模拟运行日志\r\n","初始化未完成","请查看下方日志");
        VerifyReadingPosition();VerifyAuthorizationCancellation();VerifyCliDetectionFromStatus();
        VerifyPreflight(false,false,false);VerifyPreflight(true,false,false);VerifyPreflight(true,true,false);VerifyPreflight(true,false,true);VerifyDesktopUpdateDefersInitialization();VerifyUnavailableDesktopNotice();VerifyLastDesktopUpdateReplacesLaunch();
        VerifyInitializationGroups();VerifyWorkRulePreferences();VerifyCliSelectionIsInitializationOnly();VerifyInitializationDesignPreview();VerifyButtonShadows();
    }
}
}
