using System;using System.Collections.Generic;using System.IO;using System.Linq;using System.Windows;using System.Windows.Media;using System.Windows.Media.Animation;
namespace CodexKit {
public static class InitializationProgressTests {
    static void Require(bool value,string message){if(!value)throw new InvalidDataException(message);}
    public static void Run(){
        var model=new InitializationProgress();var options=new Dictionary<string,object>{{"desktopUpdate",true},{"officialCliUpdate",true},{"browserRepair",true}};model.Reset(options,true);
        Require(model.Stages.Select(x=>x.Id).SequenceEqual(new[]{"preflight","base","official","guard",OfficialCliAutoUpdate.Operation,"cli","browser","desktop"}),"Timeline order differs from actual initialization order");
        model.Apply(new Dictionary<string,object>{{"stageId","desktop"},{"state","running"},{"detail","等待商店完成"}});Require(model.Value==0&&model.Stages.Single(x=>x.Id=="desktop").Detail=="等待商店完成","Running stage fabricated completed progress");
        model.Apply(new Dictionary<string,object>{{"stageId","preflight"},{"state","complete"}});Require(Math.Abs(model.Value-100.0/model.Stages.Count)<.01,"Progress did not use actual completed stages");
        model.Finish(new Dictionary<string,object>{{"state","partial"},{"summary","桌面版：未完成"},{"steps",new object[]{new Dictionary<string,object>{{"stageId","desktop"},{"state","incomplete"},{"message","网络连接失败"}},new Dictionary<string,object>{{"stageId","base"},{"state","complete"}}}}});Require(model.Outcome=="partial"&&model.Stages.Last().State=="incomplete"&&model.Stages.Last().Detail.Contains("网络"),"Final failure was replaced by a success state");
        options["desktopUpdate"]=false;options["officialCliUpdate"]=false;options["browserRepair"]=false;model.Reset(options,false);
        Require(model.Stages.Select(x=>x.Id).SequenceEqual(new[]{"preflight","base",OfficialCliAutoUpdate.Operation,"cli"})&&model.Value==0&&model.Outcome=="","New run retained old steps or progress");
        model.Stopped(1,"未收到后台响应",false);Require(model.Stages.All(x=>x.State=="uncertain"),"Early failure left stages permanently running");model.Reset(options,false);model.Stopped(1,"",true);Require(model.Stages.All(x=>x.State=="skipped"),"Authorization cancellation reported work as complete");
        model.Reset(options,false);model.Apply(new Dictionary<string,object>{{"stageId","preflight"},{"state","running"}});
        model.Stopped(1,"",true);
        Require(model.Stages[0].State=="uncertain"&&model.Stages.Skip(1).All(x=>x.State=="skipped"),"Interrupted work was reported as never started");
        var element=new FrameworkElement();Motion.Value(element,UIElement.OpacityProperty,.65,120,false);Require(Math.Abs(element.Opacity-.65)<.01&&!element.HasAnimatedProperties,"Reduced-motion path left an animation running");
        // Sample the WPF timeline at exact times, independent of desktop frame delivery.
        var transform=new TranslateTransform();
        var clock=Motion.Value(transform,TranslateTransform.XProperty,30,180,true);
        clock.Controller.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(90),TimeSeekOrigin.BeginTime);
        var current=transform.X;
        Require(current>15&&current<30,"Nonlinear motion did not ease out at midpoint");
        var returning=Motion.Value(transform,TranslateTransform.XProperty,0,120,true);
        Require(Math.Abs(transform.X-current)<.5,"Retargeting motion jumped");
        returning.Controller.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(60),TimeSeekOrigin.BeginTime);
        Require(transform.X>0&&transform.X<current/2,"Return motion did not ease out");
        returning.Controller.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(120),TimeSeekOrigin.BeginTime);
        Require(Math.Abs(transform.X)<.1,"Retargeted motion did not settle");
    }
}
}
