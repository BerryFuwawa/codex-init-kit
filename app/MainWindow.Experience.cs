using System;using System.IO;using System.Linq;using System.Collections.Generic;using System.Threading.Tasks;using System.Windows;using System.Windows.Controls;using System.Windows.Media;
namespace CodexKit {
public partial class MainWindow {
    InitializationRequest initializationRequest;
    OperationRecord activeRecord,initializationRecord,selectedLogRecord,viewedLogRecord;
    readonly Dictionary<string,OperationRecord> operationRecords=new Dictionary<string,OperationRecord>();
    readonly StackPanel wizardActions=new StackPanel();
    LogViewport githubViewport;
    static readonly string[] BusyActionPrefixes=new[]{"重新检测","刷新备份列表","开启远控转发","关闭远控转发","确认并开始","保存代理","检查已保存","检查组件","修复组件","检查更新","下载并更新","更新官方","更新桌面","仅保存","保存 WS","保存下载","修复并启动","修复连接","检查连接","检查 WebSocket","验证重启","检查电脑操作组件","检查并修复","开始诊断","安装 /","卸载启动","恢复原始","撤销 WebSocket","清理已","清除日志","仅重试","重新执行初始化","启动 Codex"};
    void UpdateBusyControls(){
        if(!busy)ApplyPendingModels();
        bool locked=busy&&activeOperation=="initialize";
        foreach(var control in new Control[]{drive,proxyEnabled,folderManagement,antiOverDefense,workJournal,commandLineFirst,memories,openSourceReference,subagents,cuaRepair,browserRepair,officialCliUpdate,officialCliAutoUpdate,desktopUpdate,guard,cliNative,cliStandalone,parentModel,parentEffort,githubMirrors})control.IsEnabled=!locked;
        UpdateCredentialManagement();
        playwrightCli.IsEnabled=chromeDevToolsMcp.IsEnabled=!locked;
        proxyPortPreset.IsEnabled=port.IsEnabled=proxyHost.IsEnabled=!locked&&proxyEnabled.IsChecked==true;
        remoteRelay.IsEnabled=!busy && proxyEnabled.IsChecked==true && (relayStatus.Installed || relayStatus.CanEnable);
        childModel.IsEnabled=!locked&&subagents.IsChecked==true;
        childEffort.IsEnabled=childModel.IsEnabled&&!AutoAssign;
        maxConcurrentSubagentsInput.IsEnabled=childModel.IsEnabled;
        githubCustomMirror.IsEnabled=!locked&&githubMirrors.IsChecked==true;
        foreach(var b in InitializationFlowTests.Descendants<Button>((DependencyObject)Content)){if(b.Name=="RemovePlaywrightCli"||b.Name=="RemoveChromeDevToolsMcp"){b.IsEnabled=CanRemoveBrowserTool(b.Name);continue;}
        if(b.Name=="OfficialCliAutoUpdateToggle"){b.IsEnabled=!busy&&officialCliAutoUpdateEnabled.HasValue;continue;}
        if(b.Name=="SetUpPlaywrightBrowsers"){b.IsEnabled=!busy;continue;}
        if(b.Name=="OfficialCliGuide"){
            bool alreadyStandalone=Core.Value(status,"runtimeMode","")=="OfficialStandalone";
            b.Visibility=alreadyStandalone||!cliDetectionComplete?Visibility.Collapsed:Visibility.Visible;
            b.IsEnabled=!locked;
            continue;
        }
        var label=Convert.ToString(b.Content);
        if(label==UninstallRelayLabel){b.IsEnabled=!busy&&!startupPending&&relayStatus.CanRemove;continue;}
        if(label=="查看变更"||label=="刷新状态"||BusyActionPrefixes.Any(x=>label.StartsWith(x,StringComparison.Ordinal))){
            b.IsEnabled=!busy&&!startupPending;
            b.ToolTip=startupPending?"正在检查本机环境，完成后即可继续。":busy?"当前操作正在执行，请等待结果后再操作。":null;
        }
        }
        UpdateRollbackActions();
    }
    void ApplyCompactLayout(){var root=Content as FrameworkElement;bool compact=root!=null&&root.ActualHeight>0&&root.ActualHeight<500;subtitle.Visibility=compact?Visibility.Collapsed:Visibility.Visible;heading.FontSize=compact?20:24;if(page=="初始化"&&wizard==0&&pageNavigation.Children.Count>0)pageNavigation.Children[0].Visibility=compact?Visibility.Collapsed:Visibility.Visible;}
    void WizardActions(params UIElement[] controls){Row(wizardActions,controls);wizardActions.Visibility=Visibility.Visible;}
    static bool LocalOperation(string op){return NativeBrowserTools.IsRemoval(op)||new[]{"relay-disable","doctor","model-network-check","browser-check","browser-repair","status","rollback-selected","rollback-delete-all","init-rollback","config-check","config-cleanup","cua-check","cua-repair","desktop-core-check","desktop-core-repair","guard-uninstall",OfficialCliAutoUpdate.Operation}.Contains(op);}
    void RememberReading(){if(viewedLogRecord!=null){viewedLogRecord.Reading=logViewport.Capture();viewedLogRecord.ShowRaw=showRawLog;}}
    OperationRecord VisibleRecord(){return page=="初始化"&&wizard==2?initializationRecord:page=="日志"?(selectedLogRecord??activeRecord):activeRecord;}
    void BeginRecord(string id,string title,string path,bool initialization){RememberReading();activeRecord=OperationRecord.Create(id,title,path);operationRecords[path]=activeRecord;selectedLogRecord=null;if(initialization)initializationRecord=activeRecord;viewedLogRecord=null;showRawLog=false;PersistRecord(activeRecord);}
    void PersistRecord(OperationRecord record){if(record==null||preview)return;try{record.Save();}catch(Exception ex){banner.Text="操作记录暂未保存，原始日志保留："+DesktopLocalization.ExceptionText(ex);}}
    void FinishRecord(string state,string summary){if(activeRecord==null)return;activeRecord.state=state;activeRecord.summary=summary;activeRecord.finished=DateTime.Now.ToString("o");if(activeRecord==initializationRecord){activeRecord.steps=initializationProgress.Stages.Select(x=>(object)new Dictionary<string,object>{{"id",x.Id},{"title",x.Title},{"state",x.State},{"detail",x.Detail}}).ToArray();activeRecord.effects=initializationProgress.Effects.ToArray();}PersistRecord(activeRecord);}
    void UpdateRecordText(){if(activeRecord!=null&&activeRecord.rawPath==lastLog){activeRecord.Raw=rawLogText;activeRecord.Chinese=chineseLogText;}}
    void DisplayOperationLog(){var record=VisibleRecord();if(record==null){logViewport.SetText(showRawLog?rawLogText:chineseLogText);return;}if(record!=viewedLogRecord){RememberReading();viewedLogRecord=record;showRawLog=record.ShowRaw;record.LoadText();logViewport.SetText(showRawLog?record.Raw:record.Chinese);logViewport.Load(record.Reading);}else{record.LoadText();logViewport.SetText(showRawLog?record.Raw:record.Chinese);}}
    List<OperationRecord> LogHistory(){var records=preview?new List<OperationRecord>():OperationRecord.History(Core.Logs);foreach(var record in records)if(!operationRecords.ContainsKey(record.rawPath))operationRecords[record.rawPath]=record;return operationRecords.Values.OrderByDescending(x=>DateTime.Parse(x.started)).ToList();}
    void AddLogHistory(StackPanel panel){var records=LogHistory();if(records.Count==0)return;var picker=new ComboBox{ItemsSource=records,Style=(Style)Resources["KitCombo"],HorizontalAlignment=HorizontalAlignment.Stretch,Margin=new Thickness(0,0,0,10),ToolTip="按时间选择操作。历史记录只读，不自动重新执行。"};
        picker.ItemsPanel=(ItemsPanelTemplate)Resources["LogHistoryItems"];
        ScrollViewer.SetCanContentScroll(picker,true);
        VirtualizingPanel.SetScrollUnit(picker,ScrollUnit.Pixel);
        VirtualizingPanel.SetVirtualizationMode(picker,VirtualizationMode.Recycling);
        picker.SelectedItem=VisibleRecord();picker.SelectionChanged+=(s,e)=>{RememberReading();selectedLogRecord=picker.SelectedItem as OperationRecord;Navigate("日志");};panel.Children.Add(picker);}
    static string[] LogFilesToClear(string directory){
        if(directory==null)return new string[0];
        CodexKit.Native.NativeData.NoLinks(directory);
        return Directory.EnumerateFiles(directory).Where(path=>
            path.EndsWith(".log",StringComparison.OrdinalIgnoreCase)||
            path.EndsWith(".operation.json",StringComparison.OrdinalIgnoreCase)).ToArray();
    }

