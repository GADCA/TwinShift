using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using System.Windows.Automation;
using Path=System.IO.Path;

internal sealed class Usage {
    public int? slot {get;set;}
    public int minutes {get;set;}
    public double left {get;set;}
    public long reset {get;set;}
    public string Title {
        get {return minutes==10080 ? "每周" : minutes%60==0 ? (minutes/60)+" 小时" : minutes+" 分钟";}
    }
}

internal sealed class Profile {
    public string id {get;set;}
    public string name {get;set;}
    public string email {get;set;}
    public string key {get;set;}
    public string status {get;set;}
    public long updated {get;set;}
    public string plan {get;set;}
    public string credits {get;set;}
    public Usage[] windows {get;set;}
}

internal sealed partial class Picker : Window {
    internal const string Caption="TwinShift";
    static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".chatgpt-switcher");
    static readonly Brush Ink=Paint("#151515"), Gray=Paint("#787878"), Line=Paint("#E6E6E6");
    static readonly Brush Hover=Paint("#F5F5F5");
    static readonly DateTime Epoch=new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc);
    static Brush Paint(string color) { return (Brush)new BrushConverter().ConvertFromString(color); }
    static TextBlock Label(string text,double size,Brush color,bool bold=false) {
        return new TextBlock {Text=text,FontSize=size,Foreground=color,VerticalAlignment=VerticalAlignment.Center,
            FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,TextTrimming=TextTrimming.CharacterEllipsis};
    }
    static Button ButtonFor(object content,double radius,bool primary=false) {
        var face=new FrameworkElementFactory(typeof(Border));
        face.SetValue(Border.CornerRadiusProperty,new CornerRadius(radius));
        face.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Button.BackgroundProperty));
        var presenter=new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(ContentPresenter.VerticalAlignmentProperty,VerticalAlignment.Center);
        presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty,HorizontalAlignment.Stretch);
        face.AppendChild(presenter);
        var button=new Button {Content=content,Cursor=Cursors.Hand,Foreground=primary?Brushes.White:Ink,
            Template=new ControlTemplate(typeof(Button)){VisualTree=face}};
        Action style=delegate {
            button.Background=primary ? (!button.IsEnabled?Paint("#A9A9A9"):button.IsMouseOver?Paint("#333333"):Ink)
                : button.IsMouseOver && button.IsEnabled ? Hover : Brushes.Transparent;
        };
        button.MouseEnter+=delegate{style();}; button.MouseLeave+=delegate{style();};
        button.IsEnabledChanged+=delegate{style();}; style();
        return button;
    }
    static void Place(Panel panel,FrameworkElement child,double x,double y) {
        Canvas.SetLeft(child,x); Canvas.SetTop(child,y); panel.Children.Add(child);
    }
    static System.Windows.Shapes.Path Stroke(string shape,double width,Brush color) {
        return new System.Windows.Shapes.Path {Data=Geometry.Parse(shape),Stroke=color,StrokeThickness=width,
            StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round};
    }
    static Border Card(double radius) {
        return new Border {Background=Brushes.White,BorderBrush=Paint("#DFDFDF"),BorderThickness=new Thickness(1),
            CornerRadius=new CornerRadius(radius),Effect=new DropShadowEffect {
              ShadowDepth=4,Direction=270,Opacity=.13,BlurRadius=17,Color=Colors.Black}};
    }
    sealed class Row {
        public Button button;
        public TextBlock name,email,initial;
        public Ellipse photo;
        public FrameworkElement check;
        public Button trigger;
        public Ellipse halo;
        public Border diamond;
        public TextBlock empty;
        public readonly System.Windows.Shapes.Path[] arcs=new System.Windows.Shapes.Path[2];
        public Profile data;

    }
    readonly Client client;
    readonly Row[] rows=new Row[2];
    readonly TextBlock status,action;
    readonly Button close;
    internal readonly Button start;
    readonly StackPanel body=new StackPanel();
    bool running,chosen;
    int selected=-1,active=-1;
    readonly ManualResetEvent loaded=new ManualResetEvent(false);
    readonly DispatcherTimer timer=new DispatcherTimer {Interval=TimeSpan.FromSeconds(15)};
    public Picker(Client backend,string preset) {
        client=backend;
        Title=Caption;
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        WindowStyle=WindowStyle.None;
        ResizeMode=ResizeMode.NoResize;
        AllowsTransparency=true;
        Background=Brushes.Transparent;
        SizeToContent=SizeToContent.WidthAndHeight;
        FontFamily=new FontFamily("Segoe UI, Microsoft YaHei UI");
        TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
        var frame=Card(22);
        frame.Margin=new Thickness(16,12,16,21);
        Content=frame;
        frame.Child=body;
        body.Width=388;
        var header=new Canvas {Height=57,Background=Brushes.Transparent};
        body.Children.Add(header);
        header.MouseLeftButtonDown+=delegate(object s,MouseButtonEventArgs e){
            if(e.ButtonState==MouseButtonState.Pressed)DragMove();
        };
        using(var icon=System.Drawing.Icon.ExtractAssociatedIcon(System.Windows.Forms.Application.ExecutablePath)) {
            Icon=System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(icon.Handle,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
        }
        Place(header,Stroke("M1,8 L20,8 L15,3 M21,15 L2,15 L7,20",2.3,Ink),23,19);
        Place(header,Label("TwinShift",17,Ink,true),54,18);
        var x=new Canvas{Width=30,Height=30};
        Place(x,Stroke("M9.5,9.5 L20.5,20.5 M20.5,9.5 L9.5,20.5",1.6,Ink),0,0);
        close=ButtonFor(x,16);
        AutomationProperties.SetName(close,"关闭");
        close.Click+=delegate{Close();};
        Place(header,close,343,15);
        rows[0]=AddRow(0); rows[1]=AddRow(1);
        HookUsage();
        body.Children.Add(new Border {Height=1,Background=Line,Margin=new Thickness(22,10,22,0)});
        status=Label("",13,Gray);
        status.TextWrapping=TextWrapping.Wrap;
        status.Margin=new Thickness(23,12,23,0);
        status.Visibility=Visibility.Collapsed;
        body.Children.Add(status);
        action=Label("打开 ChatGPT",15,Brushes.White,true);
        action.HorizontalAlignment=HorizontalAlignment.Center;
        start=ButtonFor(action,22,true);
        start.Margin=new Thickness(21,17,21,20);
        start.Height=43; start.IsDefault=true; start.IsEnabled=false;
        start.Click+=delegate{BeginLaunch();};
        body.Children.Add(start);
        if(preset=="A" || preset=="B") SelectRow(preset=="A"?0:1);
        PreviewKeyDown+=delegate(object s,KeyEventArgs e) {
            if(running) return;
            if(e.Key==Key.Escape) {
                e.Handled=true;
                if(floating!=null)Dismiss();else Close();
                return;
            }
            if(expanded && e.Key==Key.Enter) {
                e.Handled=true;
                if(owner.trigger.IsKeyboardFocused)Dismiss();
                return;
            }
            if(e.Key==Key.Up || e.Key==Key.Down)Dismiss();
            if(e.Key==Key.Up || e.Key==Key.Down) {SelectRow(e.Key==Key.Up?0:1);e.Handled=true;}
        };
        Closing+=delegate(object s,CancelEventArgs e){if(running)e.Cancel=true;};
        Closed+=delegate{timer.Stop();};
        timer.Tick+=delegate{
            foreach(var r in rows)if(r.data.windows!=null && r.data.windows.Any(w=>w.reset<=(DateTime.UtcNow-Epoch).TotalSeconds)) {
                r.data.windows=Current(r.data);
                if(r.data.status=="ready")r.data.status="expired";
                DrawUsage(r);
            }
        };
        if(backend is Switch) ContentRendered+=LoadData;
        else loaded.Set();
    }

    Row AddRow(int index) {
        var r=new Row();
        var panel=new Canvas {Height=67,Width=364};
        r.photo=new Ellipse {Height=36,Width=36,Fill=Line};
        Place(panel,r.photo,12,15);
        r.initial=Label("",15,Gray,true); r.initial.Width=36; r.initial.TextAlignment=TextAlignment.Center;
        Place(panel,r.initial,12,22);
        r.name=Label("正在读取账号…",17,Ink); r.name.Width=220;
        r.email=Label("",14.5,Gray); r.email.Width=220;
        Place(panel,r.name,60,9); Place(panel,r.email,60,33);
        CreateMeter(r);
        r.check=Stroke("M1,10 L7,16 L18,2",1.75,Ink);
        r.check.Visibility=Visibility.Hidden;
        Place(panel,r.check,334,24);
        r.button=ButtonFor(panel,13);
        r.button.Click+=delegate{SelectRow(index);};
        var layer=new Grid{Margin=new Thickness(12,0,12,0)};
        layer.Children.Add(r.button);
        r.trigger.HorizontalAlignment=HorizontalAlignment.Left;
        r.trigger.Margin=new Thickness(284,0,0,0);
        layer.Children.Add(r.trigger);
        body.Children.Add(layer);
        r.data=new Profile{id=index==0?"A":"B",status="loading"};
        DrawUsage(r);
        return r;
    }

    static bool Motion {get {return SystemParameters.ClientAreaAnimation;}}
    static void Ease(IAnimatable target,DependencyProperty prop,double from,double to,int ms,Action done=null) {
        var value=(DependencyObject)target;
        target.BeginAnimation(prop,null);
        value.SetValue(prop,to);
        if(!Motion || Math.Abs(to-from)<.0001) {if(done!=null)done();return;}
        var anim=new DoubleAnimation(from,to,TimeSpan.FromMilliseconds(ms)){
            EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop};
        if(done!=null)anim.Completed+=delegate{done();};
        target.BeginAnimation(prop,anim);
    }
    static void Fade(UIElement item,double to,int ms) {
        Ease(item,OpacityProperty,item.Opacity,to,ms);
    }
    static Usage[] Current(Profile p) {
        return (p.windows??new Usage[0]).Where(w=>w!=null && w.reset>(DateTime.UtcNow-Epoch).TotalSeconds &&
            w.reset<4102444800L && w.left>=0 && w.left<=100 && w.minutes>0).Take(2).ToArray();
    }
    static string Percent(Usage w) {return "剩余 "+w.left.ToString("0.#")+"%";}
    static string Message(Profile p,Usage[] valid) {
        string state=p.status=="signedout"?"请在官方客户端登录":
            p.status=="loading" || p.status=="cached"?"正在更新…":
            p.status=="error"?"暂时无法更新":valid.Length==0?"已过重置时间，请重新打开选择器":
            p.status=="expired" || valid.Length<(p.windows??new Usage[0]).Length?"部分额度待刷新":"";
        if(state!="" && valid.Length>0 && p.updated>0 && p.updated<4102444800L)
            state="上次数据 "+Epoch.AddSeconds(p.updated).ToLocalTime().ToString("M/d HH:mm")+" · "+state;
        return state;
    }

    // Reference measurements are physical pixels at 144 DPI. WPF lays out in DIPs.
    const double ReferenceScale=144.0/96.0;
    static FrameworkElement SummaryLine(string text) {
        // A semibold fallback jumps straight to YaHei Bold. Use regular outlines
        // with a small optical weight correction, centering the ink, not the em box.
        var face=new Typeface(new FontFamily("Segoe UI, Microsoft YaHei UI"),
            FontStyles.Normal,FontWeights.Normal,FontStretches.Normal);
        var format=new FormattedText(text,System.Globalization.CultureInfo.GetCultureInfo("zh-CN"),
            FlowDirection.LeftToRight,face,18.45/ReferenceScale,Brushes.White,1.0);
        var ink=format.BuildGeometry(new Point());
        var bounds=ink.Bounds;
        var line=new Canvas{Width=bounds.Width,Height=23/ReferenceScale,HorizontalAlignment=HorizontalAlignment.Center};
        AutomationProperties.SetName(line,text);
        // Optical offset measured against the 144 DPI reference. Its pair of
        // 18 px ink rows leaves 19 px total, split 9 above and 10 below.
        Place(line,new System.Windows.Shapes.Path{Data=ink,Fill=Brushes.White,Stroke=Brushes.White,
            StrokeThickness=.29/ReferenceScale,StrokeLineJoin=PenLineJoin.Round},
            .25/ReferenceScale-bounds.X,(line.Height-bounds.Height)/2-bounds.Y-.5/ReferenceScale);
        return line;
    }
    internal static Border Summary(Profile p,Usage[] windows) {
        var card=Card(19/ReferenceScale);
        card.MinWidth=212/ReferenceScale;
        card.BorderThickness=new Thickness(0);
        card.Background=Paint("#1A1C1F");
        card.Effect=new DropShadowEffect{ShadowDepth=5,Direction=270,BlurRadius=15,Opacity=.18};
        card.Padding=new Thickness(16/ReferenceScale,7/ReferenceScale,16/ReferenceScale,7/ReferenceScale);
        var list=new StackPanel();
        foreach(var w in windows)list.Children.Add(SummaryLine(w.Title+"限额 · "+Percent(w)));
        string state=Message(p,windows);
        if(state!="")list.Children.Add(new TextBlock {Text=state,FontSize=11,Foreground=Paint("#E6E6E6"),
            TextAlignment=TextAlignment.Center,Margin=new Thickness(0,2,0,2)});
        card.Child=list;
        return card;
    }

    static Grid DetailLine(string title,string value,Usage window) {
        var line=new Grid{Background=Brushes.Transparent,Margin=new Thickness(16,0,20,0)};
        line.RowDefinitions.Add(new RowDefinition{Height=new GridLength(window==null?39:25)});
        if(window!=null)line.Margin=new Thickness(16,7,20,6);
        var label=Label(title,16,Ink);
        label.HorizontalAlignment=HorizontalAlignment.Left;
        line.Children.Add(label);
        var right=Label(value,16,Ink);
        right.HorizontalAlignment=HorizontalAlignment.Right;
        line.Children.Add(right);
        if(window!=null) {
            var time=Epoch.AddSeconds(window.reset).ToLocalTime();
            line.RowDefinitions.Add(new RowDefinition{Height=new GridLength(21)});
            var reset=Label(time.ToString("M 月 d 日 HH:mm",System.Globalization.CultureInfo.InvariantCulture)+" 重置",14,Gray);
            reset.HorizontalAlignment=HorizontalAlignment.Left;
            Grid.SetRow(reset,1);
            line.Children.Add(reset);
            AutomationProperties.SetHelpText(line,reset.Text);
        }
        return line;
    }
    internal static Border UsagePanel(Profile p,Usage[] windows,Action manage=null) {
        var card=Card(21);
        card.Width=326;
        card.BorderBrush=Paint("#DFE1E3");
        var list=new StackPanel();
        var heading=Label(String.IsNullOrWhiteSpace(p.plan)?"额度来源：暂不可用":"额度来源：你的 "+p.plan+" 套餐",
            16,Paint("#939699"));
        heading.Margin=new Thickness(16,0,16,0);
        list.Children.Add(new Border {Height=48,Child=heading});
        list.Children.Add(new Border {Height=1,Background=Line,Margin=new Thickness(16,0,16,7)});
        foreach(var w in windows)
            list.Children.Add(DetailLine(w.Title+(w.minutes==10080?"限额":"用量上限"),Percent(w),w));
        list.Children.Add(DetailLine("额度",String.IsNullOrEmpty(p.credits)?"—":"额度："+p.credits,null));
        string msg=Message(p,windows);
        if(msg!="") {
            var foot=Label(msg,13,Gray);
            foot.Margin=new Thickness(16,0,16,5);
            list.Children.Add(foot);
        }
        list.Children.Add(new Border{Height=1,Background=Line,Margin=new Thickness(16,7,16,0)});
        var text=Label("管理用量",16,Ink);
        text.Margin=new Thickness(10,0,10,0);
        var button=ButtonFor(text,14);
        button.Margin=new Thickness(6,5,6,6);
        button.Height=40;
        AutomationProperties.SetName(button,"管理用量");
        button.ToolTip="在默认浏览器打开官方用量页，请核对网页当前账号";
        button.Click+=delegate{if(manage!=null)manage();};
        list.Children.Add(button);
        card.Child=list;
        return card;
    }

    // Hover hints never capture the pointer. Clicked menus stay up while the
    // pointer travels into the menu, with at most one menu for both accounts.
    readonly DispatcherTimer delay=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(190)};
    Row pending,owner;
    Popup floating;
    bool expanded;
    static CustomPopupPlacement[] Positions(Size size,Size target,Point offset) {
        double center=(target.Width-size.Width)/2;
        return new[]{
            new CustomPopupPlacement(new Point(center,10-size.Height),PopupPrimaryAxis.Horizontal),
            new CustomPopupPlacement(new Point(center,target.Height-10),PopupPrimaryAxis.Horizontal)};
    }
    void HookUsage() {
        delay.Tick+=delegate {
            delay.Stop();
            if(pending!=null && pending.trigger.IsMouseOver && !running && !expanded)
                ShowUsage(pending,false);
            pending=null;
        };
        PreviewMouseDown+=delegate(object sender,MouseButtonEventArgs e) {
            if(!expanded || rows.Any(r=>r.trigger.IsMouseOver))return;
            Dismiss();
            if(!close.IsMouseOver)e.Handled=true;
        };
        Deactivated+=delegate {Dismiss(true);};
        LocationChanged+=delegate {Dismiss(true);};
        Closed+=delegate {Dismiss(true);};
    }
    void Dismiss(bool immediate=false) {
        delay.Stop();pending=null;
        var pop=floating;
        if(pop==null)return;
        floating=null;expanded=false;
        var old=owner; owner=null;
        Highlight(old);
        var panel=(Border)pop.Child;
        pop.IsHitTestVisible=false;
        if(immediate) {pop.IsOpen=false;return;}
        var move=(TranslateTransform)panel.RenderTransform;
        Ease(move,TranslateTransform.YProperty,move.Y,3,105);
        Ease(panel,OpacityProperty,panel.Opacity,0,105,delegate{pop.IsOpen=false;});
    }
    void Highlight(Row r) {
        Fade(r.halo,(owner==r && expanded)||r.trigger.IsMouseOver?1:0,135);
    }
    void Manage() {
        Dismiss();
        try { Process.Start(new ProcessStartInfo("https://chatgpt.com/codex/settings/usage"){UseShellExecute=true}); }
        catch(Exception) {
            status.Foreground=Gray;status.Text="无法打开浏览器，请在 ChatGPT 设置中查看用量。";
            status.Visibility=Visibility.Visible;
        }
    }
    void RefreshPopup(Row row,Usage[] valid) {
        if(owner!=row || floating==null)return;
        var container=(Border)floating.Child;
        var card=expanded?UsagePanel(row.data,valid,Manage):Summary(row.data,valid);
        TextBlock.SetFontFamily(card,new FontFamily("Segoe UI, Microsoft YaHei UI"));
        TextOptions.SetTextFormattingMode(card,TextFormattingMode.Display);
        container.Child=card;
    }
    void ShowUsage(Row row,bool detail) {
        if(running)return;
        bool toggle=expanded && owner==row;
        Dismiss();
        if(toggle)return;
        owner=row;expanded=detail;
        Highlight(row);
        var move=new TranslateTransform();
        var container=new Border {Padding=new Thickness(18,16,18,14),RenderTransform=move};
        floating=new Popup {AllowsTransparency=true,StaysOpen=true,IsHitTestVisible=detail,PlacementTarget=row.trigger,
            Placement=PlacementMode.Custom,CustomPopupPlacementCallback=Positions,Child=container};
        container.PreviewKeyDown+=delegate(object s,KeyEventArgs e){
            if(e.Key==Key.Escape){e.Handled=true;Dismiss();row.trigger.Focus();}
        };
        RefreshPopup(row,Current(row.data));
        floating.IsOpen=true;
        Ease(move,TranslateTransform.YProperty,detail?7:4,0,detail?185:145);
        Ease(container,OpacityProperty,0,1,detail?155:115);
    }

    static System.Windows.Shapes.Path Arc(Canvas canvas,double start,double sweep,Brush color) {
        const double radius=13.4;
        Func<double,Point> at=a=>new Point(20+radius*Math.Cos(a*Math.PI/180),20+radius*Math.Sin(a*Math.PI/180));
        var fig=new PathFigure{StartPoint=at(start)};
        fig.Segments.Add(new ArcSegment(at(start+sweep),new Size(radius,radius),0,Math.Abs(sweep)>180,
            sweep>0?SweepDirection.Clockwise:SweepDirection.Counterclockwise,true));
        var arc=new System.Windows.Shapes.Path {Stroke=color,StrokeThickness=2.1,StrokeStartLineCap=PenLineCap.Round,
            StrokeEndLineCap=PenLineCap.Round,StrokeDashCap=PenLineCap.Round,Data=new PathGeometry(new[]{fig})};
        canvas.Children.Add(arc);
        return arc;
    }
    void CreateMeter(Row r) {
        var c=new Canvas {Width=40,Height=40,Background=Brushes.Transparent};
        r.halo=new Ellipse{Width=40,Height=40,Fill=Paint("#EDEEF0"),Opacity=0};
        c.Children.Add(r.halo);
        for(int i=0;i<2;i++) {
            double angle=i==0?220:190, sweep=i==0?100:-200;
            Arc(c,angle,sweep,Paint("#DDDFE1"));
            var arc=Arc(c,angle,sweep,Paint("#616466"));
            double length=13.4*Math.Abs(sweep)*Math.PI/180/arc.StrokeThickness;
            arc.StrokeDashArray=new DoubleCollection {length,length+1};
            arc.StrokeDashOffset=length;
            arc.Opacity=0;
            r.arcs[i]=arc;
        }
        r.diamond=new Border {Width=9,Height=9,Background=Paint("#C9CBCD"),CornerRadius=new CornerRadius(2.4),
            RenderTransformOrigin=new Point(.5,.5),RenderTransform=new RotateTransform(45)};
        Place(c,r.diamond,15.5,15.5);
        r.empty=Label("–",13,Gray); Place(c,r.empty,16,10);
        r.trigger=ButtonFor(c,20);
        r.trigger.Height=r.trigger.Width=40;
        r.trigger.VerticalAlignment=VerticalAlignment.Center;
        r.trigger.MouseEnter+=delegate {
            Highlight(r);
            if(expanded || running)return;
            delay.Stop();pending=r;delay.Start();
        };
        r.trigger.MouseLeave+=delegate {
            if(pending==r){pending=null;delay.Stop();}
            if(owner==r && !expanded)Dismiss();
            Highlight(r);
        };
        r.trigger.Click+=delegate{ShowUsage(r,true);};
        r.trigger.RenderTransformOrigin=new Point(.5,.5);
        var scale=new ScaleTransform();
        r.trigger.RenderTransform=scale;
        Action<double> press=to=>{
            Ease(scale,ScaleTransform.ScaleXProperty,scale.ScaleX,to,140);
            Ease(scale,ScaleTransform.ScaleYProperty,scale.ScaleY,to,140);
        };
        r.trigger.PreviewMouseLeftButtonDown+=delegate{press(.92);};
        r.trigger.LostMouseCapture+=delegate{press(1);};
    }
    void DrawUsage(Row r) {
        var p=r.data;
        var valid=Current(p);
        for(int i=0;i<2;i++) {
            var w=valid.FirstOrDefault(v=>(v.slot??(v.minutes==10080?1:0))==i);
            var arc=r.arcs[i];
            double fraction=w==null?0:w.left/100;
            double target=arc.StrokeDashArray[0]*(1-fraction);
            Ease(arc,System.Windows.Shapes.Shape.StrokeDashOffsetProperty,arc.StrokeDashOffset,target,400);
            Fade(arc,fraction==0?0:p.status=="ready"?1:.55,165);
        }
        r.empty.Visibility=valid.Length==0?Visibility.Visible:Visibility.Hidden;
        r.diamond.Visibility=valid.Length==0?Visibility.Hidden:Visibility.Visible;
        AutomationProperties.SetName(r.trigger,(p.name??p.id)+" 的用量");
        AutomationProperties.SetHelpText(r.trigger,String.Join("，",valid.Select(w=>w.Title+"限额 "+Percent(w))));
        RefreshPopup(r,valid);
    }

    internal void Update(Profile p) {
        if(p==null || (p.id!="A" && p.id!="B"))return;
        var r=rows[p.id=="A"?0:1];
        if(p.email==null || (p.status=="loading" && p.key==r.data.key && r.data.status=="cached")) {
            r.data.status=p.status; p=r.data;
        }
        r.data=p;
        bool known=!String.IsNullOrEmpty(p.email);
        r.name.Text=known?p.name:"账号 "+p.id;
        r.email.Text=known?p.email:p.status=="signedout"?"尚未登录":"暂时无法读取资料";
        r.initial.Text=String.IsNullOrEmpty(r.name.Text)?p.id:r.name.Text.Substring(0,1).ToUpperInvariant();
        r.photo.Fill=Line;
        if(known && Regex.IsMatch(p.key??"","^[0-9a-f]{64}$")) {
            try {
                var image=new BitmapImage();
                using(var stream=File.OpenRead(Path.Combine(Root,"profiles",p.key+".jpg"))) {
                    image.BeginInit(); image.CacheOption=BitmapCacheOption.OnLoad;
                    image.DecodePixelWidth=112; image.StreamSource=stream; image.EndInit();
                }
                r.photo.Fill=new ImageBrush(image) {Stretch=Stretch.UniformToFill};
                r.initial.Text="";
            } catch(Exception) { /* Keep initials when an avatar is unavailable. */ }
        }
        AutomationProperties.SetName(r.button,r.name.Text+" "+r.email.Text);
        DrawUsage(r);
    }
    internal void SelectRow(int index) {
        if(running)return;
        chosen=true; selected=index;
        for(int i=0;i<2;i++) {
            rows[i].check.Visibility=i==index?Visibility.Visible:Visibility.Hidden;
            AutomationProperties.SetItemStatus(rows[i].button,i==index?"已选中":"");
        }
        start.IsEnabled=true;
        action.Text=active>=0 && active!=selected?"切换账号":"打开 ChatGPT";
        status.Visibility=Visibility.Collapsed;
    }
    void Post(Action task) { Dispatcher.BeginInvoke(task); }
    void LoadData(object sender,EventArgs args) {
        ContentRendered-=LoadData;
        timer.Start();
        ThreadPool.QueueUserWorkItem(delegate {
            try {
                Snapshot state=client.Observe();
                string previous=state.IsMain?state.Profile:File.ReadAllText(Path.Combine(Root,"last-profile")).Trim();
                Post(delegate {
                    if(running)return;
                    active=state.IsMain?(state.Profile=="A"?0:1):-1;
                    if(chosen)SelectRow(selected);
                    else if(previous=="A" || previous=="B")SelectRow(previous=="A"?0:1);
                });
            } catch(Exception) { }
        });
        ThreadPool.QueueUserWorkItem(delegate {
            try {
                string app=Switch.Resolve();
                Switch.ValidateB(app);
                string exe=Path.Combine(Path.GetDirectoryName(app),"resources","codex.exe");
                string dir=AppDomain.CurrentDomain.BaseDirectory;
                string python=Switch.Python();
                var job=new ProcessStartInfo(python,"-I -B \""+Path.Combine(dir,"profiles.py")+"\" \""+exe+"\""){
                    WorkingDirectory=dir,UseShellExecute=false,RedirectStandardOutput=true,CreateNoWindow=true};
                var json=new JavaScriptSerializer();
                using(var proc=Process.Start(job)) {
                    string line;
                    while((line=proc.StandardOutput.ReadLine())!=null) {
                        Profile p=json.Deserialize<Profile>(line);
                        Post(delegate{Update(p);});
                    }
                    proc.WaitForExit();
                }
            } catch(Exception) { }
            finally {
                loaded.Set();
                Post(delegate{
                    foreach(var r in rows) if(r.data.status=="loading" || r.data.status=="cached")
                        Update(new Profile{id=r.data.id,status="error"});
                });
            }
        });
    }

    void BeginLaunch() {
        if(running || selected<0)return;
        string id=selected==0?"A":"B";
        string selectedKey=rows[selected].data.key;
        Dismiss(true);
        running=true;
        foreach(var row in rows)row.trigger.IsEnabled=false;
        close.IsEnabled=start.IsEnabled=rows[0].button.IsEnabled=rows[1].button.IsEnabled=false;
        timer.Stop();
        action.Text="请稍候…";
        status.Visibility=Visibility.Visible;
        status.Foreground=Gray;
        status.Text="正在核对账号…";
        var worker=new BackgroundWorker {WorkerReportsProgress=true};
        worker.DoWork+=delegate {
            if(!loaded.WaitOne(18000))throw new InvalidOperationException("账号查询尚未结束，请稍后重试。");
            // Flush earlier UI updates before using the selection made during refresh.
            bool changed=false;
            Dispatcher.Invoke(DispatcherPriority.Normal,new Action(delegate {
                changed=!String.IsNullOrEmpty(selectedKey) && rows[selected].data.key!=selectedKey;
            }));
            if(changed)throw new InvalidOperationException("登录账号已变化，请核对后重新选择。");
            client.Run(id,msg=>worker.ReportProgress(0,msg));
        };
        worker.ProgressChanged+=delegate(object s,ProgressChangedEventArgs e){status.Text=(string)e.UserState;};
        worker.RunWorkerCompleted+=delegate(object s,RunWorkerCompletedEventArgs e) {
            running=false;worker.Dispose();
            if(e.Error==null){Close();return;}
            timer.Start();
            foreach(var row in rows)row.trigger.IsEnabled=true;
            close.IsEnabled=rows[0].button.IsEnabled=rows[1].button.IsEnabled=true;
            SelectRow(selected);
            status.Foreground=Paint("#A3441C");status.Visibility=Visibility.Visible;
            status.Text=e.Error is InvalidOperationException?e.Error.Message:"未能安全完成操作。请检查客户端后重试。";
        };
        worker.RunWorkerAsync();
    }
}
