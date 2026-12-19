using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace CodexKit {
public partial class MainWindow {
    readonly StackPanel pageNavigation=new StackPanel();
    readonly SmoothScrollViewer pageScroll=new SmoothScrollViewer();
    readonly Dictionary<string,TextBlock> navigationSections=new Dictionary<string,TextBlock>();
    readonly InitializationProgress initializationProgress=new InitializationProgress();
    readonly Dictionary<string,ActivityIndicator> stageIndicators=new Dictionary<string,ActivityIndicator>();
    readonly Dictionary<string,TextBlock[]> stageLabels=new Dictionary<string,TextBlock[]>();
    System.Windows.Shapes.Path pageHeadingIcon;
    ProgressBar stageProgress;
    TextBlock statusPercent;
    TextBlock stageHeading,stageCounter,stageElapsed;
    int configurationTab,repairTab=0,progressReadLine=-1;
    string initializationState="";
    DateTime initializationStarted;

    void BuildShell(){
        Title="Codex Init Kit "+OperationRecord.BuildVersion+(initializationDesignPreview?" · 初始化界面预览":"");Width=1000;Height=740;MinWidth=Math.Min(800,SystemParameters.WorkArea.Width);MinHeight=Math.Min(540,SystemParameters.WorkArea.Height);
        Width=Math.Min(Width,SystemParameters.WorkArea.Width);Height=Math.Min(Height,SystemParameters.WorkArea.Height);FontSize=13;
        var layout=new Grid{Background=MorandiTheme.Canvas};layout.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(176)});layout.ColumnDefinitions.Add(new ColumnDefinition());Content=layout;layout.SizeChanged+=(s,e)=>ApplyCompactLayout();
        var rail=new Grid{Background=MorandiTheme.Rail};rail.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});rail.RowDefinitions.Add(new RowDefinition());rail.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});layout.Children.Add(rail);
        layout.Children.Add(new Border{Width=1,Background=MorandiTheme.Border,HorizontalAlignment=HorizontalAlignment.Right});
        var brand=new StackPanel{Margin=new Thickness(14,20,10,14)};var logoRow=new StackPanel{Orientation=Orientation.Horizontal};logoRow.Children.Add(new Image{Source=Brand.VectorLogo,Width=32,Height=32,Stretch=Stretch.Uniform,Margin=new Thickness(0,0,8,0)});logoRow.Children.Add(new TextBlock{Text="Codex Init Kit",FontSize=14,FontWeight=FontWeights.SemiBold,Foreground=TextBrush,VerticalAlignment=VerticalAlignment.Center});brand.Children.Add(logoRow);rail.Children.Add(brand);
        var nav=new StackPanel{Margin=new Thickness(10,0,10,0)};var navScroll=new SmoothScrollViewer{Content=nav,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};Grid.SetRow(navScroll,1);rail.Children.Add(navScroll);
        var groups=new[]{new[]{"开始","概览","初始化"},new[]{"维护","连接与修复","CLI 管理","备份与回滚"},new[]{"工具","更新与下载","日志"}};
        foreach(var group in groups){
            var section=new StackPanel{Margin=new Thickness(0,10,0,3)};
            var header=new Grid{Margin=new Thickness(9,2,8,6)};header.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});header.ColumnDefinitions.Add(new ColumnDefinition());
            var caption=T(group[0],11,MutedBrush);caption.FontWeight=FontWeights.SemiBold;caption.Margin=new Thickness(0);header.Children.Add(caption);
            section.Children.Add(header);
            var children=new StackPanel{Margin=new Thickness(0)};
            foreach(var item in group.Skip(1)){
                var name=item;var button=Button(name,async()=>{Navigate(name);if((name=="CLI 管理"||name=="备份与回滚")&&!preview&&!busy&&!readingStatus)await RefreshStatusQuietly();},false);
                button.Style=(Style)Resources["KitNavigation"];button.FontSize=13;button.HorizontalAlignment=HorizontalAlignment.Stretch;button.HorizontalContentAlignment=HorizontalAlignment.Left;button.Padding=new Thickness(11,9,5,9);button.Margin=new Thickness(0,1,0,1);button.BorderThickness=new Thickness(0);button.BorderBrush=Brushes.Transparent;
                children.Children.Add(button);navigation.Add(button);navigationSections[name]=caption;
            }
            section.Children.Add(new Border{BorderBrush=MorandiTheme.Border,BorderThickness=new Thickness(0),Margin=new Thickness(0),Child=children});nav.Children.Add(section);
        }
        var foot=new StackPanel{Margin=new Thickness(12,8,12,12)};
        foot.Children.Add(new Border{Height=1,Background=MorandiTheme.Border,Margin=new Thickness(5,0,5,9)});
        var version=T("v"+OperationRecord.BuildVersion,11,MutedBrush);
        version.Margin=new Thickness(5,0,0,2);foot.Children.Add(version);
        var links=new StackPanel{Orientation=Orientation.Horizontal};
        links.Children.Add(Link("GitHub ↗",()=>Open("https://github.com/"+Core.Repository)));
        links.Children.Add(Link("关于与许可",ShowLicenses));
        foot.Children.Add(links);Grid.SetRow(foot,2);rail.Children.Add(foot);
        var main=new Grid{Margin=new Thickness(22,17,22,12)};main.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});main.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});main.RowDefinitions.Add(new RowDefinition());main.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});main.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});Grid.SetColumn(main,1);layout.Children.Add(main);
        var titles=new StackPanel();heading.FontSize=24;heading.FontWeight=FontWeights.SemiBold;var headingRow=new DockPanel();pageHeadingIcon=new System.Windows.Shapes.Path{Data=UiIcons.For("概览",true),Stroke=Accent,StrokeThickness=1.7,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round,Width=22,Height=22,Stretch=Stretch.Uniform,Margin=new Thickness(0,0,10,0),VerticalAlignment=VerticalAlignment.Center};headingRow.Children.Add(pageHeadingIcon);headingRow.Children.Add(heading);titles.Children.Add(headingRow);subtitle.Foreground=MutedBrush;subtitle.FontSize=12;subtitle.TextWrapping=TextWrapping.Wrap;subtitle.Margin=new Thickness(0,4,0,12);titles.Children.Add(subtitle);main.Children.Add(titles);
        Grid.SetRow(pageNavigation,1);main.Children.Add(pageNavigation);
        content.AddHandler(Expander.ExpandedEvent,new RoutedEventHandler((sender,args)=>{
            var expander=args.OriginalSource as Expander;
            if(expander==null||!expander.IsLoaded)return;
            var body=expander.Template.FindName("ExpandSite",expander) as FrameworkElement;
            if(body!=null)Motion.Enter(body,preview,160);
        }));
        pageScroll.Content=content;pageScroll.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;pageScroll.HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled;Grid.SetRow(pageScroll,2);main.Children.Add(pageScroll);
        wizardActions.Margin=new Thickness(0,8,0,0);Grid.SetRow(wizardActions,3);main.Children.Add(wizardActions);
        var bottom=new StackPanel{Margin=new Thickness(0,9,0,0)};var line=new Grid();line.ColumnDefinitions.Add(new ColumnDefinition());line.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        banner.Text="准备就绪";banner.FontSize=11;banner.Foreground=MutedBrush;banner.TextWrapping=TextWrapping.Wrap;banner.Margin=new Thickness(0,0,8,0);
        var statusLine=new DockPanel{VerticalAlignment=VerticalAlignment.Center};
        operationActivity.VerticalAlignment=VerticalAlignment.Center;
        operationActivity.Visibility=Visibility.Collapsed;
        banner.VerticalAlignment=VerticalAlignment.Center;
        statusLine.Children.Add(operationActivity);
        var readPercent=T("",11,MorandiTheme.Accent);
        readPercent.Margin=new Thickness(0,0,6,0);readPercent.VerticalAlignment=VerticalAlignment.Center;
        readPercent.SetBinding(TextBlock.TextProperty,new System.Windows.Data.Binding("Value"){Source=progress,StringFormat="{0:0}%"});
        readPercent.Visibility=Visibility.Collapsed;statusPercent=readPercent;statusLine.Children.Add(readPercent);statusLine.Children.Add(banner);
        var logLink=new Button{Style=(Style)Resources["KitFooterLink"],Padding=new Thickness(0),Content=statusLine,
            HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center,ToolTip="查看执行日志"};
        System.Windows.Automation.AutomationProperties.SetName(logLink,"查看执行日志");
        logLink.Click+=(s,e)=>Navigate("日志");line.Children.Add(logLink);
        var updates=new StackPanel{HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center};
        updateNotice=Button("更新",async()=>await InstallUpdate(),false);
        updateNotice.Visibility=Visibility.Collapsed;updateNotice.Margin=new Thickness(0);
        updateNotice.Padding=new Thickness(10,4,10,4);updateNotice.FontSize=12;
        updateNotice.Background=MorandiTheme.Selection;updateNotice.Foreground=Accent;
        updateNotice.BorderBrush=MorandiTheme.SelectedBorder;updates.Children.Add(updateNotice);
        updateStatus.FontSize=11;updateStatus.Foreground=MutedBrush;updateStatus.Text="自动检查更新";
        updates.Children.Add(updateStatus);Grid.SetColumn(updates,1);line.Children.Add(updates);bottom.Children.Add(line);
        progress.Style=(Style)Resources["KitProgress"];progress.Height=3;progress.Maximum=100;progress.Margin=new Thickness(0,7,0,0);bottom.Children.Add(progress);Grid.SetRow(bottom,4);main.Children.Add(bottom);
    }
    void ShowLicenses(){
        var text="Codex Init Kit\nCopyright © 2026 BerryFuwawa\n\n项目源码： https://github.com/"+Core.Repository+"\n\n";
        using(var stream=System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("Payload.Project.LICENSE")){if(stream!=null)using(var reader=new StreamReader(stream))text+=reader.ReadToEnd();}
        using(var stream=System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("Payload.HERO-Anti-OverDefense.LICENSE.txt")){if(stream!=null)using(var reader=new StreamReader(stream))text+="\n\n第三方规则\n"+reader.ReadToEnd();}
        var dialog=new Window{Title="关于与许可",Width=590,MaxHeight=560,SizeToContent=SizeToContent.Height,Owner=this,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=BackgroundBrush,Foreground=TextBrush};var p=new StackPanel{Margin=new Thickness(22)};p.Children.Add(new ScrollViewer{Content=T(text,12,TextBrush),MaxHeight=410,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});p.Children.Add(Button("关闭",()=>Motion.Close(dialog,null,preview),true));dialog.Content=p;Motion.Dialog(dialog,preview);dialog.ShowDialog();
    }
    void Tabs(string[] labels,int selected,Action<int> select){
        var row=new WrapPanel{Margin=new Thickness(0,0,0,10)};
        for(int i=0;i<labels.Length;i++){int index=i;row.Children.Add(TabButton(labels[i],()=>select(index),i==selected));}
        pageNavigation.Children.Add(row);
    }
    Button TabButton(string caption,Action select,bool current){
        var tab=Button(caption,select,false);
        tab.Padding=new Thickness(11,7,11,7);tab.Margin=new Thickness(0,0,6,0);
        if(current){
            tab.Background=MorandiTheme.Selection;tab.Foreground=Accent;
            tab.BorderBrush=MorandiTheme.SelectedBorder;tab.FontWeight=FontWeights.SemiBold;
        }else{
            tab.Background=MorandiTheme.Rail;tab.Foreground=MutedBrush;
        }
        return tab;
    }
    void Stages(){
        var row=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(1,0,0,10)};
        string[] labels={"配置","确认","执行与结果"};
        int current=Math.Min(wizard,2);
        for(int i=0;i<labels.Length;i++){
            if(i>0)row.Children.Add(new Border{Height=1,Width=22,Background=i<=current?MorandiTheme.Primary:MorandiTheme.Border,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8,0,8,0)});
            var number=T((i+1).ToString(),11,i==current?MorandiTheme.OnPrimary:MorandiTheme.Accent);
            number.Margin=new Thickness(0);number.HorizontalAlignment=HorizontalAlignment.Center;number.VerticalAlignment=VerticalAlignment.Center;
            row.Children.Add(new Border{Width=22,Height=22,CornerRadius=new CornerRadius(11),Background=i==current?MorandiTheme.Primary:MorandiTheme.Panel,Child=number});
            var label=T(labels[i],12,i==current?TextBrush:MutedBrush);
            label.Margin=new Thickness(6,0,0,0);label.VerticalAlignment=VerticalAlignment.Center;
            row.Children.Add(label);
        }
        pageNavigation.Children.Add(row);
    }
    void Pair(StackPanel panel,string label,string value){var row=new Grid{Margin=new Thickness(0,4,0,4)};row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(145)});row.ColumnDefinitions.Add(new ColumnDefinition());row.Children.Add(T(label,12,MutedBrush));var text=T(value,13,TextBrush);Grid.SetColumn(text,1);row.Children.Add(text);panel.Children.Add(row);}
    void Overview(){
        subtitle.Text="查看已保存的设置，管理 Codex 组件。";
        var layout=new Grid();
        var cover=Surface(layout);
        cover.Margin=new Thickness(0,0,0,14);
        cover.Background=(Brush)Resources["OverviewWash"];
        cover.BorderBrush=MorandiTheme.Solid("#335361");
        content.Children.Add(cover);
        layout.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        layout.ColumnDefinitions.Add(new ColumnDefinition());
        var hero=new StackPanel{Margin=new Thickness(22,17,0,16)};
        layout.Children.Add(hero);
        var art=new Image{Source=Brand.OverviewArt,Stretch=Stretch.Uniform,MaxWidth=350,Height=163,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(8,0,17,0),IsHitTestVisible=false};
        Grid.SetColumn(art,1);layout.Children.Add(art);
        var title=T("让 Codex 准备就绪",22,TextBrush);
        title.FontWeight=FontWeights.SemiBold;title.Margin=new Thickness(0,0,0,5);
        hero.Children.Add(title);
        hero.Children.Add(T("设置网络、工作目录和常用模型。",13,MutedBrush));
        var actions=new Grid{HorizontalAlignment=HorizontalAlignment.Left};
        actions.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        actions.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        var start=Button("开始初始化",()=>{if(activeOperation!="initialize"&&wizard==2)ResetCliChoice();wizard=activeOperation=="initialize"?2:0;Navigate("初始化");},true);
        actions.Children.Add(start);
        var refresh=Button("刷新状态",async()=>await Run("status","读取当前状态",false),false);
        Grid.SetColumn(refresh,1);actions.Children.Add(refresh);
        hero.Children.Add(actions);
        hero.Children.Add(new TextBlock{Name="DataPreservationNotice",Text="初始化会保留你的对话和项目文件",FontSize=12,HorizontalAlignment=HorizontalAlignment.Left,Foreground=MutedBrush,Margin=new Thickness(0,8,0,0),ToolTip="初始化会备份并重建配置，保留现有对话记录和项目文件。"});

        var current=Card("当前环境","");
        var headingRow=(DockPanel)current.Children[0];
        var caption=T(preview?"预览数据":status==null?"正在读取…":"已保存的配置",11,MutedBrush);
        caption.Margin=new Thickness(8,0,0,0);caption.VerticalAlignment=VerticalAlignment.Center;
        caption.ToolTip="这里显示已保存的设置。要检查实际运行状态，请打开「连接与修复」。";
        DockPanel.SetDock(caption,Dock.Right);headingRow.Children.Insert(0,caption);
        var data=new Grid{Margin=new Thickness(0,2,0,10)};
        data.ColumnDefinitions.Add(new ColumnDefinition());data.ColumnDefinitions.Add(new ColumnDefinition());
        data.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});data.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        var mode=Core.Value(status,"runtimeMode","");
        var path=Core.Value(status,"currentCliPath","");
        var model=SavedValue("configModel");var level=SavedValue("configEffort");
        string modelText=ModelLabels.Display(model);
        if(!String.IsNullOrWhiteSpace(level)&&level!="未设置"&&level!="正在读取…")modelText+=" · "+EffortLabels.Display(level);
        AddOverviewField(data,0,0,"CLI 管理","已保存 CLI",status==null?"正在读取…":RuntimeMode(mode));
        AddOverviewField(data,0,1,"模型设置","已保存模型",modelText);
        AddOverviewField(data,1,0,"工作区与目录","无项目任务目录",SavedValue("configWorkspace"));
        AddOverviewField(data,1,1,"网络与转发","已保存代理",SavedValue("configProxy"));
        current.Children.Add(data);
        var location=new DockPanel{Margin=new Thickness(2,2,0,3)};
        var pathLabel=T("保存的 CLI 路径",12,MutedBrush);pathLabel.Margin=new Thickness(0,0,15,4);location.Children.Add(pathLabel);
        var pathText=T(path.Length>0?path:mode=="DesktopNative"?"由桌面应用自动选择":status==null?"正在读取…":"未检测",12,TextBrush);
        pathText.Margin=new Thickness(0,0,0,4);location.Children.Add(pathText);
        current.Children.Add(location);
        var draft=new StackPanel();AddDraftSummary(draft);
        current.Children.Add(new Expander{Header="查看待应用设置",Content=draft});

        var quick=Card("常用操作","");
        var guide=Button("遇到未知错误？查看官方独立 CLI",GuideOfficialCli,false);
        guide.Name="OfficialCliGuide";guide.Tag=UiIcons.For("切换");
        guide.ToolTip="前往初始化中的 CLI 选择。";
        Row(quick,Button("检查浏览器连接",()=>{repairTab=1;Navigate("连接与修复");},false),
            Button("查看备份与回滚",()=>Navigate("备份与回滚"),false),guide);
    }

    static void AddOverviewField(Grid grid,int row,int column,string icon,string label,string value){
        var field=new DockPanel{LastChildFill=true};
        var mark=new System.Windows.Shapes.Path{Data=UiIcons.For(icon,true),Stroke=column==0?Accent:MorandiTheme.Sky,StrokeThickness=1.55,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round,Width=17,Height=17,Stretch=Stretch.Uniform,Margin=new Thickness(0,0,12,0),VerticalAlignment=VerticalAlignment.Center};
        field.Children.Add(mark);
        var stack=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
        var name=T(label,11,MutedBrush);name.Margin=new Thickness(0,0,0,3);stack.Children.Add(name);
        var detail=T(String.IsNullOrWhiteSpace(value)?"未设置":value,13,TextBrush);
        detail.Margin=new Thickness(0);detail.FontWeight=FontWeights.Medium;stack.Children.Add(detail);
        field.Children.Add(stack);
        var frame=new Border{Background=MorandiTheme.Input,CornerRadius=new CornerRadius(8),Child=field,
            Margin=new Thickness(column==0?0:4,row==0?0:4,column==0?4:0,row==0?4:0),Padding=new Thickness(14,10,12,10)};
        Grid.SetRow(frame,row);Grid.SetColumn(frame,column);grid.Children.Add(frame);
    }
    void GuideOfficialCli(){
        if(busy&&activeOperation=="initialize")return;
        wizard=0;
        GoToConfigurationStep(FeaturesStep);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>{
            if(page!="初始化"||wizard!=0||configurationTab!=FeaturesStep||!cliStandalone.IsVisible)return;
            cliStandalone.BringIntoView(new Rect(-8,-28,cliStandalone.ActualWidth+52,cliStandalone.ActualHeight+64));
            pageScroll.UpdateLayout();
            var cue=(Grid)cliStandalone.Template.FindName("GuidanceCue",cliStandalone);
            var duration=TimeSpan.FromSeconds(5);
            var pulse=new DoubleAnimationUsingKeyFrames{Duration=duration,FillBehavior=FillBehavior.Stop};
            pulse.KeyFrames.Add(new DiscreteDoubleKeyFrame(1,KeyTime.FromTimeSpan(TimeSpan.Zero)));
            if(Motion.Enabled(preview)){
                pulse.Duration=TimeSpan.FromSeconds(1);
                pulse.RepeatBehavior=new RepeatBehavior(duration);
                pulse.KeyFrames.Add(new LinearDoubleKeyFrame(.15,KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(500))));
                pulse.KeyFrames.Add(new LinearDoubleKeyFrame(1,KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1))));
            }
            cue.BeginAnimation(OpacityProperty,pulse);
        }));
    }
    string ProxyDisplay(){try{return ProxySummary();}catch(InvalidOperationException){return "端口尚未填写或无效，请在初始化中设置";}}
    void Wizard(){
        subtitle.Text=wizard==0?"先选择配置，再确认执行":wizard==1?"检查变更范围后开始初始化":"查看当前步骤与执行结果";Stages();
        if(wizard==0){
            ConfigurationTabs();
            if(configurationTab==NetworkStep){
                RefreshRelayChoice();
                var network=Card("网络与转发","选择当前使用的代理软件，或填写自己的端口。");
                network.Children.Add(proxyEnabled);
                network.Children.Add(ProxyPortRow());
                network.Children.Add(proxyPortNotice);
                network.Children.Add(T("代理 IP（留空为 127.0.0.1）",12,MutedBrush));
                network.Children.Add(proxyHost);
                network.Children.Add(new Border{Height=1,Background=MorandiTheme.Border,Margin=new Thickness(0,14,0,8)});
                Row(network,remoteRelay,UninstallRelayButton());
                network.Children.Add(T(RemoteRelayPurpose,12,MutedBrush));
                network.Children.Add(T("开启转发需要管理员授权。服务会随 Windows 启动，退出本工具后继续运行。",12,MutedBrush));
                network.Children.Add(new Expander{Header="哪些连接会使用这个代理？",Content=T("支持代理环境变量的应用会在重新打开后采用新地址。开启转发还会修改系统 hosts，让通过系统解析访问 chatgpt.com 的程序使用这个代理。已安装的服务可在这里卸载。",12,MutedBrush)});
                WizardActions(Button("返回概览",()=>Navigate("概览"),false),Button("下一步：功能选择",()=>{if(CheckNetworkStep())GoToConfigurationStep(FeaturesStep);},true));
            }
            if(configurationTab==FeaturesStep){
                var features=Card("选择要启用的功能","按用途选择，确认后统一执行。");FeatureGroups(features);features.Children.Add(T("初始化后使用的 CLI",13,TextBrush));Row(features,cliNative,cliStandalone);features.Children.Add(cliDetectionHint);
                featuresContinue=Button(folderManagement.IsChecked==true?"下一步：工作区与目录":"下一步：模型设置",()=>GoToConfigurationStep(folderManagement.IsChecked==true?WorkspaceStep:ModelsStep),true);
                WizardActions(Button("上一步",()=>GoToConfigurationStep(NetworkStep),false),featuresContinue);
            }
            if(configurationTab==ModelsStep){
                var models=Card("模型设置","沿用当前全局设置，也可直接更换。");
                ModelSelectionRow(models,ParentModelLabel,parentModel,parentEffort);
                ModelSelectionRow(models,"子模型",childModel,childEffort);
                var footer=new Grid();
                footer.ColumnDefinitions.Add(new ColumnDefinition());
                footer.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
                footer.Children.Add(modelCheck);
                var reset=Button("恢复默认模型设置",ResetModelSettings,false);
                reset.Background=MorandiTheme.Danger;reset.Foreground=Brushes.White;
                reset.HorizontalAlignment=HorizontalAlignment.Right;reset.VerticalAlignment=VerticalAlignment.Bottom;
                reset.Margin=new Thickness(12,6,0,0);
                Grid.SetColumn(reset,1);footer.Children.Add(reset);models.Children.Add(footer);
                WizardActions(Button("检查所选配置",()=>{if(!FocusInvalidSubagentConcurrency())CheckModels();},false),
                    Button("上一步",()=>GoToConfigurationStep(folderManagement.IsChecked==true?WorkspaceStep:FeaturesStep),false),
                    Button("查看变更",()=>{
                        if(FocusInvalidSubagentConcurrency())return;
                        try{
                            if(folderManagement.IsChecked==true&&drive.SelectedItem==null){GoToConfigurationStep(WorkspaceStep);drive.Focus();return;}
                            if(!CheckNetworkStep())return;
                            Drive();RequireCliChoice();
                            ReadBrowserToolInstallations();
                            Options();
                            if(PlaywrightNeedsBrowserChoice()){
                                PresentResultDialog(CreatePlaywrightExtensionDialog(false,true));
                                return;
                            }
                            CancelModelRefresh();
                            wizard=1;
                            Navigate("初始化");
                        }catch(Exception ex){Error(ex);}
                    },true));
            }
            if(configurationTab==WorkspaceStep){
                var workspace=Card("工作区与目录","选择存放新任务的工作盘。已有项目会保留在原位置。");
                workspaceContinue=Button("下一步：模型设置",()=>GoToConfigurationStep(ModelsStep),true);
                AddWorkspaceDrivePicker(workspace);
                WizardActions(Button("上一步",()=>GoToConfigurationStep(FeaturesStep),false),workspaceContinue);
            }
        }else if(wizard==1){
            var p=Card("配置确认","");AddChangeSummary(p);Pair(p,"工作目录",WorkspaceDirectoryLabel());Pair(p,"代理",ProxySummary());Pair(p,"远控转发",RelaySummary());Pair(p,ParentModelLabel,ModelSettingLabel(parentModel.SelectedItem,parentEffort.SelectedItem));Pair(p,"子代理",subagents.IsChecked==true?(AutoAssign?AutoAssignLabel:ModelSettingLabel(childModel.SelectedItem,childEffort.SelectedItem)):"关闭");
            if(subagents.IsChecked==true)Pair(p,MaxConcurrentSubagentsLabel,lastMaxConcurrentSubagents.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Pair(p,"浏览器工具",BrowserToolsSelection());
            if(PlaywrightEnabledForReview()){
                var browser=ReadPlaywrightBrowserChoice();
                Pair(p,"Playwright 首选浏览器",PlaywrightBrowsers.FirstOrDefault(item=>item.Key==browser).Value??"尚未选择");
            }
            Pair(p,"保存的 CLI 选择",CliChoiceSummary());
            Pair(p,OfficialCliAutoUpdate.Label,officialCliAutoUpdate.IsChecked==true?"登录 Windows 后在后台更新":"停用");
            Pair(p,"本机凭证管理",credentialManagement.IsChecked==true?"写入凭证管理规则":"关闭");
            var full=new Expander{Header="查看完整变更摘要",Content=T(InitSummary(),12,MutedBrush),Margin=new Thickness(0,9,0,9)};p.Children.Add(full);p.Children.Add(T("对话、记忆文件和项目文件保留。未管理的自定义规则保留，原文件同时进入备份。",12,MorandiTheme.Accent));
            var apply=initializationDesignPreview?Button("关闭预览",Close,true):Button("确认并开始初始化",async()=>{try{RequireCliChoice();await BeginInitialization();}catch(Exception ex){Error(ex);}},true);
            WizardActions(Button("返回修改",()=>{if(!busy){wizard=0;Navigate("初始化");}},false),apply);
        }else ExecutionPage();
    }
    void ExecutionPage(){
        stageLabels.Clear();stageIndicators.Clear();var completed=!(busy&&activeOperation=="initialize");var p=Card(completed?initializationState=="partial"?"部分完成，有项目待处理":initializationState=="complete"?"初始化已完成":initializationState=="failed"?"初始化未完成":initializationState=="cancelled"?"已取消初始化":"初始化结果":"正在初始化",completed?"":"处理中，请保留窗口。");
        var nextActions=new StackPanel();if(completed)p.Children.Add(nextActions);stageHeading=T("正在准备初始化…",16,TextBrush);stageCounter=T("",12,MutedBrush);stageElapsed=T("",11,MutedBrush);p.Children.Add(stageHeading);stageProgress=new ProgressBar{Height=9,Maximum=100,Style=(Style)Resources["KitProgress"],Margin=new Thickness(0,7,0,8)};p.Children.Add(Meter(stageProgress));var stats=new DockPanel{Margin=new Thickness(0,0,0,6)};
        DockPanel.SetDock(stageElapsed,Dock.Right);stats.Children.Add(stageElapsed);stats.Children.Add(stageCounter);p.Children.Add(stats);
        foreach(var stage in initializationProgress.Stages){
            var row=new Grid{Margin=new Thickness(0,4,0,4)};
            row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(26)});
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            var icon=new ActivityIndicator{Width=18,Height=18,VerticalAlignment=VerticalAlignment.Top,AllowMotion=!preview};
            var title=T(stage.Title,13,TextBrush);var state=T("待执行",12,MutedBrush);
            title.Margin=new Thickness(0,0,12,3);state.Margin=new Thickness(0,1,0,0);
            Grid.SetColumn(title,1);Grid.SetColumn(state,2);
            row.Children.Add(icon);row.Children.Add(title);row.Children.Add(state);
            stageIndicators[stage.Id]=icon;stageLabels[stage.Id]=new[]{title,state};
            if(completed&&(stage.State=="incomplete"||stage.State=="uncertain")){
                var issue=new StackPanel();issue.Children.Add(row);
                var reason=T(String.IsNullOrWhiteSpace(stage.Detail)?"请打开执行详情查看此步骤的日志。":stage.Detail,12,MorandiTheme.Warning);
                reason.Margin=new Thickness(26,0,0,6);issue.Children.Add(reason);
                p.Children.Add(new Border{Child=issue,CornerRadius=new CornerRadius(7),Padding=new Thickness(8,2,8,2),Margin=new Thickness(-8,0,-8,4),Background=MorandiTheme.Solid("#382F29")});
            }else p.Children.Add(row);
        }
        if(completed&&!String.IsNullOrWhiteSpace(initializationSummary))p.Children.Add(new Expander{Header="完整执行摘要",Content=T(initializationSummary,12,MutedBrush)});
        if(completed){if(initializationProgress.Effects.Count>0){var effectsPanel=new StackPanel();foreach(var effect in initializationProgress.Effects){effectsPanel.Children.Add(T(effect.name,14,TextBrush));effectsPanel.Children.Add(T(effect.Detail,12,MutedBrush));}p.Children.Add(new Expander{Header="本次变更何时生效",Content=effectsPanel,IsExpanded=true});}else if(initializationProgress.EffectsKnown)p.Children.Add(T(initializationState=="complete"?"设置和组件均无变化，无需重启。可在「连接与修复」测试连接。":"本次没有记录到已保存的变更；未完成项目和生效状态请查看步骤详情。",12,MutedBrush));}
        log.Height=230;var details=new Expander{Header="执行详情",IsExpanded=!logViewport.Following,Content=log,Margin=new Thickness(0,9,0,7)};p.Children.Add(details);details.Expanded+=(s,e)=>{Dispatcher.BeginInvoke(new Action(()=>logViewport.Attach()));};
        if(completed&&initializationState=="complete")nextActions.Children.Add(T(browserToolsPreview?"预览流程已完成。这次没有安装组件或写入 Codex 配置。":"配置已保存。下次从原来的 Codex 图标打开即可。",12,Accent));
        if(completed&&initializationState=="partial"&&NeedsDesktopUpdateNotice())
            nextActions.Children.Add(T(NativePackageHealth.UpdateHint,13,MorandiTheme.Warning));
        if(completed&&incompleteInitializationStages.Length>0&&lastInitializationOptions!=null)Row(nextActions,Button(RequiresFullInitializationRetry()?"重新执行初始化":"仅重试未完成项",async()=>await RetryIncompleteInitialization(),true));
        var reset=Button("重新设置",()=>{if(!busy){ResetCliChoice();configurationTab=0;wizard=0;Navigate("初始化");}},false);reset.IsEnabled=!busy;Row(p,LatestLogButton(),Button("查看全部日志",()=>Navigate("日志"),false),reset);if(completed)Row(p,Button("打开备份目录",()=>{var path=Core.Value(status,"backupPath","");if(Directory.Exists(path))Open(path);else Navigate("备份与回滚");},false),Button("返回概览",()=>Navigate("概览"),true));UpdateStageView();
    }
    void UpdateStageView(){
        if(page!="初始化"||wizard!=2||stageProgress==null)return;
        var active=initializationProgress.Stages.FirstOrDefault(x=>x.State=="running");
        stageHeading.Text=active==null?(busy&&activeOperation=="initialize"?"正在准备下一步…":initializationState=="partial"?"部分项目未完成，可查看原因后单独处理":"执行已结束"):(active.Detail.Length>0?active.Detail:active.Title);
        stageHeading.Visibility=busy&&activeOperation=="initialize"?Visibility.Visible:Visibility.Collapsed;
        stageCounter.Text="已处理 "+initializationProgress.Finished+" / "+initializationProgress.Stages.Count+" 项 · 已完成 "+initializationProgress.Complete+" 项";
        var elapsed=(initializationProgress.Ended??DateTime.UtcNow)-initializationProgress.Started;stageElapsed.Text="已用时 "+elapsed.ToString(@"mm\:ss");stageProgress.IsIndeterminate=busy&&activeOperation=="initialize"&&initializationProgress.Stages.Count==0;
        Motion.Progress(stageProgress,initializationProgress.Value,preview);
        foreach(var stage in initializationProgress.Stages){TextBlock[] parts;if(!stageLabels.TryGetValue(stage.Id,out parts))continue;stageIndicators[stage.Id].State=stage.State;parts[1].Text=stage.State=="complete"?"完成":stage.State=="uncertain"?"待核对":stage.State=="incomplete"?"未完成":stage.State=="running"?"正在处理":stage.State=="skipped"?"已跳过":"待执行";parts[1].Foreground=(stage.State=="incomplete"||stage.State=="uncertain")?MorandiTheme.Warning:stage.State=="running"?Accent:MutedBrush;parts[0].ToolTip=String.IsNullOrWhiteSpace(stage.Detail)?null:stage.Detail;}
    }
    void RepairPage(){
        Tabs(new[]{"连接状态","浏览器","电脑操作","桌面启动","配置检查"},repairTab,index=>{repairTab=index;Navigate("连接与修复");});
        if(repairTab==0){ConnectionOverview();return;}
        if(repairTab==1){BrowserConnection();return;}
        subtitle.Text="先检查，再按需修复。修改前会说明影响范围。";
        if(repairTab==2){var p=Card("电脑操作组件","对照当前官方桌面版，检查浏览器自动化组件。");Row(p,Button("检查电脑操作组件",async()=>await Run("cua-check","电脑操作组件",false),true),Button("检查并修复",async()=>await Run("cua-repair","电脑操作修复",true),false));p.Children.Add(T("按需备份并修复；不会重置模型或工作目录。",12,MutedBrush));}
        else if(repairTab==3){var p=Card("桌面启动修复","Codex 打不开，或更新后提示文件无法复制时，可在这里检查。");p.Children.Add(T(desktopCoreAdvice.Length>0?desktopCoreAdvice:"先检查近期日志；修复前请保存工作并退出 Codex。",13,MutedBrush));Row(p,Button("检查启动问题",async()=>await Run("desktop-core-check","桌面启动检查",false),true),Button("修复桌面启动组件",async()=>await Run("desktop-core-repair","桌面启动修复",true),false));}
        else{var p=Card("配置兼容检查","查找旧版留下的设置。清理前会先备份。");p.Children.Add(T("项目目录（可选）",12,MutedBrush));var input=new TextBox{Text=compatibilityProjectPath,Style=(Style)Resources["KitInput"]};input.TextChanged+=(s,e)=>compatibilityProjectPath=input.Text;p.Children.Add(input);Row(p,Button("检查配置",async()=>await Run("config-check","配置兼容检查",false),true),Button("清理已废弃配置",async()=>await Run("config-cleanup","清理旧设置",true),false));p.Children.Add(T(compatibilityAdvice.Length>0?compatibilityAdvice:"如果只有某个对话提示设置无效，请同时检查桌面版和 CLI 的版本。",12,MutedBrush));}
    }
    void CliPage(){
        subtitle.Text="查看已选的 CLI，检查或修复启动工具。";var mode=Core.Value(status,"runtimeMode","");var grid=new Grid{Margin=new Thickness(0,0,0,11)};grid.ColumnDefinitions.Add(new ColumnDefinition());grid.ColumnDefinitions.Add(new ColumnDefinition());
        var native=new StackPanel{Margin=new Thickness(15)};native.Children.Add(T("桌面版原生 CLI",16,TextBrush));native.Children.Add(T(mode=="DesktopNative"?"✓ 已保存选择":"随桌面版一起更新",12,MorandiTheme.Accent));native.Children.Add(T("桌面版本："+Core.Value(status,"desktopVersion","未检测"),12,MutedBrush));
        var standalone=new StackPanel{Margin=new Thickness(15)};standalone.Children.Add(T("官方独立 CLI",16,TextBrush));standalone.Children.Add(T(mode=="OfficialStandalone"?"✓ 已保存选择":"独立准备与更新",12,MorandiTheme.Accent));standalone.Children.Add(T(mode=="OfficialStandalone"?Core.Value(status,"currentCliPath","尚未检测路径"):"可在初始化时选择使用",12,MutedBrush));
        var left=Surface(native);left.Margin=new Thickness(0,0,8,0);grid.Children.Add(left);var right=Surface(standalone);Grid.SetColumn(right,1);grid.Children.Add(right);content.Children.Add(grid);
        var selected=mode=="DesktopNative"?left:mode=="OfficialStandalone"?right:null;
        if(selected!=null){selected.Background=MorandiTheme.Selection;selected.BorderBrush=MorandiTheme.SelectedBorder;}
        content.Children.Add(T("更换 CLI 类型请在「初始化 → 功能选择」中选择，再完成初始化。",12,MutedBrush));
        bool known=mode=="DesktopNative"||mode=="OfficialStandalone";
        if(!known)Row(content,Button("重新检测 CLI",async()=>await Run("status","重新检测 CLI",false),false));
        var updatePanel=Card("组件更新","原生 CLI 随 ChatGPT 桌面版更新，官方独立 CLI 可单独更新。");
        Row(updatePanel,Button("更新官方独立 CLI",async()=>await Run("official-cli-update","更新官方独立 CLI",true),true),OfficialDesktopInstallerButton(false));
        if(known&&!officialCliAutoUpdateEnabled.HasValue)
            Row(updatePanel,OfficialCliAutoUpdateButton(),Button("重新检测自动更新",async()=>await Run("status","重新检测自动更新",false),false));
        else Row(updatePanel,OfficialCliAutoUpdateButton());
        var protect=Card("启动保护",Core.Value(status,"protectionInstalled","")=="True"?"已安装 · 登录时自动检查与维护":"未安装，或尚未读取状态");Row(protect,Button("安装 / 修复保护",async()=>await Run("guard-install","安装启动保护",true),true),Button("诊断助手",async()=>{repairTab=0;Navigate("连接与修复");await Run("doctor","诊断助手",false);},false),Button("卸载启动保护",async()=>await Run("guard-uninstall","卸载启动保护",true),false));
    }
    bool? officialCliAutoUpdateEnabled;
    bool officialCliAutoUpdateEdited;
    void ApplyOfficialCliAutoUpdateStatus(Dictionary<string,object> current){
        object enabled;
        officialCliAutoUpdateEnabled=current.TryGetValue("officialCliAutoUpdateEnabled",out enabled)&&enabled is bool?(bool?)enabled:null;
        object preference;
        if(!officialCliAutoUpdateEdited&&current.TryGetValue("officialCliAutoUpdatePreference",out preference)&&preference is bool)
            officialCliAutoUpdate.IsChecked=(bool)preference;
    }
    void SetOfficialCliAutoUpdateState(bool enabled){
        officialCliAutoUpdateEnabled=enabled;
        officialCliAutoUpdateEdited=false;
        officialCliAutoUpdate.IsChecked=enabled;
    }
    Button OfficialCliAutoUpdateButton(){
        var state=officialCliAutoUpdateEnabled;
        var label=OfficialCliAutoUpdate.Label+"："+(state.HasValue?(state.Value?"已启用":"已停用"):"状态待检查");
        var button=Button(label,async()=>{
            if(busy||!officialCliAutoUpdateEnabled.HasValue)return;
            var enable=!officialCliAutoUpdateEnabled.Value;
            if(preview)SetOfficialCliAutoUpdateState(enable);
            else await Run(OfficialCliAutoUpdate.Operation,enable?"启用"+OfficialCliAutoUpdate.Label:"停用"+OfficialCliAutoUpdate.Label,false,
                new Dictionary<string,object>{{OfficialCliAutoUpdate.Option,enable}});
            if(page=="CLI 管理")Navigate(page);
        },false);
        button.Name="OfficialCliAutoUpdateToggle";
        button.IsEnabled=state.HasValue&&!busy;
        if(state.HasValue){
            button.Background=state.Value?MorandiTheme.SuccessAction:MorandiTheme.Danger;
            button.Foreground=Brushes.White;
            button.ToolTip=state.Value?"点击停用后台自动更新。":"点击启用后台自动更新。";
        }
        return button;
    }
    Window DialogWindow(string title,double width){
        var shadowSpace=new Thickness(24,24,24,32);
        var dialog=new Window{Title=title,Width=width+shadowSpace.Left+shadowSpace.Right,Padding=shadowSpace,SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,
            WindowStyle=WindowStyle.None,AllowsTransparency=true,Background=Brushes.Transparent,Template=(ControlTemplate)Resources["KitDialogWindow"],
            WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false,Foreground=TextBrush,FontFamily=FontFamily};
        LimitDialog(dialog);dialog.Resources.MergedDictionaries.Add(Resources);if(IsVisible)dialog.Owner=this;
        Motion.Dialog(dialog,preview);return dialog;
    }
    Window CreateMessageDialog(string title,string message,out TextBlock messageText,out WrapPanel actions,UIElement afterMessage=null,double maxBodyHeight=380){
        var area=AvailableDialogArea();var dialog=DialogWindow(title,540);
        var panel=new Grid{Margin=new Thickness(20)};panel.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});panel.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});panel.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});var heading=T(title,20,TextBrush);panel.Children.Add(heading);
        heading.SetBinding(TextBlock.TextProperty,new System.Windows.Data.Binding("Title"){Source=dialog});
        messageText=T(message,13,MutedBrush);
        var body=new SmoothScrollViewer{Content=messageText,MaxHeight=Math.Max(70,Math.Min(maxBodyHeight,area.Height-180)),VerticalScrollBarVisibility=ScrollBarVisibility.Auto};Grid.SetRow(body,1);panel.Children.Add(body);
        if(afterMessage!=null){
            var section=new StackPanel();
            body.Content=section;
            section.Children.Add(messageText);
            section.Children.Add(afterMessage);
        }
        actions=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,12,0,0)};
        Grid.SetRow(actions,2);panel.Children.Add(actions);dialog.Content=Surface(panel);return dialog;
    }
    Window CreateActionDialog(string title,string message,bool confirmation){
        TextBlock text;WrapPanel actions;var dialog=CreateMessageDialog(title,message,out text,out actions);
        if(confirmation){var cancel=Button("取消",()=>Motion.Close(dialog,false,preview),false);cancel.IsDefault=true;cancel.IsCancel=true;actions.Children.Add(cancel);}
        var accept=Button(confirmation?"确认并继续":"知道了",()=>Motion.Close(dialog,true,preview),true);accept.IsDefault=!confirmation;actions.Children.Add(accept);return dialog;
    }
    FrameworkElement Meter(ProgressBar bar){
        var row=new DockPanel();
        var percent=T("",14,MorandiTheme.Accent);
        percent.Margin=new Thickness(10,0,0,0);percent.MinWidth=42;
        percent.TextAlignment=TextAlignment.Right;percent.VerticalAlignment=VerticalAlignment.Center;
        percent.SetBinding(TextBlock.TextProperty,new System.Windows.Data.Binding("Value"){Source=bar,StringFormat="{0:0}%"});
        DockPanel.SetDock(percent,Dock.Right);row.Children.Add(percent);row.Children.Add(bar);
        return row;
    }
    Window CreateReadDialog(){
        var dialog=CreateWaitDialog("读取中请等待","正在读取当前配置和组件状态。");
        var panel=(StackPanel)((Border)dialog.Content).Child;
        var note=(TextBlock)panel.Children[1];
        note.SetBinding(TextBlock.TextProperty,new System.Windows.Data.Binding("Text"){Source=banner});
        var bar=new ProgressBar{Maximum=100,Height=7,Style=(Style)Resources["KitProgress"]};
        bar.SetBinding(ProgressBar.ValueProperty,new System.Windows.Data.Binding("Value"){Source=progress,Mode=System.Windows.Data.BindingMode.OneWay});
        panel.Children.Add(Meter(bar));
        return dialog;
    }
    Window CreatePreflightDialog(){
        return CreateWaitDialog("正在准备初始化","正在检查 Codex 是否运行，以及本次选择的设置。检查完成后会自动继续。");
    }
    Window CreateWaitDialog(string title,string message){
        var dialog=DialogWindow(title,450);
        var panel=new StackPanel{Margin=new Thickness(24)};
        var header=new DockPanel();
        header.Children.Add(new ActivityIndicator{State="running",Width=30,Height=30,Margin=new Thickness(0,0,12,0)});
        var heading=T(title,20,TextBrush);heading.FontWeight=FontWeights.SemiBold;heading.VerticalAlignment=VerticalAlignment.Center;heading.Margin=new Thickness(0);
        header.Children.Add(heading);panel.Children.Add(header);
        var note=T(message,14,MutedBrush);
        note.Margin=new Thickness(0,14,0,0);panel.Children.Add(note);
        dialog.Content=Surface(panel);return dialog;
    }
    DockPanel IconHeading(string text,int size,Brush color,bool strong){
        var row=new DockPanel{Margin=new Thickness(0,0,0,9)};var icon=new System.Windows.Shapes.Path{Data=UiIcons.For(text,true),Stroke=Accent,StrokeThickness=1.6,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round,Width=size,Height=size,Stretch=Stretch.Uniform,Margin=new Thickness(0,0,8,0),VerticalAlignment=VerticalAlignment.Center};icon.Margin=new Thickness(0);
        bool blue=text=="开发习惯"||text=="组件更新"||text=="常用操作"||text=="Windows 凭据"||text=="远控转发"||text=="GitHub 下载加速";
        if(blue){icon.Stroke=MorandiTheme.Sky;if(color==Accent)color=MorandiTheme.Sky;}
        var mark=new Border{Width=size+12,Height=size+12,CornerRadius=new CornerRadius(8),Background=blue?MorandiTheme.SkySurface:MorandiTheme.Selection,Child=icon,Margin=new Thickness(0,0,9,0)};
        row.Children.Add(mark);var label=T(text,size,color);label.VerticalAlignment=VerticalAlignment.Center;label.Margin=new Thickness(0);if(strong)label.FontWeight=FontWeights.SemiBold;row.Children.Add(label);return row;
    }
    static Border Surface(UIElement child){return new Border{Child=child,Background=MorandiTheme.Panel,BorderBrush=MorandiTheme.Border,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(12)};}
}
}
