using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace Hubu {
// All paths are derived from the running app, never from release text or a target path argument.
internal sealed class Install {
    static string Self=>Assembly.GetExecutingAssembly().Location;
    readonly string target,id,helper,backup;
    internal readonly string Pending;
    string ReadyName=>@"Local\HUBU-NetAuth-Ready-"+id;
    internal Install():this(Self,Guid.NewGuid().ToString("N")){}
    Install(string exe,string nonce){
        target=exe;id=nonce;
        string prefix=exe+"."+nonce;
        Pending=prefix+".new";backup=prefix+".bak";helper=prefix+".exe";
    }
    static void Remove(string path){
        try{File.Delete(path);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
    internal void Discard(){Remove(Pending);Remove(helper);}
    static string Hash(string path){
        using(var f=File.OpenRead(path))return UpdateInfo.Hash(f);
    }
    static ProcessStartInfo StartInfo(string path,string args)=>new ProcessStartInfo(path,args){
        UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(path)
    };
    internal void HandOff(UpdateInfo info,bool tray){
        File.Copy(target,helper);
        var start=StartInfo(helper,"--apply "+id+" "+Process.GetCurrentProcess().Id+(tray?" --tray":""));
        start.RedirectStandardInput=true;
        start.RedirectStandardOutput=true;
        start.CreateNoWindow=true;
        using(var locked=File.OpenRead(helper)){
            if(UpdateInfo.Hash(locked)!=Hash(target))throw new InvalidDataException();
            using(var worker=Process.Start(start)){
                try{
                    worker.StandardInput.WriteLine(Convert.ToBase64String(info.Data));
                    worker.StandardInput.WriteLine(Convert.ToBase64String(info.Signature));
                    var accepted=worker.StandardOutput.ReadLineAsync();
                    if(!accepted.Wait(15000) || accepted.Result!="ready")throw new IOException();
                    worker.StandardInput.WriteLine("commit");
                }catch{
                    worker.StandardInput.Close();
                    if(!worker.WaitForExit(2000)){worker.Kill();worker.WaitForExit();}
                    throw;
                }
            }
        }
    }
    internal static int Apply(string[] args){
        try{
            if(args.Length<3 || !Guid.TryParseExact(args[1],"N",out _))return 1;
            using(var parent=Process.GetProcessById(int.Parse(args[2]))){
                var job=new Install(parent.MainModule.FileName,args[1]);
                if(!string.Equals(job.helper,Self,StringComparison.OrdinalIgnoreCase) ||
                   Hash(job.target)!=Hash(Self))return 2;
                var info=UpdateInfo.Verify(Convert.FromBase64String(Console.ReadLine()),
                    Convert.FromBase64String(Console.ReadLine()),UpdateInfo.PublicKey());
                if(info.Number<=UpdateInfo.Current)return 3;
                using(var input=File.OpenRead(job.Pending))info.Validate(input);
                Console.WriteLine("ready");Console.Out.Flush();
                if(Console.ReadLine()!="commit" || !parent.WaitForExit(30000))return 4;
                return job.Replace(info,args.Length==4 && args[3]=="--tray");
            }
        }catch{return 5;}
    }
    string RestartArgs(string mode,bool tray)=>mode+" "+id+" "+Process.GetCurrentProcess().Id+(tray?" --tray":"");
    int Replace(UpdateInfo info,bool tray){
        bool moved=false;
        try{
            if(Hash(target)!=Hash(Self) || File.Exists(backup))throw new IOException();
            using(var file=File.OpenRead(Pending))info.Validate(file);
            File.Replace(Pending,target,backup);
            moved=true;
            using(var ready=new EventWaitHandle(false,EventResetMode.ManualReset,ReadyName))
            using(var file=File.OpenRead(target)){
                info.Validate(file);
                using(var child=Process.Start(StartInfo(target,RestartArgs("--updated",tray)))){
                    // Wait for the WPF dispatcher and tray, not just process creation.
                    for(int i=0;i<300;i++){
                        if(ready.WaitOne(100)){
                            Remove(backup);
                            return 0;
                        }
                        if(child.HasExited)throw new IOException();
                    }
                    if(!child.HasExited){child.Kill();child.WaitForExit();}
                    throw new TimeoutException();
                }
            }
        }catch{
            try{
                if(moved || (!File.Exists(target) && File.Exists(backup))){
                    if(Hash(backup)!=Hash(Self))throw new InvalidDataException();
                    if(File.Exists(target))File.Replace(backup,target,null);
                    else File.Move(backup,target);
                }
                using(var old=File.OpenRead(target)){
                    if(UpdateInfo.Hash(old)!=Hash(Self))throw new InvalidDataException();
                    using(var ready=new EventWaitHandle(false,EventResetMode.ManualReset,ReadyName))
                    using(var child=Process.Start(StartInfo(target,RestartArgs("--restored",tray)))){
                        for(int i=0;i<300;i++){
                            if(ready.WaitOne(100))return 6;
                            if(child.HasExited)throw new IOException();
                        }
                    }
                }
                return 6;
            }catch{
                System.Windows.MessageBox.Show("更新未完成，请在原目录检查程序和 .bak 备份文件。","HUBU NetAuth");
                return 7;
            }
        }finally{Remove(Pending);}
    }
    internal static bool Acknowledge(string[] args){
        if(args.Length<3 || (args[0]!="--updated" && args[0]!="--restored") ||
           !Guid.TryParseExact(args[1],"N",out _) || !int.TryParse(args[2],out int pid))return false;
        var job=new Install(Self,args[1]);
        Process worker=null;
        try{
            worker=Process.GetProcessById(pid);
            if(!string.Equals(worker.MainModule.FileName,job.helper,StringComparison.OrdinalIgnoreCase)){
                worker.Dispose();return false;
            }
            using(var ready=EventWaitHandle.OpenExisting(job.ReadyName))ready.Set();
        }catch{worker?.Dispose();return false;}
        Task.Run(()=>{
            using(worker)if(worker.WaitForExit(35000))Remove(job.helper);
        });
        return true;
    }
}
}
