using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;

namespace Hubu {
// A view of the existing newest-first text log. No new data is collected or persisted.
internal sealed class LogEntry {
    internal readonly string Source;
    internal readonly DateTime? Stamp;
    public string Title {get;}
    public string Note {get;}
    public string Time=>Stamp?.ToString("HH:mm:ss",CultureInfo.InvariantCulture)??"";
    public string Tone {get;}
    public string Icon {get;}

    internal static DateTime? ParseTime(string date,string time){
        // Older records have no year. A leap year also accepts February 29.
        if(DateTime.TryParseExact("2000-"+date+" "+time,"yyyy-MM-dd HH:mm:ss",
           CultureInfo.InvariantCulture,DateTimeStyles.None,out var stamp))return stamp;
        return null;
    }
    internal static string Day(DateTime? stamp)=>stamp?.ToString("M 月 d 日",CultureInfo.InvariantCulture)??"其他记录";
    internal static string Label(DateTime? stamp,DateTime today){
        bool Same(DateTime day)=>stamp?.Month==day.Month && stamp?.Day==day.Day;
        return Same(today)?"今天":Same(today.AddDays(-1))?"昨天":Day(stamp);
    }
    internal static string Summary(string value,DateTime today){
        var parts=value?.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
        if(parts?.Length!=2)return string.IsNullOrWhiteSpace(value)?"暂无":value;
        var stamp=ParseTime(parts[0],parts[1]);
        return stamp.HasValue?Label(stamp,today)+" "+parts[1]:value;
    }

    internal LogEntry(string raw){
        Source=raw;
        var parts=(raw??"").Split(new[]{' ','\t'},3,StringSplitOptions.RemoveEmptyEntries);
        if(parts.Length==3)Stamp=ParseTime(parts[0],parts[1]);
        if(Stamp.HasValue){
            var text=parts[2].Split(new[]{'·'},2);
            Title=text[0].Trim();
            Note=text.Length==2?text[1].Trim():"";
        }
        if(string.IsNullOrWhiteSpace(Title)){
            Title="日志记录";
            Note=raw??"";
        }
        switch(Title){
            case "已连接": Tone="Good";Icon="\uE73E";break;
            case "正在重连": Tone="Wait";Icon="\uE895";break;
            case "正在连接": Tone="Good";Icon="\uE71B";break;
            case "正在登录": Tone="Good";Icon="\uE8AB";break;
            case "等待重试": Tone="Wait";Icon="\uE823";break;
            case "检测失败":case "联网失败":case "登录失败":case "登录暂停":
                Tone="Alert";Icon="\uE783";break;
            case "已开启自动重连": Tone="Good";Icon="\uE72E";break;
            case "已暂停自动重连": Tone="Neutral";Icon="\uE769";break;
            case "已移除本机账户":case "已移除一条校园网记录":
                Tone="Neutral";Icon="\uE74D";break;
            default: Tone="Neutral";Icon="\uE946";break;
        }
    }
}

internal sealed class LogGroup : INotifyPropertyChanged {
    public ObservableCollection<LogEntry> Steps {get;}=new ObservableCollection<LogEntry>();
    public LogEntry First=>Steps[0];
    public LogEntry Last=>Steps[Steps.Count-1];
    public string Header {get;private set;}
    public bool Compact=>Steps.Count>=4;
    public string CountLabel=>Steps.Count+" 条";
    public string Title {
        get{
            switch(First.Title){
                case "正在重连":case "等待重试":return "自动重连";
                case "正在登录":return "校园网登录";
                case "正在连接":case "已连接":return "校园网连接";
                case "检测失败":return "检测异常";
                case "已暂停自动重连":case "已开启自动重连":return "自动重连设置";
                default:return First.Title;
            }
        }
    }
    public string Heading {
        get{
            if(Title!=First.Title)return Title;
            switch(First.Title){
                case "已移除本机账户":return "账户管理";
                case "已移除一条校园网记录":return "网络管理";
                case "登录失败":case "登录暂停":case "登录已停止":case "已取消":return "校园网登录";
                case "联网失败":case "未登录":return "校园网连接";
                default:return "日志详情";
            }
        }
    }
    public string Icon=>Last.Tone=="Alert"?Last.Icon:Title=="自动重连"?"\uE895":Title=="自动重连设置"?"\uE72E":First.Icon;
    public string Tone=>Last.Tone=="Alert"?"Alert":Title=="自动重连"?"Good":Title=="自动重连设置"?"Neutral":First.Tone;
    public string Outcome=>First.Title=="检测失败" && Last.Title=="已连接"?"已恢复":
        Last.Title=="已开启自动重连"?"已开启":Last.Title=="已暂停自动重连"?"已暂停":Last.Title;
    public string Range {
        get{
            if(!First.Stamp.HasValue)return "";
            string start=LogEntry.Day(First.Stamp)+"    "+First.Time;
            string nextDay=First.Stamp.Value.Date==Last.Stamp.Value.Date?"":LogEntry.Day(Last.Stamp)+"    ";
            return Steps.Count==1?start:start+" – "+nextDay+Last.Time;
        }
    }
    public string Description=>Title+"，"+Range+"，"+Outcome+"，"+CountLabel;

