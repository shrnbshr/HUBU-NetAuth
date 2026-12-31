using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Web;
using System.Web.Script.Serialization;

namespace Hubu {
internal class Reply {
    public int? code {get;set;}
    public string authCode {get;set;}
    public string authMsg {get;set;}
    public string msg {get;set;}
    public string dialCode {get;set;}
    public bool? enableDial {get;set;}
    public Online online {get;set;}
    public string isChangePwd {get;set;}
    public string csrf_token {get;set;}
    public enum State { Unknown, Online, Offline, Dialing, DialError }
    public bool ForAccount(string name)=>!string.IsNullOrWhiteSpace(name) &&
        string.Equals(online?.Username,name,StringComparison.Ordinal);
    public bool MatchesDevice(Link link)=>link!=null && link.CanProbe &&
        (string.IsNullOrEmpty(online?.UserIpv4) || online.UserIpv4==link.Ip) &&
        (string.IsNullOrEmpty(online?.UserMac) || Link.NormalizeMac(online.UserMac)==link.Mac);
    public State Classify(Link link){
        if(!MatchesDevice(link) || LoginIssue.Challenge(this)!=null)return State.Unknown;
        if(code==0 && authCode=="ok:radius" && online?.UserIpv4==link.Ip && enableDial.HasValue){
            if(Contains("密码错误","认证失败","未登录","不在线","未认证","已下线"))return State.Unknown;
            if(!enableDial.Value && !string.IsNullOrEmpty(dialCode) && dialCode!="ok:dialup")return State.Unknown;
            if(enableDial.Value && dialCode!="ok:dialup")return string.IsNullOrEmpty(dialCode)?State.Dialing:State.DialError;
            return State.Online;
        }
        // An error, unknown status or wrong device must never trigger a credential request.
        if(code.HasValue && code!=0 && authCode!="ok:radius" && string.IsNullOrEmpty(dialCode) &&
           string.IsNullOrEmpty(online?.Username) &&
           Contains("未登录","未登陆","离线","不在线","未在线","未认证","已下线","被挤下线","被迫下线","未上线","未连接") &&
           !Contains("已在线","已登录","已登陆","已认证","未下线","请勿","正在登录","其他设备","改密","已上线","需验证","非离线","并未离线","未离线","请先下线","并非","取消") &&
           !Contains("错误","失效","超时","异常","失败","令牌","频繁","验证码","限制","禁止","过期","无效","繁忙","CSRF","csrf"))return State.Offline;
        return State.Unknown;
    }
    public bool Contains(params string[] words)=>words.Any(w=>(msg??"").Contains(w) || (authMsg??"").Contains(w));
}
internal class Online {
    public string Username {get;set;}
    public string UserIpv4 {get;set;}
    public string UserMac {get;set;}
    public string AddTime {get;set;}
}
internal sealed class LoginIssue {
    internal static readonly LoginIssue DialFailure=new LoginIssue("账号已登录，请点「校园网认证页」查看原因。",true);
    internal readonly string Message;
    internal readonly bool NeedsPage;
    internal LoginIssue(string message,bool web=false){Message=message;NeedsPage=web;}
    internal static LoginIssue Challenge(Reply answer){
        if(answer.code==2 || answer.Contains("验证码"))return new LoginIssue("需要验证码，请点右下角「校园网认证页」。",true);
        if(answer.isChangePwd=="1" || answer.Contains("修改密码","强制改密","密码已过期"))
            return new LoginIssue("请点右下角「校园网认证页」，先修改密码。",true);
        if(answer.Contains("二次验证","身份验证","验证身份","账号异常","账户异常","账号冻结","账号锁定","额外验证","实名认证"))
            return new LoginIssue("请点右下角「校园网认证页」完成验证。",true);
        return null;
    }
}

internal class Portal : IDisposable {
    internal const string Root="http://122.204.223.188";
    HttpClient client;
    readonly HttpMessageHandler handler;
    Func<bool> current;
    readonly JavaScriptSerializer json=new JavaScriptSerializer{MaxJsonLength=65536,RecursionLimit=16};
    string csrf,referer;
    string nas;
    DateTime initialized;
    public Link Network;
    public Portal(HttpMessageHandler handler=null){this.handler=handler;}
    public void Dispose()=>client?.Dispose();
    public bool Current(Link selected)=>Link.Same(Network,selected) && (DateTime.UtcNow-initialized).TotalMinutes<20;
    static Uri Local(Uri path){
        if(path==null)throw new InvalidOperationException();
        var u=new Uri(new Uri(Root),path);
        if(u.GetLeftPart(UriPartial.Authority)!=Root || u.UserInfo!="" || u.Fragment!="")throw new InvalidOperationException();
        return u;
    }
    public async Task Init(Link selected,Func<bool> onSameNetwork,CancellationToken ct){
        if(client!=null || selected==null || !selected.CanProbe)throw new InvalidOperationException();
        current=onSameNetwork;
        client=new HttpClient(handler??new CampusHttp(selected,current)){
            BaseAddress=new Uri(Root),Timeout=TimeSpan.FromSeconds(7),MaxResponseContentBufferSize=65536
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("HUBU-NetAuth/"+typeof(Portal).Assembly.GetName().Version.ToString(2)+" (Windows)");
        string path="/api/r/default";
        for(int i=0;i<4;i++){
            ct.ThrowIfCancellationRequested();
            if(handler!=null && !current())throw new InvalidOperationException();
            using(var res=await client.GetAsync(path,ct)){
                ct.ThrowIfCancellationRequested();
                if((int)res.StatusCode<300 || (int)res.StatusCode>=400)throw new InvalidOperationException();
                var dest=Local(res.Headers.Location);
                path=dest.PathAndQuery;
                if(dest.AbsolutePath.StartsWith("/api/r/",StringComparison.Ordinal))continue;
                if(dest.AbsolutePath!="/tpl/default/login_account.html" && dest.AbsolutePath!="/tpl/default/login.html")throw new InvalidOperationException();
                var query=HttpUtility.ParseQueryString(dest.Query);
                nas=query["nasId"];
                if(string.IsNullOrEmpty(nas)||nas.Length>8||!nas.All(c=>c>='0' && c<='9'))throw new InvalidOperationException();
                if(selected.Ip!=query["ip"] || (handler!=null && !current()))throw new InvalidDataException();
                Network=selected;
                referer=Root+"/tpl/default/login_account.html?ip="+Network.Ip+"&nasId="+nas;
                break;
            }
        }
        if(referer==null)throw new InvalidOperationException();
        csrf=(await Send("/api/csrf-token",null,ct)).csrf_token;
        if(string.IsNullOrEmpty(csrf) || csrf.Length>512 || csrf.Any(c=>c<33 || c>126))throw new InvalidOperationException();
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
            ct.ThrowIfCancellationRequested();
            if(handler!=null && !current())throw new InvalidOperationException();
            using(var response=await client.SendAsync(request,ct)){
                ct.ThrowIfCancellationRequested();
                if(response.StatusCode!=HttpStatusCode.OK)throw new InvalidDataException();
                if(!string.Equals(response.Content.Headers.ContentType?.MediaType,"application/json",StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException();
                var body=await response.Content.ReadAsStringAsync();
                ct.ThrowIfCancellationRequested();
                return Parse(body,path=="/api/csrf-token");
            }
        }
    }
    // Avoid the serializer's implicit conversions, e.g. false to code 0 or a
    // numeric username to a string. Extra fields never enter the login state.
    Reply Parse(string body,bool tokenOnly){
        if(!(json.DeserializeObject(body) is IDictionary<string,object> data))throw new InvalidDataException();
        T Read<T>(IDictionary<string,object> source,string key){
            if(!source.TryGetValue(key,out object value) || value==null)return default;
            if(value is T result)return result;
            throw new InvalidDataException();
        }
        if(tokenOnly)return new Reply{csrf_token=Read<string>(data,"csrf_token")};
        var account=Read<IDictionary<string,object>>(data,"online");
        return new Reply{
            code=Read<int?>(data,"code"),authCode=Read<string>(data,"authCode"),authMsg=Read<string>(data,"authMsg"),
            msg=Read<string>(data,"msg"),isChangePwd=Read<string>(data,"isChangePwd"),
            enableDial=Read<bool?>(data,"enableDial"),dialCode=Read<string>(data,"dialCode"),
            online=account==null?null:new Online{
                Username=Read<string>(account,"Username"),UserIpv4=Read<string>(account,"UserIpv4"),
                UserMac=Read<string>(account,"UserMac"),AddTime=Read<string>(account,"AddTime")
            }
        };
    }
    public Task<Reply> Status(CancellationToken ct)=>Send("/api/account/status",null,ct);
    public bool DialExpected {get;private set;}
    public async Task<LoginIssue> Login(string user,string password,Func<bool> authorized,CancellationToken ct){
        if(string.IsNullOrWhiteSpace(user) || string.IsNullOrEmpty(password))throw new InvalidOperationException();
        var form=new Dictionary<string,string>{{"username",user},{"password",password},{"nasId",nas},{"isp","local"},{"timeLimit",""}};
        foreach(var action in new[]{"check","login"}){
            ct.ThrowIfCancellationRequested();
            if(!authorized())throw new InvalidOperationException();
            var answer=await Send("/api/account/"+action,form,ct);
            ct.ThrowIfCancellationRequested();
            if(!authorized())throw new InvalidOperationException();
            if(!answer.MatchesDevice(Network))throw new InvalidDataException();
            var challenge=LoginIssue.Challenge(answer);
            if(challenge!=null)return challenge;
            if(answer.code==null)throw new InvalidDataException();
            if(answer.code!=0){
                if(answer.Contains("繁忙","稍后重试","服务暂不可用","在线数已达","设备数已达"))throw new HttpRequestException();
                if(answer.Contains("密码","账号","账户","口令"))return new LoginIssue("账号或密码有误，请检查后重试。");
                return new LoginIssue("请点右下角「校园网认证页」查看原因。",true);
            }
            if(action=="check"){
                if(answer.isChangePwd!="0" || answer.Contains("错误","失败","已在线","已登录","已登陆","已认证") ||
                    answer.online!=null || answer.authCode=="ok:radius")throw new InvalidDataException();
            }else{
                if(!answer.ForAccount(user) || answer.authCode!="ok:radius" ||
                   answer.Classify(Network)==Reply.State.Unknown)throw new InvalidDataException();
                DialExpected=answer.enableDial==true;
                if(answer.Classify(Network)==Reply.State.DialError)
                    return LoginIssue.DialFailure;
            }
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
