using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.IO;
using System.Web.Script.Serialization;
using System.Threading;

sealed class FakeClient : Client {
    public Snapshot Initial = new Snapshot();
    public int Observations, Waits, ActivityResult, Remaining, Starts, Syncs, Quits, Focus, Success;
    public bool Block, Reappears, FailSync, NoWindow, WrongWindow;
    public string Target;
    public int AfterStart;
    public bool Jitter,Missing,Double;

    public override Snapshot Observe() {
        Observations++;
        if (Starts==0) return Initial;
        AfterStart++;
        if (Jitter) {
            if (AfterStart==1) return new Snapshot("unknown");
            if (AfterStart==2) return new Snapshot("multiple");
            if (AfterStart==3) return new Snapshot(Target=="A"?"B":"A",99,99,true);
            if (AfterStart==4) throw new System.ComponentModel.Win32Exception();
            if (AfterStart==7) return new Snapshot(Target,22,200,false);
        }
        if (Missing) return new Snapshot("unknown");
        if (Double) return new Snapshot("multiple");
        if (NoWindow) return new Snapshot("waiting");
        return new Snapshot(WrongWindow ? "B" : Target,22,200,true);
    }
    public override bool Occupied() {
        return Block || (Reappears && Syncs>0) || Remaining-- > 0;
    }
    public override void Wait(int delay) { Waits++; }
    public override void Present(Snapshot s,bool quit) { if(quit) Quits++; else Focus++; }
    public override int Activity(Snapshot s) { return ActivityResult; }
    public override void Validate(string id) { }
    public override void Sync(string id) { Syncs++; if (FailSync) throw new InvalidOperationException(); }
    public override void Launch(string id) { Starts++; Target=id; }
    public override void Confirm(string id) { Success++; }
}

internal sealed partial class Picker {
    internal void VerifyUsage() {
        int original=selected;
        var a=rows[0];var b=rows[1];
        ShowUsage(a,false);
        if(!floating.IsOpen || expanded || owner!=a)throw new Exception("hover");
        a.trigger.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(!expanded || !floating.IsOpen || owner!=a)throw new Exception("click after hover");
        b.trigger.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(!expanded || owner!=b || !floating.IsOpen)throw new Exception("different meter");
        b.trigger.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(floating!=null || expanded || selected!=original)throw new Exception("toggle");
        for(int i=0;i<10;i++) {
            ShowUsage(a,false);Dismiss();
            a.trigger.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dismiss();
        }
        if(original!=selected || running || floating!=null)throw new Exception("selection changed");
        Console.WriteLine("hover, click, switch meter, dismiss, rapid toggle and independent selection OK");
    }
}

