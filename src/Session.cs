using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Wired {
// A decline in traffic never causes an authentication request.
enum Gate { Hold, Start, Continue, Pause, Changed }
sealed class LinkGate {
    string expected,id;
    int count;
    public void Reset(string card,string network,bool manual){
        id=card;expected=network;count=manual?4:0;
    }
    public Gate Next(Nic now,bool running){
        if(now==null || now.Id!=id || !now.Up || String.IsNullOrEmpty(now.Binding)){
            count=0;
            return running?Gate.Pause:Gate.Hold;
        }
        if(now.Binding!=expected){count=0;return Gate.Changed;}
        if(running){count=0;return Gate.Continue;}
        if(++count<5)return Gate.Hold;
        count=0;return Gate.Start;
    }
}
sealed class Session:IDisposable {
    readonly Profile profile;
    readonly Action<string> log;
    readonly Func<DriverState> checkDriver;
    readonly LinkGate gate=new LinkGate();
    IEngine core;
#if CHECKS
    internal Func<IEngine> Mock;
#endif
    public bool Active {get;private set;}
    public bool Online {get;private set;}
    public string Status="未连接",Note="请先确认有线网卡，填写校园网账号和密码。";
    public bool Alert;
    internal AuthPhase Phase {get;private set;}
    internal string Issue {get{return Phase==AuthPhase.Udp&&core!=null?core.UdpIssue:null;}}
    public readonly Stopwatch Clock=new Stopwatch();
    readonly Stopwatch attempt=new Stopwatch();
    readonly Stopwatch silence=new Stopwatch();
    string user,password,card,network;
    bool recovering,extensionReported;
    string lastUdpIssue;
    bool? previousEap;
    int wait=60;
    bool useFixedServer;
    public Session(Profile p,Action<string> logger,Func<DriverState> check=null){
        profile=p;log=logger;checkDriver=check??Npcap.Detect;
    }
    public static bool Conflict(){
        foreach(string name in new[]{"DrMain","DrClient","drcom4scut"}){
            var ps=Process.GetProcessesByName(name);
            foreach(var p in ps)p.Dispose();
            if(ps.Length!=0)return true;
        }
        return false;
    }
    public void Start(Settings s,bool manual){
        if(Active)throw new InvalidOperationException();
        if(String.IsNullOrEmpty(s.Network))throw new InvalidDataException("请先连接有线校园网。");
        Engine.Config(s.User,s.Card,s.WaitSeconds,s.FixedServer);
        wait=s.WaitSeconds;useFixedServer=s.FixedServer;recovering=false;previousEap=null;
        Engine.CheckPassword(s.Secret);
        gate.Reset(s.Card,s.Network,manual);
        user=s.User;password=s.Secret;card=s.Card;network=s.Network;
        Active=true;Alert=false;Online=false;
        Phase=AuthPhase.Starting;
        Status="等待网络";Note="网线和网关就绪后，将使用固定网卡连接。";
        log(manual?"请求连接":"已启动，等待保存的有线网络");
    }
    void Release(){
        extensionReported=false;lastUdpIssue=null;
        if(core!=null){core.Dispose();core=null;}
        Online=false;Clock.Reset();attempt.Reset();silence.Reset();
    }
    public void Stop(string message,bool error,AuthPhase cause=AuthPhase.Failed){
        Release();Active=false;user=null;password=null;
        Phase=error?cause:AuthPhase.Idle;
        Status=error?"连接已暂停":"未连接";Note=message;Alert=error;log(message);
    }
    public void Tick(Nic n){
        if(!Active)return;
        Gate act=gate.Next(n,core!=null);
        if(act==Gate.Changed){Stop("网关或硬件已变化，确认网络后请手动连接。",true,AuthPhase.Changed);return;}
        if(act==Gate.Hold)return;
        if(act==Gate.Pause){
            if(Online)log("认证中断 · 有线链路或网关不可用");
            Release();Phase=AuthPhase.Starting;Status="等待网络";Note="原有线网络连续就绪 5 次后再连接。";
            return;
        }
        if(act==Gate.Start){
            var state=checkDriver();
            if(!state.CanLaunch()){
                Stop("连接因 Npcap 暂停，恢复后请手动连接。",true,AuthPhase.Driver);
                return;
            }
#if CHECKS
            if(Mock!=null)core=Mock();
            else
#endif
            {
            if(Conflict()){Stop("请先退出 Dr.COM 或其他认证核心，再连接。",true,AuthPhase.Conflict);return;}
            string path=Package.Locate(profile.Home);
            if(path==null){Stop("缺少正确的核心 ZIP，请点击“管理核心”。",true,AuthPhase.Package);return;}
            core=new Engine(profile.Home,Package.Read(path));
            }
            core.Launch(user,password,card,false,wait,useFixedServer);
            attempt.Restart();silence.Reset();
            Status="正在认证";Note="等待校园网确认身份并建立会话。";
            log("启动认证 · EAP 等待基准 "+wait+" 秒");
            log(useFixedServer?"TUN 兼容 · 固定认证地址 "+Engine.VerifiedServer:"认证地址 · 校园 DNS 解析");
            recovering=false;previousEap=null;
            return;
        }
        if(core.Exited){Stop("认证核心已退出，请核对账号、网卡和 Npcap 权限。",true,AuthPhase.Exited);return;}
        bool? ok=core.Online();
        if(ok.HasValue && core.Eap.HasValue && core.Eap!=previousEap){
            if(!Online && recovering)log(core.Eap.Value?"EAP 认证恢复":"EAP 认证已中断");
            previousEap=core.Eap;
        }
        if(ok==false)extensionReported=false;
        if(ok==true||core.Eap==false)lastUdpIssue=null;
        if(ok==true){
            if(!Online){
                log(recovering?"完整认证成功 · 中断约 "+Math.Round(attempt.Elapsed.TotalSeconds)+" 秒":"完整认证成功");
                Clock.Restart();recovering=false;
            }
            Online=true;silence.Reset();attempt.Reset();
            Phase=AuthPhase.Online;
            if(core.IdleExtended&&!extensionReported)
                log("EAP 等待到期 · UDP 心跳正常，保持当前会话");
            extensionReported=core.IdleExtended;
            Status="已在线";Note=core.IdleExtended?"近期 UDP 心跳正常，保持当前认证会话。":"校园网认证成功，正在维持心跳。";return;
        }
        if(Online && !ok.HasValue){
            if(!silence.IsRunning)silence.Restart();
            if(silence.Elapsed.TotalSeconds<5)return;
        }
        if(Online){
            string detail=core.Eap==true?"EAP 仍在线，完整会话离线":core.Eap==false?"EAP 已离线":"EAP 状态未知";
            log(ok.HasValue?"认证中断 · "+detail+" · 已在线 "+Math.Round(Clock.Elapsed.TotalSeconds)+" 秒":"状态更新超时，暂时无法确认在线");
            recovering=true;
            Online=false;Clock.Reset();attempt.Restart();
        }
        Phase=Classify(ok,core.Eap,core.UdpIssue,recovering,attempt.Elapsed.TotalSeconds);
        if(!ok.HasValue&&attempt.Elapsed.TotalSeconds<10){
            Status="等待确认";Note="等待认证核心刷新状态。";return;
        }
        if(ok==false && core.Eap==true){
            if(!String.IsNullOrEmpty(core.UdpIssue)&&core.UdpIssue!=lastUdpIssue){
                log("UDP 恢复中 · "+core.UdpIssue);
                lastUdpIssue=core.UdpIssue;
            }
            Status="等待 UDP";
            Note=(core.UdpIssue??"EAP 已通过，等待 UDP 认证")+"。";
            if(!useFixedServer&&core.UdpIssue=="校园网认证域名解析失败"){
                Note+="若已开 TUN，可断开后勾选 TUN 兼容。";
                return;
            }
            if(attempt.Elapsed.TotalSeconds>=120)Note+="持续失败时可手动断开再连接。";
            return;
        }
        Status=ok.HasValue?"等待重连":"等待确认";
        Note=attempt.Elapsed.TotalSeconds>45?"还未确认在线，请检查账号后缀、密码及网卡权限。":"由认证核心处理重试，不重复启动。";
    }
    // Keep normal initial handshakes separate from a loss of an established session.
    internal static AuthPhase Classify(bool? ok,bool? eap,string issue,bool lost,double seconds){
        if(ok==true)return AuthPhase.Online;
        if(!ok.HasValue)return lost||seconds>=10?AuthPhase.Unknown:AuthPhase.Starting;
        if(eap==true){
            bool error=!String.IsNullOrEmpty(issue)&&issue!="等待新的 UDP 心跳确认";
            return lost||error||seconds>=20?AuthPhase.Udp:AuthPhase.Starting;
        }
        if(!lost&&seconds<45)return AuthPhase.Starting;
        return eap==false?(lost?AuthPhase.EapLost:AuthPhase.EapWait):AuthPhase.Unknown;
    }
    public bool Disconnect(Nic current){
        var e=core;
        bool send=e!=null && current!=null && current.Id==card && current.Binding==network;
        bool sent=false;
        try{if(send)sent=e.Logoff();}
        finally{Stop(!send?"已停止连接。":sent?"已停止并发送下线请求。":"已停止本地核心，未确认下线请求。",false);}
        return sent;
    }
    public void Dispose(){Release();Active=false;user=null;password=null;}
}
}
