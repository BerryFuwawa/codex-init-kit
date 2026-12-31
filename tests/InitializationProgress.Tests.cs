using System;using System.Collections.Generic;using System.IO;using System.Linq;using System.Windows;using System.Windows.Media;using System.Windows.Media.Animation;
namespace CodexKit {
public static class InitializationProgressTests {
    static void Require(bool value,string message){if(!value)throw new InvalidDataException(message);}
    static void VerifyStageMessages(){
        var model=new InitializationProgress();
        var options=new Dictionary<string,object>{{"desktopUpdate",true},{"officialCliUpdate",false},{"browserRepair",false},{Native.ThreadModelBackup.Option,"test"}};
        model.Reset(options,false);
        const string detail="已备份并更新本机 Codex 对话 8 条、当前账号 Work 对话 3 条。仅修改模型和思考强度。";
        const string success="覆盖所有目前对话："+detail;
        var thread=new {stageId="threadModels",name="覆盖所有目前对话",state="complete",message=detail};
        model.Apply(Core.ReadJson(Core.Json.Serialize(new {thread.stageId,thread.state,detail=detail})));
        var stage=model.Stages.Single(x=>x.Id==thread.stageId);
        Require(stage.Detail==detail,"Live progress lost conversation counts");
        model.Finish(Core.ReadJson(Core.Json.Serialize(new {state="complete",summary=success,steps=new[]{thread}})));
        Require(model.Summary==success&&stage.State=="complete"&&stage.Detail==detail,"Conversation result was reported as a failure");
        const string browser="已保存 Edge 浏览器设置。";
        const string hint="请稍后重试。";
        var steps=new object[]{thread,new {stageId="base",name="配置",state="complete",message=browser},
            new {stageId="desktop",name="更新桌面版",state="incomplete",message="UnknownVendorError"}};
        var summary=success+"\n配置："+browser+"\n更新桌面版：UnknownVendorError\n"+hint;
        model.Finish(Core.ReadJson(Core.Json.Serialize(new {state="partial",summary=summary,steps=steps})));
        Require(model.Summary==summary.Replace("UnknownVendorError",DesktopLocalization.UnknownFailure)
            &&model.Stages.Single(x=>x.Id=="base").Detail==browser&&model.Stages.Last().Detail==DesktopLocalization.UnknownFailure,
            "A failed step masked a successful step or removed the update hint");
        model.Finish(Core.ReadJson(Core.Json.Serialize(new {state="failed",summary="初始化未完成：UnknownVendorError",steps=new object[0]})));
        Require(model.Summary=="初始化未完成："+DesktopLocalization.UnknownFailure,"Failure without step details lost its error message");
    }
    public static void Run(){
        VerifyStageMessages();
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
