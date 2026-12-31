using System;
using System.IO;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using CodexKit.Native;

namespace CodexKit {
internal interface IDesktopInitializationSteps {
    IEnumerable<ConfigurationEffect> Changes {get;}
    string DetectCli();
    void CaptureSelection();
    void RestoreSelection();
    void EnableRelay(System.Net.IPEndPoint target);
    bool DesktopInstallerUpdateAvailable(OfficialDesktop desktop);
    bool DesktopSafe {get;}
    void OfficialCli(bool onlyIfMissing);
    void SetOfficialCliAutoUpdate(bool enabled);
    void Protection();
    void SelectCli(string mode);
    void VerifyCli(string mode);
    void Browser(NativeCuaResult verified);
    string Playwright(Action beforeWrite);
    string ChromeDevTools(Action beforeWrite);
}
internal sealed class DesktopStageResult {public string stageId,name,state,message;}
internal sealed class NativeDesktopWorkflow {
    readonly List<ConfigurationEffect> changes=new List<ConfigurationEffect>();
    readonly NativePaths paths;readonly NativeServices services;readonly Dictionary<string,object> settings;readonly IDesktopInitializationSteps components;readonly Action<string> emit;
    readonly Func<OfficialDesktop,bool> updatePending;
    internal NativeDesktopWorkflow(NativePaths p,NativeServices s,Dictionary<string,object> options,IDesktopInitializationSteps c,Action<string> log,Func<OfficialDesktop,bool> updatePending=null){paths=p;services=s;settings=Core.NormalizeOptions(options);components=c;emit=log;this.updatePending=updatePending??NativePackageHealth.UpdatePending;}
    internal static bool Handles(string op){return op=="initialize"||op=="initialize-preflight"||op=="status"||op=="proxy"||op=="cua-check"||op=="cua-repair"||op=="init-rollback"||op=="rollback-selected"||op=="rollback-delete-all"||op=="desktop-update"||op=="official-cli-update"||op=="guard-install"||op=="guard-update"||op==OfficialCliAutoUpdate.Operation||op=="browser-repair"||op=="browser-check"||NativeBrowserTools.IsRemoval(op)||op==NativeBrowserTools.InstallFirefoxOperation;}
    internal static NativeOptions Options(Dictionary<string,object> source,int port){var s=Core.NormalizeOptions(source);if((bool)s["remoteRelay"] && port==0)throw new ArgumentException("开启远控转发需要先选择代理端口。");return new NativeOptions{Confirm=true,DesktopProfile=true,ChildAutoAssign=(bool)s["childAutoAssign"],Folder=(bool)s["folderManagement"],CredentialManagement=(bool)s["credentialManagement"],Subagents=(bool)s["subagents"],MaxConcurrentSubagents=(long)s["maxConcurrentSubagents"],Cua=(bool)s["cuaRepair"],AntiOverDefense=(bool)s["antiOverDefense"],WorkJournal=(bool)s["workJournal"],CommandLineFirst=(bool)s["commandLineFirst"],OpenSourceReference=(bool)s["openSourceReference"],Memories=(bool)s["memories"],Proxy=port>0,ProxyPort=port,ProxyHost=Core.Value(s,"proxyHost",Core.DefaultProxyHost),ParentModel=(string)s["parentModel"],ParentEffort=(string)s["parentEffort"],ChildModel=(string)s["childModel"],ChildEffort=(string)s["childEffort"],AllowClose=(bool)s["allowCloseRunningApp"],ApprovedProcesses=Core.Value(s,"closeApprovedProcesses","").Split(new[]{','},StringSplitOptions.RemoveEmptyEntries)};}
    static bool NeedsDesktop(string retry){return retry.Length==0||retry.Split(',').Any(id=>id=="desktop"||id=="base"||id==ThreadModelBackup.Stage||id=="guard"||id=="cli"||id=="browser");}
    static bool IndependentRetry(string retry){
        return retry.Length>0&&retry.Split(',').All(id=>id=="relay"||id==OfficialCliAutoUpdate.Operation||
            id==NativeBrowserTools.PlaywrightStage||id==NativeBrowserTools.ChromeDevToolsStage);
    }
    internal static object Preflight(NativePaths p,NativeServices s,NativeOptions options=null,Dictionary<string,object> settings=null,Func<OfficialDesktop,bool> updatePending=null){
        var retry=settings==null?"":Core.Value(settings,"retryStages","");
        if(settings!=null&&settings.ContainsKey(ThreadModelBackup.Option)&&(retry.Length==0||retry.Split(',').Contains(ThreadModelBackup.Stage)))
            ThreadOwner.Current(p.Home,(string)settings[ThreadModelBackup.Option]);
        if(IndependentRetry(retry))
            return new{processes=new object[0],requiresClose=false,reasons=new string[0]};
        OfficialDesktop app=null;
        try{app=s.Desktop.Discover();}catch(FileNotFoundException){}
        var running=s.Processes.List(p,app);
        if(app!=null&&NeedsDesktop(retry)&&(updatePending??NativePackageHealth.UpdatePending)(app))
            return new{processes=new object[0],runningCount=running.Count,requiresClose=false,reasons=new string[0],desktopUpdatePending=true};

