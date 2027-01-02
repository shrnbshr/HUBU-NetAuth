using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Threading.Tasks;
using System.Windows.Threading;
using System.Globalization;

namespace Hubu {
internal partial class App {
    // All fixtures are built in memory, never from the user's files.
    static string SampleLine(DateTime day,string time,string message)=>
        day.ToString("MM-dd",CultureInfo.InvariantCulture)+"   "+time+"       "+message;
    const string TestStart="正在重连   ·   校园网掉线了，正在自动登录。";
    const string TestDial="正在连接   ·   登录成功，正在连接网络。";
    const string TestOnline="已连接   ·   已登录校园网，掉线后会自动重连。";
    void SampleHistory(DateTime day){
        void Add(int offset,string time,string message)=>logs.Add(SampleLine(day.AddDays(offset),time,message));
        logs.Clear();
        Add(0,"18:42:10",TestOnline);
        Add(0,"18:42:07",TestDial);
        Add(0,"18:42:06",TestStart);
        Add(0,"15:26:32",TestOnline);
        Add(0,"15:26:22","检测失败   ·   暂时查不到登录状态，稍后会自动重试。");
        Add(0,"12:08:21",TestOnline);
        Add(0,"12:08:17",TestDial);
        Add(0,"12:08:16",TestStart);
        Add(0,"08:15:06",TestOnline);
        Add(0,"08:15:03",TestDial);
        Add(0,"08:15:02","正在登录   ·   正在登录校园网，请稍候。");
        Add(-1,"21:11:42","已开启自动重连");
        Add(-1,"21:06:30","已暂停自动重连");
        Add(-1,"16:27:45",TestOnline);
        Add(-1,"16:27:41",TestDial);
        Add(-1,"16:27:40",TestStart);
        Add(-1,"16:27:12","等待重试   ·   将在 16:27:40 自动重试。");
        Add(-1,"16:27:10",TestStart);
        Add(-2,"19:23:03","联网失败   ·   账号已登录，请点「校园网认证页」查看原因。");
        opt.Drop=day.ToString("MM-dd",CultureInfo.InvariantCulture)+" 18:42:06";
        opt.Elapsed="4.0 秒";
        Text("Foot").Text="上次检测   18:42:20    ·    自动重连已开启";
    }
    static void CheckLogGroups(){
        var today=new DateTime(2024,1,1);
        string At(string time,string text)=>SampleLine(today,time,text);
        var book=new LogHistory();
        void Read(params string[] lines){
            book.Sync(lines,today);
            Assert(book.Groups.SelectMany(g=>g.Steps.Reverse()).Select(e=>e.Source).SequenceEqual(lines),
                   "records lost, duplicated or reordered");
        }
        Read(At("00:00:02",TestOnline),SampleLine(today.AddDays(-1),"23:59:58",TestStart));
        Assert(book.Groups.Count==1 && book.Groups[0].Header=="昨天" && book.Groups[0].Range.Contains("1 月 1 日"),"cross-year reconnect");
        Read(At("02:00:01",TestOnline),At("02:00:00",TestDial),At("02:00:00",TestStart),
             At("01:40:00",TestOnline),At("01:00:00",TestStart),"unparsed","",At("00:00:00","未知状态   ·   内容 · 保留"));
        Assert(book.Groups.Count==6 && book.Groups[0].Steps.Count==3 && book.Groups[5].First.Note=="内容 · 保留","legacy log parsing");
        Read(At("12:00:08",TestOnline),At("12:00:06","登录失败"),At("12:00:00","正在登录"));
        Assert(book.Groups.Count==2 && book.Groups[1].Outcome=="登录失败" && book.Groups[1].Tone=="Alert",
               "closed failure must remain visible and not become a success");
        Read(At("12:00:00","联网失败"));
        Assert(book.Groups[0].Heading=="校园网连接" && book.Groups[0].Title=="联网失败","standalone failure title");
        Read(At("12:02:00",TestOnline),At("12:02:01",TestDial),At("11:00:00",TestStart));
        Assert(book.Groups.Count==3,"clock reversal or unrelated connection");
        Read(At("09:00:04",TestOnline),At("09:00:01",TestDial),At("09:00:00",TestStart));
        var first=book.Groups[0];
        var capped=first.Steps.Reverse().Select(e=>e.Source).ToList();
        for(int i=0;i<199;i++)capped.Insert(0,At("13:00:00","单独记录"));
        // Simulate the original 200-row limit pruning a partially retained event.
        book.Sync(capped.Take(200).ToList(),today);
        Assert(book.Groups.Sum(g=>g.Steps.Count)==200 && first.Steps.Count==1 && first.First.Title=="已连接","partial history retention");
        book.Sync(capped.Take(200).ToList(),today.AddDays(1));
        Assert(book.Groups[0].Header=="昨天","date rollover");
        Read();
        Trace("Passed: chronological log grouping, malformed lines, time gaps, year rollover and retention limit");
    }
    internal static void CheckLogPage(){
        CheckLogGroups();
        var ui=new App(true);
        var root=(FrameworkElement)ui.w.Content;
        ui.w.Width=880;ui.w.Height=636;
        ui.SampleHistory(DateTime.Today);
        ui.Page(2);
        foreach(int campus in new[]{0,1,2})
        foreach(int mode in new[]{1,2}){
            ui.ApplyTheme(mode,campus);
            ui.LogList.SelectedIndex=0;
            SaveView(root,"logs-"+campus+"-"+mode);
            Assert(ui.history.Groups.Count==7 && ui.history.Groups[0].Steps.Count==3 &&
                ui.history.Groups[1].Outcome=="已恢复" && ui.history.Groups[5].Steps.Count==5,"log selection model");
            Assert(ui.LogList.SelectedItem==ui.CurrentDetails.DataContext && ui.LogFrames.Children.Count==1,"selection not visible");
            Assert(ui.LogFrames.ActualHeight>=348 && ui.CurrentDetails.ScrollableHeight==0,"detail clipping");
            ui.LogList.SelectedIndex=5;
            SaveView(root,"logs-long-"+campus+"-"+mode);
            Assert(ui.CurrentDetails.ScrollableHeight==0,"compact timeline cropped");
        }
        ui.LogList.SelectedIndex=3;
        var chosen=ui.LogList.SelectedItem;
        ui.logs.Insert(0,SampleLine(DateTime.Today,"18:49:31",TestStart));ui.UpdateLogs();
        Assert(chosen==ui.LogList.SelectedItem && chosen==ui.CurrentDetails.DataContext,"incoming log stole selection");
        ui.Page(3);ui.Page(2);
        Assert(chosen==ui.LogList.SelectedItem,"tab change reset selection");
        ui.LogList.SelectedIndex=0;
        var pane=ui.CurrentDetails;
        ui.logs.Insert(0,SampleLine(DateTime.Today,"18:49:32",TestDial));ui.UpdateLogs();
        Assert(ui.CurrentDetails==pane && ui.history.Groups[0].Steps.Count==2,"live log rebuilt the detail pane");
        ui.LogList.SelectedIndex=2;
        TestClick(ui.LogPart<Button>("ClearLogs"));
        SaveView(root,"logs-clear");
        TestClick(ui.LogPart<Button>("CancelClear"));
        Assert(ui.logs.Count==21,"cancel cleared logs");
        TestClick(ui.LogPart<Button>("ClearLogs"));
        ui.Page(1);ui.Page(2);
        Assert(ui.LogPart<StackPanel>("ConfirmClear").Visibility==Visibility.Collapsed,"unfinished confirmation");
        ui.opt.Count=3;
        TestClick(ui.LogPart<Button>("ClearLogs"));
        TestClick(ui.LogPart<Button>("AcceptClear"));
        SaveView(root,"logs-empty");
        Assert(ui.logs.Count==0 && ui.history.Groups.Count==0 && ui.LogFrames.Children.Count==0 &&
               ui.opt.Drop=="暂无" && ui.opt.Elapsed=="暂无" && ui.opt.Count==3 && !ui.LogPart<Button>("ClearLogs").IsEnabled,"clear and empty state");
        ui.logs.Add(SampleLine(DateTime.Today,"12:00:00","未知记录   ·   "+new string('测',640)));
        ui.UpdateLogs();SaveView(root,"logs-wrap");
        Assert(ui.CurrentDetails.ScrollableHeight>0 && ui.CurrentDetails.ScrollableWidth==0,"long log wrapping");
        Trace("Passed: log page in six palettes, summaries, live history, persistence of selection and simulated clear");
        ui.w.Close();ui.trayPanel.Close();
    }

