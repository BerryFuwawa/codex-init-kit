using System;
using System.ComponentModel;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using CodexKit.Native;

namespace CodexKit {
internal static class OfficialDesktopInstaller {
    internal const string Url="https://get.microsoft.com/installer/download/9PLM9XGG6VKS?cid=website_cta_psi";
    internal const string UpdateAction="更新桌面版原生CLI";
    internal sealed class Result {
        internal readonly bool Confirmed;
        internal readonly string Message;
        internal Result(bool confirmed,string message){Confirmed=confirmed;Message=message;}
    }

    internal static void Download(string path,int port,string host){
        var transfer=new GitHubTransfer(new GitHubNetworkOptions{githubMirrorEnabled=false},port,host,null);
        transfer.ReadFile(Url,path);
        NativeOfficialSignature.VerifyMicrosoftInstaller(path);
    }

    internal static void Cleanup(string directory){
        if(!Directory.Exists(directory))return;
        File.Delete(Path.Combine(directory,"ChatGPT Installer.exe"));
        File.Delete(Path.Combine(directory,"Microsoft.Services.Store.winmd"));
        Directory.Delete(directory);
    }

    internal static Version InstalledVersion(){
        try{return new Version(new WindowsNativeDesktop().Discover().Version);}
        catch(FileNotFoundException){return null;}
    }

    internal static Result CheckAlreadyCurrent(Version before,INativeDesktop desktop,INativeDownloads downloads,Action<OfficialDesktop> verify){
        if(before==null)return null;
        try{
            var installed=desktop.Discover();
            if(new Version(installed.Version)!=before)return null;
            if(NativeDesktopComponents.ReadPublishedDesktopVersion(downloads)>before)return null;
            verify(installed);
            return new Result(true,"当前版本 "+before+"，可以直接使用。");
        }catch(IOException){return null;}
        catch(Win32Exception){return null;}
    }

    internal static Result DescribeResult(Version before,Version current,Action verify){
        if(current==null)return new Result(false,"Windows 暂未找到已安装的 ChatGPT。");
        if(before!=null&&current<=before)return new Result(false,"当前版本仍为 "+current+"。");
        try{verify();}
        catch(IOException){return new Result(false,"Windows 已发现版本 "+current+"，安装状态仍待确认。");}
        return new Result(true,before==null?"ChatGPT 已安装 · "+current:"ChatGPT 已更新 · "+before+" → "+current);
    }

    internal static Result CheckResult(Version before){
        OfficialDesktop current;
        try{current=new WindowsNativeDesktop().Discover();}
        catch(FileNotFoundException){return DescribeResult(before,null,null);}
        catch(Win32Exception){return new Result(false,"Windows 暂时无法读取 ChatGPT 的安装状态。");}
        return DescribeResult(before,new Version(current.Version),()=>NativePackageHealth.Verify(current));
    }

    internal static async Task<Result> WaitForResult(Func<Result> probe,TimeSpan interval,TimeSpan timeout,CancellationToken cancellation){
        var elapsed=Stopwatch.StartNew();
        while(true){
            var result=await Task.Run(probe,cancellation).ConfigureAwait(false);
            var remaining=timeout-elapsed.Elapsed;
            if(result.Confirmed||remaining<=TimeSpan.Zero)return result;
            await Task.Delay(remaining<interval?remaining:interval,cancellation).ConfigureAwait(false);
        }
    }
}

public partial class MainWindow {
    Button OfficialDesktopInstallerButton(bool primary,Window notice=null){
        return Button(OfficialDesktopInstaller.UpdateAction,()=>{
            var installer=CreateOfficialDesktopInstallerDialog();
            if(notice!=null)installer.Owner=notice;
            PresentResultDialog(installer);
            if(notice!=null&&installer.DialogResult==true)Motion.Close(notice,true,preview);
        },primary);
    }

