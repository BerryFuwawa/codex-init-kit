using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace CodexKit {
internal static class MorandiTheme {
    internal static readonly Brush Canvas=Solid("#101722"),Text=Solid("#EFF5FC"),Muted=Solid("#ABBBCE"),Accent=Solid("#8FE4D4"),Dark=Text,OnPrimary=Solid("#092B30");
    internal static readonly Brush Panel=Solid("#192432"),Primary=Solid("#8DE5D2"),Rail=Solid("#141E2B"),Border=Solid("#304154"),Input=Solid("#101B29"),Locked=Solid("#283A4D"),Selection=Solid("#203E44"),Disabled=Solid("#334253"),Danger=Solid("#A34C55"),Warning=Solid("#F1C48A");
    internal static readonly Brush Group=Solid("#1D2C3D"),Success=Solid("#80DDB5");
    internal static readonly Brush SuccessAction=Solid("#236950");
    internal static readonly Brush Sky=Solid("#A1C4FF"),SkySurface=Solid("#263E5A"),SelectedBorder=Solid("#48877F");
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window,int attribute,ref int value,int size);
    internal static void StyleWindow(Window window){
        window.UseLayoutRounding=true;window.SnapsToDevicePixels=true;window.FontFamily=new FontFamily("Microsoft YaHei UI");System.Windows.Media.TextOptions.SetTextFormattingMode(window,TextFormattingMode.Display);
        var handle=new WindowInteropHelper(window).Handle;int dark=1;
        DwmSetWindowAttribute(handle,20,ref dark,4);
        var background=((SolidColorBrush)Canvas).Color;int caption=background.R|(background.G<<8)|(background.B<<16);
        var foreground=((SolidColorBrush)Text).Color;int ink=foreground.R|(foreground.G<<8)|(foreground.B<<16);
        DwmSetWindowAttribute(handle,35,ref caption,4);DwmSetWindowAttribute(handle,36,ref ink,4);
    }
    internal static Brush Solid(string hex){var brush=(SolidColorBrush)new BrushConverter().ConvertFromString(hex);brush.Freeze();return brush;}
    internal static Brush Legacy(string hex){
        switch(hex.ToUpperInvariant()){
            case "#10141E":return Canvas;
            case "#101620":return Input;
            case "#151C28":return Group;
            case "#1B2230":return Panel;
            case "#293348":return Locked;
            case "#151B27":return Rail;
            case "#202938":return Locked;
            case "#EDF2FC":case "#14231C":return Text;
            case "#A4B0C5":return Muted;
            case "#9EBCFF":case "#70DFC0":return Accent;
            case "#2E4063":return Selection;
            case "#2D394D":case "#39465D":return Border;
            case "#E9C779":return Warning;
            case "#383838":return Disabled;
            case "#A6A6A6":return Solid("#A8B6C2");
            case "#963E4A":case "#833F4C":return Danger;
            case "#101B31":return OnPrimary;
            default:return Solid(hex);
        }
    }
}

