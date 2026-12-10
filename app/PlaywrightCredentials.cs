using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace CodexKit {
internal static class PlaywrightCredentials {
    const string VerifiedComment="Playwright connection verified";
    const uint PreserveCredentialBlob=1;
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Credential {
        public uint Flags,Type;
        public string Target,Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint BlobSize;
        public IntPtr Blob;
        public uint Persist,AttributeCount;
        public IntPtr Attributes;
        public string Alias,UserName;
    }
    [DllImport("advapi32.dll",EntryPoint="CredReadW",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool CredRead(string target,uint type,uint flags,out IntPtr credential);
    [DllImport("advapi32.dll",EntryPoint="CredWriteW",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool CredWrite(ref Credential credential,uint flags);
    [DllImport("advapi32.dll")]
    static extern void CredFree(IntPtr credential);

    internal static bool UsesExtension(string browser){return browser=="chrome"||browser=="msedge";}
    static string Target(string browser){
        if(!UsesExtension(browser))throw new ArgumentException("请选择 Chrome 或 Edge。");
        return "CodexInitKit/Playwright/"+browser;
    }
    internal static bool IsToken(string value){
        if(String.IsNullOrEmpty(value)||value.Length>512)return false;
        foreach(var c in value)if(c<=32||c>126)return false;
        return true;
    }
    internal static string ParseCopiedToken(string text){
        const string prefix="PLAYWRIGHT_MCP_EXTENSION_TOKEN=";
        var value=(text??"").Trim();
        if(value.StartsWith(prefix,StringComparison.Ordinal))
            value=value.Substring(prefix.Length).Trim();
        if(value.Length>=2&&((value[0]=='"'&&value[value.Length-1]=='"')||(value[0]=='\''&&value[value.Length-1]=='\'')))
            value=value.Substring(1,value.Length-2);
        return IsToken(value)?value:null;
    }
    internal static string Read(string browser){return ReadCredential(Target(browser),false);}
    internal static string ReadVerified(string browser){return ReadCredential(Target(browser),true);}
    static IntPtr OpenCredential(string target){
        IntPtr pointer;
        if(!CredRead(target,1,0,out pointer)){
            int code=Marshal.GetLastWin32Error();
            if(code==1168)return IntPtr.Zero;
            throw new Win32Exception(code,"无法读取 Playwright 的 Windows 凭据。");
        }
        return pointer;
    }
    static string ReadCredential(string target,bool requireVerified){
        var pointer=OpenCredential(target);
        if(pointer==IntPtr.Zero)return null;
        try{
            var item=(Credential)Marshal.PtrToStructure(pointer,typeof(Credential));
            if(requireVerified&&item.Comment!=VerifiedComment)return null;
            if(item.BlobSize==0||item.BlobSize>1024||(item.BlobSize&1)!=0)return null;
            var value=Marshal.PtrToStringUni(item.Blob,(int)item.BlobSize/2);
            return IsToken(value)?value:null;
        }finally{CredFree(pointer);}
    }
    internal static void RequireVerification(string browser){RequireCredentialVerification(Target(browser));}
    static void RequireCredentialVerification(string target){
        var pointer=OpenCredential(target);
        if(pointer==IntPtr.Zero)return;
        try{
            var item=(Credential)Marshal.PtrToStructure(pointer,typeof(Credential));
            if(item.Comment!=VerifiedComment)return;
            item.Comment=null;
            item.BlobSize=0;
            item.Blob=IntPtr.Zero;
            if(!CredWrite(ref item,PreserveCredentialBlob)){
                var code=Marshal.GetLastWin32Error();
                if(code!=1168)throw new Win32Exception(code,"无法标记 Playwright 令牌需要重新验证。");
            }
        }finally{CredFree(pointer);}
    }
    internal static void Save(string browser,string value){WriteCredential(Target(browser),value);}
    static void WriteCredential(string target,string value){
        if(!IsToken(value))throw new ArgumentException("请只粘贴扩展里显示的令牌。");
        var item=new Credential{Type=1,Target=target,Comment=VerifiedComment,UserName="Playwright",Persist=2,BlobSize=(uint)value.Length*2};
        item.Blob=Marshal.StringToCoTaskMemUni(value);
        try{
            if(!CredWrite(ref item,0))throw new Win32Exception(Marshal.GetLastWin32Error(),"未能写入 Windows 凭据管理器。");
        }finally{Marshal.ZeroFreeCoTaskMemUnicode(item.Blob);}
    }
}
}
