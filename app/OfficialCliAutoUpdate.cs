using System;
using System.IO;
using System.Linq;
using CodexKit.Native;

namespace CodexKit {
internal sealed class OfficialCliAutoUpdate {
    internal const string Option="officialCliAutoUpdate";
    internal const string Operation="official-cli-auto-update";
    internal const string Label="官方独立 CLI 自动更新";
    internal const string Argument="--official-cli-auto-update";
    readonly string folder,executable,disabledMarker,sid,taskName;

    internal OfficialCliAutoUpdate(string root,string sid){
        this.sid=sid;
        folder=Path.Combine(root,"OfficialCliAutoUpdate");
        executable=Path.Combine(folder,"CodexInitKit.OfficialCliUpdate.exe");
        disabledMarker=Path.Combine(folder,"disabled");
        taskName="CodexInitKitOfficialCliUpdate-"+sid;
    }

    internal bool Enabled {get{return File.Exists(executable)&&NativeTaskRegistration.TaskEnabled(taskName)==true;}}
    internal bool ReadPreference(out bool enabled){
        var task=NativeTaskRegistration.TaskEnabled(taskName);
        enabled=task==true&&File.Exists(executable);
        return task??!File.Exists(disabledMarker);
    }

    internal bool Apply(bool enable,string source){
        var taskEnabled=NativeTaskRegistration.TaskEnabled(taskName);
        if(!enable){
            if(taskEnabled==true&&NativeTaskRegistration.TaskEnabled(taskName,false)!=false)
                throw new IOException("自动更新任务未停用。");
            bool saved=File.Exists(disabledMarker);
            if(!saved)NativeData.Write(disabledMarker,"disabled");
            return taskEnabled==true||!saved;
        }
        Directory.CreateDirectory(folder);
        NativeData.NoLinks(folder);
        var bytes=File.ReadAllBytes(source);
        bool replaced=!File.Exists(executable)||!File.ReadAllBytes(executable).SequenceEqual(bytes);
        if(replaced)NativeData.WriteBytes(executable,bytes);
        if(taskEnabled!=true||replaced){
            NativeTaskRegistration.RegisterDefinition(taskName,TaskXml(executable,sid),sid);
            if(!Enabled)throw new IOException("自动更新任务未启用。");
        }
        if(File.Exists(disabledMarker))File.Delete(disabledMarker);
        return taskEnabled!=true||replaced;
    }

    internal static string TaskXml(string executable,string sid){
        return "<?xml version=\"1.0\" encoding=\"UTF-16\"?>"
            +"<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">"
            +"<Triggers><LogonTrigger><Repetition><Interval>PT4H</Interval></Repetition><UserId>"+sid+"</UserId><Delay>PT1M</Delay></LogonTrigger></Triggers>"
            +"<Principals><Principal id=\"Author\"><UserId>"+sid+"</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>"
            +"<Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>"
            +"<StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><Hidden>true</Hidden><ExecutionTimeLimit>PT1H</ExecutionTimeLimit></Settings>"
            +"<Actions Context=\"Author\"><Exec><Command>"+System.Security.SecurityElement.Escape(executable)+"</Command><Arguments>"+Argument+"</Arguments></Exec></Actions></Task>";
    }
}
}
