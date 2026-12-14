using File=CodexKit.Native.NativeFile;
using Directory=CodexKit.Native.NativeDirectory;
using System.Collections.Concurrent;
using System.Threading.Tasks;
using System;using System.IO;using System.Linq;using System.Text;using System.Text.RegularExpressions;using System.Collections.Generic;using System.Runtime.InteropServices;using System.Security.Cryptography;using System.Xml;
namespace CodexKit.Native {
public sealed class WindowsNativeDesktop:INativeDesktop {
    const string PackageFamily="OpenAI.Codex_2p2nqsd0c76g0";
    [ComImport,Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C")]
    class ApplicationActivationManager {}
    [ComImport,Guid("2E941141-7F97-4756-BA1D-9DECDE894A3D"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IApplicationActivationManager {
        void ActivateApplication([MarshalAs(UnmanagedType.LPWStr)]string appId,[MarshalAs(UnmanagedType.LPWStr)]string arguments,uint options,out uint processId);
    }
    internal static void Activate(){
        var manager=(IApplicationActivationManager)new ApplicationActivationManager();
        const uint noErrorUI=2;
        try{uint processId;manager.ActivateApplication(PackageFamily+"!App",null,noErrorUI,out processId);}
        finally{Marshal.ReleaseComObject(manager);}
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern int GetPackagesByPackageFamily(string family,ref uint count,IntPtr names,ref uint length,IntPtr buffer);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern int GetPackagePathByFullName(string package,ref uint length,StringBuilder path);
    public OfficialDesktop Discover(){
        uint count=0,length=0;int rc=GetPackagesByPackageFamily(PackageFamily,ref count,IntPtr.Zero,ref length,IntPtr.Zero);if(count==0)throw new FileNotFoundException("当前用户未安装官方 Codex 桌面版。");if(rc!=122)throw new System.ComponentModel.Win32Exception(rc,"读取官方应用失败。");
        var names=Marshal.AllocHGlobal(checked((int)count*IntPtr.Size));var buffer=Marshal.AllocHGlobal(checked((int)length*2));var candidates=new List<OfficialDesktop>();
        try{rc=GetPackagesByPackageFamily("OpenAI.Codex_2p2nqsd0c76g0",ref count,names,ref length,buffer);if(rc!=0)throw new System.ComponentModel.Win32Exception(rc);for(int i=0;i<count;i++){var name=Marshal.PtrToStringUni(Marshal.ReadIntPtr(names,i*IntPtr.Size));if(!Regex.IsMatch(name??"",@"^OpenAI\.Codex_[0-9.]+_x64__2p2nqsd0c76g0$"))continue;uint size=0;if(GetPackagePathByFullName(name,ref size,null)!=122)continue;var path=new StringBuilder((int)size);if(GetPackagePathByFullName(name,ref size,path)==0)candidates.Add(new OfficialDesktop{FullName=name,Install=path.ToString()});}}
        finally{Marshal.FreeHGlobal(names);Marshal.FreeHGlobal(buffer);}
        var app=candidates.OrderByDescending(x=>new Version(x.FullName.Split('_')[1])).FirstOrDefault();if(app==null)throw new FileNotFoundException("找不到支持的官方 x64 应用。");var officialRoot=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"WindowsApps");if(!NativeData.Inside(app.Install,officialRoot))throw new InvalidDataException("官方应用注册路径不匹配。");
        var xml=new XmlDocument{XmlResolver=null};xml.Load(Path.Combine(app.Install,"AppxManifest.xml"));var id=xml.GetElementsByTagName("Identity").Cast<XmlElement>().Single();if(id.GetAttribute("Name")!="OpenAI.Codex"||id.GetAttribute("Publisher")!="CN=50BDFD77-8903-4850-9FFE-6E8522F64D5B")throw new InvalidDataException("不是支持的官方桌面渠道。");app.Version=id.GetAttribute("Version");app.Source=Path.Combine(app.Install,"app","resources","cua_node");return app;
    }
}
public sealed class NativeFileDigest {
    public string Hash;public long Length;
    internal DateTime Created,Modified;
}
public sealed class NativeTree {
    public string Root;public Dictionary<string,NativeFileDigest> Files=new Dictionary<string,NativeFileDigest>(StringComparer.OrdinalIgnoreCase);public HashSet<string> Directories=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    public static NativeTree Read(string root){
        var tree=new NativeTree{Root=NativePath.Display(Path.GetFullPath(root))};
        ValidateStructure(root,tree);
        // 先分配大文件，限制并发读盘。目录表只由枚举线程写入。
        var files=Partitioner.Create(tree.Files.OrderByDescending(f=>f.Value.Length),EnumerablePartitionerOptions.NoBuffering);
        try{
            Parallel.ForEach(files,new ParallelOptions{MaxDegreeOfParallelism=4},
                f=>f.Value.Hash=NativeCua.Hash(Path.Combine(tree.Root,f.Key)));
        }catch(AggregateException ex){
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.Flatten().InnerExceptions[0]).Throw();
        }
        return tree;
    }
    internal static void ValidateStructure(string root,NativeTree snapshot=null){
        NativeData.NoLinks(root);
        if(!Directory.Exists(root))throw new DirectoryNotFoundException("组件目录缺失："+root);
        Walk(new DirectoryInfo(NativePath.Io(root)),snapshot);
    }
    static void Walk(DirectoryInfo directory,NativeTree snapshot){
        foreach(var item in directory.EnumerateFileSystemInfos()){
            if((item.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("运行时包含链接，停止修改："+NativePath.Display(item.FullName));
            var child=item as DirectoryInfo;
            if(snapshot!=null){
                var relative=NativePath.Display(item.FullName).Substring(snapshot.Root.TrimEnd('\\').Length+1);
                if(child!=null)snapshot.Directories.Add(relative);
                else snapshot.Files.Add(relative,new NativeFileDigest{
                    Length=((FileInfo)item).Length,Created=item.CreationTimeUtc,Modified=item.LastWriteTimeUtc});
            }
            if(child!=null)Walk(child,snapshot);
        }
    }
    internal bool Unchanged(string root){
        if(!String.Equals(Root,NativePath.Display(Path.GetFullPath(root)),StringComparison.OrdinalIgnoreCase)||!Directory.Exists(root))return false;
        var current=new NativeTree{Root=Root};
        ValidateStructure(root,current);
        if(Files.Count!=current.Files.Count||!Directories.SetEquals(current.Directories))return false;
        foreach(var item in Files){
            NativeFileDigest file;
            if(!current.Files.TryGetValue(item.Key,out file)||file.Length!=item.Value.Length
                ||file.Created!=item.Value.Created||file.Modified!=item.Value.Modified)return false;
        }
        return true;
    }
    public bool Same(string target){return Directory.Exists(target)&&SameContents(Read(target));}
    internal bool SameContents(NativeTree other){
        if(other==null||Files.Count!=other.Files.Count||!Directories.SetEquals(other.Directories))return false;
        foreach(var item in Files){
            NativeFileDigest current;
            if(!other.Files.TryGetValue(item.Key,out current)||item.Value.Length!=current.Length||item.Value.Hash!=current.Hash)return false;
        }
        return true;
    }
    public void CopyTo(string target){Directory.CreateDirectory(target);foreach(var dir in Directories)Directory.CreateDirectory(Path.Combine(target,dir));foreach(var file in Files.Keys){var dest=Path.Combine(target,file);Directory.CreateDirectory(Path.GetDirectoryName(dest));File.Copy(Path.Combine(Root,file),dest,false);}}
}
public sealed class NativeBrowserPatch {
    public string Relative,OriginalHash,PatchedHash;
    public sealed class Record {public int schema;public string runtimeId,source,target,originalHash,patchedHash,packageFullName,proxy;}
    public static NativeBrowserPatch Load(NativePaths p,OfficialDesktop app,string target){
        var id=Path.GetFileName(target);var stateRoot=Path.Combine(p.LocalData,"CodexInitKit","Desktop","BrowserConnection");var recordPath=Path.Combine(stateRoot,id+".json");if(!File.Exists(recordPath))return null;NativeData.NoLinks(recordPath);var record=NativeData.Json.Deserialize<Record>(NativeData.Read(recordPath));
        if(record==null||record.schema!=1||record.runtimeId!=id||!String.Equals(record.source,app.Source,StringComparison.OrdinalIgnoreCase)||!String.Equals(record.target,target,StringComparison.OrdinalIgnoreCase)||record.packageFullName!=app.FullName)throw new InvalidDataException("浏览器补丁版本或来源不匹配，停止覆盖。");
        var launchers=Directory.GetFiles(app.Source,"cua-repl.mjs",SearchOption.AllDirectories);if(launchers.Length!=1)throw new InvalidDataException("无法唯一识别浏览器启动入口。");var original=File.ReadAllBytes(launchers[0]);var originalHash=NativeCua.HashBytes(original);var backup=Path.Combine(stateRoot,id+"-"+originalHash+".bin");if(originalHash!=record.originalHash||!File.Exists(backup)||NativeCua.Hash(backup)!=originalHash)throw new InvalidDataException("浏览器原始文件或备份校验不符。");
        var patched=LegacyContent(original,record.proxy);var patchedHash=NativeCua.HashBytes(patched);if(patchedHash!=record.patchedHash)throw new InvalidDataException("浏览器补丁校验不符。");var relative=launchers[0].Substring(app.Source.TrimEnd('\\').Length+1);var launcher=Path.Combine(target,relative);if(!File.Exists(launcher))throw new FileNotFoundException("受管理浏览器入口缺失，需先单独恢复浏览器连接。",launcher);var current=NativeCua.Hash(launcher);if(current!=originalHash&&current!=patchedHash)throw new InvalidDataException("浏览器入口包含未识别修改，停止覆盖。");return new NativeBrowserPatch{Relative=relative,OriginalHash=originalHash,PatchedHash=patchedHash};
    }
    static byte[] LegacyContent(byte[] original,string proxy){var text=NativeData.Utf8.GetString(original);if(NativeData.Normalize(text.TrimStart('\uFEFF')).TrimEnd('\n')!=NativeData.Resource("BrowserLauncher.mjs").TrimEnd('\n'))throw new InvalidDataException("未知浏览器入口结构，停止覆盖。");Uri uri;System.Net.IPAddress ip;if(!Uri.TryCreate(proxy,UriKind.Absolute,out uri)||uri.Scheme!="http"||uri.UserInfo.Length>0||uri.AbsolutePath!="/"||uri.Query.Length>0||uri.Fragment.Length>0||!System.Net.IPAddress.TryParse(uri.DnsSafeHost.Trim('[',']'),out ip)||uri.Port<1||uri.Port>65535)throw new InvalidDataException("受管理浏览器代理地址无效。");
        var values=new Dictionary<string,string>{{"HTTP_PROXY",proxy},{"HTTPS_PROXY",proxy},{"NO_PROXY","localhost,127.0.0.1,::1"},{"NODE_USE_ENV_PROXY","1"}};string newline=text.Contains("\r\n")?"\r\n":"\n";var inject=NativeData.Resource("LegacyBrowserInjection.txt").Replace("__VALUES__",NativeData.Json.Serialize(values)).Replace("\n",newline)+newline;return Encoding.UTF8.GetBytes(text.Replace("try {",inject+"try {"));}
}
public sealed class NativeCuaResult {
    public bool Changed,Passed;public string RuntimeId,Target,Backup,Report;
    internal string Package;
    internal NativeTree SourceFiles,RuntimeFiles;
}
public sealed class NativeCua {
    readonly NativePaths paths;readonly NativeServices services;public Action<NativeTree,string> Copy;
    public NativeCua(NativePaths p,NativeServices s){paths=p;services=s;Copy=(tree,target)=>tree.CopyTo(target);}
    public static string Hash(string path){using(var sha=SHA256.Create())using(var file=File.OpenRead(path))return BitConverter.ToString(sha.ComputeHash(file)).Replace("-","").ToLowerInvariant();}
    public static string HashBytes(byte[] data){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(data)).Replace("-","").ToLowerInvariant();}
    public static string RuntimeId(string source){return RuntimeIdFromHashes(relative=>Hash(Path.Combine(source,relative.Replace('/',Path.DirectorySeparatorChar))));}
    static string RuntimeIdFromHashes(Func<string,string> digest){var b=new StringBuilder();foreach(var relative in new[]{"manifest.json","bin/node.exe","bin/node_repl.exe"}){b.Append(relative);b.Append('\0');b.Append(digest(relative));b.Append('\0');}return HashBytes(Encoding.UTF8.GetBytes(b.ToString())).Substring(0,16);}
    public static void ValidateAlgorithm(string code,string format="direct"){
        string q=@"[\x60\x22\x27]";
        string markers=@"\[\s*"+q+@"manifest\.json"+q+@"\s*,\s*"+q+@"bin/node\.exe"+q+@"\s*,\s*"+q+@"bin/node_repl\.exe"+q+@"\s*\]";
        string hash=@"function\s+(?<name>[$\w]+)\((?<list>[$\w]+)\)\{let\s+(?<hash>[$\w]+)=\(0,[$\w]+\.createHash\)\("+q+@"sha256"+q+@"\);for\(let\s+(?<item>[$\w]+)\s+of\s+\k<list>\)\k<hash>\.update\(\k<item>\.executableName\),\k<hash>\.update\("+q+@"\\0"+q+@"\),\k<hash>\.update\(\k<item>\.digest\),\k<hash>\.update\("+q+@"\\0"+q+@"\);return\s+\k<hash>\.digest\("+q+@"hex"+q+@"\)\}";
        var found=Regex.Match(code,hash);if(!Regex.IsMatch(code,markers)||!found.Success)throw new InvalidDataException("当前应用的运行时标识算法无法识别，未修改组件。");
        string slice=Regex.Escape(found.Groups["name"].Value)+@"\([$\w]+\)\.slice\(0,16\)";bool known=false;
        if(format=="direct")known=Regex.IsMatch(code,@"createHash\)\("+q+@"sha256"+q+@"\)\.update\([\s\S]{0,400}?readFileSync\)[\s\S]{0,100}?\.digest\("+q+@"hex"+q+@"\)");
        else if(format=="streamed"){
            string streamHash=@"function\s+(?<hashFn>[$\w]+)\(\{destinationPath:(?<dest>[$\w]+),executableName:(?<exe>[$\w]+),operation:(?<op>[$\w]+),sourcePath:(?<source>[$\w]+),filePath:(?<path>[$\w]+)\}\)\{return\s+[$\w]+\(\{destinationPath:\k<dest>,executableName:\k<exe>,operation:\k<op>,sourcePath:\k<source>\},\(\)=>\{let\s+(?<hasher>[$\w]+)=\(0,[$\w]+\.createHash\)\("+q+@"sha256"+q+@"\);return\s+(?<reader>[$\w]+)\(\k<path>,(?<chunk>[$\w]+)=>\{\k<hasher>\.update\(\k<chunk>\)\}\),\k<hasher>\.digest\("+q+@"hex"+q+@"\)\}\)\}";
            var stream=Regex.Match(code,streamHash);if(stream.Success){
                string reader=@"function\s+"+Regex.Escape(stream.Groups["reader"].Value)+@"\((?<path>[$\w]+),(?<callback>[$\w]+)\)\{let\s+(?<fd>[$\w]+)=\(0,(?<fs>[$\w]+)\.openSync\)\(\k<path>,"+q+@"r"+q+@"\);try\{let\s+(?<length>[$\w]+)=\(0,\k<fs>\.fstatSync\)\(\k<fd>\)\.size,(?<buffer>[$\w]+)=Buffer\.allocUnsafe\(Math\.min\(Math\.max\(1,\k<length>\),\d+\)\);for\(;;\)\{let\s+(?<read>[$\w]+)=\(0,\k<fs>\.readSync\)\(\k<fd>,\k<buffer>\);if\(0===\k<read>\)return;\k<callback>\(\k<buffer>\.subarray\(0,\k<read>\)\)\}\}finally\{\(0,\k<fs>\.closeSync\)\(\k<fd>\)\}\}";
                string sourceHash=@"function\s+(?<collector>[$\w]+)\(\{destinationPath:(?<dest>[$\w]+),executableName:(?<exe>[$\w]+),sourcePath:(?<path>[$\w]+)\}\)\{[\s\S]{0,1800}?return\{digest:"+Regex.Escape(stream.Groups["hashFn"].Value)+@"\(\{destinationPath:\k<dest>,executableName:\k<exe>,filePath:\k<path>,operation:"+q+@"hash_source"+q+@",sourcePath:\k<path>\}\),executableName:\k<exe>,";
                var source=Regex.Match(code,sourceHash);if(source.Success){string list=@"(?<list>[$\w]+)="+markers+@"\.map\((?<item>[$\w]+)=>"+Regex.Escape(source.Groups["collector"].Value)+@"\(\{destinationPath:[$\w]+,executableName:\k<item>,sourcePath:\(0,[$\w]+\.join\)\([$\w]+,\k<item>\)\}\)\),[$\w]+="+Regex.Escape(found.Groups["name"].Value)+@"\(\k<list>\)\.slice\(0,16\)";known=Regex.IsMatch(code,reader)&&Regex.IsMatch(code,list);}
            }
        }
        if(!Regex.IsMatch(code,slice)||!known)throw new InvalidDataException("当前运行时文件哈希算法无法识别，未修改组件。");
    }
    public static string ReadStartup(string install,out string format){format=null;var asar=Path.Combine(install,"app","resources","app.asar");using(var file=File.OpenRead(asar))using(var reader=new BinaryReader(file)){
        if(reader.ReadUInt32()!=4)throw new InvalidDataException("无法识别桌面资源头。");long header=reader.ReadUInt32();reader.ReadUInt32();int size=reader.ReadInt32();if(header<8||header>16*1024*1024||size<1||size>header-8)throw new InvalidDataException("桌面资源头不完整。");var bytes=reader.ReadBytes(size);if(bytes.Length!=size)throw new EndOfStreamException("桌面资源头被截断。");var data=NativeData.Json.Deserialize<Dictionary<string,object>>(Encoding.UTF8.GetString(bytes));Func<object,Dictionary<string,object>> map=x=>(Dictionary<string,object>)x;var entries=map(map(map(map(map(data["files"])[".vite"])["files"])["build"])["files"]);var choices=entries.Where(x=>Regex.IsMatch(x.Key,@"^(application-network-startup|early-bootstrap)-.*\.js$")).ToArray();var implementations=new List<Tuple<string,string>>();
        foreach(var choice in choices){var entry=map(choice.Value);long length=Convert.ToInt64(entry["size"]);if(length<1||length>8*1024*1024)throw new InvalidDataException("运行时资源长度无效。");string code;object unpacked;if(entry.TryGetValue("unpacked",out unpacked)&&Convert.ToBoolean(unpacked)){var root=asar+".unpacked";var path=Path.Combine(root,".vite","build",choice.Key);if(!NativeData.Inside(path,root))throw new InvalidDataException("资源路径无效。");code=NativeData.Read(path);}else{long offset=8+header+Convert.ToInt64(entry["offset"]);if(offset<0||offset+length>file.Length)throw new InvalidDataException("资源位置越界。");file.Position=offset;var chunk=reader.ReadBytes((int)length);if(chunk.Length!=length)throw new EndOfStreamException("运行时资源被截断。");code=Encoding.UTF8.GetString(chunk);}if(code.Contains("bin/node_repl.exe"))implementations.Add(Tuple.Create(choice.Key,code));}
        if(implementations.Count!=1)throw new InvalidDataException("无法唯一识别运行时实现。");format=implementations[0].Item1.StartsWith("application-network-startup-",StringComparison.Ordinal)?"direct":"streamed";return implementations[0].Item2;
    }}
    public NativeCuaResult Run(bool repair,string reportRoot){
        return Inspect(repair?(Func<string>)(()=>reportRoot):null);
    }
    internal NativeCuaResult Inspect(Func<string> prepareRepair,NativeCuaResult verified=null){
        using(var mutex=new System.Threading.Mutex(false,"Local\\CodexCUARepair-"+System.Security.Principal.WindowsIdentity.GetCurrent().User.Value)){
            bool owned=false;
            try{
                try{owned=mutex.WaitOne(0);}catch(System.Threading.AbandonedMutexException){owned=true;}
                if(!owned)throw new IOException("另一个 CUA 或浏览器操作正在运行，请等待完成。");
                return RunCore(prepareRepair,verified);
            }finally{if(owned)mutex.ReleaseMutex();}
        }
    }
    NativeCuaResult RunCore(Func<string> prepareRepair,NativeCuaResult verified){
        var app=services.Desktop.Discover();
        string format="direct";
        var code=app.StartupCode??ReadStartup(app.Install,out format);
        ValidateAlgorithm(code,format);
        // 仅同一次初始化的浏览器检查会传入已验证结果。源和目标都未变才能沿用。
        if(verified!=null&&verified.Passed&&verified.Package==app.FullName
            &&verified.SourceFiles.Unchanged(app.Source)
            &&verified.RuntimeFiles.Unchanged(Path.Combine(paths.RuntimeRoot,verified.RuntimeId))){
            services.Log("电脑操作与浏览器组件均未变化，沿用本次完整性检查结果。");
            return new NativeCuaResult{RuntimeId=verified.RuntimeId,Target=verified.Target,Passed=true};
        }
        var inventory=NativeTree.Read(app.Source);
        string id=RuntimeIdFromHashes(relative=>{
            NativeFileDigest file;
            if(!inventory.Files.TryGetValue(relative.Replace('/',Path.DirectorySeparatorChar),out file))
                throw new FileNotFoundException("缺少运行组件："+relative);
            return file.Hash;
        });
        string target=Path.Combine(paths.RuntimeRoot,id);
        NativeData.NoLinks(paths.RuntimeRoot);
        var patch=Directory.Exists(target)?NativeBrowserPatch.Load(paths,app,target):null;
        if(Directory.Exists(target)&&patch==null){
            foreach(var source in Directory.GetFiles(app.Source,"cua-repl.mjs",SearchOption.AllDirectories)){
                var relative=source.Substring(app.Source.TrimEnd('\\').Length+1);
                var launcher=Path.Combine(target,relative);
                if(File.Exists(launcher)&&Hash(launcher)!=inventory.Files[relative].Hash)
                    throw new IOException("浏览器入口包含未识别修改，停止覆盖。");
            }
        }
        var existing=Directory.Exists(target)?NativeTree.Read(target):null;
        var result=new NativeCuaResult{RuntimeId=id,Target=target,Passed=inventory.SameContents(existing),
            Package=app.FullName,SourceFiles=inventory,RuntimeFiles=existing};
        if(result.Passed||prepareRepair==null)return result;
        if(services.Processes.List(paths,app).Count>0)throw new InvalidOperationException("CUA 修改前应用仍在运行，停止修复。");
        var current=services.Desktop.Discover();
        if(current.FullName!=app.FullName||current.Install!=app.Install||RuntimeId(current.Source)!=id)
            throw new InvalidOperationException("桌面应用在检查后发生变化，停止修复。");
        var reportRoot=prepareRepair();
        Directory.CreateDirectory(paths.RuntimeRoot);Directory.CreateDirectory(reportRoot);var suffix=DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,8);NativeTree previous=null;
        if(Directory.Exists(target)){previous=NativeTree.Read(target);result.Backup=Path.Combine(paths.RuntimeRoot,".backup-"+id+"-"+suffix);Directory.Move(target,result.Backup);}
        try{
            if(services.Processes.List(paths,app).Count>0)throw new InvalidOperationException("应用重新启动，停止 CUA 写入。");Copy(inventory,target);
            result.RuntimeFiles=NativeTree.Read(target);
            if(!inventory.SameContents(result.RuntimeFiles)||!inventory.Same(app.Source))throw new IOException("CUA 源或目标校验不一致。");
            var latest=services.Desktop.Discover();if(latest.FullName!=app.FullName)throw new IOException("应用在修复中升级，停止并恢复原组件。");result.Passed=true;result.Changed=true;result.Report=Path.Combine(reportRoot,"cua-result.json");NativeData.Write(result.Report,NativeData.Json.Serialize(new{schema=1,package=app.FullName,result=result,original=previous}));services.Log("CUA 文件、目录、长度和 SHA-256 已验证。原目录备份："+(result.Backup??"原目录不存在"));return result;
        }catch(Exception failure){try{if(Directory.Exists(target))Directory.Move(target,Path.Combine(paths.RuntimeRoot,".failed-"+id+"-"+suffix));if(result.Backup!=null)Directory.Move(result.Backup,target);}catch(Exception restore){throw new IOException("CUA 修复和恢复均未完成："+failure.Message+"；恢复："+restore.Message+"；备份："+result.Backup,restore);}throw new IOException("CUA 修复未完成，原状态已恢复："+failure.Message,failure);}
    }
}
}