        var reasons=new List<string>();
        var ids=retry.Split(',');
        Func<string,bool> selected=id=>retry.Length==0||ids.Contains(id);
        if(options!=null&&app!=null&&selected("base"))new NativeDesktopReconcile(p,s,options).Configuration();
        // The execution stage always verifies components. This pass only explains a required shutdown.
        if(running.Count>0&&options!=null&&app!=null){
            if(retry.Length>0){
                var updates=new NativeDesktopComponents(p,s,settings,options.Proxy?options.ProxyPort:0,s.Log);
                Action<string,Func<bool>,string> checkUpdate=(name,check,reason)=>{
                    try{if(check())reasons.Add(reason);}
                    catch(Exception ex){s.Log(name+"更新预检未完成："+ex.Message+"；该项将在执行阶段报告结果，其他项目可继续。");}
                };
                if(selected("official")&&(bool)settings["officialCliUpdate"])checkUpdate("独立 CLI",()=>updates.OfficialUpdateRequired(false),"独立 CLI 需要替换当前入口；退出 Codex 后才能完成更新。");
                if(selected("guard"))checkUpdate("启动保护",()=>updates.OfficialUpdateRequired(true),"启动保护缺少可用的独立 CLI；需要先退出 Codex 准备组件。");
            }
            bool checkCua=selected("base")&&options.Cua;
            bool checkBrowser=selected("browser")&&settings!=null&&(bool)settings["browserRepair"];
            if((checkCua||checkBrowser)&&new NativeDesktopBrowser(p,s,s.Log).RequiresChange()){
                if(checkCua)reasons.Add("电脑操作组件需要替换；所有正在运行的 Codex 对话会被中断。");
                if(checkBrowser)reasons.Add("浏览器入口需要替换；必须退出 Codex 才能安全写入。");
            }
            if(selected("cli")&&settings!=null&&Core.Value(settings,"cliMode","auto")!="auto"){
                var c=new NativeDesktopComponents(p,s,settings,options.Proxy?options.ProxyPort:0,s.Log);
                if(c.DetectCli()!=Core.Value(settings,"cliMode","auto"))reasons.Add("CLI 模式需要切换；退出后才能核对新模式。");
            }
        }
        if(settings!=null&&settings.ContainsKey(ThreadModelBackup.Option)&&selected(ThreadModelBackup.Stage)&&running.Count>0)
            reasons.Add("覆盖对话的模型和思考强度前，需要退出 Codex。");
        if(options!=null&&settings!=null&&retry.Length==0&&running.Count>0)
            reasons.Insert(0,"完整初始化将先关闭 Codex，再检查并准备配置；会中断此桌面实例中的其他对话，请先保存工作。");
        return new{processes=(reasons.Count>0?running:new List<ProcessIdentity>()).Select(x=>new{Id=x.Id,Started=x.Started,Name=x.Name,Path=x.Path}).ToArray(),
            runningCount=running.Count,requiresClose=reasons.Count>0,reasons=reasons.ToArray()};
    }
    internal int Run(NativeOptions options,bool guard,Action proxySaved=null){
        var stages=new List<DesktopStageResult>();stages.Add(Stage("base","检查配置、目录及电脑操作"));if((bool)settings["remoteRelay"])stages.Add(Stage("relay","开启远控转发"));if((bool)settings["officialCliUpdate"])stages.Add(Stage("official","更新官方独立 CLI"));if(guard)stages.Add(Stage("guard","安装启动保护"));stages.Add(Stage("cli","应用所选 CLI"));if((bool)settings["browserRepair"])stages.Add(Stage("browser","浏览器组件检查"));
        if(settings.ContainsKey(ThreadModelBackup.Option))stages.Insert(1,Stage(ThreadModelBackup.Stage,ThreadModelBackup.Label));
        stages.Insert(stages.FindIndex(x=>x.stageId=="cli"),Stage(OfficialCliAutoUpdate.Operation,OfficialCliAutoUpdate.Label));
        if(Core.BrowserToolSelected(settings,"playwrightCli"))stages.Add(Stage(NativeBrowserTools.PlaywrightStage,"准备 Playwright CLI"));
        if(Core.BrowserToolSelected(settings,"chromeDevToolsMcp"))stages.Add(Stage(NativeBrowserTools.ChromeDevToolsStage,"配置 Chrome DevTools MCP"));
        if((bool)settings["desktopUpdate"])stages.Add(Stage("desktop",OfficialDesktopInstaller.UpdateAction));
        var retry=Core.Value(settings,"retryStages","");
        if(retry.Length>0){
            var ids=retry.Split(',');
            if(ids.Contains("cli"))throw new ArgumentException("应用 CLI 选择需要完整初始化，请返回初始化重新执行。");
            if(ids.Any(x=>!stages.Any(s=>s.stageId==x)))throw new ArgumentException("重试项目无效，请返回结果页重新选择。");
            stages=stages.Where(x=>ids.Contains(x.stageId)).ToList();
        }
        var before=new Dictionary<string,RegistryValueState>();string mode="",session=null;bool basePassed=retry.Length>0&&!retry.Split(',').Contains("base"),applied=false;int total=stages.Count+1;
        Func<NativeSession> ensureBackup=()=>{
            if(session!=null)return NativeSession.Load(session,paths);
            var created=NativeSession.Create(paths,services.Registry,true,true);
            session=created.root;
            return created;
        };
        bool desktopUpdatePending=false;string desktopInstallerVersion="";
        NativeCuaResult verifiedCua=null;
        try{
            Progress("preflight","前置检查","running","正在核对应用状态与所选 CLI",1,total);
            var independent=IndependentRetry(retry);
            OfficialDesktop app=null;
            if(!independent){
                try{app=services.Desktop.Discover();}catch(FileNotFoundException){}
            }
            desktopUpdatePending=app!=null&&NeedsDesktop(retry)&&updatePending(app);
            bool deferDesktop=desktopUpdatePending||settings.ContainsKey("deferDesktopComponents");
            bool desktopComponentsDeferred=deferDesktop;
            Func<bool> desktopReady=()=>{
                if(!desktopComponentsDeferred&&components.DesktopSafe)return true;
                desktopComponentsDeferred=true;
                return false;
            };
            Action requireDesktop=()=>{
                if(!desktopReady())throw new InvalidOperationException("桌面组件暂不可用，相关检查与修复已暂停。");
            };
            if(deferDesktop)emit("本次继续保存独立配置，桌面组件可在更新后重试。");
            else{
                if(!independent&&options.AllowClose)NativeProcessWorkflow.EnsureStopped(paths,app,services.Processes,true,options.ApprovedProcesses,emit);
                if(retry.Length==0&&services.Processes.List(paths,app).Count>0)throw new InvalidOperationException("完整初始化开始前需要确认关闭 Codex；应用仍在运行或已重新启动，配置尚未修改。请返回确认页重试。");
            }
            mode=Core.Value(settings,"cliMode","auto");if(!deferDesktop&&mode=="auto"&&retry.Length==0){mode=components.DetectCli();if(mode!="desktop-native"&&mode!="official-standalone")throw new InvalidOperationException("无法确认当前 CLI 类型，请在初始化中手动选择后再开始。");emit("初始化前保存的 CLI 选择："+Label(mode)+"；本次自动沿用，当前实例未核验。");}
            if(!independent){
                foreach(var name in new[]{"CODEX_CLI_PATH","CODEX_CODE_MODE_HOST_PATH"})before[name]=services.Registry.Get(name);
                components.CaptureSelection();
            }
            Progress("preflight","前置检查","complete","应用状态与 CLI 选择检查完成",1,total);
            for(int i=0;i<stages.Count;i++){
                var stage=stages[i];Progress(stage.stageId,stage.name,"running",stage.name,i+2,total);
                bool selectionAttempted=false;try{
                    switch(stage.stageId){
                    case "desktop":
                        if(deferDesktop)throw new IOException("桌面更新检查暂缓，可在结果页重试。");
                        var desktop=services.Desktop.Discover();
                        if(updatePending(desktop)){desktopUpdatePending=true;throw new IOException("Windows 正在处理桌面版更新，完成后可重试。");}
                        requireDesktop();
                        if(components.DesktopInstallerUpdateAvailable(desktop)){
                            desktopInstallerVersion=desktop.Version;
                            stage.state="incomplete";
                            stage.message="发现新版，等待通过官网安装器更新。";
                        }else stage.message="暂未发现可用的桌面更新，当前版本 "+desktop.Version+"。";
                        break;
                    case "base":
                        var requestedCua=options.Cua;options.AllowClose=false;options.ApprovedProcesses=null;
                        if(options.Cua&&!desktopReady()){options.Cua=false;emit("已暂缓电脑操作修复，基础配置照常保存。");}
                        var reconcile=new NativeDesktopReconcile(paths,services,options);NativeResult result;try{result=reconcile.Run(false);}finally{changes.AddRange(reconcile.Changes);}session=result.session;
                        verifiedCua=reconcile.CuaCheck;
                        foreach(var item in result.steps)emit(item.name+"："+item.message);
                        if(result.state!="complete"&&result.state!="partial"||result.steps.Any(x=>x.name=="配置与代理"&&x.state=="failed"))throw new IOException("基础初始化未完成；"+String.Join("；",result.steps.Where(x=>x.state=="failed").Select(x=>x.message)));
                        basePassed=true;
                        if(proxySaved!=null && !stages.Any(x=>x.stageId=="relay"))proxySaved();
                        if(requestedCua&&!options.Cua)throw new IOException("基础配置已保存。桌面组件暂不可用，电脑操作修复已暂停。");
                        if(result.state=="partial")throw new IOException("基础配置已保存，部分检查未完成，请查看日志。");
                        break;
                    case ThreadModelBackup.Stage:
                        if(!basePassed)throw new InvalidOperationException("基础配置尚未保存，请先重试基础初始化。");
                        if(deferDesktop||services.Processes.List(paths,app).Count>0)
                            throw new IOException("请等待桌面更新完成并退出 Codex 后重试，对话设置未修改。");
                        stage.message=ThreadModelBackup.Apply(paths.Home,(string)settings[ThreadModelBackup.Option],options.ParentModel,options.ParentEffort,ensureBackup);
                        break;
                    case "relay":
                        if(!basePassed)throw new InvalidOperationException("代理配置未保存，请先完成基础配置。");
                        var relayTarget=new System.Net.IPEndPoint(System.Net.IPAddress.Parse(options.ProxyHost),options.ProxyPort);
                        components.EnableRelay(relayTarget);
                        stage.message="远控转发已开启，上游代理 "+relayTarget;
                        break;
                    case "official":
                        if(deferDesktop&&services.Processes.List(paths,app).Count>0)throw new IOException("Codex 仍在运行，可稍后重试更新独立 CLI。");
                        components.OfficialCli(false);break;
                    case "guard":requireDesktop();components.Protection();break;
                    case OfficialCliAutoUpdate.Operation:
                        var enabled=(bool)settings[OfficialCliAutoUpdate.Option];
                        components.SetOfficialCliAutoUpdate(enabled);
                        stage.message=enabled?"已启用 · 登录 Windows 后在后台检查更新":"已停用";
                        break;
                    case "cli":
                        if(!basePassed)throw new InvalidOperationException("基础初始化未完成，未切换 CLI。");requireDesktop();if(mode=="official-standalone")components.OfficialCli(true);selectionAttempted=true;components.SelectCli(mode);components.VerifyCli(mode);applied=true;break;
                    case "browser":requireDesktop();components.Browser(verifiedCua);break;
                    case NativeBrowserTools.PlaywrightStage:
                        stage.message=components.Playwright(()=>ensureBackup().Include(paths.PlaywrightSkill,"playwright-skill.md"));
                        break;
                    case NativeBrowserTools.ChromeDevToolsStage:
                        if(!basePassed)throw new InvalidOperationException("基础配置尚未保存，请先重试基础初始化。");
                        stage.message=components.ChromeDevTools(()=>{ensureBackup();});
                        break;
                    }
                    if(stage.state==null){stage.state="complete";if(stage.message==null)stage.message=stage.stageId=="cli"?"已核对保存的 CLI 选择："+Label(mode)+"；重新打开 Codex 后使用":stage.stageId=="browser"?"浏览器组件已检查；可在对话里测试连接":stage.stageId=="base"?"所选配置与组件检查完成；真实环境运行状态待验收":"完成";}
                }catch(Exception ex){stage.state="incomplete";stage.message=ex.Message;if(stage.stageId=="cli")stage.message=stage.message.TrimEnd('。')+(selectionAttempted?Restore(before):"。现有 CLI 设置保留。");emit("【未完成】"+stage.name+"："+stage.message);}
                Progress(stage.stageId,stage.name,stage.state,stage.message,i+2,total);
            }
            if(applied)try{components.VerifyCli(mode);emit("保存的 CLI 选择："+Label(mode)+"；已核对保存的位置，重新打开 Codex 后使用");}catch(Exception ex){var stage=stages.First(x=>x.stageId=="cli");stage.state="incomplete";stage.message="保存的 CLI 路径核验失败："+ex.Message+Restore(before);Progress(stage.stageId,stage.name,stage.state,stage.message,stages.IndexOf(stage)+2,total);}
            return Finish(stages,basePassed,session,desktopUpdatePending,desktopInstallerVersion,desktopComponentsDeferred);
        }catch(Exception ex){Progress("preflight","前置检查","incomplete",ex.Message,1,total);stages.Insert(0,new DesktopStageResult{stageId="preflight",name="前置检查",state="incomplete",message=ex.Message});foreach(var stage in stages.Where(x=>x.state==null)){stage.state="skipped";stage.message="前置检查未通过，未执行。";}return Finish(stages,false,session,desktopUpdatePending);}
    }
    string Restore(Dictionary<string,RegistryValueState> before){try{foreach(var pair in before)services.Registry.Set(pair.Key,pair.Value);components.RestoreSelection();return "；已恢复初始化前的用户 CLI 路径设置。";}catch(Exception ex){return "；原 CLI 路径恢复未完成："+ex.Message;}}
    int Finish(List<DesktopStageResult> stages,bool basePassed,string session,bool desktopUpdatePending=false,string desktopInstallerVersion="",bool desktopComponentsDeferred=false){var state=!basePassed?"failed":stages.Any(x=>x.state!="complete"&&x.state!="skipped")?"partial":"complete";var summary=String.Join("\n",stages.Select(x=>x.name+"："+x.message));
        if(desktopUpdatePending||desktopComponentsDeferred)summary+="\n"+NativePackageHealth.UpdateHint;
        var effects=changes.Concat(components.Changes).ToArray();foreach(var effect in effects)emit("【配置生效】"+effect.name+"\n"+effect.Detail);var result=new{state=state,summary=summary,steps=stages,session=session,effects=effects,desktopUpdatePending,desktopComponentsDeferred,desktopInstallerVersion};if(session!=null)try{NativeData.Write(Path.Combine(session,"Desktop_Result.json"),NativeData.Json.Serialize(result));}catch(Exception ex){emit("初始化结果报告未能保存："+ex.Message);state=basePassed?"partial":"failed";summary+="\n结果报告："+ex.Message;}
        emit("@@INIT_RESULT@@"+Core.Json.Serialize(new{state=state,summary=summary,steps=stages,session=session,effects=effects,desktopUpdatePending,desktopComponentsDeferred,desktopInstallerVersion}));return state=="complete"?0:state=="partial"?2:1;}
    void Progress(string id,string title,string state,string detail,int step,int total){emit("@@PROGRESS@@"+Core.Json.Serialize(new{stageId=id,title=title,state=state,detail=detail,step=step,total=total}));}
    static DesktopStageResult Stage(string id,string name){return new DesktopStageResult{stageId=id,name=name};}
    static string Label(string mode){return mode=="official-standalone"?"官方独立 CLI":"桌面版原生 CLI";}
}
}
