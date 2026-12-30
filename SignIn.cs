using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using State=Hubu.Reply.State;

namespace Hubu {
internal partial class App {
    // Only a click (or Enter in the form) creates this short-lived authorization.
    // A background check has no way to create a record or replace a credential.
    Action<string,string> saveCredential=Vault.Save;
    Func<int,CancellationToken,Task> delay=Task.Delay;
    Link selectedForLogin,webLink;
    Link FormLink=>selectedForLogin??net;
    bool changedPassword,loginCancelled;
    bool SigningIn=>loginOp!=null;

    void CancelLogin(){
        if(!SigningIn)return;
        loginCancelled=true;
        Interrupt(loginOp);
    }
    void LoginFromForm(){
        if(SigningIn || NetworkOpen)return;
        string name=Username.Text.Trim();
        if(string.IsNullOrEmpty(name) || !changedPassword && name!=user){
            Feedback("请填写校园网账号和密码。");
            if(name=="")Username.Focus();else Pwd.Focus();
            return;
        }
        SignIn(FormLink,name,changedPassword,true);
    }
    void LoginFromHome(){
        if(SigningIn || NetworkOpen)return;
        if(user=="" || opt.Blocked){
            Page(1);
            if(user=="")Username.Focus();else Pwd.Focus();
        }else SignIn(net,user,false,false);
    }
    void LoginFailure(Link link,string reason,bool website=false){
        if(website)webLink=link;
        if(opt.IsTrusted(link))heldNetwork=link.Key;
        Display("登录失败",reason);
        Feedback(reason);
        Text("Foot").Text=website?"需要在学校网页完成验证":
            page==0 && !Trusted?"仅在校内重试    ·    学校使用 HTTP 明文认证":"未更改已保存的账户和网络";
    }
    void ExistingSession(Link link,Reply status,string note,string advice){
        if(opt.IsTrusted(link) && !status.ForAccount(user))heldNetwork=link.Key;
        webLink=link;
        OnlineStatus(status,note);
        Feedback(advice);
        Text("Foot").Text="本机已在线    ·    未提交密码，未更改账户或网络";
    }

