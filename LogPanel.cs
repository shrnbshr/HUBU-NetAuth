using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Hubu {
internal partial class App {
    readonly LogHistory history=new LogHistory();
    Grid logPanel;
    bool updatingLogs;
    T LogPart<T>(string name)where T:FrameworkElement=>(T)logPanel.FindName(name);
    ListBox LogList=>LogPart<ListBox>("LogList");
    Grid LogFrames=>LogPart<Grid>("LogFrames");
    ScrollViewer LogScroll=>LogList.Template?.FindName("PART_ScrollViewer",LogList) as ScrollViewer;
    ScrollViewer CurrentDetails=>LogFrames.Children.Count==0?null:(ScrollViewer)LogFrames.Children[0];
    bool LogMotion=>page==2 && Animate && Movement && Part("Page2").IsVisible;
    void LogColors(bool dark){
        void Set(string key,string light,string night){
            w.Resources[key]=new SolidColorBrush((Color)ColorConverter.ConvertFromString(dark?night:light));
        }
        Set("LogWait","#945113","#FFC17E");
        Set("LogWaitFill","#FFF1DE","#463523");
        Set("LogAlert","#9A4336","#FFB2A2");
        Set("LogAlertFill","#FCEBE6","#472D29");
    }

    void LoadLogs(){
        using(var stream=Resource("LogPanel.xaml"))logPanel=(Grid)XamlReader.Load(stream);
        logPanel.Resources[typeof(ScrollBar)]=w.Resources["SlimScrollBar"];
        Find<Border>("Page2").Child=logPanel;
        WireControls(logPanel);
        var rows=new Style(typeof(ListBoxItem),LogList.ItemContainerStyle);
        rows.Setters.Add(new EventSetter(Mouse.MouseEnterEvent,new MouseEventHandler(HoverLog)));
        rows.Setters.Add(new EventSetter(Mouse.MouseLeaveEvent,new MouseEventHandler(HoverLog)));
        LogList.ItemContainerStyle=rows;
        LogList.ApplyTemplate();
        WireLogScroll(LogScroll);
        LogList.ItemsSource=history.Groups;
        LogList.SelectionChanged+=(s,e)=>{
            if(updatingLogs)return;
            var selected=LogList.SelectedItem as LogGroup;
            if(selected==null){
                if(e.RemovedItems.Count>0)LogList.SelectedItem=e.RemovedItems[0];
                return;
            }
            if(e.RemovedItems.Count>0)HighlightLog(e.RemovedItems[0],false);
            HighlightLog(selected,true);
            ShowDetails(selected,LogMotion);
        };
        LogPart<Button>("ClearLogs").Click+=(s,e)=>ConfirmClear(true);
        LogPart<Button>("CancelClear").Click+=(s,e)=>ConfirmClear(false);
        LogPart<Button>("AcceptClear").Click+=(s,e)=>{
            if(!preview && !Options.WriteLogs(new List<string>())){
                Text("Foot").Text="无法清空本地日志";ConfirmClear(false);return;
            }
            logs.Clear();
            opt.Drop=opt.Elapsed="暂无";
            Persist();ConfirmClear(false);UpdateLogs();
            if(keyboardAction)B("Nav2").Focus();
        };
        logPanel.PreviewKeyDown+=(s,e)=>{
            if(e.Key==Key.Escape && LogPart<StackPanel>("ConfirmClear").IsVisible){
                ConfirmClear(false);e.Handled=true;
            }
        };
    }

    void WireLogScroll(ScrollViewer scroll){
        if(scroll==null)return;
        scroll.ApplyTemplate();
        if(!(scroll.Template?.FindName("PART_VerticalScrollBar",scroll) is ScrollBar bar))return;
        bar.Width=12;
        bar.Opacity=.30;
        void Update(){
            bool show=scroll.IsMouseOver || scroll.IsKeyboardFocusWithin || bar.IsMouseCaptureWithin;
            To(bar,Alpha,show?1:.30,LogMotion?135:0,Blend);
        }
        scroll.MouseEnter+=(s,e)=>Update();
        scroll.MouseLeave+=(s,e)=>Update();
        scroll.IsKeyboardFocusWithinChanged+=(s,e)=>Update();
        bar.LostMouseCapture+=(s,e)=>Update();
    }

    void ConfirmClear(bool confirm){
        var ask=LogPart<StackPanel>("ConfirmClear");
        bool visible=ask.Visibility==Visibility.Visible;
        if(visible==confirm)return;
        var button=LogPart<Button>("ClearLogs");
        button.Visibility=confirm?Visibility.Collapsed:Visibility.Visible;
        ask.Visibility=confirm?Visibility.Visible:Visibility.Collapsed;
        if(confirm && LogMotion)LogEntrance(ask,5);
        if(confirm)LogPart<Button>("CancelClear").Focus();
        else if(page==2 && keyboardAction)button.Focus();
    }

    void HoverLog(object sender,MouseEventArgs e){
        var row=(ListBoxItem)sender;
        if(row.Template?.FindName("Hover",row) is Border plate)FadeLogSurface(plate,row.IsMouseOver,110);
    }
    void HighlightLog(object group,bool selected){
        if(LogList.ItemContainerGenerator.ContainerFromItem(group) is ListBoxItem row &&
           row.Template?.FindName("Highlight",row) is Border plate)FadeLogSurface(plate,selected,135);
    }
    // A recycled row must always fall back to its style trigger, never to
    // the opacity left by the previous item in that container.
    void FadeLogSurface(Border plate,bool active,int duration){
        if(!LogMotion){plate.BeginAnimation(Alpha,null);return;}
#if TEST
        duration*=SlowMotion;
#endif
        double current=plate.Opacity;
        double from=current>0 && current<1?current:active?0:1;
        var fade=new DoubleAnimation(from,active?1:0,TimeSpan.FromMilliseconds(duration)){
            EasingFunction=Blend,FillBehavior=FillBehavior.Stop
        };
        plate.BeginAnimation(Alpha,fade,HandoffBehavior.SnapshotAndReplace);
    }
    static void LogEntrance(FrameworkElement part,double distance){
        var offset=new TranslateTransform(distance,0);
        part.RenderTransform=offset;
        To(part,Alpha,.22,0,Out);
        To(part,Alpha,1,170,Out);
        To(offset,X,0,190,Out);
    }
    void ShowDetails(LogGroup group,bool animate){
        var frames=LogFrames.Children;
        var old=CurrentDetails;
        if(old!=null && old.DataContext==group)return;
        // Never crossfade two sets of text at the same coordinates.
        frames.Clear();
        if(group==null)return;
        var pane=new ScrollViewer{
            DataContext=group,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,PanningMode=PanningMode.VerticalOnly,
            Content=new ContentPresenter{Content=group,ContentTemplate=(DataTemplate)logPanel.Resources["Details"]}
        };
        System.Windows.Automation.AutomationProperties.SetName(pane,"日志详情");
        frames.Add(pane);
        WireLogScroll(pane);
        if(animate)LogEntrance(pane,7);
    }

    // Anchor an actual visible row, not an index or an estimated row height.
    // A new day header or a recycled variable-height item can change both.
    Action KeepLogPosition(ScrollViewer viewer){
        if(viewer==null || viewer.VerticalOffset<1)return null;
        var list=LogList;
        Border Plate(LogGroup group){
            var row=list.ItemContainerGenerator.ContainerFromItem(group) as ListBoxItem;
            return row?.Template?.FindName("Highlight",row) as Border;
        }
        foreach(var group in history.Groups){
            var plate=Plate(group);
            if(plate==null)continue;
            double y=plate.TranslatePoint(new Point(),list).Y;
            if(y<0 || y>list.ActualHeight)continue;
            return ()=>{
                if(!history.Groups.Contains(group))return;
                list.UpdateLayout();
                if(Plate(group)==null){list.ScrollIntoView(group);list.UpdateLayout();}
                var target=Plate(group);
                if(target==null)return;
                double delta=target.TranslatePoint(new Point(),list).Y-y;
                if(Math.Abs(delta)>.5)viewer.ScrollToVerticalOffset(viewer.VerticalOffset+delta);
            };
        }
        return null;
    }

    void UpdateLogs(){
        if(logPanel==null)LoadLogs();
        var today=DateTime.Today;
        var list=LogList;
        var selected=list.SelectedItem as LogGroup;
        var previous=selected?.Last;
        var viewer=LogScroll;
        bool follow=list.SelectedIndex<=0 && (viewer?.VerticalOffset??0)<1;
        var details=CurrentDetails;
        bool atEnd=details!=null && details.ScrollableHeight-details.VerticalOffset<1;
        bool animate=LogMotion && selected!=null;
        var first=history.Groups.Count==0?null:history.Groups[0];
        var restore=first!=null && logs.Count>0 && !ReferenceEquals(first.Last.Source,logs[0])?KeepLogPosition(viewer):null;
        updatingLogs=true;
        try{
            history.Sync(logs,today);
            if(history.Groups.Count>0){
                if(follow || selected==null)list.SelectedIndex=0;
                else if(!history.Groups.Contains(selected))list.SelectedIndex=history.Groups.Count-1;
            }
        }finally{updatingLogs=false;}
        bool empty=history.Groups.Count==0;
        var blank=LogPart<StackPanel>("LogEmpty");
        var workspace=LogPart<Grid>("LogWorkspace");
        blank.Visibility=empty?Visibility.Visible:Visibility.Collapsed;
        workspace.Visibility=empty?Visibility.Collapsed:Visibility.Visible;
        LogPart<Button>("ClearLogs").IsEnabled=!empty;
        LogPart<TextBlock>("LogCount").Text=empty?"":history.Groups.Count+" 组 · "+logs.Count+" 条记录";
        LogPart<TextBlock>("LogDrop").Text=LogEntry.Summary(opt.Drop,today);
        LogPart<TextBlock>("LogDuration").Text=opt.Elapsed??"暂无";
        var next=list.SelectedItem as LogGroup;
        if(empty){
            ShowDetails(null,false);
            if(animate)LogEntrance(blank,5);
            return;
        }
        if(first!=history.Groups[0] && follow)viewer?.ScrollToTop();
        else if(first!=history.Groups[0])restore?.Invoke();
        if(next!=selected || details==null){
            if(animate && follow)list.UpdateLayout();
            if(selected!=null)HighlightLog(selected,false);
            if(next!=null)HighlightLog(next,true);
            ShowDetails(next,animate);
        }else if(next!=null && previous!=next.Last && atEnd){
            // An in-progress reconnect gets just one more step. Keep the
            // existing rows visible and leave readers of earlier steps alone.
            details.UpdateLayout();
            details.ScrollToEnd();
            var presenter=(ContentPresenter)details.Content;
            if(!animate || VisualTreeHelper.GetChildrenCount(presenter)==0)return;
            var steps=presenter.ContentTemplate.FindName("Steps",presenter) as ItemsControl;
            if(steps?.ItemContainerGenerator.ContainerFromIndex(next.Steps.Count-1) is FrameworkElement item)
                LogEntrance(item,4);
        }
    }
}
}
