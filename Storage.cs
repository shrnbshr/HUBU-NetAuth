using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using Microsoft.Win32;
namespace Hubu {
internal static class Vault {
#if TEST
    static readonly string Id="HUBU-NetAuth-Test/"+Guid.NewGuid().ToString("N");
#else
    const string Id="HUBU-NetAuth/Portal";
#endif
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Credential {
        public uint Flags,Type;
        public string TargetName,Comment;
        public long LastWritten;
        public int Size;
        public IntPtr Blob;
        public uint Persist,Count;
        public IntPtr Attributes;
        public string Alias,UserName;
    }
    [DllImport("advapi32",CharSet=CharSet.Unicode,SetLastError=true)] static extern bool CredWrite(ref Credential value,int flags);
    [DllImport("advapi32",CharSet=CharSet.Unicode,SetLastError=true)] static extern bool CredRead(string target,int type,int flags,out IntPtr p);
    [DllImport("advapi32",CharSet=CharSet.Unicode,SetLastError=true)] static extern bool CredDelete(string target,int type,int flags);
    [DllImport("advapi32")] static extern void CredFree(IntPtr p);
    public static void Save(string user,string secret){
        var c=new Credential{Type=1,TargetName=Id,UserName=user,Size=secret.Length*2,Persist=2,Blob=Marshal.StringToCoTaskMemUni(secret)};
        try{if(!CredWrite(ref c,0))throw new InvalidOperationException();}
        finally{Marshal.ZeroFreeCoTaskMemUnicode(c.Blob);}
    }
    public static string Read(out string secret,bool fetch=false){
        secret=null;
        IntPtr p;
        if(!CredRead(Id,1,0,out p))return "";
        try{
            var c=(Credential)Marshal.PtrToStructure(p,typeof(Credential));
            if(fetch)secret=Marshal.PtrToStringUni(c.Blob,c.Size/2);
            return c.UserName;
        }finally{CredFree(p);}
    }
    public static bool Delete()=>CredDelete(Id,1,0)||Marshal.GetLastWin32Error()==1168;
}
internal class Options {
    public bool Auto {get;set;}
    public bool Notify {get;set;}=true;
    public bool CheckUpdates {get;set;}=true;
    public long LastUpdateCheckUtc {get;set;}
    public int Seconds {get;set;}=10;
    public int Theme {get;set;}
    // Presentation only. Missing in older settings, so the existing landscape remains selected.
    public int Campus {get;set;}
    // The old format never recorded a verified online session or SSID.
    public List<string> Trusted {get;set;}
    public List<KnownNetwork> Networks {get;set;}=new List<KnownNetwork>();
    internal bool IsTrusted(Link link)=>link!=null && link.CanProbe &&
        Networks.Any(r=>!r.Pending && r.Matches(link));
    internal void Remember(Link link,string name){
        if(link==null || !link.CanProbe)throw new InvalidOperationException();
        Networks.RemoveAll(r=>r.Matches(link));
        Networks.Add(new KnownNetwork{Id=link.Key,Kind=link.Label,Name=name?.Trim()});
    }
    public string Day {get;set;}
    public int Count {get;set;}
    public string Drop {get;set;}="暂无";
    public string Elapsed {get;set;}="暂无";
    public bool Blocked {get;set;}
    static readonly string Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"HUBU-NetAuth");
    static readonly string Config=Path.Combine(Folder,"settings.json"),Log=Path.Combine(Folder,"events.log");
    public static Options Load(){
        try{return Parse(File.ReadAllText(Config));}catch{return new Options();}
    }
    internal static Options Parse(string config){
        var o=new JavaScriptSerializer().Deserialize<Options>(config)??new Options();
        if(!new[]{5,10,15,30,60}.Contains(o.Seconds))o.Seconds=10;
        if(o.Theme<0||o.Theme>2)o.Theme=0;
        if(o.Campus<0||o.Campus>2)o.Campus=0;
        var seen=new HashSet<string>();
        o.Networks=(o.Networks??new List<KnownNetwork>()).Where(n=>n!=null && n.Valid && seen.Add(n.Id)).ToList();
        foreach(string old in o.Trusted??new List<string>()){
            var id=Link.Legacy(old);
            if(id!=null && seen.Add(id))o.Networks.Add(new KnownNetwork{Id=id,Kind="legacy"});
        }
        o.Trusted=null;
        return o;
    }
    public bool Save(){
        try{
            Directory.CreateDirectory(Folder);
            File.WriteAllText(Config+".tmp",new JavaScriptSerializer().Serialize(this));
            if(File.Exists(Config))File.Replace(Config+".tmp",Config,null);
            else File.Move(Config+".tmp",Config);
            return true;
        }catch{return false;}
    }
    public static List<string> Logs(){
        try{return File.ReadAllLines(Log).Take(200).ToList();}catch{return new List<string>();}
    }
    public static bool WriteLogs(List<string> logs){
        try{Directory.CreateDirectory(Folder);File.WriteAllLines(Log,logs.Take(200));return true;}catch{return false;}
    }
    const string Run=@"Software\Microsoft\Windows\CurrentVersion\Run",AppName="HUBU-NetAuth";
    public static bool Startup {
        get{try{using(var k=Registry.CurrentUser.OpenSubKey(Run))return k?.GetValue(AppName)!=null;}catch{return false;}}
        set{using(var k=Registry.CurrentUser.CreateSubKey(Run)){
            if(value)k.SetValue(AppName,"\""+System.Reflection.Assembly.GetExecutingAssembly().Location+"\" --tray");
            else k.DeleteValue(AppName,false);
        }}
    }
}
}
