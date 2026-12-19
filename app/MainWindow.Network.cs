using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace CodexKit {
public partial class MainWindow {
    readonly ActivityIndicator operationActivity=new ActivityIndicator{Width=15,Height=15,Margin=new Thickness(0,0,7,0)};
    Dictionary<string,object> modelNetworkReport;
    const string UninstallRelayLabel="卸载远控转发服务";
    internal const string RemoteRelayPurpose="用于从手机、其他电脑或 Dot 远程操作这台电脑上的 Codex。开启后，相关远控连接会使用当前选择的代理。";
    string relayPreferenceRoot;
    Func<RelayStatus> readRelayStatus=RemoteRelayService.ReadStatus;
    RelayStatus relayStatus=new RelayStatus();
    bool loadingRelayChoice;

    void RefreshRelayChoice(){
        try { relayStatus=readRelayStatus(); }
        catch(Exception ex){relayStatus=new RelayStatus{CanEnable=false,Text="无法读取转发状态："+ex.Message};}
        if(relayPreferenceRoot==null)return;
        loadingRelayChoice=true;
        try {
            remoteRelay.IsChecked=proxyEnabled.IsChecked==true && (relayStatus.CanEnable || relayStatus.Installed)
                && RelayPreference.Load(relayPreferenceRoot,relayStatus.Installed);
        }catch(Exception ex){
            remoteRelay.IsChecked=false;
            banner.Text="无法读取远控转发选项："+DesktopLocalization.ExceptionText(ex);
        }finally{loadingRelayChoice=false;}
    }

    void RememberRelayChoice(object sender,RoutedEventArgs e){
        if(loadingRelayChoice || relayPreferenceRoot==null || proxyEnabled.IsChecked!=true)return;
        try { RelayPreference.Save(relayPreferenceRoot,remoteRelay.IsChecked==true,relayStatus.Installed); }
        catch(Exception ex){banner.Text="远控转发选项未保存："+DesktopLocalization.ExceptionText(ex);}
    }

    Button UninstallRelayButton(){
        var button=Button(UninstallRelayLabel,async()=>await Run("relay-disable",UninstallRelayLabel,true,null,
            "停止并卸载 CodexInitKitRelay，删除服务程序并清理本工具添加的 chatgpt.com hosts 映射。转发中的连接会断开，下次初始化默认不勾选远控转发。"),false);
        button.IsEnabled=relayStatus.CanRemove && !busy;
        button.ToolTip=relayStatus.CanRemove?"移除本工具的转发服务和 hosts 映射。":relayStatus.Text;
        return button;
    }

    void ConnectionOverview(){
        subtitle.Text=preview?"设计预览 · 检查已保存配置与连接状态。":"检查已保存配置与连接状态。";
        var proxy=Card("代理配置","选择代理预设或输入自定义 IP 和端口。该地址同时供 Codex 和远控转发使用。");proxy.Children.Add(proxyEnabled);proxy.Children.Add(ProxyPortRow());proxy.Children.Add(proxyPortNotice);proxy.Children.Add(T("代理 IP（留空为 127.0.0.1）",12,MutedBrush));proxy.Children.Add(proxyHost);Row(proxy,Button("保存代理配置",async()=>await Run("proxy","保存代理配置",true),true));
        proxy.Children.Add(T("代理会保存到 Codex 和当前 Windows 用户。请保存工作并重新打开 Codex，让新连接使用这个地址。",12,MutedBrush));
        var remote=Card("远控转发","开启时直接使用上方当前选中的代理 IP 和端口。");
        RefreshRelayChoice();
        remote.Children.Add(T(RemoteRelayPurpose,12,MutedBrush));
        Pair(remote,"转发状态",relayStatus.Text);
        remote.Children.Add(T("开启需要管理员授权。Windows 服务随系统启动，退出工具后继续运行。使用系统 hosts 解析 chatgpt.com 的程序都会连到本机 127.0.0.2:443。转发开启期间，保存新代理并完成授权后，新连接使用新地址。",12,MutedBrush));
        if(relayStatus.CanEnable)
            Row(remote,Button("开启远控转发",async()=>await Run("relay-enable","开启远控转发",true),true),UninstallRelayButton());
        else Row(remote,UninstallRelayButton());
        var model=Card("已保存配置的模型检查","保存代理后，可在这里测试 Codex 能否连接模型。");
        Pair(model,"检查结果",Core.Value(modelNetworkReport,"modelState","尚未检查"));if(modelNetworkReport!=null){Pair(model,"配置文件",Core.Value(modelNetworkReport,"configurationPath",""));Pair(model,"代理来源",Core.Value(modelNetworkReport,"savedConfiguration",""));Pair(model,"运行时策略",Core.Value(modelNetworkReport,"proxyPolicy",""));}
        Row(model,Button("检查已保存的模型线路",async()=>await CheckModelNetwork(),true),Button("查看检查日志",()=>Navigate("日志"),false));
        var scope=Card("浏览器与 Work","这些连接分别使用各自的网络路径。");
        Pair(scope,"Work 本机连接","在 Work 的电脑列表中查看这台电脑是否在线。");
        Pair(scope,"桌面应用与浏览器","桌面应用和浏览器可以分别检查。要验证网页操作，请先检查浏览器组件，再在对话里打开网页。");
        Row(scope,Button("检查浏览器组件",()=>{repairTab=1;Navigate("连接与修复");},false));scope.Children.Add(T("电脑名称与允许控制在 Codex/Work 中直接设置。",12,MutedBrush));
        var diagnostic=Card("诊断助手","CLI 或其他组件异常时，可进一步查看诊断建议。");diagnostic.Children.Add(T(diagnosticAdvice.Length>0?diagnosticAdvice:"诊断只读取状态，不自动执行修复。",12,MutedBrush));Row(diagnostic,Button("开始诊断",async()=>await Run("doctor","诊断助手",false),false),Button("查看详细日志",()=>Navigate("日志"),false));
    }
    async Task CheckModelNetwork(){var cli=Core.Value(status,"currentCliPath","");if(String.IsNullOrWhiteSpace(cli)){var install=Core.Value(status,"desktopInstallLocation","");if(install.Length>0)cli=Path.Combine(install,"app","resources","codex.exe");}await Run("model-network-check","检查已保存的模型线路",false,new Dictionary<string,object>{{"modelCliPath",cli}});}
}
}