    Window CreateOfficialDesktopInstallerDialog(Version baseline=null,Func<OfficialDesktopInstaller.Result,CancellationToken,Task<string>> finish=null){
        TextBlock message;
        WrapPanel actions;
        var dialog=CreateMessageDialog("更新 ChatGPT 桌面版","正在检查桌面版更新…",out message,out actions);
        var cancellation=new CancellationTokenSource();
        var token=cancellation.Token;
        dialog.Closed+=(s,e)=>cancellation.Cancel();
        Version before=baseline;
        bool confirmed=false;
        Button check=null,browser=null,close=null;
        Action<OfficialDesktopInstaller.Result> showAlreadyCurrent=result=>{
            confirmed=true;
            message.Text=result.Message;
            ShowOfficialDesktopInstallerCompletion(dialog,check,browser,close,false);
            dialog.Title="已是最新版本";
        };
        Func<Task<OfficialDesktopInstaller.Result>> findAlreadyCurrent=()=>{
            var downloads=new NativeGitHubDownloads(new GitHubNetworkOptions{githubMirrorEnabled=false},Port(),ProxyHost(),null);
            return Task.Run(()=>OfficialDesktopInstaller.CheckAlreadyCurrent(before,new WindowsNativeDesktop(),downloads,NativePackageHealth.Verify),token);
        };
        Func<bool,Task> checkResult=async wait=>{
            check.IsEnabled=false;
            message.Text="正在核对 Windows 中的 ChatGPT 版本…";
            try{
                Func<OfficialDesktopInstaller.Result> probe=()=>OfficialDesktopInstaller.CheckResult(before);
                var result=await Task.Run(probe,token);
                if(!result.Confirmed&&finish==null){
                    var latest=await findAlreadyCurrent();
                    if(token.IsCancellationRequested)return;
                    if(latest!=null){showAlreadyCurrent(latest);return;}
                }
                if(!result.Confirmed&&wait){
                    message.Text="正在核对更新结果，最多等待 60 秒…";
                    result=await OfficialDesktopInstaller.WaitForResult(probe,TimeSpan.FromSeconds(3),TimeSpan.FromSeconds(60),token);
                }
                if(token.IsCancellationRequested)return;
                if(result.Confirmed&&finish!=null){
                    message.Text=result.Message+"。正在检查新版桌面组件…";
                    var detail=await finish(result,token);
                    if(token.IsCancellationRequested)return;
                    message.Text=result.Message+"。"+detail;
                }else message.Text=result.Message+(result.Confirmed?"。如果 ChatGPT 已自动打开，可以直接使用。":" 可稍后重新检查。");
                confirmed=result.Confirmed;
                if(confirmed)ShowOfficialDesktopInstallerCompletion(dialog,check,browser,close,finish!=null);
            }
            catch(Exception ex){if(!token.IsCancellationRequested)message.Text="无法核对桌面版版本。"+DesktopLocalization.ExceptionText(ex);}
            finally{if(!token.IsCancellationRequested)check.IsEnabled=!confirmed;}
        };
        check=Button("重新检查",async()=>await checkResult(false),true);
        check.IsEnabled=false;
        actions.Children.Add(check);
        browser=Button("用浏览器下载",()=>Open(OfficialDesktopInstaller.Url),false);
        browser.Visibility=Visibility.Collapsed;
        actions.Children.Add(browser);
        close=Button("关闭",()=>Motion.Close(dialog,confirmed,preview),false);
        actions.Children.Add(close);

        dialog.Loaded+=async(s,e)=>{
            if(preview)return;
            string directory=Path.Combine(Path.GetTempPath(),"CodexInitKitOfficialInstaller-"+Guid.NewGuid().ToString("N"));
            string installer=Path.Combine(directory,"ChatGPT Installer.exe");
            try{
                int proxyPort=Port();
                string proxyAddress=ProxyHost();
                if(before==null)before=await Task.Run(()=>OfficialDesktopInstaller.InstalledVersion());
                if(finish==null){
                    var latest=await findAlreadyCurrent();
                    if(token.IsCancellationRequested)return;
                    if(latest!=null){showAlreadyCurrent(latest);return;}
                }
                message.Text="正在下载并核验官网安装器…";
                await Task.Run(()=>{
                    Directory.CreateDirectory(directory);
                    OfficialDesktopInstaller.Download(installer,proxyPort,proxyAddress);
                });
                if(!dialog.IsVisible)return;
                using(var process=Process.Start(new ProcessStartInfo(installer){UseShellExecute=true})){
                    if(process==null)throw new IOException("Windows 没有打开安装器。");
                    message.Text="请在官方安装器中点「更新」。安装器退出后会自动核对版本。";
                    await Task.Run(()=>process.WaitForExit());
                }
            }catch(Exception ex){
                if(dialog.IsVisible&&!token.IsCancellationRequested){
                    message.Text="未能打开官网安装器。"+DesktopLocalization.ExceptionText(ex);
                    browser.Visibility=Visibility.Visible;
                    check.IsEnabled=before!=null;
                }
                return;
            }finally{
                try{OfficialDesktopInstaller.Cleanup(directory);}
                catch(IOException ex){RecordUiError(ex,false);}
                catch(UnauthorizedAccessException ex){RecordUiError(ex,false);}
            }
            if(dialog.IsVisible)await checkResult(true);
        };
        return dialog;
    }

