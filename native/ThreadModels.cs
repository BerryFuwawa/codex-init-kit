using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace CodexKit.Native {
internal sealed class ThreadDatabase : IDisposable {
    const string Lib="winsqlite3.dll";
    [DllImport(Lib)] static extern int sqlite3_open_v2(byte[] name,out IntPtr db,int flags,IntPtr vfs);
    [DllImport(Lib)] static extern int sqlite3_close(IntPtr db);
    [DllImport(Lib)] static extern int sqlite3_busy_timeout(IntPtr db,int ms);
    [DllImport(Lib,CharSet=CharSet.Unicode,ExactSpelling=true)] static extern int sqlite3_prepare16_v2(IntPtr db,string sql,int n,out IntPtr statement,IntPtr tail);
    [DllImport(Lib,CharSet=CharSet.Unicode,ExactSpelling=true)] static extern int sqlite3_bind_text16(IntPtr stmt,int index,string value,int bytes,IntPtr destructor);
    [DllImport(Lib)] static extern int sqlite3_bind_null(IntPtr stmt,int index);
    [DllImport(Lib)] static extern int sqlite3_step(IntPtr stmt);
    [DllImport(Lib)] static extern int sqlite3_finalize(IntPtr stmt);
    [DllImport(Lib)] static extern int sqlite3_changes(IntPtr db);
    [DllImport(Lib)] static extern IntPtr sqlite3_column_text16(IntPtr stmt,int index);
    IntPtr db;
    internal ThreadDatabase(string file,bool write){
        if(!File.Exists(file))throw new IOException("未找到本机 Codex 对话库，请先打开 Codex 并登录。");
        NativeData.NoLinks(file);
        int result=sqlite3_open_v2(Encoding.UTF8.GetBytes(file+"\0"),out db,write?2:1,IntPtr.Zero);
        if(result!=0){Dispose();Check(result);}
        sqlite3_busy_timeout(db,1500);
    }
    static void Check(int result){
        if(result==0)return;
        if(result==5||result==6)throw new IOException("对话库正在使用，请退出 Codex 后重试。");
        throw new IOException("无法处理本机对话库，请检查版本与访问权限（SQLite "+result+"）。");
    }
    internal static string Text(IntPtr stmt,int index){return Marshal.PtrToStringUni(sqlite3_column_text16(stmt,index));}
    internal int Run(string sql,Action<IntPtr> row=null,params string[] values){
        IntPtr stmt;
        Check(sqlite3_prepare16_v2(db,sql,-1,out stmt,IntPtr.Zero));
        try{
            for(int i=0;i<values.Length;i++)
                Check(values[i]==null?sqlite3_bind_null(stmt,i+1):sqlite3_bind_text16(stmt,i+1,values[i],-1,new IntPtr(-1)));
            int result;
            while((result=sqlite3_step(stmt))==100)if(row!=null)row(stmt);
            if(result!=101)Check(result);
            return sqlite3_changes(db);
        }finally{sqlite3_finalize(stmt);}
    }
    // Closing the only connection rolls back any transaction not committed.
    public void Dispose(){if(db!=IntPtr.Zero){sqlite3_close(db);db=IntPtr.Zero;}}
}

internal sealed class ThreadOwner {
    internal string Account,User;
    internal string Scope {get{return NativeData.Json.Serialize(new[]{Account,User});}}
    static Dictionary<string,object> Object(object value){return value as Dictionary<string,object>;}
    static object Get(Dictionary<string,object> data,string key){
        object value;
        return data!=null&&data.TryGetValue(key,out value)?value:null;
    }
    static ThreadOwner Identity(string home){
        var auth=Object(NativeData.Json.DeserializeObject(NativeData.Read(Path.Combine(home,"auth.json"))));
        if(Get(auth,"auth_mode") as string!="chatgpt")return null;
        var tokens=Object(Get(auth,"tokens"));
        var account=Get(tokens,"account_id") as string;
        var parts=((Get(tokens,"id_token") as string)??"").Split('.');
        if(parts.Length!=3||String.IsNullOrWhiteSpace(account))return null;
        var payload=parts[1].Replace('-','+').Replace('_','/');
        var json=Encoding.UTF8.GetString(Convert.FromBase64String(payload.PadRight((payload.Length+3)/4*4,'=')));
        var claims=Object(Get(Object(NativeData.Json.DeserializeObject(json)),"https://api.openai.com/auth"));
        var user=Get(claims,"chatgpt_user_id") as string;
        if(String.IsNullOrWhiteSpace(user)||account!=(Get(claims,"chatgpt_account_id") as string))return null;
        return new ThreadOwner{Account=account,User=user};
    }
    internal static ThreadOwner Current(string home,string expected=null){
        ThreadOwner owner;
        try{owner=Identity(home);}
        catch(Exception ex){
            if(!(ex is IOException||ex is UnauthorizedAccessException||ex is ArgumentException||ex is FormatException||ex is InvalidOperationException))throw;
            throw new InvalidOperationException("无法读取当前 Codex 登录信息，请重新登录或取消勾选「"+ThreadModelBackup.Label+"」。");
        }
        if(owner==null)throw new InvalidOperationException("无法确认当前 Codex 账号，请重新登录或取消勾选「"+ThreadModelBackup.Label+"」。");
        if(expected!=null&&expected!=owner.Scope)throw new InvalidOperationException("登录账号已变化，请切回原账号或返回模型设置重新确认。");
        return owner;
    }
}

public sealed class ThreadModelBackup {
    public sealed class Previous {public string id,model,effort,originator;}
    public string scope,model,effort;
    public List<Previous> previous=new List<Previous>();
    internal const string Stage="threadModels",Label="覆盖所有目前对话",Option="threadModelScope";
    const string MainThread="model_provider='openai' AND thread_source IN ('user','agent_created_thread','chatgpt_handoff','cloud_threads.create') "+
        "AND source NOT LIKE '%subagent%' AND agent_role IS NULL AND agent_path IS NULL";
    const string LocalCodex="originator IN ('Codex Desktop','codex_cli_rs','codex_vscode','codex_exec')";
    const string CurrentOwner="creator_account_id=? AND creator_user_id=?";
    const string Eligible=MainThread+" AND ("+LocalCodex+" OR (originator='codex_work_desktop' AND "+CurrentOwner+"))";
    const string Update="UPDATE threads SET model=?,reasoning_effort=? WHERE id=? AND ";
    const string Unchanged=" AND model IS ? AND reasoning_effort IS ?";
    static ThreadDatabase Open(string home,bool writable){
        return new ThreadDatabase(Path.Combine(home,"state_5.sqlite"),writable);
    }
    internal static string Preview(string home,string model,string effort,out string scope){
        var owner=ThreadOwner.Current(home);
        scope=owner.Scope;
        int codex=0,work=0,archived=0,changed=0;
        using(var db=Open(home,false)){
            db.Run("SELECT archived,model,reasoning_effort,originator FROM threads WHERE "+Eligible,stmt=>{
                if(ThreadDatabase.Text(stmt,3)=="codex_work_desktop")work++;else codex++;
                if(ThreadDatabase.Text(stmt,0)=="1")archived++;
                if(ThreadDatabase.Text(stmt,1)!=model||ThreadDatabase.Text(stmt,2)!=effort)changed++;
            },owner.Account,owner.User);
        }
        return "本机所有账号的 Codex 对话 "+codex+" 条，当前账号的 Work 对话 "+work+" 条。共含已归档 "+archived+" 条，需更新 "+changed+" 条。修改前自动备份。";
    }
    internal static string Apply(string home,string scope,string model,string effort,Func<NativeSession> backup){
        if(String.IsNullOrEmpty(scope))throw new InvalidOperationException("请重新确认覆盖范围。");
        var owner=ThreadOwner.Current(home,scope);
        var saved=new ThreadModelBackup{scope=scope,model=model,effort=effort};
        using(var db=Open(home,true)){
            db.Run("BEGIN IMMEDIATE");
            db.Run("SELECT id,model,reasoning_effort,originator FROM threads WHERE "+Eligible+" AND (model IS NOT ? OR reasoning_effort IS NOT ?)",stmt=>{
                saved.previous.Add(new Previous{id=ThreadDatabase.Text(stmt,0),model=ThreadDatabase.Text(stmt,1),effort=ThreadDatabase.Text(stmt,2),originator=ThreadDatabase.Text(stmt,3)});
            },owner.Account,owner.User,model,effort);
            if(saved.previous.Count==0)return "所选范围内没有需要修改的对话。";
            var session=backup();
            foreach(var item in saved.previous)
                if(db.Run(Update+Eligible+" AND originator=?",null,model,effort,item.id,owner.Account,owner.User,item.originator)!=1)throw new IOException("对话归属已变化，未提交本次修改。");
            // Persist the old values before any change becomes visible outside this transaction.
            var metadata=Path.Combine(session.root,"session.json");
            session.threadModels=saved;
            NativeData.Write(metadata,NativeData.Json.Serialize(session));
            try{
                ThreadOwner.Current(home,scope);
                db.Run("COMMIT");
            }catch{
                session.threadModels=null;
                NativeData.Write(metadata,NativeData.Json.Serialize(session));
                throw;
            }
        }
        int work=saved.previous.Count(x=>x.originator=="codex_work_desktop");
        return "已备份并更新本机 Codex 对话 "+(saved.previous.Count-work)+" 条、当前账号 Work 对话 "+work+" 条。仅修改模型和思考强度。";
    }
    internal string Restore(string home){
        if(String.IsNullOrEmpty(scope))throw new InvalidDataException("对话备份缺少账号归属，未恢复。");
        var owner=ThreadOwner.Current(home,scope);
        int restored=0;
        using(var db=Open(home,true)){
            db.Run("BEGIN IMMEDIATE");
            foreach(var item in previous){
                // Older backups did not record originators and were limited to the original account.
                if(item.originator==null)
                    restored+=db.Run(Update+MainThread+" AND "+CurrentOwner+Unchanged,null,item.model,item.effort,item.id,owner.Account,owner.User,model,effort);
                else
                    restored+=db.Run(Update+Eligible+" AND originator=?"+Unchanged,null,item.model,item.effort,item.id,owner.Account,owner.User,item.originator,model,effort);
            }
            ThreadOwner.Current(home,scope);
            db.Run("COMMIT");
        }
        return "已恢复 "+restored+" 条对话的模型和思考强度。"+(restored==previous.Count?"":"另有 "+(previous.Count-restored)+" 条已变化或不再可用，未覆盖。");
    }
}
}
