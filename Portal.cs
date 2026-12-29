using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Web;
using System.Web.Script.Serialization;

namespace Hubu {
internal sealed class Link {
    public string Key, Ip, Mac, Type, Gateway;
    [DllImport("iphlpapi.dll")] static extern int GetIpNetTable(IntPtr rows,ref int size,bool sort);
    static string GatewayMac(int index,IPAddress gateway) {
        int size=0;
        GetIpNetTable(IntPtr.Zero,ref size,false);
        if(size<=4||size>16777216)return null;
        var table=Marshal.AllocHGlobal(size);
        try {
            if(GetIpNetTable(table,ref size,false)!=0)return null;
            for(int i=0;i<Math.Min(Marshal.ReadInt32(table),(size-4)/24);i++){
                int pos=4+24*i;
                if(Marshal.ReadInt32(table,pos)!=index || Marshal.ReadInt32(table,pos+4)!=6 ||
                   Marshal.ReadInt32(table,pos+16)!=BitConverter.ToInt32(gateway.GetAddressBytes(),0) ||
                   Marshal.ReadInt32(table,pos+20)<3)continue;
                byte[] mac=new byte[6];Marshal.Copy(IntPtr.Add(table,pos+8),mac,0,6);
                if(mac.Any(x=>x!=0))return BitConverter.ToString(mac);
            }
        } finally {Marshal.FreeHGlobal(table);}
        return null;
    }
    public static List<Link> Candidates(){
        var list=new List<Link>();
        foreach(var nic in NetworkInterface.GetAllNetworkInterfaces()){
            bool wifi=nic.NetworkInterfaceType==NetworkInterfaceType.Wireless80211;
            if(nic.OperationalStatus!=OperationalStatus.Up || (!wifi && nic.NetworkInterfaceType!=NetworkInterfaceType.Ethernet))continue;
            try {
                var props=nic.GetIPProperties();
                var gw=props.GatewayAddresses.Select(a=>a.Address).FirstOrDefault(a=>a.AddressFamily==AddressFamily.InterNetwork);
                if(gw==null)continue;
                foreach(var ua in props.UnicastAddresses){
                    var ip=ua.Address;
                    if(ip.AddressFamily!=AddressFamily.InterNetwork || ip.GetAddressBytes()[0]!=10)continue;
                    var mac=GatewayMac(props.GetIPv4Properties().Index,gw);
                    list.Add(new Link{Ip=ip.ToString(),Mac=BitConverter.ToString(nic.GetPhysicalAddress().GetAddressBytes()),
                        Gateway=gw.ToString(),Key=mac==null?null:nic.Id+"|"+gw+"|"+mac,Type=wifi?"Wi-Fi":"以太网"});
                }
            }catch(NetworkInformationException){}
        }
        return list;
    }
    public static bool Same(Link a,Link b)=>a!=null && b!=null && a.Key!=null && a.Key==b.Key && a.Ip==b.Ip;
}
internal class Reply {
    public int? code {get;set;}
    public string authCode {get;set;}
    public string msg {get;set;}
    public string dialCode {get;set;}
    public bool? enableDial {get;set;}
    public Online online {get;set;}
    public string isChangePwd {get;set;}
    public string csrf_token {get;set;}
    public enum State { Unknown, Online, Offline, Dialing, DialError }
    public State Classify(string ip){
        if(code==0 && online!=null && online.UserIpv4==ip){
            if(enableDial==true && dialCode!="ok:dialup")return string.IsNullOrEmpty(dialCode)?State.Dialing:State.DialError;
            return State.Online;
        }
        // The portal displays the account form on a nonzero status code.
        // Treat transport / security failures and other devices as unknown.
        if(code!=null && code!=0 && (code==1 || code==-1 || Contains("未登录","未登陆","离线","不在线","未在线","未认证","下线","未上线","未连接")) &&
          !Contains("错误","失效","超时","异常","失败","令牌","频繁","验证码","限制","禁止","过期","无效","繁忙","CSRF","csrf") &&
          (online==null || string.IsNullOrEmpty(online.UserIpv4) || online.UserIpv4==ip))return State.Offline;
        return State.Unknown;
    }
    public bool Contains(params string[] words)=>words.Any(w=>(msg??"").Contains(w));
}
internal class Online {
    public string UserIpv4 {get;set;}
    public string AddTime {get;set;}
}
internal class Portal : IDisposable {
    internal const string Root="http://122.204.223.188";
    readonly HttpClient client;
    readonly JavaScriptSerializer json=new JavaScriptSerializer{MaxJsonLength=65536};
    string csrf,referer;
    string nas;
    DateTime initialized;
    public Link Network;
    public Portal(HttpMessageHandler handler=null){
        client=new HttpClient(handler??new HttpClientHandler{UseProxy=false,AllowAutoRedirect=false,UseCookies=true,CookieContainer=new CookieContainer()});
        client.BaseAddress=new Uri(Root);
        client.Timeout=TimeSpan.FromSeconds(7);
        client.MaxResponseContentBufferSize=65536;
        client.DefaultRequestHeaders.UserAgent.ParseAdd("HUBU-NetAuth/"+typeof(Portal).Assembly.GetName().Version.ToString(2)+" (Windows)");
    }
    public void Dispose()=>client.Dispose();
    public bool Current(List<Link> links)=>Network!=null && links.Any(n=>Link.Same(n,Network)) && (DateTime.UtcNow-initialized).TotalMinutes<20;
    static Uri Local(Uri path){
        if(path==null)throw new InvalidOperationException();
        var u=new Uri(new Uri(Root),path);
        if(u.GetLeftPart(UriPartial.Authority)!=Root || u.UserInfo!="")throw new InvalidOperationException();
        return u;
    }
    public async Task Init(Func<List<Link>> networks,CancellationToken ct){
        string path="/api/r/default";
        for(int i=0;i<4;i++){
            using(var res=await client.GetAsync(path,ct)){
                if((int)res.StatusCode<300 || (int)res.StatusCode>=400)throw new InvalidOperationException();
                var dest=Local(res.Headers.Location);
                path=dest.PathAndQuery;
                if(dest.AbsolutePath.StartsWith("/api/r/"))continue;
                if(!dest.AbsolutePath.StartsWith("/tpl/default/login"))throw new InvalidOperationException();
                var query=HttpUtility.ParseQueryString(dest.Query);
                nas=query["nasId"];
                if(string.IsNullOrEmpty(nas)||nas.Length>8||!nas.All(char.IsDigit))throw new InvalidOperationException();
                Network=networks().FirstOrDefault(n=>n.Ip==query["ip"]);
                if(Network==null)throw new InvalidOperationException();
                referer=Root+"/tpl/default/login_account.html"+dest.Query;
                break;
            }
        }
        if(referer==null)throw new InvalidOperationException();
        csrf=(await Send("/api/csrf-token",null,ct)).csrf_token;
        if(string.IsNullOrEmpty(csrf))throw new InvalidOperationException();
        initialized=DateTime.UtcNow;
    }
    async Task<Reply> Send(string path,Dictionary<string,string> data,CancellationToken ct){
        using(var request=new HttpRequestMessage(data==null?HttpMethod.Get:HttpMethod.Post,path)){
            request.Headers.Referrer=new Uri(referer);
            request.Headers.Add("X-Requested-With","XMLHttpRequest");
            request.Headers.Add("X-Kl-Kfa-Ajax-Request","Ajax_Request");
            if(csrf!=null)request.Headers.Add("X-Csrf-Token",csrf);
            if(data!=null){
                request.Headers.Add("Origin",Root);
                request.Content=new FormUrlEncodedContent(data);
            }
            using(var response=await client.SendAsync(request,ct)){
                response.EnsureSuccessStatusCode();
                if(response.Content.Headers.ContentType?.MediaType!="application/json")throw new InvalidOperationException();
                return json.Deserialize<Reply>(await response.Content.ReadAsStringAsync())??throw new InvalidOperationException();
            }
        }
    }
    public Task<Reply> Status(CancellationToken ct)=>Send("/api/account/status",null,ct);
    public async Task<string> Login(string user,string password,Func<bool> stillTrusted,CancellationToken ct){
        var form=new Dictionary<string,string>{{"username",user},{"password",password},{"nasId",nas},{"isp","local"},{"timeLimit",""}};
        foreach(var action in new[]{"check","login"}){
            ct.ThrowIfCancellationRequested();
            if(!stillTrusted())throw new InvalidOperationException();
            var answer=await Send("/api/account/"+action,form,ct);
            if(answer.code==2)return "需要验证码，请在学校网页完成认证";
            if(answer.code!=0){
                if(answer.Contains("繁忙","稍后重试","服务暂不可用","在线数已达","设备数已达"))throw new HttpRequestException();
                if(answer.Contains("密码","账号","账户","口令"))return "请在账户页核对账号和密码";
                return "学校未通过认证，请打开校园网网页检查";
            }
            if(action=="check" && answer.isChangePwd=="1")return "学校要求修改密码，请先在网页处理";
        }
        return null;
    }
}
internal class Retry {
    public DateTime Next;
    public int Failures;
    public Queue<DateTime> Attempts=new Queue<DateTime>();
    public void Delay(DateTime time){
        Next=time.AddSeconds(Math.Min(300,10*(1<<Math.Min(5,Failures))));
        Failures=Math.Min(6,Failures+1);
    }
    public bool Ready(DateTime time){
        while(Attempts.Count>0 && Attempts.Peek()<=time.AddMinutes(-5))Attempts.Dequeue();
        if(Attempts.Count>=3)Next=Attempts.Peek().AddMinutes(5)>Next?Attempts.Peek().AddMinutes(5):Next;
        return time>=Next;
    }
    public void Success(){Failures=0;Next=DateTime.MinValue;}
}
}
