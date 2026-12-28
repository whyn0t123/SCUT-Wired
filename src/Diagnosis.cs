using System;
using System.Collections.Generic;
using System.Linq;

namespace Wired {
enum AuthPhase { Idle, Starting, Online, EapWait, EapLost, Udp, Unknown, Changed, Conflict, Driver, Package, Exited, Failed }

// Snapshots contain only fixed descriptions and counters. Never retain device identifiers,
// account fields, core output, clipboard contents or resolved addresses in a report.
sealed class Diagnosis {
    internal DateTime At;
    internal string Code,Title,Reason,Advice;
    internal int Level;
    internal string[] Rows;
    internal static readonly string[] Labels={"有线链路","IPv4 配置","驱动与核心","认证会话","网卡统计","网关往返","认证域名"};
    internal string Text(){
        var lines=new List<string>{At.ToString("yyyy-MM-dd HH:mm:ss")+"   "+Title,Reason,Advice};
        for(int i=0;i<Rows.Length;i++)lines.Add(Labels[i]+"   "+Rows[i]);
        return String.Join(Environment.NewLine,lines);
    }
    Diagnosis Set(int level,string code,string title,string reason,string advice){
        Level=level;Code=code;Title=title;Reason=reason;Advice=advice;return this;
    }
    static string PhaseText(AuthPhase phase){
        switch(phase){
            case AuthPhase.Starting:return "等待网络或认证握手";
            case AuthPhase.Online:return "核心报告 EAP 和 UDP 已就绪";
            case AuthPhase.EapWait:return "EAP 尚未通过";
            case AuthPhase.EapLost:return "EAP 从在线变为离线";
            case AuthPhase.Udp:return "EAP 已通过，UDP 会话未就绪";
            case AuthPhase.Unknown:return "无法确认核心状态";
            case AuthPhase.Changed:return "网络绑定变化，认证已暂停";
            case AuthPhase.Exited:return "认证核心意外退出";
            case AuthPhase.Conflict:return "发现其他认证程序";
            case AuthPhase.Driver:case AuthPhase.Package:case AuthPhase.Failed:return "上次连接已暂停";
            default:return "未发起连接";
        }
    }
    internal static Diagnosis Analyze(DateTime now,Nic n,IEnumerable<Sample> samples,DriverState driver,
        bool package,bool conflict,AuthPhase phase,string issue,bool fixedServer,LinkProbe probe,bool readFailed=false){
        var range=samples.Where(x=>x.Time<=now&&(now-x.Time).TotalSeconds<=15&&x.Valid).ToArray();
        long errors=range.Sum(x=>x.Err),drops=range.Sum(x=>x.Drop);
        string counts=range.Length==0?"近 15 秒有效采样不足":"近 15 秒 · 错误 "+errors+" · 丢弃 "+drops+" · "+range.Length+" 个有效样本";
        string link=readFailed?"读取失败":n==null?"未找到所选有线网卡":!n.Up?"链路未就绪":
            n.Speed>0?"已连接 · "+n.Speed/1000000+" Mbps":"链路已连接";
        string config="等待有线连接",problem=null;
        if(n!=null&&n.Up){
            if(!n.AddressRead)config="暂时无法读取地址";
            else if(String.IsNullOrEmpty(n.Mac))config=problem="未读取到有效的有线 MAC";
            else if(String.IsNullOrEmpty(n.Ip))config=problem=n.LinkLocal?"仅有链路本地地址，未取得可用 IPv4":"缺少可用的 IPv4 地址";
            else if(n.Duplicate)config=problem="Windows 报告 IPv4 地址冲突";
            else if(String.IsNullOrEmpty(n.Gateway))config=problem="缺少 IPv4 默认网关";
            else if(n.Multiple)config="存在多个地址或网关，需手动核对";
            else if(!String.IsNullOrEmpty(n.Mask)&&Campus.Prefix(n.Mask)>0&&Campus.Check(n.Ip,n.Mask,n.Gateway,"","",true)!="")
                config=problem="地址、掩码或网关不符合常规同网段配置";
            else config=n.HasDns?"已读取地址、网关和 DNS，未核实学校登记":"已读取地址和网关，未发现 DNS 服务器";
        }
        var d=new Diagnosis{At=now,Rows=new[]{link,config,driver.Title()+" · "+(package?"核心包校验通过":"未找到有效核心包"),
            PhaseText(phase),counts,probe.Summary,probe.DnsText+(fixedServer?" · 固定认证 IP":"")}};
        if(readFailed)return d.Set(1,"read","暂时无法读取网卡","Windows 未返回本次网卡状态，不能据此确认断线。","稍后刷新网卡，检查系统能否识别以太网设备。");
        if(n==null)return d.Set(2,"absent","未找到所选有线网卡",link+"，可能未选择设备或转接器已拔出。","接好网卡或扩展坞，点「刷新网卡」，重新选择实际使用的以太网。");
        if(!n.Up)return d.Set(2,"link","有线链路未就绪","Windows 报告网卡未连接，暂时无法进行有线认证。","先查网线两端、扩展坞和网口指示灯，再确认网卡已启用。");
        if(!n.AddressRead)return d.Set(1,"read","暂时无法核对地址",config+"，网卡仍显示已连接。","请稍后刷新网卡，暂勿据此修改配置。");
        if(problem!=null)return d.Set(2,"config","请核对有线网络配置",problem+"。","打开「配网向导」，对照营业厅中的登记 MAC、IP、掩码和网关。请勿自行猜测地址。");
        if(phase==AuthPhase.Changed)return d.Set(2,"changed","网卡或网关已变化","本次网络与保存的绑定不一致，客户端已暂停。","先确认身处可信校园网，再检查有线网卡和网关，确认后手动连接。");
        if(!driver.CanLaunch())return d.Set(2,"driver",driver.Title(),"驱动预检未通过，新的认证进程无法正常启动。",driver.Detail());
        if(conflict)return d.Set(2,"conflict","检测到其他认证程序","连接前发现另一个校园网客户端或认证核心。","让其他客户端正常下线并退出，避免同时登录，再手动连接。");
        if(!package&&phase!=AuthPhase.Online)return d.Set(2,"package","缺少可用认证核心","没有找到通过校验的核心压缩包。","完整解压当前版本，保留内层 ZIP，或在「管理核心」中选本版随附的文件。");
        if(phase==AuthPhase.Exited||phase==AuthPhase.Failed)
            return d.Set(2,"exit","认证进程异常停止",phase==AuthPhase.Exited?"客户端检测到核心进程已经退出。":"认证核心启动或运行时出现异常。","先执行「离线自检」，检查核心文件、Npcap 权限和系统防护记录。");
        if(phase==AuthPhase.EapLost)return d.Set(2,"eap-lost","链路认证中断","之前完整在线，随后核心报告 EAP 已离线。","先等待核心重试。反复出现时核对登记 MAC、其他登录设备及网口状态，记录时间联系网管。");
        if(phase==AuthPhase.EapWait)return d.Set(1,"eap-wait","EAP 认证仍未通过","启动至少 45 秒，核心尚未报告 EAP 成功。无法确定是否为密码问题。","核对账号后缀、密码、营业厅登记 MAC 和 Npcap 权限，再检查网口是否已开通。");
        if(phase==AuthPhase.Unknown)return d.Set(1,"status","暂时无法确认认证状态","核心没有提供可确认的在线状态。未据此判定网线断开。","稍候查看是否恢复。若一直无状态，断开后执行离线自检并导出记录。");
        if(phase==AuthPhase.Udp){
            if(issue=="校园网认证域名解析失败")
                return d.Set(2,"dns","认证域名解析失败","EAP 已通过，核心报告认证域名未能解析。",
                    fixedServer?"已选固定地址，请核对本次连接状态和核心版本。":"核对校园 DNS。使用代理时可在对局外断开，勾选「TUN 兼容」后对照。");
            if(issue=="UDP 端口绑定或连接失败")
                return d.Set(2,"bind","UDP 端口或连接异常","EAP 已通过，核心报告 UDP 绑定或连接失败。","查看是否有重复客户端，核对网卡地址与系统防护记录，勿直接关闭防护。");
            bool io=issue=="UDP 发送失败"||issue=="UDP 接收失败";
            bool waiting=String.IsNullOrEmpty(issue)||issue=="等待新的 UDP 心跳确认";
            string reason=waiting?"EAP 已通过，正在等待新的 UDP 确认。":
                io?"核心报告 UDP 收发失败。":"核心未收到有效的 UDP 回复。";
            if(!waiting&&Engine.KnownIssue(issue))reason="EAP 已通过，"+issue+"。";
            if(!fixedServer&&probe.Enabled&&probe.DnsState==DnsObservation.Synthetic)
                return d.Set(1,"udp-proxy","UDP 异常，解析结果疑似代理地址",reason+"系统解析同时命中常见虚拟地址段。",
                    "两者同时出现，尚不能确定因果。可在对局外断开后勾选「TUN 兼容」再对照。");
            if(probe.Enabled&&probe.Irregular)
                return d.Set(1,"udp-gateway","UDP 与网关采样同时异常",reason+probe.Summary+"。",
                    "先核对网线和网卡计数，再对照同网段设备。网关可能限制 ICMP 回复，需结合其他证据。");
            return d.Set(waiting?1:2,io?"io":waiting?"waiting":"udp",io?"UDP 收发异常":waiting?"等待 UDP 会话确认":"UDP 握手或心跳异常",
                reason,"先等核心自行重试。持续发生时对照网关采样，检查代理分流和校园网服务，无需反复登录。");
        }
        if(errors>0||drops>0)return d.Set(1,"counter","网卡错误或丢弃计数增加",counts+"。这并非游戏丢包率。",
            "观察计数是否持续增长。错误增加时检查网线和转接器，丢弃增加时对照系统负载与其他应用。");
        if(probe.Enabled&&probe.Irregular)return d.Set(1,"gateway","近期网关回应不稳定",probe.Summary+"。ICMP 可能被限速，无法直接推断游戏丢包。","先对照网卡错误计数与游戏内延迟，持续异常再换线或联系网管。");
        if(!n.HasDns)return d.Set(1,"no-dns","所选网卡未发现 DNS","系统可能走其他网卡或代理解析。","打开「配网向导」，核对学校分配的主 DNS 和备 DNS。");
        if(probe.Enabled&&probe.DnsState==DnsObservation.Synthetic&&!fixedServer)
            return d.Set(1,"synthetic","认证域名疑似被代理接管","系统解析命中常见虚拟地址段，不能仅凭此项判断断线。","检查代理的 DNS 和分流。若 UDP 也异常，可在对局外对照「TUN 兼容」。");
        if(probe.Enabled&&(probe.DnsState==DnsObservation.Failed||probe.DnsState==DnsObservation.Expired)&&!fixedServer)
            return d.Set(1,"system-dns","系统解析未得到有效结果",probe.DnsText+"。单次结果无法证明认证中断。","查看后续采样，并核对 DNS 配置和代理。");
        if(phase==AuthPhase.Starting)return d.Set(0,"starting","正在等待认证","尚在等待网络或正常握手，当前没有明确的故障证据。","请稍候，客户端会继续自动诊断。");
        if(phase==AuthPhase.Online)return d.Set(0,"online","认证正常，未定位到卡顿原因","核心报告在线。网卡吞吐下降本身不能证明断网。","卡顿时点「标记卡顿」。对照游戏内延迟、丢包与帧率，检查代理和其他应用是否同时受影响。");
        return d.Set(0,"idle","尚未连接校园网","当前没有进行认证，无法判断 EAP 或 UDP 是否正常。","先选择网卡并连接。首次使用请先在「配网向导」中核对学校分配的参数。");
    }
}

sealed class Incident {
    internal readonly Diagnosis Finding;
    internal readonly bool Mark;
    internal readonly DateTime Time;
    internal Incident(Diagnosis d,bool mark,DateTime time){Finding=d;Mark=mark;Time=time;}
    public override string ToString(){return Time.ToString("HH:mm:ss")+(Mark?"  标记 · ":"  自动 · ")+Finding.Title;}
}

// Retain the onset even after recovery. Never use these UI observations to control a session.
sealed class DiagnosticLog {
    internal readonly List<Incident> Items=new List<Incident>();
    internal Diagnosis Current;
    Diagnosis lastFault,lastHint;
    string active="";
    DateTime? clearSince;
    internal string Update(Diagnosis d){
        Current=d;
        if(d.Level==0){
            if(active=="")return null;
            if(!clearSince.HasValue)clearSince=d.At;
            if((d.At-clearSince.Value).TotalSeconds<3)return null;
            active="";clearSince=null;
            return d.Code=="online"?"自动诊断 · 当前认证正常，先前异常已消失":null;
        }
        if(d.Level==2)lastFault=d;else lastHint=d;
        clearSince=null;
        if(d.Code==active)return null;
        active=d.Code;
        if(Items.Any(x=>!x.Mark&&x.Finding.Code==d.Code&&(d.At-x.Finding.At).TotalSeconds>=0&&
             (d.At-x.Finding.At).TotalSeconds<15))return null;
        Add(d,false,d.At);
        return "自动诊断 · "+d.Title+" · "+d.Reason;
    }
    internal Diagnosis Mark(DateTime now){
        // Prefer a recent observed failure to a weak symptom that outlasted it.
        var chosen=new[]{lastFault,lastHint,Current}.FirstOrDefault(x=>x!=null&&x.At<=now&&(now-x.At).TotalSeconds<=30);
        if(chosen!=null)Add(chosen,true,now);
        return chosen;
    }
    void Add(Diagnosis d,bool mark,DateTime time){
        Items.Insert(0,new Incident(d,mark,time));
        if(Items.Count>20)Items.RemoveAt(20);
    }
}
}