public static class Motion {
    public static readonly DependencyProperty ButtonShadowProperty=DependencyProperty.RegisterAttached("ButtonShadow",typeof(DropShadowEffect),typeof(Motion));
    public static DropShadowEffect GetButtonShadow(DependencyObject element){return (DropShadowEffect)element.GetValue(ButtonShadowProperty);}
    internal static bool Enabled(bool preview){return !preview&&SystemParameters.ClientAreaAnimation;}
    static DoubleAnimationUsingKeyFrames Curve(double from,double to,int duration){
        var animation=new DoubleAnimationUsingKeyFrames{Duration=TimeSpan.FromMilliseconds(duration)};
        animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(from,KeyTime.FromTimeSpan(TimeSpan.Zero)));
        animation.KeyFrames.Add(new SplineDoubleKeyFrame(to,KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(duration)),new KeySpline(.22,1,.36,1)));
        return animation;
    }
    internal static AnimationClock Value(DependencyObject target,DependencyProperty property,double value,int duration,bool enabled){
        var element=target as UIElement;
        var animatable=target as Animatable;
        var from=(double)target.GetValue(property);
        AnimationClock clock=null;
        if(enabled&&from!=value){
            var animation=Curve(from,value,duration);
            animation.FillBehavior=FillBehavior.Stop;
            clock=animation.CreateClock();
        }
        if(element!=null)element.ApplyAnimationClock(property,clock);
        else if(animatable!=null)animatable.ApplyAnimationClock(property,clock);
        target.SetValue(property,value);
        return clock;
    }
    internal static void Progress(ProgressBar bar,double target,bool preview){
        if((double)bar.GetAnimationBaseValue(RangeBase.ValueProperty)==target)return;
        double from=bar.Value;
        bar.BeginAnimation(RangeBase.ValueProperty,null);
        bar.Value=target;
        if(!Enabled(preview)||from>=target)return;
        var change=Curve(from,target,260);
        change.FillBehavior=FillBehavior.Stop;
        bar.BeginAnimation(RangeBase.ValueProperty,change);
    }
    internal static void Enter(FrameworkElement element,bool preview,int duration,int direction=0){
        if(!Enabled(preview))return;
        var translate=element.RenderTransform as TranslateTransform;
        if(translate==null){translate=new TranslateTransform();element.RenderTransform=translate;}
        translate.BeginAnimation(direction==0?TranslateTransform.XProperty:TranslateTransform.YProperty,null);
        var slide=Curve(direction==0?5:direction*14,0,direction==0?duration:185);
        slide.FillBehavior=FillBehavior.Stop;
        translate.BeginAnimation(direction==0?TranslateTransform.YProperty:TranslateTransform.XProperty,slide);
        var fade=Curve(.78,1,duration);fade.FillBehavior=FillBehavior.Stop;
        element.BeginAnimation(UIElement.OpacityProperty,fade);
    }
    static readonly DependencyPropertyDescriptor PressedProperty=DependencyPropertyDescriptor.FromProperty(ButtonBase.IsPressedProperty,typeof(ButtonBase));
    internal static void Button(ButtonBase button,bool preview){
        var scale=new ScaleTransform();var offset=new TranslateTransform();var transform=new TransformGroup();
        transform.Children.Add(scale);transform.Children.Add(offset);
        button.RenderTransformOrigin=new Point(.5,.5);button.RenderTransform=transform;
        var shadow=new DropShadowEffect{Color=Color.FromRgb(3,10,20),Direction=270,ShadowDepth=2,BlurRadius=5,Opacity=.12};
        button.SetValue(ButtonShadowProperty,shadow);
        Action<bool> update=transition=>{
            bool pressed=button.IsEnabled&&button.IsPressed;
            bool raised=button.IsEnabled&&button.IsMouseOver;
            bool motion=Enabled(preview),animate=transition&&motion;
            int duration=pressed?80:150;
            double depth=pressed?1:2,opacity=pressed?.08:raised?.26:.12;
            double lift=pressed?1:raised?-1:0,size=pressed?.985:1;
            if(!motion||(double)scale.GetAnimationBaseValue(ScaleTransform.ScaleXProperty)!=size){
                Value(scale,ScaleTransform.ScaleXProperty,motion?size:1,duration,animate);
                Value(scale,ScaleTransform.ScaleYProperty,motion?size:1,duration,animate);
            }
            Value(offset,TranslateTransform.YProperty,motion?lift:0,duration,animate);
            shadow.ShadowDepth=depth;
            Value(shadow,DropShadowEffect.OpacityProperty,button.IsEnabled?opacity:0,duration,animate);
        };
        EventHandler pressChanged=(s,e)=>update(true);
        button.Loaded+=(s,e)=>{
            update(false);PressedProperty.AddValueChanged(button,pressChanged);
        };
        button.Unloaded+=(s,e)=>PressedProperty.RemoveValueChanged(button,pressChanged);
        button.MouseEnter+=(s,e)=>update(true);
        button.MouseLeave+=(s,e)=>update(true);
        button.IsEnabledChanged+=(s,e)=>update(true);
    }
    internal static void Dialog(Window window,bool preview){
        window.SourceInitialized+=(s,e)=>MorandiTheme.StyleWindow(window);
        window.Loaded+=(s,e)=>{
            var root=window.Template.FindName("DialogCard",window) as FrameworkElement??window.Content as FrameworkElement;
            if(root!=null)Enter(root,preview,240);
        };
    }
    internal static void Close(Window window,bool? result,bool preview){
        if(!Enabled(preview)){if(result.HasValue)window.DialogResult=result;else window.Close();return;}
        var animation=Curve(window.Opacity,0,120);
        animation.Completed+=(s,e)=>{
            if(!window.IsVisible)return;
            if(result.HasValue)window.DialogResult=result;else window.Close();
        };
        window.BeginAnimation(UIElement.OpacityProperty,animation,HandoffBehavior.SnapshotAndReplace);
    }
}
}
