using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace CodexKit {
public static class CurrentModelSettingsTests {
    static void Assert(bool value,string message){if(!value)throw new InvalidDataException(message);}
    static void Write(string path,string text){File.WriteAllText(path,text,new UTF8Encoding(false));}
    static ModelCatalog ReadList(){
        var replies=new[]{
            "{\"id\":1,\"result\":{}}",
            "{\"method\":\"unrelated\",\"params\":{}}",
            "{\"id\":2,\"result\":{\"data\":[{\"id\":\"alias\",\"model\":\"gpt-6.3-astra\",\"hidden\":false,\"defaultReasoningEffort\":\"medium\",\"supportedReasoningEfforts\":[{\"reasoningEffort\":\"medium\"},{\"reasoningEffort\":\"persistent\"},{\"reasoningEffort\":\"persistent\"}]}],\"nextCursor\":\"page-2\"}}",
            "{\"id\":3,\"result\":{\"data\":[{\"model\":\"gpt-6.2-sol\",\"defaultReasoningEffort\":\"ultra\"},{\"model\":\"gpt-5.6-terra\",\"hidden\":true},{\"model\":\"gpt-6.3-astra\"},{\"model\":\"future/model\",\"defaultReasoningEffort\":\"new_effort\"}],\"nextCursor\":null}}"
        };
        var output=new StringWriter();
        var catalog=ModelListClient.Read(new StringReader(String.Join("\n",replies)),output);
        var sent=output.ToString().Split(new[]{'\n'},StringSplitOptions.RemoveEmptyEntries).Select(Core.ReadJson).ToArray();
        Assert(sent.Select(x=>(string)x["method"]).SequenceEqual(new[]{"initialize","initialized","model/list","model/list"})&&output.ToString().Contains("page-2"),"Missing handshake or pagination");
        return catalog;
    }
    public static void Run(string root) {
        var home=Path.Combine(root,"model-settings");Directory.CreateDirectory(home);
        var config=Path.Combine(home,"config.toml");var agents=Path.Combine(home,"AGENTS.md");
        var empty=CurrentModelSettings.Load(home);
        Assert(empty.AutoAssign&&!empty.Subagents&&empty.ParentModel=="gpt-6.2-sol"&&empty.ParentEffort=="medium"&&empty.ChildModel=="gpt-6.1-sol"&&empty.ChildEffort=="medium"&&empty.MaxConcurrentSubagents==6,"Missing model settings did not use defaults");
        Write(config,"[features]\nmulti_agent = true\n");
        Assert(CurrentModelSettings.Load(home).Subagents,"Legacy enabled setting was not inherited");
        Write(config,"features.multi_agent = true\nagents.enabled = false\n");
        Assert(!CurrentModelSettings.Load(home).Subagents,"Modern disabled setting did not take precedence");
        Write(config,"[agents]\nenabled = false\nmax_concurrent_threads_per_session = 3\n[features.multi_agent_v2]\nenabled = true\nmax_concurrent_threads_per_session = 8\n");
        var forcedV2=CurrentModelSettings.Load(home);
        Assert(forcedV2.Subagents&&forcedV2.MaxConcurrentSubagents==7,"V2's total thread limit must include the main thread and take precedence over the general limit");
        Write(config,"features.multi_agent_v2.enabled = false\nfeatures.multi_agent_v2.max_concurrent_threads_per_session = 1\nagents.max_concurrent_threads_per_session = 3\n");
        var mainOnly=CurrentModelSettings.Load(home);
        Assert(!mainOnly.Subagents&&mainOnly.MaxConcurrentSubagents==0,"An inherited V2 total of one leaves room only for the main thread");
        Write(config,"model = 'gpt-6-astra' # parent\nmodel_reasoning_effort = \"max\"\n[agents]\ndefault_subagent_model = \"gpt-6-luna\"\ndefault_subagent_reasoning_effort = 'high'\n[profiles.other]\nmodel = \"wrong\"\n");
        Write(agents,"unrelated model = no\nBEGIN CODEX LUNA PROMPT V1.3\nmodel = gpt-5.5\nmodel_reasoning_effort = low\nEND CODEX LUNA PROMPT V1.3\n");
        var current=CurrentModelSettings.Load(home);
        Assert(current.ParentModel=="gpt-6-astra"&&current.ParentEffort=="max"&&!current.AutoAssign&&current.ChildModel=="gpt-6-luna"&&current.ChildEffort=="high","Global parent or configured child settings were not inherited");
        Write(config,"model_reasoning_effort = \"high\"\n[profiles.other]\nmodel = \"not-global\"\n");
        current=CurrentModelSettings.Load(home);
        Assert(current.ParentModel=="gpt-6.2-sol"&&current.ParentEffort=="high"&&!current.AutoAssign&&current.ChildModel=="gpt-5.5"&&current.ChildEffort=="low","Partial defaults or managed child settings were not inherited");
        Write(config,"agents.default_subagent_model = \"future/model\"\nagents.default_subagent_reasoning_effort = \"xhigh\"\n");
        File.Delete(agents);current=CurrentModelSettings.Load(home);
        Assert(current.ChildModel=="future/model"&&current.ChildEffort=="xhigh","Dotted and table child settings were not inherited");
        var catalog=ModelCatalog.Preset();catalog.IncludeCurrent(current.ChildModel,current.ChildEffort);
        Assert(catalog.Check(current.ChildModel,current.ChildEffort).Contains("尚未验证"),"An inherited unknown model was lost or falsely verified");
        catalog.IncludeCurrent("gpt-6-luna","ultra");Assert(catalog.Check("gpt-6-luna","ultra").Contains("尚未验证"),"An inherited unknown effort was lost or falsely verified");
        catalog.IncludeCurrent("gpt-5.5","max");Assert(!catalog.Models.ContainsKey("gpt-5.5"),"A retired preset returned through saved settings");
        var hiddenOnly=ModelCatalog.Parse("{\"models\":[{\"slug\":\"gpt-6.2-astra\",\"visibility\":\"hide\"}]}");
        Assert(!hiddenOnly.Models.ContainsKey("gpt-6.2-astra")&&hiddenOnly.DisplayName("gpt-6.2-sol")=="GPT 6.2 Sol（内置）","An all-hidden cache lost exclusions during fallback");
        Assert(catalog.DisplayName(current.ChildModel)==current.ChildModel,"Saved custom model incorrectly marked as built in");
        var live=ReadList();
        Assert(live.ModelIds.Take(2).SequenceEqual(new[]{"gpt-6.3-astra","gpt-6.2-sol"})&&!live.Models.ContainsKey("gpt-5.6-terra")&&!live.Models.ContainsKey("alias"),"Hidden, duplicate or alias leaked");
        Assert(live.Models["gpt-6.3-astra"].Efforts.SequenceEqual(new[]{"medium","persistent"})&&live.DisplayName("gpt-6.2-sol")=="GPT 6.2 Sol"&&live.DisplayName("gpt-6-astra").EndsWith("（内置）"),"Live model precedence or efforts lost");
        foreach(var response in new[]{"{\"data\":[]}","{\"data\":[{\"model\":\"bad model\"}]}","{\"data\":[{\"model\":\"only-hidden\",\"hidden\":true}]}","{}"}){
            bool failed=false;
            try{ModelListClient.Read(new StringReader("{\"id\":1,\"result\":{}}\n{\"id\":2,\"result\":"+response+"}"),new StringWriter());}catch(InvalidDataException){failed=true;}
            Assert(failed,"Empty or invalid response replaced local choices");
        }
        Write(config,"model = \"bad model\"\n");bool rejected=false;try{CurrentModelSettings.Load(home);}catch(InvalidDataException){rejected=true;}
        Assert(rejected,"Invalid current model silently became a default");
    }
    public static void VerifyWindow(string root) {
        var home=Path.Combine(root,"model-settings");
        var config=Path.Combine(home,"config.toml");var agents=Path.Combine(home,"AGENTS.md");
        Write(config,"model = \"gpt-6-astra\"\nmodel_reasoning_effort = \"max\"\n[agents]\ndefault_subagent_model = \"gpt-6-luna\"\ndefault_subagent_reasoning_effort = \"high\"\n");
        var before=File.ReadAllText(config);var previous=Environment.GetEnvironmentVariable("CODEX_HOME",EnvironmentVariableTarget.Process);
        try {
            Environment.SetEnvironmentVariable("CODEX_HOME",home,EnvironmentVariableTarget.Process);
            var offline=ModelListClient.Load(null,false,System.Threading.CancellationToken.None);
            Assert(offline.Models.Values.All(x=>x.Source==ModelSource.BuiltIn)&&offline.Models["gpt-6.3-astra"].Efforts.Contains("persistent"),"Offline setup needs a local CLI or network");
            Assert(ModelCatalog.Parse("{\"models\":[]}").Source==ModelCatalog.Preset().Source,"Empty cache reported as available");
            var window=new MainWindow(false);
            try {
                var flags=BindingFlags.Instance|BindingFlags.NonPublic;var type=window.GetType();
                Func<string,ComboBox> combo=name=>(ComboBox)type.GetField(name,flags).GetValue(window);
                var limitField=type.GetField("maxConcurrentSubagentsInput",flags);
                var limit=(TextBox)limitField.GetValue(window);
                var optionsMethod=type.GetMethod("Options",flags);
                var summaryMethod=type.GetMethod("InitSummary",flags);
                Assert(Convert.ToString(combo("parentModel").SelectedItem)=="gpt-6-astra"&&Convert.ToString(combo("parentEffort").SelectedItem)=="max"&&Convert.ToString(combo("childModel").SelectedItem)=="gpt-6-luna"&&Convert.ToString(combo("childEffort").SelectedItem)=="high","Window did not load current settings at startup");
                Assert(!combo("childModel").IsEnabled&&!limit.IsEnabled&&limit.Text=="6"&&File.ReadAllText(config)==before&&!File.Exists(agents),"Opening the window changed the default limit, modified configuration, or enabled subagents");

                var expectedEfforts=new[]{"low","medium","high","xhigh","max","ultra"};
                var parentEffort=combo("parentEffort");
                combo("parentModel").SelectedItem="gpt-6.2-sol";
                Assert(parentEffort.Items.Cast<string>().SequenceEqual(expectedEfforts),"GPT-6.2 Sol did not expose its six reasoning efforts");
                parentEffort.SelectedItem="ultra";

                var subagents=(CheckBox)type.GetField("subagents",flags).GetValue(window);
                subagents.IsChecked=true;
                var childEffort=combo("childEffort");
                combo("childModel").SelectedItem="gpt-6.2-astra";
                Assert(childEffort.IsEnabled&&childEffort.Items.Cast<string>().SequenceEqual(expectedEfforts),"GPT-6.2 Astra did not expose its six reasoning efforts");
                childEffort.SelectedItem="xhigh";
                Assert(limit.IsEnabled,"Manual assignment does not allow editing the concurrent subagent limit");
                limit.Text="4";
                var pending=type.GetField("pendingModels",flags);
                var working=type.GetField("busy",flags);
                var incoming=ReadList();
                working.SetValue(window,true);pending.SetValue(window,incoming);
                type.GetMethod("ApplyPendingModels",flags).Invoke(window,null);
                Assert(ReferenceEquals(pending.GetValue(window),incoming),"Busy UI lost a model refresh");
                working.SetValue(window,false);
                type.GetMethod("UpdateBusyControls",flags).Invoke(window,null);
                Assert(pending.GetValue(window)==null&&ReferenceEquals(type.GetField("modelCatalog",flags).GetValue(window),incoming),"Idle UI did not apply the queued model list");
                Assert(Equals(combo("parentModel").SelectedItem,"gpt-6.2-sol")&&Equals(parentEffort.SelectedItem,"ultra")&&Equals(combo("childModel").SelectedItem,"gpt-6.2-astra")&&Equals(childEffort.SelectedItem,"xhigh")&&limit.Text=="4","Refresh changed manual selections");
                Assert(combo("parentModel").Items.Contains("future/model")&&!combo("childModel").Items.Contains("gpt-5.6-terra"),"New model or exclusion missing from pickers");

                var selected=(Dictionary<string,object>)optionsMethod.Invoke(window,null);
                var selectedPort=(int)type.GetMethod("Port",flags).Invoke(window,null);
                var paths=new Native.NativePaths{Workspace=root,Home=home};
                var manualOptions=NativeDesktopWorkflow.Options(selected,selectedPort);
                var generated=Native.NativeInitializer.Config(paths,manualOptions);
                Assert(ManagedToml.SavedValue(generated,"model")=="gpt-6.2-sol"&&ManagedToml.SavedValue(generated,"model_reasoning_effort")=="ultra","Parent selection did not reach the generated configuration");
                Assert(ManagedToml.SavedValue(generated,"agents","default_subagent_model")=="gpt-6.2-astra"&&ManagedToml.SavedValue(generated,"agents","default_subagent_reasoning_effort")=="xhigh","Child selection did not reach the generated configuration");
                Assert(manualOptions.MaxConcurrentSubagents==4&&generated.Contains("\nmax_concurrent_threads_per_session = 4\n")&&ManagedToml.V2Enabled(generated),"Manual assignment did not enable V2 with the selected concurrent limit");
                Write(config,generated);
                var manual=CurrentModelSettings.Load(home);
                Assert(manual.Subagents&&!manual.AutoAssign&&manual.ChildModel=="gpt-6.2-astra"&&manual.ChildEffort=="xhigh"&&manual.MaxConcurrentSubagents==4,"Saved manual selection did not round trip");
                Write(config,before);
                combo("childModel").SelectedItem="自动指派";
                Assert(!childEffort.IsEnabled&&Equals(childEffort.SelectedItem,"由父模型决定")&&limit.IsEnabled&&limit.Text=="4","Automatic assignment changed the limit or unlocked its effort");
                window.ApplyModelCatalog(ReadList());
                Assert(!childEffort.IsEnabled&&Equals(combo("childModel").SelectedItem,"自动指派")&&limit.Text=="4","Refresh broke automatic assignment");
                combo("parentModel").SelectedItem="gpt-6.3-astra";
                parentEffort.SelectedItem="persistent";
                selected=(Dictionary<string,object>)optionsMethod.Invoke(window,null);
                Assert(Equals(selected["parentEffort"],"persistent"),"Live effort cannot be selected");
                combo("parentModel").SelectedItem="future/model";
                window.ApplyModelCatalog(ModelCatalog.Preset());
                Assert(Equals(combo("parentModel").SelectedItem,"future/model")&&Equals(parentEffort.SelectedItem,"new_effort"),"Missing model lost when falling back");
                const string resetLabel="恢复默认模型设置";
                foreach(var tab in new[]{0,1}){
                    type.GetField("configurationTab",flags).SetValue(window,tab);
                    type.GetMethod("Navigate",flags).Invoke(window,new object[]{"初始化"});
                    Assert(!InitializationFlowTests.Descendants<Button>((DependencyObject)window.Content).Any(button=>Equals(button.Content,resetLabel)),"Model reset appeared outside model settings");
                }
                type.GetField("configurationTab",flags).SetValue(window,2);
                type.GetMethod("Navigate",flags).Invoke(window,new object[]{"初始化"});
                var review=InitializationFlowTests.Descendants<Button>((DependencyObject)window.Content).Single(button=>Equals(button.Content,"查看变更"));
                var limitError=(TextBlock)type.GetField("maxConcurrentSubagentsError",flags).GetValue(window);
                limit.Text="2.5";
                bool unexpectedDialog=false;
                var dismiss=window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
                    foreach(var dialog in window.OwnedWindows.Cast<Window>().Where(candidate=>candidate.Title=="操作未完成").ToArray()){
                        unexpectedDialog=true;
                        dialog.Close();
                    }
                }));
                try{review.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}finally{dismiss.Abort();}
                Assert(!unexpectedDialog&&(int)type.GetField("wizard",flags).GetValue(window)==0&&limitError.Visibility==Visibility.Visible,"Invalid concurrent limit advanced beyond editable settings");
                foreach(var invalid in new[]{"","2.5","0","-1",long.MaxValue.ToString()}){
                    limit.Text=invalid;
                    bool rejected=false;
                    try{summaryMethod.Invoke(window,null);}catch(TargetInvocationException ex){if(!(ex.InnerException is InvalidOperationException))throw;rejected=true;}
                    Assert(rejected&&File.ReadAllText(config)==before,"Invalid concurrent limit reached initialization confirmation: "+invalid);
                }
                limit.Text="9";
                Assert(limitError.Visibility==Visibility.Collapsed,"Correcting the concurrent limit left the validation message visible");
                selected=(Dictionary<string,object>)optionsMethod.Invoke(window,null);
                var auto=NativeDesktopWorkflow.Options(selected,selectedPort);
                var desired=Native.NativeInitializer.Config(paths,auto);
                var merged=ManagedToml.Merge(generated,desired,generated);
                var manualRules=Native.NativeInitializer.Rules(paths,manualOptions);
                var rules=NativeDesktopReconcile.RulesText(manualRules,Native.NativeInitializer.Rules(paths,auto),paths);
                Assert(auto.ChildAutoAssign&&auto.Subagents&&!merged.Contains("default_subagent_")&&rules.Contains("## 自动指派")&&!rules.Contains("model_reasoning_effort ="),"Automatic assignment retained fixed model or effort");
                Assert(auto.MaxConcurrentSubagents==9&&merged.Contains("\nmax_concurrent_threads_per_session = 9\n")&&manualRules.Contains("最多 4 个")&&rules.Contains("最多 9 个"),"The selected concurrent limits did not reach configuration and rules");
                Assert(rules.Contains("显式传入 model 和 reasoning_effort")&&rules.Contains("fork_turns=\"none\""),"Automatic assignment must request per-task model and effort overrides");
                Assert(!rules.Contains("gpt-6-sol")&&!rules.Contains("GPT-6-astra"),"Automatic assignment names example models");
                Assert(File.ReadAllText(config)==before,"Changing the model controls saved settings before confirmation");
                Write(config,merged);Write(agents,rules);
                var reopened=new MainWindow(false);
                try{
                    Assert(((CheckBox)type.GetField("subagents",flags).GetValue(reopened)).IsChecked==true&&Equals(((ComboBox)type.GetField("childModel",flags).GetValue(reopened)).SelectedItem,"自动指派")&&!((ComboBox)type.GetField("childEffort",flags).GetValue(reopened)).IsEnabled,"Automatic assignment did not survive reopening");
                    var reopenedLimit=(TextBox)limitField.GetValue(reopened);
                    Assert(reopenedLimit.IsEnabled&&reopenedLimit.Text=="9","Reopening did not inherit the saved concurrent limit");
                    ((CheckBox)type.GetField("subagents",flags).GetValue(reopened)).IsChecked=false;
                    Assert(!reopenedLimit.IsEnabled&&reopenedLimit.Text=="9","Disabling subagents cleared the saved preference or left it editable");
                    var offOptions=NativeDesktopWorkflow.Options((Dictionary<string,object>)optionsMethod.Invoke(reopened,null),selectedPort);
                    Write(config,ManagedToml.Merge(merged,Native.NativeInitializer.Config(paths,offOptions),desired));
                    Write(agents,Native.NativeInitializer.Rules(paths,offOptions));
                }finally{reopened.Close();}
                var off=CurrentModelSettings.Load(home);Assert(!off.Subagents&&off.AutoAssign&&off.MaxConcurrentSubagents==9,"Disabled automatic mode lost the concurrent limit");

                var reset=InitializationFlowTests.Descendants<Button>((DependencyObject)window.Content)
                    .Single(button=>Equals(button.Content,resetLabel));
                var modelNote=(TextBlock)type.GetField("modelCheck",flags).GetValue(window);
                Assert(reset.Parent==modelNote.Parent&&Grid.GetColumn(reset)>Grid.GetColumn(modelNote)&&reset.HorizontalAlignment==HorizontalAlignment.Right,"Model reset is not beside the note at the right edge of model settings");
                var savedConfig=File.ReadAllText(config);
                var savedRules=File.ReadAllText(agents);
                combo("parentModel").SelectedItem="gpt-6.2-astra";
                parentEffort.SelectedItem="max";
                combo("childModel").SelectedItem="gpt-6.2-sol";
                childEffort.SelectedItem="ultra";
                ((CheckBox)type.GetField("cuaRepair",flags).GetValue(window)).IsChecked=false;
                var beforeReset=(Dictionary<string,object>)optionsMethod.Invoke(window,null);
                limit.Text="2.5";
                reset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var defaults=(Dictionary<string,object>)optionsMethod.Invoke(window,null);
                Assert(Equals(defaults["parentModel"],"gpt-6.2-sol")&&Equals(defaults["parentEffort"],"medium")
                    &&Equals(defaults["childAutoAssign"],true)&&Equals(childEffort.SelectedItem,"由父模型决定")&&!childEffort.IsEnabled,
                    "Reset did not select the default parent model and effort and automatic child assignment");
                Assert(limit.IsEnabled&&limit.Text=="6"&&Equals(defaults["maxConcurrentSubagents"],6L)&&limitError.Visibility==Visibility.Collapsed,
                    "Reset did not restore the default concurrent limit and clear its invalid draft");
                var resetKeys=new[]{"parentModel","parentEffort","childAutoAssign","childModel","childEffort","maxConcurrentSubagents"};
                Assert(beforeReset.Where(entry=>!resetKeys.Contains(entry.Key)).All(entry=>Equals(entry.Value,defaults[entry.Key])),
                    "Reset changed options outside model settings");

                parentEffort.SelectedItem="high";
                combo("childModel").SelectedItem="gpt-6.2-astra";
                childEffort.SelectedItem="xhigh";
                limit.Text="11";
                subagents.IsChecked=false;
                reset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                defaults=(Dictionary<string,object>)optionsMethod.Invoke(window,null);
                Assert(Equals(defaults["subagents"],false)&&!combo("childModel").IsEnabled&&!childEffort.IsEnabled&&!limit.IsEnabled
                    &&Equals(defaults["childAutoAssign"],true)&&Equals(combo("childModel").SelectedItem,"自动指派")
                    &&Equals(childEffort.SelectedItem,"由父模型决定")&&Equals(defaults["parentEffort"],"medium")
                    &&limit.Text=="6"&&Equals(defaults["maxConcurrentSubagents"],6L),
                    "Reset did not restore the default settings while keeping subagents disabled");
                var disabledDefaults=NativeDesktopWorkflow.Options(defaults,selectedPort);
                var disabledConfig=ManagedToml.Merge(generated,Native.NativeInitializer.Config(paths,disabledDefaults),generated);
                var disabledRules=NativeDesktopReconcile.RulesText(manualRules,Native.NativeInitializer.Rules(paths,disabledDefaults),paths);
                var disabledHome=Path.Combine(root,"disabled-model-defaults");
                Directory.CreateDirectory(disabledHome);
                Write(Path.Combine(disabledHome,"config.toml"),disabledConfig);
                Write(Path.Combine(disabledHome,"AGENTS.md"),disabledRules);
                var savedDefaults=CurrentModelSettings.Load(disabledHome);
                Assert(!savedDefaults.Subagents&&!ManagedToml.V2Enabled(disabledConfig)&&savedDefaults.AutoAssign&&savedDefaults.MaxConcurrentSubagents==6
                    &&!disabledConfig.Contains("default_subagent_")&&!disabledRules.Contains("BEGIN CODEX LUNA PROMPT"),
                    "Saving disabled reset defaults would enable subagents, keep manual assignment, or install LUNA rules");
                Assert((int)type.GetField("wizard",flags).GetValue(window)==0&&File.ReadAllText(config)==savedConfig&&File.ReadAllText(agents)==savedRules,
                    "Reset navigated away from editable settings or saved configuration before confirmation");
                combo("parentModel").SelectedItem="gpt-5.6-terra";
                combo("childModel").SelectedItem="gpt-5.6-terra";
                window.ApplyModelCatalog(ReadList());
                Assert(combo("parentModel").SelectedItem==null&&Equals(combo("childModel").SelectedItem,"自动指派"),"Refresh silently substituted a hidden model or blocked disabled subagents");
                combo("parentModel").SelectedItem="gpt-6.3-astra";
                Assert(Equals(combo("parentEffort").SelectedItem,"medium"),"Reselecting a visible model failed");
            } finally {window.Close();}
            Write(config,"model = 'gpt-5.5'\n[agents]\ndefault_subagent_model = 'gpt-6-luna'\n");
            var cache=Path.Combine(home,"models_cache.json");
            Write(cache,"{\"models\":[{\"slug\":\"gpt-6.2-astra\",\"visibility\":\"list\",\"default_reasoning_level\":\"low\",\"supported_reasoning_levels\":[{\"effort\":\"low\"}]},{\"slug\":\"gpt-6-luna\",\"visibility\":\"hide\",\"supported_reasoning_levels\":[{\"effort\":\"high\"}]}]}");
            try{
                var cached=ModelListClient.Load(null,true,new System.Threading.CancellationToken(true));
                Assert(cached.Models["gpt-6.2-astra"].Efforts.SequenceEqual(new[]{"low"})&&!cached.Models.ContainsKey("gpt-6-luna"),"Cancelled query lost local model metadata or exclusions");
                var filtered=new MainWindow(false);
                try{
                    var flags=BindingFlags.Instance|BindingFlags.NonPublic;
                    Func<string,ComboBox> box=name=>(ComboBox)filtered.GetType().GetField(name,flags).GetValue(filtered);
                    var ids=box("parentModel").Items.Cast<string>().ToArray();
                    Assert(ids[0]=="gpt-6.2-astra"&&ids.Contains("gpt-6.2-sol")&&!ids.Contains("gpt-6-luna")&&!ids.Contains("gpt-5.5")&&ids.Distinct().Count()==ids.Length,"Desktop models must precede missing presets and exclude hidden or retired models");
                    Assert(box("childModel").Items.Cast<string>().SequenceEqual(new[]{"自动指派"}.Concat(ids)),"Child picker differs from parent picker");
                    var render=typeof(MainWindow).GetMethod("RenderedChoice",BindingFlags.Static|BindingFlags.NonPublic);
                    foreach(var name in new[]{"parentModel","childModel"}){
                        Assert(Equals(render.Invoke(null,new object[]{box(name),"gpt-6.2-astra"}),"GPT 6.2 Astra"),"Desktop model marked as built in");
                        Assert(Equals(render.Invoke(null,new object[]{box(name),"gpt-6.2-sol"}),"GPT 6.2 Sol（内置）"),"Missing preset source label");
                    }
                    box("parentModel").SelectedItem="gpt-6.2-astra";
                    Assert(box("parentEffort").Items.Cast<string>().SequenceEqual(new[]{"low"}),"Built-in reasoning levels overrode local metadata");
                    box("parentModel").SelectedItem=box("childModel").SelectedItem="gpt-6.2-sol";
                    ((CheckBox)filtered.GetType().GetField("subagents",flags).GetValue(filtered)).IsChecked=true;
                    var selected=(Dictionary<string,object>)filtered.GetType().GetMethod("Options",flags).Invoke(filtered,null);
                    var port=(int)filtered.GetType().GetMethod("Port",flags).Invoke(filtered,null);
                    var generated=Native.NativeInitializer.Config(new Native.NativePaths{Home=home,Workspace=root},NativeDesktopWorkflow.Options(selected,port));
                    Assert(ManagedToml.SavedValue(generated,"model")=="gpt-6.2-sol"&&ManagedToml.SavedValue(generated,"agents","default_subagent_model")=="gpt-6.2-sol","Built-in source label leaked into configuration");
                    filtered.GetType().GetMethod("ResetModelSettings",flags).Invoke(filtered,null);
                    Assert(Equals(box("parentModel").SelectedItem,"gpt-6.2-astra")&&Equals(box("parentEffort").SelectedItem,"low")&&Equals(box("childModel").SelectedItem,"自动指派"),"Reset selected an unavailable model or effort");
                    Assert(File.ReadAllText(config).Contains("gpt-5.5"),"Filtering changed saved settings before initialization");
                    Write(config,generated);
                }finally{filtered.Close();}
                var saved=new MainWindow(false);
                try{
                    foreach(var name in new[]{"parentModel","childModel"}){
                        var box=(ComboBox)typeof(MainWindow).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(saved);
                        Assert(Equals(box.SelectedItem,"gpt-6.2-sol"),"Reopening replaced an explicitly selected built-in model");
                    }
                }finally{saved.Close();}
            }finally{File.Delete(cache);}
        } finally {Environment.SetEnvironmentVariable("CODEX_HOME",previous,EnvironmentVariableTarget.Process);}
    }
}
}
