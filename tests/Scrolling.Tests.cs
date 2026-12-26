using System;using System.Collections.Generic;using System.IO;using System.Linq;using System.Reflection;using System.Windows;using System.Windows.Controls;using System.Windows.Controls.Primitives;using System.Windows.Input;using System.Windows.Media;using System.Windows.Threading;
namespace CodexKit {
public static class ScrollingTests {
    const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
    static object Field(MainWindow view,string name){return typeof(MainWindow).GetField(name,Private).GetValue(view);}
    static object Call(MainWindow view,string name,params object[] args){return typeof(MainWindow).GetMethod(name,Private).Invoke(view,args);}
    static void Require(bool value,string message){if(!value)throw new InvalidDataException(message);}
    static void Pump(int ms){var frame=new DispatcherFrame();var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};timer.Tick+=(s,e)=>{timer.Stop();frame.Continue=false;};timer.Start();Dispatcher.PushFrame(frame);}
    static void Wheel(UIElement target,int delta){target.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,delta){RoutedEvent=Mouse.PreviewMouseWheelEvent});}
    static T VisualChild<T>(DependencyObject root) where T:DependencyObject{
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){
            var child=VisualTreeHelper.GetChild(root,i);
            var match=child as T??VisualChild<T>(child);
            if(match!=null)return match;
        }
        return null;
    }

    static void VerifyRollbackList(MainWindow window,SmoothScrollViewer page){
        var entries=Enumerable.Range(0,1000).Select(i=>(object)new Dictionary<string,object>{
            {"id",i.ToString()},{"kind","init"},{"version","滚动测试 "+i},{"available",true},
            {"time","2026-12-10"},{"detail","配置、代理和全局规则备份。"}
        }).ToArray();
        typeof(MainWindow).GetField("status",Private).SetValue(window,new Dictionary<string,object>{{"rollbackEntries",entries}});
        var originalHeight=window.Height;
        window.Height=540;
        Call(window,"Navigate","备份与回滚");
        window.UpdateLayout();
        Pump(70);
        var list=(ListBox)Field(window,"rollbackList");
        var inner=VisualChild<ScrollViewer>(list);
        list.SelectedIndex=0;
        inner.ScrollToTop();
        page.ScrollToTop();
        Pump(70);
        var lines=SystemParameters.WheelScrollLines;
        if(lines>0){
            const int smallWheelDelta=12;
            var expected=lines*18.0*smallWheelDelta/120.0;
            Wheel(inner,-120);Wheel(inner,120);
            Pump(80);
            Require(inner.VerticalOffset<.75&&!page.IsMoving,"Immediate wheel reversal kept the old motion");
            Wheel(inner,-smallWheelDelta);
            Pump(550);
            Require(Math.Abs(inner.VerticalOffset-expected)<.75&&inner.ExtentHeight>entries.Length*20,
                "Rollback wheel used item offsets. Extent="+inner.ExtentHeight+", offset="+inner.VerticalOffset+", expected pixels="+expected);
            Require(page.VerticalOffset<.5&&list.SelectedIndex==0,"Wheel movement changed the page or the selected backup");
            Wheel(inner,smallWheelDelta);
            Pump(550);
            Require(inner.VerticalOffset<.75,"Reversing a small wheel step did not return to the top");
        }
        Require(list.ItemContainerGenerator.ContainerFromIndex(500)==null,"Offscreen backups were eagerly realized");
        inner.ScrollToVerticalOffset(1500);Pump(120);
        var offset=inner.VerticalOffset;
        Call(window,"Navigate","备份与回滚");window.UpdateLayout();Pump(140);
        list=(ListBox)Field(window,"rollbackList");
        inner=VisualChild<ScrollViewer>(list);
        Require(offset>1000&&Math.Abs(inner.VerticalOffset-offset)<2&&list.SelectedIndex==0,"Refreshing backups lost position or selection");
        inner.ScrollToBottom();
        Pump(60);
        page.ScrollToTop();
        Pump(60);
        if(lines!=0){
            Wheel(inner,-120);
            Pump(550);
            Require(page.VerticalOffset>1,"Backup list did not pass wheel input to the page at its lower boundary");
        }
        window.Height=originalHeight;
    }

    static void VerifyHistoryScrollThumb(MainWindow window){
        var records=(Dictionary<string,OperationRecord>)Field(window,"operationRecords");
        for(int i=0;i<300;i++){
            var path=Path.Combine(Path.GetTempPath(),"scroll-fixture-"+i+".log");
            var record=OperationRecord.Create(i.ToString(),"历史操作 "+i,path);
            records.Add(path,record);
        }
        Call(window,"Navigate","日志");
        window.UpdateLayout();
        var picker=InitializationFlowTests.Descendants<ComboBox>((DependencyObject)window.Content).Single();
        picker.ApplyTemplate();
        var popup=(Popup)picker.Template.FindName("PART_Popup",picker);
        picker.IsDropDownOpen=true;
        try{
            var ready=System.Diagnostics.Stopwatch.StartNew();
            ScrollViewer inner;
            ScrollBar bar;
            bool arranged;
            do{
                Pump(20);
                inner=VisualChild<ScrollViewer>(popup.Child);
                bar=inner==null||inner.Template==null?null:(ScrollBar)inner.Template.FindName("PART_VerticalScrollBar",inner);
                arranged=bar!=null&&bar.IsVisible&&bar.IsArrangeValid&&bar.ActualHeight>0&&inner.ScrollableHeight>0;
            }while(!arranged&&popup.IsOpen&&ready.ElapsedMilliseconds<1500);
            Require(popup.IsOpen,"Log history popup closed before the scrollbar could be measured");
            Require(arranged,"Long log history has no arranged scrollbar");
            bar.ApplyTemplate();
            var track=(Track)bar.Template.FindName("PART_Track",bar);
            var slot=LayoutInformation.GetLayoutSlot(track.Thumb).Height;
            Require(slot>=23.5,"Log scrollbar allocated a clipped thumb of "+slot+" DIPs");
            inner.ScrollToBottom();
            ready.Restart();
            while(Math.Abs(inner.VerticalOffset-inner.ScrollableHeight)>=1&&ready.ElapsedMilliseconds<1500)Pump(20);
            Require(Math.Abs(inner.VerticalOffset-inner.ScrollableHeight)<1,"The last history entry is unreachable");
        }finally{picker.IsDropDownOpen=false;records.Clear();}
    }
    public static void Run(){
        SmoothScrollViewer.Verify();
        var window=new MainWindow(true){Left=-20000,Top=-20000,Opacity=0,ShowInTaskbar=false};typeof(MainWindow).GetField("githubLogText",Private).SetValue(window,String.Join("\n",Enumerable.Range(0,100).Select(i=>"下载记录 "+i)));window.Show();Call(window,"Navigate","更新与下载");window.UpdateLayout();Pump(80);
        var scroll=(SmoothScrollViewer)Field(window,"pageScroll");var content=(StackPanel)Field(window,"content");var log=(TextBox)Field(window,"githubLogView");
        try{
            var samples=new List<double>();scroll.ScrollChanged+=(s,e)=>{if(e.OriginalSource==scroll&&e.VerticalChange!=0)samples.Add(scroll.VerticalOffset);};
            for(int i=0;i<4;i++){Wheel(scroll,-120);Pump(30);}Pump(700);
            Require(samples.Count>0,"Update page did not respond to wheel input");for(int i=1;i<samples.Count;i++)Require(samples[i]>=samples[i-1]-.5,"Downward wheel input snapped backward");
            scroll.StopAnimation();scroll.ScrollToVerticalOffset(40);Pump(50);scroll.AnimateTo(160);Pump(45);scroll.ScrollToVerticalOffset(20);Pump(260);Require(Math.Abs(scroll.VerticalOffset-20)<1,"An old wheel target overrode an external scroll request");
            scroll.StopAnimation();scroll.ScrollToVerticalOffset(90);Pump(50);var original=content.Children[0];var position=scroll.VerticalOffset;
            var version=new Version(Core.Version);typeof(MainWindow).GetField("update",Private).SetValue(window,new Dictionary<string,object>{{"version",new Version(version.Major,version.Minor,version.Build+1).ToString()},{"notes","测试更新说明"}});Call(window,"RefreshUpdatePage");window.UpdateLayout();Pump(40);
            Require(Object.ReferenceEquals(original,content.Children[0])&&Math.Abs(scroll.VerticalOffset-position)<1,"Update result rebuilt or moved the page");
            log.Text=String.Join("\n",Enumerable.Range(0,100).Select(i=>"下载记录 "+i));window.UpdateLayout();log.ApplyTemplate();var inner=(ScrollViewer)log.Template.FindName("PART_ContentHost",log);inner.ScrollToTop();Pump(50);position=scroll.VerticalOffset;Wheel(inner,-120);Pump(45);
            if(SystemParameters.ClientAreaAnimation)Require(inner.VerticalOffset<53,"Nested download log jumped a full wheel step");Pump(700);Require(inner.VerticalOffset>1&&Math.Abs(scroll.VerticalOffset-position)<1,"Nested log wheel moved the whole update page");
            inner.ScrollToBottom();Pump(50);scroll.ScrollToTop();Pump(50);Wheel(inner,-120);Pump(700);Require(scroll.VerticalOffset>1,"Log boundary did not pass wheel input to the page");
            scroll.StopAnimation();scroll.ScrollToVerticalOffset(90);Pump(50);position=scroll.VerticalOffset;Call(window,"GitHubLog","模拟新下载记录");Pump(80);Require(Math.Abs(scroll.VerticalOffset-position)<1,"Appending download output pulled the page away from the reader");
            scroll.AnimateTo(scroll.ScrollableHeight);Pump(40);Call(window,"Navigate","概览");Pump(300);Require(!scroll.IsMoving,"Page navigation retained an old wheel animation");
            VerifyRollbackList(window,scroll);
            VerifyHistoryScrollThumb(window);
        }finally{scroll.StopAnimation();window.Close();}
    }
}
}
