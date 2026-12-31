using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Media.Imaging;
using Ellipse = System.Windows.Shapes.Ellipse;
using System.Windows.Media.Effects;
using System.Windows.Media.Animation;

namespace CodexKit {
public partial class MainWindow : Window {
    static readonly Brush BackgroundBrush=B("#10141E"), PanelBrush=MorandiTheme.Panel, TextBrush=B("#EDF2FC"), MutedBrush=B("#A4B0C5"), Accent=MorandiTheme.Accent;
    readonly StackPanel content=new StackPanel();
    readonly TextBlock heading=new TextBlock(), subtitle=new TextBlock(), banner=new TextBlock();
    readonly TextBlock updateStatus=new TextBlock();
    Button updateNotice;
    readonly TextBox log=new TextBox();
    readonly LogViewport logViewport;
    ListBox rollbackList;
    Button rollbackButton,rollbackFolderButton,rollbackDeleteButton;
    string selectedRollbackId="";
    readonly ProgressBar progress=new ProgressBar();
    readonly List<Button> navigation=new List<Button>();
    readonly ComboBox drive=new ComboBox();
    readonly TextBlock workspaceDriveHint=new TextBlock();
    readonly TextBox port=new TextBox();
    readonly ComboBox proxyPortPreset=new ComboBox();
    readonly TextBlock proxyPortNotice=new TextBlock();
    string customProxyPort="";
    readonly TextBox proxyHost=new TextBox();
    readonly CheckBox coverThreads=new CheckBox();
    string threadScope,threadPreview;
    readonly CheckBox guard=new CheckBox();
    readonly CheckBox remoteRelay=new CheckBox(),proxyEnabled=new CheckBox(),folderManagement=new CheckBox(),subagents=new CheckBox(),cuaRepair=new CheckBox();
    readonly CheckBox browserRepair=new CheckBox(),officialCliUpdate=new CheckBox(),officialCliAutoUpdate=new CheckBox(),desktopUpdate=new CheckBox();
    readonly CheckBox antiOverDefense=new CheckBox(),workJournal=new CheckBox(),commandLineFirst=new CheckBox(),openSourceReference=new CheckBox(),memories=new CheckBox(),githubMirrors=new CheckBox();
    readonly RadioButton cliNative=new RadioButton(),cliStandalone=new RadioButton();
    readonly TextBlock cliDetectionHint=new TextBlock();
    readonly TextBox githubCustomMirror=new TextBox(),githubLogView=new TextBox();
    string githubLogText="",networkSettingsError="",modelSettingsError="";
    Dictionary<string,object> browserReport;
    string initializationSummary="";
    Dictionary<string,object> lastInitializationOptions,pendingInitializationRetry;
    string[] incompleteInitializationStages=new string[0];
    string initializationCloseImpact="";bool deferInitializationClose;
    int lastInitializationPort;string lastInitializationDrive;bool lastInitializationGuard;
    readonly ComboBox parentModel=new ComboBox(),childModel=new ComboBox();
    readonly ComboBox parentEffort=new ComboBox(),childEffort=new ComboBox();
    readonly TextBlock modelCheck=new TextBlock();
    readonly TextBox maxConcurrentSubagentsInput=new TextBox();
    readonly TextBlock maxConcurrentSubagentsError=new TextBlock();
    long lastMaxConcurrentSubagents=Native.NativeOptions.DefaultMaxConcurrentSubagents;
    ModelCatalog modelCatalog;
    Dictionary<string,object> status, update,diagnosisContext;
    string diagnosticAdvice="";
    string compatibilityAdvice="", compatibilityProjectPath="";
    string desktopCoreAdvice="";
    string page="概览", lastLog="", operationTitle="", activeOperation="";
    string rawLogText="", rawDiagnosticText="", chineseLogText="";
    readonly Dictionary<string,string> localizedLines=new Dictionary<string,string>(StringComparer.Ordinal);
    bool showRawLog;
    bool logInputComplete;
    int parsedLogLength,parsedLineCount;
    long lastLogSize=-1;
    bool busy, preview, checkingUpdate, cliChoiceManual, applyingCliDetection, cliDetectionComplete;
    string detectedCliMode="";
    int wizard;
    internal Func<string,string,string,int,bool,Dictionary<string,object>,Process> StartOperation=Core.StartWorker;
    internal Func<string,Task<int>> StartOverviewRead=path=>Task.Run(()=>{
        using(var writer=new StreamWriter(path,false,new UTF8Encoding(false))){
            writer.AutoFlush=true;
            return NativeDesktopWorker.Run("status",Environment.SystemDirectory.Substring(0,1),0,false,null,writer.WriteLine,false);
        }
    });
    internal Func<string,string> OperationLogPath=id=>Path.Combine(Core.Logs,id+".log");
    internal Action<Window> PresentInitializationDialog;
    internal Action LaunchCodexDesktop=Native.WindowsNativeDesktop.Activate;
    internal Action BringInitializationWindowForward;
    internal Func<Task<Dictionary<string,object>>> InitializationPreflight;
    internal Func<Window,bool?> PresentAppCloseDialog;
    public void VerifyPages() {
        if(proxyEnabled.IsChecked!=true||folderManagement.IsChecked!=true||subagents.IsChecked==true||guard.IsChecked!=true||cuaRepair.IsChecked!=true||browserRepair.IsChecked!=true||officialCliUpdate.IsChecked!=true||desktopUpdate.IsChecked!=true||Port()!=10808)throw new InvalidOperationException("Default setup options changed");
        if(proxyHost.Text.Length!=0||ProxyHost()!=Core.DefaultProxyHost)throw new InvalidOperationException("Default proxy host changed");
        proxyHost.Text="192.168.1.20";var settings=Options();if(Convert.ToString(settings["proxyHost"])!="192.168.1.20")throw new InvalidOperationException("Custom proxy host was not preserved");
        proxyHost.Text="not-an-ip";var rejected=false;try{Options();}catch{rejected=true;}if(!rejected)throw new InvalidOperationException("Unsafe proxy host accepted");
        proxyEnabled.IsChecked=false;port.Text="invalid";proxyHost.Text="not-an-ip";settings=Options();if(Port()!=0||port.IsEnabled||proxyHost.IsEnabled||Convert.ToString(settings["proxyHost"])!="")throw new InvalidOperationException("Disabled proxy did not ignore its fields");proxyEnabled.IsChecked=true;port.Text="10808";proxyHost.Text="";
        if(coverThreads.IsChecked!=false||Options().ContainsKey(Native.ThreadModelBackup.Option))throw new InvalidDataException("对话覆盖必须默认关闭");
        coverThreads.IsChecked=true;threadScope="test";threadPreview="示例范围";
        if(!Options().ContainsKey(Native.ThreadModelBackup.Option)||!InitSummary().Contains("示例范围"))throw new InvalidDataException("对话覆盖未加入确认");
        coverThreads.IsChecked=false;
        if(threadScope!=null||Options().ContainsKey(Native.ThreadModelBackup.Option))throw new InvalidDataException("取消覆盖未清除账号范围");
        var defaults=Options();if(Convert.ToString(defaults["parentModel"])!="gpt-6.2-sol"||Convert.ToString(defaults["parentEffort"])!="medium"||!parentModel.IsEnabled||!parentEffort.IsEnabled||childModel.IsEnabled||childEffort.IsEnabled)throw new InvalidOperationException("Default parent model must be directly editable while subagents stay disabled");
        if(!parentModel.IsEnabled||!parentEffort.IsEnabled||childModel.IsEnabled||childEffort.IsEnabled)throw new InvalidOperationException("Disabled subagents allowed child selection");
        subagents.IsChecked=true;if(!childModel.IsEnabled||childEffort.IsEnabled||!AutoAssign)throw new InvalidOperationException("Default automatic assignment unavailable");parentModel.SelectedItem="gpt-6-astra";childModel.SelectedItem="gpt-6-luna";parentEffort.SelectedItem="ultra";childEffort.SelectedItem="high";settings=Options();if(Convert.ToString(settings["parentModel"])!="gpt-6-astra"||Convert.ToString(settings["childModel"])!="gpt-6-luna"||Convert.ToString(settings["parentEffort"])!="ultra"||Convert.ToString(settings["childEffort"])!="high"||parentModel.IsEditable||childModel.IsEditable||!InitSummary().Contains("GPT 6 Luna / 高（High）"))throw new InvalidOperationException("Preset model selection failed");
        var presetModels=modelCatalog.ModelIds;
        if(!parentModel.Items.Cast<string>().SequenceEqual(presetModels)||!childModel.Items.Cast<string>().SequenceEqual(new[]{AutoAssignLabel}.Concat(presetModels))||childEffort.Items.Contains("ultra"))throw new InvalidOperationException("Preset dropdown choices were lost");
        childModel.SelectedItem="gpt-5.6-luna";if(!childEffort.Items.Cast<string>().SequenceEqual(new[]{"low","medium","high","xhigh","max"}))throw new InvalidOperationException("Effort choices did not follow model selection");
        childEffort.ItemsSource=new[]{"ultra"};childEffort.SelectedItem="ultra";rejected=false;try{Options();}catch{rejected=true;}if(!rejected)throw new InvalidOperationException("Unsupported UI effort accepted");RefreshEfforts(childEffort,"gpt-5.6-luna","high");
        parentModel.SelectedItem=null;parentModel.Text="vendor/custom";rejected=false;try{Options();}catch{rejected=true;}if(!rejected)throw new InvalidOperationException("Unlisted model accepted");parentModel.SelectedItem="gpt-6.1-sol";
        folderManagement.IsChecked=false;subagents.IsChecked=false;cuaRepair.IsChecked=false;guard.IsChecked=false;settings=Options();if((bool)settings["folderManagement"]||(bool)settings["subagents"]||(bool)settings["cuaRepair"]||childModel.IsEnabled||childEffort.IsEnabled||!parentModel.IsEnabled||!parentEffort.IsEnabled||Convert.ToString(settings["childEffort"])!="high")throw new InvalidOperationException("Optional setup switches failed");
        subagents.IsChecked=true;if(!childModel.IsEnabled||!childEffort.IsEnabled||Convert.ToString(childModel.SelectedItem)!="gpt-5.6-luna")throw new InvalidOperationException("Re-enabling subagents lost custom selection");
        parentModel.SelectedItem=Core.DefaultParentModel;childModel.SelectedItem="gpt-6.1-sol";parentEffort.SelectedItem=Core.DefaultParentEffort;childEffort.SelectedItem="medium";folderManagement.IsChecked=true;subagents.IsChecked=false;cuaRepair.IsChecked=true;guard.IsChecked=true;proxyHost.Text="";
        var completionDialog=CreateInitializationCompletedDialog();var completionRoot=completionDialog.Content as Border;var completionPanel=completionRoot==null?null:completionRoot.Child as Grid;if((IsVisible&&completionDialog.Owner!=this)||completionDialog.Title!="已完成初始化"||completionPanel==null||!InitializationFlowTests.Descendants<Button>(completionPanel).Select(b=>Convert.ToString(b.Content)).SequenceEqual(new[]{"启动 Codex","关闭"})||!InitializationFlowTests.Descendants<TextBlock>(completionPanel).Any(x=>x.Text=="已完成初始化"))throw new InvalidOperationException("Initialization completion actions are missing");
        status=new Dictionary<string,object>{{"runtimeMode","DesktopNative"},{"runtimeModeDetail","桌面应用自带 CLI"},{"currentCliPath",""},{"protectionInstalled",false}};Navigate("概览");UpdateLayout();VerifyRuntimeDisplay("DesktopNative","由桌面应用自动选择");status["runtimeMode"]="OfficialStandalone";status["runtimeModeDetail"]="官方独立 CLI";status["currentCliPath"]="C:\\Users\\Test\\.codex\\bin\\codex.exe";Navigate("概览");UpdateLayout();VerifyRuntimeDisplay("OfficialStandalone","C:\\Users\\Test\\.codex\\bin\\codex.exe");status["runtimeMode"]="Unknown";Navigate("概览");UpdateLayout();VerifyRuntimeDisplay("Unknown","C:\\Users\\Test\\.codex\\bin\\codex.exe");status=null;
        var newDefaults=Options();foreach(var key in new[]{"browserRepair","officialCliUpdate","desktopUpdate","antiOverDefense","workJournal","commandLineFirst"})if(!(bool)newDefaults[key])throw new InvalidOperationException("New default disabled: "+key);
        antiOverDefense.IsChecked=false;if((bool)Options()["antiOverDefense"]||!InitSummary().Contains("防止过度防御：跳过"))throw new InvalidOperationException("Anti-over-defense selection or confirmation was not preserved");antiOverDefense.IsChecked=true;if(!InitSummary().Contains("防止过度防御：写入开发与交付规则"))throw new InvalidOperationException("Anti-over-defense confirmation was missing");
        workJournal.IsChecked=false;if((bool)Options()["workJournal"]||!InitSummary().Contains("按需笔记与文档管理：跳过"))throw new InvalidOperationException("Work journal selection or confirmation was not preserved");workJournal.IsChecked=true;
        commandLineFirst.IsChecked=false;
        if((bool)Options()["commandLineFirst"]||!(bool)Options()["workJournal"]||!InitSummary().Contains("优先使用命令行：跳过"))
            throw new InvalidOperationException("Command-line preference was not independent or missing from confirmation");
        commandLineFirst.IsChecked=true;
        GoToConfigurationStep(FeaturesStep);var featurePanel=(StackPanel)((Border)content.Children[0]).Child;var featureChoices=InitializationFlowTests.Descendants<CheckBox>(featurePanel).ToArray();if(featureChoices[0]!=folderManagement||featureChoices[1]!=credentialManagement||featureChoices[2]!=workJournal||featureChoices[3]!=memories||featureChoices[4]!=antiOverDefense||featureChoices[5]!=commandLineFirst||featureChoices[6]!=openSourceReference||workJournal.IsChecked!=true||commandLineFirst.IsChecked!=true||memories.IsChecked!=true||!featureChoices.Skip(featureChoices.Length-4).SequenceEqual(new[]{desktopUpdate,subagents,playwrightCli,chromeDevToolsMcp})||playwrightCli.IsChecked!=false||chromeDevToolsMcp.IsChecked!=false||antiOverDefense.IsChecked!=true||subagents.IsChecked!=false)throw new InvalidOperationException("Initialization checkbox order or defaults changed");
        var cliChoices=featurePanel.Children.OfType<WrapPanel>().SelectMany(x=>x.Children.OfType<RadioButton>()).ToArray();if(!cliChoices.SequenceEqual(new[]{cliNative,cliStandalone})||cliNative.IsChecked!=true||cliStandalone.IsChecked==true||Convert.ToString(Options()["cliMode"])!="auto"||!InitSummary().Contains("本次保存的 CLI 选择：桌面版原生 CLI"))throw new InvalidDataException("Detected native CLI choice or confirmation is incorrect");
        ApplyCliDetection(new Dictionary<string,object>{{"runtimeMode","OfficialStandalone"}});if(cliStandalone.IsChecked!=true||cliNative.IsChecked==true||Convert.ToString(Options()["cliMode"])!="auto"||!InitSummary().Contains("本次保存的 CLI 选择：官方独立 CLI"))throw new InvalidDataException("Detected standalone CLI was not selected automatically");
        cliNative.IsChecked=true;ApplyCliDetection(new Dictionary<string,object>{{"runtimeMode","OfficialStandalone"}});if(cliNative.IsChecked!=true||Convert.ToString(Options()["cliMode"])!="desktop-native")throw new InvalidDataException("Status refresh replaced the manual CLI choice");Navigate("概览");Navigate("初始化");if(cliNative.IsChecked!=true)throw new InvalidDataException("Navigation lost the selected CLI");
        cliChoiceManual=false;ApplyCliDetection(new Dictionary<string,object>{{"runtimeMode","Unknown"}});rejected=false;try{RequireCliChoice();}catch(InvalidOperationException){rejected=true;}if(!rejected||cliNative.IsChecked==true||cliStandalone.IsChecked==true)throw new InvalidDataException("Unknown CLI mode silently selected a default");cliStandalone.IsChecked=true;RequireCliChoice();if(Convert.ToString(Options()["cliMode"])!="official-standalone")throw new InvalidDataException("Manual selection after unknown detection failed");ResetCliChoice();
        repairTab=1;Navigate("连接与修复");var browserButtons=InitializationFlowTests.Descendants<Button>(content).Select(x=>Convert.ToString(x.Content)).ToArray();if(!browserButtons.Contains("修复组件")||browserButtons.Any(x=>x.Contains("启动 Codex")))throw new InvalidOperationException("Browser component controls are incorrect");
        VerifyMaintenanceModes();
        memories.IsChecked=false;if((bool)Options()["memories"]||!InitSummary().Contains("关闭，保留已有记忆文件"))throw new InvalidDataException("Memory selection was not preserved");memories.IsChecked=true;
        if(!githubMirrors.IsChecked.Value||NetworkOptions().customGithubMirror.Length!=0)throw new InvalidDataException("GitHub mirror defaults changed");
        githubCustomMirror.Text="invalid mirror";githubMirrors.IsChecked=false;if(NetworkOptions().customGithubMirror.Length!=0||githubCustomMirror.IsEnabled)throw new InvalidDataException("Disabled mirrors validated an ignored prefix");githubCustomMirror.Text="";githubMirrors.IsChecked=true;
        Navigate("更新与下载");
        var mirrorNotes=((StackPanel)((Border)content.Children[1]).Child).Children.OfType<TextBlock>().ToArray();
        if(!mirrorNotes.Any(note=>note.Text=="顺序：官方 → 自定义 → 内置 10 个镜像")||
           !mirrorNotes.Any(note=>note.FontSize==12&&note.Text=="内置站点："+GitHubTransfer.BuiltInMirrorNames)||
           GitHubTransfer.BuiltInMirrorNames.Split('、').Length!=10)throw new InvalidDataException("GitHub mirror order or built-in site note is missing");
        if(RenderedChoice(parentModel,"gpt-6.2-sol")!="GPT 6.2 Sol（内置）"||RenderedChoice(childModel,"gpt-6.2-astra")!="GPT 6.2 Astra（内置）"||RenderedChoice(childModel,"vendor/custom-id")!="vendor/custom-id")
            throw new InvalidDataException("Incorrect model display name");
        if(RenderedChoice(parentEffort,"medium")!="中（Medium）"||RenderedChoice(childEffort,"xhigh")!="很高（Xhigh）"||Convert.ToString(Options()["parentEffort"])!="medium"||!InitSummary().Contains("GPT 6.2 Sol / 中（Medium）"))
            throw new InvalidDataException("Incorrect effort display name or stored value");
        VerifyChineseLogs();
        VerifyLogScrolling();
        VerifyRollbackSelection();
        foreach(var name in new[]{"概览","初始化","连接与修复","CLI 管理","更新与下载","日志","初始化"}) { Navigate(name); Measure(new Size(1120,800)); Arrange(new Rect(0,0,1120,800)); UpdateLayout(); }
        wizard=1;Navigate("初始化");UpdateLayout(); wizard=2;Navigate("初始化");UpdateLayout();Navigate("日志");UpdateLayout();
        update=new Dictionary<string,object>{{"version",Core.Version}};ApplyUpdateState();if(updateNotice.Visibility!=Visibility.Collapsed)throw new InvalidOperationException("Update notice shown for current version");
        var current=new Version(Core.Version);update["version"]=new Version(current.Major,current.Minor,current.Build+1).ToString();ApplyUpdateState();Navigate("概览");UpdateLayout();if(updateNotice.Visibility!=Visibility.Visible||!Convert.ToString(updateNotice.Content).Contains(Convert.ToString(update["version"]))||updateStatus.Visibility!=Visibility.Collapsed)throw new InvalidOperationException("Update notice missing");update=null;ApplyUpdateState();
        ApplyCurrentModelSettings(new CurrentModelSettings{HasSavedParent=true,ParentModel="gpt-6-astra",ParentEffort="max",ChildModel="gpt-6-luna",ChildEffort="high"});settings=Options();
        if((bool)settings["subagents"]||Convert.ToString(settings["childModel"])!="gpt-6-luna"||Convert.ToString(settings["childEffort"])!="high"||!InitSummary().Contains("保留模型设置 GPT 6 Luna / 高（High）"))throw new InvalidDataException("Disabled subagents lost inherited model preferences");
        subagents.IsChecked=true;settings=Options();
        if(Convert.ToString(settings["parentModel"])!="gpt-6-astra"||Convert.ToString(settings["parentEffort"])!="max"||Convert.ToString(settings["childModel"])!="gpt-6-luna"||Convert.ToString(settings["childEffort"])!="high")throw new InvalidDataException("Current model selections were not applied");
        parentModel.SelectedItem="gpt-6.1-terra";parentEffort.SelectedItem="ultra";subagents.IsChecked=false;subagents.IsChecked=true;Navigate("概览");Navigate("初始化");CheckModels();settings=Options();
        if(Convert.ToString(settings["parentModel"])!="gpt-6.1-terra"||Convert.ToString(settings["parentEffort"])!="ultra"||Convert.ToString(settings["childModel"])!="gpt-6-luna"||Convert.ToString(settings["childEffort"])!="high")throw new InvalidDataException("Navigation or model check changed a user selection");
        if(!modelCheck.Text.Contains("配置核对通过：GPT 6.1 Terra（内置） / 极高（Ultra）")||!modelCheck.Text.Contains("配置核对通过：GPT 6 Luna（内置） / 高（High）"))throw new InvalidDataException("Model check labels were not formatted");
        ApplyCurrentModelSettings(new CurrentModelSettings{HasSavedParent=true,ParentModel="future/model",ParentEffort="high",ChildModel="gpt-6-luna",ChildEffort="max"});CheckModels();settings=Options();
        if(Convert.ToString(settings["parentModel"])!="future/model"||Convert.ToString(settings["childEffort"])!="max"||!modelCheck.Text.Contains("尚未验证"))throw new InvalidDataException("An inherited model or effort was not retained");
    }
    public void RenderPages(string directory){
        Directory.CreateDirectory(directory);Width=1000;Height=740;
        status=new Dictionary<string,object>{{"runtimeMode","DesktopNative"},{"desktopVersion","26.1103.7773.0"},{"protectionInstalled",true},{"configModel","gpt-6.3-astra"},{"configEffort","high"},{"configWorkspace",@"D:\Codex\Conversations"},{"configProxy","http://127.0.0.1:3067"}};
        Navigate("概览");RenderView(directory,"窄屏概览",800,540);
        update=new Dictionary<string,object>{{"version","2.5.1"}};ApplyUpdateState();
        operationActivity.Visibility=Visibility.Visible;operationActivity.State="running";
        banner.Text="正在读取当前配置";statusPercent.Visibility=Visibility.Visible;progress.Value=60;
        RenderView(directory,"窄屏更新提示",800,540);
        operationActivity.State="pending";operationActivity.Visibility=Visibility.Collapsed;
        banner.Text="准备就绪";progress.Value=0;statusPercent.Visibility=Visibility.Collapsed;
        update=null;ApplyUpdateState();updateStatus.Text="自动检查更新";
        foreach(var name in new[]{"概览","连接与修复","CLI 管理","备份与回滚","更新与下载","日志"}){if(name=="备份与回滚"){status["rollbackEntries"]=new object[]{new Dictionary<string,object>{{"id","preview-config"},{"kind","init"},{"version","2.2.12"},{"time","2026-11-12 16:33"},{"detail","配置、代理与全局规则"},{"available",true},{"path",@"C:\Users\示例\Documents\Codex初始化备份"}},new Dictionary<string,object>{{"id","preview-cli"},{"kind","cli"},{"version","0.167.0"},{"time","2026-11-10 16:46"},{"detail","官方独立 CLI 缓存"},{"available",true},{"path",@"C:\Users\示例\.codex\packages\standalone"}}};selectedRollbackId="preview-config";status["rollbackDeleteId"]="preview-history";status["rollbackDeleteCount"]=2;}Navigate(name);RenderView(directory,name,1000,740);}
        SetOfficialCliAutoUpdateState(true);Navigate("CLI 管理");RenderView(directory,"CLI 管理-自动更新已启用",1000,740);
        SetOfficialCliAutoUpdateState(false);Navigate("CLI 管理");RenderView(directory,"CLI 管理-自动更新已停用",1000,740);
        officialCliAutoUpdate.IsChecked=true;
        repairTab=1;Navigate("连接与修复");RenderView(directory,"浏览器组件",1000,740);repairTab=0;modelNetworkReport=new Dictionary<string,object>{{"modelState","HTTP：官方 CLI 探针未通过；模型 WebSocket：当前提供方未启用，未进行握手"},{"configurationPath",@"C:\Users\示例\.codex\.env"},{"savedConfiguration","HTTPS_PROXY：.env 已保存 · http://127.0.0.1:3067"},{"proxyPolicy","官方 CLI 未启用 respect_system_proxy；实际路由由官方运行时决定。"}};Navigate("连接与修复");RenderView(directory,"已保存模型配置",1000,740);modelNetworkReport=null;
        wizard=0;foreach(var step in new[]{NetworkStep,FeaturesStep,WorkspaceStep,ModelsStep}){
            GoToConfigurationStep(step);
            RenderView(directory,"初始化-"+new[]{"网络与转发","功能选择","模型设置","工作区与目录"}[step],1000,740);
            if(step==FeaturesStep)RenderView(directory,"窄屏功能选择",800,540);
            if(step==ModelsStep){
                coverThreads.IsChecked=true;
                RenderView(directory,Native.ThreadModelBackup.Label,1000,740);
                RenderView(directory,"窄屏对话模型",800,540);
                threadPreview="本机所有账号的 Codex 对话 9 条，当前账号的 Work 对话 3 条。共含已归档 3 条，需更新 8 条。修改前自动备份。";
                wizard=1;Navigate("初始化");RenderView(directory,"覆盖对话确认示例",1000,740);
                coverThreads.IsChecked=false;
            }
        }
        wizard=1;Navigate("初始化");RenderView(directory,"初始化-确认",1000,740);
        initializationProgress.Reset(Options(),true);foreach(var stage in initializationProgress.Stages.Take(3))stage.State="complete";initializationProgress.Stages[3].State="running";initializationProgress.Stages[3].Detail=initializationProgress.Stages[3].Title;busy=true;activeOperation="initialize";wizard=2;Navigate("初始化");RenderView(directory,"初始化-执行",1000,740);
        busy=false;activeOperation="";initializationState="partial";foreach(var stage in initializationProgress.Stages){stage.State="complete";}var issue=initializationProgress.Stages.Last();issue.State="incomplete";issue.Detail="桌面版更新未完成，请在微软商店或客户端中检查更新。";initializationSummary="桌面版更新未完成，可稍后在微软商店或 Codex 内手动更新。其余所选项目已完成。";Navigate("初始化");RenderView(directory,"初始化-结果",1000,740);
        wizard=0;configurationTab=0;Navigate("初始化");RenderView(directory,"最小窗口",800,540);RenderView(directory,"双倍缩放",1000,740,192);
        var modal=CreateActionDialog("确认修改", "工具将先备份当前配置，再执行本次选择的操作。对话与项目文件保留。请核对目标后继续。",true);var modalView=(FrameworkElement)modal.Content;modalView.Measure(new Size(520,Double.PositiveInfinity));modalView.Arrange(new Rect(new Point(),modalView.DesiredSize));modalView.UpdateLayout();var modalBitmap=new RenderTargetBitmap(520,(int)Math.Ceiling(modalView.ActualHeight),96,96,PixelFormats.Pbgra32);modalBitmap.Render(modalView);var modalEncoder=new PngBitmapEncoder();modalEncoder.Frames.Add(BitmapFrame.Create(modalBitmap));using(var file=File.Create(Path.Combine(directory,"操作确认弹窗.png")))modalEncoder.Save(file);
        repairTab=0;Navigate("连接与修复");foreach(var scale in new[]{100,125,150,175,200,250,300})RenderView(directory,"连接检查-"+scale+"%",1000,740,96.0*scale/100);
        status=null;busy=false;wizard=0;
    }
    void RenderView(string directory,string name,int width,int height,double dpi=96){
        var view=(FrameworkElement)Content;view.Measure(new Size(width,height));view.Arrange(new Rect(0,0,width,height));view.UpdateLayout();PumpLogLayout();
        var bitmap=new RenderTargetBitmap((int)(width*dpi/96),(int)(height*dpi/96),dpi,dpi,PixelFormats.Pbgra32);bitmap.Render(view);File.WriteAllText(Path.Combine(directory,name+".layout.json"),Core.Json.Serialize(new {width=view.ActualWidth,height=view.ActualHeight,desiredWidth=view.DesiredSize.Width,desiredHeight=view.DesiredSize.Height,windowWidth=ActualWidth,windowHeight=ActualHeight,contentWidth=content.ActualWidth,contentHeight=content.ActualHeight}));var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using(var file=File.Create(Path.Combine(directory,name+".png")))encoder.Save(file);
    }
    public MainWindow(bool isPreview,bool wizardPreview=false,string previewPreferences=null)
        :this(isPreview,wizardPreview,previewPreferences,null) {}
    internal MainWindow(bool isPreview,bool wizardPreview,string previewPreferences,Task<StartupSettings> startup) {
        logViewport=new LogViewport(log);
        initializationDesignPreview=isPreview&&wizardPreview;
        initializationPreviewPreferences=initializationDesignPreview?previewPreferences:null;
        preview=isPreview;
        if(preview){
            StartOperation=(op,id,disk,proxy,protect,options)=>{throw new InvalidOperationException("设计预览不会执行初始化或维护操作。");};
            StartOverviewRead=path=>{throw new InvalidOperationException("设计预览不会读取本机状态。");};
        }
        Title="Codex Init Kit"; Width=1000; Height=740; MinWidth=800; MinHeight=540; WindowStartupLocation=WindowStartupLocation.CenterScreen;
        SourceInitialized+=(s,e)=>{MorandiTheme.StyleWindow(this);var area=SystemParameters.WorkArea;MinWidth=Math.Min(800,Math.Max(320,area.Width-24));MinHeight=Math.Min(540,Math.Max(280,area.Height-24));Width=Math.Min(Width,Math.Max(MinWidth,area.Width-24));Height=Math.Min(Height,Math.Max(MinHeight,area.Height-24));};
        Icon=Brand.WindowIcon();UseLayoutRounding=true;SnapsToDevicePixels=true;TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
        Background=BackgroundBrush; Foreground=TextBrush; FontFamily=new FontFamily("Microsoft YaHei UI"); FontSize=14;
        using(var styles=System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("UI.Controls.xaml"))Resources.MergedDictionaries.Add((ResourceDictionary)System.Windows.Markup.XamlReader.Load(styles));
        BuildShell();
        log.IsReadOnly=true; log.AcceptsReturn=true; log.TextWrapping=TextWrapping.NoWrap; log.VerticalScrollBarVisibility=ScrollBarVisibility.Auto; log.HorizontalScrollBarVisibility=ScrollBarVisibility.Auto; log.FontFamily=new FontFamily("Consolas"); log.FontSize=12; log.Background=B("#101620"); log.Foreground=TextBrush; log.BorderThickness=new Thickness(0); log.Padding=new Thickness(14); log.Height=350;
        var initial=preview?null:startup==null?StartupSettings.Load():startup.GetAwaiter().GetResult();
        modelCatalog=preview?ModelCatalog.Preset():initial.Catalog;
        drive.ItemsSource=preview?WorkDrives():initial.Drives;
        if(preview){if(!initializationDesignPreview)drive.SelectedIndex=0;}
        else drive.SelectedItem=initial.Drive;
        drive.Style=(Style)Resources["KitCombo"];drive.FontSize=13;drive.Width=280;drive.HorizontalAlignment=HorizontalAlignment.Left;
        workspaceDriveHint.FontSize=12;workspaceDriveHint.Foreground=MutedBrush;workspaceDriveHint.TextWrapping=TextWrapping.Wrap;
        workspaceDriveHint.Margin=new Thickness(0,4,0,12);
        foreach(var input in new[]{port,proxyHost})input.Style=(Style)Resources["KitInput"];
        port.Width=90;port.Height=36;port.MaxLength=5;port.HorizontalAlignment=HorizontalAlignment.Left;
        proxyPortPreset.Style=(Style)Resources["KitCombo"];proxyPortPreset.Width=205;
        proxyPortPreset.ItemsSource=ProxyPortSettings.Presets;
        proxyPortNotice.Foreground=B("#E9C779");proxyPortNotice.FontSize=12;proxyPortNotice.TextWrapping=TextWrapping.Wrap;proxyPortNotice.Margin=new Thickness(0,0,0,8);proxyPortNotice.Visibility=Visibility.Collapsed;
        proxyPortPreset.SelectionChanged+=(s,e)=>{
            var selected=(ProxyPortPreset)proxyPortPreset.SelectedItem;
            port.IsReadOnly=selected.Port!=0;
            port.Text=selected.Port==0?customProxyPort:selected.Port.ToString();
            port.Background=port.IsReadOnly?B("#202938"):B("#101620");port.Foreground=port.IsReadOnly?MutedBrush:TextBrush;
            proxyPortNotice.Visibility=Visibility.Collapsed;
        };
        port.TextChanged+=(s,e)=>{if(!port.IsReadOnly){customProxyPort=port.Text;proxyPortNotice.Visibility=Visibility.Collapsed;}};
        proxyPortPreset.SelectedIndex=0;
        proxyHost.Text="";proxyHost.Width=280;proxyHost.HorizontalAlignment=HorizontalAlignment.Left;proxyHost.ToolTip="留空使用 127.0.0.1。软路由在局域网其他设备时，请填写可访问的路由器 IP 地址；请先启动提供该地址的代理软件。";
        var checks=new[]{remoteRelay,proxyEnabled,folderManagement,antiOverDefense,workJournal,commandLineFirst,memories,openSourceReference,guard,cuaRepair,browserRepair,officialCliUpdate,officialCliAutoUpdate,desktopUpdate,subagents};var labels=new[]{"开启远控转发","保存当前用户代理","文件夹管理功能","防止过度防御","按需笔记与文档管理","优先使用命令行","启用 Codex 记忆","开发时参考开源案例","CLI 启动保护与修复","电脑操作检查与修复","浏览器组件检查与修复","更新官方CLI",OfficialCliAutoUpdate.Label,OfficialDesktopInstaller.UpdateAction,"子代理多线程"};for(int i=0;i<checks.Length;i++){checks[i].Style=(Style)Resources["KitCheck"];checks[i].Content=labels[i];checks[i].IsChecked=checks[i]!=subagents;}
        remoteRelay.Tag=UiIcons.For("远控转发");
        remoteRelay.Margin=new Thickness(0,6,12,6);
        if(preview)readRelayStatus=()=>new RelayStatus();
        else relayPreferenceRoot=Core.Root;
        remoteRelay.Checked+=RememberRelayChoice;
        remoteRelay.Unchecked+=RememberRelayChoice;
        cliNative.Content="桌面版原生 CLI";cliStandalone.Content="官方独立 CLI";foreach(var choice in new[]{cliNative,cliStandalone}){choice.GroupName="InitializationCliMode";choice.Style=(Style)Resources["KitCliChoice"];Motion.Button(choice,preview);choice.Checked+=(s,e)=>{if(!applyingCliDetection){cliChoiceManual=true;UpdateCliDetectionHint();RefreshModelsInBackground();}};choice.Click+=(s,e)=>{cliChoiceManual=true;UpdateCliDetectionHint();};}
        cliDetectionHint.FontSize=12;cliDetectionHint.Foreground=MutedBrush;cliDetectionHint.TextWrapping=TextWrapping.Wrap;cliDetectionHint.Margin=new Thickness(0,4,0,8);
        if(preview)ApplyCliDetection(new Dictionary<string,object>{{"runtimeMode","DesktopNative"}});else UpdateCliDetectionHint();
        ConfigureFeatureHints();
        officialCliAutoUpdate.Click+=(s,e)=>officialCliAutoUpdateEdited=true;
        if(!preview)BindWorkRulePreferences(WorkRulePreferencesKey);
        if(initializationDesignPreview)BindInitializationPreviewPreferences();
        ConfigureCredentialManagement(initializationDesignPreview?initializationPreviewPreferences:preview?null:WorkRulePreferencesKey);
        drive.SelectionChanged+=(s,e)=>UpdateWorkspaceDriveHint();
        folderManagement.Checked+=(s,e)=>FolderManagementChanged();
        folderManagement.Unchecked+=(s,e)=>FolderManagementChanged();
        UpdateWorkspaceDriveHint();
        coverThreads.Content=Native.ThreadModelBackup.Label;
        coverThreads.Style=(Style)Resources["KitCheck"];
        coverThreads.IsChecked=false;
        coverThreads.VerticalAlignment=VerticalAlignment.Center;
        coverThreads.ToolTip="仅本次生效。覆盖本机所有账号的 Codex 对话和当前账号的 Work 对话，包含已归档对话。";
        coverThreads.Unchecked+=(s,e)=>{threadScope=null;threadPreview=null;};
        githubMirrors.Content="自动使用 GitHub 镜像";githubMirrors.Style=(Style)Resources["KitCheck"];
        githubCustomMirror.Style=(Style)Resources["KitInput"];githubCustomMirror.ToolTip="可填写镜像的 HTTPS 地址，例如 https://example.com/proxy/";
        var network=new GitHubNetworkOptions();if(!preview)try{network=GitHubNetworkOptions.Load(Core.NetworkSettingsPath);}catch(Exception ex){networkSettingsError="下载设置未能读取，请重新保存："+ex.Message;}
        githubMirrors.IsChecked=network.githubMirrorEnabled;githubCustomMirror.Text=network.customGithubMirror;githubCustomMirror.IsEnabled=network.githubMirrorEnabled;
        githubMirrors.Checked+=(a,b)=>githubCustomMirror.IsEnabled=true;githubMirrors.Unchecked+=(a,b)=>githubCustomMirror.IsEnabled=false;
        githubLogView.IsReadOnly=true;githubLogView.TextWrapping=TextWrapping.Wrap;githubLogView.Height=150;githubLogView.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;githubLogView.Background=B("#101620");githubLogView.Foreground=TextBrush;githubLogView.BorderThickness=new Thickness(0);githubLogView.Padding=new Thickness(10);githubViewport=new LogViewport(githubLogView);
        proxyEnabled.Checked+=(s,e)=>{proxyPortPreset.IsEnabled=port.IsEnabled=proxyHost.IsEnabled=true;RefreshRelayChoice();remoteRelay.IsEnabled=relayStatus.CanEnable || relayStatus.Installed;};proxyEnabled.Unchecked+=(s,e)=>{remoteRelay.IsChecked=false;remoteRelay.IsEnabled=proxyPortPreset.IsEnabled=port.IsEnabled=proxyHost.IsEnabled=false;};
        parentEffort.Style=(Style)Resources["KitCombo"];childEffort.Style=(Style)Resources["KitCombo"];foreach(var input in new[]{parentModel,childModel,parentEffort,childEffort})input.Margin=new Thickness(0,0,0,10);
        maxConcurrentSubagentsInput.Style=(Style)Resources["KitInput"];
        maxConcurrentSubagentsInput.ToolTip="同时运行的子代理数量上限。";
        maxConcurrentSubagentsInput.Text=lastMaxConcurrentSubagents.ToString(CultureInfo.InvariantCulture);
        maxConcurrentSubagentsInput.TextChanged+=(s,e)=>UpdateMaxConcurrentSubagentsMessage();
        maxConcurrentSubagentsError.Text=MaxConcurrentSubagentsError;
        maxConcurrentSubagentsError.Foreground=MorandiTheme.Warning;
        maxConcurrentSubagentsError.FontSize=12;
        maxConcurrentSubagentsError.TextWrapping=TextWrapping.Wrap;
        parentEffort.ItemTemplate=childEffort.ItemTemplate=LabelTemplate(new EffortLabels());
        parentModel.ItemTemplate=childModel.ItemTemplate=LabelTemplate(new ModelLabels(modelCatalog));
        parentEffort.ItemsSource=ModelCatalog.CommonEfforts;parentEffort.SelectedItem=Core.DefaultParentEffort;childEffort.ItemsSource=ModelCatalog.CommonEfforts;childEffort.SelectedItem="medium";
        parentModel.Text=Core.DefaultParentModel;childModel.Text=AutoAssignLabel;
        foreach(var input in new[]{parentModel,childModel}){input.Style=(Style)Resources["KitCombo"];input.IsEditable=false;input.IsTextSearchEnabled=true;input.FontSize=14;input.ToolTip="可选择当前模型列表中的模型或已配置的自定义模型。";}
        if(preview||initial.Models==null)RefreshModelChoices();
        var modelTextProperty=System.ComponentModel.DependencyPropertyDescriptor.FromProperty(ComboBox.TextProperty,typeof(ComboBox));modelTextProperty.AddValueChanged(parentModel,(s,e)=>RefreshEfforts(parentEffort,parentModel.Text,"high"));
        foreach(var choice in new[]{parentModel,childModel})choice.SelectionChanged+=(s,e)=>{if(((ComboBox)s).SelectedItem!=null)UpdateModelInputs();};
        modelCheck.Foreground=MutedBrush;modelCheck.TextWrapping=TextWrapping.Wrap;modelCheck.Margin=new Thickness(0,8,0,12);
        subagents.Checked+=(s,e)=>UpdateModelInputs();subagents.Unchecked+=(s,e)=>UpdateModelInputs();
        if(!preview){
            if(initial.Models!=null)ApplyCurrentModelSettings(initial.Models);
            else modelSettingsError="无法读取当前模型设置："+initial.ModelError+"。请处理后重新打开工具。";
            SetProxyPort(initial.Proxy,initial.ProxyError);
        }
        foreach(var choice in new[]{drive,proxyPortPreset,parentModel,childModel,parentEffort,childEffort})choice.DropDownOpened+=(s,e)=>{var combo=(ComboBox)s;var popup=combo.Template.FindName("PART_Popup",combo) as System.Windows.Controls.Primitives.Popup;if(popup!=null){popup.PopupAnimation=System.Windows.Controls.Primitives.PopupAnimation.None;var child=popup.Child as FrameworkElement;if(child!=null)Motion.Enter(child,preview,180);}};
        UpdateModelInputs();
        Closing+=(s,e)=>{if(busy){e.Cancel=true; MessageBox.Show(this,"操作正在执行，请等待结果后再关闭窗口。","正在执行",MessageBoxButton.OK,MessageBoxImage.Information);}};
        Closed+=(s,e)=>{statusRequest++;CancelModelRefresh();};
        if(!preview){
            startupPending=true;
            if(initial.EnvironmentCheck.Status==TaskStatus.RanToCompletion)
                ApplyStatus(initial.EnvironmentCheck.Result);
            else{
                status=initial.Saved;
                banner.Text="正在检查本机环境…";
            }
        }
        foreach(var choice in new[]{parentModel,childModel,parentEffort,childEffort})choice.DropDownClosed+=(s,e)=>ApplyPendingModels();
        if(initializationDesignPreview){banner.Text="界面预览 · 不会执行初始化";updateStatus.Text="";GoToConfigurationStep(FeaturesStep);}
        else Navigate("概览");
        Loaded+=async(s,e)=>{
            if(preview)return;
            var read=FinishStartup(initial);
            var updateCheck=CheckUpdates(true);
            await read;
            if(IsLoaded&&status!=null)RefreshModelsInBackground();
            await updateCheck;
        };
    }
    static Brush B(string hex) { return MorandiTheme.Legacy(hex); }
    void SetProxyPort(SavedProxyAddress saved,string error) {
        if(saved==null){
            proxyPortPreset.SelectedItem=ProxyPortSettings.Presets.Last();
            proxyPortNotice.Text="无法读取已有代理端口："+error+" 请重新选择或填写端口。";
            proxyPortNotice.Visibility=Visibility.Visible;
            return;
        }
        proxyHost.Text=saved.Host==Core.DefaultProxyHost?"":saved.Host;
        var preset=ProxyPortSettings.Presets.FirstOrDefault(item=>item.Port==saved.Port);
        if(preset==null){customProxyPort=saved.Port.ToString();preset=ProxyPortSettings.Presets.Last();}
        proxyPortPreset.SelectedItem=preset;
    }
    WrapPanel ProxyPortRow(){
        var row=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Stretch,Margin=new Thickness(0,6,0,4)};
        row.Children.Add(new TextBlock{Text="代理端口",Width=75,FontSize=12,Foreground=TextBrush,VerticalAlignment=VerticalAlignment.Center});
        port.Margin=new Thickness(0,0,0,6);row.Children.Add(port);
        proxyPortPreset.Margin=new Thickness(8,0,0,6);row.Children.Add(proxyPortPreset);
        var hintContent=new StackPanel{Orientation=Orientation.Horizontal};
        hintContent.Children.Add(new System.Windows.Shapes.Path{Data=UiIcons.For("提示"),Stroke=Accent,StrokeThickness=1.6,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round,Width=12,Height=12,Stretch=Stretch.Uniform,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,5,0)});
        hintContent.Children.Add(new TextBlock{Text="常用端口预设",FontSize=11,Foreground=Accent,VerticalAlignment=VerticalAlignment.Center});
        var hint=new Border{Name="ProxyPresetHint",Child=hintContent,Background=MorandiTheme.Group,BorderBrush=MorandiTheme.Border,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(12),Padding=new Thickness(7,4,7,4),Margin=new Thickness(8,0,0,0),HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center,ToolTip="选择代理软件后会自动填写常用端口；如果软件中改过端口，请选择自定义代理端口。"};row.Children.Add(hint);return row;
    }
    static TextBlock T(string text,int size,Brush color) { return new TextBlock{Text=text,FontSize=size,Foreground=color,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8)}; }
    Button Button(string label,Action action,bool primary) {
        var button=new Button{Content=label,Tag=UiIcons.For(label),Style=(Style)Resources["KitButton"],Background=primary?MorandiTheme.Primary:MorandiTheme.Panel,Foreground=primary?MorandiTheme.OnPrimary:TextBrush,FontSize=13,Padding=new Thickness(14,8,14,8),HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,4,8,4)};
        button.Click+=(s,e)=>action();Motion.Button(button,preview);return button;
    }
    Button Link(string label,Action action) {
        var link=new Button{Content=label,Style=(Style)Resources["KitFooterLink"]};
        link.Click+=(s,e)=>action();
        return link;
    }
    StackPanel Card(string title,string description){var panel=new StackPanel{Margin=new Thickness(16,14,16,14)};panel.Children.Add(IconHeading(title,16,TextBrush,true));if(description.Length>0)panel.Children.Add(T(description,12,MutedBrush));var border=Surface(panel);border.Margin=new Thickness(0,0,0,12);content.Children.Add(border);return panel;}
    void BindWorkRulePreferences(string keyPath) {
        var choices=new Dictionary<string,CheckBox>{
            {"folderManagement",folderManagement},{"antiOverDefense",antiOverDefense},
            {"workJournal",workJournal},{"commandLineFirst",commandLineFirst},
            {"memories",memories},{"openSourceReference",openSourceReference}
        };
        foreach(var pair in choices){
            var key=pair.Key;
            var choice=pair.Value;
            try {
                var value=Microsoft.Win32.Registry.GetValue(keyPath,key,null);
                if(value is int)choice.IsChecked=(int)value!=0;
            }catch(Exception ex){banner.Text="习惯选项未能读取："+DesktopLocalization.ExceptionText(ex);}
            RoutedEventHandler save=(sender,args)=>{
                try { Microsoft.Win32.Registry.SetValue(keyPath,key,choice.IsChecked==true?1:0,Microsoft.Win32.RegistryValueKind.DWord); }
                catch(Exception ex){Error(ex);}
            };
            choice.Checked+=save;
            choice.Unchecked+=save;
        }
    }
    Border FeatureGroup(string title,params CheckBox[] choices) {
        var panel=new StackPanel();
        var label=IconHeading(title,13,Accent,true);label.Margin=new Thickness(0,0,0,6);panel.Children.Add(label);
        foreach(var choice in choices)panel.Children.Add(choice);
        return new Border{Background=MorandiTheme.Group,BorderBrush=MorandiTheme.Border,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(9),Padding=new Thickness(14,12,14,12),Margin=new Thickness(0,0,0,10),Child=panel};
    }
    void FeatureGroups(StackPanel parent) {
        var grid=new Grid{Margin=new Thickness(0,8,0,0)};
        grid.ColumnDefinitions.Add(new ColumnDefinition());grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        var groups=new[]{
            FeatureGroup("工作习惯",folderManagement,credentialManagement,workJournal,memories),
            FeatureGroup("开发习惯",antiOverDefense,commandLineFirst,openSourceReference),
            FeatureGroup("修复与连接",guard,cuaRepair,browserRepair),
            FeatureGroup("组件更新",officialCliUpdate,officialCliAutoUpdate,desktopUpdate)
        };
        ((StackPanel)groups[0].Child).Children.Insert(3,credentialManagementHint);
        for(int index=0;index<groups.Length;index++){
            var group=groups[index];Grid.SetRow(group,index/2);Grid.SetColumn(group,index%2);
            if(index%2==0)group.Margin=new Thickness(0,0,10,10);grid.Children.Add(group);
        }
        parent.Children.Add(grid);
        var optional=new StackPanel();
        AddFeatureChoice(optional,subagents,"默认关闭，启用后可设置子模型、思考强度与最大并发数。");
        ReadBrowserToolInstallations();
        AddBrowserToolChoice(optional,playwrightCli,PlaywrightDescription,playwrightInstallation,true);
        AddBrowserToolChoice(optional,chromeDevToolsMcp,ChromeDevToolsDescription,chromeInstallation,false);
        parent.Children.Add(new Border{Background=MorandiTheme.Group,BorderBrush=MorandiTheme.Border,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(9),Padding=new Thickness(14,8,14,5),Margin=new Thickness(0,0,0,12),Child=optional});
    }
    void Row(StackPanel parent,params UIElement[] items) { var row=new WrapPanel(); foreach(var item in items)row.Children.Add(item); parent.Children.Add(row); }
    void Navigate(string name){ShowPage(name,0);}
    void ShowPage(string name,int direction){
        bool enteringBackups=name=="备份与回滚"&&page!=name;
        RememberReading();pageScroll.StopAnimation();logViewport.Detach();if(githubViewport!=null)githubViewport.Detach();wizardActions.Children.Clear();wizardActions.Visibility=Visibility.Collapsed;workspaceTabSlot=null;featuresContinue=null;workspaceContinue=null;workspaceDrivePlaceholder=null;foreach(var control in new FrameworkElement[]{drive,workspaceDriveHint,port,proxyPortPreset,proxyPortNotice,proxyHost,guard,log,githubMirrors,githubCustomMirror,githubLogView,proxyEnabled,remoteRelay,folderManagement,credentialManagement,credentialManagementHint,antiOverDefense,workJournal,commandLineFirst,memories,openSourceReference,subagents,cuaRepair,browserRepair,officialCliUpdate,officialCliAutoUpdate,desktopUpdate,cliNative,cliStandalone,cliDetectionHint,parentModel,childModel,parentEffort,childEffort,coverThreads,maxConcurrentSubagentsInput,maxConcurrentSubagentsError,modelCheck}) { var parent=control.Parent as Panel; if(parent!=null)parent.Children.Remove(control);else{var holder=control.Parent as ContentControl;if(holder!=null&&holder.Content==control)holder.Content=null;} } if(name=="初始化"&&page!=name&&wizard==0&&configurationTab!=NetworkStep)RefreshRelayChoice();page=name;content.Children.Clear();pageNavigation.Children.Clear();stageProgress=null;heading.Text=name;if(pageHeadingIcon!=null)pageHeadingIcon.Data=UiIcons.For(name,true);foreach(var b in navigation){var active=Convert.ToString(b.Content)==name;b.Background=active?MorandiTheme.Selection:Brushes.Transparent;b.Foreground=active?Accent:MutedBrush;b.BorderBrush=active?MorandiTheme.Accent:Brushes.Transparent;b.FontWeight=active?FontWeights.SemiBold:FontWeights.Normal;}
        foreach(var section in navigationSections.Values.Distinct())section.Foreground=navigationSections.ContainsKey(name)&&navigationSections[name]==section?Accent:MutedBrush;
        if(name=="概览")Overview();else if(name=="初始化")Wizard();else if(name=="连接与修复")RepairPage();else if(name=="CLI 管理")CliPage();else if(name=="备份与回滚")BackupPage();else if(name=="更新与下载")Updates();else LogsPage();
        if(log.Parent!=null){UpdateLogView();logViewport.Attach();}if(githubLogView.Parent!=null&&githubViewport!=null)githubViewport.Attach();UpdateBusyControls();ApplyCompactLayout();Motion.Enter(content,preview,220,direction);
        if(enteringBackups&&!preview&&!busy&&!readingStatus&&!startupPending)LoadBackupPage();
    }
    static string Format(object value) { if(value==null)return "未检测"; if(value is bool)return (bool)value?"是":"否"; var text=Convert.ToString(value);if(text=="healthy")return "完整";if(text=="missing")return "未找到";if(text=="incomplete")return "组件不完整";return text; }
    static string RuntimeMode(object value) { var text=Convert.ToString(value);if(text=="DesktopNative")return "桌面原生";if(text=="OfficialStandalone")return "官方独立 CLI";return "需要检查"; }
    void ApplyCliDetection(Dictionary<string,object> current) {
        detectedCliMode=Core.Value(current,"runtimeMode","");cliDetectionComplete=true;
        if(!cliChoiceManual){
            applyingCliDetection=true;
            try{cliNative.IsChecked=detectedCliMode=="DesktopNative";cliStandalone.IsChecked=detectedCliMode=="OfficialStandalone";}
            finally{applyingCliDetection=false;}
        }
        UpdateCliDetectionHint();
    }
    void UpdateCliDetectionHint() {
        if(cliChoiceManual)cliDetectionHint.Text="已手动选择 CLI，本次初始化将按所选模式执行。";
        else if(detectedCliMode=="DesktopNative"||detectedCliMode=="OfficialStandalone")cliDetectionHint.Text="已选中上次保存的 CLI。需要更换时，请在这里选择并完成初始化。";
        else cliDetectionHint.Text=cliDetectionComplete?"未能识别保存的 CLI 选择，请手动选择，或到维护恢复检查。":"正在检测保存的 CLI 选择；也可手动选择。";
    }
    void ResetCliChoice() {
        cliChoiceManual=false;
        if(status!=null)ApplyCliDetection(status);
        else if(preview)ApplyCliDetection(new Dictionary<string,object>{{"runtimeMode","DesktopNative"}});
        else{detectedCliMode="";cliDetectionComplete=false;applyingCliDetection=true;try{cliNative.IsChecked=false;cliStandalone.IsChecked=false;}finally{applyingCliDetection=false;}UpdateCliDetectionHint();}
    }
    void RequireCliChoice() {
        if(startupPending||busy&&activeOperation=="status")throw new InvalidOperationException("正在读取当前状态，请稍候再继续。");
        if(!cliChoiceManual&&detectedCliMode!="DesktopNative"&&detectedCliMode!="OfficialStandalone")throw new InvalidOperationException("尚未识别保存的 CLI 选择，请手动选择，或到维护恢复检查后重试。");
    }
    string CliChoiceSummary() {
        var name=cliStandalone.IsChecked==true?"官方独立 CLI":cliNative.IsChecked==true?"桌面版原生 CLI":"尚未识别";
        return name+(cliChoiceManual?"（手动选择）":"（初始化开始前再次检测并自动沿用）")+(cliStandalone.IsChecked==true?"；缺失时会准备组件":"");
    }
    void VerifyRuntimeDisplay(string mode,string path) { var card=content.Children.Count>1?content.Children[1] as Border:null;var panel=card==null?null:card.Child as StackPanel;var texts=panel==null?new string[0]:InitializationFlowTests.Descendants<TextBlock>(panel).Select(x=>x.Text).ToArray();if(!texts.Any(x=>x.Contains(RuntimeMode(mode)))||!texts.Any(x=>x.Contains(path)))throw new InvalidOperationException("Runtime mode status was not displayed"); }
    int Port() { if(proxyEnabled.IsChecked!=true)return 0;int v; if(!int.TryParse(port.Text,out v)||v<1||v>65535)throw new InvalidOperationException("代理端口需为 1–65535 的整数。"); return v; }
    const string AutoAssignLabel="自动指派";
    const string AutoEffortLabel="由父模型决定";
    const string ParentModelLabel="默认模型与父模型";
    const string MaxConcurrentSubagentsLabel="最大并发数";
    static readonly string MaxConcurrentSubagentsError=MaxConcurrentSubagentsLabel+"须为 1 到 "+Core.MaxSupportedConcurrentSubagents.ToString(CultureInfo.InvariantCulture)+" 的整数。";
    bool AutoAssign { get { return Equals(childModel.SelectedItem,AutoAssignLabel); } }
    void ApplyCurrentModelSettings(CurrentModelSettings current){
        if(current.HasSavedParent)modelCatalog.IncludeCurrent(current.ParentModel,current.ParentEffort);
        if(!current.AutoAssign)modelCatalog.IncludeCurrent(current.ChildModel,current.ChildEffort);
        RefreshModelChoices();
        bool keepParent=current.HasSavedParent&&modelCatalog.Models.ContainsKey(current.ParentModel);
        parentModel.SelectedItem=keepParent?current.ParentModel:DefaultAvailableParent();
        lastMaxConcurrentSubagents=current.MaxConcurrentSubagents;
        maxConcurrentSubagentsInput.Text=lastMaxConcurrentSubagents.ToString(CultureInfo.InvariantCulture);
        subagents.IsChecked=current.Subagents;
        childModel.SelectedItem=current.AutoAssign||!modelCatalog.Models.ContainsKey(current.ChildModel)?AutoAssignLabel:current.ChildModel;
        SelectParentEffort(!current.HasSavedParent||keepParent?current.ParentEffort:Core.DefaultParentEffort);
        if(!AutoAssign){
            RefreshEfforts(childEffort,current.ChildModel,"medium");
            childEffort.SelectedItem=current.ChildEffort;
        }
    }
    string DefaultAvailableParent(){
        var local=modelCatalog.ModelIds.Where(id=>modelCatalog.Models[id].Source==ModelSource.Desktop&&modelCatalog.Models[id].Efforts.Length>0);
        if(local.Contains(Core.DefaultParentModel))return Core.DefaultParentModel;
        return local.FirstOrDefault()??(modelCatalog.Models.ContainsKey(Core.DefaultParentModel)?Core.DefaultParentModel:modelCatalog.ModelIds.FirstOrDefault(id=>modelCatalog.Models[id].Efforts.Length>0));
    }
    void SelectParentEffort(string preferred){
        var model=(string)parentModel.SelectedItem;
        RefreshEfforts(parentEffort,model,preferred);
        CatalogModel entry;
        if(model==null||!modelCatalog.Models.TryGetValue(model,out entry)||entry.Efforts.Length==0)return;
        parentEffort.SelectedItem=entry.Efforts.Contains(preferred)?preferred:entry.Efforts.Contains(entry.DefaultEffort)?entry.DefaultEffort:entry.Efforts[0];
    }
    void ResetModelSettings(){
        coverThreads.IsChecked=false;
        parentModel.SelectedItem=DefaultAvailableParent();
        childModel.SelectedItem=AutoAssignLabel;
        maxConcurrentSubagentsInput.Text=Native.NativeOptions.DefaultMaxConcurrentSubagents.ToString(CultureInfo.InvariantCulture);
        UpdateModelInputs();
        SelectParentEffort(Core.DefaultParentEffort);
    }
    void UpdateModelInputs(){
        parentModel.IsEnabled=true;parentEffort.IsEnabled=true;
        childModel.IsEnabled=subagents.IsChecked==true;
        childEffort.IsEnabled=childModel.IsEnabled&&!AutoAssign;
        maxConcurrentSubagentsInput.IsEnabled=childModel.IsEnabled;
        UpdateMaxConcurrentSubagentsMessage();
        RefreshEfforts(parentEffort,Convert.ToString(parentModel.SelectedItem),"medium");
        RefreshEfforts(childEffort,Convert.ToString(childModel.SelectedItem),"medium");
        modelCheck.Text=modelSettingsError.Length>0?modelSettingsError:modelCatalog.Source+"\n"+(subagents.IsChecked==true
            ?(AutoAssign?"父模型按任务分工，自行选择子模型和思考强度。":"子代理已开启：将写入所选子代理模型和思考强度。")
            :"可在功能选择中开启子代理多线程。");
    }
    void UpdateMaxConcurrentSubagentsMessage(){
        long value;
        bool valid=Core.TryMaxConcurrentSubagents(maxConcurrentSubagentsInput.Text,out value);
        if(valid)lastMaxConcurrentSubagents=value;
        maxConcurrentSubagentsError.Visibility=subagents.IsChecked==true&&!valid?Visibility.Visible:Visibility.Collapsed;
    }
    long ReadMaxConcurrentSubagents(){
        if(subagents.IsChecked!=true)return lastMaxConcurrentSubagents;
        long value;
        if(!Core.TryMaxConcurrentSubagents(maxConcurrentSubagentsInput.Text,out value))
            throw new InvalidOperationException(MaxConcurrentSubagentsError);
        return value;
    }
    bool FocusInvalidSubagentConcurrency(){
        if(maxConcurrentSubagentsError.Visibility!=Visibility.Visible)return false;
        maxConcurrentSubagentsInput.Focus();
        return true;
    }
    void RefreshEfforts(ComboBox combo,string model,string fallback){if(combo==childEffort&&AutoAssign){combo.ItemsSource=new[]{AutoEffortLabel};combo.SelectedIndex=0;return;}CatalogModel entry;var values=modelCatalog.Models.TryGetValue((model??"").Trim(),out entry)?entry.Efforts:new string[0];var current=Convert.ToString(combo.SelectedItem);combo.ItemsSource=values;combo.SelectedItem=values.Contains(current)?current:values.Contains(fallback)?fallback:entry!=null&&values.Contains(entry.DefaultEffort)?entry.DefaultEffort:values.FirstOrDefault();}
    string Effort(ComboBox combo,string fallback){return Convert.ToString(combo.SelectedItem);}
    void CheckModels(){try{if(modelSettingsError.Length>0)throw new InvalidOperationException(modelSettingsError);RefreshEfforts(parentEffort,parentModel.Text,"high");RefreshEfforts(childEffort,childModel.Text,"high");var p=Model(parentModel,Core.DefaultParentModel);var c=AutoAssign?Core.DefaultChildModel:Model(childModel,Core.DefaultChildModel);modelCheck.Text=modelCatalog.Source+"\n"+modelCatalog.Check(p,Effort(parentEffort,Core.DefaultParentEffort))+"\n"+(subagents.IsChecked==true?(AutoAssign?AutoAssignLabel:modelCatalog.Check(c,Effort(childEffort,Core.DefaultChildEffort))):"子代理未开启：跳过子模型检查。")+"\n能用哪些模型取决于你的账号。";}catch(Exception ex){modelCheck.Text=ex.Message;}}
    static string RenderedChoice(ComboBox combo,string raw){
        combo.ItemTemplate.Seal();
        var text=(TextBlock)combo.ItemTemplate.LoadContent();
        text.DataContext=raw;
        text.Measure(new Size(240,40));
        text.Arrange(new Rect(0,0,240,40));
        text.UpdateLayout();
        text.GetBindingExpression(TextBlock.TextProperty).UpdateTarget();
        return text.Text;
    }
    static DataTemplate LabelTemplate(System.Windows.Data.IValueConverter converter){
        var text=new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty,new System.Windows.Data.Binding{Converter=converter});
        return new DataTemplate{VisualTree=text};
    }
    void RefreshModelChoices(bool keepSelections=false){
        foreach(var combo in new[]{parentModel,childModel}){
            var values=combo==parentModel?modelCatalog.ModelIds.ToArray():new[]{AutoAssignLabel}.Concat(modelCatalog.ModelIds).ToArray();
            var current=Convert.ToString(combo.SelectedItem);
            if(!keepSelections&&current.Length==0)current=combo==parentModel?Core.DefaultParentModel:AutoAssignLabel;
            combo.ItemsSource=values;
            combo.SelectedItem=values.Contains(current)?current:keepSelections?null:values.FirstOrDefault();
        }
    }
    string Model(ComboBox input,string fallback){var value=Convert.ToString(input.SelectedItem);if(!modelCatalog.Models.ContainsKey(value))throw new InvalidOperationException("请从下拉框选择模型。");return value;}
    string ProxyHost() { if(proxyEnabled.IsChecked!=true)return "";var text=(proxyHost.Text??"").Trim();if(text.Length==0)return Core.DefaultProxyHost;System.Net.IPAddress address;if(!System.Net.IPAddress.TryParse(text,out address))throw new InvalidOperationException("代理 IP 必须是有效的 IPv4 或 IPv6 地址。");return address.ToString(); }
    void ReviewThreadModels(string home){
        threadScope=null;threadPreview=null;
        if(coverThreads.IsChecked!=true)return;
        threadPreview=Native.ThreadModelBackup.Preview(home,Model(parentModel,Core.DefaultParentModel),Effort(parentEffort,Core.DefaultParentEffort),out threadScope);
    }
    Dictionary<string,object> Options(){if(modelSettingsError.Length>0)throw new InvalidOperationException(modelSettingsError);var p=Model(parentModel,Core.DefaultParentModel);var pe=Effort(parentEffort,Core.DefaultParentEffort);var c=AutoAssign?Core.DefaultChildModel:Model(childModel,Core.DefaultChildModel);var ce=AutoAssign?Core.DefaultChildEffort:Effort(childEffort,Core.DefaultChildEffort);modelCatalog.Check(p,pe);if(subagents.IsChecked==true&&!AutoAssign)modelCatalog.Check(c,ce);var selected=new Dictionary<string,object>{{"proxyHost",ProxyHost()},{"remoteRelay",proxyEnabled.IsChecked==true && remoteRelay.IsChecked==true},{"folderManagement",folderManagement.IsChecked==true},{"credentialManagement",credentialManagement.IsChecked==true},{"antiOverDefense",antiOverDefense.IsChecked==true},{"workJournal",workJournal.IsChecked==true},{"commandLineFirst",commandLineFirst.IsChecked==true},{"openSourceReference",openSourceReference.IsChecked==true},{"memories",memories.IsChecked==true},{"githubMirrorEnabled",githubMirrors.IsChecked==true},{"customGithubMirror",NetworkOptions().customGithubMirror},{"subagents",subagents.IsChecked==true},{"cuaRepair",cuaRepair.IsChecked==true},{"browserRepair",browserRepair.IsChecked==true},{"playwrightCli",playwrightCli.IsChecked==true||playwrightRulesPending},{"chromeDevToolsMcp",chromeDevToolsMcp.IsChecked==true},{"officialCliUpdate",officialCliUpdate.IsChecked==true},{OfficialCliAutoUpdate.Option,officialCliAutoUpdate.IsChecked==true},{"desktopUpdate",desktopUpdate.IsChecked==true},{"cliMode",cliChoiceManual?(cliStandalone.IsChecked==true?"official-standalone":"desktop-native"):"auto"},{"parentModel",p},{"parentEffort",pe},{"maxConcurrentSubagents",ReadMaxConcurrentSubagents()},{"childAutoAssign",AutoAssign},{"childModel",c},{"childEffort",ce}};
        if(coverThreads.IsChecked==true&&threadScope!=null)selected[Native.ThreadModelBackup.Option]=threadScope;
        return selected;
    }
    Dictionary<string,object> ProxyOptions(){return new Dictionary<string,object>{{"proxyHost",ProxyHost()},{"githubMirrorEnabled",githubMirrors.IsChecked==true},{"customGithubMirror",NetworkOptions().customGithubMirror}};}
    GitHubNetworkOptions NetworkOptions(){return new GitHubNetworkOptions{githubMirrorEnabled=githubMirrors.IsChecked==true,customGithubMirror=githubMirrors.IsChecked==true?GitHubNetworkOptions.NormalizePrefix(githubCustomMirror.Text):""};}
    string ModelChecks(Dictionary<string,object> options){return modelCatalog.Source+"\n"+modelCatalog.Check(Convert.ToString(options["parentModel"]),Convert.ToString(options["parentEffort"]))+(subagents.IsChecked==true&&!AutoAssign?"\n"+modelCatalog.Check(Convert.ToString(options["childModel"]),Convert.ToString(options["childEffort"])):"")+"\n核对结果不代表账号实时调用权限。";}
    string ProxySummary(){var value=Port();if(value==0)return "关闭（不写入本地 HTTP 代理）";var host=ProxyHost();if(host.Contains(":")&&!host.StartsWith("["))host="["+host+"]";return "http://"+host+":"+value;}
    internal static string[] WorkDrives(){
        return DriveInfo.GetDrives().Where(x=>x.DriveType==DriveType.Fixed&&x.IsReady).Select(x=>x.Name.Substring(0,1)).ToArray();
    }
    internal static string SavedWorkspaceDrive(string home,IEnumerable<string> availableDrives) {
        try{return WorkspaceDrive(CurrentModelSettings.ReadOptional(Path.Combine(home,"config.toml")),availableDrives);}
        catch(IOException){return null;}
        catch(UnauthorizedAccessException){return null;}
    }
    internal static string WorkspaceDrive(string config,IEnumerable<string> availableDrives){
        if(String.IsNullOrEmpty(config))return null;
        try {
            var workspace=ManagedToml.ReadTableString(config,"desktop","projectlessWorkspaceRoot");
            var match=System.Text.RegularExpressions.Regex.Match(workspace??"",@"^(?<drive>[A-Z]):\\Codex\\Conversations\\?\z",System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return match.Success?availableDrives.FirstOrDefault(item=>String.Equals(item,match.Groups["drive"].Value,StringComparison.OrdinalIgnoreCase)):null;
        }catch(IOException){return null;}
        catch(UnauthorizedAccessException){return null;}
        catch(InvalidDataException){return null;}
        catch(ArgumentException){return null;}
        catch(InvalidOperationException){return null;}
    }
    void UpdateWorkspaceDriveHint(){
        if(workspaceDrivePlaceholder!=null)workspaceDrivePlaceholder.Visibility=drive.SelectedItem==null?Visibility.Visible:Visibility.Collapsed;
        if(workspaceContinue!=null)workspaceContinue.IsEnabled=drive.SelectedItem!=null;
        workspaceDriveHint.Text=folderManagement.IsChecked!=true?"已关闭文件夹管理，可在「功能选择」中开启。":
            drive.SelectedItem==null?"选定工作盘后，会显示将要使用的工作区路径。":
            "所选工作区位置为 "+WorkspaceDirectoryLabel()+"，也可改选其他磁盘。";
    }
    string WorkspaceDirectoryLabel(){
        if(folderManagement.IsChecked!=true)return "跳过文件夹管理";
        return drive.SelectedItem==null?"请选择工作区磁盘":Convert.ToString(drive.SelectedItem)+@":\Codex";
    }
    string Drive() {
        if(drive.SelectedItem!=null)return Convert.ToString(drive.SelectedItem);
        if(folderManagement.IsChecked==true)throw new InvalidOperationException("请在「工作区与目录」中选择工作盘。");
        return Environment.SystemDirectory.Substring(0,1);
    }
    string RelaySummary(){
        if(proxyEnabled.IsChecked!=true)return "取消保存代理，同时移除已启用的转发";
        return remoteRelay.IsChecked==true ? "通过 "+ProxySummary()+" 转发，安装 Windows 服务并设置 chatgpt.com 的系统 hosts 映射" : "跳过安装";
    }
    static string ModelSettingLabel(object model,object effort){return ModelLabels.Display(Convert.ToString(model))+" / "+EffortLabels.Display(Convert.ToString(effort));}
    string InitSummary() {var options=Options();var child=ModelSettingLabel(options["childModel"],options["childEffort"]);return "工作区："+WorkspaceDirectoryLabel()+"\n"+ParentModelLabel+"："+ModelSettingLabel(options["parentModel"],options["parentEffort"])+(coverThreads.IsChecked==true?"\n"+Native.ThreadModelBackup.Label+"："+threadPreview:"")+"\n子代理："+(AutoAssign?(subagents.IsChecked==true?AutoAssignLabel:"关闭，保留自动指派"):subagents.IsChecked==true?child:"关闭，不写入子代理规则；保留模型设置 "+child)+"\n"+MaxConcurrentSubagentsLabel+"："+options["maxConcurrentSubagents"]+(subagents.IsChecked==true?"":"（保留设置）")+"\n本次保存的 CLI 选择："+CliChoiceSummary()+"\n代理："+ProxySummary()+"\n远控转发："+RelaySummary()+"\n文件夹管理："+(folderManagement.IsChecked==true?"在工作盘创建目录":"跳过")+"\n防止过度防御："+(antiOverDefense.IsChecked==true?"写入开发与交付规则":"跳过")+"\n按需笔记与文档管理："+(workJournal.IsChecked==true?"写入 Markdown 笔记、文档与索引规则":"跳过")+"\n优先使用命令行："+(commandLineFirst.IsChecked==true?"写入 CLI 与 PowerShell 优先规则":"跳过")+"\nCodex 记忆："+(memories.IsChecked==true?"开启生成和使用":"关闭，保留已有记忆文件")+"\n开发时参考开源案例："+(openSourceReference.IsChecked==true?"写入开源参考规则":"关闭并移除本工具写入的开源参考规则")+"\nGitHub 下载："+(githubMirrors.IsChecked==true?"官方 → 自定义 → 内置 10 个镜像":"仅使用官方地址")+"\n电脑操作检查与修复："+(cuaRepair.IsChecked==true?"按需执行":"跳过")+"\nCLI 启动保护与修复："+(guard.IsChecked==true?"安装，包含登录自动维护；开始执行前申请管理员权限":"跳过")+"\n浏览器组件检查："+(browserRepair.IsChecked==true?"校验并按需恢复官方组件":"跳过")+"\n浏览器工具："+BrowserToolsSelection()+"\n更新官方CLI："+(officialCliUpdate.IsChecked==true?"更新独立组件":"跳过更新；如所选组件缺失仍会准备")+"\n"+OfficialCliAutoUpdate.Label+"："+(officialCliAutoUpdate.IsChecked==true?"启用":"停用")+"\n"+OfficialDesktopInstaller.UpdateAction+"："+(desktopUpdate.IsChecked==true?"发现新版时在最后一步使用官网安装器":"跳过")+"\n执行顺序：前置检查 → 配置、目录及电脑操作 → 可选远控转发 → 独立 CLI 更新 → 可选保护 → CLI 选择 → 浏览器组件检查 → 可选浏览器工具 → 桌面更新。未完成项目可单独重试。\n"+ModelChecks(options)+"\n先检查差异，仅更新所选功能管理的配置和规则；相同内容跳过。原有权限、自定义配置、登录和用户资料保留。电脑名称和允许控制由你在 Codex/Work 中设置。完整初始化开始前确认关闭 Codex；变更前备份，未完成项可单独重试。";}
    void ActionCard(string title,string description,string label,string op,bool danger) {
        var p=Card(title,description); p.Children.Add(Button(label,async()=>await Run(op,title,true),!danger));
    }
    async Task<Dictionary<string,object>> ReadInitializationPreflight(Dictionary<string,object> options) {
        await Dispatcher.Yield(DispatcherPriority.Background);
        var id=Guid.NewGuid().ToString("N");var path=OperationLogPath(id);
        using(var process=StartOperation("initialize-preflight",id,initializationRequest.Drive,initializationRequest.Port,false,options)){
            await Task.Run(()=>process.WaitForExit());
            var lines=File.Exists(path)?File.ReadAllLines(path,Encoding.UTF8):new string[0];
            if(process.ExitCode!=0)throw new InvalidDataException("初始化前检查未完成。\n"+DesktopLocalization.TranslateText(String.Join("\n",lines)));
            var line=lines.LastOrDefault(x=>x.StartsWith("@@INIT_PREFLIGHT@@"));
            if(line==null)throw new InvalidDataException("未收到初始化前检查结果，请重试。");
            return Core.ReadJson(line.Substring("@@INIT_PREFLIGHT@@".Length));
        }
    }
    async Task<Dictionary<string,object>> CheckInitializationWithWait(Dictionary<string,object> options){
        var check=InitializationPreflight==null?ReadInitializationPreflight(options):InitializationPreflight();
        if(IsVisible && !check.IsCompleted)await ShowWaitWhile(CreatePreflightDialog(),check);
        return await check;
    }
    async Task ShowWaitWhile(Window dialog,Task work){
        bool finished=false;
        dialog.Closing+=(s,e)=>{e.Cancel=!finished;};
        dialog.Show();
        IsEnabled=false;
        try{await work;}
        finally{finished=true;IsEnabled=true;dialog.Close();}
    }
    bool allowInitializationCloseDeferral;
    bool initializationDesktopUpdatePending;
    Dictionary<string,object> initializationDesktopReport;
    static bool IsDesktopUpdatePending(Dictionary<string,object> report){
        object value;
        return report!=null&&report.TryGetValue("desktopUpdatePending",out value)&&value is bool&&(bool)value;
    }
    bool NeedsDesktopUpdateNotice(){
        return initializationDesktopUpdatePending||
            (initializationDesktopReport!=null&&Core.Value(initializationDesktopReport,"desktopComponentsDeferred","")=="True");
    }
    void ShowDesktopUpdateNotice(){
        var title=initializationDesktopUpdatePending?NativePackageHealth.UpgradeTitle:NativePackageHealth.UnavailableTitle;
        banner.Text=title+" · 请查看 Codex 客户端左下角";
        TextBlock message;
        WrapPanel actions;
        var instructions=NativePackageHealth.UpgradeInstructions;
        if(!initializationDesktopUpdatePending)instructions+="\n\n若没有下载箭头，请检查 Microsoft Store 中的更新或重启提示。";
        var dialog=CreateMessageDialog(title,instructions,out message,out actions);
        actions.Children.Add(OfficialDesktopInstallerButton(true,dialog));
        var dismiss=Button("知道了",()=>Motion.Close(dialog,true,preview),false);
        dismiss.IsDefault=true;
        actions.Children.Add(dismiss);
        PresentResultDialog(dialog);
    }
    Window CreateAppCloseDialog(int count) {
        var dialog=CreateActionDialog("关闭 ChatGPT／Codex","初始化会直接强制结束本次已识别并授权的 Codex 桌面及关联进程，并确认它们退出。\n\n这会中断当前桌面中的全部对话和 Work 连接，请先保存工作。\n\n本次将保留现有资料和连接设置。未结束的远程请求可能在恢复连接后继续执行。"+(allowInitializationCloseDeferral?"\n\n"+initializationCloseImpact:""),true);
        var accept=InitializationFlowTests.Descendants<Button>((DependencyObject)dialog.Content).Single(b=>Convert.ToString(b.Content)=="确认并继续");accept.Content="关闭并继续";
        if(allowInitializationCloseDeferral)((Panel)accept.Parent).Children.Insert(1,Button("先处理无需关闭的项目",()=>{deferInitializationClose=true;Motion.Close(dialog,false,preview);},false));return dialog;
    }
    async Task BeginInitialization() {
        if(busy)return;
        if(browserToolsPreview){await PreviewBrowserToolInitialization();return;}
        CancelModelRefresh();
        busy=true;activeOperation="initialize";banner.Text="正在检查初始化条件…";
        bool proceed=false,allowClose=false;deferInitializationClose=false;
        Dictionary<string,object> options=null;
        try {
            options=pendingInitializationRetry??Options();pendingInitializationRetry=null;initializationRequest=new InitializationRequest(options.ContainsKey("retryContext")?lastInitializationDrive:Drive(),options.ContainsKey("retryContext")?lastInitializationPort:Port(),options.ContainsKey("retryContext")?lastInitializationGuard:guard.IsChecked==true,options);UpdateBusyControls();allowInitializationCloseDeferral=Core.Value(options,"retryStages","").Length>0;options.Remove("allowCloseRunningApp");options.Remove("closeApprovedProcesses");options.Remove("deferDesktopComponents");initializationSummary="";initializationState="";initializationProgress.Reset(options,initializationRequest.Guard);initializationProgress.Apply(new Dictionary<string,object>{{"stageId","preflight"},{"state","running"},{"detail","正在检查应用状态"}});
            var report=await CheckInitializationWithWait(options);
            if(IsDesktopUpdatePending(report)){options["deferDesktopComponents"]=true;proceed=true;}
            else {
                object value;if(!report.TryGetValue("processes",out value)||!(value is System.Collections.IList))throw new InvalidDataException("初始化进程检查结果无效，请重试。");
                initializationCloseImpact="";object reasonValues;if(report.TryGetValue("reasons",out reasonValues)&&reasonValues is System.Collections.IEnumerable)initializationCloseImpact=String.Join("\n",((System.Collections.IEnumerable)reasonValues).Cast<object>().Select(Convert.ToString));
                int count=((System.Collections.IList)value).Count;
                if(count>0){
                    var dialog=CreateAppCloseDialog(count);
                    allowClose=(PresentAppCloseDialog==null?dialog.ShowDialog():PresentAppCloseDialog(dialog))==true;
                    if(allowClose){
                        var entries=((System.Collections.IList)value).Cast<Dictionary<string,object>>();
                        options["closeApprovedProcesses"]=String.Join(",",entries.Select(entry=>Core.Value(entry,"Id","")+":"+Core.Value(entry,"Started","")));
                    }
                }
                proceed=count==0||allowClose||(allowInitializationCloseDeferral&&deferInitializationClose);
                if(!proceed)banner.Text="已取消本次初始化，配置尚未修改。";
            }
        } catch(Exception ex){if(preview){banner.Text=DesktopLocalization.ExceptionText(ex);}else Error(ex);}
        finally {busy=false;activeOperation="";UpdateBusyControls();}
        if(!proceed){initializationRequest=null;wizard=1;Navigate("初始化");return;}
        coverThreads.IsChecked=false;
        wizard=2;Navigate("初始化");
        options["allowCloseRunningApp"]=allowClose;
        await Run("initialize","初始化",false,options);
    }
    bool RequiresFullInitializationRetry(){return incompleteInitializationStages.Contains("preflight")||incompleteInitializationStages.Contains("cli");}
    async Task RetryIncompleteInitialization(){
        if(busy||lastInitializationOptions==null||incompleteInitializationStages.Length==0)return;
        pendingInitializationRetry=new Dictionary<string,object>(lastInitializationOptions);
        if(!incompleteInitializationStages.Contains(Native.ThreadModelBackup.Stage)&&!incompleteInitializationStages.Contains("preflight"))
            pendingInitializationRetry.Remove(Native.ThreadModelBackup.Option);
        pendingInitializationRetry["retryContext"]=true;
        if(RequiresFullInitializationRetry())pendingInitializationRetry.Remove("retryStages");
        else pendingInitializationRetry["retryStages"]=String.Join(",",incompleteInitializationStages);
        await BeginInitialization();
    }
    sealed class BackupRow {
        public Dictionary<string,object> Entry {get;private set;}
        public string Title {get;private set;}
        public string Description {get;private set;}
        public Brush Ink {get;private set;}
        public string Location {get;private set;}
        internal BackupRow(Dictionary<string,object> entry,bool available){
            Entry=entry;
            Title=(Core.Value(entry,"kind","")=="init"?"初始化配置":"官方独立 CLI")+"  ·  "+Core.Value(entry,"version","版本未记录");
            Description=Core.Value(entry,"time","时间未记录")+"  ·  "+Core.Value(entry,"detail","");
            Ink=available?TextBrush:MutedBrush;
            Location=Core.Value(entry,"path","");
        }
    }
    double backupScrollOffset;
    void BackupPage(){
        subtitle.Text="查看、回滚 Codex 备份，或备份和还原 Windows 凭据。";
        var r=Card("恢复与回滚","可以恢复初始化配置。使用官方独立 CLI 时，也可恢复该 CLI 的历史版本。");
        rollbackList=new ListBox{ItemContainerStyle=(Style)Resources["KitRollbackItem"],Background=B("#101620"),Foreground=TextBrush,BorderThickness=new Thickness(0),MaxHeight=280,MinHeight=70,HorizontalContentAlignment=HorizontalAlignment.Stretch,Padding=new Thickness(6),Margin=new Thickness(0,2,0,10)};
        ScrollViewer.SetHorizontalScrollBarVisibility(rollbackList,ScrollBarVisibility.Disabled);
        ScrollViewer.SetCanContentScroll(rollbackList,true);
        VirtualizingPanel.SetScrollUnit(rollbackList,ScrollUnit.Pixel);
        VirtualizingPanel.SetVirtualizationMode(rollbackList,VirtualizationMode.Recycling);
        rollbackList.ItemTemplate=(DataTemplate)Resources["BackupRow"];
        var entries=status!=null&&status.ContainsKey("rollbackEntries")?status["rollbackEntries"] as System.Collections.IEnumerable:null;
        if(entries!=null){
            var rows=entries.OfType<Dictionary<string,object>>().Select(entry=>new BackupRow(entry,CanRollback(entry))).ToList();
            rollbackList.ItemsSource=rows;
            if(!String.IsNullOrEmpty(selectedRollbackId))
                rollbackList.SelectedItem=rows.FirstOrDefault(x=>Core.Value(x.Entry,"id","")==selectedRollbackId);
        }
        var offset=backupScrollOffset;
        rollbackList.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler((s,e)=>{
            if(s!=rollbackList)return;
            var viewer=e.OriginalSource as ScrollViewer;
            if(offset>0&&viewer!=null&&viewer.ViewportHeight>0){
                viewer.ScrollToVerticalOffset(offset);offset=0;return;
            }
            backupScrollOffset=e.VerticalOffset;
        }));
        if(backupError.Length>0||rollbackList.Items.Count==0)r.Children.Add(T(backupError.Length>0?backupError:entries==null?"正在读取可回滚备份…":"暂未发现初始化备份或独立 CLI 历史缓存。",13,MutedBrush));
        r.Children.Add(rollbackList);
        rollbackButton=Button("回滚所选项",async()=>{var entry=SelectedRollbackEntry();if(CanRollback(entry))await Run("rollback-selected","回滚所选项",true,new Dictionary<string,object>{{"rollbackId",Core.Value(entry,"id","")}},RollbackSummary(entry));},false);
        rollbackFolderButton=Button("打开所在文件夹",()=>OpenSelectedRollbackFolder(Open),false);
        rollbackDeleteButton=Button("删除所有回滚",async()=>{
            var id=Core.Value(status,"rollbackDeleteId","");
            if(id.Length==0)return;
            var count=Core.Value(status,"rollbackDeleteCount","0");
            await Run("rollback-delete-all","删除所有回滚",true,new Dictionary<string,object>{{"rollbackId",id}},
                "将永久删除当前列表中 "+count+" 项可清理的初始化备份或独立 CLI 历史缓存。保留 "+Core.Value(status,"rollbackProtectedCount","0")+" 项受保护的 CLI，以及当前配置、对话和项目文件。运行中的 CLI 不清理。删除后无法从这些备份回滚。");
        },false);
        rollbackList.SelectionChanged+=(s,e)=>{selectedRollbackId=Core.Value(SelectedRollbackEntry(),"id","");UpdateRollbackActions();};
        UpdateRollbackActions();
        Row(r,rollbackButton,rollbackFolderButton,Button("刷新备份列表",async()=>{if(!busy&&!readingStatus&&!startupPending)await RefreshStatusQuietly();},false),rollbackDeleteButton);
        var credentials=Card("Windows 凭据","使用 Windows 向导选择备份位置或要还原的备份文件。");
        Row(credentials,
            Button("Windows 凭据备份",()=>OpenWindowsCredentialWizard("B"),false),
            Button("还原 Windows 凭据备份",()=>OpenWindowsCredentialWizard("R"),false));
    }
    void OpenWindowsCredentialWizard(string mode){
        try{
            var startInfo=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"credwiz.exe"),mode){UseShellExecute=true};
            using(Process.Start(startInfo)){}
        }catch(Exception ex){Error(ex);}
    }
    Dictionary<string,object> SelectedRollbackEntry(){
        var row=rollbackList==null?null:rollbackList.SelectedItem as BackupRow;
        return row==null?null:row.Entry;
    }
    bool CanRollback(Dictionary<string,object> entry){
        object available;
        return entry!=null&&entry.TryGetValue("available",out available)&&available is bool&&(bool)available
            &&(Core.Value(entry,"kind","")!="cli"||Core.Value(status,"runtimeMode","")=="OfficialStandalone");
    }
    void UpdateRollbackActions(){
        var entry=SelectedRollbackEntry();
        if(rollbackButton!=null)rollbackButton.IsEnabled=!busy&&!readingStatus&&backupError.Length==0&&CanRollback(entry);
        if(rollbackFolderButton!=null){
            var canOpen=Core.Value(entry,"path","").Length>0;
            rollbackFolderButton.IsEnabled=canOpen;
            rollbackFolderButton.Background=B(canOpen?"#293348":"#383838");
            rollbackFolderButton.Foreground=canOpen?TextBrush:B("#A6A6A6");
        }
        if(rollbackDeleteButton!=null){
            var canDelete=!busy&&!readingStatus&&backupError.Length==0&&Core.Value(status,"rollbackDeleteId","").Length>0;
            rollbackDeleteButton.IsEnabled=canDelete;
            rollbackDeleteButton.Background=B(canDelete?"#963E4A":"#383838");
            rollbackDeleteButton.Foreground=canDelete?TextBrush:B("#A6A6A6");
        }
    }
    void OpenSelectedRollbackFolder(Action<string> open){
        var path=Core.Value(SelectedRollbackEntry(),"path","");
        if(!Directory.Exists(path)){banner.Text="所选备份文件夹已移动或删除，请刷新备份列表。";return;}
        open(path);
    }
    static string RollbackSummary(Dictionary<string,object> entry){return "目标："+(Core.Value(entry,"kind","")=="init"?"初始化配置":"官方独立 CLI")+"\n版本："+Core.Value(entry,"version","版本未记录")+"\n备份 / 缓存时间："+Core.Value(entry,"time","未记录")+"\n位置："+Core.Value(entry,"path","")+"\n\n"+(Core.Value(entry,"kind","")=="init"?"将恢复备份中的配置、代理、全局规则和 PATH，保留当前 CLI 类型。不恢复电脑操作组件，不删除对话或已创建的工作目录。":"将恢复所选的官方独立 CLI 版本，不会降级 Microsoft Store 桌面应用。")+(entry.ContainsKey("hasThreadModels")&&Convert.ToBoolean(entry["hasThreadModels"])?"\n请使用备份时的账号恢复对话模型和思考强度，后来更改的对话会保留。":"")+"\n请先保存工作并退出 Codex；检测到仍在运行时停止，不强制结束进程。";}
    void BrowserConnection(){
        subtitle.Text="检查并按需恢复官方浏览器电脑操作组件。";
        var environment=Card("浏览器组件", "先检查组件，再用下方的测试指令打开网页。");Pair(environment,"桌面版",Core.Value(status,"desktopVersion","未检测"));Pair(environment,"组件完整性",Core.Value(browserReport,"integrity","尚未检查"));Pair(environment,"组件位置",Core.Value(browserReport,"runtime","尚未检查"));
        Row(environment,Button("检查组件",async()=>await Run("browser-check","检查浏览器组件",false),true),Button("修复组件",async()=>await Run("browser-repair","修复浏览器组件",true),false));
        environment.Children.Add(T("修复前会备份组件，再恢复官方文件。如果发现无法识别的修改，会保留文件并提醒你。",12,MutedBrush));
        var connection=Card("测试浏览器连接","使用原来的 Codex 图标打开应用后，在对话中验证浏览器控制。");Row(connection,Button("复制连接测试指令",async()=>await CopyText("请使用浏览器控制工具，新建独立测试标签页访问 https://example.com，读取页面标题和 DOM；成功后关闭本次新建的测试标签。保留我的其他 Chrome 标签页。请分别报告连接、页面读取和关闭结果。","已复制浏览器测试指令"),false));connection.Children.Add(T("浏览器使用自己的网络设置。如果打不开网页，请检查浏览器的代理。",12,MutedBrush));
    }
    void ModelSelectionRow(StackPanel panel,string label,ComboBox model,ComboBox effort){
        var titleRow=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,12,0,8)};
        titleRow.Children.Add(new Image{Source=(DrawingImage)Resources[model==parentModel?"ParentModelMark":"ChildModelMark"],Width=28,Height=28,Margin=new Thickness(0,0,8,0)});
        var heading=T(label,16,TextBrush);heading.FontWeight=FontWeights.Bold;heading.Margin=new Thickness(0);heading.VerticalAlignment=VerticalAlignment.Center;
        titleRow.Children.Add(heading);panel.Children.Add(titleRow);

        var grid=new Grid();
        var modelColumn=new ColumnDefinition{Width=new GridLength(1.3,GridUnitType.Star)};
        grid.ColumnDefinitions.Add(modelColumn);
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(164)});
        for(int index=0;index<4;index++)grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});

        bool isChild=model==childModel;
        var labels=isChild?new[]{"模型名称","思考强度",MaxConcurrentSubagentsLabel}:new[]{"模型名称","思考强度"};
        var inputs=isChild?new Control[]{model,effort,maxConcurrentSubagentsInput}:new Control[]{model,effort};
        var captions=new TextBlock[inputs.Length];
        for(int index=0;index<inputs.Length;index++){
            var input=inputs[index];
            var caption=T(labels[index],13,MutedBrush);
            captions[index]=caption;
            caption.Margin=new Thickness(0,0,12,4);
            input.Margin=new Thickness(0,0,index==2?0:12,10);
            System.Windows.Automation.AutomationProperties.SetLabeledBy(input,caption);
            Grid.SetColumn(caption,index);Grid.SetColumn(input,index);Grid.SetColumnSpan(input,1);Grid.SetRow(input,1);
            grid.Children.Add(caption);grid.Children.Add(input);
        }
        if(!isChild){
            Grid.SetColumn(coverThreads,2);Grid.SetRow(coverThreads,1);
            coverThreads.Margin=new Thickness(0,0,0,10);
            grid.Children.Add(coverThreads);
        }
        grid.SizeChanged+=(s,e)=>{
            if(!e.WidthChanged)return;
            bool compact=e.NewSize.Width<505;
            if(!isChild)Grid.SetRow(coverThreads,compact?3:1);
            modelColumn.Width=new GridLength(compact?0:1.3,GridUnitType.Star);
            Grid.SetColumnSpan(captions[0],compact?3:1);
            Grid.SetColumnSpan(model,compact?3:1);
            model.Margin=new Thickness(0,0,compact?0:12,10);
            for(int index=1;index<inputs.Length;index++){
                Grid.SetRow(captions[index],compact?2:0);
                Grid.SetRow(inputs[index],compact?3:1);
            }
        };
        panel.Children.Add(grid);
        if(isChild)panel.Children.Add(maxConcurrentSubagentsError);
    }
    void VerifyMaintenanceModes(){
        foreach(var mode in new[]{"DesktopNative","OfficialStandalone","Unknown"}){
            status=new Dictionary<string,object>{{"runtimeMode",mode}};Navigate("CLI 管理");UpdateLayout();
            var buttons=InitializationFlowTests.Descendants<Button>(content).Select(x=>Convert.ToString(x.Content)).ToArray();foreach(var label in new[]{"安装 / 修复保护","更新官方独立 CLI","更新桌面版原生CLI","诊断助手","卸载启动保护"})if(!buttons.Contains(label))throw new InvalidDataException("CLI action missing: "+label);
            if(buttons.Contains("重新检测 CLI")!=(mode=="Unknown"))throw new InvalidDataException("CLI status action mismatch");
            if(mode!="Unknown"&&!officialCliAutoUpdateEnabled.HasValue&&!buttons.Contains("重新检测自动更新"))throw new InvalidDataException("Auto-update status cannot be rechecked");
            repairTab=4;Navigate("连接与修复");if(!InitializationFlowTests.Descendants<Button>(content).Any(x=>Convert.ToString(x.Content)=="清理已废弃配置"))throw new InvalidDataException("Config cleanup missing");
            repairTab=3;Navigate("连接与修复");if(!InitializationFlowTests.Descendants<Button>(content).Any(x=>Convert.ToString(x.Content)=="修复桌面启动组件"))throw new InvalidDataException("Startup repair missing");
        }
        diagnosticAdvice=DiagnosticAdvice.Build(null,1,"[ERROR] proxy connection refused");repairTab=0;Navigate("连接与修复");if(!InitializationFlowTests.Descendants<TextBlock>(content).Any(x=>x.Text.Contains("建议怎么做")))throw new InvalidDataException("Diagnostic advice missing");diagnosticAdvice="";repairTab=1;status=null;wizard=0;configurationTab=2;Navigate("初始化");
        if(parentModel.Parent!=parentEffort.Parent||childModel.Parent!=childEffort.Parent||parentModel.Parent==childModel.Parent)throw new InvalidDataException("Model controls no longer grouped");
        parentModel.ApplyTemplate();var popup=(System.Windows.Controls.Primitives.Popup)parentModel.Template.FindName("PART_Popup",parentModel);var popupScroll=((Border)popup.Child).Child as SmoothScrollViewer;if(popupScroll==null)throw new InvalidOperationException("Model dropdown scrolling is not smooth");double itemsHeight=10;foreach(var id in ModelCatalog.Preset().Models.Keys){var item=new ComboBoxItem{Content=id,Style=(Style)Resources["KitComboItem"]};item.Measure(new Size(320,Double.PositiveInfinity));itemsHeight+=item.DesiredSize.Height;if(item.FontSize!=12.5)throw new InvalidOperationException("Dropdown font was not compact");}if(itemsHeight<=0||popupScroll.MaxHeight<=0)throw new InvalidOperationException("Preset dropdown scrolling is unavailable");
    }
    TextBlock updatePageDescription,updatePageNotes;
    Button updatePageDownload;
    void RefreshUpdatePage(){
        if(page!="更新与下载"||updatePageDescription==null)return;
        updatePageDescription.Text=update==null?"尚未查到最新版本，可点击「检查更新」。":"GitHub 最新版本  v"+Core.Value(update,"version","未知");
        var newer=update!=null&&new Version(Core.Value(update,"version","0.0.0"))>new Version(Core.Version);updatePageNotes.Text=newer?Core.Value(update,"notes","有新版本可用。"):"";updatePageNotes.Visibility=updatePageDownload.Visibility=newer?Visibility.Visible:Visibility.Collapsed;
    }
    void Updates() {
        subtitle.Text="检查新版本，选择适合当前网络的下载方式。";
        var p=Card("当前本地版本  v"+OperationRecord.BuildVersion,update==null?"打开工具时会检查新版本，也可手动检查。":"GitHub 最新版本  v"+Core.Value(update,"version","未知"));
        Row(p,Button("检查更新",async()=>await CheckUpdates(false),true),Button("打开版本发布页 ↗",()=>Open("https://github.com/"+Core.Repository+"/releases"),false));
        updatePageDescription=p.Children.OfType<TextBlock>().First();updatePageNotes=T("",14,Accent);updatePageDownload=Button("下载并更新",async()=>await InstallUpdate(),true);p.Children.Add(updatePageNotes);p.Children.Add(updatePageDownload);RefreshUpdatePage();
        var networkCard=Card("GitHub 下载加速","官方下载较慢时，工具会尝试更快的镜像。下载使用你已设置的代理。");
        networkCard.Children.Add(githubMirrors);networkCard.Children.Add(T("自定义镜像地址（可选，需以 https:// 开头）",12,MutedBrush));networkCard.Children.Add(githubCustomMirror);
        var order=T("顺序：官方 → 自定义 → 内置 10 个镜像",12,MutedBrush);order.Margin=new Thickness(0,10,0,6);networkCard.Children.Add(order);
        networkCard.Children.Add(T("内置站点："+GitHubTransfer.BuiltInMirrorNames,12,MutedBrush));
        Row(networkCard,Button("保存下载设置",()=>{try{if(preview){banner.Text="设计预览不会保存下载设置。";return;}NetworkOptions().Save(Core.NetworkSettingsPath);networkSettingsError="";banner.Text="GitHub 下载设置已保存";}catch(Exception ex){Error(ex);}},true));
        if(networkSettingsError.Length>0)networkCard.Children.Add(T(networkSettingsError,12,MutedBrush));
        githubViewport.SetText(githubLogText);var downloadDetails=new StackPanel();downloadDetails.Children.Add(githubLogView);Row(downloadDetails,Button("回到最新下载记录",()=>githubViewport.Latest(),false));networkCard.Children.Add(new Expander{Header="下载与测速记录",Content=downloadDetails,IsExpanded=githubLogText.Length>0});
        Card("更新如何进行","打开工具时会检查新版本。点击右下角的更新按钮后，工具会下载并检查文件，然后重新打开新版。\n暂时连不上 GitHub 时，仍可使用本地功能。");
    }
    bool copyingClipboard;
    internal Action<string> ClipboardWriter=text=>Clipboard.SetDataObject(new DataObject(DataFormats.UnicodeText,text),true);
    internal Func<int,Task> ClipboardDelay=Task.Delay;
    async Task CopyText(string text,string success="已复制"){if(copyingClipboard){banner.Text="正在复制，请稍候…";return;}copyingClipboard=true;try{var result=await ClipboardCopy.Copy(text,ClipboardWriter,ClipboardDelay);banner.Text=result.Success?success:result.Message;}finally{copyingClipboard=false;}}
    void LogsPage(){
        subtitle.Text="向上滚动可查看之前的记录，回到底部继续跟随。";
        var viewed=VisibleRecord();
        var p=Card(viewed!=null?viewed.title:operationTitle.Length>0?operationTitle:"执行日志",viewed==null&&operationTitle.Length==0?"暂无操作记录。检查状态或执行任务后，日志会显示在这里。":"可复制当前记录，也可打开文件夹查看历史日志。");
        AddLogHistory(p);
        p.Children.Add(log);
        var clear=Button("清除日志",RequestClearLogs,false);
        clear.Background=MorandiTheme.Danger;
        clear.Foreground=Brushes.White;
        var header=(DockPanel)p.Children[0];
        clear.Margin=new Thickness(8,0,0,0);clear.Padding=new Thickness(10,5,10,5);
        DockPanel.SetDock(clear,Dock.Right);header.Children.Insert(0,clear);
        Row(p,LatestLogButton(),Button(showRawLog?"查看中文日志":"查看原始日志",()=>{showRawLog=!showRawLog;if(viewedLogRecord!=null)viewedLogRecord.ShowRaw=showRawLog;UpdateLogView();Navigate("日志");},false),
            Button("打开日志目录",()=>Open(Core.Logs),false),
            Button("复制日志",async()=>await CopyText(LogToCopy(),"已复制当前显示的日志"),false),
            Button("复制反馈信息",async()=>await CopyText(FeedbackText(),"已复制版本、操作和日志"),false));
    }
    Button LatestLogButton(){return Button("回到最新日志",()=>{var expander=log.Parent as Expander;if(expander!=null)expander.IsExpanded=true;logViewport.Latest();},false);}
    string LogToCopy(){return log.Text.Length>0?log.Text:"尚无日志";}
    void UpdateLogView(){DisplayOperationLog();}
    string TranslateLogLine(string value){string translated;if(!localizedLines.TryGetValue(value,out translated)){translated=DesktopLocalization.TranslateLine(value);localizedLines[value]=translated;}return translated;}
    bool Confirm(string title,string message) { return CreateActionDialog(title,message,true).ShowDialog()==true; }
    void Error(Exception ex) { var message=DesktopLocalization.ExceptionText(ex);banner.Text=message;RecordUiError(ex,true);CreateActionDialog("操作未完成",message,false).ShowDialog(); }
    void RecordUiError(Exception ex,bool select) {
        try{var path=Path.Combine(Core.Logs,"ui-"+Guid.NewGuid().ToString("N")+".log");File.WriteAllText(path,ex.ToString(),new UTF8Encoding(false));DesktopLocalization.SaveChineseLog(path,DesktopLocalization.ExceptionText(ex));if(select){BeginRecord(Path.GetFileNameWithoutExtension(path),"操作错误",path,false);lastLog=path;rawLogText=File.ReadAllText(path,Encoding.UTF8);rawDiagnosticText=rawLogText;chineseLogText=DesktopLocalization.ExceptionText(ex);showRawLog=false;operationTitle="操作错误";UpdateRecordText();FinishRecord("failed",chineseLogText);UpdateLogView();}}catch{}
    }
    void Open(string target) { try{Process.Start(new ProcessStartInfo(target){UseShellExecute=true});}catch(Exception ex){Error(ex);} }
    string Impact(string op) {
        switch(op) {
            case "cua-repair":return "检查并修复官方桌面应用的 电脑操作组件，修复前单独备份。";
            case "proxy":return "更新当前用户 Codex 的代理配置："+ProxySummary()+"。已开启的远控转发将同步新上游；取消勾选代理并保存会同时关闭转发。";
            case "config-cleanup":return "先备份用户配置、profile 及所选项目配置，再仅移除 features.code_mode_tool_description_first 和 features.guardianv2.thread_context 的可靠布尔赋值。复杂写法保留并提示。不会重置配置或关闭 Codex；session-flags 警告需单独处理。";
            case "init-rollback":return "恢复最新初始化备份，可能停止 Codex 进程。电脑操作组件和已创建的工作目录不在此回滚范围内。";
            case "guard-uninstall":return "移除保护器管理的登录任务和启动入口，保留当前 CLI 选择。";
            case "official-cli-update":return "更新官方独立 CLI 组件，保留保存的 CLI 选择；不安装启动保护或登录任务。请先退出 Codex。";
            case "desktop-update":return "通过 winget 更新官方 Microsoft Store 桌面版（含原生 CLI），最长等待 20 分钟；不自动重启。请先退出 Codex。";
            case "desktop-core-repair":return "请先保存工作并彻底退出 Codex。将核对当前官方桌面版，若当前版本的用户目录缺失，则复制并逐项校验四个启动组件。若目录已有异常文件、版本变化或无法识别，操作会停止，不会强制结束任务或覆盖已有目录。完成后仍需启动 Codex 验证。";
            case "browser-check":return "只读校验当前官方浏览器组件。打开 Chrome 的效果可在对话里测试。";
            case "browser-repair":return "请先退出 Codex；备份并恢复当前官方浏览器组件。已识别的旧代理补丁会恢复为官方原始入口，未知入口修改保留并提示。";
            case "guard-update":return "从官方渠道下载并更新保护器管理的 CLI。请先关闭 Codex 桌面应用。";
            default:return "安装或修复当前用户的启动保护与登录自动维护任务。";
        }
    }
    int statusDone;
    bool receivedStatus;
    async Task<int> RunWithLog(string op,string id,string disk,int proxy,bool protect,Dictionary<string,object> options){
        if(op=="status"){
            var reading=StartOverviewRead(lastLog);
            await FollowLog(reading);
            if(reading.Result==0&&!receivedStatus)throw new InvalidDataException("未能读取配置结果，请查看日志后重试。");
            return reading.Result;
        }
        using(var process=StartOperation(op,id,disk,proxy,protect,options)){
            await FollowLog(Task.Run(()=>process.WaitForExit()));
            return process.ExitCode;
        }
    }
    async Task FollowLog(Task exit){
        while(await Task.WhenAny(exit,Task.Delay(300))!=exit){
            ReadLog();
            UpdateStageView();
        }
        await exit;
        logInputComplete=true;
        ReadLog();
        UpdateStageView();
    }
    async Task Run(string op,string title,bool confirm,Dictionary<string,object> extraOptions=null,string confirmationText=null){
        if(browserToolsPreview){banner.Text="浏览器工具预览 · 可在初始化中体验新流程";return;}
        if(startupPending){banner.Text="正在检查本机环境，请稍后再试。";return;}
        if(busy){banner.Text="请等待当前操作完成。";return;}
        var refreshStatus=false;var initialize=op=="initialize";var showInitializationResult=false;var initCancelled=false;var initBrowserRepair=false;var initExitCode=1;var initError="";
        if(initialize){initializationSummary="";initializationState="";initializationDesktopUpdatePending=false;initializationDesktopReport=null;progressReadLine=-1;}
        try {
            var configOperation=op=="config-check"||op=="config-cleanup";var coreOperation=op=="desktop-core-check"||op=="desktop-core-repair";
            var localOperation=LocalOperation(op);
            var request=initialize?(initializationRequest??new InitializationRequest(Drive(),Port(),guard.IsChecked==true,extraOptions??Options())):null;
            int proxy=initialize?request.Port:localOperation?0:Port();string disk=initialize?request.Drive:Environment.SystemDirectory.Substring(0,1);
            var options=initialize?request.Options():configOperation?new Dictionary<string,object>{{"projectPath",compatibilityProjectPath},{"proxyHost",Core.DefaultProxyHost}}:localOperation?new Dictionary<string,object>{{"proxyHost",Core.DefaultProxyHost}}:op=="relay-enable"?new Dictionary<string,object>{{"proxyHost",ProxyHost()}}:ProxyOptions();
            if(extraOptions!=null)foreach(var pair in extraOptions)options[pair.Key]=pair.Value;
            bool initGuard=initialize?request.Guard:false;if(initialize){lastInitializationPort=proxy;lastInitializationDrive=disk;lastInitializationGuard=initGuard;}
            if(op=="relay-enable" && proxy==0)throw new InvalidOperationException("请先勾选上方的代理配置并选择端口。");
            if(op=="relay-enable")confirmationText="使用当前代理 "+new System.Net.IPEndPoint(System.Net.IPAddress.Parse(Core.Value(options,"proxyHost",Core.DefaultProxyHost)),proxy)+" 添加 chatgpt.com 的系统 hosts 映射，并安装随 Windows 启动的 CodexInitKitRelay 服务。关闭工具后继续转发，可在此关闭并移除。";
            if(confirm && !Confirm(title,confirmationText??Impact(op)))return;
            if(initialize||op=="status"||op=="official-cli-update"||op=="rollback-selected")CancelModelRefresh();
            if(configOperation)compatibilityAdvice="";
            if(coreOperation)desktopCoreAdvice="";
            if(initialize){lastInitializationOptions=new Dictionary<string,object>(options);lastInitializationOptions.Remove("allowCloseRunningApp");lastInitializationOptions.Remove("closeApprovedProcesses");lastInitializationOptions.Remove("deferDesktopComponents");incompleteInitializationStages=new string[0];initBrowserRepair=Convert.ToBoolean(options["browserRepair"]);initializationProgress.Reset(options,initGuard);initializationStarted=DateTime.UtcNow;}
            statusRequest++;readingStatus=false;busy=true; activeOperation=op; operationTitle=title; banner.Text=title+" · 正在启动"; progress.BeginAnimation(ProgressBar.ValueProperty,null);
            progress.Value=0;statusDone=-1;receivedStatus=false;statusPercent.Visibility=op=="status"?Visibility.Visible:Visibility.Collapsed;
            progress.IsIndeterminate=op!="status"&&Motion.Enabled(preview);operationActivity.Visibility=Visibility.Visible;operationActivity.State="running";
            if(initialize&&page=="初始化"&&wizard==2)Navigate("初始化");
            UpdateBusyControls();
            if(op=="doctor"){diagnosisContext=null;diagnosticAdvice="";}
            if(op=="model-network-check")modelNetworkReport=null;
            var id=Guid.NewGuid().ToString("N"); lastLog=OperationLogPath(id);BeginRecord(id,title,lastLog,initialize);rawLogText="";rawDiagnosticText="";chineseLogText="";localizedLines.Clear();showRawLog=false;logInputComplete=false;lastLogSize=-1;parsedLineCount=parsedLogLength=0;logViewport.Reset();
            var exitCode=await RunWithLog(op,id,disk,proxy,op=="initialize"&&initGuard,options);
            FinishRecord(exitCode==0?"complete":exitCode==2?"partial":"failed",initialize?initializationSummary:chineseLogText); progress.IsIndeterminate=false;
            if(configOperation){if(compatibilityAdvice.Length==0)compatibilityAdvice=chineseLogText;banner.Text=exitCode==0?"配置检查完成 · 文件结果已显示；会话参数警告需单独验证":"配置处理未全部完成 · 请查看结果和日志";progress.Value=100;repairTab=4;Navigate("连接与修复");}
            else if(coreOperation){if(desktopCoreAdvice.Length==0)desktopCoreAdvice=chineseLogText;banner.Text=exitCode==0?"桌面启动组件检查完成 · 请查看结果":"桌面启动检查或修复未完成 · 请查看原因";progress.Value=100;repairTab=3;Navigate("连接与修复");if(exitCode!=0&&!preview)MessageBox.Show(this,desktopCoreAdvice,title,MessageBoxButton.OK,MessageBoxImage.Warning);}
            else if(op=="doctor"){diagnosticAdvice=DiagnosticAdvice.Build(diagnosisContext,exitCode,rawDiagnosticText);var completed=exitCode==0||DiagnosticAdvice.CompletedReport(rawDiagnosticText);banner.Text=completed?"诊断完成 · 已生成操作建议":"诊断未完成 · 已生成排查建议";if(completed)progress.Value=100;repairTab=0;Navigate("连接与修复");if(!preview)CreateDiagnosticDialog().ShowDialog();}
            else if(op=="relay-enable"||op=="relay-disable"){
                banner.Text=exitCode==0?title+"完成":title+"未完成 · 查看日志";
                if(page=="初始化")Navigate(page);
                else {repairTab=0;Navigate("连接与修复");}
                if(exitCode!=0&&!preview)MessageBox.Show(this,chineseLogText,title,MessageBoxButton.OK,MessageBoxImage.Warning);
            }
            else if(op=="proxy"){
                if(page=="连接与修复")Navigate(page);
                if(exitCode==0){progress.Value=100;banner.Text="代理配置已保存";}
                else {
                    banner.Text=exitCode==2?"代理已保存，远控转发同步未完成":"代理配置未完成";
                    if(!preview)MessageBox.Show(this,chineseLogText,title,MessageBoxButton.OK,MessageBoxImage.Warning);
                }
            }
            else if(op=="model-network-check"){banner.Text=exitCode==0?"已保存配置的模型线路检查完成":"已保存配置的模型线路检查未通过；请查看日志";progress.Value=100;repairTab=0;Navigate("连接与修复");}
            else if(op.StartsWith("browser-")){banner.Text=exitCode==0?"浏览器组件已检查 · 可在对话里测试连接":"浏览器操作未完成 · 可查看原因后单独重试";progress.Value=100;Navigate("连接与修复");}
            else if(initialize){initExitCode=exitCode;showInitializationResult=true;banner.Text=initExitCode==0?"初始化完成 · 日志已保存":initExitCode==2?"初始化部分完成 · 请重试未完成项目":"初始化未完成 · 请查看日志";if(initExitCode==0||initExitCode==2)progress.Value=100;refreshStatus=true;}
            else if(exitCode!=0) { banner.Text=title+"未完成 · 退出码 "+exitCode+" · 查看日志了解原因"; if(op!="status")MessageBox.Show(this,banner.Text,title,MessageBoxButton.OK,MessageBoxImage.Warning); }
            else {progress.Value=100;banner.Text=title+"完成 · 日志已保存"; if(op=="status" && (page=="概览"||page=="CLI 管理"))Navigate(page); if(!preview&&(op.StartsWith("guard-")||op=="desktop-update"||op=="official-cli-update"))refreshStatus=true;}
        } catch(System.ComponentModel.Win32Exception ex) {
            if(ex.NativeErrorCode==1223){FinishRecord("cancelled","已取消管理员授权，未开始执行。");banner.Text="已取消管理员授权，未开始执行。";if(initialize){initCancelled=true;showInitializationResult=true;}}
            else if(initialize){initError=DesktopLocalization.ExceptionText(ex);banner.Text="初始化未完成 · 请查看日志";RecordUiError(ex,false);showInitializationResult=true;}
            else {FinishRecord("failed",DesktopLocalization.ExceptionText(ex));Error(ex);}
        } catch(Exception ex) {
            if(initialize){initError=DesktopLocalization.ExceptionText(ex);banner.Text="初始化未完成 · 请查看日志";RecordUiError(ex,false);showInitializationResult=true;}
            else {FinishRecord("failed",DesktopLocalization.ExceptionText(ex));Error(ex);}
        }
        finally {busy=false;activeOperation="";statusPercent.Visibility=Visibility.Collapsed;operationActivity.State="pending";operationActivity.Visibility=Visibility.Collapsed;progress.IsIndeterminate=false;if(op=="status"&&status==null){cliDetectionComplete=true;UpdateCliDetectionHint();}if(initialize)initializationRequest=null;UpdateBusyControls();}
        if(showInitializationResult){if(!initCancelled&&initExitCode==0&&initializationProgress.Outcome.Length==0){initExitCode=2;initError="未收到完整的执行摘要，未确认的步骤需检查后重试。";}RecoverInitializationResult(initExitCode,initError,initCancelled);initializationState=initCancelled?"cancelled":initExitCode==0?"complete":initExitCode==2?"partial":"failed";FinishRecord(initializationState,String.IsNullOrWhiteSpace(initError)?initializationSummary:initError);wizard=2;Navigate("初始化");RestoreInitializationWindow();if(!ShowInitializationResult(initExitCode,initError,initCancelled,initBrowserRepair))RestoreInitializationWindow();}
        if(op=="status"&&receivedStatus)RefreshModelsInBackground();
        if(!preview&&(refreshStatus||op=="rollback-selected"||op=="rollback-delete-all"||page=="备份与回滚"))
            await RefreshStatusQuietly();
    }
    void ReadLog() {
        if(!File.Exists(lastLog))return;
        string text;
        using(var fs=new FileStream(lastLog,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)){
            if(!logInputComplete&&lastLogSize==fs.Length&&rawLogText.Length>0)return;
            using(var reader=new StreamReader(fs,Encoding.UTF8)){
                text=reader.ReadToEnd();
                lastLogSize=fs.Position;
            }
        }
        // Only complete lines have effects. A new read may finish a partial UTF-8 line.
        int end=logInputComplete?text.Length:text.LastIndexOf('\n')+1;
        bool append=parsedLogLength>0&&parsedLogLength<=end&&parsedLogLength<=rawLogText.Length
            &&String.CompareOrdinal(text,0,rawLogText,0,parsedLogLength)==0;
        if(!append){parsedLogLength=parsedLineCount=0;progressReadLine=-1;}
        if(append&&end==parsedLogLength&&text==rawLogText)return;
        rawLogText=text;
        var display=new StringBuilder(append?chineseLogText:"");
        var diagnostic=new StringBuilder(append?rawDiagnosticText:"");
        int start=parsedLogLength;
        while(start<end){
            int stop=text.IndexOf('\n',start);
            if(stop<0)stop=end;
            string line=text.Substring(start,stop-start).TrimEnd('\r');
            int index=parsedLineCount++;
            start=stop+1;
            if(line.StartsWith("@@NETWORK_RESULT@@")){try{var networkResult=Core.ReadJson(line.Substring("@@NETWORK_RESULT@@".Length).Trim());modelNetworkReport=networkResult;display.AppendLine(Core.Value(networkResult,"summary","模型线路检查结果已更新"));}catch{display.AppendLine("模型线路检查结果无法读取，请查看原始日志。");}}
            else if(line.StartsWith("@@BROWSER@@")){try{browserReport=Core.ReadJson(line.Substring(11).Trim());foreach(var item in new[]{new[]{"integrity","组件完整性"}})display.AppendLine(item[1]+"："+DesktopLocalization.TranslateText(Core.Value(browserReport,item[0],"未检查")));}catch{display.AppendLine("浏览器结果无法读取。");}}
            else if(line.StartsWith("@@INIT_RESULT@@")){
                try{
                    if(index>progressReadLine){
                        var result=Core.ReadJson(line.Substring(15).Trim());
                        initializationProgress.Finish(result);
                        initializationSummary=initializationProgress.Summary;
                        initializationDesktopReport=result;
                        initializationDesktopUpdatePending=IsDesktopUpdatePending(result);
                        incompleteInitializationStages=InitializationProgress.ResultSteps(result).Where(x=>Core.Value(x,"state","")=="incomplete").Select(x=>Core.Value(x,"stageId","")).Where(x=>x.Length>0).ToArray();
                        initializationState=initializationProgress.Outcome;
                        progressReadLine=index;
                    }
                    display.AppendLine(initializationSummary);
                }catch{display.AppendLine("初始化结果无法读取。");}
            }
            else if(line.TrimEnd('\r')=="@@CLI_AUTO_UPDATE@@1"||line.TrimEnd('\r')=="@@CLI_AUTO_UPDATE@@0"){bool enabled=line.TrimEnd().EndsWith("1"); SetOfficialCliAutoUpdateState(enabled);display.AppendLine(OfficialCliAutoUpdate.Label+(enabled?"已启用":"已停用"));}
            else if(line.StartsWith("@@CONFIG_COMPAT@@")){try{compatibilityAdvice=DesktopLocalization.TranslateText(Core.Value(Core.ReadJson(line.Substring(17).Trim()),"summary",""),true);}catch{display.AppendLine("配置检查结果无法读取，请查看详细日志。");}}
            else if(line.StartsWith("@@DESKTOP_CORE@@")){try{var report=Core.ReadJson(line.Substring("@@DESKTOP_CORE@@".Length).Trim());desktopCoreAdvice=DesktopLocalization.TranslateText(Core.Value(report,"summary",""),true)+"\n桌面版本："+Core.Value(report,"version","未检测")+"\n近期日志："+DesktopLocalization.TranslateText(Core.Value(report,"signal","未检查"))+"\n组件目录："+Core.Value(report,"target","未检测");display.AppendLine(desktopCoreAdvice);}catch{display.AppendLine("桌面启动检查结果无法读取，请查看详细日志。");}}
            else if(line.StartsWith("@@READ@@")&&activeOperation=="status"){
                var read=Core.ReadJson(line.Substring(8).Trim());
                int done=Convert.ToInt32(read["done"]);
                if(done>statusDone){
                    statusDone=done;
                    Motion.Progress(progress,done*20,preview);
                    banner.Text=Core.Value(read,"title","正在读取配置");
                }
                display.AppendLine(Core.Value(read,"title","正在读取配置"));
            }
            else if(line.StartsWith("@@STATUS@@")) {try{ApplyStatus(Core.ReadJson(line.Substring(10).Trim()));receivedStatus=true;}catch{display.AppendLine("状态输出格式无效，请查看原始日志。");} }
            else if(line.StartsWith("@@DIAGNOSIS@@")){try{diagnosisContext=Core.ReadJson(line.Substring(13).Trim());}catch{display.AppendLine("未能读取组件检查结果；建议将依据诊断输出生成。");}}
            else if(line.StartsWith("@@PROGRESS@@")) {try{var p=Core.ReadJson(line.Substring(12).Trim());if(activeOperation=="initialize"&&index>progressReadLine){initializationProgress.Apply(p);progressReadLine=index;}banner.Text=ProgressTitle(Core.Value(p,"title",operationTitle));int step,total;if(int.TryParse(Core.Value(p,"step","0"),out step)&&int.TryParse(Core.Value(p,"total","0"),out total)&&total>1){progress.IsIndeterminate=false;progress.Value=100.0*Math.Max(0,step-1)/total;}display.AppendLine(banner.Text);}catch{display.AppendLine("阶段输出格式无效，请查看原始日志。");} }
            else {diagnostic.AppendLine(line);display.AppendLine(TranslateLogLine(line));}
        }
        parsedLogLength=end;
        rawDiagnosticText=diagnostic.ToString();chineseLogText=display.ToString();
        try{DesktopLocalization.SaveChineseLog(lastLog,chineseLogText);}catch{if(!preview)banner.Text="中文日志暂时无法保存；原始日志仍可查看。";}
        UpdateRecordText();UpdateLogView();
    }
    void VerifyChineseLogs(){
        var directory=Path.Combine(Path.GetTempPath(),"CodexKit-log-ui-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
        try{
            lastLog=Path.Combine(directory,"fixture.log");rawLogText="";chineseLogText="";showRawLog=false;logInputComplete=false;
            var original="[FAIL] Codex is running. Save work and fully exit before continuing.\n"+DiagnosticAdvice.AsciiFixture+"\n@@INIT_RESULT@@{\"state\":\"partial\",\"summary\":\"更新桌面版：Desktop update requires restart or is still pending; dependent repairs were paused.\"}\n";
            File.WriteAllText(lastLog,original,new UTF8Encoding(false));ReadLog();
            if(!log.Text.Contains("保存工作并彻底退出")||!initializationSummary.Contains("依赖该版本的修复已暂停")||!rawDiagnosticText.Contains("HTTPS fallback"))throw new InvalidDataException("Localized UI or raw diagnostic input was lost");
            if(File.ReadAllText(lastLog,Encoding.UTF8)!=original||File.ReadAllText(DesktopLocalization.ChineseLogPath(lastLog),Encoding.UTF8)!=chineseLogText)throw new InvalidDataException("Chinese log persistence changed the raw log");
            Navigate("日志");var panel=(StackPanel)((Border)content.Children[0]).Child;var toggle=panel.Children.OfType<WrapPanel>().SelectMany(x=>x.Children.OfType<Button>()).First(x=>Convert.ToString(x.Content)=="查看原始日志");
            toggle.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));if(log.Text!=original||LogToCopy()!=original)throw new InvalidDataException("Raw log view or copy is not exact");
            panel=(StackPanel)((Border)content.Children[0]).Child;toggle=panel.Children.OfType<WrapPanel>().SelectMany(x=>x.Children.OfType<Button>()).First(x=>Convert.ToString(x.Content)=="查看中文日志");toggle.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));if(LogToCopy()!=chineseLogText||showRawLog)throw new InvalidDataException("Chinese view did not restore");
            File.WriteAllText(lastLog,original+"@@DESKTOP_CORE@@{",new UTF8Encoding(false));ReadLog();if(chineseLogText.Contains("桌面启动检查结果无法读取"))throw new InvalidDataException("Partial streaming record was treated as failure");
            var completeLines=parsedLineCount;
            File.AppendAllText(lastLog,"\"summary\":\"测试通过\"}\r\n日志末尾",new UTF8Encoding(false));ReadLog();
            if(!desktopCoreAdvice.Contains("测试通过")||chineseLogText.Contains("日志末尾")||parsedLineCount!=completeLines+1)throw new InvalidDataException("Split record was missed or parsed twice");
            logInputComplete=true;ReadLog();
            if(!chineseLogText.EndsWith("日志末尾"+Environment.NewLine)||parsedLineCount!=completeLines+2)throw new InvalidDataException("Unterminated log line was lost at completion");
            File.WriteAllText(lastLog,"[FAIL] Missing file: 中文目录\\codex.exe",new UTF8Encoding(false));logInputComplete=true;ReadLog();if(!chineseLogText.Contains("缺少文件")||!chineseLogText.Contains("中文目录\\codex.exe"))throw new InvalidDataException("Final non-newline message was omitted");
        }finally{lastLog="";rawLogText="";rawDiagnosticText="";chineseLogText="";localizedLines.Clear();showRawLog=false;logInputComplete=false;lastLogSize=-1;parsedLineCount=parsedLogLength=0;desktopCoreAdvice="";initializationSummary="";Directory.Delete(directory,true);UpdateLogView();}
    }
    void PumpLogLayout(){
        var root=(FrameworkElement)Content;var width=root.ActualWidth>0?root.ActualWidth:Width;var height=root.ActualHeight>0?root.ActualHeight:Height;root.Measure(new Size(width,height));root.Arrange(new Rect(0,0,width,height));root.UpdateLayout();
        var frame=new DispatcherFrame();
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>frame.Continue=false));Dispatcher.PushFrame(frame);root.UpdateLayout();
    }
    void VerifyRollbackSelection(){
        var folder=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"CodexKit-rollback-"+Guid.NewGuid().ToString("N"))).FullName;
        var entries=new object[]{new Dictionary<string,object>{{"id",new string('a',64)},{"kind","init"},{"version","备份工具 v2.2.4"},{"time","2026-11-01 14:00:00"},{"available",true},{"path",folder}},new Dictionary<string,object>{{"id",new string('b',64)},{"kind","cli"},{"version","0.165.0"},{"time","2026-10-30 12:00:00"},{"available",true},{"path",Path.Combine(folder,"missing")}},new Dictionary<string,object>{{"id",new string('c',64)},{"kind","cli"},{"available",false},{"path",folder}}};
        try{
            status=new Dictionary<string,object>{{"runtimeMode","DesktopNative"},{"rollbackEntries",entries},{"rollbackDeleteId",new string('a',64)},{"rollbackDeleteCount",3}};selectedRollbackId="";Navigate("备份与回滚");
            if(rollbackList.Items.Count!=3||rollbackButton.IsEnabled||rollbackFolderButton.IsEnabled||!rollbackDeleteButton.IsEnabled||
               ((SolidColorBrush)rollbackFolderButton.Background).Color!=((SolidColorBrush)MorandiTheme.Disabled).Color)throw new InvalidDataException("Rollback actions did not reflect the empty selection");
            rollbackList.SelectedIndex=0;if(!rollbackButton.IsEnabled||!rollbackFolderButton.IsEnabled||selectedRollbackId!=new string('a',64)||
               ((SolidColorBrush)rollbackFolderButton.Background).Color==((SolidColorBrush)MorandiTheme.Disabled).Color)throw new InvalidDataException("Rollback selection was not retained");
            string opened=null;OpenSelectedRollbackFolder(path=>opened=path);if(opened!=folder)throw new InvalidDataException("Open backup folder did not resolve the selected path");
            var summary=RollbackSummary((Dictionary<string,object>)entries[0]);if(!summary.Contains("2026-11-01 14:00:00")||!summary.Contains("2.2.4")||!summary.Contains("不删除对话"))throw new InvalidDataException("Rollback confirmation lacks its exact target or impact");
            Navigate("备份与回滚");if(rollbackList.SelectedIndex!=0||!rollbackButton.IsEnabled)throw new InvalidDataException("Returning to maintenance lost the rollback selection");
            rollbackList.SelectedIndex=1;if(rollbackButton.IsEnabled)throw new InvalidDataException("Desktop native mode allowed standalone CLI rollback");
            status["runtimeMode"]="OfficialStandalone";Navigate("备份与回滚");
            if(!rollbackButton.IsEnabled)throw new InvalidDataException("Standalone CLI version rollback was disabled within the same type");
            summary=RollbackSummary((Dictionary<string,object>)entries[1]);if(!summary.Contains("0.165.0")||!summary.Contains("不会降级 Microsoft Store"))throw new InvalidDataException("CLI rollback confirmation misstates its scope");
            OpenSelectedRollbackFolder(path=>{throw new InvalidDataException("Missing backup directory was opened");});
            if(!banner.Text.Contains("请刷新备份列表"))throw new InvalidDataException("Missing backup folder was not reported");
            rollbackList.SelectedIndex=2;if(rollbackButton.IsEnabled||!rollbackFolderButton.IsEnabled)throw new InvalidDataException("Incomplete backup could not be inspected independently of rollback");
            status=new Dictionary<string,object>();Navigate("备份与回滚");if(rollbackList.Items.Count!=0||rollbackButton.IsEnabled||rollbackFolderButton.IsEnabled||rollbackDeleteButton.IsEnabled)throw new InvalidDataException("Empty backup list enabled actions");
            foreach(var mode in new[]{"DesktopNative","OfficialStandalone"})foreach(int width in new[]{800,940,1120}){
                status=new Dictionary<string,object>{{"runtimeMode",mode}};Navigate("概览");var root=(FrameworkElement)Content;root.Measure(new Size(width,720));root.Arrange(new Rect(0,0,width,720));root.UpdateLayout();
                var guide=InitializationFlowTests.Descendants<Button>(content).Single(x=>x.Name=="OfficialCliGuide");
                if((guide.Visibility==Visibility.Visible)!=(mode=="DesktopNative"))throw new InvalidDataException("CLI guide does not match the saved mode");
                var hero=(StackPanel)((Grid)((Border)content.Children[0]).Child).Children[0];var notice=hero.Children.OfType<TextBlock>().FirstOrDefault(x=>x.Name=="DataPreservationNotice");var label=notice;var actions=hero.Children.OfType<Grid>().First();var start=actions.Children.OfType<Button>().First();
                if(label==null||label.Text!="初始化会保留你的对话和项目文件"||label.Foreground!=MutedBrush||Convert.ToString(notice.ToolTip)!="初始化会备份并重建配置，保留现有对话记录和项目文件。")throw new InvalidDataException("Overview data-preservation notice or tooltip is missing");
                if(notice.ActualWidth>=hero.ActualWidth||notice.ActualHeight>20||notice.ActualWidth<label.DesiredSize.Width-label.Margin.Left-label.Margin.Right-1||label.ActualHeight<label.DesiredSize.Height-label.Margin.Top-label.Margin.Bottom-1)throw new InvalidDataException("Overview notice stretched or clipped at width "+width);
                if(Math.Abs(notice.TranslatePoint(new Point(),hero).X-start.TranslatePoint(new Point(),hero).X)>1||notice.TranslatePoint(new Point(),hero).Y<actions.TranslatePoint(new Point(0,actions.ActualHeight),hero).Y+7)throw new InvalidDataException("Overview notice is not below and left-aligned with initialization");
            }
        }finally{status=null;selectedRollbackId="";Directory.Delete(folder);}
    }
    void VerifyLogScrolling(){
        try{
            logViewport.Reset();showRawLog=false;
            chineseLogText=String.Join("\n",Enumerable.Range(1,240).Select(i=>"中文日志 "+i+" "+new string('x',180)))+"\n";rawLogText=chineseLogText.Replace("中文日志","RAW LOG");
            Navigate("日志");UpdateLogView();PumpLogLayout();
            if(log.ExtentHeight<=log.ViewportHeight*3||!logViewport.Following||log.ExtentHeight-log.ViewportHeight-log.VerticalOffset>2)throw new InvalidDataException("Initial log view did not reach the latest line after layout: extent="+log.ExtentHeight+", viewport="+log.ViewportHeight+", offset="+log.VerticalOffset+", following="+logViewport.Following);
            for(int i=0;i<8;i++){chineseLogText+="追加日志 "+i+"\n";UpdateLogView();}PumpLogLayout();
            if(log.ExtentHeight-log.ViewportHeight-log.VerticalOffset>2)throw new InvalidDataException("Rapid log appends stopped following");
            log.ApplyTemplate();var host=(ScrollViewer)log.Template.FindName("PART_ContentHost",log);
            // Route wheel input through the real nested scroll viewer.
            chineseLogText+="滚动回调尚未执行时上翻\n";UpdateLogView();
            host.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice,Environment.TickCount,120){RoutedEvent=System.Windows.Input.Mouse.PreviewMouseWheelEvent});
            host.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice,Environment.TickCount,120){RoutedEvent=System.Windows.Input.Mouse.MouseWheelEvent});PumpLogLayout();
            if(logViewport.Following)throw new InvalidDataException("Mouse wheel up did not pause log following");
            // The scrollbar thumb ultimately requests the same ScrollToVerticalOffset.
            log.ScrollToVerticalOffset(160);log.ScrollToHorizontalOffset(90);PumpLogLayout();
            log.Select(80,12);log.ScrollToVerticalOffset(160);log.ScrollToHorizontalOffset(90);PumpLogLayout();
            double top=log.VerticalOffset,left=log.HorizontalOffset;int start=log.SelectionStart,length=log.SelectionLength;
            chineseLogText+="阅读历史时追加\n";UpdateLogView();PumpLogLayout();
            if(logViewport.Following||Math.Abs(log.VerticalOffset-top)>2||Math.Abs(log.HorizontalOffset-left)>2||log.SelectionStart!=start||log.SelectionLength!=length)throw new InvalidDataException("Append moved the paused viewport or selection");
            // PageUp command uses the actual ScrollViewer command path used by keyboard scrolling.
            System.Windows.Controls.Primitives.ScrollBar.PageUpCommand.Execute(null,host);PumpLogLayout();
            top=log.VerticalOffset;if(logViewport.Following)throw new InvalidDataException("PageUp resumed following");
            chineseLogText+="待处理滚动请求\n";UpdateLogView();Navigate("概览");PumpLogLayout();Navigate("日志");PumpLogLayout();
            if(logViewport.Following||Math.Abs(log.VerticalOffset-top)>2||Math.Abs(log.HorizontalOffset-left)>2)throw new InvalidDataException("Returning to logs lost the reader's position");
            var panel=(StackPanel)((Border)content.Children[0]).Child;
            panel.Children.OfType<WrapPanel>().SelectMany(x=>x.Children.OfType<Button>()).First(x=>Convert.ToString(x.Content)=="查看原始日志").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));PumpLogLayout();
            if(logViewport.Following||Math.Abs(log.VerticalOffset-top)>2||log.Text!=rawLogText)throw new InvalidDataException("Raw log switch lost the paused position");
            panel=(StackPanel)((Border)content.Children[0]).Child;
            panel.Children.OfType<WrapPanel>().SelectMany(x=>x.Children.OfType<Button>()).First(x=>Convert.ToString(x.Content)=="回到最新日志").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));PumpLogLayout();
            if(!logViewport.Following||log.ExtentHeight-log.ViewportHeight-log.VerticalOffset>2)throw new InvalidDataException("Latest log button did not restore following");
            showRawLog=false;UpdateLogView();Navigate("日志");PumpLogLayout();
            if(!logViewport.Following||log.ExtentHeight-log.ViewportHeight-log.VerticalOffset>2)throw new InvalidDataException("Language switch did not follow the latest log");
            log.ScrollToVerticalOffset(80);PumpLogLayout();log.ScrollToEnd();PumpLogLayout();
            if(!logViewport.Following)throw new InvalidDataException("Manually returning to the bottom did not resume following");
            chineseLogText+="操作完成\n";UpdateLogView();wizard=2;Navigate("初始化");var detail=log.Parent as Expander;if(detail!=null)detail.IsExpanded=true;PumpLogLayout();
            var actions=((StackPanel)((Border)content.Children[0]).Child).Children.OfType<WrapPanel>().SelectMany(x=>x.Children.OfType<Button>());
            if(!actions.Any(x=>Convert.ToString(x.Content)=="回到最新日志")||!logViewport.Following||log.ExtentHeight-log.ViewportHeight-log.VerticalOffset>2)throw new InvalidDataException("Initialization result log did not share bottom following");
            log.ScrollToVerticalOffset(100);PumpLogLayout();logViewport.Reset();chineseLogText="新操作\n";UpdateLogView();PumpLogLayout();
            if(!logViewport.Following||log.VerticalOffset>2||log.HorizontalOffset>2)throw new InvalidDataException("New operation did not reset log following");
        }finally{wizard=0;rawLogText="";chineseLogText="";showRawLog=false;logViewport.Reset();Navigate("日志");}
    }
    bool readingStatus,startupPending;
    int statusRequest;
    string backupError="";
    void ApplyStatus(Dictionary<string,object> current){
        status=current;
        ApplyCliDetection(current);
        ApplyOfficialCliAutoUpdateStatus(current);
    }
    async Task FinishStartup(StartupSettings initial){
        bool redraw=!cliDetectionComplete;
        if(redraw){
            operationActivity.State="running";
            operationActivity.Visibility=Visibility.Visible;
            progress.IsIndeterminate=Motion.Enabled(preview);
        }
        try{
            var current=await initial.EnvironmentCheck;
            if(!IsLoaded)return;
            if(redraw)ApplyStatus(current);
            banner.Text=IsDesktopUpdatePending(current)?"Codex 正在升级 · 请查看客户端左下角的更新提示":
                Core.Value(current,"desktopFound","")=="True"&&Core.Value(current,"desktopHealthy","")=="False"?
                "桌面组件暂不可用 · 请查看 Codex 客户端左下角是否有下载箭头":"环境检查完成";
            progress.Value=100;
        }catch(Exception ex){
            if(!IsLoaded)return;
            cliDetectionComplete=true;
            UpdateCliDetectionHint();
            banner.Text="环境检查未完成 · 请在概览刷新状态";
            initial.Messages.Add(DesktopLocalization.ExceptionText(ex));
        }finally{
            startupPending=false;
            progress.IsIndeterminate=false;
            operationActivity.Visibility=Visibility.Collapsed;
        }
        SaveStartupLog(initial);
        if(initial.EnvironmentCheck.IsFaulted)status=null;
        if(page=="备份与回滚")await RefreshStatusQuietly();
        else if((redraw&&(page=="概览"||page=="CLI 管理"))||(page=="日志"&&selectedLogRecord==null))Navigate(page);
        else UpdateBusyControls();
    }
    void SaveStartupLog(StartupSettings initial){
        try{
            var id=Guid.NewGuid().ToString("N");
            var path=OperationLogPath(id);
            var record=OperationRecord.Create(id,"读取当前状态",path);
            record.started=initial.Started.ToString("o");
            record.finished=DateTime.Now.ToString("o");
            record.state=initial.EnvironmentCheck.IsFaulted?"failed":"complete";
            record.summary=banner.Text;
            File.WriteAllLines(path,initial.Messages.Concat(new[]{record.summary}),new UTF8Encoding(false));
            operationRecords[path]=record;
            if(activeRecord==null)activeRecord=record;
            PersistRecord(record);
        }catch(Exception ex){banner.Text="状态日志未保存 · "+DesktopLocalization.ExceptionText(ex);}
    }
    async void LoadBackupPage(){
        await RefreshStatusQuietly();
    }
    async Task RefreshStatusQuietly(){
        var request=++statusRequest;
        bool backups=page=="备份与回滚";
        readingStatus=true;
        if(backups){backupError="";UpdateRollbackActions();}
        try{
            var notes=new List<string>();
            var result=await Task.Run(()=>NativeDesktopWorker.ReadStatus(backups,notes.Add));
            if(request!=statusRequest||busy||!IsLoaded)return;
            ApplyStatus(result);
            if(!result.ContainsKey("officialCliAutoUpdateEnabled")&&notes.Count>0)banner.Text=notes.Last();
        }catch(Exception ex){
            if(request!=statusRequest||!IsLoaded)return;
            banner.Text="状态刷新失败 · "+DesktopLocalization.ExceptionText(ex);
            if(backups)backupError="备份读取未完成，请刷新列表重试。";
        }finally{if(request==statusRequest)readingStatus=false;}
        if(page=="备份与回滚"&&!backups){await RefreshStatusQuietly();return;}
        if(page=="概览"||page=="CLI 管理"||page=="备份与回滚")Navigate(page);
    }
    static string ProgressTitle(string value) {
        var titles=new Dictionary<string,string>{{"Confirm folder-management drive","确认工作盘"},{"Run full initialization and backup","备份并完成初始化配置"},{"Install folder management and binding","安装文件夹管理并绑定工作区"},{"Check and repair CUA runtime","检查并按需修复电脑操作组件"},{"Install and verify Luna configuration","安装并校验 Luna 配置"},{"Rebuild proxy configuration","重建代理配置"},{"Rollback latest initialization backup","回滚最新初始化备份"},{"Check CUA runtime","检查电脑操作组件"},{"Repair CUA runtime","修复电脑操作组件"}};
        return titles.ContainsKey(value)?titles[value]:DesktopLocalization.TranslateLine(value);
    }
    Window CreateInitializationCompletedDialog(){return CreateInitializationResultDialog(0,"",false,browserRepair.IsChecked==true);}
    Window CreateInitializationResultDialog(int exitCode,string error,bool cancelled,bool browserSelected) {
        var title=cancelled?"已取消初始化":exitCode==0?"已完成初始化":exitCode==2?"初始化部分完成":"初始化未完成";
        var detail=cancelled?"已取消管理员授权，未开始执行初始化。":exitCode==0?"现在可以打开 Codex，也可以关闭提示，查看本次初始化结果。":(exitCode==2?"部分项目未完成，请查看下方日志并重试。":"初始化未完成，请查看下方日志了解原因。");
        var summary=String.IsNullOrWhiteSpace(error)?initializationSummary:error;
        if(!cancelled&&exitCode!=0&&!String.IsNullOrWhiteSpace(summary))detail+="\n\n"+summary;
        TextBlock message;WrapPanel actions;
        var dialog=CreateMessageDialog(title,detail,out message,out actions);
        if(!cancelled&&exitCode==0){
            var launch=Button("启动 Codex",()=>{
                try{LaunchCodexDesktop();}
                catch(Exception ex){
                    message.Text="未能启动 Codex。可以重试，或关闭提示后从开始菜单打开。\n"+DesktopLocalization.ExceptionText(ex);
                    message.Foreground=MorandiTheme.Warning;return;
                }
                dialog.DialogResult=true;
            },true);
            actions.Children.Add(launch);
            var close=Button("关闭",()=>dialog.DialogResult=false,false);close.IsCancel=true;actions.Children.Add(close);
        }else{
            var confirm=Button("确认",()=>Motion.Close(dialog,true,preview),true);confirm.IsDefault=true;actions.Children.Add(confirm);
        }
        return dialog;
    }
    Window CreateDiagnosticDialog(){var dialog=CreateActionDialog("诊断建议",diagnosticAdvice,false);var accept=InitializationFlowTests.Descendants<Button>((DependencyObject)dialog.Content).Single(b=>Convert.ToString(b.Content)=="知道了");((Panel)accept.Parent).Children.Insert(0,Button("查看详细日志",()=>{dialog.Close();Navigate("日志");},false));return dialog;}
    void RestoreInitializationWindow(){
        if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;
        if(BringInitializationWindowForward!=null){BringInitializationWindowForward();return;}
        if(preview)return;
        if(!IsVisible)Show();Activate();
    }
    bool ShowInitializationResult(int exitCode,string error,bool cancelled,bool browserSelected) {
        if(preview&&!browserToolsPreview&&PresentInitializationDialog==null)return false;
        if(NeedsDesktopUpdateNotice()){ShowDesktopUpdateNotice();return false;}
        Version installerBaseline;
        var installerVersion=initializationDesktopReport==null?"":Core.Value(initializationDesktopReport,"desktopInstallerVersion","");
        bool updateAtEnd=Version.TryParse(installerVersion,out installerBaseline)&&!cancelled&&exitCode==2;
        if(!playwrightRulesPending&&!cancelled&&(exitCode==0||updateAtEnd)&&initializationProgress.Stages.Any(stage=>stage.Id==NativeBrowserTools.PlaywrightStage&&stage.State=="complete")
            &&initializationProgress.Stages.All(stage=>stage.State=="complete"||stage.State=="skipped"||(updateAtEnd&&stage.Id=="desktop")))
            PresentResultDialog(CreatePlaywrightExtensionDialog());
        if(updateAtEnd){
            var stage=initializationProgress.Stages.First(x=>x.Id=="desktop");
            stage.State="running";stage.Detail="通过官网安装器更新桌面版。";
            banner.Text="正在处理最后一步 · 更新桌面版";
            Navigate("初始化");
            PresentResultDialog(CreateOfficialDesktopInstallerDialog(installerBaseline,FinishInitializationDesktopUpdate));
            if(stage.State=="running"){
                stage.State="incomplete";stage.Detail="尚未确认桌面版已更新，可在结果页重试。";
                initializationSummary=String.Join("\n",initializationProgress.Stages.Select(x=>x.Title+"："+x.Detail));
                initializationProgress.Summary=initializationSummary;
                FinishRecord("partial",initializationSummary);
                banner.Text="桌面版更新待确认 · 已完成的配置已保留";
                Navigate("初始化");
            }
            return true;
        }
        var dialog=CreateInitializationResultDialog(exitCode,error,cancelled,browserSelected);
        PresentResultDialog(dialog);
        return exitCode==0&&!cancelled&&dialog.DialogResult==true;
    }
    void PresentResultDialog(Window dialog){
        if(PresentInitializationDialog!=null)PresentInitializationDialog(dialog);else dialog.ShowDialog();
    }
    async Task CheckUpdates(bool silent) {
        if(preview){updateStatus.Text="设计预览不检查在线更新";return;}
        if(checkingUpdate)return;
        try {checkingUpdate=true;updateNotice.Visibility=Visibility.Collapsed;updateStatus.Visibility=Visibility.Visible;updateStatus.Text="自动检查更新中…"; var proxy=Port();var host=ProxyHost(); var network=NetworkOptions();ResetGitHubLog();update=await Task.Run(()=>Core.CheckUpdate(proxy,host,network,GitHubLog));ApplyUpdateState();RefreshUpdatePage();}
        catch(Exception ex){updateStatus.Text="更新检查未完成";updateStatus.ToolTip=DesktopLocalization.ExceptionText(ex);RecordUiError(ex,false);if(page=="更新与下载"&&updatePageDescription!=null)updatePageDescription.Text="检查未完成，可在下载记录中查看原因后重试。";}
        finally {checkingUpdate=false;}
    }
    void ResetGitHubLog(){githubLogText="";githubViewport.Reset();}
    void GitHubLog(string message){Dispatcher.BeginInvoke(new Action(()=>{githubLogText+=message+Environment.NewLine;githubViewport.SetText(githubLogText);}));}
    void ApplyUpdateState() {
        var newer=update!=null && new Version(Core.Value(update,"version","0.0.0"))>new Version(Core.Version);
        updateNotice.Visibility=newer?Visibility.Visible:Visibility.Collapsed;updateNotice.ToolTip=newer?"更新到 v"+Core.Value(update,"version",""):null;
        updateStatus.Visibility=newer?Visibility.Collapsed:Visibility.Visible;
        if(newer)updateNotice.Content="更新到 v"+Core.Value(update,"version","");
        else updateStatus.Text="已是最新版本";
        updateStatus.ToolTip=null;
    }
    async Task InstallUpdate() {
        if(preview){banner.Text="设计预览不执行下载更新。";return;}
        if(busy){banner.Text="请等待当前操作完成后再更新。";return;}
        if(update==null || new Version(Core.Value(update,"version","0.0.0"))<=new Version(Core.Version))return;
        try{busy=true;updateNotice.Visibility=Visibility.Collapsed;updateStatus.Visibility=Visibility.Visible;progress.IsIndeterminate=true;updateStatus.Text="正在下载并校验更新…";var stage=await Core.DownloadUpdate(update,Port(),ProxyHost(),NetworkOptions(),GitHubLog);Core.ScheduleUpdate(stage);busy=false;Application.Current.Shutdown();}
        catch(Exception ex){updateNotice.Content="重试更新";updateNotice.Visibility=Visibility.Visible;updateStatus.Visibility=Visibility.Collapsed;Error(ex);}finally{busy=false;progress.IsIndeterminate=false;}
    }
}
}
