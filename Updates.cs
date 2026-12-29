using System;
using System.IO;
using System.Net;
using System.Security.Authentication;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Hubu {
internal sealed class UpdateInfo {
    public string product {get;set;}
    public string version {get;set;}
    public int size {get;set;}
    public string sha256 {get;set;}
    public string notes {get;set;}
    internal byte[] Data,Signature;
    internal Version Number;
    internal const int MaxSize=32*1024*1024;
    internal static Version Current=>typeof(UpdateInfo).Assembly.GetName().Version;
    internal static byte[] PublicKey(){
        using(var r=new StreamReader(typeof(UpdateInfo).Assembly.GetManifestResourceStream("update.pub")))
            return Convert.FromBase64String(r.ReadToEnd());
    }
    internal static UpdateInfo Verify(byte[] data,byte[] signature,byte[] publicKey){
        if(data.Length>32768 || signature.Length!=64)throw new InvalidDataException();
        using(var key=CngKey.Import(publicKey,CngKeyBlobFormat.EccPublicBlob))
        using(var signer=new ECDsaCng(key)){
            signer.HashAlgorithm=CngAlgorithm.Sha256;
            if(!signer.VerifyData(data,signature))throw new InvalidDataException();
        }
        var json=new UTF8Encoding(false,true).GetString(data);
        var info=new JavaScriptSerializer{MaxJsonLength=32768,RecursionLimit=4}.Deserialize<UpdateInfo>(json);
        if(info==null || info.product!="HUBU-NetAuth" || info.size<1 || info.size>MaxSize ||
           !Regex.IsMatch(info.sha256??"", @"\A[0-9a-f]{64}\z") ||
           !Regex.IsMatch(info.version??"", @"\A[0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5}\z") ||
           !Version.TryParse(info.version+".0",out info.Number) || info.Number.ToString(3)!=info.version ||
           string.IsNullOrWhiteSpace(info.notes) || info.notes.Length>4096)throw new InvalidDataException();
        info.Data=data;info.Signature=signature;
        return info;
    }
    internal static string Hash(Stream file){
        using(var hasher=SHA256.Create())
            return BitConverter.ToString(hasher.ComputeHash(file)).Replace("-","").ToLowerInvariant();
    }
    internal void Validate(Stream file){
        if(file.Length!=size || Hash(file)!=sha256)throw new InvalidDataException();
    }
}

// Update traffic uses the system proxy independently of the campus portal session.
internal sealed class UpdateFeed:IDisposable {
    const string Releases="https://github.com/shrnbshr/HUBU-NetAuth/releases/";
    readonly HttpClient http;
    internal UpdateFeed(HttpMessageHandler handler=null){
        // The portable Framework EXE has no app.config. Avoid legacy TLS defaults
        // on this client without changing ServicePointManager for campus traffic.
        http=new HttpClient(handler??new HttpClientHandler{
            UseCookies=false,AllowAutoRedirect=false,SslProtocols=SslProtocols.Tls12
        });
        http.DefaultRequestHeaders.UserAgent.ParseAdd("HUBU-NetAuth-Updater");
    }
    public void Dispose()=>http.Dispose();
    static bool Trusted(Uri url){
        return url.Scheme=="https" && url.IsDefaultPort && url.UserInfo=="" &&
            ((url.Host=="github.com" && url.AbsolutePath.StartsWith("/shrnbshr/HUBU-NetAuth/releases/",StringComparison.Ordinal))
            || url.Host=="release-assets.githubusercontent.com" || url.Host=="objects.githubusercontent.com");
    }
    async Task Fetch(string path,int limit,Stream output,Action<int> progress,CancellationToken ct){
        var url=new Uri(Releases+path);
        for(int redirects=0;redirects<=5;redirects++){
            if(!Trusted(url))throw new InvalidDataException();
            using(var res=await http.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,ct).ConfigureAwait(false)){
                if((int)res.StatusCode>=300 && (int)res.StatusCode<400 && res.Headers.Location!=null){
                    url=new Uri(url,res.Headers.Location);continue;
                }
                if(res.StatusCode!=HttpStatusCode.OK)throw new HttpRequestException();
                if(res.Content.Headers.ContentLength>limit)throw new InvalidDataException();
                using(var input=await res.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using(ct.Register(input.Dispose)){
                    byte[] buffer=new byte[65536];
                    int total=0,n;
                    while((n=await input.ReadAsync(buffer,0,buffer.Length,ct).ConfigureAwait(false))>0){
                        total+=n;
                        if(total>limit)throw new InvalidDataException();
                        await output.WriteAsync(buffer,0,n,ct).ConfigureAwait(false);
                        progress?.Invoke(total);
                    }
                    ct.ThrowIfCancellationRequested();
                    return;
                }
            }
        }
        throw new InvalidDataException();
    }
    internal async Task<UpdateInfo> Latest(CancellationToken ct){
        using(var data=new MemoryStream())
        using(var sig=new MemoryStream()){
            await Task.WhenAll(Fetch("latest/download/update.json",32768,data,null,ct),
                               Fetch("latest/download/update.sig",64,sig,null,ct)).ConfigureAwait(false);
            return UpdateInfo.Verify(data.ToArray(),sig.ToArray(),UpdateInfo.PublicKey());
        }
    }
    internal async Task Download(UpdateInfo info,string file,Action<int> progress,CancellationToken ct){
        if(info.Number<=UpdateInfo.Current)throw new InvalidDataException();
        using(var output=new FileStream(file,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,65536,true)){
            await Fetch("download/v"+info.version+"/HUBU-NetAuth.exe",info.size,output,progress,ct).ConfigureAwait(false);
            output.Flush(true);
            output.Position=0;
            info.Validate(output);
        }
        if(AssemblyName.GetAssemblyName(file).Version!=info.Number)throw new InvalidDataException();
    }
}
}
