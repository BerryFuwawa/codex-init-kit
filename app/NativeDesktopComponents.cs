using File=CodexKit.Native.NativeFile;
using Directory=CodexKit.Native.NativeDirectory;
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;
using CodexKit.Native;

namespace CodexKit {
internal static class NativePackageHealth {
    internal const string UpgradeTitle="Codex 正在升级";
    internal const string UnavailableTitle="桌面组件暂不可用";
    internal const string UpdateHint="请先查看 Codex 客户端左下角。若有下载箭头，请保存工作，点击箭头并按提示关闭或重启客户端。更新完成后，回到初始化结果页重试。";
    internal const string UpgradeInstructions=UpdateHint+"\n\n如果重启后仍反复出现下载箭头，可选择「"+OfficialDesktopInstaller.UpdateAction+"」，再在安装器里点「更新」。";
    static object ReadStatus(OfficialDesktop app){
        var managerType=Type.GetType("Windows.Management.Deployment.PackageManager, Windows.Management.Deployment, ContentType=WindowsRuntime",true);
        var manager=Activator.CreateInstance(managerType);
        var package=managerType.GetMethod("FindPackageForUser",new[]{typeof(string),typeof(string)}).Invoke(manager,new object[]{WindowsIdentity.GetCurrent().User.Value,app.FullName});
        if(package==null)throw new IOException("当前用户的官方桌面包已不可用。");
        if(Convert.ToString(package.GetType().GetProperty("SignatureKind").GetValue(package,null))!="Store")
            throw new IOException("桌面应用不是支持的 Microsoft Store 官方渠道，未切换安装通道。");
        return package.GetType().GetProperty("Status").GetValue(package,null);
    }
    static bool IsHealthy(object status){return (bool)status.GetType().GetMethod("VerifyIsOK").Invoke(status,null);}
    static bool Flag(object status,string name){return (bool)status.GetType().GetProperty(name).GetValue(status,null);}
    internal static void Verify(OfficialDesktop app){
        try{if(!IsHealthy(ReadStatus(app)))throw new IOException("桌面包正在更新、等待修复或尚不可用，依赖修复已暂停。");}
        catch(System.Reflection.TargetInvocationException ex){throw new IOException("无法确认桌面包已完成更新："+ex.GetBaseException().Message,ex);}
    }
    internal static bool UpdatePending(OfficialDesktop app){
        if(app==null)return false;
        try{
            var status=ReadStatus(app);
            if(IsHealthy(status))return false;
            if(new[]{"Modified","Tampered","NeedsRemediation","LicenseIssue","Disabled","DependencyIssue","DataOffline","PackageOffline"}.Any(name=>Flag(status,name)))return false;
            if(Flag(status,"DeploymentInProgress")||Flag(status,"Servicing"))return true;
            return NativeStoreUpdate.IsPending(new Version(app.Version));
        }catch(IOException){return false;}
        catch(System.Reflection.TargetInvocationException){return false;}
    }
}
internal static class NativeOfficialSignature {
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]struct TrustFile {public uint Size;[MarshalAs(UnmanagedType.LPWStr)]public string Path;public IntPtr Handle,Subject;}
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]struct TrustData {public uint Size;public IntPtr Policy,Sip;public uint UI,Revocation,Choice;public IntPtr File;public uint Action;public IntPtr State;public IntPtr Url;public uint Flags,Context;}
    [DllImport("wintrust.dll",ExactSpelling=true)]static extern int WinVerifyTrust(IntPtr window,[In]ref Guid action,ref TrustData data);
    [StructLayout(LayoutKind.Sequential)]struct ProviderSigner {public uint Size,TimeLow,TimeHigh,Count;public IntPtr Chain;}
    [StructLayout(LayoutKind.Sequential)]struct ProviderCertificate {public uint Size;public IntPtr Certificate;}
    [DllImport("wintrust.dll",ExactSpelling=true)]static extern IntPtr WTHelperProvDataFromStateData(IntPtr state);
    [DllImport("wintrust.dll",ExactSpelling=true)]static extern IntPtr WTHelperGetProvSignerFromChain(IntPtr provider,uint index,[MarshalAs(UnmanagedType.Bool)]bool counter,uint counterIndex);
    internal static void Verify(string path){VerifyPublisher(path,cert=>Regex.IsMatch(cert.Subject,@"\bOpenAI\b"),"OpenAI");}
    internal static void VerifyMicrosoftInstaller(string path){VerifyPublisher(path,cert=>cert.GetNameInfo(X509NameType.SimpleName,false)=="Microsoft Corporation","Microsoft Corporation");}
    static void VerifyPublisher(string path,Func<X509Certificate2,bool> matches,string publisher){
        var file=new TrustFile{Size=(uint)Marshal.SizeOf(typeof(TrustFile)),Path=NativePath.Io(path)};var pointer=Marshal.AllocHGlobal(Marshal.SizeOf(file));Marshal.StructureToPtr(file,pointer,false);var action=new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");var data=new TrustData{Size=(uint)Marshal.SizeOf(typeof(TrustData)),UI=2,Revocation=0,Choice=1,File=pointer,Flags=0x1000,Action=1};
        try{int result=WinVerifyTrust(new IntPtr(-1),ref action,ref data);if(result!=0)throw new InvalidDataException("官方组件签名检查失败（0x"+unchecked((uint)result).ToString("X8")+"）："+path);var provider=WTHelperProvDataFromStateData(data.State);if(provider==IntPtr.Zero)throw new InvalidDataException("无法读取已验证的组件证书链。");var signerPointer=WTHelperGetProvSignerFromChain(provider,0,false,0);if(signerPointer==IntPtr.Zero)throw new InvalidDataException("无法读取已验证的组件签名者。");var signer=(ProviderSigner)Marshal.PtrToStructure(signerPointer,typeof(ProviderSigner));if(signer.Count==0||signer.Chain==IntPtr.Zero)throw new InvalidDataException("组件签名证书链为空。");var certificate=(ProviderCertificate)Marshal.PtrToStructure(signer.Chain,typeof(ProviderCertificate));using(var cert=new X509Certificate2(certificate.Certificate))if(!matches(cert))throw new InvalidDataException("签名发布者不是 "+publisher+"："+path);}finally{data.Action=2;WinVerifyTrust(new IntPtr(-1),ref action,ref data);Marshal.DestroyStructure(pointer,typeof(TrustFile));Marshal.FreeHGlobal(pointer);}
    }
}
internal static class NativeJunction {
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern SafeFileHandle CreateFile(string name,uint access,uint share,IntPtr security,uint disposition,uint flags,IntPtr template);
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool DeviceIoControl(SafeFileHandle file,uint code,byte[] input,int length,IntPtr output,int outLength,out int bytes,IntPtr overlapped);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern uint GetFinalPathNameByHandle(SafeFileHandle file,StringBuilder path,uint size,uint flags);
    internal static string Resolve(string path){using(var handle=CreateFile(NativePath.Io(path),0,7,IntPtr.Zero,3,0x02000000,IntPtr.Zero)){if(handle.IsInvalid)throw new Win32Exception(Marshal.GetLastWin32Error());var b=new StringBuilder(32768);uint size=GetFinalPathNameByHandle(handle,b,(uint)b.Capacity,0);if(size==0||size>=b.Capacity)throw new Win32Exception(Marshal.GetLastWin32Error());var s=b.ToString();return s.StartsWith(@"\\?\UNC\")?@"\\"+s.Substring(8):s.StartsWith(@"\\?\")?s.Substring(4):s;}}
    internal static void Create(string link,string target){
        target=Path.GetFullPath(target).TrimEnd('\\');var substitute=Encoding.Unicode.GetBytes(@"\??\"+target);var display=Encoding.Unicode.GetBytes(target);var data=new byte[16+substitute.Length+2+display.Length+2];Action<int,ushort> word=(offset,value)=>Buffer.BlockCopy(BitConverter.GetBytes(value),0,data,offset,2);Buffer.BlockCopy(BitConverter.GetBytes(0xA0000003u),0,data,0,4);word(4,(ushort)(data.Length-8));word(8,0);word(10,(ushort)substitute.Length);word(12,(ushort)(substitute.Length+2));word(14,(ushort)display.Length);Buffer.BlockCopy(substitute,0,data,16,substitute.Length);Buffer.BlockCopy(display,0,data,18+substitute.Length,display.Length);Directory.CreateDirectory(link);
        try{using(var handle=CreateFile(NativePath.Io(link),0x40000000,0,IntPtr.Zero,3,0x02200000,IntPtr.Zero)){if(handle.IsInvalid)throw new Win32Exception(Marshal.GetLastWin32Error());int bytes;if(!DeviceIoControl(handle,0x900A4,data,data.Length,IntPtr.Zero,0,out bytes,IntPtr.Zero))throw new Win32Exception(Marshal.GetLastWin32Error());}}catch{Directory.Delete(link,false);throw;}
    }
}
internal sealed class NativeDesktopComponents:IDesktopInitializationSteps {
    readonly List<ConfigurationEffect> changes=new List<ConfigurationEffect>();
    public IEnumerable<ConfigurationEffect> Changes{get{return changes;}}
    readonly NativePaths paths;readonly NativeServices services;readonly Dictionary<string,object> settings;readonly int port;readonly Action<string> log;
    internal Action<string> Signature=NativeOfficialSignature.Verify;
    internal Action<string,string> RegisterGuard=NativeTaskRegistration.Register;
    internal Func<string> QueryGuard=NativeTaskRegistration.Query;
    internal Action<string> ElevateGuard=NativeTaskRegistration.Elevate;
    internal Func<bool> IsAdministrator=()=>Core.Admin;
    internal Action<OfficialDesktop> Health=NativePackageHealth.Verify;
    Dictionary<string,object> priorMode=new Dictionary<string,object>();
    public void CaptureSelection(){priorMode.Clear();var state=State();foreach(var key in new[]{"ActiveMode","ActiveCliPath","LastModeReason"})if(state.ContainsKey(key))priorMode[key]=state[key];}
    public void RestoreSelection(){changes.RemoveAll(x=>x.id=="cli");if(!File.Exists(StateFile))return;var state=State();foreach(var key in new[]{"ActiveMode","ActiveCliPath","LastModeReason"}){if(priorMode.ContainsKey(key))state[key]=priorMode[key];else state.Remove(key);}NativeData.Write(StateFile,NativeData.Json.Serialize(state));}
    bool safe=true;
    public bool DesktopSafe { get { return CheckDesktop(()=>services.Desktop.Discover()); } }
    internal bool CheckDesktop(Func<OfficialDesktop> discover){
        if(!safe)return false;
        try{Health(discover());return true;}
        catch(Exception ex){safe=false;log("桌面组件状态未就绪："+ex.Message);return false;}
    }
    internal string Standalone{get{return Path.Combine(paths.Home,"packages","standalone");}}
    internal string Current{get{return Path.Combine(Standalone,"current");}}
    internal string GuardRoot{get{return Path.Combine(paths.Documents,"Codex启动保护管理器");}}
    internal string StateFile{get{return Path.Combine(GuardRoot,"State","guard-state.json");}}
    internal NativeDesktopComponents(NativePaths p,NativeServices s,Dictionary<string,object> options,int proxyPort,Action<string> emit){paths=p;services=s;settings=options;port=proxyPort;log=emit;}
    string Persisted(string name){var user=services.Registry.Get(name);return user.Exists&&!String.IsNullOrWhiteSpace(Convert.ToString(user.Value))?Convert.ToString(user.Value):Convert.ToString(services.Registry.GetMachine(name).Value);}
    public string DetectCli(){return DetectCli(()=>services.Desktop.Discover());}
    internal string DetectCli(Func<OfficialDesktop> discover){
        if(!String.IsNullOrWhiteSpace(Persisted("CODEX_CODE_MODE_HOST_PATH")))return "unknown";
        var cli=Persisted("CODEX_CLI_PATH");
        if(String.IsNullOrWhiteSpace(cli))return "desktop-native";
        if(!File.Exists(cli))return "unknown";
        var app=discover();
        if(app==null)return "unknown";
        if(NativeData.Inside(cli,app.Install))return "desktop-native";
        if(!NativeData.Inside(cli,Standalone))return "unknown";
        var relative=Path.GetFullPath(cli).Substring(Path.GetFullPath(Standalone).TrimEnd('\\').Length+1);
        return Regex.IsMatch(relative,@"^(?:current|releases\\[^\\]+)\\bin\\codex\.exe$",RegexOptions.IgnoreCase)?"official-standalone":"unknown";
    }
    void Stopped(){if(services.Processes.List(paths,services.Desktop.Discover()).Count>0)throw new InvalidOperationException("应用仍在运行或已重新启动，请保存工作并退出后重试。");}
    internal string NativeCli(OfficialDesktop app){Health(app);var root=Path.Combine(app.Install,"app","resources");foreach(var name in new[]{"codex.exe","codex-code-mode-host.exe","codex-command-runner.exe","codex-windows-sandbox-setup.exe"}){var path=Path.Combine(root,name);if(!File.Exists(path))throw new FileNotFoundException("桌面原生 CLI 组件缺失。",path);Signature(path);}return Path.Combine(root,"codex.exe");}
    NativeCommandResult Command(string file,string[] args,int timeout){var result=services.Commands.Run(file,args,null,timeout);if(!String.IsNullOrWhiteSpace(result.Output))log(result.Output.Trim());if(!String.IsNullOrWhiteSpace(result.Error))log(result.Error.Trim());return result;}
    internal const string DesktopVersionManifest="https://persistent.oaistatic.com/codex-app-prod/windows-store-update.json";
    public bool DesktopInstallerUpdateAvailable(OfficialDesktop desktop){
        Version published;
        try{published=ReadPublishedDesktopVersion(services.Downloads);}
        catch(IOException ex){
            log("OpenAI 版本清单暂不可用，尝试微软商店查询："+ex.Message);
            return DesktopUpdateAvailable();
        }
        log("OpenAI 公布的 Windows 桌面版本："+published+"；本机版本："+desktop.Version+"。");
        return published>new Version(desktop.Version);
    }
    internal static Version ReadPublishedDesktopVersion(INativeDownloads downloads){
        Version published=null;
        downloads.Text(DesktopVersionManifest,body=>TryDesktopVersion(body,out published));
        return published;
    }
    static bool TryDesktopVersion(string body,out Version version){
        version=null;
        Dictionary<string,object> manifest;
        try{manifest=Core.ReadJson(body);}
        catch(ArgumentException){return false;}
        catch(InvalidOperationException){return false;}
        return Core.Value(manifest,"schemaVersion","")=="1"&&Core.Value(manifest,"storeProductId","")=="9PLM9XGG6VKS"
            &&Core.Value(manifest,"packageIdentity","")=="OpenAI.Codex"
            &&Version.TryParse(Core.Value(manifest,"buildVersion",""),out version)&&version.Revision>=0;
    }
    public bool DesktopUpdateAvailable(){var winget=FindExecutable("winget.exe");if(winget==null)throw new FileNotFoundException("找不到 winget，可在 CLI 管理中使用官网安装器。");var available=Command(winget,new[]{"upgrade","--source","msstore","--accept-source-agreements","--disable-interactivity"},60000);var status=(available.Output??"")+"\n"+(available.Error??"");if(available.TimedOut||available.ExitCode!=0&&unchecked((uint)available.ExitCode)!=0x8a15002b||Regex.IsMatch(status,"找不到与输入条件匹配的已安装程序包|No installed package found matching input criteria",RegexOptions.IgnoreCase))throw new IOException("微软商店未能确认桌面版更新，可在 CLI 管理中使用官网安装器。退出码："+available.ExitCode);return Regex.IsMatch(available.Output??"",@"(?<![A-Za-z0-9])9PLM9XGG6VKS(?![A-Za-z0-9])");}
    internal bool OfficialUpdateRequired(bool onlyIfMissing){string installed=null;try{installed=Package(Current);}catch(IOException){}if(onlyIfMissing&&installed!=null)return false;string data;try{data=services.Downloads.Text("https://releases.openai.com/codex/channels/latest",ValidRelease);}catch{data=services.Downloads.Text("https://api.github.com/repos/openai/codex/releases/latest",ValidRelease);}var release=Core.ReadJson(data);return installed==null||CompareCliVersions(installed,Core.Value(release,"tag_name","").Replace("rust-v",""))<0;}
    public void DesktopUpdate(){
        var before=services.Desktop.Discover();var winget=FindExecutable("winget.exe");
        try{
            NativeCli(before);if(winget==null)throw new FileNotFoundException("找不到 winget，请在微软商店或 Codex 内手动更新。");if(!DesktopUpdateAvailable()){log("当前软件源没有本应用的可用更新，跳过升级，保留版本："+before.Version);return;}Stopped();var result=Command(winget,new[]{"upgrade","--id","9PLM9XGG6VKS","--exact","--source","msstore","--silent","--accept-source-agreements","--accept-package-agreements","--disable-interactivity"},1200000);uint code=unchecked((uint)result.ExitCode);
            if(result.TimedOut||code==3010||code==1641||code==0x8a150109){safe=false;throw new IOException(result.TimedOut?"桌面更新超时，商店可能仍在处理，请稍后重新检查。":"桌面更新等待重启或尚未完成，依赖修复已暂停。");}
            var after=services.Desktop.Discover();if(after.Version!=before.Version)ConfigurationEffect.Record(changes,"desktop","桌面包版本："+before.Version+" → "+after.Version);var cli=NativeCli(after);
            if(result.ExitCode!=0&&code!=0x8a15002b)throw new IOException(code==0x80072efd?"无法连接微软商店更新服务（0x80072EFD / -2147012867）。":"桌面版更新失败，退出码："+result.ExitCode+"（0x"+code.ToString("X8")+"）。");
            if(code==0&&new Version(after.Version)<=new Version(before.Version)){safe=false;throw new IOException("商店命令已结束，但尚未确认安装版本变更，请重新检查。");}
            try{var probe=Command(cli,new[]{"--version"},30000);if(probe.TimedOut||probe.ExitCode!=0||!Regex.IsMatch(probe.Output??"",@"codex.*\d+\.\d+"))throw new IOException("内置 CLI 版本运行验证未通过。");}catch(Win32Exception ex){if(ex.NativeErrorCode!=5)throw;log("内置 CLI 版本运行验证受权限限制（Windows 错误码 5：访问被拒绝）。官方组件签名检查通过，保留更新结果并继续；版本运行验证未完成。");}
            log(code==0x8a15002b?"当前软件源没有更新，桌面版保持现有版本："+after.Version:"桌面版已更新："+before.Version+" → "+after.Version);
        }catch(Exception){try{NativeCli(services.Desktop.Discover());}catch{safe=false;}log("提示：自动更新可能因网络或商店服务暂时不可用而失败，这种情况无需担心；你可以自行在微软商店或 Codex 内手动更新。本次自动更新未完成，请同时留意组件检查和重启提示。");throw;}
    }
    internal string FindExecutable(string name){foreach(var dir in (paths.SearchPath??"").Split(';')){if(String.IsNullOrWhiteSpace(dir))continue;var candidate=Path.Combine(dir.Trim('"'),name);if(File.Exists(candidate))return candidate;}var system=Path.Combine(Environment.SystemDirectory,name);return File.Exists(system)?system:null;}
    const int CliProbeTimeout=30000;
    const int NewCliProbeTimeout=120000;

    // 只在本次任务的启动保护和 CLI 选择阶段复用已核验的当前入口。
    Tuple<string,long,DateTime,DateTime>[] verifiedCurrentFiles;
    string verifiedCurrentVersion;

    static Tuple<string,long,DateTime,DateTime> ComponentInfo(string path){
        var file=new FileInfo(NativePath.Io(path));
        if(!file.Exists)throw new FileNotFoundException("官方独立 CLI 组件缺失。",path);
        return Tuple.Create(file.FullName,file.Length,file.CreationTimeUtc,file.LastWriteTimeUtc);
    }

    internal string Package(string root,bool firstLaunch=false,bool reuseCurrent=false){
        var manifestPath=Path.Combine(root,"codex-package.json");
        var rgPath=Path.Combine(root,"codex-path","rg.exe");
        if(!File.Exists(manifestPath)||!File.Exists(rgPath))throw new FileNotFoundException("官方独立 CLI 组件缺失。");
        var manifest=NativeData.Json.Deserialize<Dictionary<string,object>>(NativeData.Read(manifestPath));
        if(manifest==null)throw new InvalidDataException("独立 CLI 清单无法读取。");
        var executables=new List<string>{@"bin\codex.exe",@"bin\codex-code-mode-host.exe",
            @"codex-resources\codex-command-runner.exe",@"codex-resources\codex-windows-sandbox-setup.exe"};
        if(manifest.ContainsKey("execServer"))executables.Add(@"bin\codex-exec-server.exe");
        var current=String.Equals(root,Current,StringComparison.OrdinalIgnoreCase);
        var target=current?NativeJunction.Resolve(root):root;
        var files=executables.Concat(new[]{"codex-package.json",@"codex-path\rg.exe"})
            .Select(name=>ComponentInfo(Path.Combine(target,name))).ToArray();
        if(current){
            if(reuseCurrent&&verifiedCurrentFiles!=null&&verifiedCurrentFiles.SequenceEqual(files))return verifiedCurrentVersion;
            verifiedCurrentFiles=null;
        }
        try{
            Parallel.ForEach(executables,new ParallelOptions{MaxDegreeOfParallelism=2},
                relative=>Signature(Path.Combine(root,relative)));
        }catch(AggregateException ex){
            var errors=ex.Flatten().InnerExceptions;
            if(errors.Count==1)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(errors[0]).Throw();
            throw new InvalidDataException(String.Join("；",errors.Select(e=>e.Message)),ex);
        }
        var version=ProbeOfficialCli(Path.Combine(root,"bin","codex.exe"),firstLaunch);
        if(current){
            verifiedCurrentVersion=version;
            verifiedCurrentFiles=files;
        }
        return version;
    }

    string ProbeOfficialCli(string executable,bool firstLaunch){
        var timer=Stopwatch.StartNew();
        if(firstLaunch)log("正在验证新版官方独立 CLI，首次启动可能需要一些时间。");
        var result=Command(executable,new[]{"--version"},firstLaunch?NewCliProbeTimeout:CliProbeTimeout);
        if(firstLaunch&&result.TimedOut){
            log("新版官方独立 CLI 首次启动超时，正在用已解压的文件重试一次。");
            result=Command(executable,new[]{"--version"},CliProbeTimeout);
        }
        var duration=timer.Elapsed.TotalSeconds.ToString("0.0")+" 秒";
        if(result.TimedOut)throw new IOException("官方独立 CLI 版本检查超时，已用时 "+duration+"。");
        if(result.ExitCode!=0)throw new IOException("官方独立 CLI 版本检查失败，退出码 "+result.ExitCode+"，用时 "+duration+"。");
        var match=Regex.Match(result.Output??"",@"codex(?:-cli)?\s+(\d+\.\d+\.\d+(?:[-+][A-Za-z0-9.-]+)?)");
        if(!match.Success)throw new IOException("未能读取官方独立 CLI 的版本号，用时 "+duration+"。");
        if(firstLaunch)log("新版官方独立 CLI 启动验证通过，用时 "+duration+"。");
        return match.Groups[1].Value;
    }
    public void OfficialCli(bool onlyIfMissing){
        Directory.CreateDirectory(Standalone);NativeData.NoLinks(Standalone);using(var installLock=new FileStream(NativePath.Io(Path.Combine(Standalone,"install.lock")),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None))OfficialCliLocked(onlyIfMissing);
    }
    public void SetOfficialCliAutoUpdate(bool enabled){
        if(new OfficialCliAutoUpdate(Core.Root,Core.Sid).Apply(enabled,paths.Self))
            ConfigurationEffect.Record(changes,OfficialCliAutoUpdate.Operation,enabled?"已启用":"已停用");
        log("@@CLI_AUTO_UPDATE@@"+(enabled?"1":"0"));
    }
    internal void UpdateOfficialCliInBackground(Func<bool> enabled){
        if(!Directory.Exists(Current)){log("尚未安装本工具管理的官方独立 CLI，已跳过。");return;}
        Func<bool> canReplace=()=>{
            if(!enabled()){log("自动更新已停用，已跳过。");return false;}
            OfficialDesktop app=null;
            try{app=services.Desktop.Discover();}catch(FileNotFoundException){}
            if(services.Processes.RuntimeUsers(paths,app).Count==0)return true;
            log("Codex 正在运行，稍后再检查更新。");
            return false;
        };
        if(!canReplace())return;
        NativeData.NoLinks(Standalone);
        using(var installLock=new FileStream(NativePath.Io(Path.Combine(Standalone,"install.lock")),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None))
            OfficialCliLocked(false,canReplace);
    }
    void OfficialCliLocked(bool onlyIfMissing,Func<bool> canReplace=null){
        string installedVersion=null;
        try{installedVersion=Package(Current,reuseCurrent:onlyIfMissing);}
        catch(Exception ex){log("本地独立 CLI 缺失或未通过完整性检查，需要准备："+ex.Message);}
        if(onlyIfMissing&&installedVersion!=null){log("官方独立 CLI 已就绪："+installedVersion+"；无需重复准备。");return;}
        string metadata;bool firstParty=true;try{metadata=services.Downloads.Text("https://releases.openai.com/codex/channels/latest",ValidRelease);}catch(Exception ex){log("OpenAI 官方下载源暂不可用，尝试官方 GitHub 发布："+ex.Message);firstParty=false;metadata=services.Downloads.Text("https://api.github.com/repos/openai/codex/releases/latest",ValidRelease);}
        var release=NativeData.Json.Deserialize<Dictionary<string,object>>(metadata);string version=Core.Value(release,"tag_name","").Replace("rust-v","");if(installedVersion!=null){int comparison=CompareCliVersions(installedVersion,version);if(comparison==0){log("官方独立 CLI 已是最新："+installedVersion+"；已核对官方发布，无需下载或替换。");return;}if(comparison>0){log("本地独立 CLI "+installedVersion+" 高于当前发布渠道 "+version+"，保留本地版本，不降级。");return;}log("发现官方独立 CLI 更新："+installedVersion+" → "+version+"。");}var assets=((IEnumerable)release["assets"]).Cast<Dictionary<string,object>>().ToArray();const string asset="codex-package-x86_64-pc-windows-msvc.tar.gz";var selected=assets.SingleOrDefault(x=>Core.Value(x,"name","")==asset);if(selected==null)throw new InvalidDataException("官方发布未提供支持的 Windows x64 完整包；未安装其他渠道。");string digest=Core.Value(selected,"digest","");if(!Regex.IsMatch(digest,@"^sha256:[a-fA-F0-9]{64}$"))throw new InvalidDataException("官方发布缺少软件包 SHA-256，已停止下载。");digest=digest.Substring(7).ToLowerInvariant();string github="https://github.com/openai/codex/releases/download/rust-v"+version+"/"+asset;string url=firstParty?"https://releases.openai.com/codex/releases/"+version+"/"+asset:github;
        if(canReplace==null)Stopped();else if(!canReplace())return;
        Directory.CreateDirectory(Standalone);NativeData.NoLinks(Standalone);var releases=Path.Combine(Standalone,"releases");Directory.CreateDirectory(releases);var staging=Path.Combine(releases,".staging-"+Guid.NewGuid().ToString("N"));var archive=Path.Combine(Standalone,".download-"+Guid.NewGuid().ToString("N")+".tar.gz");var target=Path.Combine(releases,version+"-x86_64-pc-windows-msvc-"+Guid.NewGuid().ToString("N").Substring(0,8));string previous=null;
        try{
            Action<string> validate=p=>{if(NativeCua.Hash(p)!=digest)throw new InvalidDataException("官方独立 CLI 软件包 SHA-256 不符。");};try{services.Downloads.File(url,archive,validate);}catch{if(!firstParty)throw;services.Downloads.File(github,archive,validate);}
            var tar=FindExecutable("tar.exe");if(tar==null)throw new FileNotFoundException("找不到 Windows tar.exe，未解压或切换组件。");var listing=services.Commands.Run(tar,new[]{"-tzf",archive},null,60000);if(listing.TimedOut||listing.ExitCode!=0)throw new IOException("官方软件包目录无法读取。");ValidateArchive(listing.Output);
            Directory.CreateDirectory(staging);
            var extract=Command(tar,new[]{"-xzf",archive,"-C",staging},300000);
            if(extract.TimedOut||extract.ExitCode!=0)throw new IOException("官方独立 CLI 解压未完成。");
            NativeTree.ValidateStructure(staging);
            if(Package(staging,firstLaunch:true)!=version)throw new InvalidDataException("下载版本与实际 CLI 版本不一致。");
            for(int attempt=0;;attempt++){
                if(canReplace==null)Stopped();else if(!canReplace())return;
                try{Directory.Move(staging,target);break;}
                catch(Exception ex){
                    int error=ex.HResult&65535;
                    bool busy=ex is UnauthorizedAccessException || (ex is IOException && (error==5||error==32||error==33));
                    if(!busy||attempt>=6)throw;
                    if(attempt==0)log("新版 CLI 目录暂时无法移动，正在重试。");
                    System.Threading.Thread.Sleep(150<<attempt);
                }
            }
            staging=target;
            if(Directory.Exists(Current)){if((File.GetAttributes(Current)&FileAttributes.ReparsePoint)!=0&&!NativeData.Inside(NativeJunction.Resolve(Current),releases))throw new IOException("当前独立 CLI 链接指向外部目录，未覆盖。");previous=Path.Combine(Standalone,".current-backup-"+Guid.NewGuid().ToString("N"));Directory.Move(Current,previous);}
            // 入口可能已指向新版，只有成功恢复旧入口后才能清理该目录。
            staging=null;
            try{
                NativeJunction.Create(Current,target);
                if(Package(Current)!=version)throw new IOException("切换后的独立 CLI 版本不一致。");
            }catch{
                if(Directory.Exists(Current))Directory.Delete(Current,false);
                if(previous!=null)Directory.Move(previous,Current);
                staging=target;
                throw;
            }
            ConfigurationEffect.Record(changes,"official","独立 CLI 当前入口已更新为 "+version+"；文件与独立版本探针通过，未检查现有实例。");if(previous!=null)log("旧独立 CLI 入口已保留："+previous);log("官方独立 CLI 已准备："+version+"。未安装登录任务或改变 CLI 选择。");
        }finally{
            try{
                if(File.Exists(archive))File.Delete(archive);
                if(staging!=null&&Directory.Exists(staging)&&NativeData.Inside(staging,releases))Directory.Delete(staging,true);
            }catch(IOException ex){log("本次 CLI 更新的临时文件未能清理："+ex.Message);}
             catch(UnauthorizedAccessException ex){log("本次 CLI 更新的临时文件未能清理："+ex.Message);}
        }
    }
    internal static int CompareCliVersions(string first,string second){
        var pattern=@"^(\d+)\.(\d+)\.(\d+)(?:-([^+]+))?(?:\+.*)?$";var a=Regex.Match(first,pattern);var b=Regex.Match(second,pattern);if(!a.Success||!b.Success)throw new InvalidDataException("无法比较官方独立 CLI 的版本，未替换现有组件。");for(int i=1;i<=3;i++){int result=Int32.Parse(a.Groups[i].Value).CompareTo(Int32.Parse(b.Groups[i].Value));if(result!=0)return result;}var preA=a.Groups[4].Value;var preB=b.Groups[4].Value;if(preA==preB)return 0;if(preA=="")return 1;if(preB=="")return -1;var partsA=preA.Split('.');var partsB=preB.Split('.');for(int i=0;i<Math.Min(partsA.Length,partsB.Length);i++){long numberA,numberB;bool numericA=Int64.TryParse(partsA[i],out numberA),numericB=Int64.TryParse(partsB[i],out numberB);int result=numericA&&numericB?numberA.CompareTo(numberB):numericA!=numericB?(numericA?-1:1):String.Compare(partsA[i],partsB[i],StringComparison.Ordinal);if(result!=0)return result;}return partsA.Length.CompareTo(partsB.Length);
    }
    static bool ValidRelease(string text){try{var d=NativeData.Json.Deserialize<Dictionary<string,object>>(text);return Regex.IsMatch(Core.Value(d,"tag_name",""),@"^rust-v\d+\.\d+\.\d+(?:-alpha(?:\.\d+){0,2}|-beta(?:\.\d+)?)?$")&&d.ContainsKey("assets")&&d["assets"] is IEnumerable;}catch{return false;}}
    internal static void ValidateArchive(string listing){foreach(var entry in (listing??"").Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)){var name=entry.Replace('\\','/');if(name.StartsWith("/")||name.Contains(":")||name.Split('/').Any(x=>x==".."))throw new InvalidDataException("软件包包含不支持的路径，未解压。");}}
    internal bool ProtectionInstalled{get{try{object installed;return File.Exists(StateFile)&&State().TryGetValue("Installed",out installed)&&Convert.ToBoolean(installed);}catch{return false;}}}
    Dictionary<string,object> State(){return File.Exists(StateFile)?NativeData.Json.Deserialize<Dictionary<string,object>>(NativeData.Read(StateFile)):new Dictionary<string,object>();}
    internal void ModeState(string mode,string cli){if(!File.Exists(StateFile))return;var state=State();state["ActiveMode"]=mode;state["ActiveCliPath"]=cli;state["LastModeReason"]="已核对保存的 CLI 路径；当前运行实例未核验";NativeData.Write(StateFile,NativeData.Json.Serialize(state));}
    public void SelectCli(string mode){
        bool same=DetectCli()==mode;
        if(!same)Stopped();
        if(mode=="desktop-native")NativeCli(services.Desktop.Discover());
        else Package(Current,reuseCurrent:true);
        if(same){
            log("CLI 选择与现有设置一致，跳过切换；当前对话不中断。");
            return;
        }
        var cli=mode=="desktop-native"?null:Path.Combine(Current,"bin","codex.exe");
        services.Registry.Set("CODEX_CLI_PATH",cli==null?new RegistryValueState{Exists=false}:new RegistryValueState{Exists=true,Kind="String",Value=cli});
        services.Registry.Set("CODEX_CODE_MODE_HOST_PATH",new RegistryValueState{Exists=false});
        ModeState(cli==null?"DesktopNativeProtected":"OfficialCurrent",cli);
        ConfigurationEffect.Record(changes,"cli",cli==null?"已移除用户 CLI 路径覆盖，保留机器级设置。":"用户 CLI 路径已指向官方独立组件，保留机器级设置。");
    }
    internal void RollbackStandaloneVersion(string root){
        if(DetectCli()!="official-standalone")throw new InvalidOperationException("只有当前已选用官方独立 CLI 时才能回滚它的版本。更换 CLI 类型请完成初始化。");
        if(!NativeData.Inside(root,Path.Combine(Standalone,"releases")))throw new IOException("回滚版本不在官方独立 CLI 缓存中。");
        Stopped();Package(root);
        var before=services.Registry.Get("CODEX_CLI_PATH");
        CaptureSelection();
        try{
            var cli=Path.Combine(root,"bin","codex.exe");
            services.Registry.Set("CODEX_CLI_PATH",new RegistryValueState{Exists=true,Kind="String",Value=cli});
            ModeState("Rollback",cli);VerifyCli("official-standalone");
            log("已保存并核对官方独立 CLI 回滚路径（当前实例未核验）："+root);
        }catch{services.Registry.Set("CODEX_CLI_PATH",before);RestoreSelection();throw;}
    }
    public void VerifyCli(string mode){if(DetectCli()!=mode)throw new IOException("保存的 CLI 路径与本次选择不符，请检查用户或机器级路径覆盖；此检查不代表当前运行实例。");}
    static bool SameTaskUser(string actual,string sid){if(String.Equals(actual,sid,StringComparison.OrdinalIgnoreCase))return true;if(String.IsNullOrWhiteSpace(actual))return false;try{return new NTAccount(actual).Translate(typeof(SecurityIdentifier)).Value==sid;}catch(IdentityNotMappedException){return false;}}
    internal static string GuardMismatch(string xml,string exe,string sid){
        var doc=new System.Xml.XmlDocument{XmlResolver=null};doc.LoadXml(xml);var ns=new System.Xml.XmlNamespaceManager(doc.NameTable);ns.AddNamespace("t","http://schemas.microsoft.com/windows/2004/02/mit/task");Func<string,string> value=path=>{var n=doc.SelectSingleNode("/t:Task/"+path,ns);return n==null?"":n.InnerText;};
        if(doc.SelectNodes("/t:Task/t:Actions/*",ns).Count!=1||!String.Equals(value("t:Actions/t:Exec/t:Command"),exe,StringComparison.OrdinalIgnoreCase)||value("t:Actions/t:Exec/t:Arguments")!="--native-guard")return "任务启动路径或参数与本工具不一致";
        if(!SameTaskUser(value("t:Principals/t:Principal/t:UserId"),sid)||value("t:Principals/t:Principal/t:LogonType")!="InteractiveToken")return "任务运行账户或登录方式不一致";
        var level=value("t:Principals/t:Principal/t:RunLevel");if(level.Length>0&&level!="LeastPrivilege")return "任务并非普通用户运行级别";
        if(doc.SelectNodes("/t:Task/t:Triggers/*",ns).Count!=1||doc.SelectNodes("/t:Task/t:Triggers/t:LogonTrigger",ns).Count!=1||!SameTaskUser(value("t:Triggers/t:LogonTrigger/t:UserId"),sid))return "登录触发器或触发账户不一致";
        foreach(var setting in new[]{"t:Triggers/t:LogonTrigger/t:Enabled","t:Settings/t:Enabled"}){var enabled=value(setting);if(enabled.Length>0&&!System.Xml.XmlConvert.ToBoolean(enabled))return "登录任务或触发器处于禁用状态";}
        return "";
    }
    internal static bool GuardMatches(string xml,string exe,string sid){return GuardMismatch(xml,exe,sid).Length==0;}
    public void Protection(){
        OfficialCli(true);var expected=Path.Combine(GuardRoot,"CodexInitKit.Guard.exe");if(ProtectionInstalled&&File.Exists(expected)&&File.ReadAllBytes(expected).SequenceEqual(File.ReadAllBytes(paths.Self))){try{if(GuardMatches(QueryGuard(),expected,WindowsIdentity.GetCurrent().User.Value)){log("启动保护程序和登录任务一致，跳过替换与注册。");return;}}catch(Exception ex){log("启动保护任务需要重新核对："+ex.Message);}}var state=State();if(!state.ContainsKey("OriginalCliPath"))state["OriginalCliPath"]=services.Registry.Get("CODEX_CLI_PATH").Value;
        Directory.CreateDirectory(GuardRoot);NativeData.NoLinks(GuardRoot);var installed=Path.Combine(GuardRoot,"CodexInitKit.Guard.exe");var stage=installed+".stage-"+Guid.NewGuid().ToString("N");var backup=installed+".previous";
        if(!String.Equals(Path.GetFullPath(paths.Self),Path.GetFullPath(installed),StringComparison.OrdinalIgnoreCase)){try{File.Copy(paths.Self,stage,false);if(File.Exists(installed))File.Replace(stage,installed,backup);else File.Move(stage,installed);ConfigurationEffect.Record(changes,"guard","启动保护程序已保存；登录任务是否注册完成见本阶段结果。");}finally{if(File.Exists(stage))File.Delete(stage);}}
        var taskFile=Path.Combine(GuardRoot,"native-task.xml");NativeData.WriteBytes(taskFile,TaskFileBytes(installed,WindowsIdentity.GetCurrent().User.Value));
        try{RegisterGuard(installed,WindowsIdentity.GetCurrent().User.Value);}catch(UnauthorizedAccessException){if(IsAdministrator())throw new IOException("管理员权限下仍被拒绝注册启动保护任务，请检查现有任务权限。");log("现有启动保护任务受管理员权限保护，需要本次授权；只更新登录任务，不重新执行已完成的初始化步骤。");ElevateGuard(paths.Self);}
        var mismatch=GuardMismatch(QueryGuard(),installed,WindowsIdentity.GetCurrent().User.Value);if(mismatch.Length>0)throw new IOException("登录自动维护任务核验未通过："+mismatch+"。请单独重试启动保护。");
        state["Installed"]=true;state["NativeGuard"]=true;state["InstalledAt"]=DateTime.Now.ToString("s");state["OfficialVersion"]=Package(Current,reuseCurrent:true);state["LastUpdateResult"]="原生启动保护安装完成";NativeData.Write(StateFile,NativeData.Json.Serialize(state));ConfigurationEffect.Record(changes,"guard","登录任务已注册并核对触发器、账户与程序路径；本次未实际触发登录维护。");log("启动保护已安装：登录时仅运行内置原生维护，不调用 PowerShell，不强制关闭应用。");
    }
    internal static byte[] TaskFileBytes(string executable,string sid){return Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(TaskXml(executable,sid))).ToArray();}
    internal static string TaskXml(string executable,string sid){return "<?xml version=\"1.0\" encoding=\"UTF-16\"?><Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\"><Triggers><LogonTrigger><Enabled>true</Enabled><UserId>"+sid+"</UserId></LogonTrigger></Triggers><Principals><Principal id=\"Author\"><UserId>"+sid+"</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals><Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><Hidden>true</Hidden><ExecutionTimeLimit>PT5M</ExecutionTimeLimit></Settings><Actions Context=\"Author\"><Exec><Command>"+System.Security.SecurityElement.Escape(executable)+"</Command><Arguments>--native-guard</Arguments></Exec></Actions></Task>";}
    internal void AutoMaintain(){
        var state=State();
        if(!state.ContainsKey("NativeGuard")||!Convert.ToBoolean(state["NativeGuard"])||!ProtectionInstalled)return;
        var app=services.Desktop.Discover();
        if(services.Processes.List(paths,app).Count>0){log("应用正在运行，登录维护已跳过。");return;}
        var mode=DetectCli();
        if(mode=="desktop-native")NativeCli(app);
        else if(mode=="official-standalone")Package(Path.GetDirectoryName(Path.GetDirectoryName(Persisted("CODEX_CLI_PATH"))));
        else throw new IOException("无法核对所选 CLI。请在「CLI 管理」中检查组件，或通过初始化更换 CLI 类型。");
        log("当前选择的 CLI 组件检查通过。");
    }
    public void EnableRelay(System.Net.IPEndPoint target){RemoteRelayService.Configure(target,false);}
    public void Browser(NativeCuaResult verified=null){var browser=new NativeDesktopBrowser(paths,services,log);try{browser.Repair(verified);}finally{if(browser.Changed){var effect=ConfigurationEffect.Create("cua","浏览器电脑操作组件已恢复为官方原始文件。");changes.Add(effect);}}}
    public string Playwright(Action beforeWrite){
        var tool=new NativeBrowserTools(paths,services,NativeDesktopWorkflow.Options(settings,port).ProxyUrl);
        var result=tool.InstallPlaywright(beforeWrite);
        if(tool.IntegrationChanged)ConfigurationEffect.Record(changes,"playwright","已应用 Playwright CLI 的浏览器使用规则。");
        return result;
    }
    public string ChromeDevTools(Action beforeWrite){
        var tool=new NativeBrowserTools(paths,services,NativeDesktopWorkflow.Options(settings,port).ProxyUrl);
        var result=tool.InstallChromeDevTools(beforeWrite);
        if(tool.IntegrationChanged)ConfigurationEffect.Record(changes,"chrome-devtools","已注册 Chrome DevTools MCP。");
        return result;
    }
}
}
