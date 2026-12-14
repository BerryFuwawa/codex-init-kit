using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace CodexKit {
public enum ModelSource { Desktop, BuiltIn, Saved }
public sealed class CatalogModel {
    public string Id, DefaultEffort;
    public ModelSource Source;
    public string[] Efforts;
    public readonly HashSet<string> UnverifiedEfforts=new HashSet<string>(StringComparer.Ordinal);
}
public sealed class ModelCatalog {
    public readonly Dictionary<string,CatalogModel> Models=new Dictionary<string,CatalogModel>(StringComparer.Ordinal);
    readonly List<string> orderedIds=new List<string>();
    public IEnumerable<string> ModelIds {get{return orderedIds;}}
    void Add(CatalogModel model){Models.Add(model.Id,model);orderedIds.Add(model.Id);}
    readonly HashSet<string> unavailable=new HashSet<string>(StringComparer.Ordinal){"gpt-5.5","gpt-reserve","codex-auto-review"};
    public string Source="尚未读取本机模型列表";
    public static readonly string[] CommonEfforts={"none","minimal","low","medium","high","xhigh","max","ultra"};
    public static bool ValidId(string value){return value!=null&&Regex.IsMatch(value,"^[A-Za-z0-9][A-Za-z0-9._/:+-]{0,127}\\z");}
    public static ModelCatalog Preset(){
        var result=new ModelCatalog{Source="内置模型列表 · 2026-12-15（可用性取决于账号和客户端）"};
        result.Add(new CatalogModel{Id="gpt-6.3-astra",Source=ModelSource.BuiltIn,DefaultEffort="medium",
            Efforts=Native.NativeOptions.StandardEfforts.Concat(new[]{"persistent"}).ToArray()});
        foreach(var id in new[]{"gpt-6.2-sol","gpt-6.2-astra","gpt-6.1-terra","gpt-6.1-sol","gpt-6-astra","gpt-6-sol","gpt-6-luna","gpt-5.6-sol","gpt-5.6-terra","gpt-5.6-luna"}){
            var efforts=id.EndsWith("-luna")?new[]{"low","medium","high","xhigh","max"}:Native.NativeOptions.StandardEfforts.ToArray();
            var defaultEffort=id.StartsWith("gpt-6.2-",StringComparison.Ordinal)?"low":"medium";
            result.Add(new CatalogModel{Id=id,Source=ModelSource.BuiltIn,DefaultEffort=defaultEffort,Efforts=efforts});
        }
        return result;
    }
    public static ModelCatalog Load(string home){
        var cache=Path.Combine(home,"models_cache.json");
        if(!File.Exists(cache))return Preset();
        try{
            return Parse(File.ReadAllText(cache,Encoding.UTF8));
        }catch(IOException){return Preset();}
        catch(UnauthorizedAccessException){return Preset();}
        catch(InvalidDataException){return Preset();}
        catch(ArgumentException){return Preset();}
        catch(InvalidOperationException){return Preset();}
    }
    public static ModelCatalog Parse(string json) {
        var parser=new JavaScriptSerializer{MaxJsonLength=4*1024*1024};
        var root=parser.DeserializeObject(json) as Dictionary<string,object>;
        if(root==null||!root.ContainsKey("models"))throw new InvalidDataException("模型列表格式无法识别。");
        var models=root["models"] as object[];if(models==null)throw new InvalidDataException("模型列表格式无法识别。");
        return FromRows(models.OfType<Dictionary<string,object>>(),false,Get(root,"fetched_at"));
    }
    internal static ModelCatalog FromRows(IEnumerable<Dictionary<string,object>> models,bool fromCli,string timestamp){
        var result=new ModelCatalog();
        var preset=Preset();
        var rows=new List<Dictionary<string,object>>();
        var idKey=fromCli?"model":"slug";
        bool hasRows=false;
        foreach(var row in models){
            var id=Get(row,idKey);
            if(!ValidId(id))continue;
            hasRows=true;
            var visibility=Get(row,"visibility");
            if(fromCli?Get(row,"hidden").Equals("true",StringComparison.OrdinalIgnoreCase):visibility.Length>0&&visibility!="list")
                result.unavailable.Add(id);
            else rows.Add(row);
        }
        if(!fromCli&&!hasRows)return preset;
        foreach(var row in rows){
            var id=Get(row,idKey);
            if(result.unavailable.Contains(id)||result.Models.ContainsKey(id))continue;
            var levels=new List<string>();object raw;
            if(row.TryGetValue(fromCli?"supportedReasoningEfforts":"supported_reasoning_levels",out raw)&&raw is IEnumerable){
                foreach(var level in ((IEnumerable)raw).OfType<Dictionary<string,object>>()){
                    var effort=Get(level,fromCli?"reasoningEffort":"effort");
                    if(Native.NativeOptions.ValidEffort(effort)&&!levels.Contains(effort))levels.Add(effort);
                }
            }
            var model=new CatalogModel{Id=id,Source=ModelSource.Desktop,DefaultEffort=Get(row,fromCli?"defaultReasoningEffort":"default_reasoning_level")};
            if(levels.Count==0){
                // Older caches may name a model without listing its reasoning levels.
                CatalogModel fallback;
                if(Native.NativeOptions.ValidEffort(model.DefaultEffort))levels.Add(model.DefaultEffort);
                else if(preset.Models.TryGetValue(id,out fallback)){
                    levels.AddRange(fallback.Efforts);
                    model.DefaultEffort=fallback.DefaultEffort;
                    model.UnverifiedEfforts.UnionWith(levels);
                }
            }
            model.Efforts=levels.ToArray();
            result.Add(model);
        }
        if(result.Models.Count==0&&fromCli)throw new InvalidDataException("Codex 未返回可用的模型列表。");
        foreach(var id in preset.ModelIds)
            if(!result.Models.ContainsKey(id)&&!result.unavailable.Contains(id))result.Add(preset.Models[id]);
        result.Source=fromCli?"Codex 模型列表":"本机 Codex 模型缓存";
        DateTimeOffset fetched;
        if(!fromCli&&DateTimeOffset.TryParse(timestamp,out fetched)){result.Source+=" · "+fetched.ToLocalTime().ToString("yyyy-MM-dd HH:mm");if(DateTimeOffset.UtcNow-fetched>TimeSpan.FromHours(24))result.Source+="（超过 24 小时）";}
        if(result.Models.Values.Any(model=>model.Source==ModelSource.BuiltIn))result.Source+=" · 标「内置」的型号由工具补充";
        return result;
    }
    static string Get(Dictionary<string,object> row,string key){object value;return row.TryGetValue(key,out value)?Convert.ToString(value):"";}
    public void IncludeCurrent(string model,string effort) {
        if(unavailable.Contains(model))return;
        CatalogModel entry;
        if(!Models.TryGetValue(model,out entry)){entry=new CatalogModel{Id=model,Source=ModelSource.Saved,DefaultEffort=effort,Efforts=new string[0]};Add(entry);}
        if(!entry.Efforts.Contains(effort)){entry.Efforts=entry.Efforts.Concat(new[]{effort}).ToArray();entry.UnverifiedEfforts.Add(effort);}
    }
    public string Check(string model,string effort) {
        if(!ValidId(model))throw new InvalidOperationException("模型 ID 格式不正确，例如 gpt-6.1-sol；不能填写展示名称或空格。");
        if(!Native.NativeOptions.ValidEffort(effort))throw new InvalidOperationException("请选择有效的思考强度。");
        CatalogModel entry;
        if(!Models.TryGetValue(model,out entry))throw new InvalidOperationException("模型不在当前列表中，请重新检查并从下拉框选择。");
        var modelLabel=DisplayName(model);
        var effortLabel=EffortLabels.Display(effort);
        if(entry.Efforts.Length==0)return "已找到 "+modelLabel+"，但列表未提供思考强度；该强度尚未验证。";
        if(!entry.Efforts.Contains(effort))throw new InvalidOperationException(modelLabel+" 的可选强度为 "+string.Join("、",entry.Efforts.Select(EffortLabels.Display))+"。");
        if(entry.UnverifiedEfforts.Contains(effort))return modelLabel+" / "+effortLabel+"（尚未验证）。";
        return "配置核对通过："+modelLabel+" / "+effortLabel+"。";
    }
    public string DisplayName(string id){
        CatalogModel model;
        return ModelLabels.Display(id)+(id!=null&&Models.TryGetValue(id,out model)&&model.Source==ModelSource.BuiltIn?"（内置）":"");
    }
}
}
