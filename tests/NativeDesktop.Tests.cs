using File=CodexKit.Native.NativeFile;
using Directory=CodexKit.Native.NativeDirectory;
using System;using System.IO;using System.Linq;using System.Text;using System.Collections.Generic;using System.ComponentModel;using System.Xml;using CodexKit.Native;
namespace CodexKit {
internal static partial class NativeDesktopTests {
    static Dictionary<string,bool> checks=new Dictionary<string,bool>();static List<string> failures=new List<string>();static string root;
    static void Assert(bool value,string message){if(!value)throw new InvalidDataException(message);}
    static void Check(string name,Action body){try{body();checks[name]=true;}catch(Exception ex){checks[name]=false;failures.Add(name+"："+ex);}}
    internal static int Run(string outputRoot){root=Path.GetFullPath(outputRoot);Directory.CreateDirectory(root);checks.Clear();failures.Clear();
        VerifyThreadModels();
        Check("初始化仅在选中时开启远控转发，并可单独重试",()=>{
            var f=new Fixture();
            var settings=Settings();
            Assert(f.Run(settings,false)==0 && f.RelayTarget==null,"Default initialization enabled the relay");
            settings["remoteRelay"]=true;
            settings["proxyHost"]="127.0.0.4";
            f.Fail="relay";
            Assert(f.Run(settings,false,15432)==2 && f.Trace.Count(x=>x=="relay")==1,"Relay failure must be retryable");
            Assert(f.RelayTarget.Equals(new System.Net.IPEndPoint(System.Net.IPAddress.Parse("127.0.0.4"),15432)),"Wrong relay target");
            Assert(ProxyPortSettings.LoadAddress(f.P.Home).Port==15432,"Selected relay port not saved");
            f.Trace.Clear();f.Fail="";settings["retryStages"]="relay";
            Assert(f.Run(settings,false,15432)==0 && f.Trace.Contains("relay") && !f.Trace.Contains("desktop") && !f.Trace.Contains("browser"),"Relay-only retry ran unrelated stages");
            var timeline=new InitializationProgress();timeline.Reset(settings,false);timeline.Finish(f.Result());
            Assert(timeline.Stages.Single(x=>x.Id=="relay").State=="complete" && timeline.Summary.Contains("127.0.0.4:15432"),"Relay result missing from initialization");
            Assert(Core.WorkerNeedsAdmin("initialize",false,settings),"Relay-only retry missing elevation");
            settings["retryStages"]="browser";
            Assert(!Core.WorkerNeedsAdmin("initialize",false,settings) && !Core.WorkerNeedsAdmin("initialize-preflight",false,settings),"Unrelated operation elevated");
            settings.Remove("retryStages");Assert(Core.WorkerNeedsAdmin("initialize",false,settings),"Relay installation missing elevation");
            bool rejected=false;try{NativeDesktopWorkflow.Options(settings,0);}catch(ArgumentException){rejected=true;}
            Assert(rejected,"Accepted a relay without a proxy");
        });
        Check("代理排除项与注释保留",()=>{var o=new NativeOptions{Proxy=true,ProxyPort=3067};var original="NO_PROXY=localhost,internal.example,10.0.0.0/8\nPRIVATE_KEY=fixture\n";var result=NativeDesktopReconcile.EnvironmentText(original,o);Assert(result.Contains("internal.example")&&result.Contains("10.0.0.0/8")&&result.Contains("PRIVATE_KEY=fixture")&&NativeDesktopReconcile.EnvironmentText(result,o)==result,"proxy exclusions lost");});
        Check("单文件版本元数据与核心一致",()=>{var info=System.Diagnostics.FileVersionInfo.GetVersionInfo(System.Reflection.Assembly.GetExecutingAssembly().Location);Assert(info.FileVersion==Core.Version&&NativeData.Version==Core.Version,"file and core versions diverged");});
        Check("保存新代理后新连接切换且已建立连接继续传输",()=>{
            var f=new Fixture();
            string command=null;
            Action<System.Net.IPEndPoint> save=target=>{
                var o=NativeDesktopWorkflow.Options(Settings(),target.Port);
                o.ProxyHost=target.Address.ToString();
                var saved=new NativeDesktopReconcile(f.P,f.Services,o).Run(true);
                Assert(saved.state=="complete" && Convert.ToString(f.Registry.Get("HTTPS_PROXY").Value)==o.ProxyUrl,"proxy save");
                if(command==null){
                    RemoteRelayService.SyncSavedProxy(f.P.Home,null,ep=>{throw new Exception("Saving enabled a disabled relay");});
                    command=RemoteRelayService.CommandFor(target);
                }else{
                    bool applied=false;
                    RemoteRelayService.SyncSavedProxy(f.P.Home,command,ep=>{command=RemoteRelayService.CommandFor(ep);applied=true;});
                    Assert(applied,"Saved proxy was not applied to the active relay");
                }
            };
            var roundTrip=RemoteControlRelayTests.RoundTrip(save,()=>RemoteRelayService.ReadTarget(command));
            if(!roundTrip.Wait(TimeSpan.FromSeconds(15)))throw new TimeoutException("Timed out after saving the new upstream");
            roundTrip.GetAwaiter().GetResult();
        });
Check("代理文件一致仍补齐桌面持久代理",()=>{var f=new Fixture();var o=NativeDesktopWorkflow.Options(Settings(),3067);NativeData.Write(f.P.Env,NativeInitializer.ProxyText(o));f.AddDesktop(71,500);var r=new NativeDesktopReconcile(f.P,f.Services,o);var result=r.Run(true);Assert(result.state=="complete"&&result.session!=null,"missing user-only backup");Assert(Convert.ToString(f.Registry.Get("HTTPS_PROXY").Value)=="http://127.0.0.1:3067"&&Convert.ToString(f.Registry.Get("NODE_USE_ENV_PROXY").Value)=="1","desktop proxy not persisted");Assert(f.Process.Requested==0&&r.Changes.Count==1&&r.Changes[0].id=="env","live app touched or effect missing");Assert(new NativeDesktopReconcile(f.P,f.Services,o).Run(true).session==null,"unchanged proxy backed up again");NativeSession.Load(result.session,f.P).Restore(f.Registry);Assert(!f.Registry.Get("HTTPS_PROXY").Exists&&!f.Registry.Get("NODE_USE_ENV_PROXY").Exists,"original absence not restored");});
        Check("用户代理类型与排除项可精确回滚",()=>{var f=new Fixture();f.Registry.V["HTTP_PROXY"]=new RegistryValueState{Exists=true,Kind="ExpandString",Value="http://%PROXY_HOST%:81"};f.Registry.V["NO_PROXY"]=new RegistryValueState{Exists=true,Kind="String",Value="internal.example,10.0.0.0/8"};var o=NativeDesktopWorkflow.Options(Settings(),3067);var result=new NativeDesktopReconcile(f.P,f.Services,o).Run(true);var exclusions=Convert.ToString(f.Registry.Get("NO_PROXY").Value);Assert(exclusions.Contains("internal.example")&&exclusions.Contains("10.0.0.0/8")&&exclusions.Contains("::1"),"user exclusions lost");File.Delete(Path.Combine(result.session,"session.json"));NativeSession.Load(result.session,f.P).Restore(f.Registry);Assert(f.Registry.Get("HTTP_PROXY").Kind=="ExpandString"&&Convert.ToString(f.Registry.Get("HTTP_PROXY").Value)=="http://%PROXY_HOST%:81"&&Convert.ToString(f.Registry.Get("NO_PROXY").Value)=="internal.example,10.0.0.0/8","legacy rollback lost proxy values or types");});
        Check("关闭用户代理移除Node开关并保留排除项",()=>{var f=new Fixture();var o=NativeDesktopWorkflow.Options(Settings(),3067);new NativeDesktopReconcile(f.P,f.Services,o).Run(true);var exclusions=Convert.ToString(f.Registry.Get("NO_PROXY").Value);o.Proxy=false;var result=new NativeDesktopReconcile(f.P,f.Services,o).Run(true);Assert(result.state=="complete"&&!f.Registry.Get("HTTP_PROXY").Exists&&!f.Registry.Get("HTTPS_PROXY").Exists&&!f.Registry.Get("NODE_USE_ENV_PROXY").Exists,"user proxy still enabled");Assert(Convert.ToString(f.Registry.Get("NO_PROXY").Value)==exclusions,"exclusions removed");});
        Check("更新检查不执行下载或升级",()=>{var f=new Fixture();var c=f.Component();MakePackage(c.Current);f.Downloads.Online=true;Assert(!c.OfficialUpdateRequired(false)&&f.Downloads.FileCalls==0,"read-only version check");MakePackage(c.Current,"1.2.2");Assert(c.OfficialUpdateRequired(false)&&f.Downloads.FileCalls==0,"missing update decision");Assert(!c.DesktopUpdateAvailable()&&!f.Commands.Calls.Any(x=>x.Contains("--id")),"desktop check upgraded");f.Commands.Mode="restart";Assert(c.DesktopUpdateAvailable()&&!f.Commands.Calls.Any(x=>x.Contains("--id")),"update discovery");});
        Check("新模型的思考强度保存与回读",()=>{
            var f=new Fixture();var selected=Settings();
            selected["parentModel"]="gpt-6.3-astra";selected["parentEffort"]="persistent";
            selected["childAutoAssign"]=false;selected["childModel"]="future/model";selected["childEffort"]="extra_high";
            var options=NativeDesktopWorkflow.Options(selected,10808);
            var result=new NativeDesktopReconcile(f.P,f.Services,options).Run(false);
            var saved=CurrentModelSettings.Load(f.P.Home);
            Assert(result.state=="complete"&&saved.ParentEffort=="persistent"&&saved.ChildEffort=="extra_high","Model efforts did not round trip");
            var enabled=NativeData.Read(f.P.Config).Split('\n').Single(x=>x.StartsWith("enabled-reasoning-efforts"));
            Assert(enabled.Contains("\"persistent\"")&&enabled.Contains("\"extra_high\"")&&enabled.Contains("\"high\""),"Desktop effort list omitted selected values");
            options.ParentEffort="low\n";bool rejected=false;
            try{options.Validate(f.P);}catch(ArgumentException){rejected=true;}
            Assert(rejected,"Invalid effort accepted");
        });
        Check("合并保留UTF8签名与原始备份",()=>{var f=new Fixture();var original=new byte[]{239,187,191}.Concat(Encoding.UTF8.GetBytes("# 中文配置\r\napproval_policy = \"never\"\r\n")).ToArray();NativeData.WriteBytes(f.P.Config,original);var o=NativeDesktopWorkflow.Options(Settings(),10808);o.Cua=false;var result=new NativeDesktopReconcile(f.P,f.Services,o).Run(false);Assert(result.state=="complete"&&File.ReadAllBytes(f.P.Config).Take(3).SequenceEqual(new byte[]{239,187,191}),"BOM lost");NativeSession.Load(result.session,f.P).Restore(f.Registry);Assert(File.ReadAllBytes(f.P.Config).SequenceEqual(original),"backup bytes changed");});
        Check("配置合并保留权限多行值与未知表",()=>{var f=new Fixture();var original="approval_policy = { granular = { sandbox_approval = true } }\ncustom = '''保留\n[features]\n不是表头'''\n[desktop]\nconversationDetailMode = 'all'\n[features]\nunknown = true\n[plugins.\"example@repo\"]\nenabled = true\n[[custom_items]]\nname = '甲'\n[[custom_items]]\nname = '乙'\n";NativeData.Write(f.P.Config,original);var r=new NativeDesktopReconcile(f.P,f.Services,NativeDesktopWorkflow.Options(Settings(),3067));var merged=r.Configuration();Assert(merged.Contains("approval_policy = { granular = { sandbox_approval = true } }")&&merged.Contains("custom = '''保留\n[features]\n不是表头'''")&&merged.Contains("conversationDetailMode = 'all'")&&merged.Contains("unknown = true")&&merged.Contains("[[custom_items]]\nname = '乙'"),"lost unmanaged config");NativeData.Write(f.P.Config,merged);Assert(r.Configuration()==merged,"merge not stable");});
        Check("根级点键保留定义位置",()=>{
            var f=new Fixture();
            NativeData.Write(f.P.Config,"features.memories = true\nfeatures.context_management.experimental_mode = true\nfeatures.'multi_agent' = true\nagents.enabled = true\n");
            var o=NativeDesktopWorkflow.Options(Settings(),10808);o.Subagents=false;
            var reconcile=new NativeDesktopReconcile(f.P,f.Services,o);
            var merged=reconcile.Configuration();
            Assert(merged.Contains("features.context_management.experimental_mode = true")&&merged.Contains("agents.enabled = false")&&!merged.Contains("multi_agent")&&!merged.Contains("[features]")&&!merged.Contains("[agents]"),"dotted table redefined");
            NativeData.Write(f.P.Config,merged);
            Assert(reconcile.Configuration()==merged,"dotted merge unstable");
        });
        Check("关闭子代理同步旧配置中已启用的V2",()=>{
            var cases=new[]{
                new[]{"[features]\nmulti_agent = true\nmulti_agent_v2 = true # keep this note\n","multi_agent_v2 = false # keep this note"},
                new[]{"[features]\nmulti_agent = true\n[features.multi_agent_v2]\nenabled = true\nother = 'keep'\n","[features.multi_agent_v2]\nenabled = false\nother = 'keep'"},
                new[]{"features.multi_agent = true\nfeatures.multi_agent_v2.enabled = true\n","features.multi_agent_v2.enabled = false"},
                new[]{"[features]\nmulti_agent = true\nmulti_agent_v2.enabled = true\n","multi_agent_v2.enabled = false"},
                new[]{"[features]\nmulti_agent = true\nmulti_agent_v2 = { other = [\"enabled = true, [keep]\", { enabled = true }], 'enabled' = true }\n","multi_agent_v2 = { other = [\"enabled = true, [keep]\", { enabled = true }], 'enabled' = false }"},
                new[]{"features.multi_agent = true\nfeatures.multi_agent_v2 = { other = [\r\n  \"keep\"\r\n], enabled = true }\r\n","features.multi_agent_v2 = { other = [\r\n  \"keep\"\r\n], enabled = false }\r\n"}
            };
            var f=new Fixture();
            var o=NativeDesktopWorkflow.Options(Settings(),10808);
            var reconcile=new NativeDesktopReconcile(f.P,f.Services,o);
            foreach(var sample in cases){
                NativeData.Write(f.P.Config,sample[0]);o.Subagents=true;
                var enabled=reconcile.Configuration();
                Assert(ManagedToml.V2Enabled(sample[0])&&ManagedToml.V2Enabled(enabled)&&!enabled.Contains("multi_agent ="),"V2 selection lost on enable");
                o.Subagents=false;
                var disabled=reconcile.Configuration();
                Assert(disabled.Contains(sample[1])&&!disabled.Contains("multi_agent =")&&!ManagedToml.V2Enabled(disabled),"V2 selection not synced on disable");
                NativeData.Write(f.P.Config,disabled);
                Assert(reconcile.Configuration()==disabled,"V2 migration unstable");
            }
        });
        Check("启用子代理时主动开启V2",()=>{
            var f=new Fixture();
            var o=NativeDesktopWorkflow.Options(Settings(),10808);
            var reconcile=new NativeDesktopReconcile(f.P,f.Services,o);
            var cases=new[]{
                new[]{"[features]\nmulti_agent_v2 = false # keep this note\n","# keep this note"},
                new[]{"[features.multi_agent_v2]\nother = 'keep'\n","other = 'keep'"},
                new[]{"[features.multi_agent_v2]\n","[features.multi_agent_v2]"},
                new[]{"[features]\nmulti_agent_v2 = { other = { enabled = true } }\n","other = { enabled = true }"},
                new[]{"# fresh config\n","# fresh config"}
            };
            foreach(var sample in cases){
                NativeData.Write(f.P.Config,sample[0]);
                o.Subagents=false;
                var disabled=reconcile.Configuration();
                Assert(disabled.Contains(sample[0])&&!ManagedToml.V2Enabled(disabled),"disabling subagents modified an inactive V2 setting");
                o.Subagents=true;
                var enabled=reconcile.Configuration();
                var lines=NativeData.Normalize(enabled);
                Assert(lines.Contains(sample[1])&&ManagedToml.V2Enabled(enabled)&&lines.Contains("\n[agents]\nenabled = true\n"),"enabling subagents did not force V2 or discarded an unmanaged setting");
                Assert(lines.Contains("\nmax_concurrent_threads_per_session = 6\n")&&!lines.Contains("multi_agent ="),"default concurrency or legacy switch changed");
                NativeData.Write(f.P.Config,enabled);
                Assert(reconcile.Configuration()==enabled,"V2 enable was not idempotent");
            }
        });
        Check("迁移并发设置时保持V2实际子代理数",()=>{
            var f=new Fixture();
            var options=Settings();
            options["subagents"]=true;
            options["maxConcurrentSubagents"]=7L;
            const string original="[agents]\nmax_threads = 2\nmax_concurrent_threads_per_session = 3\njob_max_runtime_seconds = 120\n[features.multi_agent_v2]\nenabled = false\nmax_concurrent_threads_per_session = 4\nexpose_spawn_agent_model_overrides = false\nother = 'keep'\n";
            NativeData.Write(f.P.Config,original);
            var inherited=CurrentModelSettings.Load(f.P.Home);
            Assert(!inherited.Subagents&&inherited.MaxConcurrentSubagents==3,"inactive V2's thread total was not retained as a user preference");
            var o=NativeDesktopWorkflow.Options(options,10808);
            var reconcile=new NativeDesktopReconcile(f.P,f.Services,o);
            var enabled=reconcile.Configuration();
            Assert(enabled.Contains("\nmax_concurrent_threads_per_session = 7\n")&&enabled.Contains("\nmax_concurrent_threads_per_session = 8\n")&&ManagedToml.V2Enabled(enabled),"V2 counts the main thread while the general limit counts subagents");
            Assert(!enabled.Contains("max_threads =")&&enabled.Contains("job_max_runtime_seconds = 120")&&enabled.Contains("other = 'keep'")&&enabled.Contains("expose_spawn_agent_model_overrides = true"),"V2 migration left an obsolete alias, removed unrelated settings, or left model overrides disabled");
            NativeData.Write(f.P.Config,enabled);
            Assert(CurrentModelSettings.Load(f.P.Home).MaxConcurrentSubagents==7&&reconcile.Configuration()==enabled,"selected limit did not round trip or V2 migration was not idempotent");
            o.Subagents=false;
            var disabled=reconcile.Configuration();
            NativeData.Write(f.P.Config,disabled);
            var reopened=CurrentModelSettings.Load(f.P.Home);
            Assert(!reopened.Subagents&&reopened.MaxConcurrentSubagents==7&&disabled.Contains("\nmax_concurrent_threads_per_session = 8\n"),"disabling V2 lost the saved concurrent limit");
        });
        Check("无效并发数禁止桌面初始化写入",()=>{
            var f=new Fixture();
            var old=NativeData.Read(f.P.Config);
            var options=Settings();
            options["subagents"]=true;
            foreach(var invalid in new object[]{"",0,-1,1.5,long.MaxValue}){
                options["maxConcurrentSubagents"]=invalid;
                bool rejected=false;
                try{f.Run(options,false);}catch(ArgumentException){rejected=true;}
                Assert(rejected&&!Directory.Exists(f.P.BackupRoot)&&NativeData.Read(f.P.Config)==old&&f.Trace.Count==0,"desktop initialized with an invalid concurrent limit");
            }
        });
        Check("重试进度保留已完成项目",()=>{var p=new InitializationProgress();var s=Settings();p.Reset(s,true);foreach(var stage in p.Stages){stage.State="complete";stage.Detail="已完成并保留";}p.Stages.Single(x=>x.Id=="guard").State="incomplete";s["retryStages"]="guard";p.Reset(s,true);Assert(p.Stages.Single(x=>x.Id=="base").State=="complete"&&p.Stages.Single(x=>x.Id=="base").Detail=="已完成并保留"&&p.Stages.Single(x=>x.Id=="guard").State=="pending","retry progress lost");});
        Check("配置内联表冲突在备份写入前停止",()=>{var f=new Fixture();NativeData.Write(f.P.Config,"features = { multi_agent = false }\n");bool stopped=false;try{new NativeDesktopReconcile(f.P,f.Services,NativeDesktopWorkflow.Options(Settings(),10808)).Run(false);}catch(InvalidDataException){stopped=true;}Assert(stopped&&!Directory.Exists(f.P.BackupRoot)&&NativeData.Read(f.P.Config)=="features = { multi_agent = false }\n","ambiguous overwrite");});
        Check("代理定向修改保留其他变量",()=>{var o=new NativeOptions{Proxy=true,ProxyHost="127.0.0.1",ProxyPort=3067};var original="# private settings\r\nCUSTOM_SETTING=保留\r\nHTTPS_PROXY=http://old:1234\r\n";var merged=NativeDesktopReconcile.EnvironmentText(original,o);Assert(merged.Contains("CUSTOM_SETTING=保留\r\n")&&merged.Contains("HTTPS_PROXY=http://127.0.0.1:3067"),"lost env");Assert(NativeDesktopReconcile.EnvironmentText(merged,o)==merged,"env rewrite");o.Proxy=false;var direct=NativeDesktopReconcile.EnvironmentText(merged,o);Assert(!direct.Contains("HTTPS_PROXY=")&&direct.Contains("CUSTOM_SETTING=保留"),"disable proxy");});
        Check("重复配置检查不写文件不备份不关闭",()=>{var f=new Fixture();var o=NativeDesktopWorkflow.Options(Settings(),10808);o.Cua=false;var first=new NativeDesktopReconcile(f.P,f.Services,o).Run(false);Assert(first.state=="complete","initial reconcile");var files=new[]{f.P.Config,f.P.Env,f.P.Agents,f.P.RtkConfig};var times=files.ToDictionary(x=>x,x=>System.IO.File.GetLastWriteTimeUtc(NativePath.Io(x)));var count=Directory.GetDirectories(f.P.BackupRoot,"*").Length;f.AddDesktop(42,500);var second=new NativeDesktopReconcile(f.P,f.Services,o).Run(false);Assert(second.state=="complete"&&second.session==null&&files.All(x=>System.IO.File.GetLastWriteTimeUtc(NativePath.Io(x))==times[x])&&Directory.GetDirectories(f.P.BackupRoot,"*").Length==count&&f.Process.Requested==0,"unchanged state touched");Assert(!f.Commands.Calls.Any(x=>x.Contains("init ")),"RTK init repeated");});
        Check("自定义规则与身份文件原样保留且可回滚",()=>{var f=new Fixture();NativeData.Write(f.P.Agents,"# 项目约定\n自定义内容。\n");NativeData.Write(f.P.Env,"CUSTOM=保留\n");foreach(var name in new[]{"installation_id","auth.json","state_5.sqlite",".codex-global-state.json"})NativeData.Write(Path.Combine(f.P.Home,name),"identity fixture "+name);var o=NativeDesktopWorkflow.Options(Settings(),10808);o.Cua=false;var result=new NativeDesktopReconcile(f.P,f.Services,o).Run(false);Assert(result.state=="complete"&&NativeData.Read(f.P.Agents).StartsWith("# 项目约定\n自定义内容。"),"custom rules removed");foreach(var name in new[]{"installation_id","auth.json","state_5.sqlite",".codex-global-state.json"})Assert(NativeData.Read(Path.Combine(f.P.Home,name))=="identity fixture "+name,"identity touched");NativeSession.Load(result.session,f.P).Restore(f.Registry);Assert(NativeData.Read(f.P.Agents)=="# 项目约定\n自定义内容。\n"&&NativeData.Read(f.P.Env)=="CUSTOM=保留\n"&&NativeData.Read(f.P.Config)=="# old-config\n","backup bytes");});
        Check("失败重试只运行所选阶段",()=>{var f=new Fixture();var s=Settings();s["retryStages"]="guard";f.AddDesktop(42,500);var before=NativeData.Read(f.P.Config);Assert(f.Run(s,true)==0&&f.Trace.SequenceEqual(new[]{"capture","guard"})&&NativeData.Read(f.P.Config)==before&&f.Process.Requested==0,"retry ran healthy stages");});
        Check("失败基础项重试保留已准备文件",()=>{var f=new Fixture();var o=NativeDesktopWorkflow.Options(Settings(),10808);o.Cua=false;f.Commands.FailRtk=true;var result=new NativeDesktopReconcile(f.P,f.Services,o).Run(false);Assert(result.state=="partial"&&File.Exists(f.P.Agents),"stopped independent config steps");var before=System.IO.File.GetLastWriteTimeUtc(NativePath.Io(f.P.Config));f.Commands.FailRtk=false;Assert(new NativeDesktopReconcile(f.P,f.Services,o).Run(false).state=="complete"&&System.IO.File.GetLastWriteTimeUtc(NativePath.Io(f.P.Config))==before,"repeated config write");});
        Check("更新预检网络失败不阻止其他重试",()=>{var f=new Fixture();f.AddDesktop(42,500);f.Commands.Mode="network";var s=Settings();s["retryStages"]="desktop,official";var pre=Core.ReadJson(Core.Json.Serialize(NativeDesktopWorkflow.Preflight(f.P,f.Services,NativeDesktopWorkflow.Options(s,10808),s)));Assert(!Convert.ToBoolean(pre["requiresClose"])&&f.Process.Requested==0&&f.Log.Count(x=>x.Contains("更新预检未完成"))==1,"network failure interrupted retry or requested close");f.Fail="desktop";Assert(f.Run(s,false)==2&&f.Trace.Contains("official"),"independent retry did not continue");});
        Check("健康组件仍在完整初始化前确认关闭",()=>{var f=new Fixture();var s=Settings();var o=NativeDesktopWorkflow.Options(s,10808);new NativeCua(f.P,f.Services).Run(true,Path.Combine(root,"healthy-running-cua"));var repair=new NativeDesktopBrowser(f.P,f.Services,f.Log.Add);repair.Repair();f.AddDesktop(42,500);repair.Repair();var pre=Core.ReadJson(Core.Json.Serialize(NativeDesktopWorkflow.Preflight(f.P,f.Services,o,s)));Assert(((System.Collections.IList)pre["processes"]).Count==2&&Convert.ToInt32(pre["runningCount"])==2&&Convert.ToBoolean(pre["requiresClose"])&&f.Process.Requested==0,"full initialization missing close confirmation");});
        Check("必要文件替换才出现关闭原因",()=>{var f=new Fixture();f.AddDesktop(42,500);var s=Settings();s["cuaRepair"]=true;var o=NativeDesktopWorkflow.Options(s,10808);var pre=Core.ReadJson(Core.Json.Serialize(NativeDesktopWorkflow.Preflight(f.P,f.Services,o,s)));Assert(Convert.ToBoolean(pre["requiresClose"])&&((System.Collections.IList)pre["processes"]).Count==2&&Core.Json.Serialize(pre).Contains("中断"),"missing close impact");s["retryStages"]="cli";pre=Core.ReadJson(Core.Json.Serialize(NativeDesktopWorkflow.Preflight(f.P,f.Services,o,s)));Assert(!Convert.ToBoolean(pre["requiresClose"])&&f.Process.Requested==0,"unrelated retry closes app");});
        Check("Codex 升级时在确认关闭前暂停初始化",()=>{
            var f=new Fixture();f.AddDesktop(42,500);
            var settings=Settings();settings["allowCloseRunningApp"]=true;settings["closeApprovedProcesses"]="42:500,100042:500";
            var options=NativeDesktopWorkflow.Options(settings,10808);
            var report=Core.ReadJson(Core.Json.Serialize(NativeDesktopWorkflow.Preflight(f.P,f.Services,options,settings,app=>true)));
            Assert((bool)report["desktopUpdatePending"]&&!(bool)report["requiresClose"]&&((System.Collections.IList)report["processes"]).Count==0,"Upgrade requested app closure");
            var workflow=new NativeDesktopWorkflow(f.P,f.Services,settings,f,f.Log.Add,app=>true);
            Assert(workflow.Run(options,false)==2&&(bool)f.Result()["desktopUpdatePending"]&&f.Process.Requested==0
                &&!f.Trace.Any(x=>x=="desktop"||x=="browser"||x.StartsWith("select:"))&&f.Trace.Contains("official-auto-on")
                &&NativeData.Read(f.P.Config)!="# old-config\n","Active upgrade did not preserve independent setup and defer desktop changes");
            settings["allowCloseRunningApp"]=false;settings["retryStages"]="playwright";settings["playwrightCli"]=true;
            workflow=new NativeDesktopWorkflow(f.P,f.Services,settings,f,f.Log.Add,app=>true);
            Assert(workflow.Run(NativeDesktopWorkflow.Options(settings,10808),false)==0&&f.Trace.Contains("playwright")&&f.Process.Requested==0,"Upgrade blocked a retry that does not need the desktop package");
            var afterPreflight=new Fixture();afterPreflight.AddDesktop(42,500);
            var deferred=Settings();deferred["deferDesktopComponents"]=true;
            var safeRemainder=new NativeDesktopWorkflow(afterPreflight.P,afterPreflight.Services,deferred,afterPreflight,afterPreflight.Log.Add,app=>false);
            Assert(safeRemainder.Run(NativeDesktopWorkflow.Options(deferred,10808),true)==2&&afterPreflight.Process.Requested==0
                &&!afterPreflight.Trace.Contains("guard")&&!Core.WorkerNeedsAdmin("initialize",true,deferred),"Upgrade finishing during preflight still needs a safe, non-elevated partial run");
        });
        Check("官网安装器清理安装包和商店组件",()=>{
            var dir=Path.Combine(root,"installer-cleanup");Directory.CreateDirectory(dir);
            NativeData.Write(Path.Combine(dir,"ChatGPT Installer.exe"),"fixture");
            NativeData.Write(Path.Combine(dir,"Microsoft.Services.Store.winmd"),"fixture");
            OfficialDesktopInstaller.Cleanup(dir);
            Assert(!Directory.Exists(dir),"Temporary installer metadata left the directory occupied");
            OfficialDesktopInstaller.Cleanup(dir);
        });
        Check("桌面更新中文摘要保留版本号与真实状态",()=>{
            var before=new Version("26.1209.5187.0");var after=new Version("26.1212.2500.0");
            var summary=OfficialDesktopInstaller.UpdateAction+"："+OfficialDesktopInstaller.DescribeResult(before,after,()=>{}).Message;
            var progress=new InitializationProgress();progress.Reset(Settings(),false);
            progress.Finish(new Dictionary<string,object>{{"summary",summary},{"state","complete"}});
            Assert(progress.Summary==summary,"Completed desktop update appeared as a failure: "+progress.Summary);
            var failure="前置检查：无法核验 ChatGPT（PID 123）的路径或启动时间。";
            Assert(DesktopLocalization.TranslateText(failure,true)==failure,"Missing PID in process failure");
        });
        Check("官网安装器按已安装版本核对更新结果",()=>{
            var before=new Version("26.1201.5006.0");
            var after=new Version("26.1209.2433.0");
            int healthChecks=0;Action verify=()=>healthChecks++;
            var unchanged=OfficialDesktopInstaller.DescribeResult(before,before,verify);
            Assert(!unchanged.Confirmed&&unchanged.Message.Contains("仍为")&&healthChecks==0,"An unchanged package was reported as updated");
            var unhealthy=OfficialDesktopInstaller.DescribeResult(before,after,()=>{throw new IOException("正在更新");});
            Assert(!unhealthy.Confirmed&&unhealthy.Message.Contains("仍待确认"),"An unhealthy package was reported as updated");
            var updated=OfficialDesktopInstaller.DescribeResult(before,after,verify);
            Assert(updated.Confirmed&&updated.Message.Contains("已更新")&&healthChecks==1,"An updated package must pass the health check");
            Assert(!OfficialDesktopInstaller.DescribeResult(before,null,verify).Confirmed&&healthChecks==1,"A missing package was reported as updated");
            int attempts=0;
            var confirmed=OfficialDesktopInstaller.WaitForResult(()=>++attempts==1?unchanged:updated,TimeSpan.FromMilliseconds(1),TimeSpan.FromSeconds(5),System.Threading.CancellationToken.None).GetAwaiter().GetResult();
            Assert(confirmed==updated&&attempts==2,"Verification did not wait for the new package or stop when verified");
            var timedOut=OfficialDesktopInstaller.WaitForResult(()=>unchanged,TimeSpan.FromSeconds(3),TimeSpan.Zero,System.Threading.CancellationToken.None).GetAwaiter().GetResult();
            Assert(timedOut==unchanged&&!timedOut.Confirmed,"A timed-out check reported success");
            using(var cancellation=new System.Threading.CancellationTokenSource()){
                bool stopped=false;
                try{OfficialDesktopInstaller.WaitForResult(()=>{cancellation.Cancel();return unchanged;},TimeSpan.FromSeconds(3),TimeSpan.FromSeconds(60),cancellation.Token).GetAwaiter().GetResult();}
                catch(OperationCanceledException){stopped=true;}
                Assert(stopped,"Closing the update dialog did not stop verification");
            }
        });
        Check("只采用 Codex 的商店升级记录",()=>{
            var installed=new Version("26.1201.5006.0");
            const string marker="[Telemetry]: StateTransition :: ProductId = 9PLM9XGG6VKS ";
            Assert(NativeStoreUpdate.TransitionPending(marker+"PrevState = Pending NewState = Working",installed)==true,"missing download state");
            Assert(NativeStoreUpdate.TransitionPending(marker+"ContentId = OpenAI.Codex_26.1209.2433.0_x64__2p2nqsd0c76g0 NewState = BlockedOnUser",installed)==true,"missing waiting-to-install state");
            Assert(NativeStoreUpdate.TransitionPending(marker+"NewState = Completed",installed)==false,"completed update blocked initialization");
            Assert(NativeStoreUpdate.TransitionPending(marker+"ContentId = OpenAI.Codex_26.1201.5006.0_x64__2p2nqsd0c76g0 NewState = BlockedOnUser",installed)==false,"already installed update blocked initialization");
            Assert(NativeStoreUpdate.TransitionPending("[Telemetry]: StateTransition :: ProductId = unrelated NewState = Working",installed)==null,"other app blocked initialization");
        });
        Check("CLI模式相同不更改路径或关闭",()=>{var f=new Fixture();var c=f.Component();MakePackage(c.Current);f.AddDesktop(42,500);var before=Core.Json.Serialize(f.Registry.V);c.SelectCli("official-standalone");Assert(Core.Json.Serialize(f.Registry.V)==before&&!File.Exists(c.StateFile)&&f.Process.Requested==0,"unchanged CLI touched");});
        Check("本机凭证规则使用实际工作区并可关闭",()=>{
            var f=new Fixture();
            const string marker="<!-- BEGIN CODEX CREDENTIAL MANAGEMENT RULES -->";
            const string custom="# 本机自定义凭证规则\n保留现有约定。\n";
            NativeData.Write(f.P.Agents,custom);
            var settings=Settings();
            var index=Path.Combine(f.P.Workspace,"Config","Credentials","索引.md");
            Assert(f.Run(settings,false)==0,"initialization could not proceed without a personal index");
            var rules=NativeData.Read(f.P.Agents);
            Assert(rules.Contains(marker)&&rules.Contains(index)&&rules.Contains("先不要请用户复制密码")&&rules.Contains("只有助手实际清除并返回成功时")&&rules.StartsWith(custom),"credential rules lost the path or user text");
            Assert(!File.Exists(index),"initialization created a personal credential index");
            NativeData.Write(index,"fixture index");
            settings["credentialManagement"]=false;
            Assert(f.Run(settings,false)==0&&!NativeData.Read(f.P.Agents).Contains(marker)&&NativeData.Read(f.P.Agents).StartsWith(custom)&&NativeData.Read(index)=="fixture index","disabling changed personal credential data or retained the managed block");
            settings["credentialManagement"]=true;
            settings["folderManagement"]=false;
            Assert(f.Run(settings,false)==0&&!NativeData.Read(f.P.Agents).Contains(marker),"credential rules were enabled without folder management");
        });
        Check("独立切换命令和局部 CLI 重试均不可用",()=>{
            var f=new Fixture();
            foreach(var op in new[]{"guard-native","guard-current","guard-rollback"}){
                Assert(!NativeDesktopWorkflow.Handles(op),"legacy operation still routed: "+op);
                Assert(Core.Worker(new[]{"--worker",op,Guid.NewGuid().ToString("N"),"C","0","0",Core.Sid})==64,"worker accepted "+op);
            }
            var settings=Settings();settings["cliMode"]="desktop-native";settings["retryStages"]="cli";
            bool rejected=false;
            try{f.Run(settings,false);}catch(ArgumentException ex){rejected=ex.Message.Contains("完整初始化");}
            Assert(rejected&&f.Trace.Count==0&&!Directory.Exists(f.P.BackupRoot)&&Equals(f.Registry.Get("CODEX_CLI_PATH").Value,f.OriginalCli),"partial retry changed CLI");
        });
        Check("完整初始化可以双向选择 CLI",()=>{
            var f=new Fixture();var c=f.Component();MakePackage(c.Current);
            f.CliSelection=c;
            var settings=Settings();settings["desktopUpdate"]=false;settings["officialCliUpdate"]=false;settings["browserRepair"]=false;
            foreach(var mode in new[]{"desktop-native","official-standalone"}){
                settings["cliMode"]=mode;
                Assert(f.Run(settings,false)==0&&c.DetectCli()==mode,"full initialization did not apply "+mode);
            }
            Assert(f.Trace.Count(x=>x=="official-auto-on")==2,"CLI selection must use the simulated login task");
        });
        Check("CLI 缓存回滚只适用于官方独立模式",()=>{
            var f=new Fixture();var c=f.Component();MakePackage(c.Current);
            var cached=Path.Combine(c.Standalone,"releases","1.2.2-fixture");MakePackage(cached,"1.2.2");
            c.RollbackStandaloneVersion(cached);
            Assert(Equals(f.Registry.Get("CODEX_CLI_PATH").Value,Path.Combine(cached,"bin","codex.exe")),"standalone version rollback failed");
            f.Registry.V.Remove("CODEX_CLI_PATH");bool rejected=false;
            try{c.RollbackStandaloneVersion(cached);}catch(InvalidOperationException){rejected=true;}
            Assert(rejected&&!f.Registry.Get("CODEX_CLI_PATH").Exists,"rollback switched desktop CLI type");
        });
        Check("桌面配置回滚保留当前 CLI 环境和文件",()=>{
            var f=new Fixture();var legacy=Path.Combine(f.P.LegacyCli,"codex-latest.exe");
            NativeData.Write(legacy,"old legacy CLI");
            var backup=NativeSession.Create(f.P,f.Registry,true);
            NativeData.Write(f.P.Config,"updated config");NativeData.Write(legacy,"current legacy CLI");
            f.Registry.V.Remove("CODEX_CLI_PATH");
            f.Registry.Set("CODEX_CODE_MODE_HOST_PATH",new RegistryValueState{Exists=true,Kind="String",Value="current host"});
            var options=NativeDesktopWorkflow.Options(Settings(),10808);
            var engine=new NativeInitializer(f.P,f.Services);
            var result=engine.Run("rollback",options,backup.root,preserveCli:true);
            Assert(result.state=="complete"&&NativeData.Read(f.P.Config)=="# old-config\n"&&NativeData.Read(legacy)=="current legacy CLI","configuration rollback touched CLI files");
            Assert(!f.Registry.Get("CODEX_CLI_PATH").Exists&&Equals(f.Registry.Get("CODEX_CODE_MODE_HOST_PATH").Value,"current host"),"configuration rollback changed CLI selection");
            result=engine.Run("reset",options,null,preserveCli:true);
            Assert(result.state=="complete"&&Equals(f.Registry.Get("CODEX_CODE_MODE_HOST_PATH").Value,"current host")&&NativeData.Read(legacy)=="current legacy CLI","configuration reset changed the CLI environment");
        });
        Check("登录维护不因原生组件缺失而换用独立 CLI",()=>{
            var f=new Fixture();var c=f.Component();MakePackage(c.Current);
            f.Registry.V.Remove("CODEX_CLI_PATH");
            NativeData.Write(c.StateFile,"{\"Installed\":true,\"NativeGuard\":true}");
            File.Delete(Path.Combine(f.Services.Desktop.Discover().Install,"app","resources","codex.exe"));bool failed=false;
            try{c.AutoMaintain();}catch(FileNotFoundException){failed=true;}
            Assert(failed&&!f.Registry.Get("CODEX_CLI_PATH").Exists,"login fallback changed CLI type");
        });
        Check("启动保护相同不重复替换和注册",()=>{var f=new Fixture();var c=f.Component();MakePackage(c.Current);c.Protection();var installed=Path.Combine(c.GuardRoot,"CodexInitKit.Guard.exe");var before=System.IO.File.GetLastWriteTimeUtc(NativePath.Io(installed));c.Protection();Assert(f.GuardRegistrations==1&&System.IO.File.GetLastWriteTimeUtc(NativePath.Io(installed))==before,"guard repeated");});
        Check("准备完成不冒充测试浏览器连接",()=>{var f=new Fixture();Assert(f.Run(Settings(),false)==0,"workflow");var result=Core.Json.Serialize(f.Result());Assert(result.Contains("可在对话里测试连接")&&!result.Contains("启动准备"),"missing acceptance boundary");});
        Check("浏览器工具默认跳过，单项失败可独立重试",()=>{
            var f=new Fixture();var options=Settings();
            Assert(f.Run(options,false)==0&&!f.Trace.Contains("playwright")&&!f.Trace.Contains("chrome-devtools")
                &&!File.Exists(f.P.PlaywrightSkill),"default browser tools");
            options["playwrightCli"]=true;options["chromeDevToolsMcp"]=true;
            f.Trace.Clear();f.Fail="playwright";
            Assert(f.Run(options,false)==2&&f.Trace.Contains("playwright")&&f.Trace.Contains("chrome-devtools"),"browser tool failure stopped the other");
            f.Trace.Clear();f.Fail="";options["retryStages"]="playwright";
            Assert(f.Run(options,false)==0&&f.Trace.SequenceEqual(new[]{"playwright"}),"unrelated stage ran on retry");
        });
        Check("浏览器工具识别已安装并独立卸载",()=>{
            var paths=BrowserToolsFiles(Path.Combine(root,"browser-tools-detection"));
            var tools=new NativeBrowserTools(paths,new NativeServices(),null);
            Assert(tools.PlaywrightInstallation()==BrowserToolInstallation.Managed&&tools.ChromeInstallation()==BrowserToolInstallation.Managed,"previous install not detected");
            tools.UninstallPlaywright();
            Assert(tools.PlaywrightInstallation()==BrowserToolInstallation.None&&tools.ChromeInstallation()==BrowserToolInstallation.Managed,"Playwright removal affected MCP");
            Assert(!File.Exists(paths.PlaywrightSkill)&&!Directory.Exists(Path.Combine(paths.Home,"browser-tools","playwright-browsers")),"Playwright files left in active location");
            tools.UninstallChromeDevTools();
            Assert(tools.ChromeInstallation()==BrowserToolInstallation.None&&NativeData.Read(paths.Config).Contains("# keep\r\n[mcp_servers.other]"),"MCP removal changed another service");
            Assert(System.IO.Directory.GetFiles(Path.Combine(paths.BackupRoot,"BrowserTools"),"*",SearchOption.AllDirectories).Length==2,"uninstall backups missing");
            Assert(!Core.NeedsAdmin(NativeBrowserTools.RemovePlaywrightOperation)&&!Core.NeedsAdmin(NativeBrowserTools.RemoveChromeDevToolsOperation),"optional uninstall required elevation");
        });
        Check("Playwright 安装不下载 Firefox，独立下载步骤仅运行一次",()=>{
            var paths=BrowserToolsFiles(Path.Combine(root,"playwright-firefox-optional"),false);
            File.Delete(paths.PlaywrightSkill);
            var commands=new CommandsFake{P=paths};
            var tools=new NativeBrowserTools(paths,new NativeServices{Commands=commands},null);
            int changes=0;
            commands.FailPlaywright=true;
            bool failed=false;
            try{tools.InstallPlaywright(()=>changes++);}catch(IOException){failed=true;}
            Assert(failed&&changes==0&&!File.Exists(paths.PlaywrightSkill),"failed Playwright check wrote the skill");
            commands.FailPlaywright=false;
            commands.Calls.Clear();
            tools.InstallPlaywright(()=>changes++);
            Assert(changes==1&&commands.Calls.Count==1&&commands.Calls[0].EndsWith("--version"),"Playwright installation attempted a browser download");
            Assert(tools.PlaywrightInstallation()==BrowserToolInstallation.Managed&&!tools.PlaywrightFirefoxDownloaded(),"missing Firefox blocked installed status");
            var skill=NativeData.Read(paths.PlaywrightSkill);
            Assert(skill.Contains("默认使用 Playwright CLI 和首选浏览器")&&skill.Contains("精确读取，精简返回")
                &&skill.Contains("browser-preference")
                &&skill.Contains("attach --extension=chrome --init-kit-manual-approval"),"missing Playwright workflow");
            var browserTools=Path.Combine(paths.Home,"browser-tools");
            var windowScript=Path.Combine(browserTools,"playwright-window-mode.cjs");
            Assert(NativeData.Read(windowScript)==NativeData.Resource("PlaywrightWindowMode.cjs")
                &&NativeData.Read(Path.Combine(browserTools,"playwright-launcher.cjs")).Contains("playwright-window-mode.cjs")
                &&skill.Contains("独立浏览器默认有窗口"),"missing Playwright window settings");
            Assert(!tools.PlaywrightRulesNeedUpdate(),"new install reported outdated skill");
            tools.InstallPlaywright(()=>changes++);
            Assert(changes==1&&commands.Calls.Count==1,"current install reapplied the rule");
            tools.PreparePlaywrightFirefox();
            Assert(commands.Calls.Count==2&&commands.Calls[1].EndsWith("install-browser firefox")&&tools.PlaywrightFirefoxReady(),"Firefox did not prepare the private browser and shortcut preference");
            tools.PreparePlaywrightFirefox();
            Assert(commands.Calls.Count==2&&!Core.NeedsAdmin(NativeBrowserTools.InstallFirefoxOperation),"Firefox was redownloaded or requested elevation");
        });
        Check("修复缺失后台设置的 Playwright 入口并保留个人选择",()=>{
            var paths=BrowserToolsFiles(Path.Combine(root,"playwright-launcher-repair"),false);
            var commands=new CommandsFake{P=paths};
            var services=new NativeServices{Commands=commands};
            var tools=new NativeBrowserTools(paths,services,null);
            tools.InstallPlaywright(()=>{});
            tools.SavePlaywrightPreferredBrowser("msedge");
            tools.ManageChromeTabs=false;
            var file=Path.Combine(paths.Home,"browser-tools","playwright-launcher.cjs");
            var expected=NativeData.Read(file);
            NativeData.Write(file,expected.Replace("process.env.PLAYWRIGHT_MCP_BACKGROUND ||= '1';",""));
            tools=new NativeBrowserTools(paths,services,null);
            Assert(tools.PlaywrightRulesNeedUpdate(),"Incomplete launcher was reported current");
            int writes=0;
            tools.InstallPlaywright(()=>writes++);
            Assert(tools.IntegrationChanged&&NativeData.Read(file)==expected&&writes==0,"Launcher repair changed the skill or did not restore the entry");
            var calls=commands.Calls.Count;
            tools=new NativeBrowserTools(paths,services,null);
            tools.InstallPlaywright(()=>writes++);
            Assert(commands.Calls.Count==calls&&writes==0&&!tools.IntegrationChanged&&!tools.PlaywrightRulesNeedUpdate(),"Unchanged installation repeated setup");
            Assert(!tools.ManageChromeTabs&&tools.PlaywrightPreferredBrowser()=="msedge","Repair reset browser settings");
        });
        Check("Playwright 只更新本工具已启用的技能",()=>{
            var paths=BrowserToolsFiles(Path.Combine(root,"playwright-rules-update"),false);
            var commands=new CommandsFake{P=paths};
            var tools=new NativeBrowserTools(paths,new NativeServices{Commands=commands},null);
            Assert(tools.PlaywrightRulesNeedUpdate(),"legacy managed skill not detected");
            int changes=0;
            tools.InstallPlaywright(()=>changes++);
            Assert(changes==1&&!tools.PlaywrightRulesNeedUpdate(),"managed skill not updated");
            Assert(tools.PlaywrightPreferredBrowser()=="","no preference should require an explicit choice");
            var tabFile=Path.Combine(paths.Home,"browser-tools","playwright-tabs.cjs");
            Assert(tools.ManageChromeTabs&&NativeData.Read(tabFile)==NativeData.Resource("PlaywrightTabs.cjs"),"missing Chrome tab helper");
            var launcher=NativeData.Read(Path.Combine(paths.Home,"browser-tools","playwright-launcher.cjs"));
            Assert(launcher.Contains("tabs.isChromeAttach")&&launcher.Contains("tabs.needsTarget")
                &&NativeData.Read(Path.Combine(paths.Home,"browser-tools","playwright-pair.cjs")).Contains("--dns-result-order=ipv4first")
                &&NativeData.Read(paths.PlaywrightSkill).Contains("--document="),"missing Chrome connection or document safeguards");
            tools.ManageChromeTabs=false;
            Assert(!new NativeBrowserTools(paths,new NativeServices(),null).ManageChromeTabs,"lost tab preference");
            tools.ManageChromeTabs=true;
            Assert(tools.ManageChromeTabs,"cannot re-enable Chrome tab management");
            tools.SavePlaywrightPreferredBrowser("firefox");
            Assert(new NativeBrowserTools(paths,new NativeServices(),null).PlaywrightPreferredBrowser()=="firefox","Firefox preference not inherited");
            tools.SavePlaywrightPreferredBrowser("msedge");
            Assert(tools.PlaywrightPreferredBrowser()=="msedge"&&commands.Calls.Count==1,"selecting a browser performed setup work");
            tools.UninstallPlaywright();
            Assert(!File.Exists(paths.PlaywrightSkill)&&!tools.PlaywrightRulesNeedUpdate()&&tools.PlaywrightPreferredBrowser()==""
                &&!File.Exists(Path.Combine(paths.Home,"browser-tools","playwright-window-mode.cjs")),"uninstalled skill, window script, or preference was retained");
            tools.SavePlaywrightPreferredBrowser("chrome");
            Assert(tools.PlaywrightPreferredBrowser()=="chrome"&&!File.Exists(paths.PlaywrightSkill),"pre-initialization browser preference activated the skill");
            var external=Path.Combine(paths.Home,"external");
            paths.SearchPath=external;
            NativeData.Write(Path.Combine(external,"playwright-cli.cmd"),"fixture");
            NativeData.Write(Path.Combine(external,@"node_modules\@playwright\cli\playwright-cli.js"),"fixture");
            Assert(tools.PlaywrightInstallation()==BrowserToolInstallation.External,"external installation not detected");
            tools.InstallPlaywright(()=>changes++);
            Assert(changes==1&&!File.Exists(paths.PlaywrightSkill)&&!tools.PlaywrightRulesNeedUpdate(),"external install received managed rules");
        });
        Check("Chrome DevTools 卸载保留其他内联及自定义 MCP 配置",()=>{
            const string inline="mcp_servers = { chrome-devtools.command = 'external', other = {command = 'other'}, chrome-devtools.args = ['mcp'] } # keep\r\n";
            var paths=new NativePaths{Home=Path.Combine(root,"browser-tools-external"),Documents=Path.Combine(root,"browser-tools-external-docs")};
            NativeData.WriteBytes(paths.Config,new byte[]{239,187,191}.Concat(Encoding.UTF8.GetBytes(inline)).ToArray());
            var tools=new NativeBrowserTools(paths,new NativeServices(),null);
            Assert(tools.ChromeInstallation()==BrowserToolInstallation.External,"outside Chrome registration not detected");
            tools.UninstallChromeDevTools();
            var after=NativeData.Read(paths.Config);
            Assert(!after.Contains("chrome-devtools")&&after.Contains("other = {command = 'other'}")&&after.EndsWith("# keep\r\n"),"inline removal overreached");
            Assert(File.ReadAllBytes(paths.Config).Take(3).SequenceEqual(new byte[]{239,187,191}),"config encoding changed");
        });
        Check("单文件内置原生入口",()=>{foreach(var op in new[]{"initialize","initialize-preflight","status","proxy","cua-check","cua-repair"})Assert(NativeDesktopWorkflow.Handles(op)&&!Core.NeedsAdmin(op),"native routing "+op);Assert(NativeDesktopWorkflow.Handles("initialize")&&!NativeDesktopWorkflow.Handles("guard-uninstall"),"legacy boundary");foreach(var name in new[]{"Desktop.RtkRules.md","Desktop.AntiOverDefense.md","Desktop.WorkJournal.md","Desktop.CommandLineFirst.md","Desktop.FolderRules.md","Desktop.SubagentRules.md"})Assert(NativeData.Resource(name).Length>20,"embedded "+name);});
        Check("桌面选项默认值与模型保留",()=>{var options=NativeDesktopWorkflow.Options(null,10808);Assert(options.DesktopProfile&&!options.Subagents&&options.Memories&&options.AntiOverDefense&&options.WorkJournal&&options.CommandLineFirst&&options.ParentEffort=="medium"&&options.ChildEffort=="medium","default mapping");var custom=Settings();custom["parentModel"]="custom-parent";custom["childModel"]="custom-child";custom["parentEffort"]="max";custom["childEffort"]="high";options=NativeDesktopWorkflow.Options(custom,3067);Assert(options.ParentModel=="custom-parent"&&options.ChildModel=="custom-child"&&options.ProxyPort==3067&&options.ParentEffort=="max","inherited models");});
        foreach(bool memory in new[]{false,true})foreach(bool sub in new[]{false,true}){bool a=memory,b=sub;Check("记忆配置_"+a+"_子代理_"+b,()=>{var f=new Fixture();var options=NativeDesktopWorkflow.Options(Settings(),0);options.Memories=a;options.Subagents=b;var config=NativeInitializer.Config(f.P,options);Assert(config.Contains("memories = "+a.ToString().ToLowerInvariant())&&config.Contains("generate_memories = "+a.ToString().ToLowerInvariant())&&config.Contains("use_memories = "+a.ToString().ToLowerInvariant()),"memory config");Assert(!config.Contains("default_subagent_"),"Auto assignment pinned child defaults");});}
        foreach(bool anti in new[]{false,true})foreach(bool journal in new[]{false,true})foreach(bool command in new[]{false,true}){bool a=anti,b=journal,c=command;Check("中文规则独立勾选_"+a+b+c,()=>{var f=new Fixture();var o=NativeDesktopWorkflow.Options(Settings(),0);o.AntiOverDefense=a;o.WorkJournal=b;o.CommandLineFirst=c;var text=NativeInitializer.Rules(f.P,o);Assert(text.Contains("# RTK")&&!text.StartsWith("@")&&!text.Contains("\nGOAL\n")&&text.Contains("\n目标\n"),"Chinese inline RTK");Assert(text.Contains("## 防止过度防御")==a&&text.Contains("## 按需笔记与文档管理")==b&&text.Contains("## 优先使用命令行")==c,"independent rules");Assert(!text.Contains("SUBAGENTS")&&!text.Contains("BEGIN CODEX LUNA PROMPT"),"disabled subagents");});}
        Check("开源参考可单独开启和移除",()=>{
            var f=new Fixture();
            const string marker="<!-- BEGIN CODEX OPEN SOURCE REFERENCE RULES -->";
            const string userText="## 用户自己的开源案例笔记";
            var settings=Settings();
            var enabled=NativeInitializer.Rules(f.P,NativeDesktopWorkflow.Options(settings,0));
            Assert(enabled.Contains(marker),"missing default open source guidance");
            var applied=NativeDesktopReconcile.RulesText(userText,enabled,f.P);
            Assert(NativeDesktopReconcile.RulesText(applied,enabled,f.P)==applied,"repeat initialization duplicated rules");
            settings["openSourceReference"]=false;
            var disabled=NativeInitializer.Rules(f.P,NativeDesktopWorkflow.Options(settings,0));
            var removed=NativeDesktopReconcile.RulesText(applied,disabled,f.P);
            Assert(!removed.Contains(marker)&&removed.Contains(userText)&&removed.Contains("## 优先使用命令行"),"unchecking removed unrelated content or kept guidance");
        });
        Check("原生任务完整完成协议",()=>{var f=new Fixture();var options=Settings();var result=f.Run(options,true);Assert(result==0&&f.Trace.SequenceEqual(new[]{"detect","capture","official","guard","official-auto-on","official-missing","select:official-standalone","verify:official-standalone","browser","desktop","verify:official-standalone"}),String.Join(",",f.Trace));var report=f.Result();Assert((string)report["state"]=="complete"&&f.Log.Any(x=>x.Contains("\"stageId\":\"base\"")),"result and progress");Assert(NativeData.Read(f.P.Config).Contains("generate_memories = true")&&NativeData.Read(f.P.Agents).Contains("按需笔记"),"real isolated generation");});
        Check("基础个别失败保留配置并继续独立操作",()=>{var f=new Fixture();f.Commands.FailRtk=true;Assert(f.Run(Settings(),true)==2,"partial code");Assert(f.Trace.Contains("official")&&f.Trace.Contains("guard")&&f.Trace.Contains("browser")&&f.Trace.Any(x=>x.StartsWith("select:"))&&!f.Trace.Contains("restore"),"independent steps stopped");Assert(File.Exists(f.P.Config)&&File.Exists(f.P.Agents),"prepared config lost");});
        Check("有新版时只在初始化末尾交给官网安装器",()=>{
            var f=new Fixture{OfferDesktopUpdate=true};
            Assert(f.Run(Settings(),true)==2&&Core.Value(f.Result(),"desktopInstallerVersion","")=="26.1.0.0"&&f.Trace.IndexOf("desktop")>f.Trace.IndexOf("browser"),"The installer was not handed off after configuration");
            var latest=new Fixture();
            Assert(latest.Run(Settings(),true)==0&&Core.Value(latest.Result(),"desktopInstallerVersion","")=="","The latest version requested an installer");
        });
        Check("WinGet 漏列时仍可通过 OpenAI 版本清单发现桌面更新",()=>{
            var f=new Fixture();var component=f.Component();
            f.Downloads.Online=true;
            f.Downloads.DesktopManifest="{\"schemaVersion\":1,\"packageIdentity\":\"OpenAI.Codex\",\"storeProductId\":\"9PLM9XGG6VKS\",\"buildVersion\":\"26.1209.2433.0\",\"releaseVersion\":\"26.1209.21633\"}";
            f.Commands.Mode="no-installed-match";
            Assert(component.DesktopInstallerUpdateAvailable(new OfficialDesktop{Version="26.1201.5006.0"}),"Official information did not detect the missed update");
            Assert(!component.DesktopInstallerUpdateAvailable(new OfficialDesktop{Version="26.1209.2433.0"})&&!f.Commands.Calls.Any(x=>x.StartsWith("winget"))&&f.Downloads.FileCalls==0,"Official check ran the Store or downloaded an installer");
            f.Downloads.DesktopManifest=f.Downloads.DesktopManifest.Replace("OpenAI.Codex","Other.App");
            bool unknown=false;
            try{component.DesktopInstallerUpdateAvailable(new OfficialDesktop{Version="26.1201.5006.0"});}
            catch(IOException ex){unknown=ex.Message.Contains("未能确认");}
            Assert(unknown,"Unrecognized package and missing Store match were reported as current");
            f.Commands.Mode="restart";
            Assert(component.DesktopInstallerUpdateAvailable(new OfficialDesktop{Version="26.1.0.0"}),"Store fallback did not detect its update");
        });
        Check("已有最新桌面版时立即结束官网更新检查",()=>{
            var f=new Fixture();
            var installed=f.Services.Desktop.Discover();
            var before=new Version("26.1209.2433.0");
            installed.Version=before.ToString();
            f.Downloads.Online=true;
            f.Downloads.DesktopManifest="{\"schemaVersion\":1,\"packageIdentity\":\"OpenAI.Codex\",\"storeProductId\":\"9PLM9XGG6VKS\",\"buildVersion\":\"26.1209.2433.0\"}";
            int healthChecks=0;
            Action<OfficialDesktop> verify=app=>healthChecks++;
            var result=OfficialDesktopInstaller.CheckAlreadyCurrent(before,f.Services.Desktop,f.Downloads,verify);
            Assert(result!=null&&result.Confirmed&&healthChecks==1&&f.Downloads.FileCalls==0&&result.Message.Contains(before.ToString()),"A current desktop package still needed the installer");
            Assert(OfficialDesktopInstaller.CheckAlreadyCurrent(before,f.Services.Desktop,f.Downloads,app=>{throw new IOException("更新中");})==null,"An unhealthy package was accepted as current");
            f.Downloads.DesktopManifest=f.Downloads.DesktopManifest.Replace("26.1209.2433.0","26.1211.1.0");
            Assert(OfficialDesktopInstaller.CheckAlreadyCurrent(before,f.Services.Desktop,f.Downloads,verify)==null&&healthChecks==1,"An available update was skipped");
            f.Downloads.Online=false;
            Assert(OfficialDesktopInstaller.CheckAlreadyCurrent(before,f.Services.Desktop,f.Downloads,verify)==null,"A failed version request was treated as up to date");
        });
        Check("普通更新失败不暂停依赖功能",()=>{var f=new Fixture();f.Fail="desktop";Assert(f.Run(Settings(),true)==2&&f.Trace.Contains("browser")&&f.Trace.Any(x=>x.StartsWith("select:")),"safe desktop failure continued");});
        Check("等待重启暂停依赖但保留配置",()=>{var f=new Fixture();f.Fail="desktop";f.Safe=false;Assert(f.Run(Settings(),true)==2&&File.Exists(f.P.Config)&&!f.Trace.Contains("guard")&&!f.Trace.Contains("browser")&&!f.Trace.Contains("websocket"),"unsafe dependency gating");});
        Check("桌面包暂不可用且升级标记已消失时保留更新指引",()=>{
            var f=new Fixture();f.Safe=false;
            var settings=Settings();settings["cuaRepair"]=true;
            var workflow=new NativeDesktopWorkflow(f.P,f.Services,settings,f,f.Log.Add,app=>false);
            Assert(workflow.Run(NativeDesktopWorkflow.Options(settings,10808),true)==2,"Expected a partial run");
            var report=f.Result();
            Assert(!(bool)report["desktopUpdatePending"]&&Core.Value(report,"desktopComponentsDeferred","")=="True"
                &&Core.Value(report,"summary","").Contains("左下角")&&File.Exists(f.P.Config),"Missing guidance for unavailable desktop components");
            settings["retryStages"]="browser";
            var failed=new Fixture();failed.Fail="browser";
            Assert(failed.Run(settings,false)==2&&!Core.Value(failed.Result(),"summary","").Contains("左下角"),"Unrelated browser error triggered update guidance");
        });
        Check("手动选择优先自动检测",()=>{var f=new Fixture();var s=Settings();s["cliMode"]="desktop-native";Assert(f.Run(s,false)==0&&!f.Trace.Contains("detect")&&!f.Trace.Contains("official-missing")&&f.Trace.Contains("select:desktop-native"),"manual selection");});
        Check("未知CLI在备份重建前停止",()=>{var f=new Fixture();f.Mode="unknown";Assert(f.Run(Settings(),false)==1&&!Directory.Exists(f.P.BackupRoot)&&NativeData.Read(f.P.Config)=="# old-config\n","unknown CLI mutation");});
        Check("完整初始化未授权关闭时不修改配置",()=>{var f=new Fixture();f.AddDesktop(42,500);var s=Settings();s["cuaRepair"]=false;var before=NativeData.Read(f.P.Config);Assert(f.Run(s,false)==1&&NativeData.Read(f.P.Config)==before&&!Directory.Exists(f.P.BackupRoot)&&f.Process.Requested==0,"unapproved close or write");});
        Check("同意关闭使用预检身份且只执行一次",()=>{var f=new Fixture();f.AddDesktop(42,500);var s=Settings();s["allowCloseRunningApp"]=true;s["closeApprovedProcesses"]="42:500,100042:500";Assert(f.Run(s,false)==0&&f.Process.Requested==2,"approved identity");});
        Check("进程身份变化停止且不修改",()=>{var f=new Fixture();f.AddDesktop(42,501);var s=Settings();s["allowCloseRunningApp"]=true;s["closeApprovedProcesses"]="42:500";Assert(f.Run(s,false)==1&&f.Process.Requested==0&&!Directory.Exists(f.P.BackupRoot),"changed process");});
        Check("最终CLI核验失败恢复路径与模式",()=>{var f=new Fixture();f.VerifyFailure=2;Assert(f.Run(Settings(),false)==2&&f.Trace.Contains("restore")&&Convert.ToString(f.Registry.Get("CODEX_CLI_PATH").Value)==f.OriginalCli,"final verification restore");});
        Check("禁用可选项与直连初始化",()=>{var f=new Fixture();var s=Settings();s["desktopUpdate"]=false;s["officialCliUpdate"]=false;s["browserRepair"]=false;Assert(f.Run(s,false,0)==0&&!f.Trace.Contains("desktop")&&!f.Trace.Contains("official")&&!f.Trace.Contains("browser")&&!f.Trace.Contains("websocket"),"optional steps");Assert(!Core.Json.Serialize(f.Result()).Contains("websocket"),"removed stage present");});
        Check("重复初始化规则不重复且精确回滚",()=>{var f=new Fixture();var s=Settings();s["desktopUpdate"]=false;s["officialCliUpdate"]=false;s["browserRepair"]=false;Assert(f.Run(s,false)==0,"first init");var first=NativeData.Read(f.P.Agents);Assert(f.Run(s,false)==0&&NativeData.Read(f.P.Agents)==first&&String.IsNullOrEmpty(Core.Value(f.Result(),"session","")),"unchanged created backup");s["workJournal"]=false;Assert(f.Run(s,false)==0&&!NativeData.Read(f.P.Agents).Contains("## 按需笔记与文档管理"),"uncheck rule removal");var session=Core.Value(f.Result(),"session","");NativeSession.Load(session,f.P).Restore(f.Registry);Assert(NativeData.Read(f.P.Agents)==first,"rollback");});
        Check("winget模拟无升级并版本探针权限受限",()=>{var f=new Fixture();f.Commands.Mode="no-upgrade-access";var component=f.Component();component.DesktopUpdate();Assert(component.DesktopSafe&&!f.Commands.Calls.Any(x=>x.Contains("--id"))&&f.Log.Any(x=>x.Contains("跳过升级")),"no update access denied");});
        Check("winget模拟网络失败继续允许修复",()=>{var f=new Fixture();f.Commands.Mode="network";var c=f.Component();bool failed=false;try{c.DesktopUpdate();}catch(IOException){failed=true;}Assert(failed&&c.DesktopSafe&&f.Log.Any(x=>x.Contains("无需担心")),"network safety");});
        Check("winget模拟等待重启阻止修复",()=>{var f=new Fixture();f.Commands.Mode="restart";var c=f.Component();try{c.DesktopUpdate();}catch(IOException){}Assert(!c.DesktopSafe,"restart unsafe");});
        Check("Playwright 可直接粘贴复制的令牌",()=>{
            const string sample="sample-extension-token";
            Assert(PlaywrightCredentials.ParseCopiedToken(sample)==sample
                &&PlaywrightCredentials.ParseCopiedToken("PLAYWRIGHT_MCP_EXTENSION_TOKEN=\""+sample+"\"\r\n")==sample
                &&PlaywrightCredentials.ParseCopiedToken("PLAYWRIGHT_MCP_EXTENSION_TOKEN=\r\n")==null
                &&PlaywrightCredentials.ParseCopiedToken("token\r\nsecond-line")==null,"extension clipboard format");
        });
        Check("独立 CLI 自动更新默认启用并保留关闭选项",()=>{
            var defaults=Core.NormalizeOptions(null);
            Assert(Core.Value(defaults,"officialCliAutoUpdate","")=="True","automatic updates are not on by default");
            var settings=new Dictionary<string,object>{{"officialCliAutoUpdate",false}};
            Assert(Core.Value(Core.NormalizeOptions(settings),"officialCliAutoUpdate","")=="False","explicit opt-out was lost");
        });
        Check("初始化可单独停用独立 CLI 自动更新",()=>{
            var f=new Fixture();var settings=Settings();
            settings["retryStages"]=OfficialCliAutoUpdate.Operation;settings[OfficialCliAutoUpdate.Option]=false;
            Assert(f.Run(settings,true)==0&&f.Trace.Contains("official-auto-off")&&!f.Trace.Contains("guard")&&!f.Trace.Contains("official"),"automatic update was tied to manual updates or protection");
        });
        Check("新版 CLI 启动超时只重试版本检查",()=>{
            var f=new Fixture();var c=f.Component();MakePackage(c.Current,"1.2.2");f.Downloads.Online=true;
            var timeouts=new List<int>();
            f.Commands.CliProbe=(path,timeout)=>{
                timeouts.Add(timeout);
                return timeouts.Count==2?new NativeCommandResult{TimedOut=true,ExitCode=-1}:null;
            };
            c.OfficialCli(false);
            Assert(timeouts.SequenceEqual(new[]{30000,120000,30000,30000}),"unexpected version timeouts");
            Assert(f.Downloads.FileCalls==1&&f.Commands.Calls.Count(x=>x.StartsWith("tar.exe -xzf"))==1,"package prepared twice");
            Assert(f.Log.Any(x=>x.Contains("启动超时"))&&c.Package(c.Current)=="1.2.3","retry did not install");
        });
        Check("独立 CLI 连续超时或输出异常时保留旧版",()=>{
            foreach(var error in new[]{"超时","退出码 17","未能读取","版本不一致"}){
                var f=new Fixture();var c=f.Component();MakePackage(c.Current,"1.2.2");f.Downloads.Online=true;
                int attempts=0;
                f.Commands.CliProbe=(path,timeout)=>{
                    if(!path.Contains(".staging-"))return null;
                    attempts++;
                    if(error=="超时")return new NativeCommandResult{TimedOut=true,ExitCode=-1};
                    if(error=="退出码 17")return new NativeCommandResult{ExitCode=17};
                    return new NativeCommandResult{Output=error=="版本不一致"?"codex-cli 1.2.4":""};
                };
                string message="";
                try{c.OfficialCli(false);}
                catch(IOException ex){message=ex.Message;}
                catch(InvalidDataException ex){message=ex.Message;}
                Assert(message.Contains(error)&&attempts==(error=="超时"?2:1),"unexpected failure or retry: "+message);
                Assert(f.Downloads.FileCalls==1&&c.Package(c.Current)=="1.2.2"&&!c.Changes.Any(),"previous CLI lost");
            }
        });
        Check("本次初始化复用验证结果，组件变化后重新检查",()=>{
            var f=new Fixture();var c=f.Component();MakePackage(c.Current,"1.2.2");f.Downloads.Online=true;
            int signatures=0;c.Signature=file=>System.Threading.Interlocked.Increment(ref signatures);
            c.OfficialCli(false);
            Assert(signatures==12,"expected checks before update, in staging, and after switching");
            c.Protection();c.OfficialCli(true);c.SelectCli("official-standalone");
            Assert(signatures==12&&f.Commands.Calls.Count(x=>x=="codex.exe --version")==3,"rechecked unchanged CLI");
            NativeData.Write(Path.Combine(c.Current,"bin","codex-code-mode-host.exe"),"changed fixture");
            c.SelectCli("official-standalone");
            Assert(signatures==16&&f.Commands.Calls.Count(x=>x=="codex.exe --version")==4,"changed file not rechecked");
            var other=f.Component();
            other.OfficialCli(true);
            Assert(f.Commands.Calls.Count(x=>x=="codex.exe --version")==5,"shared a check across operations");
        });
        Check("新版 CLI 任一组件签名失败时不启动也不切换",()=>{
            var f=new Fixture();var c=f.Component();MakePackage(c.Current,"1.2.2");f.Downloads.Online=true;
            c.Signature=file=>{
                if(file.Contains(".staging-")&&Path.GetFileName(file)=="codex-command-runner.exe")
                    throw new InvalidDataException("组件签名检查失败");
            };
            bool rejected=false;
            try{c.OfficialCli(false);}catch(InvalidDataException ex){rejected=ex.Message.Contains("组件签名检查失败");}
            Assert(rejected&&f.Commands.Calls.Count(x=>x=="codex.exe --version")==1,"unverified CLI ran");
            Assert(c.Package(c.Current)=="1.2.2"&&!c.Changes.Any(),"previous CLI lost");
        });
        Check("独立 CLI 短暂占用后复用已解压的文件",()=>{
            var f=new Fixture();var c=f.Component();MakePackage(c.Current,"1.2.2");f.Downloads.Online=true;
            FileStream held=null;int moveChecks=0;
            f.Commands.CliProbe=(path,timeout)=>{
                if(path.Contains(".staging-"))held=new FileStream(NativePath.Io(path),FileMode.Open,FileAccess.Read,FileShare.Read);
                return null;
            };
            try{
                c.UpdateOfficialCliInBackground(()=>{
                    if(held!=null&&++moveChecks==2)held.Dispose();
                    return true;
                });
            }finally{if(held!=null)held.Dispose();}
            Assert(moveChecks>=2&&c.Package(c.Current)=="1.2.3","temporary lock did not recover");
            Assert(f.Downloads.FileCalls==1&&f.Commands.Calls.Count(x=>x.StartsWith("tar.exe -xzf"))==1,"package prepared twice");
        });
        Check("切换入口后版本检查失败时恢复原独立 CLI",()=>{
            var f=new Fixture();var c=f.Component();MakePackage(c.Current,"1.2.2");f.Downloads.Online=true;
            var releases=Path.Combine(c.Standalone,"releases");
            var previous=Path.Combine(releases,"1.2.1-fixture");MakePackage(previous,"1.2.1");
            int currentProbes=0;
            f.Commands.CliProbe=(path,timeout)=>path==f.OriginalCli&&++currentProbes==2?new NativeCommandResult{ExitCode=9}:null;
            bool failed=false;
            try{c.UpdateOfficialCliInBackground(()=>true);}catch(IOException ex){failed=ex.Message.Contains("退出码 9");}
            Assert(failed&&c.Package(c.Current)=="1.2.2"&&!c.Changes.Any(),"post-switch failure did not roll back");
            Assert(Directory.GetDirectories(releases,"*").Length==1&&c.Package(previous)=="1.2.1","rollback left a failed package or removed an older one");
        });
        Check("CLI 目录检查拒绝子目录链接",()=>{
            var folder=Path.Combine(root,"link-test");
            var target=Path.Combine(root,"link-destination");
            Directory.CreateDirectory(folder);Directory.CreateDirectory(target);
            var link=Path.Combine(folder,"nested");
            NativeJunction.Create(link,target);
            bool rejected=false;
            try{NativeTree.ValidateStructure(folder);}catch(IOException){rejected=true;}
            finally{Directory.Delete(link,false);}
            Assert(rejected,"linked directory accepted");
        });
        Check("后台更新跳过未安装或正在使用的独立 CLI",()=>{
            var f=new Fixture();var c=f.Component();
            c.UpdateOfficialCliInBackground(()=>true);
            Assert(f.Downloads.Calls==0&&!Directory.Exists(c.Standalone),"automatic updates installed an absent package");
            MakePackage(c.Current,"1.2.2");
            f.Process.Entries.Add(new ProcessIdentity{Id=72,Name="codex.exe",Path=f.OriginalCli});
            c.UpdateOfficialCliInBackground(()=>true);
            Assert(f.Downloads.Calls==0&&f.Process.Requested==0&&c.Package(c.Current)=="1.2.2","running CLI was disturbed");
        });
        Check("下载后停用会保留旧版独立 CLI",()=>{
            var f=new Fixture();var c=f.Component();MakePackage(c.Current,"1.2.2");f.Downloads.Online=true;
            c.UpdateOfficialCliInBackground(()=>f.Downloads.FileCalls==0);
            Assert(f.Downloads.FileCalls==1&&c.Package(c.Current)=="1.2.2"&&Directory.GetFiles(c.Standalone,".download-*").Length==0,"disabled update replaced the old CLI");
        });
        Check("后台成功更新独立 CLI 并保留当前 CLI 选择",()=>{
            var f=new Fixture();var c=f.Component();MakePackage(c.Current,"1.2.2");f.Downloads.Online=true;
            var unset=new RegistryValueState{Exists=false};f.Registry.Set("CODEX_CLI_PATH",unset);
            c.UpdateOfficialCliInBackground(()=>true);
            Assert(c.Package(c.Current)=="1.2.3"&&!f.Registry.Get("CODEX_CLI_PATH").Exists&&!f.Commands.Calls.Any(x=>x.StartsWith("winget")),"automatic update changed native selection or touched the desktop");
        });
        Check("已安装独立CLI无需联网或保护",()=>{var f=new Fixture();MakePackage(Path.Combine(f.P.Home,"packages","standalone","current"));var c=f.Component();c.OfficialCli(true);Assert(f.Downloads.Calls==0&&!File.Exists(c.StateFile),"prepare installed without guard");});
        Check("隔离Junction创建及解析",()=>{var target=Path.Combine(root,"junction-target");var link=Path.Combine(root,"junction-link");Directory.CreateDirectory(target);File.WriteAllText(Path.Combine(target,"keep.txt"),"keep");NativeJunction.Create(link,target);Assert(String.Equals(NativeJunction.Resolve(link),target,StringComparison.OrdinalIgnoreCase)&&File.ReadAllText(Path.Combine(link,"keep.txt"))=="keep","junction mapping");Directory.Delete(link,false);Assert(File.Exists(Path.Combine(target,"keep.txt")),"junction removal changed target");});
        Check("任务使用同一个EXE且无脚本",()=>{var xml=NativeDesktopComponents.TaskXml(@"C:\工具 & 配置\CodexInitKit.Guard.exe","S-1-5-21-1");var doc=new XmlDocument();doc.LoadXml(xml);Assert(xml.Contains("--native-guard")&&xml.Contains("LeastPrivilege")&&!xml.Contains("powershell")&&!xml.Contains("wscript"),"task action");});
        Check("归档拒绝越界路径",()=>{NativeDesktopComponents.ValidateArchive("bin/codex.exe\ncodex-package.json\n");foreach(var text in new[]{"../outside.exe","/outside.exe","C:/outside.exe"}){bool blocked=false;try{NativeDesktopComponents.ValidateArchive(text);}catch(InvalidDataException){blocked=true;}Assert(blocked,"archive path");}});
        Check("原生备份出现在现有回滚列表",()=>{var f=new Fixture();var session=NativeSession.Create(f.P,f.Registry,true);var list=NativeDesktopState.Entries(f.P,f.Services);Assert(list.Any(x=>(string)x["path"]==session.root&&(bool)x["available"]&&(string)x["kind"]=="init"),"backup visibility");});
        Check("官方组件更新保留旧入口且不改CLI权限",()=>{var f=new Fixture();f.Downloads.Online=true;var c=f.Component();MakePackage(c.Current,"1.2.2");var prior=Core.Json.Serialize(f.Registry.V);c.OfficialCli(false);Assert((File.GetAttributes(c.Current)&FileAttributes.ReparsePoint)!=0&&NativeData.Inside(NativeJunction.Resolve(c.Current),Path.Combine(c.Standalone,"releases")),"official current junction");Assert(Directory.GetDirectories(c.Standalone,".current-backup-*").Length==1&&Core.Json.Serialize(f.Registry.V)==prior&&!File.Exists(c.StateFile),"kept old entry and CLI settings");});
        Check("软件包校验失败不切换现有组件",()=>{var f=new Fixture();f.Downloads.Online=true;f.Downloads.BadDigest=true;var c=f.Component();MakePackage(c.Current,"1.2.2");var original=NativeData.Read(Path.Combine(c.Current,"codex-package.json"));bool failed=false;try{c.OfficialCli(false);}catch(InvalidDataException){failed=true;}Assert(failed&&NativeData.Read(Path.Combine(c.Current,"codex-package.json"))==original&&Directory.GetFiles(c.Standalone,".download-*").Length==0,"failed hash cleanup");});
        Check("原生保护完整路径使用受控任务接口",()=>{var f=new Fixture();var c=f.Component();MakePackage(c.Current);c.Protection();Assert(File.Exists(Path.Combine(c.GuardRoot,"CodexInitKit.Guard.exe"))&&c.ProtectionInstalled&&Core.Json.Serialize(f.Registry.V).Contains(f.OriginalCli.Replace("\\","\\\\")),"protection state or copy");Assert(f.GuardRegistrations==1&&!f.RegisteredGuardXml.Contains("powershell"),"native scheduled action");});
        Check("桌面包不健康暂停依赖",()=>{var f=new Fixture();var c=f.Component();c.Health=app=>{throw new IOException("模拟商店正在更新");};Assert(!c.DesktopSafe,"package update gating");});
        Check("桌面配置与CUA组合可完成",()=>{var f=new Fixture();var s=Settings();s["cuaRepair"]=true;Assert(f.Run(s,false)==0,"desktop CUA init");var actual=new NativeCua(f.P,f.Services).Run(false,Path.Combine(root,"readonly-cua"));Assert(actual.Passed&&!actual.Changed,"CUA profile");});
        Check("浏览器只沿用同一轮已通过的电脑操作检查",()=>{
            var f=new Fixture();var settings=Settings();settings["cuaRepair"]=true;
            var reconcile=new NativeDesktopReconcile(f.P,f.Services,NativeDesktopWorkflow.Options(settings,10808));
            Assert(reconcile.Run(false).state=="complete","base failed");
            var verified=reconcile.CuaCheck;
            Assert(verified.Passed&&verified.Changed,"missing runtime not prepared");
            var browser=new NativeDesktopBrowser(f.P,f.Services,f.Log.Add);
            browser.Repair(verified);
            Assert(!browser.Changed&&f.Log.Count(x=>x.Contains("沿用本次完整性检查结果"))==1,"unchanged runtime rechecked");
            browser.Repair();
            Assert(!browser.Changed&&f.Log.Count(x=>x.Contains("沿用本次完整性检查结果"))==1,"standalone repair reused prior result");
        });
        Check("两次检查之间组件被同长度文件替换时重新校验",()=>{
            var f=new Fixture();var cua=new NativeCua(f.P,f.Services);
            var verified=cua.Run(true,Path.Combine(root,"runtime-before-edit"));
            var file=Path.Combine(verified.Target,"bin","node.exe");
            var original=File.ReadAllBytes(file);
            var altered=original.ToArray();altered[0]^=1;
            NativeData.WriteBytes(file,altered);
            System.IO.File.SetLastWriteTimeUtc(file,DateTime.UtcNow.AddMinutes(-1));
            var browser=new NativeDesktopBrowser(f.P,f.Services,f.Log.Add);
            browser.Repair(verified);
            Assert(browser.Changed&&File.ReadAllBytes(file).SequenceEqual(original),"changed runtime was accepted");
        });
        Check("浏览器复核发现新增空目录和官方源变化",()=>{
            var f=new Fixture();var cua=new NativeCua(f.P,f.Services);
            var verified=cua.Run(true,Path.Combine(root,"runtime-before-tree-change"));
            var extra=Path.Combine(verified.Target,"extra");Directory.CreateDirectory(extra);
            Assert(!cua.Inspect(null,verified).Passed,"extra folder ignored");
            Directory.Delete(extra,false);
            NativeData.Write(Path.Combine(f.Services.Desktop.Discover().Source,"tools","helper.js"),"new");
            Assert(!cua.Inspect(null,verified).Passed,"new source file ignored");
        });
        Check("已就绪的电脑操作组件不触发备份",()=>{
            var f=new Fixture();var cua=new NativeCua(f.P,f.Services);
            cua.Run(true,Path.Combine(root,"ready-runtime"));
            var result=cua.Inspect(()=>{throw new InvalidOperationException("unexpected backup");});
            Assert(result.Passed&&!result.Changed,"ready runtime was replaced");
        });
        Check("浏览器修复恢复官方组件并保持幂等",()=>{var f=new Fixture();var repair=new NativeDesktopBrowser(f.P,f.Services,f.Log.Add);repair.Repair();Assert(repair.Changed,"missing component not copied");var source=f.Services.Desktop.Discover().Source;var target=new NativeCua(f.P,f.Services).Run(false,root).Target;Assert(NativeTree.Read(source).Same(target),"not original components");repair.Repair();Assert(!repair.Changed,"unchanged components rewritten");});
        Check("浏览器未知修改不覆盖",()=>{var f=new Fixture();var cua=new NativeCua(f.P,f.Services).Run(true,Path.Combine(root,"browser-modified"));var file=Path.Combine(cua.Target,"tools","cua-repl.mjs");NativeData.Write(file,"user modified");bool stopped=false;try{new NativeDesktopBrowser(f.P,f.Services,f.Log.Add).Repair();}catch(IOException){stopped=true;}Assert(stopped&&NativeData.Read(file)=="user modified","unknown patch preserved");});
        Check("原生进度协议完整映射到界面模型",()=>{var f=new Fixture();var settings=Settings();Assert(f.Run(settings,true)==0,"native workflow");var progress=new InitializationProgress();progress.Reset(settings,true);foreach(var line in f.Log.Where(x=>x.StartsWith("@@PROGRESS@@")))progress.Apply(Core.ReadJson(line.Substring(12)));progress.Finish(f.Result());Assert(progress.Outcome=="complete"&&progress.Stages.All(x=>x.State=="complete")&&progress.Value==100,"UI stage mapping");});
        foreach(var code in new[]{0,1,2}){int outcome=code;Check("后台结束后切回结果且弹窗有文字_"+outcome,()=>HeadlessNavigation(outcome));}
        Check("未签名文件不可作为官方组件",()=>{var path=Path.Combine(root,"unsigned-component.exe");NativeData.Write(path,"unsigned fixture");bool rejected=false;try{NativeOfficialSignature.Verify(path);}catch(InvalidDataException){rejected=true;}Assert(rejected,"unsigned signature accepted");});
        Check("其他发布者不可作为OpenAI组件",()=>{bool rejected=false;try{NativeOfficialSignature.Verify(Path.Combine(Environment.SystemDirectory,"cmd.exe"));}catch(InvalidDataException){rejected=true;}Assert(rejected,"non OpenAI signature accepted");});
        Check("剪贴板短暂占用后重试且保持完整文字",()=>{int writes=0,waits=0;string received=null;var result=ClipboardCopy.Copy("中文日志\n错误码：5",value=>{writes++;if(writes<3)throw new System.Runtime.InteropServices.ExternalException("busy",unchecked((int)0x800401D0));received=value;},ms=>{waits++;return System.Threading.Tasks.Task.FromResult(0);}).GetAwaiter().GetResult();Assert(result.Success&&writes==3&&waits==2&&received=="中文日志\n错误码：5","clipboard retry");});
        Check("剪贴板持续占用返回页面提示",()=>{int writes=0;var result=ClipboardCopy.Copy("log",value=>{writes++;throw new System.Runtime.InteropServices.ExternalException("busy",unchecked((int)0x800401D0));},ms=>System.Threading.Tasks.Task.FromResult(0)).GetAwaiter().GetResult();Assert(!result.Success&&writes==8&&result.Message.Contains("剪贴板")&&result.Message.Contains("稍后"),"bounded clipboard retries");});
        Check("其他剪贴板错误不无限重试",()=>{int writes=0;var result=ClipboardCopy.Copy("log",value=>{writes++;throw new System.Runtime.InteropServices.ExternalException("other",unchecked((int)0x800401D2));},ms=>System.Threading.Tasks.Task.FromResult(0)).GetAwaiter().GetResult();Assert(!result.Success&&writes==1&&result.Message.Contains("0x800401D2"),"clipboard error preserved");});
        Check("复制日志按钮不会弹错误窗且复制当前内容",()=>ClipboardButton());
        Check("任务文件UTF16字节与声明一致",()=>{var bytes=NativeDesktopComponents.TaskFileBytes(@"C:\中文 & 目录\CodexInitKit.exe","S-1-5-21-1");Assert(bytes[0]==255&&bytes[1]==254,"task BOM");var path=Path.Combine(root,"task-utf16.xml");File.WriteAllBytes(path,bytes);var xml=new XmlDocument();using(var input=File.OpenRead(path))xml.Load(input);Assert(xml.FirstChild is XmlDeclaration&&((XmlDeclaration)xml.FirstChild).Encoding=="UTF-16","task declaration");});
        Check("Windows任务接口可在内存解析XML",()=>TaskDefinitionParse());
        Check("RTK中文错误摘要保留具体原因",()=>{var value=DesktopLocalization.TranslateText("重建配置、目录及电脑操作：基础初始化未完成；InvalidDataException：RTK 预检无法确认本次 CODEX_HOME 的规则目标。",true);Assert(value.Contains("RTK 预检")&&value.Contains("规则目标")&&!value.Contains("原因尚未识别")&&!value.Contains("InvalidDataException"),"known Chinese error discarded");});
        Check("剪贴板错误有具体中文说明",()=>Assert(DesktopLocalization.ExceptionText(new System.Runtime.InteropServices.ExternalException("busy",unchecked((int)0x800401D0))).Contains("剪贴板"),"clipboard explanation"));
        Check("WebSocket中文名称不插入多余冒号",()=>Assert(DesktopLocalization.TranslateLine("WebSocket 线路修复")=="WebSocket 线路修复","WebSocket title punctuation"));
        Check("Windows任务命令输出不丢失中文编码",()=>{var result=new NativeCommandRunner().Run(Path.Combine(Environment.SystemDirectory,"schtasks.exe"),new[]{"/Query","/TN","CodexInitKit-ReadOnlyMissing-"+Guid.NewGuid().ToString("N")},null,15000);var text=(result.Output??"")+(result.Error??"");Assert(!result.TimedOut&&result.ExitCode!=0&&text.Length>0&&!text.Contains("\uFFFD")&&!text.Contains("\0"),"native Windows command decoding");});
        Check("异常名称翻译保留原始路径",()=>{const string path=@"C:\InvalidDataException\中文目录\config.toml";var message=DesktopLocalization.TranslateLine("InvalidDataException：RTK 检查失败，路径："+path,true);Assert(message.Contains(path)&&message.Contains("RTK 检查失败"),"translated exception modified path");});
        Check("独立CLI已最新时只查询不下载",()=>{var f=new Fixture();f.Downloads.Online=true;var c=f.Component();MakePackage(c.Current);f.AddDesktop(100,500);var original=NativeData.Read(Path.Combine(c.Current,"codex-package.json"));c.OfficialCli(false);Assert(f.Downloads.TextCalls==1&&f.Downloads.FileCalls==0&&f.Log.Any(x=>x.Contains("已是最新"))&&NativeData.Read(Path.Combine(c.Current,"codex-package.json"))==original&&Directory.GetDirectories(c.Standalone,".current-backup-*").Length==0,"up-to-date package replaced");});
        Check("本地较新CLI不降级",()=>{var f=new Fixture();f.Downloads.Online=true;var c=f.Component();MakePackage(c.Current,"1.2.4");c.OfficialCli(false);Assert(f.Downloads.FileCalls==0&&f.Log.Any(x=>x.Contains("不降级"))&&NativeData.Read(Path.Combine(c.Current,"codex-package.json")).Contains("1.2.4"),"newer version downgraded");});
        Check("同版本组件缺失时仍修复",()=>{var f=new Fixture();f.Downloads.Online=true;var c=f.Component();MakePackage(c.Current);File.Delete(Path.Combine(c.Current,"bin","codex-code-mode-host.exe"));c.OfficialCli(false);Assert(f.Downloads.FileCalls==1&&File.Exists(Path.Combine(c.Current,"bin","codex-code-mode-host.exe")),"incomplete package skipped");});
        Check("最新版本查询失败不替换可用组件",()=>{var f=new Fixture();var c=f.Component();MakePackage(c.Current);var before=NativeData.Read(Path.Combine(c.Current,"codex-package.json"));bool failed=false;try{c.OfficialCli(false);}catch(IOException){failed=true;}Assert(failed&&f.Downloads.FileCalls==0&&NativeData.Read(Path.Combine(c.Current,"codex-package.json"))==before,"metadata error replaced local CLI");});
        Check("CLI预发布版本比较",()=>{Assert(NativeDesktopComponents.CompareCliVersions("0.169.0","0.169.0")==0,"equal");Assert(NativeDesktopComponents.CompareCliVersions("0.170.0-alpha.1","0.169.0")>0,"newer prerelease");Assert(NativeDesktopComponents.CompareCliVersions("0.169.0-alpha.10","0.169.0-alpha.2")>0,"numeric prerelease");Assert(NativeDesktopComponents.CompareCliVersions("0.169.0-alpha.1","0.169.0")<0,"stable preference");});
        Check("初始化授权在开始前且只覆盖所选任务",()=>{var s=Settings();var id=Guid.NewGuid().ToString("N");var info=Core.WorkerStartInfo("initialize",id,"D",10808,true,s,false);Assert(info.Verb=="runas"&&info.Arguments.StartsWith("--worker initialize ")&&info.WindowStyle==System.Diagnostics.ProcessWindowStyle.Hidden,"missing early authorization");Assert(Core.WorkerStartInfo("initialize",id,"D",10808,false,s,false).Verb!="runas"&&Core.WorkerStartInfo("initialize-preflight",id,"D",10808,true,s,false).Verb!="runas","read-only or unselected action elevated");s["retryStages"]="browser";Assert(Core.WorkerStartInfo("initialize",id,"D",10808,true,s,false).Verb!="runas","unrelated retry elevated");s["retryStages"]="guard";Assert(Core.WorkerStartInfo("initialize",id,"D",10808,true,s,false).Verb=="runas"&&Core.WorkerStartInfo("initialize",id,"D",10808,true,s,true).Verb!="runas","retry or admin handling");Assert(Core.WorkerStartInfo("guard-install",id,"D",10808,false,s,false).Verb=="runas","guard elevation delayed");});
        Check("任务默认权限与账户名规范化兼容",()=>{var exe=@"C:\fixture\guard.exe";var sid=Core.Sid;var name=System.Security.SecurityElement.Escape(System.Security.Principal.WindowsIdentity.GetCurrent().Name);var xml=NativeDesktopComponents.TaskXml(exe,sid).Replace("<RunLevel>LeastPrivilege</RunLevel>","").Replace("<Enabled>true</Enabled>","").Replace(sid,name);Assert(NativeDesktopComponents.GuardMatches(xml,exe,sid),"normalized task rejected");Assert(!NativeDesktopComponents.GuardMatches(xml.Replace("<LogonType>","<RunLevel>HighestAvailable</RunLevel><LogonType>"),exe,sid),"elevated task accepted");Assert(!NativeDesktopComponents.GuardMatches(xml.Replace(name,"S-1-0-0"),exe,sid),"other user accepted");Assert(!NativeDesktopComponents.GuardMatches(xml.Replace("<LogonTrigger>","<LogonTrigger><Enabled>false</Enabled>"),exe,sid),"disabled trigger accepted");Assert(NativeDesktopComponents.GuardMismatch(xml,@"C:\wrong.exe",sid).Contains("路径"),"missing concrete mismatch");});
        Check("已注册任务显式授予当前用户管理权",()=>{var task=new TaskSecurityFake();NativeTaskRegistration.GrantUserManagement(task,Core.Sid);Assert(task.Writes==1&&task.Reads==1&&task.Stored==NativeTaskRegistration.Security(Core.Sid),"task ACL not applied or verified");task=new TaskSecurityFake{IgnoreWrite=true};bool failed=false;try{NativeTaskRegistration.GrantUserManagement(task,Core.Sid);}catch(IOException){failed=true;}Assert(failed,"unchanged ACL reported success");});
        Check("任务规范化后安装完成且重复执行跳过",()=>{var f=new Fixture();var c=f.Component();MakePackage(c.Current);c.RegisterGuard=(exe,sid)=>{f.GuardRegistrations++;f.RegisteredGuardXml=NativeDesktopComponents.TaskXml(exe,sid).Replace("<RunLevel>LeastPrivilege</RunLevel>","").Replace(sid,System.Security.SecurityElement.Escape(System.Security.Principal.WindowsIdentity.GetCurrent().Name));};c.Protection();c.Protection();Assert(c.ProtectionInstalled&&f.GuardRegistrations==1&&f.Log.Any(x=>x.Contains("跳过替换与注册")),"normalized task repeatedly installed");});
        Check("取消开始授权保留主窗口且不执行初始化",()=>HeadlessAuthorizationCancellation());
        Check("受保护任务拒绝后只请求一次提权",()=>{var f=new Fixture();var c=f.Component();MakePackage(c.Current);int requests=0,registrations=0;c.RegisterGuard=(exe,sid)=>{registrations++;throw new UnauthorizedAccessException("denied");};c.ElevateGuard=self=>{requests++;f.RegisteredGuardXml=NativeDesktopComponents.TaskXml(Path.Combine(c.GuardRoot,"CodexInitKit.Guard.exe"),Core.Sid);};c.Protection();Assert(requests==1&&registrations==1&&c.ProtectionInstalled&&f.Downloads.Calls==0&&NativeData.Read(f.P.Config)=="# old-config\n","elevation repeated setup or did not finish");});
        Check("取消任务提权不报告已安装",()=>{var f=new Fixture();var c=f.Component();MakePackage(c.Current);c.RegisterGuard=(exe,sid)=>{throw new UnauthorizedAccessException("denied");};c.ElevateGuard=self=>{throw new OperationCanceledException("已取消管理员授权");};bool cancelled=false;try{c.Protection();}catch(OperationCanceledException){cancelled=true;}Assert(cancelled&&!c.ProtectionInstalled,"cancelled elevation reported success");});
        Check("其他任务注册错误不提权",()=>{var f=new Fixture();var c=f.Component();MakePackage(c.Current);int requests=0;c.RegisterGuard=(exe,sid)=>{throw new IOException("service unavailable");};c.ElevateGuard=self=>requests++;bool failed=false;try{c.Protection();}catch(IOException){failed=true;}Assert(failed&&requests==0&&!c.ProtectionInstalled,"non-permission error elevated");});
        Check("已提权仍拒绝时不循环授权",()=>{var f=new Fixture();var c=f.Component();MakePackage(c.Current);int requests=0;c.IsAdministrator=()=>true;c.RegisterGuard=(exe,sid)=>{throw new UnauthorizedAccessException("denied");};c.ElevateGuard=self=>requests++;bool failed=false;try{c.Protection();}catch(IOException){failed=true;}Assert(failed&&requests==0&&!c.ProtectionInstalled,"recursive elevation");});
        Check("提权后仍核验真实任务定义",()=>{var f=new Fixture();var c=f.Component();MakePackage(c.Current);c.RegisterGuard=(exe,sid)=>{throw new UnauthorizedAccessException("denied");};c.ElevateGuard=self=>f.RegisteredGuardXml=NativeDesktopComponents.TaskXml(@"C:\other.exe",Core.Sid);bool failed=false;try{c.Protection();}catch(IOException){failed=true;}Assert(failed&&!c.ProtectionInstalled,"wrong task marked ready");});
        Check("任务访问拒绝通过错误码识别",()=>{Assert(NativeTaskRegistration.IsAccessDenied(new System.Reflection.TargetInvocationException(new System.Runtime.InteropServices.COMException("denied",unchecked((int)0x80070005))))&&!NativeTaskRegistration.IsAccessDenied(new System.Runtime.InteropServices.COMException("rpc",unchecked((int)0x800706BA))),"task error classification");});
        Check("提权请求只包含固定任务入口",()=>{var nonce=Guid.NewGuid().ToString("N");var info=NativeTaskRegistration.ElevationInfo(Core.Exe,Core.Sid,nonce);Assert(info.UseShellExecute&&info.Verb=="runas"&&info.WindowStyle==System.Diagnostics.ProcessWindowStyle.Hidden&&info.Arguments=="--register-native-guard "+Core.Sid+" "+nonce&&!info.Arguments.Contains("initialize"),"elevation scope");Assert(NativeTaskRegistration.Complete("S-1-0-0",nonce)==65,"different account not rejected");});
        Check("登录任务仅授予本用户及管理员管理权",()=>{var descriptor=new System.Security.AccessControl.RawSecurityDescriptor(NativeTaskRegistration.Security(Core.Sid));Assert(descriptor.Owner.Value==Core.Sid&&descriptor.DiscretionaryAcl.Cast<System.Security.AccessControl.CommonAce>().Any(x=>x.SecurityIdentifier.Value==Core.Sid&&x.AccessMask==0x1f01ff),"current task ownership");});
        Check("已有完整组件时只修保护不打断应用",()=>{var f=new Fixture();var c=f.Component();MakePackage(c.Current);f.AddDesktop(100,500);c.Protection();Assert(f.Process.Requested==0&&f.Process.Entries.Count==2&&c.ProtectionInstalled&&NativeData.Read(f.P.Config)=="# old-config\n","guard repair interrupted active application");});
        Check("生效记录只包含真实文件变更",()=>{var f=new Fixture();var o=NativeDesktopWorkflow.Options(Settings(),10808);o.Cua=false;var r=new NativeDesktopReconcile(f.P,f.Services,o);Assert(r.Run(false).state=="complete","initial");Assert(new[]{"config","env","agents"}.All(id=>r.Changes.Any(x=>x.id==id)),"missing file effects");var again=new NativeDesktopReconcile(f.P,f.Services,o);Assert(again.Run(false).state=="complete"&&again.Changes.Count==0,"unchanged effects");o.ProxyPort=3067;var port=new NativeDesktopReconcile(f.P,f.Services,o);port.Run(false);Assert(port.Changes.Count==1&&port.Changes[0].id=="env","unrelated effects");});
        Check("保存文件不改变现有进程环境",()=>{var f=new Fixture();f.AddDesktop(91,500);var before=new[]{"HTTP_PROXY","HTTPS_PROXY","NODE_USE_ENV_PROXY","CODEX_CLI_PATH"}.ToDictionary(x=>x,x=>Environment.GetEnvironmentVariable(x));var o=NativeDesktopWorkflow.Options(Settings(),3067);o.Cua=false;var r=new NativeDesktopReconcile(f.P,f.Services,o);Assert(r.Run(false).state=="complete"&&NativeData.Read(f.P.Env).Contains(":3067"),"file not saved");Assert(before.All(x=>Environment.GetEnvironmentVariable(x.Key)==x.Value)&&f.Process.Requested==0&&f.Process.Entries.Count==2,"running environment touched");Assert(r.Changes.Single(x=>x.id=="env").activation.Contains("现有进程环境不会")&&r.Changes.All(x=>x.evidence.Contains("未验证当前运行实例")),"misleading running claim");});
        Check("保存CLI路径不冒充当前实例",()=>{var f=new Fixture();var c=f.Component();MakePackage(c.Current);f.AddDesktop(91,500);c.SelectCli("official-standalone");c.VerifyCli("official-standalone");Assert(!c.Changes.Any()&&f.Process.Requested==0,"equal selection changes");var r=new Fixture();Assert(r.Run(Settings(),false)==0,"workflow");var summary=Core.Value(r.Result(),"summary","");Assert(summary.Contains("已核对保存的 CLI 选择")&&summary.Contains("重新打开 Codex 后使用")&&!summary.Contains("已选择并核验"),"persisted verification labeled running");f.Process.Entries.Clear();c.SelectCli("desktop-native");Assert(c.Changes.Single().id=="cli","changed CLI effect");c.RestoreSelection();Assert(!c.Changes.Any(x=>x.id=="cli"),"rolled back selection still reported");});
        Check("部分完成保留已保存变更与备份",()=>{var f=new Fixture();f.Commands.FailRtk=true;Assert(f.Run(Settings(),false)==2,"not partial");var report=f.Result();var effects=((System.Collections.IEnumerable)report["effects"]).Cast<Dictionary<string,object>>().ToArray();Assert(effects.Any(x=>Core.Value(x,"id","")=="config")&&effects.Any(x=>Core.Value(x,"id","")=="agents")&&Directory.Exists(Core.Value(report,"session","")),"partial changes or backup lost");Assert(f.Log.Any(x=>x.StartsWith("【配置生效】")),"effects missing log");});
        Check("失败重试保留变更说明且新操作清空",()=>{var p=new InitializationProgress();var s=Settings();p.Reset(s,true);p.Finish(Core.ReadJson(Core.Json.Serialize(new{state="partial",effects=new[]{ConfigurationEffect.Create("env","代理已保存")}})));s["retryStages"]="guard";p.Reset(s,true);p.Finish(Core.ReadJson(Core.Json.Serialize(new{state="complete",effects=new[]{ConfigurationEffect.Create("guard","登录任务已保存")}})));Assert(p.EffectsKnown&&p.Effects.Count==2&&p.Effects.Any(x=>x.id=="env"),"retry lost prior effect");s.Remove("retryStages");p.Reset(s,true);Assert(!p.EffectsKnown&&p.Effects.Count==0,"new operation retained effects");p.Finish(Core.ReadJson("{\"state\":\"complete\"}"));Assert(!p.EffectsKnown,"legacy protocol claims unchanged");});

        Check("任务注册失败仍报告已保存程序",()=>{var f=new Fixture();var c=f.Component();MakePackage(c.Current);c.RegisterGuard=(exe,sid)=>{throw new IOException("fixture registration failure");};try{c.Protection();}catch(IOException){}Assert(c.Changes.Any(x=>x.id=="guard"&&x.saved.Contains("程序已保存"))&&!c.Changes.Any(x=>x.saved.Contains("登录任务已注册")),"partial guard misreported");});
        Check("结果页展示生效范围而非当前实例成功",()=>HeadlessEffectResult());
        Check("已保存网络配置与官方诊断结果",()=>NetworkDiagnosticsTests.Run(Path.Combine(root,"network-core")));
        Check("独立步骤重试不查询或关闭桌面进程",()=>{
            var f=new Fixture();f.AddDesktop(42,500);
            var lookups=((DesktopFake)f.Services.Desktop).Lookups;
            var s=Settings();s["playwrightCli"]=true;s["chromeDevToolsMcp"]=true;s["remoteRelay"]=true;
            s["retryStages"]=String.Join(",",new[]{NativeBrowserTools.PlaywrightStage,NativeBrowserTools.ChromeDevToolsStage,OfficialCliAutoUpdate.Operation,"relay"});
            var report=Core.ReadJson(Core.Json.Serialize(NativeDesktopWorkflow.Preflight(f.P,f.Services,NativeDesktopWorkflow.Options(s,10808),s)));
            Assert(!(bool)report["requiresClose"]&&((System.Collections.IList)report["processes"]).Count==0,"independent retry requested authorization");
            Assert(f.Run(s,false,10808)==0&&f.Trace.SequenceEqual(new[]{"relay","official-auto-on","playwright","chrome-devtools"}),"independent retry did not complete selected stages");
            Assert(f.Process.Scans==0&&f.Process.Requested==0&&((DesktopFake)f.Services.Desktop).Lookups==lookups,"independent retry touched desktop");
        });
        Check("完整初始化已退出时仅在执行阶段核对电脑操作组件",()=>{
            var f=new Fixture();var s=Settings();s["cuaRepair"]=true;s["browserRepair"]=true;
            var report=Core.ReadJson(Core.Json.Serialize(NativeDesktopWorkflow.Preflight(f.P,f.Services,NativeDesktopWorkflow.Options(s,10808),s)));
            Assert(!(bool)report["requiresClose"]&&((System.Collections.IList)report["processes"]).Count==0
                &&f.Process.Scans==1&&((DesktopFake)f.Services.Desktop).Lookups==1,"duplicate component inspection before initialization");
            Assert(f.Run(s,false)==0&&f.Process.Requested==0&&f.Process.Scans>1&&f.Trace.Contains("browser"),"execution skipped mandatory checks");
        });
        Check("完整初始化关闭确认取消且保留选项",()=>HeadlessFullInitializationCancel());
        Check("初始化结果使用官方图标且无额外启动入口",()=>HeadlessInitializationStartup());
        ExperienceChecks();
        InitializationCompatibilityChecks();ProcessTerminationTests.Run(Check);
        var finalReport=new{passed=failures.Count==0,count=checks.Count,checks=checks,failures=failures,realUserInitialized=false,currentCodexClosed=false,actualStoreUpdate=false,actualTaskRegistered=false,desktopControlled=false};File.WriteAllText(Path.Combine(root,"result.json"),Core.Json.Serialize(finalReport),new UTF8Encoding(false));return failures.Count==0?0:1;
    }
    internal static int ReadOnlyInspection(string target){var p=NativePaths.Current();var settings=Core.NormalizeOptions(null);var log=new List<string>();var services=NativeDesktopWorker.Services(p,settings,0,log.Add);var files=new[]{p.Config,p.Env,p.Agents,p.RtkDoc,p.Hooks,p.RtkConfig};var before=files.ToDictionary(x=>x,x=>File.Exists(x)?Convert.ToBase64String(File.ReadAllBytes(x)):null);var env=new[]{"Path","CODEX_CLI_PATH","CODEX_CODE_MODE_HOST_PATH"}.Concat(NativeUserProxy.Keys).ToDictionary(x=>x,x=>Core.Json.Serialize(services.Registry.Get(x)));var checks=new Dictionary<string,object>();try{var app=services.Desktop.Discover();checks["officialPackage"]=app.FullName;NativePackageHealth.Verify(app);checks["packageHealth"]=true;var components=new NativeDesktopComponents(p,services,settings,0,log.Add);components.NativeCli(app);checks["signatures"]=true;var state=NativeDesktopState.Status(p,services,components);checks["statusProtocol"]=state.ContainsKey("runtimeMode")&&state.ContainsKey("rollbackEntries");checks["preflight"]=NativeDesktopWorkflow.Preflight(p,services)!=null;checks["filesUnchanged"]=files.All(x=>before[x]==(File.Exists(x)?Convert.ToBase64String(File.ReadAllBytes(x)):null));checks["registryUnchanged"]=env.All(x=>x.Value==Core.Json.Serialize(services.Registry.Get(x.Key)));checks["passed"]=Convert.ToBoolean(checks["filesUnchanged"])&&Convert.ToBoolean(checks["registryUnchanged"]);}
        catch(Exception ex){checks["passed"]=false;checks["error"]=ex.ToString();}Directory.CreateDirectory(target);File.WriteAllText(Path.Combine(target,"result.json"),Core.Json.Serialize(checks),new UTF8Encoding(false));return (bool)checks["passed"]?0:1;}
    static void HeadlessFullInitializationCancel(){
        if(System.Windows.Application.Current==null)new System.Windows.Application{ShutdownMode=System.Windows.ShutdownMode.OnExplicitShutdown};var w=new MainWindow(true);var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;var type=typeof(MainWindow);bool asked=false,started=false;
        try{w.InitializationPreflight=()=>System.Threading.Tasks.Task.FromResult(new Dictionary<string,object>{{"processes",new object[]{new Dictionary<string,object>{{"Id",91},{"Started",500},{"Name","ChatGPT"}}}},{"reasons",new[]{"完整初始化关闭确认"}}});w.PresentAppCloseDialog=d=>{asked=true;var buttons=InitializationFlowTests.Descendants<System.Windows.Controls.Button>(d.Content as System.Windows.DependencyObject).ToArray();Assert(buttons.Any(b=>Convert.ToString(b.Content)=="取消"&&b.IsDefault)&&buttons.Any(b=>Convert.ToString(b.Content)=="关闭并继续")&&!buttons.Any(b=>Convert.ToString(b.Content)=="先处理无需关闭的项目"),"full close choices");return false;};w.StartOperation=(op,id,drive,port,guard,opts)=>{started=true;throw new InvalidOperationException("cancelled operation started");};var task=(System.Threading.Tasks.Task)type.GetMethod("BeginInitialization",flags).Invoke(w,null);task.GetAwaiter().GetResult();Assert(asked&&!started&&(int)type.GetField("wizard",flags).GetValue(w)==1&&!(bool)type.GetField("busy",flags).GetValue(w),"cancel did not preserve confirmation");}
        finally{w.Close();}
    }
    static void HeadlessInitializationStartup(){
        if(System.Windows.Application.Current==null)new System.Windows.Application{ShutdownMode=System.Windows.ShutdownMode.OnExplicitShutdown};var w=new MainWindow(true);var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;var type=typeof(MainWindow);
        try{var options=Settings();type.GetField("wizard",flags).SetValue(w,2);type.GetField("initializationState",flags).SetValue(w,"complete");var progress=(InitializationProgress)type.GetField("initializationProgress",flags).GetValue(w);progress.Reset(options,false);foreach(var stage in progress.Stages)stage.State="complete";type.GetMethod("Navigate",flags).Invoke(w,new object[]{"初始化"});Assert(!InitializationFlowTests.Descendants<System.Windows.Controls.Button>((System.Windows.DependencyObject)w.Content).Any(b=>Convert.ToString(b.Content).Contains("启动 Codex")),"custom launcher remains");Assert(InitializationFlowTests.Descendants<System.Windows.Controls.TextBlock>((System.Windows.DependencyObject)w.Content).Any(t=>t.Text.Contains("原来的 Codex 图标")),"official icon guidance missing");}
        finally{w.Close();}
    }
    static void HeadlessEffectResult(){
        if(System.Windows.Application.Current==null)new System.Windows.Application{ShutdownMode=System.Windows.ShutdownMode.OnExplicitShutdown};var window=new MainWindow(true);var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;var type=typeof(MainWindow);
        try{var progress=(InitializationProgress)type.GetField("initializationProgress",flags).GetValue(window);progress.Reset(Settings(),false);progress.Finish(Core.ReadJson(Core.Json.Serialize(new{state="complete",effects=new[]{ConfigurationEffect.Create("env","端口已保存"),ConfigurationEffect.Create("guard","登录维护已保存")}})));type.GetField("wizard",flags).SetValue(window,2);type.GetField("initializationState",flags).SetValue(window,"complete");type.GetMethod("Navigate",flags).Invoke(window,new object[]{"初始化"});var body=String.Join("\n",InitializationFlowTests.Descendants<System.Windows.Controls.TextBlock>((System.Windows.DependencyObject)window.Content).Select(x=>x.Text));Assert(InitializationFlowTests.Descendants<System.Windows.Controls.Expander>((System.Windows.DependencyObject)window.Content).Any(x=>Convert.ToString(x.Header)=="本次变更何时生效")&&body.Contains("端口已保存")&&body.Contains("生效方式：")&&body.Contains("影响范围：")&&body.Contains("核验程度：")&&!body.Contains("CLI 路径选择"),"result details missing or unchanged item shown");type.GetMethod("Navigate",flags).Invoke(window,new object[]{"日志"});type.GetMethod("Navigate",flags).Invoke(window,new object[]{"初始化"});Assert(progress.Effects.Count==2,"navigation lost effects");type.GetField("status",flags).SetValue(window,new Dictionary<string,object>{{"runtimeMode","OfficialStandalone"}});type.GetMethod("Navigate",flags).Invoke(window,new object[]{"概览"});var overview=String.Join("\n",InitializationFlowTests.Descendants<System.Windows.Controls.TextBlock>((System.Windows.DependencyObject)window.Content).Select(x=>x.Text));Assert(overview.Contains("已保存 CLI")&&overview.Contains("保存的 CLI 路径"),"overview implies running mode");type.GetMethod("Navigate",flags).Invoke(window,new object[]{"CLI 管理"});var cli=String.Join("\n",InitializationFlowTests.Descendants<System.Windows.Controls.TextBlock>((System.Windows.DependencyObject)window.Content).Select(x=>x.Text));Assert(cli.Contains("已保存选择")&&!cli.Contains("当前使用"),"CLI page implies running mode");}
        finally{window.Close();}
    }
    static void HeadlessNavigation(int code){
        if(System.Windows.Application.Current==null)new System.Windows.Application{ShutdownMode=System.Windows.ShutdownMode.OnExplicitShutdown};
        var previous=System.Threading.SynchronizationContext.Current;System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(System.Windows.Threading.Dispatcher.CurrentDispatcher));
        var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;var window=new MainWindow(true);var type=typeof(MainWindow);Func<string,object[],object> call=(name,args)=>type.GetMethod(name,flags).Invoke(window,args);Action<string,object> set=(name,value)=>type.GetField(name,flags).SetValue(window,value);Func<string,object> field=name=>type.GetField(name,flags).GetValue(window);string folder=Path.Combine(root,"ui-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);string path=Path.Combine(folder,"operation.log");System.Diagnostics.Process worker=null;System.Threading.Tasks.Task task=null;bool presented=false;int restores=0;window.BringInitializationWindowForward=()=>restores++;window.WindowState=System.Windows.WindowState.Minimized;
        try{window.OperationLogPath=id=>path;window.StartOperation=(op,id,drive,port,guard,options)=>{worker=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"cmd.exe"),"/d /c \"set /p native_signal= & exit /b "+code+"\""){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true});return worker;};window.PresentInitializationDialog=dialog=>{presented=true;Assert(restores>0&&window.WindowState==System.Windows.WindowState.Normal,"result window not restored");Assert(!(bool)field("busy")&&(string)field("page")=="初始化","dialog ordering");var body=InitializationFlowTests.Descendants<System.Windows.Controls.TextBlock>(dialog.Content as System.Windows.DependencyObject).Select(x=>x.Text).ToArray();Assert(body.Any(x=>x.Contains("现在可以打开 Codex")||x.Contains("受控原生结果")),"visible result text");};set("wizard",2);call("Navigate",new object[]{"初始化"});task=(System.Threading.Tasks.Task)call("Run",new object[]{"initialize","初始化",false,null,null});call("Navigate",new object[]{"更新与下载"});File.WriteAllText(path,"@@INIT_RESULT@@"+Core.Json.Serialize(new{state=code==0?"complete":code==2?"partial":"failed",summary="受控原生结果："+code,steps=code==2?new object[]{new{stageId="guard",name="安装启动保护",state="incomplete",message="模拟任务注册失败"}}:new object[0]})+"\n",new UTF8Encoding(false));worker.StandardInput.WriteLine("done");worker.StandardInput.Close();var watch=System.Diagnostics.Stopwatch.StartNew();while(!task.IsCompleted){if(watch.Elapsed.TotalSeconds>10)throw new TimeoutException("headless UI completion");var frame=new System.Windows.Threading.DispatcherFrame();System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(()=>frame.Continue=false));System.Windows.Threading.Dispatcher.PushFrame(frame);System.Threading.Thread.Sleep(10);}task.GetAwaiter().GetResult();Assert(restores==2&&presented&&(string)field("page")=="初始化"&&(int)field("wizard")==2&&!(bool)field("busy"),"result return");if(code==2){var retryButton=InitializationFlowTests.Descendants<System.Windows.Controls.Button>((System.Windows.DependencyObject)window.Content).SingleOrDefault(x=>Convert.ToString(x.Content)=="仅重试未完成项");Assert(retryButton!=null,"retry button missing");var savedPort=(int)field("lastInitializationPort");var savedDrive=(string)field("lastInitializationDrive");window.InitializationPreflight=()=>System.Threading.Tasks.Task.FromResult(new Dictionary<string,object>{{"processes",new object[0]}});window.StartOperation=(op,id,disk,port,protect,opts)=>{Assert(Core.Value(opts,"retryStages","")=="guard"&&!Convert.ToBoolean(opts["allowCloseRunningApp"])&&port==savedPort&&disk==savedDrive,"retry payload changed");worker=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"cmd.exe"),"/d /c \"set /p native_signal= & exit /b 0\""){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true});return worker;};task=(System.Threading.Tasks.Task)call("RetryIncompleteInitialization",new object[0]);File.WriteAllText(path,"@@INIT_RESULT@@"+Core.Json.Serialize(new{state="complete",summary="受控原生结果：重试完成",steps=new[]{new{stageId="guard",name="安装启动保护",state="complete",message="完成"}}})+"\n",new UTF8Encoding(false));worker.StandardInput.WriteLine("done");worker.StandardInput.Close();watch.Restart();while(!task.IsCompleted){if(watch.Elapsed.TotalSeconds>10)throw new TimeoutException("retry UI completion");var frame=new System.Windows.Threading.DispatcherFrame();System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(()=>frame.Continue=false));System.Windows.Threading.Dispatcher.PushFrame(frame);System.Threading.Thread.Sleep(10);}task.GetAwaiter().GetResult();Assert(((string[])field("incompleteInitializationStages")).Length==0&&!(bool)field("busy"),"retry did not clear failures");}call("Navigate",new object[]{"日志"});Assert((string)field("page")=="日志","navigation unlocked");}
        finally{if(worker!=null){if((task==null||!task.IsCompleted)&&!worker.HasExited){worker.StandardInput.Close();if(!worker.WaitForExit(2000))worker.Kill();}worker.Dispose();}set("busy",false);window.Close();System.Threading.SynchronizationContext.SetSynchronizationContext(previous);}
    }
 const string KnownAlgorithm="const required=[\"manifest.json\",\"bin/node.exe\",\"bin/node_repl.exe\"];function rid(items){let hash=(0,crypto.createHash)(\"sha256\");for(let item of items)hash.update(item.executableName),hash.update(\"\\0\"),hash.update(item.digest),hash.update(\"\\0\");return hash.digest(\"hex\")}rid(files).slice(0,16);(0,crypto.createHash)(\"sha256\").update((0,fs.readFileSync)(file)).digest(\"hex\");";
    static void ClipboardButton(){if(System.Windows.Application.Current==null)new System.Windows.Application{ShutdownMode=System.Windows.ShutdownMode.OnExplicitShutdown};var window=new MainWindow(true);var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;var type=typeof(MainWindow);try{type.GetField("chineseLogText",flags).SetValue(window,"完整中文日志");type.GetField("rawLogText",flags).SetValue(window,"raw log");type.GetMethod("Navigate",flags).Invoke(window,new object[]{"日志"});type.GetMethod("UpdateLogView",flags).Invoke(window,null);int writes=0;string received=null;window.ClipboardWriter=value=>{if(++writes<3)throw new System.Runtime.InteropServices.ExternalException("busy",unchecked((int)0x800401D0));received=value;};window.ClipboardDelay=ms=>System.Threading.Tasks.Task.FromResult(0);var button=InitializationFlowTests.Descendants<System.Windows.Controls.Button>((System.Windows.DependencyObject)window.Content).Single(x=>Convert.ToString(x.Content)=="复制日志");button.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));Assert(received=="完整中文日志"&&writes==3,"log clipboard button");window.ClipboardWriter=value=>received=value;type.GetField("showRawLog",flags).SetValue(window,true);type.GetMethod("UpdateLogView",flags).Invoke(window,null);button.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));Assert(received=="raw log","raw log clipboard selection");window.ClipboardWriter=value=>{throw new System.Runtime.InteropServices.ExternalException("busy",unchecked((int)0x800401D0));};button.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));Assert(((System.Windows.Controls.TextBlock)type.GetField("banner",flags).GetValue(window)).Text.Contains("剪贴板"),"busy clipboard banner");}finally{window.Close();}}
    static void TaskDefinitionParse(){object service=null,definition=null;try{service=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service",true));service.GetType().InvokeMember("Connect",System.Reflection.BindingFlags.InvokeMethod,null,service,new object[0]);definition=service.GetType().InvokeMember("NewTask",System.Reflection.BindingFlags.InvokeMethod,null,service,new object[]{0});var xml=NativeDesktopComponents.TaskXml(@"C:\中文\CodexInitKit.Guard.exe",System.Security.Principal.WindowsIdentity.GetCurrent().User.Value);definition.GetType().InvokeMember("XmlText",System.Reflection.BindingFlags.SetProperty,null,definition,new object[]{xml});var parsed=Convert.ToString(definition.GetType().InvokeMember("XmlText",System.Reflection.BindingFlags.GetProperty,null,definition,new object[0]));Assert(parsed.Contains("--native-guard"),"task parsed action");}finally{if(definition!=null)System.Runtime.InteropServices.Marshal.FinalReleaseComObject(definition);if(service!=null)System.Runtime.InteropServices.Marshal.FinalReleaseComObject(service);}}
    static void TestThreadLogin(Fixture f,string user,string account){
        var payload=NativeData.Json.Serialize(new Dictionary<string,object>{{"https://api.openai.com/auth",new{chatgpt_account_id=account,chatgpt_user_id=user}}});
        var jwt="test."+Convert.ToBase64String(Encoding.UTF8.GetBytes(payload)).TrimEnd('=').Replace('+','-').Replace('/','_')+".test";
        NativeData.Write(Path.Combine(f.P.Home,"auth.json"),NativeData.Json.Serialize(new{auth_mode="chatgpt",tokens=new{account_id=account,id_token=jwt}}));
    }
    static string TestThreadStore(Fixture f){
        TestThreadLogin(f,"person","workspace");
        var dbFile=Path.Combine(f.P.Home,"state_5.sqlite");
        NativeData.WriteBytes(dbFile,new byte[0]);
        using(var db=new ThreadDatabase(dbFile,true)){
            db.Run("CREATE TABLE threads(id TEXT PRIMARY KEY,originator TEXT DEFAULT 'codex_work_desktop',creator_account_id TEXT DEFAULT 'workspace',creator_user_id TEXT DEFAULT 'person',source TEXT DEFAULT 'vscode',thread_source TEXT DEFAULT 'user',agent_role TEXT,agent_path TEXT,model_provider TEXT DEFAULT 'openai',model TEXT DEFAULT 'gpt-6.1-sol',reasoning_effort TEXT DEFAULT 'high',archived INTEGER DEFAULT 0,title TEXT DEFAULT '📌 项目',is_pinned INTEGER DEFAULT 1,updated_at INTEGER DEFAULT 123,project_id TEXT DEFAULT 'project')");
            db.Run("INSERT INTO threads(id,originator,creator_account_id,creator_user_id,archived) VALUES('foreignCodex','Codex Desktop','another','other',1),('local','Codex Desktop',NULL,NULL,0),('unclassified',NULL,'workspace','person',0),('otherApp','unknown','workspace','person',0)");
            db.Run("INSERT INTO threads(id,archived) VALUES('active',0),('archive',1)");
            db.Run("INSERT INTO threads(id,creator_account_id,creator_user_id) VALUES('other','another','person'),('member','workspace','other'),('missing',NULL,'person'),('unknown','workspace',NULL)");
            db.Run("INSERT INTO threads(id,thread_source) VALUES('bot','subagent'),('review','guardian_review')");
            db.Run("INSERT INTO threads(id,model,reasoning_effort) VALUES('same','gpt-6.3-astra','medium'),('unset',NULL,NULL)");
        }
        return dbFile;
    }
    static Dictionary<string,object> ThreadSettings(Fixture f){
        string scope;
        var preview=ThreadModelBackup.Preview(f.P.Home,"gpt-6.3-astra","medium",out scope);
        Assert(preview.Contains("Codex 对话 2 条")&&preview.Contains("Work 对话 4 条")&&preview.Contains("归档 2 条")&&preview.Contains("更新 5 条"),preview);
        var s=Settings();s[ThreadModelBackup.Option]=scope;s["parentModel"]="gpt-6.3-astra";s["parentEffort"]="medium";
        return s;
    }
    static int ThreadCount(string path,string clause){
        int count=-1;
        using(var db=new ThreadDatabase(path,false))db.Run("SELECT count(*) FROM threads WHERE "+clause,row=>count=Int32.Parse(ThreadDatabase.Text(row,0)));
        return count;
    }
    static void VerifyThreadModels(){
        Check("对话覆盖默认关闭，本机 Codex 跨账号，Work 只匹配当前账号，含归档",()=>{
            var f=new Fixture();var path=TestThreadStore(f);
            Assert(f.Run(Settings(),false)==0&&ThreadCount(path,"model='gpt-6.3-astra'")==1,"default");
            var s=ThreadSettings(f);
            Assert(f.Run(s,false)==0,String.Join("\n",f.Log));
            Assert(ThreadCount(path,"model='gpt-6.3-astra' AND reasoning_effort='medium' AND id IN ('archive','active','unset','same','foreignCodex','local')")==6,"owned");
            Assert(ThreadCount(path,"model='gpt-6.1-sol' AND reasoning_effort='high'")==8,"unowned");
            Assert(ThreadCount(path,"project_id='project' AND is_pinned=1 AND updated_at=123 AND title='📌 项目'")==14,"metadata");
            var session=Core.Value(f.Result(),"session","");
            Assert(NativeSession.Load(session,f.P).threadModels.previous.Count==5,"backup");
            var progress=new InitializationProgress();progress.Reset(s,false);progress.Finish(f.Result());
            Assert(progress.Stages.Single(x=>x.Id==ThreadModelBackup.Stage).State=="complete","progress");
            using(var db=new ThreadDatabase(path,true))db.Run("UPDATE threads SET reasoning_effort='low' WHERE id='active'");
            TestThreadLogin(f,"person","other");
            var init=new NativeInitializer(f.P,f.Services);
            Assert(init.Run("rollback",new NativeOptions{Confirm=true},session,true).state!="complete"&&ThreadCount(path,"model='gpt-6.3-astra'")==6,"foreign rollback");
            TestThreadLogin(f,"person","workspace");
            Assert(init.Run("rollback",new NativeOptions{Confirm=true},session,true).state=="complete","restore");
            Assert(ThreadCount(path,"id IN ('foreignCodex','local') AND model='gpt-6.1-sol' AND reasoning_effort='high'")==2,"cross-account Codex restore");
            Assert(ThreadCount(path,"model IS NULL AND reasoning_effort IS NULL")==1&&ThreadCount(path,"id='archive' AND archived=1 AND model='gpt-6.1-sol' AND reasoning_effort='high'")==1&&ThreadCount(path,"id='active' AND reasoning_effort='low'")==1,"restore conflict");
        });
        Check("回滚不覆盖已切换归属的 Work 或来源变更的对话，旧版备份保留原账号限制",()=>{
            var f=new Fixture();var path=TestThreadStore(f);
            Assert(f.Run(ThreadSettings(f),false)==0,"apply");
            var backup=NativeSession.Load(Core.Value(f.Result(),"session",""),f.P).threadModels;
            using(var db=new ThreadDatabase(path,true)){
                db.Run("UPDATE threads SET creator_user_id='another' WHERE id='active'");
                db.Run("UPDATE threads SET originator='codex_work_desktop',creator_account_id='workspace',creator_user_id='person' WHERE id='local'");
            }
            backup.previous.Single(x=>x.id=="foreignCodex").originator=null;
            backup.previous.Single(x=>x.id=="archive").originator=null;
            backup.Restore(f.P.Home);
            Assert(ThreadCount(path,"id IN ('active','local','foreignCodex') AND model='gpt-6.3-astra'")==3,"restore scope widened");
            Assert(ThreadCount(path,"id='archive' AND model='gpt-6.1-sol'")==1,"legacy archive");
        });
        Check("账号切换、归属缺失或未登录时停止覆盖",()=>{
            var f=new Fixture();var path=TestThreadStore(f);var s=ThreadSettings(f);
            TestThreadLogin(f,"different","workspace");
            Assert(f.Run(s,false)!=0&&ThreadCount(path,"model='gpt-6.3-astra'")==1,"account changed");
            NativeData.Write(Path.Combine(f.P.Home,"auth.json"),"{}");
            try{ThreadSettings(f);throw new InvalidDataException("unknown owner accepted");}catch(InvalidOperationException){}
        });
        Check("对话更新失败时整批撤销，重试后不重复更新",()=>{
            var f=new Fixture();var path=TestThreadStore(f);var s=ThreadSettings(f);
            using(var db=new ThreadDatabase(path,true))db.Run("CREATE TRIGGER block BEFORE UPDATE ON threads WHEN OLD.id='archive' BEGIN SELECT RAISE(ABORT,'test'); END");
            Assert(f.Run(s,false)==2&&ThreadCount(path,"model='gpt-6.3-astra'")==1,"partial write");
            Assert(NativeSession.Load(Core.Value(f.Result(),"session",""),f.P).threadModels==null,"failed update exposed a restore action");
            using(var db=new ThreadDatabase(path,true))db.Run("DROP TRIGGER block");
            s["retryStages"]=ThreadModelBackup.Stage;
            Assert(f.Run(s,false)==0&&ThreadCount(path,"model='gpt-6.3-astra'")==6,"retry");
            Assert(f.Run(s,false)==0&&String.IsNullOrEmpty(Core.Value(f.Result(),"session","")),"duplicate backup");
        });
    }
    static Dictionary<string,object> Settings(){var s=Core.NormalizeOptions(null);s["cuaRepair"]=false;return s;}
    sealed class RegistryFake:INativeRegistry {internal Dictionary<string,RegistryValueState> V=new Dictionary<string,RegistryValueState>();public RegistryValueState Get(string k){return V.ContainsKey(k)?V[k]:new RegistryValueState{Exists=false};}public RegistryValueState GetMachine(string k){return new RegistryValueState{Exists=false};}public void Set(string k,RegistryValueState v){V[k]=v;}}
    sealed class DesktopFake:INativeDesktop {internal OfficialDesktop App;internal int Lookups;public OfficialDesktop Discover(){Lookups++;return App;}}
    sealed class ProcessFake:INativeProcesses {internal List<ProcessIdentity> Entries=new List<ProcessIdentity>();internal int Requested,Scans;public List<ProcessIdentity> List(NativePaths p,OfficialDesktop app){Scans++;return Entries.ToList();}public List<ProcessIdentity> RuntimeUsers(NativePaths p,OfficialDesktop app){return List(p,app);}public void Terminate(ProcessIdentity p){Requested++;Entries.RemoveAll(x=>x.Key==p.Key);}public List<ProcessIdentity> Wait(NativePaths p,OfficialDesktop app,IEnumerable<ProcessIdentity> tracked,int ms){return Entries.ToList();}}
    sealed class DownloadsFake:INativeDownloads {internal int Calls,TextCalls,FileCalls;internal bool Online,BadDigest;internal string DesktopManifest;public string Text(string url,Func<string,bool> validate){Calls++;TextCalls++;if(!Online)throw new IOException("offline fixture");if(url==NativeDesktopComponents.DesktopVersionManifest){if(DesktopManifest==null||!validate(DesktopManifest))throw new IOException("invalid desktop fixture");return DesktopManifest;}var value="{\"tag_name\":\"rust-v1.2.3\",\"assets\":[{\"name\":\"codex-package-x86_64-pc-windows-msvc.tar.gz\",\"digest\":\"sha256:"+NativeCua.HashBytes(Encoding.UTF8.GetBytes("archive-fixture"))+"\"}]}";if(!validate(value))throw new IOException("invalid fixture");return value;}public void File(string url,string target,Action<string> validate){Calls++;FileCalls++;if(!Online)throw new IOException("offline fixture");NativeFile.WriteAllText(target,BadDigest?"bad":"archive-fixture",new UTF8Encoding(false));validate(target);}}
    sealed class CommandsFake:INativeCommands {
        internal Func<string,int,NativeCommandResult> CliProbe;
        internal List<string> Calls=new List<string>();internal NativePaths P;internal bool FailRtk,FailPlaywright;internal string Mode="",TaskFile;
        public NativeCommandResult Run(string file,string[] args,Dictionary<string,string> env,int timeout){Calls.Add(Path.GetFileName(file)+" "+String.Join(" ",args));
            if(file.EndsWith("node.exe",StringComparison.OrdinalIgnoreCase)&&(args[0].EndsWith("playwright-launcher.cjs",StringComparison.OrdinalIgnoreCase)
                ||args[0].EndsWith("playwright-cli.js",StringComparison.OrdinalIgnoreCase))){
                if(FailPlaywright)return new NativeCommandResult{ExitCode=1,Error="Playwright 版本检查失败"};
                if(args.Skip(1).SequenceEqual(new[]{"install-browser","firefox"}))WriteFirefoxFixture(env["PLAYWRIGHT_BROWSERS_PATH"]);
                return new NativeCommandResult{Output="0.1.25"};
            }
            if(file.EndsWith("tar.exe",StringComparison.OrdinalIgnoreCase)){if(args[0]=="-tzf")return new NativeCommandResult{Output="codex-package.json\nbin/codex.exe\n"};MakePackage(args[3]);return new NativeCommandResult{Output=""};}
            if(file.EndsWith("schtasks.exe",StringComparison.OrdinalIgnoreCase)){if(args[0]=="/Create"){TaskFile=args[4];return new NativeCommandResult{Output="完成"};}return new NativeCommandResult{Output=File.ReadAllText(TaskFile)};}
            if(file.EndsWith("winget.exe",StringComparison.OrdinalIgnoreCase)&&!args.Contains("--id")&&Mode=="restart")return new NativeCommandResult{Output="Codex 9PLM9XGG6VKS 26.1.0.0 26.2.0.0 msstore"};
            if(file.EndsWith("winget.exe",StringComparison.OrdinalIgnoreCase)&&Mode=="no-installed-match")return new NativeCommandResult{ExitCode=unchecked((int)0x8a15002b),Output="找不到与输入条件匹配的已安装程序包。"};
            if(file.EndsWith("winget.exe",StringComparison.OrdinalIgnoreCase))return new NativeCommandResult{ExitCode=Mode=="restart"?3010:Mode=="network"?unchecked((int)0x80072efd):unchecked((int)0x8a15002b),Output="找不到可用的升级。"};
            if(file.EndsWith("codex.exe",StringComparison.OrdinalIgnoreCase)){
                if(Mode=="no-upgrade-access")throw new Win32Exception(5);
                var probe=CliProbe==null?null:CliProbe(file,timeout);
                if(probe!=null)return probe;
                var content=File.ReadAllText(file);
                var version=System.Text.RegularExpressions.Regex.Match(content,@"fixture-version:(\S+)");
                return new NativeCommandResult{Output="codex-cli "+(version.Success?version.Groups[1].Value:"1.2.3")+"\n"};
            }
            if(args[0]=="--version")return new NativeCommandResult{Output="rtk 1.2.0\n"};if(FailRtk)return new NativeCommandResult{ExitCode=8,Error="模拟 RTK 失败"};
            if(args.Contains("--dry-run"))return new NativeCommandResult{Output="[dry-run] would create RTK.md: "+P.RtkDoc+"\n[dry-run] would add reference to AGENTS.md: "+P.Agents+"\n[dry-run] would patch Codex hooks: "+P.Hooks+"\n"};
            if(args.Contains("--show"))return new NativeCommandResult{Output=P.RtkDoc};if(args[0]=="telemetry"){NativeData.Write(P.RtkConfig,"[telemetry]\nenabled=false\n");return new NativeCommandResult{Output="disabled"};}NativeData.Write(P.RtkDoc,"# RTK\nfixture");NativeData.Write(P.Agents,"@"+P.RtkDoc);NativeData.Write(P.Hooks,"{}");return new NativeCommandResult{Output="ok"};
        }
    }
    sealed class Fixture:IDesktopInitializationSteps {
        public IEnumerable<ConfigurationEffect> Changes{get{return new ConfigurationEffect[0];}}
        internal NativePaths P;internal NativeServices Services;internal RegistryFake Registry=new RegistryFake();internal CommandsFake Commands=new CommandsFake();internal ProcessFake Process=new ProcessFake();internal DownloadsFake Downloads=new DownloadsFake();internal List<string> Log=new List<string>(),Trace=new List<string>();internal string Fail="",Mode="official-standalone",OriginalCli;internal bool Safe=true;internal int VerifyFailure,Verified;internal int GuardRegistrations;internal string RegisteredGuardXml;
        internal Fixture(){var dir=Path.Combine(root,"case-"+Guid.NewGuid().ToString("N"));P=new NativePaths{Home=Path.Combine(dir,"home"),LocalData=Path.Combine(dir,"local"),RoamingData=Path.Combine(dir,"roaming"),Documents=Path.Combine(dir,"docs"),UserTools=Path.Combine(dir,"tools"),Workspace=Path.Combine(dir,"workspace"),Self=Core.Exe,EntryPrefix="--native "};P.SearchPath=P.UserTools;Directory.CreateDirectory(P.Documents);NativeData.Write(P.Config,"# old-config\n");NativeData.Write(P.Rtk,"fixture");OriginalCli=Path.Combine(P.Home,"packages","standalone","current","bin","codex.exe");Registry.Set("CODEX_CLI_PATH",new RegistryValueState{Exists=true,Kind="String",Value=OriginalCli});Commands.P=P;var install=Path.Combine(dir,"desktop");var app=new OfficialDesktop{FullName="OpenAI.Codex_26.1.0.0_x64__2p2nqsd0c76g0",Version="26.1.0.0",Install=install,StartupCode=KnownAlgorithm,Source=Path.Combine(install,"app","resources","cua_node")};foreach(var name in new[]{"codex.exe","codex-code-mode-host.exe","codex-command-runner.exe","codex-windows-sandbox-setup.exe"})NativeData.Write(Path.Combine(install,"app","resources",name),"fixture");NativeData.Write(Path.Combine(P.UserTools,"winget.exe"),"fixture");NativeData.Write(Path.Combine(P.UserTools,"tar.exe"),"fixture");NativeData.Write(Path.Combine(app.Source,"manifest.json"),"{}");NativeData.Write(Path.Combine(app.Source,"bin","node.exe"),"fixture-node");NativeData.Write(Path.Combine(app.Source,"bin","node_repl.exe"),"fixture-repl");NativeData.Write(Path.Combine(app.Source,"tools","cua-repl.mjs"),NativeData.Resource("BrowserLauncher.mjs"));Services=new NativeServices{Registry=Registry,Commands=Commands,Processes=Process,Desktop=new DesktopFake{App=app},Downloads=Downloads,Log=Log.Add};}
        internal NativeDesktopComponents Component(){return new NativeDesktopComponents(P,Services,Settings(),10808,Log.Add){RegisterGuard=(exe,sid)=>{GuardRegistrations++;RegisteredGuardXml=NativeDesktopComponents.TaskXml(exe,sid);},QueryGuard=()=>RegisteredGuardXml,ElevateGuard=self=>{throw new InvalidOperationException("真实提权不在隔离测试范围内");},IsAdministrator=()=>false,Health=app=>{},Signature=path=>{Assert(File.Exists(path),"signature target");}};}
        internal void AddDesktop(int id,long started,string profile=null){var app=Services.Desktop.Discover();profile=profile??Path.Combine(P.RoamingData,"Codex","web","Codex");var exe=Path.Combine(app.Install,"app","ChatGPT.exe");Process.Entries.Add(new ProcessIdentity{Id=id,Started=started,Name="ChatGPT",Path=exe,CommandLine=NativeData.Quoted(exe)});Process.Entries.Add(new ProcessIdentity{Id=id+100000,ParentId=id,Started=started,Name="ChatGPT",Path=exe,CommandLine=NativeData.Quoted(exe)+" --type=utility --user-data-dir="+NativeData.Quoted(profile)});}
        internal int Run(Dictionary<string,object> s,bool guard,int port=10808){return new NativeDesktopWorkflow(P,Services,s,this,Log.Add).Run(NativeDesktopWorkflow.Options(s,port),guard);}
        internal Dictionary<string,object> Result(){return Core.ReadJson(Log.Last(x=>x.StartsWith("@@INIT_RESULT@@")).Substring(15));}
        public string DetectCli(){Trace.Add("detect");return Mode;}public void CaptureSelection(){Trace.Add("capture");}public void RestoreSelection(){Trace.Add("restore");}
        public bool DesktopSafe{get{return Safe;}}void Step(string name){Trace.Add(name);if(Fail==name)throw new IOException("模拟 "+name+" 未完成");}
        public System.Net.IPEndPoint RelayTarget;
        public void EnableRelay(System.Net.IPEndPoint target){RelayTarget=target;Step("relay");}
        internal bool OfferDesktopUpdate;
        public bool DesktopInstallerUpdateAvailable(OfficialDesktop desktop){Step("desktop");return OfferDesktopUpdate;}public void OfficialCli(bool onlyIfMissing){Step(onlyIfMissing?"official-missing":"official");}public void Protection(){Step("guard");}public void Browser(NativeCuaResult verified){Step("browser");}
        public void SetOfficialCliAutoUpdate(bool enabled){Step(enabled?"official-auto-on":"official-auto-off");}
        public string Playwright(Action beforeWrite){Step("playwright");return "Playwright CLI 就绪";}
        public string ChromeDevTools(Action beforeWrite){Step("chrome-devtools");return "Chrome DevTools MCP 就绪";}
        internal NativeDesktopComponents CliSelection;
        public void SelectCli(string mode){
            Step("select:"+mode);
            if(CliSelection!=null)CliSelection.SelectCli(mode);
            else Registry.Set("CODEX_CLI_PATH",new RegistryValueState{Exists=mode!="desktop-native",Kind="String",Value=mode});
        }
        public void VerifyCli(string mode){
            Step("verify:"+mode);
            if(CliSelection!=null)CliSelection.VerifyCli(mode);
            Verified++;if(VerifyFailure==Verified)throw new IOException("模拟最终状态变化");
        }
    }
    public sealed class TaskSecurityFake {public string Stored="D:(A;;FA;;;SY)(A;;FA;;;BA)";public int Writes,Reads;public bool IgnoreWrite;public void SetSecurityDescriptor(string sddl,int flags){Assert(flags==0,"set flags");Writes++;if(!IgnoreWrite)Stored=sddl;}public string GetSecurityDescriptor(int flags){Assert(flags==4,"query flags");Reads++;return Stored;}}
    internal static NativePaths BrowserToolsFiles(string folder,bool firefox=true){
        var paths=new NativePaths{Home=Path.Combine(folder,"home"),Documents=Path.Combine(folder,"docs")};
        var tools=Path.Combine(paths.Home,"browser-tools");
        var node=Path.Combine(tools,"node-v24.22.3-win-x64","node.exe");
        foreach(var file in new[]{node,Path.Combine(Path.GetDirectoryName(node),@"node_modules\npm\bin\npm-cli.js"),
            Path.Combine(tools,@"cli-0.1.25\node_modules\@playwright\cli\playwright-cli.js"),
            Path.Combine(tools,@"chrome-devtools-mcp-1.13.0\node_modules\chrome-devtools-mcp\out\Default\gen\src\bin\chrome-devtools-mcp.js"),
            Path.Combine(tools,"playwright-launcher.cjs")})
            NativeData.Write(file,"fixture");
        if(firefox)WriteFirefoxFixture(Path.Combine(tools,"playwright-browsers"));
        NativeData.Write(paths.PlaywrightSkill,"<!-- Managed by Codex Init Kit -->");
        NativeData.Write(paths.Config,"[mcp_servers.chrome-devtools]\r\ncommand = "+NativeData.Json.Serialize(node)+"\r\n"+
            "[mcp_servers.chrome-devtools.env]\r\nNAME = 'value'\r\n# keep\r\n[mcp_servers.other]\r\ncommand = 'other'\r\n");
        return paths;
    }
    static void WriteFirefoxFixture(string cache){
        var folder=Path.Combine(cache,"firefox-1");
        NativeData.Write(Path.Combine(folder,"INSTALLATION_COMPLETE"),"fixture");
        NativeData.Write(Path.Combine(folder,"firefox","firefox.exe"),"fixture");
        NativeData.Write(Path.Combine(folder,"firefox","playwright.cfg"),"// fixture");
    }
    static void HeadlessAuthorizationCancellation(){if(System.Windows.Application.Current==null)new System.Windows.Application{ShutdownMode=System.Windows.ShutdownMode.OnExplicitShutdown};var window=new MainWindow(true);var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;var type=typeof(MainWindow);int starts=0,restored=0;bool presented=false;window.BringInitializationWindowForward=()=>restored++;window.WindowState=System.Windows.WindowState.Minimized;window.StartOperation=(op,id,drive,port,guard,options)=>{starts++;throw new Win32Exception(1223);};window.PresentInitializationDialog=dialog=>{presented=true;Assert(dialog.Title=="已取消初始化"&&window.WindowState==System.Windows.WindowState.Normal,"cancel result hidden");};try{var task=(System.Threading.Tasks.Task)type.GetMethod("Run",flags).Invoke(window,new object[]{"initialize","初始化",false,null,null});task.GetAwaiter().GetResult();Assert(starts==1&&presented&&restored==2&&!(bool)type.GetField("busy",flags).GetValue(window),"cancel continued or lost window");}finally{window.Close();}}
    static void MakePackage(string root,string version="1.2.3"){NativeData.Write(Path.Combine(root,"codex-package.json"),"{\"version\":\""+version+"\"}");foreach(var relative in new[]{"bin/codex.exe","bin/codex-code-mode-host.exe","codex-path/rg.exe","codex-resources/codex-command-runner.exe","codex-resources/codex-windows-sandbox-setup.exe"})NativeData.Write(Path.Combine(root,relative.Replace('/',Path.DirectorySeparatorChar)),relative=="bin/codex.exe"?"fixture-version:"+version:"fixture");}
}
}
