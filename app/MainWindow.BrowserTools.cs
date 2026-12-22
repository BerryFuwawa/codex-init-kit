using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CodexKit {
public partial class MainWindow {
    const string PlaywrightDescription="微软官方开源工具，为 Codex 提供网页操作工具，可点击、填表和读取结果。";
    const string ChromeDevToolsDescription="Google Chrome 团队官方开源工具。为 Codex 提供 Chrome 调试工具，可查看网页报错、网络请求和加载性能。";
    const string PlaywrightExtensionStore="https://chromewebstore.google.com/detail/playwright-extension/mmlmfjhmonkocbjadbfplnigmagldckm";
    const string PlaywrightExtensionTitle="设置 Playwright 浏览器";
    const string FirefoxDownloadTitle="下载 Playwright 专用 Firefox";
    static readonly KeyValuePair<string,string>[] PlaywrightBrowsers={
        new KeyValuePair<string,string>("chrome","Chrome"),
        new KeyValuePair<string,string>("msedge","Edge"),
        new KeyValuePair<string,string>("firefox","Firefox")
    };
    readonly CheckBox playwrightCli=new CheckBox(),chromeDevToolsMcp=new CheckBox();
    BrowserToolInstallation playwrightInstallation,chromeInstallation;
    bool playwrightRulesPending;
    internal Func<NativeBrowserTools> InspectBrowserTools;
    bool browserToolsPreview;
    bool previewFirefoxReady;
    string previewPreferredBrowser="";
    readonly HashSet<string> previewVerifiedPlaywrightBrowsers=new HashSet<string>();
    bool previewPlaywrightVerificationSucceeds=true,previewManageChromeTabs=true;

    void ConfigureFeatureHints(){
        foreach(var choice in new[]{playwrightCli,chromeDevToolsMcp}){
            choice.Style=(Style)Resources["KitCheck"];
            choice.IsChecked=false;
        }
        playwrightCli.Content="Playwright CLI";
        chromeDevToolsMcp.Content="Chrome DevTools MCP";
        SetFeatureHint(folderManagement,"在选中的工作盘上创建目录，供 Codex 存放新任务和项目。");
        SetFeatureHint(antiOverDefense,"为 Codex 写入工作规则，避免为实际用不到的情况增加复杂度。");
        SetFeatureHint(workJournal,"让 Codex 主动记录关键进度、证据、等待项和下一步，换对话后也能接着做。");
        SetFeatureHint(commandLineFirst,"有合适的命令行工具时，让 Codex 优先使用并检查结果。");
        SetFeatureHint(openSourceReference,"开发新功能时，Codex 会参考 GitHub 上的类似做法，再决定使用现成工具、借鉴思路或自行实现。");
        SetFeatureHint(memories,"允许 Codex 生成和使用本地记忆。关闭时保留已有记忆文件。");
        SetFeatureHint(guard,"检查和修复 Codex CLI 的启动入口，并安装登录时的维护任务。");
        SetFeatureHint(cuaRepair,"检查电脑操作组件，并在组件缺失或损坏时修复。");
        SetFeatureHint(browserRepair,"检查现有 Codex 浏览器组件，必要时恢复官方文件。");
        SetFeatureHint(officialCliUpdate,"检查并更新官方独立 Codex CLI。");
        SetFeatureHint(officialCliAutoUpdate,"登录 Windows 后在后台更新官方独立 CLI。Codex 正在运行时稍后再试。");
        SetFeatureHint(desktopUpdate,"通过 Microsoft Store 更新 Codex 桌面版及自带的 CLI。");
        SetFeatureHint(subagents,"允许父模型把可并行的任务分给子代理。可自动指派，也可指定子模型与思考强度。");
        SetFeatureHint(playwrightCli,"适合点击、填表和读取页面。可独立启动 Chrome、Edge 或 Firefox，也可通过扩展接入已有的 Chrome 或 Edge 标签页。");
        SetFeatureHint(chromeDevToolsMcp,"适合排查 Chrome 网页报错、网络请求和加载性能。按需打开独立 Chrome 窗口，无需安装浏览器扩展。");
    }

    void SetFeatureHint(FrameworkElement choice,string detail){
        choice.ToolTip=new ToolTip{
            Style=(Style)Resources["KitFeatureHint"],
            Content=new TextBlock{
                Text=detail,FontFamily=FontFamily,FontSize=12,Foreground=TextBrush,
                MaxWidth=300,TextWrapping=TextWrapping.Wrap,LineHeight=19
            }
        };
        ToolTipService.SetInitialShowDelay(choice,350);
        ToolTipService.SetShowDuration(choice,14000);
        System.Windows.Automation.AutomationProperties.SetHelpText(choice,detail);
    }

    static void AddFeatureChoice(StackPanel panel,CheckBox choice,string description,bool separator=false){
        var prior=choice.Parent as Panel;
        if(prior!=null)prior.Children.Remove(choice);
        if(separator)panel.Children.Add(new Border{Height=1,Background=MorandiTheme.Border,Margin=new Thickness(0,2,0,3)});
        panel.Children.Add(choice);
        var note=T(description,12,MutedBrush);
        note.Margin=new Thickness(28,0,0,8);
        panel.Children.Add(note);
    }

    void ReadBrowserToolInstallations(){
        if(preview&&InspectBrowserTools==null)return;
        var tools=BrowserToolInspector();
        playwrightInstallation=ReadInstallation(tools.PlaywrightInstallation,"Playwright CLI");
        playwrightRulesPending=playwrightInstallation==BrowserToolInstallation.Managed
            &&tools.PlaywrightRulesNeedUpdate();
        chromeInstallation=ReadInstallation(tools.ChromeInstallation,"Chrome DevTools MCP");
    }

    BrowserToolInstallation ReadInstallation(Func<BrowserToolInstallation> read,string name){
        try{return read();}
        catch(Exception ex){
            if(page=="初始化"&&configurationTab==1)banner.Text=name+" 安装状态未能读取："+DesktopLocalization.ExceptionText(ex);
            return BrowserToolInstallation.None;
        }
    }

    void AddBrowserToolChoice(StackPanel panel,CheckBox choice,string description,BrowserToolInstallation installation,bool playwright){
        if(installation==BrowserToolInstallation.None){
            AddFeatureChoice(panel,choice,description,true);
            return;
        }
        choice.IsChecked=false;
        panel.Children.Add(new Border{Height=1,Background=MorandiTheme.Border,Margin=new Thickness(0,2,0,3)});
        var row=new Grid{Margin=new Thickness(0,3,0,6)};
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        var main=new StackPanel();
        var header=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,1,0,5),Background=Brushes.Transparent};
        var state=T("已安装",11,B("#C6D6C8"));state.Margin=new Thickness(0);
        header.Children.Add(new Border{Child=state,Background=B("#40564E"),CornerRadius=new CornerRadius(6),Padding=new Thickness(6,3,6,3),
            Margin=new Thickness(0,0,8,0),VerticalAlignment=VerticalAlignment.Center});
        var label=T(Convert.ToString(choice.Content),13,TextBrush);
        label.Margin=new Thickness(0);
        label.VerticalAlignment=VerticalAlignment.Center;
        header.Children.Add(label);
        SetFeatureHint(header,System.Windows.Automation.AutomationProperties.GetHelpText(choice));
        main.Children.Add(header);
        var note=T(description,12,MutedBrush);note.Margin=new Thickness(0,0,10,0);
        main.Children.Add(note);
        row.Children.Add(main);

        var button=Button("卸载",async()=>await RemoveBrowserTool(playwright),false);
        button.Name=playwright?"RemovePlaywrightCli":"RemoveChromeDevToolsMcp";
        button.HorizontalAlignment=HorizontalAlignment.Right;
        button.VerticalAlignment=VerticalAlignment.Center;
        button.Margin=new Thickness(9,0,0,0);
        button.Background=MorandiTheme.Danger;
        button.Foreground=Brushes.White;
        button.IsEnabled=CanRemoveBrowserTool(button.Name);
        System.Windows.Automation.AutomationProperties.SetName(button,"卸载 "+label.Text);
        if(playwright&&installation==BrowserToolInstallation.External)
            button.ToolTip="由其他方式安装，请使用原安装方式卸载。";
        ToolTipService.SetShowOnDisabled(button,true);
        var rowActions=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        if(playwright&&installation==BrowserToolInstallation.Managed){
            var setup=Button("浏览器设置",()=>{if(!busy)CreatePlaywrightExtensionDialog(false).ShowDialog();},false);
            setup.Tag=UiIcons.For("浏览器");
            setup.Name="SetUpPlaywrightBrowsers";
            setup.Margin=new Thickness(0);
            rowActions.Children.Add(setup);
        }
        rowActions.Children.Add(button);
        Grid.SetColumn(rowActions,1);
        row.Children.Add(rowActions);
        panel.Children.Add(row);
    }

    bool CanRemoveBrowserTool(string buttonName){
        return !busy&&(buttonName=="RemovePlaywrightCli"?playwrightInstallation==BrowserToolInstallation.Managed:chromeInstallation!=BrowserToolInstallation.None);
    }

    async Task RemoveBrowserTool(bool playwright){
        if(busy)return;
        var title=playwright?"卸载 Playwright CLI":"卸载 Chrome DevTools MCP";
        bool external=!playwright&&chromeInstallation==BrowserToolInstallation.External;
        var impact=playwright
            ?"移除 Init Kit 安装的 Playwright CLI、Codex 技能和已下载的专用浏览器。日常浏览器、扩展和登录状态会保留。"
            :external?"从 Codex 移除 Chrome DevTools MCP 配置。外部安装的组件和 Chrome 会保留。"
            :"移除 Init Kit 安装的 Chrome DevTools MCP 组件和 Codex 配置。Chrome 和其他 MCP 服务会保留。";
        if(browserToolsPreview){
            if(Confirm(title,impact)){
                if(playwright){playwrightInstallation=BrowserToolInstallation.None;previewFirefoxReady=false;previewPreferredBrowser="";}
                else chromeInstallation=BrowserToolInstallation.None;
                banner.Text=title+" · 预览完成";
            }
        }else await Run(playwright?NativeBrowserTools.RemovePlaywrightOperation:NativeBrowserTools.RemoveChromeDevToolsOperation,title,true,null,impact);
        if(page=="初始化"&&wizard==0)Navigate("初始化");
    }

    internal void OpenBrowserToolsPreview(){
        if(!preview)throw new InvalidOperationException("浏览器工具预览需要在预览模式下运行。");
        browserToolsPreview=true;
        Title="Codex Init Kit · 浏览器工具预览";
        Width=1120;
        Height=960;
        remoteRelay.IsChecked=false;
        status=new Dictionary<string,object>{
            {"configProxy","未配置 HTTP 代理"},{"configModel",Core.DefaultParentModel},{"configEffort",Core.DefaultParentEffort}
        };
        LaunchCodexDesktop=()=>{banner.Text="浏览器工具预览 · 启动 Codex 按钮演示完成";};
        configurationTab=1;
        banner.Text="浏览器工具预览 · 不会修改 Codex 配置";
        updateStatus.Text="本地预览";
        Navigate("初始化");
    }

    string BrowserToolsSelection(){
        var selected=new List<string>();
        foreach(var tool in new[]{new{Choice=playwrightCli,Installation=playwrightInstallation},new{Choice=chromeDevToolsMcp,Installation=chromeInstallation}}){
            if(tool.Choice==playwrightCli&&playwrightRulesPending)selected.Add("Playwright CLI（更新使用规则）");
            else if(tool.Installation!=BrowserToolInstallation.None)selected.Add(tool.Choice.Content+"（已安装）");
            else if(tool.Choice.IsChecked==true)selected.Add(Convert.ToString(tool.Choice.Content));
        }
        var labels=String.Join("、",selected);
        return labels.Length>0?labels:"跳过";
    }

    bool PlaywrightEnabledForReview(){
        return playwrightCli.IsChecked==true||playwrightInstallation==BrowserToolInstallation.Managed;
    }

    bool PlaywrightNeedsBrowserChoice(){
        if(!PlaywrightEnabledForReview())return false;
        var browser=ReadPlaywrightBrowserChoice();
        if(browser.Length==0)return true;
        if(!PlaywrightCredentials.UsesExtension(browser))return false;
        try{return !PlaywrightTokenVerified(browser);}
        catch(System.ComponentModel.Win32Exception){return true;}
    }

    bool PlaywrightTokenVerified(string browser){
        return preview?previewVerifiedPlaywrightBrowsers.Contains(browser):PlaywrightCredentials.ReadVerified(browser)!=null;
    }

    string ReadPlaywrightBrowserChoice(){
        return preview&&InspectBrowserTools==null?previewPreferredBrowser:BrowserToolInspector().PlaywrightPreferredBrowser();
    }

    void ResetBrowserToolPreviewStages(){
        initializationProgress.Reset(Options(),guard.IsChecked==true);
        initializationState="";
        initializationSummary="";
        wizard=2;
    }

    async Task PreviewBrowserToolInitialization(){
        busy=true;
        activeOperation="initialize";
        Window checking=null;
        bool checkingFinished=false;
        try{
            ResetBrowserToolPreviewStages();
            if(IsVisible){
                checking=CreatePreflightDialog();
                checking.Closing+=(s,e)=>e.Cancel=!checkingFinished;
                checking.Show();
                IsEnabled=false;
            }
            await Task.Delay(750);
            checkingFinished=true;
            if(checking!=null){
                checking.Close();
                checking=null;
                IsEnabled=true;
            }
            Navigate("初始化");
            foreach(var stage in initializationProgress.Stages){
                stage.State="running";
                UpdateStageView();
                await Task.Delay(115);
                stage.State="complete";
            }
            initializationProgress.Ended=DateTime.UtcNow;
            initializationState="complete";
        }finally{
            checkingFinished=true;
            if(checking!=null)checking.Close();
            IsEnabled=true;
            busy=false;
            activeOperation="";
        }
        Navigate("初始化");
        ShowInitializationResult(0,"",false,browserRepair.IsChecked==true);
        if(playwrightCli.IsChecked==true)playwrightInstallation=BrowserToolInstallation.Managed;
        if(chromeDevToolsMcp.IsChecked==true)chromeInstallation=BrowserToolInstallation.Managed;
    }

    Window CreatePlaywrightExtensionDialog(bool duringInitialization=true,bool requiredForReview=false){
        TextBlock note;
        WrapPanel actions;
        var saved=ReadPlaywrightBrowserChoice();
        RadioButton[] browsers;
        TextBlock preferenceStatus;
        var preference=PlaywrightBrowserChoices(saved,out browsers,out preferenceStatus);
        var setup=new WrapPanel{Margin=new Thickness(0,0,0,6)};
        var browserSettings=new StackPanel();
        browserSettings.Children.Add(setup);
        browserSettings.Children.Add(PlaywrightSettingsDivider());
        browserSettings.Children.Add(preference);
        var manage=new CheckBox{Name="ManageChromeTabs",Style=(Style)Resources["KitCheck"],
            Content="智能管理浏览器标签页",Margin=new Thickness(0,8,0,3),
            IsChecked=preview&&InspectBrowserTools==null?previewManageChromeTabs:BrowserToolInspector().ManageChromeTabs};
        var tabOptions=new StackPanel();
        tabOptions.Children.Add(manage);
        tabOptions.Children.Add(T("优先复用 Chrome 原网页，减少重复打开。断线恢复可能需要你确认授权。",12,MutedBrush));
        preference.Children.Add(tabOptions);
        var tokenBox=new PasswordBox{
            Name="PlaywrightToken",Style=(Style)Resources["KitPasswordInput"],MaxLength=560
        };
        System.Windows.Automation.AutomationProperties.SetName(tokenBox,"令牌 / Token 填写");
        var tokenSection=new StackPanel{Margin=new Thickness(0,2,0,4),Visibility=Visibility.Collapsed};
        tokenSection.Children.Add(PlaywrightSettingsDivider());
        var tokenHeading=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,0,0,5)};
        var tokenTitle=T("令牌 / Token 填写",13,TextBrush);
        tokenTitle.VerticalAlignment=VerticalAlignment.Center;
        tokenTitle.Margin=new Thickness(0);
        tokenHeading.Children.Add(tokenTitle);
        tokenSection.Children.Add(tokenHeading);
        tokenSection.Children.Add(T("点击「Playwright Extension」图标，复制 Token 并粘贴到下方。",12,MutedBrush));
        tokenSection.Children.Add(tokenBox);
        var tokenActions=new WrapPanel{Margin=new Thickness(0,4,0,0)};
        var tokenStatus=T("",12,MutedBrush);
        tokenSection.Children.Add(tokenActions);
        tokenSection.Children.Add(tokenStatus);
        browserSettings.Children.Add(tokenSection);
        var canPrepareFirefox=duringInitialization||playwrightInstallation==BrowserToolInstallation.Managed;
        var setupHint="Chrome 和 Edge 可安装扩展来操作已打开的网页。"+
            (canPrepareFirefox?"使用 Firefox 需要先下载 Playwright 专用版。":"可以先选择 Firefox，完成初始化后再下载专用版。");
        var dialog=CreateMessageDialog(PlaywrightExtensionTitle,setupHint,out note,out actions,browserSettings,435);
        var tokenHelp=Button("帮助我",()=>PresentResultDialog(CreatePlaywrightTokenHelp(dialog)),false);
        tokenHelp.Tag=null;
        tokenHelp.FontSize=12;
        tokenHelp.Height=26;
        tokenHelp.Padding=new Thickness(9,2,9,2);
        tokenHelp.Margin=new Thickness(9,0,0,0);
        tokenHelp.VerticalAlignment=VerticalAlignment.Center;
        tokenHeading.Children.Add(tokenHelp);
        bool downloading=false,verifying=false,tokenTyped=false;
        dialog.Closing+=(s,e)=>{e.Cancel=downloading||verifying;if(!e.Cancel)tokenBox.Clear();};
        dialog.PreviewKeyDown+=(s,e)=>{
            if(e.Key!=System.Windows.Input.Key.Escape)return;
            e.Handled=true;
            if(!downloading&&!verifying)Motion.Close(dialog,false,preview);
        };
        foreach(var browser in new[]{"Chrome","Edge"}){
            var button=Button(browser+" 扩展",()=>OpenPlaywrightExtensionStore(browser,note),false);
            StylePlaywrightBrowserButton(button,browser+" 扩展");
            setup.Children.Add(button);
        }
        var firefox=Button("准备 Firefox",async()=>{
            if(downloading)return;
            var tools=BrowserToolInspector();
            bool alreadyDownloaded=preview?previewFirefoxReady:tools.PlaywrightFirefoxDownloaded();
            if(preview?previewFirefoxReady:tools.PlaywrightFirefoxReady()){
                note.Text="Playwright 专用 Firefox 已就绪。可在 Codex 中选择 Firefox 使用。";
                note.Foreground=MutedBrush;
                return;
            }
            if(!alreadyDownloaded&&CreateFirefoxDownloadConfirmation(dialog).ShowDialog()!=true)return;
            downloading=true;
            actions.IsEnabled=false;
            setup.IsEnabled=false;
            preference.IsEnabled=false;
            note.Foreground=MutedBrush;
            note.Text=alreadyDownloaded?"正在核对 Playwright 专用 Firefox…":"正在下载 Playwright 专用 Firefox…";
            try{
                if(preview){await Task.Delay(200);previewFirefoxReady=true;}
                else await Run(NativeBrowserTools.InstallFirefoxOperation,FirefoxDownloadTitle,false);
                if(preview?previewFirefoxReady:tools.PlaywrightFirefoxReady()){
                    note.Text="Playwright 专用 Firefox 已就绪。可在 Codex 中选择 Firefox 使用。";
                }else{
                    note.Text="Firefox 未准备完成。可查看执行日志后重试，或直接继续。";
                    note.Foreground=MorandiTheme.Warning;
                }
            }finally{
                downloading=false;
                actions.IsEnabled=true;
                setup.IsEnabled=true;
                preference.IsEnabled=true;
            }
        },false);
        StylePlaywrightBrowserButton(firefox,"准备 Firefox");
        firefox.IsEnabled=canPrepareFirefox;
        setup.Children.Add(firefox);
        if(requiredForReview&&playwrightInstallation==BrowserToolInstallation.None&&playwrightCli.IsChecked==true){
            actions.Children.Add(Button("本次不安装",()=>{
                playwrightCli.IsChecked=false;
                banner.Text="本次不安装 Playwright CLI，其他选择已保留。";
                Motion.Close(dialog,false,preview);
            },false));
        }
        var close=Button("关闭",()=>Motion.Close(dialog,false,preview),!duringInitialization);
        actions.Children.Add(close);
        var next=Button(duringInitialization?"下一步":"保存并关闭",()=>{
            var choice=browsers.SingleOrDefault(item=>item.IsChecked==true);
            if(choice==null)return;
            var value=(string)choice.Tag;
            try{
                if(value!=saved){
                    if(preview&&InspectBrowserTools==null)previewPreferredBrowser=value;
                    else BrowserToolInspector().SavePlaywrightPreferredBrowser(value);
                }
                if(value=="chrome"){
                    if(preview&&InspectBrowserTools==null)previewManageChromeTabs=manage.IsChecked==true;
                    else BrowserToolInspector().ManageChromeTabs=manage.IsChecked==true;
                }
                Motion.Close(dialog,true,preview);
            }catch(Exception ex){
                preferenceStatus.Text="浏览器偏好未保存。"+DesktopLocalization.ExceptionText(ex);
                preferenceStatus.Foreground=MorandiTheme.Warning;
            }
        },true);
        next.IsDefault=true;
        next.Margin=new Thickness(8,4,0,4);
        Func<string> selected=()=>browsers.Where(item=>item.IsChecked==true).Select(item=>(string)item.Tag).FirstOrDefault()??"";
        Action<bool> updateNext=verified=>{
            var browser=selected();
            bool needsToken=PlaywrightCredentials.UsesExtension(browser);
            next.IsEnabled=!verifying&&browser.Length>0&&(!needsToken||!tokenTyped&&verified);
            if(!duringInitialization){
                close.Visibility=next.IsEnabled?Visibility.Collapsed:Visibility.Visible;
                next.Visibility=next.IsEnabled?Visibility.Visible:Visibility.Collapsed;
            }
            if(requiredForReview){
                preferenceStatus.Text=browser.Length==0?"请选择首选浏览器。使用 Chrome 或 Edge 还需验证连接。"
                    :needsToken&&!verified?"「关闭」只返回模型设置，再点「查看变更」仍需验证连接。"
                    :"点击「保存并关闭」，再点「查看变更」。";
                preferenceStatus.Foreground=browser.Length==0?MorandiTheme.Warning:MutedBrush;
            }
        };
        var verify=Button("验证连接",async()=>{
            var browser=selected();
            if(verifying||!PlaywrightCredentials.UsesExtension(browser))return;
            bool verified=false;
            try{
                var token=tokenTyped?PlaywrightCredentials.ParseCopiedToken(tokenBox.Password):preview?null:PlaywrightCredentials.Read(browser);
                if(!PlaywrightCredentials.IsToken(token)){
                    tokenStatus.Text="请先粘贴扩展中的令牌。";
                    tokenStatus.Foreground=MorandiTheme.Warning;
                    return;
                }
                verifying=true;
                updateNext(false);
                actions.IsEnabled=setup.IsEnabled=preference.IsEnabled=tokenSection.IsEnabled=false;
                tokenStatus.Foreground=MutedBrush;
                tokenStatus.Text="正在验证连接…";
                if(preview){
                    previewVerifiedPlaywrightBrowsers.Remove(browser);
                    verified=previewPlaywrightVerificationSucceeds;
                    if(verified)previewVerifiedPlaywrightBrowsers.Add(browser);
                }
                else{
                    var options=Core.NormalizeOptions(ProxyOptions());
                    var currentPort=Port();
                    verified=await Task.Run(()=>{
                        var paths=CodexKit.Native.NativePaths.Current();
                        var services=NativeDesktopWorker.Services(paths,options,currentPort,line=>{});
                        var proxy=NativeDesktopWorkflow.Options(options,currentPort).ProxyUrl;
                        PlaywrightCredentials.RequireVerification(browser);
                        if(new NativeBrowserTools(paths,services,proxy).VerifyPlaywrightConnection(browser,token)!=0)return false;
                        PlaywrightCredentials.Save(browser,token);
                        return true;
                    });
                }
                if(verified){tokenBox.Clear();tokenTyped=false;}
                tokenStatus.Text=verified?"✓ 连接已验证 · 令牌已保存":"连接未通过，请核对所选浏览器、扩展与令牌后重试。";
                tokenStatus.Foreground=verified?MorandiTheme.Success:MorandiTheme.Warning;
            }catch(Exception){
                tokenStatus.Text="验证未完成，请检查扩展及 Windows 凭据管理器后重试。";
                tokenStatus.Foreground=MorandiTheme.Warning;
            }finally{
                verifying=false;
                actions.IsEnabled=setup.IsEnabled=preference.IsEnabled=tokenSection.IsEnabled=true;
                updateNext(verified);
            }
        },false);
        tokenActions.Children.Add(verify);
        Action updateTokenSection=()=>{
            var browser=selected();
            tabOptions.Visibility=browser=="chrome"?Visibility.Visible:Visibility.Collapsed;
            bool applies=PlaywrightCredentials.UsesExtension(browser);
            tokenSection.Visibility=applies?Visibility.Visible:Visibility.Collapsed;
            bool verified=false;
            try{verified=applies&&!tokenTyped&&PlaywrightTokenVerified(browser);}
            catch(Exception){tokenStatus.Text="无法读取 Windows 凭据，请重新验证连接。";tokenStatus.Foreground=MorandiTheme.Warning;updateNext(false);return;}
            tokenStatus.Text=verified?"✓ 连接已验证 · 令牌已保存":applies?"令牌保存在本机 Windows 凭据管理器。":"";
            tokenStatus.Foreground=verified?MorandiTheme.Success:MutedBrush;
            updateNext(verified);
        };
        tokenBox.PasswordChanged+=(s,e)=>{
            using(var password=tokenBox.SecurePassword)tokenTyped=password.Length>0;
            if(!verifying)updateTokenSection();
        };
        foreach(var browser in browsers)browser.Checked+=(s,e)=>{
            tokenBox.Clear();
            updateTokenSection();
        };
        updateTokenSection();
        actions.Children.Add(next);
        return dialog;
    }

    Window CreatePlaywrightTokenHelp(Window owner){
        var steps=new StackPanel();
        AddPlaywrightTokenHelpStep(steps,"第1步：点开浏览器扩展，直接点「Playwright Extension」图标。",
            "Extension","浏览器扩展菜单中的 Playwright Extension。");
        AddPlaywrightTokenHelpStep(steps,"第2步：在 Token 区域点右侧复制按钮，再粘贴到 Init Kit。",
            "Copy","Token 区域右侧的复制按钮用红框标出。");
        TextBlock empty;
        WrapPanel actions;
        var help=CreateMessageDialog("获取 Playwright 令牌","",out empty,out actions,steps,500);
        empty.Visibility=Visibility.Collapsed;
        if(owner.IsVisible)help.Owner=owner;
        var close=Button("关闭",()=>Motion.Close(help,true,preview),true);
        close.IsDefault=true;
        close.IsCancel=true;
        actions.Children.Add(close);
        return help;
    }

    void AddPlaywrightTokenHelpStep(StackPanel steps,string instruction,string asset,string description){
        steps.Children.Add(T(instruction,13,TextBrush));
        using(var stream=typeof(MainWindow).Assembly.GetManifestResourceStream("Native.PlaywrightTokenHelp-"+asset+".png")){
            var screenshot=BitmapFrame.Create(stream,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
            screenshot.Freeze();
            var guide=new Image{Source=screenshot,Stretch=Stretch.Uniform,StretchDirection=StretchDirection.DownOnly,
                HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,0,0,14)};
            guide.SizeChanged+=(sender,e)=>guide.Clip=new RectangleGeometry(new Rect(e.NewSize),8,8);
            System.Windows.Automation.AutomationProperties.SetName(guide,description);
            steps.Children.Add(guide);
        }
    }

    static Grid PlaywrightSettingsDivider(){
        var row=new Grid{Margin=new Thickness(0,0,0,8)};
        row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(3,GridUnitType.Star)});
        row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(2,GridUnitType.Star)});
        var color=((SolidColorBrush)MorandiTheme.Border).Color;
        var transparent=Color.FromArgb(0,color.R,color.G,color.B);
        var brush=new LinearGradientBrush(color,transparent,0);
        brush.GradientStops.Insert(1,new GradientStop(color,0.7));
        brush.Freeze();
        row.Children.Add(new Border{Height=1,CornerRadius=new CornerRadius(0.5),Background=brush});
        return row;
    }

    StackPanel PlaywrightBrowserChoices(string selected,out RadioButton[] browsers,out TextBlock status){
        var section=new StackPanel{Margin=new Thickness(0,3,0,0)};
        section.Children.Add(T("你想让AI主要使用哪个浏览器？",13,TextBrush));
        var choices=new WrapPanel();
        status=T("Codex 开始新的网页任务时会优先使用所选浏览器。",12,MutedBrush);
        foreach(var browser in PlaywrightBrowsers){
            var radio=new RadioButton{
                Tag=browser.Key,GroupName="PlaywrightPreferredBrowser",FontSize=13,
                Style=(Style)Resources["KitCliChoice"],IsChecked=browser.Key==selected
            };
            StylePlaywrightBrowserButton(radio,browser.Value,browser.Key);
            Motion.Button(radio,preview);
            choices.Children.Add(radio);
        }
        browsers=choices.Children.OfType<RadioButton>().ToArray();
        section.Children.Add(choices);
        section.Children.Add(status);
        return section;
    }

    static void StylePlaywrightBrowserButton(ContentControl control,string label,string browser=null){
        control.Width=116;
        control.Height=36;
        control.Margin=new Thickness(0,4,8,4);
        control.Padding=new Thickness(10,7,10,7);
        if(control is Button){
            control.Tag=null;
            control.Background=MorandiTheme.Locked;
            control.BorderBrush=MorandiTheme.Accent;
            control.HorizontalContentAlignment=HorizontalAlignment.Center;
        }
        System.Windows.Automation.AutomationProperties.SetName(control,label);
        if(browser==null)return;
        using(var stream=typeof(MainWindow).Assembly.GetManifestResourceStream("Native.Playwright-"+browser+".png")){
            var icon=BitmapFrame.Create(stream,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
            icon.Freeze();
            var content=new StackPanel{Orientation=Orientation.Horizontal};
            content.Children.Add(new Image{
                Source=icon,Width=16,Height=16,Margin=new Thickness(0,0,7,0),VerticalAlignment=VerticalAlignment.Center
            });
            content.Children.Add(new TextBlock{Text=label,VerticalAlignment=VerticalAlignment.Center});
            control.Content=content;
        }
    }

    NativeBrowserTools BrowserToolInspector(){
        return InspectBrowserTools==null?new NativeBrowserTools(CodexKit.Native.NativePaths.Current(),null,null):InspectBrowserTools();
    }

    Window CreateFirefoxDownloadConfirmation(Window owner){
        TextBlock note;
        WrapPanel actions;
        var dialog=CreateMessageDialog(FirefoxDownloadTitle,"Playwright 会下载一份专用的 Firefox 到自己的目录，用于独立打开网页。它不会改动系统默认浏览器。是否确认下载？",out note,out actions);
        if(owner!=null&&owner.IsVisible)dialog.Owner=owner;
        var cancel=Button("取消",()=>Motion.Close(dialog,false,preview),false);
        cancel.IsDefault=true;
        cancel.IsCancel=true;
        actions.Children.Add(cancel);
        actions.Children.Add(Button("确认下载",()=>Motion.Close(dialog,true,preview),true));
        return dialog;
    }

    static void OpenPlaywrightExtensionStore(string browser,TextBlock note){
        var pathToBrowser=NativeBrowserTools.FindInstalledBrowser(browser);
        if(pathToBrowser==null){
            note.Text="这台电脑未找到 "+browser+"。你可以选另一个浏览器，或点击「下一步」跳过。";
            note.Foreground=MorandiTheme.Warning;
            return;
        }
        try{
            using(var process=Process.Start(new ProcessStartInfo(pathToBrowser,PlaywrightExtensionStore){UseShellExecute=false})){
                if(process==null)throw new InvalidOperationException("浏览器没有启动。");
            }
            note.Text="已在 "+browser+" 中打开微软官方扩展页面。"+(browser=="Edge"?"如有提示，请在 Edge 中允许来自其他应用商店的扩展。":"")+"确认添加后，回到这里点击「下一步」。";
            note.Foreground=MutedBrush;
        }catch(Exception ex){
            note.Text="无法打开 "+browser+"。"+DesktopLocalization.ExceptionText(ex)+" 仍可点击「下一步」。";
            note.Foreground=MorandiTheme.Warning;
        }
    }

    internal void RenderBrowserToolsPreview(string directory){
        Directory.CreateDirectory(directory);
        OpenBrowserToolsPreview();
        if(playwrightCli.IsChecked!=false||chromeDevToolsMcp.IsChecked!=false)
            throw new InvalidOperationException("浏览器工具必须默认关闭。");
        SaveBrowserToolView(directory,"01-功能选择",null,null);
        SaveBrowserToolView(directory,"02-Playwright-说明气泡",playwrightCli,null);
        SaveBrowserToolView(directory,"03-Chrome-DevTools-说明气泡",chromeDevToolsMcp,null);
        playwrightCli.IsChecked=chromeDevToolsMcp.IsChecked=true;
        VerifyPlaywrightChoiceBeforeReview(directory);
        SaveBrowserToolView(directory,"04-配置确认",null,null);
        SaveBrowserToolView(directory,"05-前置检查弹窗",null,CreatePreflightDialog());
        ResetBrowserToolPreviewStages();
        busy=true;
        activeOperation="initialize";
        initializationProgress.Stages[0].State="running";
        Navigate("初始化");
        if(stageLabels["playwright"][0].ToolTip!=null)
            throw new InvalidOperationException("待执行的步骤仍存在空白提示。");
        SaveBrowserToolView(directory,"06-初始化中",null,null);
        busy=false;
        activeOperation="";
        initializationState="complete";
        foreach(var stage in initializationProgress.Stages)stage.State="complete";
        initializationProgress.Ended=DateTime.UtcNow;
        Navigate("初始化");
        var titles=new List<string>();
        PresentInitializationDialog=dialog=>{
            titles.Add(dialog.Title);
            var file=titles.Count==1?"07-安装扩展":"08-启动或关闭";
            SaveBrowserToolView(directory,file,null,dialog);
        };
        ShowInitializationResult(0,"",false,true);
        if(!titles.SequenceEqual(new[]{PlaywrightExtensionTitle,"已完成初始化"}))
            throw new InvalidOperationException("Playwright CLI 成功后未按顺序显示两个弹窗。");
        VerifyExtensionNext();
        titles.Clear();
        PresentInitializationDialog=dialog=>{titles.Add(dialog.Title);dialog.Close();};
        playwrightCli.IsChecked=false;
        ResetBrowserToolPreviewStages();
        foreach(var stage in initializationProgress.Stages)stage.State="complete";
        ShowInitializationResult(0,"",false,true);
        if(!titles.SequenceEqual(new[]{"已完成初始化"}))
            throw new InvalidOperationException("只选 Chrome DevTools MCP 时不应弹出扩展安装。");
        titles.Clear();
        playwrightCli.IsChecked=true;
        ShowInitializationResult(2,"",false,true);
        if(!titles.SequenceEqual(new[]{"初始化部分完成"}))
            throw new InvalidOperationException("初始化未完成时不应弹出扩展安装。");
        PresentInitializationDialog=null;
        wizard=0;
        configurationTab=1;
        playwrightInstallation=chromeInstallation=BrowserToolInstallation.Managed;
        Navigate("初始化");
        SaveBrowserToolView(directory,"09-浏览器工具已安装",null,null);
        SaveBrowserToolView(directory,"10-Firefox下载确认",null,CreateFirefoxDownloadConfirmation(null));
        VerifyFirefoxConfirmation();
    }

    void VerifyFirefoxConfirmation(){
        foreach(bool accept in new[]{false,true}){
            var dialog=CreateFirefoxDownloadConfirmation(null);
            var buttons=InitializationFlowTests.Descendants<Button>((DependencyObject)dialog.Content).ToArray();
            if(!buttons.Select(button=>Convert.ToString(button.Content)).SequenceEqual(new[]{"取消","确认下载"}))
                throw new InvalidOperationException("Firefox 下载确认缺少所需操作。");
            dialog.ShowActivated=false;
            dialog.WindowStartupLocation=WindowStartupLocation.Manual;
            dialog.Left=-20000;
            dialog.Top=-20000;
            dialog.ContentRendered+=(s,e)=>buttons[accept?1:0].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            if((dialog.ShowDialog()==true)!=accept)throw new InvalidOperationException("Firefox 下载未按确认结果处理。");
        }
    }

    static bool? PressPlaywrightDialogButton(Window dialog,Button button){
        if(!button.IsEnabled||button.Visibility!=Visibility.Visible)
            throw new InvalidOperationException("无法点击浏览器设置按钮："+button.Content);
        dialog.ShowActivated=false;
        dialog.WindowStartupLocation=WindowStartupLocation.Manual;
        dialog.Left=-20000;
        dialog.Top=-20000;
        dialog.ContentRendered+=(s,e)=>button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        return dialog.ShowDialog();
    }

    void VerifyPlaywrightChoiceBeforeReview(string directory){
        folderManagement.IsChecked=false;
        cliNative.IsChecked=true;
        GoToConfigurationStep(ModelsStep);
        playwrightCli.IsChecked=false;
        if(PlaywrightNeedsBrowserChoice())throw new InvalidOperationException("跳过 Playwright 时不应要求选择浏览器。");
        playwrightCli.IsChecked=true;
        var review=InitializationFlowTests.Descendants<Button>((DependencyObject)Content).Single(b=>Equals(b.Content,"查看变更"));
        int opened=0;
        PresentInitializationDialog=dialog=>{
            opened++;
            var buttons=InitializationFlowTests.Descendants<Button>((DependencyObject)dialog.Content).ToArray();
            var close=buttons.Single(b=>Equals(b.Content,"关闭"));
            var save=buttons.Single(b=>Equals(b.Content,"保存并关闭"));
            var skip=buttons.Single(b=>Equals(b.Content,"本次不安装"));
            var browsers=InitializationFlowTests.Descendants<RadioButton>((DependencyObject)dialog.Content).ToArray();
            if(dialog.Title!=PlaywrightExtensionTitle||!close.IsEnabled||save.IsEnabled||browsers.Any(browser=>browser.IsChecked==true))
                throw new InvalidOperationException("未选浏览器时，查看变更应弹出必选提示。");
            if(opened==1){
                SaveBrowserToolView(directory,"11-查看变更前选择浏览器",null,dialog);
                var sample=CreatePlaywrightExtensionDialog(false,true);
                InitializationFlowTests.Descendants<RadioButton>((DependencyObject)sample.Content).First().IsChecked=true;
                SaveBrowserToolView(directory,"12-填写令牌",null,sample);
                var firefox=CreatePlaywrightExtensionDialog(false,true);
                InitializationFlowTests.Descendants<RadioButton>((DependencyObject)firefox.Content).Last().IsChecked=true;
                var firefoxClose=InitializationFlowTests.Descendants<Button>((DependencyObject)firefox.Content).Single(b=>Equals(b.Content,"保存并关闭"));
                var firefoxToken=InitializationFlowTests.Descendants<PasswordBox>((DependencyObject)firefox.Content).Single();
                if(!firefoxClose.IsEnabled||((FrameworkElement)firefoxToken.Parent).Visibility!=Visibility.Collapsed)
                    throw new InvalidOperationException("Firefox 不应要求扩展令牌。");
                return;
            }
            browsers[0].IsChecked=true;
            var manage=InitializationFlowTests.Descendants<CheckBox>((DependencyObject)dialog.Content).Single(b=>b.Name=="ManageChromeTabs");
            if(manage.IsChecked!=true||((FrameworkElement)manage.Parent).Visibility!=Visibility.Visible)
                throw new InvalidOperationException("Chrome 智能管理默认选项缺失。");
            browsers[1].IsChecked=true;
            if(((FrameworkElement)manage.Parent).Visibility!=Visibility.Collapsed)
                throw new InvalidOperationException("Edge 不应显示 Chrome 标签页设置。");
            browsers[0].IsChecked=true;
            var token=InitializationFlowTests.Descendants<PasswordBox>((DependencyObject)dialog.Content).Single();
            var verify=InitializationFlowTests.Descendants<Button>((DependencyObject)dialog.Content).Single(b=>Equals(b.Content,"验证连接"));
            if(save.IsEnabled||previewPreferredBrowser.Length!=0)
                throw new InvalidOperationException("Chrome 的令牌通过验证前不能继续。");
            token.Password="PLAYWRIGHT_MCP_EXTENSION_TOKEN=preview-token";
            if(save.IsEnabled)throw new InvalidOperationException("仅填写令牌不代表连接已经验证。");
            if(opened==2||opened==3){
                if(PressPlaywrightDialogButton(dialog,opened==2?close:skip)!=false||token.Password.Length!=0||previewPreferredBrowser.Length!=0)
                    throw new InvalidOperationException("退出未验证的浏览器设置应清空输入框且不保存选择。");
                return;
            }
            VerifyPlaywrightTokenHelp(directory,dialog,token,save);
            previewPlaywrightVerificationSucceeds=false;
            try{
                verify.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                if(!close.IsEnabled||save.IsEnabled||previewVerifiedPlaywrightBrowsers.Contains("chrome")||
                    !InitializationFlowTests.Descendants<TextBlock>((DependencyObject)dialog.Content).Any(t=>t.Text.StartsWith("连接未通过")))
                    throw new InvalidOperationException("连接验证失败后不应允许继续。");
            }finally{previewPlaywrightVerificationSucceeds=true;}
            verify.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            var verifiedStatus=InitializationFlowTests.Descendants<TextBlock>((DependencyObject)dialog.Content).Any(t=>t.Text.Contains("✓ 连接已验证")&&t.Foreground==MorandiTheme.Success);
            if(!save.IsEnabled||token.Password.Length!=0||!verifiedStatus)
                throw new InvalidOperationException("验证成功后应显示绿勾、清空输入框并允许继续。");
            if(PressPlaywrightDialogButton(dialog,save)!=true)throw new InvalidOperationException("浏览器选择未保存。");
            SaveBrowserToolView(directory,"13-令牌验证通过",null,CreatePlaywrightExtensionDialog(false,true));
        };
        try{
            review.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            if(wizard!=0||opened!=1||!PlaywrightNeedsBrowserChoice())
                throw new InvalidOperationException("取消浏览器设置后不应进入查看变更。");
            review.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            if(wizard!=0||opened!=2||playwrightCli.IsChecked!=true||!PlaywrightNeedsBrowserChoice())
                throw new InvalidOperationException("直接关闭不得取消安装或跳过验证。");
            review.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            if(wizard!=0||opened!=3||playwrightCli.IsChecked!=false||(bool)Options()["playwrightCli"]||chromeDevToolsMcp.IsChecked!=true)
                throw new InvalidOperationException("本次不安装应仅取消 Playwright CLI。");
            review.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            if(wizard!=1||opened!=3)throw new InvalidOperationException("取消安装后应能查看其他变更。");
            wizard=0;
            playwrightCli.IsChecked=true;
            GoToConfigurationStep(ModelsStep);
            review=InitializationFlowTests.Descendants<Button>((DependencyObject)Content).Single(b=>Equals(b.Content,"查看变更"));
            review.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            if(wizard!=0||opened!=4||previewPreferredBrowser!="chrome"||PlaywrightNeedsBrowserChoice())
                throw new InvalidOperationException("保存后应留在模型设置，等待再次点击查看变更。");
            review.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            if(wizard!=1||opened!=4)throw new InvalidOperationException("已有浏览器偏好时应直接进入查看变更。");
            VerifyInstalledPlaywrightNeedsVerification();
        }finally{PresentInitializationDialog=null;}
    }

    void VerifyInstalledPlaywrightNeedsVerification(){
        var previous=PresentInitializationDialog;
        var installation=playwrightInstallation;
        playwrightInstallation=BrowserToolInstallation.Managed;
        playwrightCli.IsChecked=false;
        previewVerifiedPlaywrightBrowsers.Remove("chrome");
        wizard=0;
        GoToConfigurationStep(ModelsStep);
        var review=InitializationFlowTests.Descendants<Button>((DependencyObject)Content).Single(b=>Equals(b.Content,"查看变更"));
        bool opened=false;
        try{
            PresentInitializationDialog=dialog=>{
                var buttons=InitializationFlowTests.Descendants<Button>((DependencyObject)dialog.Content).ToArray();
                if(dialog.Title!=PlaywrightExtensionTitle||buttons.Any(b=>Equals(b.Content,"本次不安装"))
                    ||buttons.Single(b=>Equals(b.Content,"保存并关闭")).IsEnabled||!buttons.Single(b=>Equals(b.Content,"帮助我")).IsEnabled)
                    throw new InvalidOperationException("旧版 Playwright 缺少验证时应打开浏览器设置。");
                opened=PressPlaywrightDialogButton(dialog,buttons.Single(b=>Equals(b.Content,"关闭")))==false;
            };
            review.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            if(!opened||wizard!=0)throw new InvalidOperationException("旧版 Playwright 缺少验证时不应进入查看变更。");
        }finally{
            PresentInitializationDialog=previous;
            playwrightInstallation=installation;
            playwrightCli.IsChecked=true;
            previewVerifiedPlaywrightBrowsers.Add("chrome");
            wizard=1;
            Navigate("初始化");
        }
    }

    void VerifyPlaywrightTokenHelp(string directory,Window settings,PasswordBox token,Button continueButton){
        var helpButton=InitializationFlowTests.Descendants<Button>((DependencyObject)settings.Content).Single(b=>Equals(b.Content,"帮助我"));
        var previous=PresentInitializationDialog;
        bool opened=false;
        try{
            PresentInitializationDialog=help=>{
                var items=InitializationFlowTests.Descendants<Image>((DependencyObject)help.Content).ToArray();
                var steps=InitializationFlowTests.Descendants<TextBlock>((DependencyObject)help.Content).Select(t=>t.Text).ToArray();
                if(help.Title!="获取 Playwright 令牌"||items.Length!=2||
                    ((BitmapSource)items[0].Source).PixelWidth!=391||((BitmapSource)items[1].Source).PixelWidth!=840||
                    !steps.Any(t=>t.StartsWith("第1步："))||!steps.Any(t=>t.StartsWith("第2步：")))
                    throw new InvalidOperationException("令牌帮助缺少步骤或截图。");
                opened=true;
                SaveBrowserToolView(directory,"14-令牌帮助",null,help);
            };
            helpButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            if(!opened||token.Password!="PLAYWRIGHT_MCP_EXTENSION_TOKEN=preview-token"||continueButton.IsEnabled)
                throw new InvalidOperationException("打开帮助不应更改令牌填写或验证状态。");
        }finally{PresentInitializationDialog=previous;}
    }

    void VerifyExtensionNext(){
        var dialog=CreatePlaywrightExtensionDialog();
        var buttons=InitializationFlowTests.Descendants<Button>((DependencyObject)dialog.Content).ToArray();
        if(!buttons.Select(button=>button.Content as string??System.Windows.Automation.AutomationProperties.GetName(button))
            .SequenceEqual(new[]{"Chrome 扩展","Edge 扩展","准备 Firefox","帮助我","验证连接","关闭","下一步"}))
            throw new InvalidOperationException("扩展弹窗缺少浏览器按钮或下一步。");
        var browsers=InitializationFlowTests.Descendants<RadioButton>((DependencyObject)dialog.Content).ToArray();
        if(!browsers.Select(System.Windows.Automation.AutomationProperties.GetName).SequenceEqual(new[]{"Chrome","Edge","Firefox"})
            ||browsers.Count(browser=>browser.IsChecked==true)!=1||browsers[0].IsChecked!=true)
            throw new InvalidOperationException("Playwright 首选浏览器的默认值或单选项不正确。");
        browsers[1].IsChecked=true;
        if(browsers.Count(browser=>browser.IsChecked==true)!=1||previewPreferredBrowser!="chrome")
            throw new InvalidOperationException("Playwright 首选浏览器应单选，并在确认后更新。");
        if(buttons.Last().IsEnabled||!buttons.Single(b=>Equals(b.Content,"关闭")).IsEnabled)
            throw new InvalidOperationException("未验证的 Edge 应允许关闭，但不能点击下一步。");
        InitializationFlowTests.Descendants<PasswordBox>((DependencyObject)dialog.Content).Single().Password="PLAYWRIGHT_MCP_EXTENSION_TOKEN=preview-token";
        buttons.Single(b=>Equals(b.Content,"验证连接")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        if(PressPlaywrightDialogButton(dialog,buttons.Last())!=true)throw new InvalidOperationException("下一步按钮没有完成扩展弹窗。");
        var reopened=CreatePlaywrightExtensionDialog(false);
        var saved=InitializationFlowTests.Descendants<RadioButton>((DependencyObject)reopened.Content).Single(browser=>browser.IsChecked==true);
        if(System.Windows.Automation.AutomationProperties.GetName(saved)!="Edge")throw new InvalidOperationException("重新打开设置后未保留首选浏览器。");
        reopened.Close();
    }

    void SaveBrowserToolView(string directory,string name,CheckBox hover,Window dialog){
        const int width=1120,height=960;
        var view=(FrameworkElement)Content;
        view.Measure(new Size(width,height));
        view.Arrange(new Rect(0,0,width,height));
        view.UpdateLayout();
        PumpLogLayout();
        var baseImage=CaptureBrowserToolVisual(view,width,height);
        var composite=new DrawingVisual();
        using(var drawing=composite.RenderOpen()){
            drawing.DrawImage(baseImage,new Rect(0,0,width,height));
            if(hover!=null){
                var hint=(ToolTip)hover.ToolTip;
                hint.Measure(new Size(370,130));
                Size size=hint.DesiredSize;
                hint.Arrange(new Rect(new Point(),size));
                hint.UpdateLayout();
                var anchor=hover.TranslatePoint(new Point(26,hover.ActualHeight+2),view);
                drawing.DrawImage(CaptureBrowserToolVisual(hint,size.Width,size.Height),new Rect(anchor,size));
            }
            if(dialog!=null){
                dialog.ShowActivated=false;
                dialog.WindowStartupLocation=WindowStartupLocation.Manual;
                dialog.Left=-20000;
                dialog.Top=-20000;
                dialog.Show();
                dialog.UpdateLayout();
                PumpLogLayout();
                var size=new Size(dialog.ActualWidth,dialog.ActualHeight);
                var popup=CaptureBrowserToolVisual(dialog,size.Width,size.Height);
                drawing.DrawImage(popup,new Rect((width-size.Width)/2,(height-size.Height)/2,size.Width,size.Height));
                dialog.Close();
            }
        }
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(CaptureBrowserToolVisual(composite,width,height)));
        using(var stream=File.Create(Path.Combine(directory,name+".png")))encoder.Save(stream);
    }

    static RenderTargetBitmap CaptureBrowserToolVisual(Visual visual,double width,double height){
        const double scale=1.5;
        var image=new RenderTargetBitmap((int)Math.Ceiling(width*scale),(int)Math.Ceiling(height*scale),96*scale,96*scale,PixelFormats.Pbgra32);
        image.Render(visual);
        return image;
    }
}
}
