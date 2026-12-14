using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using CodexKit.Native;

namespace CodexKit {
internal static class ModelListClient {
    internal static string Executable(Dictionary<string,object> status,bool standalone){
        if(!standalone){
            var install=Core.Value(status,"desktopInstallLocation","");
            return String.IsNullOrEmpty(install)||Core.Value(status,"desktopHealthy","")=="False"?null:Path.Combine(install,"app","resources","codex.exe");
        }
        var root=Path.Combine(CurrentModelSettings.CodexHome(),"packages","standalone");
        var saved=Core.Value(status,"currentCliPath","");
        if(Core.Value(status,"runtimeMode","")=="OfficialStandalone"&&saved.Length>0&&NativeData.Inside(saved,root))return saved;
        return Path.Combine(root,"current","bin","codex.exe");
    }

    internal static ModelCatalog Load(Dictionary<string,object> status,bool standalone,CancellationToken cancel){
        var reason="本机 CLI 暂不可用";
        foreach(var useStandalone in new[]{standalone,!standalone}){
            if(cancel.IsCancellationRequested)break;
            try{
                var exe=Executable(status,useStandalone);
                if(!File.Exists(exe))continue;
                var catalog=Query(exe,cancel);
                catalog.Source=(useStandalone?"官方独立 CLI":"桌面版原生 CLI")+" · "+catalog.Source;
                return catalog;
            }catch(Exception){
                // Store installations can restrict direct execution of their bundled CLI.
                reason="未能从 CLI 读取模型";
            }
        }
        var fallback=ModelCatalog.Load(CurrentModelSettings.CodexHome());
        fallback.Source=(cancel.IsCancellationRequested?"模型查询超时":reason)+" · "+fallback.Source;
        return fallback;
    }

    internal static ModelCatalog Query(string exe,CancellationToken cancel){
        NativeOfficialSignature.Verify(exe);
        var start=new ProcessStartInfo(exe,"app-server --listen stdio://"){
            WorkingDirectory=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
            StandardOutputEncoding=Encoding.UTF8
        };
        using(var job=new NativeChildJob())
        using(var process=new Process{StartInfo=start}){
            cancel.ThrowIfCancellationRequested();
            process.Start();
            try{job.Assign(process);}
            catch{if(!process.HasExited)process.Kill();throw;}
            using(cancel.Register(job.Dispose)){
                process.BeginErrorReadLine();
                var catalog=Read(process.StandardOutput,process.StandardInput);
                process.StandardInput.Close();
                process.WaitForExit(500);
                cancel.ThrowIfCancellationRequested();
                return catalog;
            }
        }
    }

    internal static ModelCatalog Read(TextReader input,TextWriter output){
        var json=new JavaScriptSerializer{MaxJsonLength=4*1024*1024};
        Action<object> send=message=>{output.WriteLine(json.Serialize(message));output.Flush();};
        Func<int,Dictionary<string,object>> receive=id=>{
            string line;
            while((line=input.ReadLine())!=null){
                var reply=json.DeserializeObject(line) as Dictionary<string,object>;
                if(reply==null||reply.ContainsKey("method")||Core.Value(reply,"id","")!=id.ToString())continue;
                object result;
                if(!reply.ContainsKey("error")&&reply.TryGetValue("result",out result)&&result is Dictionary<string,object>)
                    return (Dictionary<string,object>)result;
                throw new InvalidDataException("Codex 未能提供模型列表。");
            }
            throw new EndOfStreamException("Codex 已结束模型查询。");
        };
        send(new{id=1,method="initialize",@params=new{clientInfo=new{name="codex_init_kit",title="Codex Init Kit",version=Core.Version}}});
        receive(1);
        send(new{method="initialized",@params=new{}});
        var models=new List<Dictionary<string,object>>();
        var cursors=new HashSet<string>(StringComparer.Ordinal);
        string cursor=null;
        for(int id=2;;id++){
            send(new{id=id,method="model/list",@params=new{limit=100,includeHidden=true,cursor=cursor}});
            var result=receive(id);
            object data;
            if(!result.TryGetValue("data",out data)||!(data is object[]))throw new InvalidDataException("模型列表格式无法识别。");
            models.AddRange(((object[])data).OfType<Dictionary<string,object>>());
            cursor=Core.Value(result,"nextCursor","");
            if(cursor.Length==0)break;
            if(!cursors.Add(cursor))throw new InvalidDataException("模型列表分页重复。");
        }
        return ModelCatalog.FromRows(models,true,null);
    }
}
}