    async Task CheckLogMotion(){
        var root=(FrameworkElement)w.Content;
        var day=DateTime.Today;
        keyboardAction=true;TestMotion=true;SlowMotion=1;
        Page(0);ApplyTheme(1,0);SampleHistory(day);Page(2);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var list=LogList;
        var scroll=LogScroll;
        Assert(scroll!=null && scroll.ScrollableHeight>0,"missing list scroller");
        Border Surface(int index,string name){
            var row=(ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(index);
            return (Border)row.Template.FindName(name,row);
        }
        keyboardAction=false;SlowMotion=3;
        var hover=Surface(1,"Hover");
        for(int i=0;i<3;i++){
            FadeLogSurface(hover,true,110);
            await Task.Delay(45);
            double from=hover.Opacity;
            FadeLogSurface(hover,false,110);
            Assert(Math.Abs(hover.Opacity-from)<.01,"hover snapped during reversal");
            await Task.Delay(25);
        }
        list.SelectedIndex=1;
        var entering=CurrentDetails;
        var move=(TranslateTransform)entering.RenderTransform;
        Assert(LogFrames.Children.Count==1 && move.X>0 && entering.Opacity<1 && entering.IsHitTestVisible,
               "non-overlapping detail transition");
        for(int i=0;i<60 && entering.Opacity<.3;i++)await Task.Delay(10);
        Assert(entering.Opacity>0 && entering.Opacity<1 && move.X>0,"detail did not animate");
        SaveView(root,"logs-middle");
        foreach(int index in new[]{2,0,3,1,0,2,1}){
            list.SelectedIndex=index;
            Assert(LogFrames.Children.Count==1 && CurrentDetails.DataContext==history.Groups[index],"stale selection");
            await Task.Delay(25);
        }
        await Task.Delay(720);
        Assert(LogFrames.Children.Count==1 && CurrentDetails.Opacity==1 && ((TranslateTransform)CurrentDetails.RenderTransform).X==0,
               "rapid selections left an animation or an old pane");
        Assert(hover.Opacity==0 && Surface(1,"Highlight").Opacity==1 && new[]{0,2,3}.All(i=>Surface(i,"Highlight").Opacity==0),
               "hover or selection left a highlight on another row");
        SaveView(root,"logs-settled");
        TestClick(LogPart<Button>("ClearLogs"));
        var dismiss=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
            PresentationSource.FromVisual(w),0,System.Windows.Input.Key.Escape){RoutedEvent=UIElement.PreviewKeyDownEvent};
        logPanel.RaiseEvent(dismiss);
        Assert(dismiss.Handled && !LogPart<StackPanel>("ConfirmClear").IsVisible && logs.Count==19,"Escape did not dismiss clear");
        TestMotion=false;
        keyboardAction=false;
        list.SelectedIndex=0;
        Assert(LogFrames.Children.Count==1 && CurrentDetails.Opacity==1 && CurrentDetails.RenderTransform.Value.IsIdentity,"reduced motion");
        TestMotion=true;keyboardAction=true;SlowMotion=1;
        list.SelectedIndex=2;
        Assert(LogFrames.Children.Count==1 && CurrentDetails.Opacity==1,"keyboard animation");
        list.SelectedIndex=0;keyboardAction=false;
        void Add(string time,string title){
            logs.Insert(0,SampleLine(day,time,title));
            if(logs.Count>200)logs.RemoveAt(200);
            UpdateLogs();
        }
        Add("20:40:00",TestStart);
        await Task.Delay(260);
        var current=CurrentDetails;
        Add("20:40:01",TestDial);
        await Task.Delay(35);
        Add("20:40:04",TestOnline);
        Assert(current==CurrentDetails && history.Groups[0].Steps.Count==3 && LogFrames.Children.Count==1,
               "live reconnect blinked or failed to follow the newest event");
        await Task.Delay(260);
        SaveView(root,"logs-live");
        TestMotion=false;
        logs.Clear();UpdateLogs();
        for(int i=0;i<200;i++)logs.Add(SampleLine(day,day.AddSeconds(200-i).ToString("HH:mm:ss",CultureInfo.InvariantCulture),"记录 "+i));
        UpdateLogs();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var group=history.Groups[82];
        list.SelectedItem=group;
        list.ScrollIntoView(group);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        double RowY(){
            var row=(ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(group);
            Assert(row!=null,"anchored row not realized");
            return row.TranslatePoint(new Point(),list).Y;
        }
        double top=RowY();
        Assert(scroll.VerticalOffset>0 && top>=-1 && top+53<=list.ActualHeight+1,"scroll to history");
        for(int i=0;i<3;i++){
            Add("13:02:00","新记录 "+i);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert(list.SelectedItem==group && CurrentDetails.DataContext==group,"background insert moved selection");
            Assert(Math.Abs(RowY()-top)<2,"background insert moved visible row: "+top+" -> "+RowY());
        }
        list.SelectedIndex=list.Items.Count-1;
        Add("13:02:02","新记录");
        Assert(CurrentDetails?.DataContext==history.Groups.Last() && list.SelectedItem==history.Groups.Last(),"expired selection");
        scroll.ScrollToTop();list.SelectedIndex=0;
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        scroll.ScrollToVerticalOffset(1000);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        double before=scroll.VerticalOffset;
        Add("13:03:00","新记录");
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert(scroll.VerticalOffset>=before && list.SelectedIndex==1,"scrolling triggered auto-follow");
        TestMotion=true;keyboardAction=false;
        Page(3);await Task.Delay(45);Page(2);await Task.Delay(290);
        Assert(LogFrames.Children.Count==1 && CurrentDetails.IsHitTestVisible && Part("Page2").Opacity==1,"page reversal");
        Trace("Passed: detail transition, hover and selection reversal, Escape, reduced motion, live insertion, keyboard, 200-row scrolling and eviction");
    }
}
}