    // Only adjacent, plausible transitions are grouped. A terminal state closes
    // the sequence. Missing timestamps and unknown messages always stand alone.
    internal bool Accepts(LogEntry next){
        if(!Last.Stamp.HasValue || !next.Stamp.HasValue)return false;
        var start=Last.Stamp.Value;
        var end=next.Stamp.Value;
        if(start.Month==12 && end.Month==1)end=end.AddYears(1);
        var seconds=(end-start).TotalSeconds;
        if(seconds<0)return false;
        string title=next.Title;
        switch(Last.Title){
            case "已暂停自动重连":
                return seconds<=600 && title=="已开启自动重连";
            case "等待重试":
                // Automatic retries back off to five minutes.
                return seconds<=360 && (title=="正在重连" || title=="已连接" || title=="登录暂停");
            case "正在重连":case "正在连接":case "正在登录":
                return seconds<=100 && (title=="已连接" || title=="正在连接" || title=="联网失败" ||
                    title=="登录暂停" || title=="登录失败" || title=="已取消" || title=="登录已停止" ||
                    title=="检测失败" || title=="等待重试" || title=="未登录");
            case "检测失败":
                return seconds<=100 && (title=="已连接" || title=="等待重试" || title=="未登录");
            default:return false;
        }
    }

    public event PropertyChangedEventHandler PropertyChanged;
    void Changed()=>PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(null));
    internal void SetHeader(string label){
        if(Header==label)return;
        Header=label;Changed();
    }
    internal void Append(LogEntry step){
        Steps.Add(step);
        Changed();
    }
    internal void TrimFirst(){Steps.RemoveAt(0);Changed();}
}

internal sealed class LogHistory {
    internal readonly ObservableCollection<LogGroup> Groups=new ObservableCollection<LogGroup>();
    internal DateTime Day {get;private set;}
    int count;

    // Keep unchanged group objects, selection and scroll anchors across live updates.
    // Log() prepends new strings and keeps the same objects for existing rows.
    internal void Sync(IList<string> rows,DateTime today){
        int added=0;
        if(count>0){
            string newest=Groups[0].Last.Source;
            while(added<rows.Count && !ReferenceEquals(rows[added],newest))added++;
            if(added==rows.Count || rows.Count<count){
                Groups.Clear();
                count=0;
            }
        }
        if(count==0)added=rows.Count;
        for(int i=added-1;i>=0;i--){
            var entry=new LogEntry(rows[i]);
            if(Groups.Count>0 && Groups[0].Accepts(entry))Groups[0].Append(entry);
            else{
                var group=new LogGroup();
                group.Append(entry);
                Groups.Insert(0,group);
            }
            count++;
        }
        while(count>rows.Count){
            var oldest=Groups[Groups.Count-1];
            if(oldest.Steps.Count==1)Groups.RemoveAt(Groups.Count-1);
            else oldest.TrimFirst();
            count--;
        }
        Day=today.Date;
        string previous=null;
        foreach(var group in Groups){
            string label=LogEntry.Label(group.First.Stamp,Day);
            group.SetHeader(label==previous?null:label);
            previous=label;
        }
    }
}
}
