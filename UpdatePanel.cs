using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Hubu {
internal partial class App {
    DateTime nextUpdate;
    Func<UpdateFeed> createFeed;
    UpdateInfo offer;
    CancellationTokenSource updateCancel;
    bool backgroundCheck,downloading,installing,exitAfterDownload;
    readonly ScaleTransform barScale=new ScaleTransform(0,1);
    readonly TranslateTransform cardSlide=new TranslateTransform();
    FrameworkElement Part(string name)=>Find<FrameworkElement>(name);

    void BindUpdates(){
        if(!preview)createFeed=()=>new UpdateFeed();
        if(opt.LastUpdateCheckUtc>0 && opt.LastUpdateCheckUtc<=DateTime.UtcNow.Ticks)
            nextUpdate=new DateTime(opt.LastUpdateCheckUtc,DateTimeKind.Utc).AddHours(24);
        Find<Image>("UpdateIcon").Source=w.Icon;
        Part("UpdateCard").RenderTransform=cardSlide;
        Part("DownloadBar").RenderTransform=barScale;
        var auto=Box("CheckUpdates");
        auto.IsChecked=opt.CheckUpdates;
        auto.Click+=(s,e)=>{
            opt.CheckUpdates=auto.IsChecked==true;
            Persist();
            if(!opt.CheckUpdates && backgroundCheck)updateCancel?.Cancel();
            if(opt.CheckUpdates && connected && DateTime.UtcNow>=nextUpdate)CheckRelease(false);
        };
        Click("UpdateButton",()=>{
            if(offer!=null && updateCancel==null)OpenOffer();
            else CheckRelease(false);
        });
        Click("UpdateConfirm",DownloadUpdate);
        Click("UpdateLater",CloseOffer);
        w.PreviewKeyDown+=(s,e)=>{
            if(e.Key==Key.Escape && Part("UpdateLayer").IsVisible){CloseOffer();e.Handled=true;}
        };
    }
    void ShowOffer(UpdateInfo info){
        offer=info;
        Text("UpdateHint").Text="可更新至 V"+info.version;
        var button=B("UpdateButton");
        button.Content="立即更新";
        button.Foreground=Brushes.White;
        button.SetResourceReference(Control.BackgroundProperty,"Solid");
        var badge=Part("UpdateBadge");
        badge.Visibility=Visibility.Visible;
        To(badge,Alpha,0,0,Out);
        To(badge,Alpha,1,Animate && Movement?180:0,Out);
    }
    async void CheckRelease(bool automatic){
        if(quitting || createFeed==null || Part("UpdateLayer").Visibility==Visibility.Visible)return;
        if(updateCancel!=null){
            if(!automatic && backgroundCheck){
                backgroundCheck=false;
                B("UpdateButton").Content="检查中…";
            }
            return;
        }
        backgroundCheck=automatic;
        nextUpdate=DateTime.UtcNow.AddHours(24);
        var button=B("UpdateButton");
        var hint=Text("UpdateHint");
        using(var op=updateCancel=new CancellationTokenSource(TimeSpan.FromSeconds(25)))
        using(var feed=createFeed()){
            try{
                if(!automatic){button.Content="检查中…";hint.Text="";}
                var info=await feed.Latest(op.Token);
                op.Token.ThrowIfCancellationRequested();
                if(info.Number>UpdateInfo.Current){
                    if(opt.LastUpdateCheckUtc!=0){opt.LastUpdateCheckUtc=0;if(!preview)opt.Save();}
                    ShowOffer(info);
                }
                else{
                    offer=null;
                    opt.LastUpdateCheckUtc=DateTime.UtcNow.Ticks;
                    if(!preview)opt.Save();
                    Part("UpdateBadge").Visibility=Visibility.Collapsed;
                    button.SetResourceReference(Control.ForegroundProperty,"Accent");
                    button.SetResourceReference(Control.BackgroundProperty,"Paper");
                    hint.Text=backgroundCheck?"":"已是最新版本";
                }
            }catch(Exception ex){
                if(!backgroundCheck && offer==null)hint.Text=ex is InvalidDataException || ex is CryptographicException?
                    "无法验证更新信息":"检查失败，请稍后重试";
            }finally{
                button.Content=offer==null?"检查更新":"立即更新";
                backgroundCheck=false;updateCancel=null;
            }
        }
    }
    void OpenOffer(){
        var layer=Part("UpdateLayer");
        layer.Visibility=Visibility.Visible;
        layer.IsHitTestVisible=true;
        Text("UpdateTitle").Text="发现新版本";
        Text("UpdateVersions").Text=Text("VersionText").Text+"    →    V"+offer.version;
        Text("UpdateNotes").Text=offer.notes;
        Text("UpdateSize").Text=MB(offer.size);
        ResetOffer("安装时会自动重启，账户和偏好设置会保留。");
        bool move=Animate && Movement;
        To(cardSlide,TranslateTransform.YProperty,move?10:0,0,Out);
        To(cardSlide,TranslateTransform.YProperty,0,move?220:0,Out);
        To(layer,Alpha,1,move?180:0,Blend);
        B("UpdateLater").Focus();
    }
    void ResetOffer(string message){
        Part("DownloadMeter").Visibility=Visibility.Collapsed;
        Text("UpdateMessage").Text=message;
        B("UpdateConfirm").IsEnabled=true;
        B("UpdateLater").Content="稍后再说";
        B("UpdateConfirm").Content="下载并更新";
    }
    void CloseOffer(){
        if(installing)return;
        if(downloading){updateCancel?.Cancel();return;}
        var layer=Part("UpdateLayer");
        layer.IsHitTestVisible=false;
        bool move=Animate && Movement;
        To(cardSlide,TranslateTransform.YProperty,6,move?140:0,Out);
        To(layer,Alpha,0,move?130:0,Blend,()=>{
            if(!layer.IsHitTestVisible)layer.Visibility=Visibility.Collapsed;
        });
        B("UpdateButton").Focus();
    }
    static string MB(double n)=>(n/1048576).ToString("0.00")+" MB";
    void Meter(int bytes,double seconds){
        double fraction=(double)bytes/offer.size;
        Text("DownloadStatus").Text=MB(bytes)+" / "+MB(offer.size)+(seconds>.25?"    "+MB(bytes/seconds)+"/s":"");
        Text("DownloadPercent").Text=Math.Floor(fraction*100)+"%";
        To(barScale,ScaleTransform.ScaleXProperty,fraction,Movement && bytes>0?125:0,Out);
    }
    async void DownloadUpdate(){
        if(offer==null || updateCancel!=null || createFeed==null)return;
        var job=new Install();
        bool handedOff=false;
        downloading=true;
        B("UpdateLater").Focus();
        B("UpdateConfirm").IsEnabled=false;
        B("UpdateLater").Content="取消下载";
        B("UpdateConfirm").Content="下载中…";
        Text("UpdateMessage").Text="";
        Part("DownloadMeter").Visibility=Visibility.Visible;
        Meter(0,0);
        var watch=Stopwatch.StartNew();
        long lastReport=0;
        using(var op=updateCancel=new CancellationTokenSource(TimeSpan.FromMinutes(3)))
        using(var feed=createFeed()){
            try{
                await feed.Download(offer,job.Pending,n=>{
                    if(watch.ElapsedMilliseconds-lastReport<70 && n<offer.size)return;
                    lastReport=watch.ElapsedMilliseconds;
                    w.Dispatcher.BeginInvoke(new Action(()=>{
                        if(updateCancel==op && downloading)Meter(n,watch.Elapsed.TotalSeconds);
                    }));
                },op.Token);
                Meter(offer.size,watch.Elapsed.TotalSeconds);
                await Task.Delay(240,op.Token);
                op.Token.ThrowIfCancellationRequested();
                installing=true;
                B("UpdateLater").IsEnabled=false;
                B("UpdateConfirm").Content="正在安装…";
                Text("DownloadStatus").Text="校验通过，准备重启";
                bool trayMode=!w.IsVisible || w.WindowState==WindowState.Minimized;
                await Task.Run(()=>job.HandOff(offer,trayMode));
                handedOff=true;
            }catch(Exception ex){
                string message=op.IsCancellationRequested?
                    (watch.Elapsed.TotalMinutes>=3?"下载超时，请检查网络后重试。":"已取消下载，当前版本未变。"):
                    ex is InvalidDataException || ex is BadImageFormatException || ex is CryptographicException?
                    "未通过安全校验，已停止更新。":
                    ex is UnauthorizedAccessException?"没有写入权限，请将程序移到可写目录后重试。":
                    "更新未完成，请检查网络与文件夹权限后重试。";
                B("UpdateLater").IsEnabled=true;
                ResetOffer(message);
            }finally{
                if(!handedOff)job.Discard();
                installing=false;downloading=false;updateCancel=null;
            }
        }
        if(handedOff || exitAfterDownload)Quit();
    }
}
}
