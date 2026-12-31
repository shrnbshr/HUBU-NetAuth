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
    void LoginFailure(Link link,string reason,bool website=false,string title="登录失败"){
        if(website)webLink=link;
        if(opt.IsTrusted(link))heldNetwork=link.Key;
        Display(title,reason);
        Feedback(reason);
        Text("Foot").Text=website?"请打开右下角的「校园网认证页」":
            page==0 && !Trusted?"只在校内登录，学校不会加密账号和密码。":"已保存的账号和网络没有变化";
    }
    void ExistingSession(Link link,Reply status,string note,string advice){
        if(opt.IsTrusted(link) && !status.ForAccount(user))heldNetwork=link.Key;
        webLink=link;
        OnlineStatus(status,note);
        Feedback(advice);
        Text("Foot").Text="未提交密码，已保存的账号和网络没有变化";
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
                Display("正在登录","正在登录校园网，请稍候。");
                Text("Foot").Text="确认是校园网后才会发送账号和密码";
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
                                LoginFailure(selected,"登录次数较多，请在 "+retry.Next.ToLocalTime().ToString("HH:mm:ss")+" 后重试。");
                                return;
                            }
                            if(!entered && opt.Blocked){
                                LoginFailure(selected,"请在「账户」重新输入密码，再登录。");return;
                            }
                            // Do not read the saved secret or materialize the password
                            // box as plaintext until identity and offline status agree.
                            if(!Authorized())throw new OperationCanceledException();
                            secret=entered?Pwd.Password:getPassword(name);
                            if(string.IsNullOrEmpty(secret)){
                                LoginFailure(selected,"请在「账户」重新输入密码。");return;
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
                                LoginFailure(selected,issue.Message,issue.NeedsPage,issue==LoginIssue.DialFailure?"联网失败":"登录失败");return;
                            }
                            posted=true;
                            needDial=probe.DialExpected;
                            state=State.Dialing;
                        }
                        if(state==State.Dialing){
                            Feedback(Connecting);
                            Display("正在连接",Connecting);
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
                        if(state==State.DialError){LoginFailure(selected,LoginIssue.DialFailure.Message,true,"联网失败");return;}
                        if(state==State.Offline || state==State.Dialing){
                            LoginFailure(selected,"还没连上网，请稍后再试。");return;
                        }
                        if(state!=State.Online || (needDial && status.dialCode!="ok:dialup"))
                            throw new InvalidDataException();
                        if(!status.ForAccount(name)){
                            bool missing=string.IsNullOrWhiteSpace(status.online?.Username);
                            var message=missing?
                                "查不到当前账号，请点「校园网认证页」确认。":"当前账号不同，请点「校园网认证页」确认。";
                            if(posted)LoginFailure(selected,message,true);
                            else ExistingSession(selected,status,missing?message:OtherAccount,message);
                            return;
                        }
                        if(!posted && entered && user!="" && name!=user){
                            ExistingSession(selected,status,OtherAccount,
                                "这台电脑已用另一个账号登录。下次登录时再换账号。");
                            return;
                        }
                        if(!posted && (entered || opt.Blocked)){
                            // A matching, pre-existing session proves the current link, not
                            // the newly typed password. Keep the vault and auto setting intact.
                            ExistingSession(selected,status,"已登录校园网。请在下次登录时再输入新密码。",
                                "这台电脑已登录，没法验证新密码。等下次登录时再输入，新密码才会保存。");
                            return;
                        }
                        if(posted && entered){
                            try{saveCredential(name,secret);}
                            catch{
                                if(opt.IsTrusted(selected))heldNetwork=selected.Key;
                                OnlineStatus(status,"已登录校园网，但账号和密码没能保存。");
                                Text("Foot").Text="请检查 Windows 凭据管理器";
                                Feedback("已登录，但没能保存账号和密码。请检查 Windows 凭据管理器。");return;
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
                        const string switched="网络已切换，请确认后重新登录。";
                        Feedback(loginCancelled?"已取消登录。":switched);
                        Display(loginCancelled?"已取消":"登录已停止",loginCancelled?"需要上网时，点「登录校园网」。":switched);
                        Text("Foot").Text="本次登录已停止";
                    }else LoginFailure(selected,ct.IsCancellationRequested?"登录超时，请稍后再试。":
                        "请确认已接入校园网，再试一次。");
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
            OnlineStatus(status,"已登录校园网，但没能记住这个网络。");
            Feedback("已登录，但没能记住这个网络。请检查文件夹权限。");return false;
        }
        selectedForLogin=null;
        heldNetwork=null;lastObserved=link;webLink=link;
        retry.Success();
        OnlineStatus(status);
        return true;
    }
}
}
