using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace CodexKit {
// Only local input defaults are needed to build the form. Windows checks can finish later.
internal sealed class StartupSettings {
    internal ModelCatalog Catalog;
    internal CurrentModelSettings Models;
    internal SavedProxyAddress Proxy;
    internal string[] Drives;
    internal string Drive,ModelError="",ProxyError="";
    internal Dictionary<string,object> Saved;
    internal Task<Dictionary<string,object>> EnvironmentCheck;
    internal readonly List<string> Messages=new List<string>();
    internal readonly DateTime Started=DateTime.Now;

    internal static StartupSettings Load(){
        var item=new StartupSettings();
        var home=CurrentModelSettings.CodexHome();
        string config=null;
        try{config=CurrentModelSettings.ReadOptional(Path.Combine(home,"config.toml"));}
        catch(Exception ex){item.ModelError=ex.Message;}
        string proxy;
        try{
            item.Proxy=ProxyPortSettings.LoadAddress(home);
            proxy=NativeDesktopState.ProxyText(item.Proxy);
        }catch(Exception ex){
            item.ProxyError=DesktopLocalization.ExceptionText(ex);
            proxy="读取未完成："+item.ProxyError;
        }
        try{
            if(config!=null)item.Saved=ManagedToml.Overview(config,proxy);
            item.EnvironmentCheck=Task.Run(()=>NativeDesktopWorker.ReadStatus(false,item.Messages.Add,item.Saved));
        }catch(ArgumentException ex){
            item.ModelError=ex.Message;
            item.EnvironmentCheck=Task.FromException<Dictionary<string,object>>(ex);
        }
        item.Drives=MainWindow.WorkDrives();
        item.Drive=MainWindow.WorkspaceDrive(config,item.Drives);
        item.Catalog=ModelCatalog.Load(home);
        if(config!=null){
            try{item.Models=CurrentModelSettings.Load(home,config);}
            catch(Exception ex){item.ModelError=ex.Message;}
        }
        return item;
    }
}
}