static class PickerTests {
    static void Verify(bool test) { if(!test) throw new Exception("check failed"); }
    static void Check(string name, FakeClient f,string id,int starts,int syncs,int success,int quits=0,int focus=0) {
        try { f.Run(id, s=>{}); Verify(success>0 || focus>0); }
        catch(InvalidOperationException) { Verify(success==0 && focus==0); }
        Verify(f.Starts==starts && f.Syncs==syncs && f.Success==success && f.Quits==quits && f.Focus==focus);
        Console.WriteLine(name+" OK");
    }
    static RenderTargetBitmap Render(FrameworkElement ui,int dpi) {
        ui.UpdateLayout();
        var bitmap=new RenderTargetBitmap((int)Math.Ceiling(ui.ActualWidth*dpi/96),(int)Math.Ceiling(ui.ActualHeight*dpi/96),dpi,dpi,PixelFormats.Pbgra32);
        bitmap.Render(ui);
        return bitmap;
    }
    static void Save(FrameworkElement ui,string file) {
        var bitmap=Render(ui,144);
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using(var stream=File.Create(file))png.Save(stream);
    }
    static void CheckTypography(string dir) {
        foreach(var pair in new[]{new[]{88,51},new[]{0,0},new[]{1,11},new[]{100,100},new[]{7,83}}) {
            var p=new Profile{status="ready",windows=new[]{
                new Usage{minutes=300,left=pair[0]},new Usage{minutes=10080,left=pair[1]}}};
            var bubble=Picker.Summary(p,p.windows);
            TextOptions.SetTextFormattingMode(bubble,TextFormattingMode.Display);
            var wrap=new Border {Child=bubble,Padding=new Thickness(16)};
            wrap.Measure(new Size(500,500));wrap.Arrange(new Rect(wrap.DesiredSize));
            if(dir!=null && pair[0]==88)Save(wrap,Path.Combine(dir,"hover-reference-values.png"));
            foreach(int dpi in new[]{96,120,144,192}) {
                var image=Render(wrap,dpi);
                int w=image.PixelWidth,h=image.PixelHeight;
                var pixels=new byte[w*h*4];image.CopyPixels(pixels,w*4,0);
                int top=h,bottom=-1,first=h,last=-1;
                int[] rowTop={h,h},rowEnd={-1,-1};
                double[] ink={0,0};
                int[] left={w,w},right={-1,-1};
                for(int y=0;y<h;y++)for(int x=0;x<w;x++) {
                    int offset=(y*w+x)*4;
                    if(pixels[offset+3]>=160) {top=Math.Min(top,y);bottom=Math.Max(bottom,y);}
                    int k=y<h/2?0:1;
                    ink[k]+=Math.Max(0,pixels[offset+1]-28)/227.0;
                    if(pixels[offset+1]<60)continue;
                    rowTop[k]=Math.Min(rowTop[k],y);rowEnd[k]=Math.Max(rowEnd[k],y);
                    first=Math.Min(first,y);last=Math.Max(last,y);
                    left[k]=Math.Min(left[k],x);right[k]=Math.Max(right[k],x);
                }
                if(dpi==144)Console.WriteLine("hover {0}/{1}: height {2}, padding {3}/{4}, ink widths {5}/{6}",
                    pair[0],pair[1],bottom-top+1,first-top,bottom-last,right[0]-left[0]+1,right[1]-left[1]+1);
                Verify(first>top && last<bottom && Math.Abs((first-top)-(bottom-last))<=1);
                for(int k=0;k<2;k++)Verify(right[k]>left[k] && Math.Abs(left[k]+right[k]+1-w)<=2);
                if(dpi==144 && pair[0]==88) {
                    Verify(w-48==212 && bottom-top+1==60 && rowTop[1]-rowTop[0]==23);
                    for(int k=0;k<2;k++) {
                        Verify(Math.Abs(right[k]-left[k]+1-(k==0?179:165))<=1);
                        Verify(Math.Abs(rowEnd[k]-rowTop[k]+1-18)<=1);
                        Verify(Math.Abs(ink[k]-(k==0?1055:1069))<55);
                    }
                }
            }
        }
        Console.WriteLine("20 hover typography checks OK");
    }
    [STAThread] static void Main(string[] args) {
        if(args.Length==2 && args[0]=="--typography"){CheckTypography(args[1]);return;}
        if(args.Length==0) CheckTypography(null);
        var a=new Snapshot("A",1,100,true);
        Check("fresh",new FakeClient(),"A",1,1,1);
        Check("visible same",new FakeClient {Initial=a},"A",0,0,0,0,1);
        Check("one graceful switch",new FakeClient {Initial=a,Remaining=9},"B",1,1,1,1);
        Check("busy task",new FakeClient {Initial=a,ActivityResult=11},"B",0,0,0);
        Check("two existing",new FakeClient {Initial=new Snapshot("multiple")},"B",0,0,0);
        Check("unknown",new FakeClient {Initial=new Snapshot("unknown")},"A",0,0,0);
        Check("tray stays",new FakeClient {Initial=new Snapshot("A",1,100,false),Block=true},"B",0,0,0);
        Check("shutdown in progress",new FakeClient {Initial=new Snapshot("waiting"),Remaining=35},"B",1,1,1);
        Check("quit declined",new FakeClient {Initial=a,Block=true},"B",0,0,0,1);
        Check("sync failed",new FakeClient {FailSync=true},"B",0,1,0);
        Check("external start",new FakeClient {Reappears=true},"B",0,1,0);
        Check("no retry on timeout",new FakeClient {NoWindow=true},"B",1,1,0);
        Check("wrong main",new FakeClient {WrongWindow=true},"A",1,1,0);
        Check("transient startup A",new FakeClient{Jitter=true},"A",1,1,1);
        Check("transient startup B",new FakeClient{Jitter=true},"B",1,1,1);
        Check("persistent unknown",new FakeClient{Missing=true},"A",1,1,0);
        Check("persistent multiple",new FakeClient{Double=true},"B",1,1,0);
        if(args.Length==1 && args[0]=="--logic")return;
        var client=new FakeClient { Jitter=true };
        var picker=new Picker(client,"");
        if(args.Length==2 && args[0]=="--preview") {
            foreach(var id in new[]{"A","B"}) picker.Update(new Profile{
                id=id,name=id=="A"?"Studio":"Personal",email=id=="A"?"studio@example.invalid":"personal@example.invalid",
                status="ready",plan="Plus",credits="10",windows=new[]{
                    new Usage{slot=0,minutes=300,left=id=="A"?88:32,reset=2100000000},
                    new Usage{slot=1,minutes=10080,left=id=="A"?51:74,reset=2100100000}}});
            picker.SelectRow(0);
            var frame=(FrameworkElement)picker.Content;
            picker.Content=null;
            var wrap=new Border {Child=frame,Padding=new Thickness(16),Background=new SolidColorBrush(Color.FromRgb(243,245,249))};
            wrap.Measure(new Size(600,600)); wrap.Arrange(new Rect(wrap.DesiredSize));
            Save(wrap,args[1]);
            return;
        }
        var start=picker.start;
        picker.ContentRendered+=delegate {
            Verify(!start.IsEnabled && client.Starts==0);
            picker.SelectRow(1);
            Verify(start.IsEnabled && client.Starts==0);
            if(args.Length>0) {
                foreach(var id in new[]{"A","B"}) {
                    var data=new Profile{id=id,name="Demo "+id,email=id+"@example.invalid",
                        status="ready",plan="Plus",credits="10",windows=new[]{
                        new Usage{slot=0,minutes=300,left=88,reset=2100000000},
                        new Usage{slot=1,minutes=10080,left=51,reset=2100100000}}};
                    picker.Update(data);
                    {
                        foreach(bool click in new[]{false,true}) {
                            var card=click?Picker.UsagePanel(data,data.windows):Picker.Summary(data,data.windows);
                            TextBlock.SetFontFamily(card,picker.FontFamily);
                            TextOptions.SetTextFormattingMode(card,TextFormattingMode.Display);
                            var wrap=new Border{Child=card,Padding=new Thickness(18,16,18,14)};
                            wrap.Measure(new Size(500,500)); wrap.Arrange(new Rect(wrap.DesiredSize));
                            if(click) {
                                var list=(StackPanel)card.Child;
                                for(int i=0;i<data.windows.Length;i++) {
                                    var row=(Grid)list.Children[i+2];
                                    var value=(TextBlock)row.Children[1];
                                    var reset=(TextBlock)row.Children[2];
                                    string expected=DateTimeOffset.FromUnixTimeSeconds(data.windows[i].reset).LocalDateTime
                                        .ToString("M 月 d 日 HH:mm",System.Globalization.CultureInfo.InvariantCulture)+" 重置";
                                    Verify(reset.Text==expected && reset.Opacity==1 && value.Opacity==1);
                                    Verify(reset.TranslatePoint(new Point(),row).Y>=value.TranslatePoint(new Point(0,value.ActualHeight),row).Y);
                                    Verify(reset.ActualWidth<=row.ActualWidth);
                                }
                                Console.WriteLine(id+" reset labels visible and below the values: "+data.windows.Length);
                            }
                            Save(wrap,Path.Combine(args[0],id+(click?"-detail.png":"-summary.png")));
                        }
                    }
                }
            }
            picker.VerifyUsage();
            Verify(client.Starts==0);
            for(int i=0;i<20;i++)start.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        };
        var watchdog=new DispatcherTimer{Interval=TimeSpan.FromSeconds(8)};
        watchdog.Tick+=delegate{Console.WriteLine("auto-close failed");Environment.Exit(2);};
        watchdog.Start();
        picker.ShowDialog();
        Verify(client.Target=="B" && client.Starts==1 && client.Success==1 && !picker.IsVisible && client.AfterStart>=11);
        Console.WriteLine("20 clicks, transient ambiguity, one launch and automatic close OK");
    }
}