    void ShowOfficialDesktopInstallerCompletion(Window dialog,Button check,Button browser,Button close,bool initialization){
        dialog.Title=!initialization?"桌面版原生CLI更新已完成":initializationState=="complete"
            ?"初始化与更新已完成":"桌面版已更新，部分项目待处理";
        check.Visibility=Visibility.Collapsed;
        browser.Visibility=Visibility.Collapsed;
        close.Background=MorandiTheme.Primary;
        close.Foreground=MorandiTheme.OnPrimary;
        close.IsDefault=true;
    }

    async Task<string> FinishInitializationDesktopUpdate(OfficialDesktopInstaller.Result update,CancellationToken token){
        var report=initializationDesktopReport;
        var options=lastInitializationOptions;
        var checks=preview?new Dictionary<string,string>():await Task.Run(()=>CheckUpdatedDesktop(options),token);
        if(token.IsCancellationRequested)return "";
        var desktop=initializationProgress.Stages.First(x=>x.Id=="desktop");
        desktop.State="complete";desktop.Detail=update.Message;
        foreach(var stage in initializationProgress.Stages){
            string warning;
            if(stage.State!="complete"||!checks.TryGetValue(stage.Id,out warning))continue;
            stage.State="incomplete";stage.Detail=warning;
        }
        var stages=initializationProgress.Stages.ToArray();
        var summary=String.Join("\n",stages.Select(x=>x.Title+"："+x.Detail));
        var outcome=stages.All(x=>x.State=="complete"||x.State=="skipped")?"complete":"partial";
        report["desktopInstallerVersion"]="";report["desktopUpdatePending"]=false;
        report["state"]=outcome;report["summary"]=summary;
        report["steps"]=stages.Select(x=>new DesktopStageResult{stageId=x.Id,name=x.Title,state=x.State,message=x.Detail}).ToArray();
        var json=Core.Json.Serialize(report);
        if(!preview){
            try{
                File.AppendAllText(lastLog,Environment.NewLine+"@@INIT_RESULT@@"+json+Environment.NewLine,new UTF8Encoding(false));
                ReadLog();
                var session=Core.Value(report,"session","");
                if(session.Length>0)NativeData.Write(Path.Combine(session,"Desktop_Result.json"),json);
            }catch(Exception ex){RecordUiError(ex,false);}
        }
        initializationProgress.Outcome=outcome;initializationProgress.Summary=summary;initializationProgress.Ended=DateTime.UtcNow;
        initializationSummary=summary;initializationState=outcome;
        RecoverInitializationResult(outcome=="complete"?0:2,"",false);
        FinishRecord(outcome,summary);
        banner.Text=outcome=="complete"?"初始化与更新已完成":"桌面版已更新 · 有项目需要检查";
        if(page=="初始化")Navigate(page);
        return outcome=="complete"?"ChatGPT 已自动打开时，可以直接使用。":"有组件仍需检查，详细状态已显示在结果页。";
    }

    static Dictionary<string,string> CheckUpdatedDesktop(Dictionary<string,object> options){
        var checks=new Dictionary<string,string>();
        var paths=NativePaths.Current();
        var services=new NativeServices{Desktop=new WindowsNativeDesktop()};
        try{new NativeDesktopComponents(paths,services,options,0,line=>{}).NativeCli(services.Desktop.Discover());}
        catch(Exception ex){checks["cli"]="新版桌面原生 CLI 未通过检查："+DesktopLocalization.ExceptionText(ex);}
        bool cua=(bool)options["cuaRepair"],browser=(bool)options["browserRepair"];
        if(cua||browser){
            string warning=null;
            try{if(new NativeDesktopBrowser(paths,services,line=>{}).RequiresChange())warning="新版的电脑操作组件需要修复，可保存工作后在「连接与修复」里处理。";}
            catch(Exception ex){warning="暂未核对新版的电脑操作组件："+DesktopLocalization.ExceptionText(ex);}
            if(warning!=null){if(cua)checks["base"]=warning;if(browser)checks["browser"]=warning;}
        }
        return checks;
    }
}
}
