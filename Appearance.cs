using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Hubu {
internal partial class App {
    // The second index is the resolved mode (day / night), independent of the saved
    // system / light / dark preference. Campus IDs never participate in network selection.
    sealed class Look {
        internal readonly string Scene;
        internal readonly Color[] Colors;
        internal Look(string scene,string colors){
            Scene=scene;
            Colors=Array.ConvertAll(colors.Split(' '),s=>(Color)ColorConverter.ConvertFromString("#"+s));
        }
    }
    static readonly string[] tokens={"Paper","Ink","Muted","Soft","Line","Accent","Solid","Off","Ghost","Active","Warn","TrayHover"};
    // All night variants share the same neutral surfaces and text. Only the
    // illustration, accent, primary actions and selected items vary by campus.
    static Look Night(string scene,string accent,string solid,string active)=>
        new Look(scene,$"1C1C1C F3F3F3 BDBDBD 292929 3C3C3C {accent} {solid} 747474 363636 {active} FFBA73 343434");
    static readonly Look[,] looks={
        {
            new Look("day.png",             "FFFFFF 123E42 506972 F2F7F8 DAE7E8 006A60 05796F 91A6AD FAFFFF DDF4EE C47726 E5F3F0"),
            Night("night.png",            "77E0C7","0B8172","223F3A")
        },{
            new Look("wuchang-day.jpg",     "FFFFFF 1E3C2E 4B6455 F1F7F0 D8E7D9 1F6636 25723D 90A794 FBFFFA DFF1DF B7651C E5F3E6"),
            Night("wuchang-night.jpg",    "94DF9E","2B8248","28412F")
        },{
            new Look("changjiang-day.jpg",  "FFFFFF 19364F 49637A F1F6FC D9E5F2 115B94 1C69AA 92A6BD FAFCFF DDECFF B46218 E5F0FC"),
            Night("changjiang-night.jpg", "8CC8FF","2376B9","223D56")
        }
    };
    bool? isDark;
    readonly ImageBrush[,] thumbnails=new ImageBrush[looks.GetLength(0),2];
    RadioButton CampusButton(int i)=>Find<RadioButton>("Campus"+i);

    // Keep only the selected full-size landscape. Decode the small previews once,
    // when settings is first visited in that mode. Never fetch artwork at runtime.
    static BitmapSource LoadImage(string id,int width=0){
        using(var stream=Resource(id)){
            var bitmap=new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption=BitmapCacheOption.OnLoad;
            bitmap.StreamSource=stream;
            bitmap.DecodePixelWidth=width;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
    }
    void ShowThumbnails(){
        int mode=isDark==true?1:0;
        for(int i=0;i<looks.GetLength(0);i++){
            if(thumbnails[i,mode]==null){
                var brush=new ImageBrush(LoadImage(looks[i,mode].Scene,512)){Stretch=Stretch.UniformToFill};
                brush.Freeze();
                thumbnails[i,mode]=brush;
            }
            CampusButton(i).Background=thumbnails[i,mode];
        }
    }
    static bool SystemDark(){
        const string path=@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        try{return Convert.ToInt32(Registry.GetValue(path,"AppsUseLightTheme",1)??1)==0;}
        catch{return false;}
    }

    // Reuse each palette brush in both windows. Switching campus changes the
    // accent in place, without a full-window capture or rebuilding templates.
    void Palette(Look look,bool animate){
        for(int i=0;i<tokens.Length;i++){
            string name=tokens[i];
            Color next=look.Colors[i];
            var brush=w.Resources[name] as SolidColorBrush;
            if(brush!=null && !brush.HasAnimatedProperties && brush.Color==next)continue;
            bool replace=brush==null || brush.IsFrozen;
            // WPF can freeze static brushes as soon as they enter a resource
            // dictionary. Start the fade before sharing a replacement brush.
            if(replace)brush=new SolidColorBrush(brush?.Color??next);
            Tint(brush,next,animate);
            if(replace){
                w.Resources[name]=brush;
                trayPanel.Resources[name]=brush;
            }
        }
    }

    internal void Theme(int choice)=>ApplyTheme(choice,opt.Campus);
    void ApplyTheme(int choice,int campus){
        bool dark=choice==2 || (choice==0 && SystemDark());
        bool modeChange=isDark!=dark;
        bool change=modeChange || opt.Campus!=campus;
        bool animate=Animate && isDark.HasValue;
        var surface=Find<Grid>("Surface");
        var origin=new Point(surface.ActualWidth*.84,0);
        BitmapSource old=null;
        if(animate && modeChange){
            if(!surface.IsArrangeValid)surface.UpdateLayout();
            if(page==3){
                var control=B("Theme"+choice);
                origin=control.TranslatePoint(new Point(control.ActualWidth/2,control.ActualHeight/2),surface);
            }
            try{old=CaptureSurface(surface);}
            catch(InvalidOperationException){old=null;}
            catch(OutOfMemoryException){old=null;}
        }
        opt.Theme=choice;
        if(change){
            if(modeChange){
                EndCover();
                LogColors(dark);
                w.Resources["Scrim"]=new SolidColorBrush(dark?Color.FromArgb(102,0,0,0):Color.FromArgb(102,7,24,32));
                w.Resources["Shadow"]=trayPanel.Resources["Shadow"]=dark?Colors.Black:Color.FromRgb(0,25,34);
                Find<Border>("NightShade").Visibility=dark?Visibility.Visible:Visibility.Collapsed;
            }
            opt.Campus=campus;
            isDark=dark;
            var look=looks[campus,dark?1:0];
            Palette(look,animate && !modeChange);
            Find<Image>("Scene").Source=LoadImage(look.Scene);
            CampusButton(campus).IsChecked=true;
            if(page==3)ShowThumbnails();
            Intervals();
            if(page>=0)SelectStrip("Nav",page,4,false);
            Dot();
        }
        SelectStrip("Theme",choice,3,animate && page==3);
        if(old!=null)Reveal(old,origin,surface.RenderSize);
    }
}
}