    void RequestClearLogs(){
        if(busy)return;
        try{
            var directory=preview?null:Core.Logs;
            var files=LogFilesToClear(directory);
            if(files.Length==0&&operationRecords.Count==0&&String.IsNullOrEmpty(rawLogText)){
                banner.Text="暂无可清除的日志。";
                return;
            }
            if(Confirm("清除日志","清除 Init Kit 的操作记录、原始日志和中文日志。此操作无法撤销。")&&!busy)
                ClearLogHistory(directory,files);
        }catch(Exception ex){
            banner.Text="清除日志未完成："+DesktopLocalization.ExceptionText(ex);
        }
    }

    void ClearLogHistory(string directory,string[] files){
        // Older installations use operation history to infer their saved relay preference.
        if(directory!=null&&files.Length>0)RelayPreference.PreserveBeforeClearingLogs(Path.GetDirectoryName(directory));
        var failures=new List<string>();
        foreach(var path in files){
            try{File.Delete(path);}
            catch(Exception ex){
                if(!(ex is IOException||ex is UnauthorizedAccessException))throw;
                failures.Add(Path.GetFileName(path)+"："+DesktopLocalization.ExceptionText(ex));
            }
        }
        foreach(var path in operationRecords.Keys.Where(path=>directory==null||!File.Exists(path)).ToArray())
            operationRecords.Remove(path);
        if(activeRecord!=null&&!operationRecords.ContainsKey(activeRecord.rawPath))activeRecord=null;
        if(initializationRecord!=null&&!operationRecords.ContainsKey(initializationRecord.rawPath))initializationRecord=null;
        if(selectedLogRecord!=null&&!operationRecords.ContainsKey(selectedLogRecord.rawPath))selectedLogRecord=null;
        viewedLogRecord=null;
        if(directory==null||!File.Exists(lastLog)){
            lastLog=operationTitle="";
            rawLogText=rawDiagnosticText=chineseLogText="";
            localizedLines.Clear();
            showRawLog=logInputComplete=false;
            lastLogSize=-1;parsedLineCount=parsedLogLength=0;
            logViewport.Reset();
        }
        Navigate("日志");
        banner.Text=failures.Count==0?"已清除日志。":"有 "+failures.Count+" 个文件未能清除。"+failures[0];
    }
    string FeedbackText(){var record=VisibleRecord();return "Codex Init Kit "+(record==null?OperationRecord.BuildVersion:record.version)+"\n操作："+(record==null?operationTitle:record.title)+"\n时间："+(record==null?"未记录":record.started)+"\n结果："+(record==null?"未记录":record.StateLabel)+"\n摘要："+(record==null||String.IsNullOrWhiteSpace(record.summary)?"未提供":record.summary)+"\n\n"+LogToCopy();}
    void RecoverInitializationResult(int code,string error,bool cancelled){initializationProgress.Stopped(code,error,cancelled);if(!cancelled){if(code!=0)foreach(var stage in initializationProgress.Stages.Where(x=>x.State=="running")){stage.State="uncertain";stage.Detail="未收到此步骤的完成结果；重试前会先检查。";}incompleteInitializationStages=initializationProgress.Stages.Where(x=>x.State=="incomplete"||x.State=="uncertain").Select(x=>x.Id).ToArray();if(code!=0&&incompleteInitializationStages.Length==0)incompleteInitializationStages=new[]{"preflight"};}else incompleteInitializationStages=new string[0];}
    string SavedValue(string key){return Core.Value(status,key,status==null?"正在读取…":"未设置");}
    void AddDraftSummary(StackPanel parent){
        var changed=new List<string>();
        Action<string,string,string,Func<string,string>> diff=(name,saved,wanted,display)=>{
            if(saved!=wanted)changed.Add(name+"："+display(saved)+" → "+display(wanted));
        };
        diff("代理",SavedValue("configProxy"),ProxyDisplay(),value=>value);
        diff(ParentModelLabel,SavedValue("configModel"),Convert.ToString(parentModel.SelectedItem),ModelLabels.Display);
        diff("思考强度",SavedValue("configEffort"),Convert.ToString(parentEffort.SelectedItem),EffortLabels.Display);
        if(folderManagement.IsChecked==true&&drive.SelectedItem!=null)diff("无项目任务目录",SavedValue("configWorkspace"),Convert.ToString(drive.SelectedItem)+@":\Codex\Conversations",value=>value);
        if(officialCliAutoUpdateEnabled.HasValue)
            diff(OfficialCliAutoUpdate.Label,officialCliAutoUpdateEnabled.Value?"已启用":"已停用",officialCliAutoUpdate.IsChecked==true?"已启用":"已停用",value=>value);
        if(changed.Count==0){
            parent.Children.Add(T("已对比的设置没有变化，其他所选功能将在执行时检查。",12,MutedBrush));
            return;
        }
        var diffPanel=new StackPanel();
        diffPanel.Children.Add(T("待应用设置（尚未写入）",12,Accent));
        var lines=T(String.Join("\n",changed),12,TextBrush);
        lines.LineHeight=20;lines.Margin=new Thickness(0);diffPanel.Children.Add(lines);
        parent.Children.Add(new Border{Child=diffPanel,Background=MorandiTheme.Input,Padding=new Thickness(14,10,14,8),CornerRadius=new CornerRadius(8),Margin=new Thickness(0,2,0,10)});
    }
    void AddChangeSummary(StackPanel panel){AddDraftSummary(panel);panel.Children.Add(T("修改前会先备份。需要关闭 Codex 时会先征求同意，关闭会中断正在进行的对话。",12,MutedBrush));}
    void LimitDialog(Window dialog){var area=AvailableDialogArea();dialog.Width=Math.Min(dialog.Width,Math.Max(280,area.Width-24));dialog.MaxHeight=Math.Max(200,area.Height-24);dialog.UseLayoutRounding=true;dialog.SnapsToDevicePixels=true;}
    internal Func<Rect> DialogArea;
    Rect AvailableDialogArea(){
        if(DialogArea!=null)return DialogArea();
        var handle=new System.Windows.Interop.WindowInteropHelper(this).Handle;
        var source=PresentationSource.FromVisual(this);
        var info=new MonitorArea.Info{size=System.Runtime.InteropServices.Marshal.SizeOf(typeof(MonitorArea.Info))};
        if(handle==IntPtr.Zero||source==null||source.CompositionTarget==null||!MonitorArea.GetMonitorInfo(MonitorArea.MonitorFromWindow(handle,2),ref info))return SystemParameters.WorkArea;
        var matrix=source.CompositionTarget.TransformFromDevice;
        return new Rect(matrix.Transform(new Point(info.work.left,info.work.top)),matrix.Transform(new Point(info.work.right,info.work.bottom)));
    }
    static class MonitorArea {
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]internal struct Bounds{internal int left,top,right,bottom;}
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]internal struct Info{internal int size;internal Bounds monitor,work;internal uint flags;}
        [System.Runtime.InteropServices.DllImport("user32.dll")]internal static extern IntPtr MonitorFromWindow(IntPtr window,uint flags);
        [System.Runtime.InteropServices.DllImport("user32.dll",CharSet=System.Runtime.InteropServices.CharSet.Auto)]internal static extern bool GetMonitorInfo(IntPtr monitor,ref Info info);
    }
}
}
