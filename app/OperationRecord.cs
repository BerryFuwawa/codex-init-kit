using System;using System.IO;using System.Linq;using System.Collections.Generic;using System.Text;
namespace CodexKit {
internal sealed class InitializationRequest {
    internal readonly string Drive;internal readonly int Port;internal readonly bool Guard;
    readonly Dictionary<string,object> options;
    internal InitializationRequest(string drive,int port,bool guard,Dictionary<string,object> values){Drive=drive;Port=port;Guard=guard;options=Core.ReadJson(Core.Json.Serialize(values));}
    internal Dictionary<string,object> Options(){return Core.ReadJson(Core.Json.Serialize(options));}
}
internal sealed class OperationRecord {
    public string id,title,version,started,finished,state,rawPath,summary;
    public object[] steps;public ConfigurationEffect[] effects;
    internal string Raw,Chinese;
    internal LogReadingPosition Reading=new LogReadingPosition();internal bool ShowRaw;
    internal static string BuildVersion{get{return System.Diagnostics.FileVersionInfo.GetVersionInfo(typeof(OperationRecord).Assembly.Location).FileVersion;}}
    internal string Label{get{return DateTime.Parse(started).ToLocalTime().ToString("MM-dd HH:mm:ss")+" · "+title+" · "+StateLabel;}}
    internal string StateLabel{get{return state=="running"?"执行中":state=="complete"?"已完成":state=="partial"?"部分完成":state=="failed"?"未完成":state=="cancelled"?"已取消":"历史记录";}}
    internal void Save(){Directory.CreateDirectory(Path.GetDirectoryName(rawPath));File.WriteAllText(Path.ChangeExtension(rawPath,"operation.json"),Core.Json.Serialize(this),new UTF8Encoding(false));}
    internal static OperationRecord Create(string id,string title,string path){return new OperationRecord{id=id,title=title,rawPath=path,version=BuildVersion,started=DateTime.Now.ToString("o"),state="running",summary=""};}
    internal static List<OperationRecord> History(string directory,Dictionary<string,OperationRecord> known=null){
        var records=known??new Dictionary<string,OperationRecord>();
        if(Directory.Exists(directory)){
            foreach(var path in Directory.EnumerateFiles(directory,"*.log")){
                if(path.EndsWith(".zh-CN.log",StringComparison.OrdinalIgnoreCase)||records.ContainsKey(path))continue;
                OperationRecord record=null;
                var meta=Path.ChangeExtension(path,"operation.json");
                if(File.Exists(meta)){
                    try{record=Core.Json.Deserialize<OperationRecord>(File.ReadAllText(meta));}
                    catch(ArgumentException){record=null;}
                    catch(InvalidOperationException){record=null;}
                }
                if(record==null)record=new OperationRecord{id=Path.GetFileNameWithoutExtension(path),
                    title="历史日志 · "+Path.GetFileName(path),state="history",version="未记录"};
                record.rawPath=path;
                DateTime time;
                if(!DateTime.TryParse(record.started,out time))record.started=File.GetLastWriteTime(path).ToString("o");
                if(record.state=="running")record.state="history";
                records.Add(path,record);
            }
        }
        return records.Values.OrderByDescending(x=>DateTime.Parse(x.started)).ToList();
    }
    internal void LoadText(){
        if(Raw==null)Raw=Read(rawPath);
        if(Chinese!=null)return;
        var translated=DesktopLocalization.ChineseLogPath(rawPath);
        Chinese=File.Exists(translated)?Read(translated):DesktopLocalization.TranslateText(Raw);
        if(steps==null||String.IsNullOrEmpty(summary)||!summary.Contains(DesktopLocalization.UnknownFailure))return;
        // Only correct the displayed copy when both saved records confirm success.
        var affected=steps.OfType<Dictionary<string,object>>().Where(x=>Core.Value(x,"state","")=="complete"&&Core.Value(x,"detail","")==DesktopLocalization.UnknownFailure).ToList();
        if(affected.Count==0)return;
        const string marker="@@INIT_RESULT@@";
        foreach(var line in Raw.Split('\n').Where(x=>x.StartsWith(marker,StringComparison.Ordinal))){
            Dictionary<string,object> report;
            try{report=Core.ReadJson(line.Substring(marker.Length));}
            catch(ArgumentException){continue;}
            catch(InvalidOperationException){continue;}
            if(report==null)continue;
            foreach(var step in InitializationProgress.ResultSteps(report)){
                if(Core.Value(step,"state","")!="complete")continue;
                var id=Core.Value(step,"stageId","");
                var saved=affected.FirstOrDefault(x=>id.Length>0&&Core.Value(x,"id","")==id);
                var name=Core.Value(step,"name","");
                var detail=DesktopLocalization.TranslateText(Core.Value(step,"message",""));
                if(saved==null||name.Length==0||String.IsNullOrWhiteSpace(detail)||detail==DesktopLocalization.UnknownFailure)continue;
                var old=name+"："+DesktopLocalization.UnknownFailure;
                summary=summary.Replace(old,name+"："+detail);
                Chinese=Chinese.Replace(old,name+"："+detail);
                saved["detail"]=detail;
            }
        }
    }
    static string Read(string path){if(!File.Exists(path))return "尚无日志";using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))using(var reader=new StreamReader(stream,Encoding.UTF8))return reader.ReadToEnd();}
    public override string ToString(){return Label;}
}
}
