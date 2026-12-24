using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Forms=System.Windows.Forms;
using Drawing=System.Drawing;

namespace Hubu {
internal partial class App {
    Window trayPanel;
    CheckBox trayAuto;
    T MenuPart<T>(string name) where T:FrameworkElement=>(T)trayPanel.FindName(name);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd,IntPtr insertAfter,int x,int y,int cx,int cy,uint flags);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd,out WinRect rect);
    [StructLayout(LayoutKind.Sequential)] struct WinRect { public int Left,Top,Right,Bottom; }
    void SetupTrayPanel(){
        using(var stream=Resource("Tray.xaml"))trayPanel=(Window)XamlReader.Load(stream);
        trayAuto=MenuPart<CheckBox>("TrayAuto");
        MenuPart<Image>("TrayBrand").Source=w.Icon;
        WireMotion(trayPanel);
        trayPanel.Deactivated+=(s,e)=>{if(!quitting)DismissTray();};
        trayPanel.PreviewMouseDown+=(s,e)=>{
            if(e.OriginalSource==MenuPart<Grid>("TrayStage"))DismissTray();
        };
        trayPanel.PreviewKeyDown+=(s,e)=>{
            if(e.Key==Key.Escape){DismissTray();e.Handled=true;}
            else if(e.Key==Key.Down || e.Key==Key.Up){
                var direction=e.Key==Key.Down?FocusNavigationDirection.Next:FocusNavigationDirection.Previous;
                var current=Keyboard.FocusedElement as UIElement;
                (current??trayPanel).MoveFocus(new TraversalRequest(direction));
                e.Handled=true;
            }else if(e.Key==Key.Enter && trayAuto.IsKeyboardFocused){
                trayAuto.IsChecked=trayAuto.IsChecked!=true;TrayToggle();e.Handled=true;
            }
        };
        MenuPart<Button>("TrayOpen").Click+=(s,e)=>Show();
        MenuPart<Button>("TrayRefresh").Click+=(s,e)=>{
            if(!busy)Run(false);
        };
        MenuPart<Button>("TrayQuit").Click+=(s,e)=>Quit();
        trayAuto.Click+=(s,e)=>TrayToggle();
    }
    void TrayToggle(){
        bool value=trayAuto.IsChecked==true;
        if(value&&(user==""||opt.Blocked))Show();
        Toggle(value);
        trayAuto.IsChecked=opt.Auto;
    }
    void SyncTray(){
        trayAuto.IsChecked=opt.Auto;
        MenuPart<TextBlock>("TrayState").Text=busy?"正在检测":Text("State").Text;
        MenuPart<TextBlock>("TrayMode").Text=net?.Type??"";
        MenuPart<Button>("TrayRefresh").IsEnabled=!busy;
    }
    void DismissTray(){
        if(trayPanel.IsVisible)trayPanel.Hide();
    }
    internal static Drawing.Point MenuLocation(Drawing.Rectangle area,Drawing.Point cursor,int width,int height){
        // Prefer above and to the left of the notification icon. The transparent gutter
        // leaves space for the shadow even when the taskbar is at the screen edge.
        int x=cursor.X-width,y=cursor.Y-height;
        if(x<area.Left)x=cursor.X;
        if(y<area.Top)y=cursor.Y;
        return new Drawing.Point(Math.Max(area.Left,Math.Min(area.Right-width,x)),
                                 Math.Max(area.Top,Math.Min(area.Bottom-height,y)));
    }
    void OpenTray(){
        if(quitting)return;
        if(trayPanel.IsVisible){DismissTray();return;}
        keyboardAction=false;
        SyncTray();
        var cursor=Forms.Cursor.Position;
        var screen=Forms.Screen.FromPoint(cursor);
        var hwnd=new WindowInteropHelper(trayPanel).EnsureHandle();
        var rect=new WinRect();
        // A move to a different monitor can change the HWND size. Recheck real pixels.
        for(int i=0;i<2;i++){
            if(!GetWindowRect(hwnd,out rect))break;
            var p=MenuLocation(screen.WorkingArea,cursor,rect.Right-rect.Left,rect.Bottom-rect.Top);
            SetWindowPos(hwnd,IntPtr.Zero,p.X,p.Y,0,0,0x0015); // no resize, activation or z-order change
        }
        var card=MenuPart<Grid>("TrayCard");
        GetWindowRect(hwnd,out rect);
        card.RenderTransformOrigin=new Point(cursor.X>=(rect.Left+rect.Right)*.5?1:0,
                                             cursor.Y>=(rect.Top+rect.Bottom)*.5?1:0);
        var scale=new ScaleTransform();
        card.RenderTransform=scale;
        To(card,Alpha,0,0,Out);
        if(Movement){
            scale.ScaleX=scale.ScaleY=.96;
            To(scale,ScaleTransform.ScaleXProperty,1,180,Out);
            To(scale,ScaleTransform.ScaleYProperty,1,180,Out);
        }
        To(card,Alpha,1,150,Out);
        trayPanel.Show();
        if(trayPanel.ShowActivated){
            SetForegroundWindow(hwnd);
            trayPanel.Activate();
            trayPanel.Focus();
        }
    }
    void StartTray(){
        var size=Forms.SystemInformation.SmallIconSize;
        using(var stream=Resource("hubu.ico"))trayIcon=new Drawing.Icon(stream,size.Width,size.Height);
        tray=new Forms.NotifyIcon{Icon=trayIcon,Text="HUBU NetAuth"};
        tray.MouseClick+=(s,e)=>{
            if(e.Button==Forms.MouseButtons.Left)Show();
            if(e.Button==Forms.MouseButtons.Right)w.Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(OpenTray));
        };
        tray.Visible=true;
    }
    Drawing.Icon trayIcon;
}
}