    async void SignIn(Link selected,string name,bool entered,bool enable){
        if(SigningIn || quitting || installing || Volatile.Read(ref queued)!=0)return;
        if(selected?.CanProbe!=true || string.IsNullOrWhiteSpace(name) || (!entered && name!=user)){
            Feedback("请先连接校园 Wi-Fi 或校内网线。");
            return;
        }
        var epoch=Epoch;
        bool completed=false,goHome=false;
        loginCancelled=false;
        using(var op=loginOp=new CancellationTokenSource(TimeSpan.FromSeconds(45))){
            var ct=op.Token;
            bool Authorized()=>!quitting && loginOp==op && epoch==Epoch && !ct.IsCancellationRequested;
            try{
                // Only one request sequence can own a portal session at a time.
                Interrupt(cancel);
                SetLoginBusy(true);
                await polling;
                ct.ThrowIfCancellationRequested();
                DropSession();
                webLink=null;
                submitted=default;
                await VerifyLink(selected,epoch,ct);
                net=selected;
                Display("正在登录","正在确认当前连接和校园网状态");
                Text("Foot").Text="仅在确认校园网后提交登录信息";
                using(var probe=newPortal()){
                    await probe.Init(selected,()=>Present(selected,epoch),ct);
                    var status=await probe.Status(ct);
                    await VerifyLink(selected,epoch,ct);
                    ct.ThrowIfCancellationRequested();
                    if(!status.MatchesDevice(selected))throw new InvalidDataException();
                    var challenge=LoginIssue.Challenge(status);
                    if(challenge!=null){LoginFailure(selected,challenge.Message,true);return;}
                    var state=status.Classify(selected);
                    bool posted=false,needDial=state==State.Dialing;
                    string secret=null;
                    try{
                        if(state==State.Offline){
                            if(!retry.Ready(DateTime.UtcNow)){
                                LoginFailure(selected,"登录过于频繁，请在 "+retry.Next.ToLocalTime().ToString("HH:mm:ss")+" 后重试");
                                return;
                            }
                            if(!entered && opt.Blocked){
                                LoginFailure(selected,"请在账户页重新输入密码，再登录");return;
                            }
                            // Do not read the saved secret or materialize the password
                            // box as plaintext until identity and offline status agree.
                            if(!Authorized())throw new OperationCanceledException();
                            secret=entered?Pwd.Password:getPassword(name);
                            if(string.IsNullOrEmpty(secret)){
                                LoginFailure(selected,"请在账户页重新输入密码");return;
                            }
                            var now=DateTime.UtcNow;
                            retry.Attempts.Enqueue(now);retry.Delay(now);
                            var issue=await probe.Login(name,secret,Authorized,ct);
                            await VerifyLink(selected,epoch,ct);
                            ct.ThrowIfCancellationRequested();
                            if(issue!=null){
                                // A rejected replacement must not invalidate an old password.
                                if(!entered){opt.Blocked=true;opt.Auto=false;Persist();}
                                retry.Success(); // A correction is allowed; the rolling cap remains.
                                LoginFailure(selected,issue.Message,issue.NeedsPage);return;
                            }
                            posted=true;
                            needDial=probe.DialExpected;
                            state=State.Dialing;
                        }
                        if(state==State.Dialing){
                            Feedback("正在等待运营商确认连接…");
                            Text("Detail").Text="正在等待运营商确认连接";
                            // Even a successful POST is not proof of a working connection.
                            // Poll only, never replay the password while waiting for the ISP.
                            for(int i=0;i<6;i++){
                                await delay(i==0?1000:2500,ct);
                                await VerifyLink(selected,epoch,ct);
                                status=await probe.Status(ct);
                                await VerifyLink(selected,epoch,ct);
                                if(!Authorized())throw new OperationCanceledException();
                                if(!status.MatchesDevice(selected))throw new InvalidDataException();
                                challenge=LoginIssue.Challenge(status);
                                if(challenge!=null){LoginFailure(selected,challenge.Message,true);return;}
                                state=status.Classify(selected);
                                if(state!=State.Dialing && state!=State.Offline)break;
                            }
                        }
                        await VerifyLink(selected,epoch,ct);
                        if(!Authorized())throw new OperationCanceledException();
                        if(state==State.DialError){LoginFailure(selected,"拨号未成功，请在校园网认证页检查",true);return;}
                        if(state==State.Offline || state==State.Dialing){
                            LoginFailure(selected,"尚未确认拨号成功，请稍后再试");return;
                        }
                        if(state!=State.Online || (needDial && status.dialCode!="ok:dialup"))
                            throw new InvalidDataException();
                        if(!status.ForAccount(name)){
                            var message=string.IsNullOrWhiteSpace(status.online?.Username)?
                                "无法核对在线账号，未保存账户或网络":"在线账号不同，请先在校园网认证页核对";
                            if(posted)LoginFailure(selected,message,true);
                            else ExistingSession(selected,status,message,message);
                            return;
                        }
                        if(!posted && entered && user!="" && name!=user){
                            ExistingSession(selected,status,"本机已在线，原账户未替换",
                                "当前在线账号与保存的账号不同。请在离线后再登录以更换账户。");
                            return;
                        }
                        if(!posted && (entered || opt.Blocked)){
                            // A matching, pre-existing session proves the current link, not
                            // the newly typed password. Keep the vault and auto setting intact.
                            ExistingSession(selected,status,"本机已在线，密码需在离线后验证",
                                "已连接。新密码尚未验证，未保存。请在离线后再登录以验证密码。");
                            return;
                        }
                        if(posted && entered){
                            try{saveCredential(name,secret);}
                            catch{
                                if(opt.IsTrusted(selected))heldNetwork=selected.Key;
                                OnlineStatus(status,"已连接，但无法保存账户");
                                Text("Foot").Text="请检查 Windows 凭据管理器";
                                Feedback("已登录。Windows 凭据管理器写入失败，未启用新账户。");return;
                            }
                            user=name;
                        }
                        if(!Authorized())throw new OperationCanceledException();
                        completed=FinishSignIn(selected,status,enable);
                        goHome=completed && page==1;
                    }finally{secret=null;}
                }
            }catch(Exception){
                // The OS notification may arrive after the transport sees the change.
                // Refresh locally instead of leaving a stale login target on screen.
                if(Authorized()){
                    try{await VerifyLink(selected,epoch,ct);}
                    catch{if(Authorized())NetworkChanged(null);}
                }
                if(!quitting){
                    if(loginCancelled || epoch!=Epoch){
                        if(loginCancelled && opt.IsTrusted(selected))heldNetwork=selected.Key;
                        Feedback(loginCancelled?"已取消登录。":"网络已变化，已停止本次登录。");
                        Display("等待登录",loginCancelled?"已取消登录":"网络已变化，请确认连接后再登录");
                        Text("Foot").Text="本次登录已停止";
                    }else LoginFailure(selected,ct.IsCancellationRequested?"登录超时，请稍后再试":
                        "无法确认校园网状态，请检查连接后重试");
                }
            }finally{
                loginOp=null;
                if(entered)Pwd.Clear();
                if(!quitting){
                    SetLoginBusy(false);
                    UpdateAccount();
                    if(goHome)Page(0);
                    if(completed)LastCheck();
                    if(epoch!=Epoch || loginCancelled)Schedule(1);
                    else Schedule(Trusted?opt.Seconds:45,!Trusted);
                }
            }
        }
    }

    bool FinishSignIn(Link link,Reply status,bool enable){
        var previous=new List<KnownNetwork>(opt.Networks);
        bool auto=opt.Auto,blocked=opt.Blocked;
        if(!opt.IsTrusted(link)){
            string label=link.Label;
            for(int i=2;opt.Networks.Any(n=>n.Display==label);i++)label=link.Label+" "+i;
            opt.Remember(link,label);
        }
        opt.Blocked=false;
        if(enable)opt.Auto=true;
        if(!preview && !opt.Save()){
            opt.Networks=previous;opt.Auto=auto;opt.Blocked=blocked;
            OnlineStatus(status,"已连接，但无法保存网络设置");
            Feedback("已连接。网络设置保存失败，请检查本机文件夹权限。");return false;
        }
        selectedForLogin=null;
        heldNetwork=null;lastObserved=link;webLink=link;
        retry.Success();
        OnlineStatus(status,opt.Auto?"登录成功，已开启自动重连":"校园网认证通过，自动重连已关闭");
        return true;
    }
}
}
