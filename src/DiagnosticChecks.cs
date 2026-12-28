#if CHECKS
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Windows.Forms;

namespace Wired {
internal static partial class Checks {
    static Nic DemoNic(){
        return new Nic{Id=Id,Up=true,Speed=1000000000,Stats=true,Binding="mock-binding",Mac="02:00:00:00:00:11",
            IfIndex=43,Ip="192.0.2.16",Mask="255.255.255.0",Gateway="192.0.2.1",HasDns=true,AddressRead=true};
    }
    static void DiagnosticChecks(string[] args){
        var time=new DateTime(2026,12,28,15,26,18);
        var samples=new List<Sample>();
        var card=DemoNic();
        for(int i=0;i<15;i++)samples.Add(new Sample(time.AddSeconds(-i),card,card,1));
        int echoes=0,requests=0;
        var probe=new LinkProbe(n=>{Interlocked.Increment(ref echoes);return 4;},
            ()=>{Interlocked.Increment(ref requests);return DnsObservation.Resolved;});
        Func<AuthPhase,string,Diagnosis> classify=(a,b)=>Diagnosis.Analyze(time,card,samples,DriverState.Running,true,false,a,b,false,probe);
        Func<Diagnosis> state=()=>classify(AuthPhase.Online,null);
        Test(state().Code=="online"&&state().Level==0,"idle network traffic alone is not an outage");
        Test(classify(AuthPhase.Idle,null).Code=="idle"&&classify(AuthPhase.Starting,null).Level==0,"manual idle and ordinary handshake do not create incidents");
        Test(Session.Classify(false,false,null,false,44)==AuthPhase.Starting&&Session.Classify(false,false,null,false,45)==AuthPhase.EapWait,"avoid premature EAP timeout");
        Test(Session.Classify(false,true,"等待新的 UDP 心跳确认",false,3)==AuthPhase.Starting&&
            Session.Classify(false,true,null,true,1)==AuthPhase.Udp,"initial UDP negotiation distinguished from a lost session");
        Test(Session.Classify(null,null,null,false,3)==AuthPhase.Starting&&Session.Classify(null,null,null,false,10)==AuthPhase.Unknown,"stale status never proves a bad password");
        Test(classify(AuthPhase.EapLost,null).Code=="eap-lost"&&classify(AuthPhase.EapWait,null).Code=="eap-wait","initial and interrupted EAP have different advice");
        Test(classify(AuthPhase.Udp,"校园网认证域名解析失败").Code=="dns","authentication DNS error");
        Test(classify(AuthPhase.Udp,"UDP 端口绑定或连接失败").Code=="bind","port conflict guidance");
        Test(classify(AuthPhase.Udp,"UDP 接收失败").Code=="io","transport failure distinguished from handshake loss");
        var heart=classify(AuthPhase.Udp,"UDP 保活请求未收到有效回复");
        Test(heart.Code=="udp"&&heart.Reason.Contains("保活"),"heartbeat evidence shown");
        Test(!classify(AuthPhase.Udp,"do not echo").Text().Contains("do not echo"),"unknown server text cannot reach diagnosis");
        Test(!new[]{card.Ip,card.Gateway,card.Id,card.Mac,card.Binding}.Any(x=>heart.Text().Contains(x)),"private adapter values excluded from copies");
        Test(classify(AuthPhase.Changed,null).Code=="changed"&&classify(AuthPhase.Exited,null).Code=="exit","changed network and crashed process separated");
        Func<DriverState,bool,bool,Diagnosis> check=(driver,ok,other)=>Diagnosis.Analyze(time,card,samples,driver,ok,other,AuthPhase.Idle,null,false,probe);
        Test(check(DriverState.Missing,true,false).Code=="driver"&&check(DriverState.Unconfirmed,true,false).Level==0,"insufficient query permission is not a missing driver");
        Test(check(DriverState.Running,false,false).Code=="package"&&check(DriverState.Running,true,true).Code=="conflict","missing package and competing client separated");
        card=null;
        Test(state().Code=="absent"&&Diagnosis.Analyze(time,null,samples,DriverState.Running,true,false,AuthPhase.Idle,null,false,probe,true).Code=="read","enumeration failure separated from missing card");
        card=DemoNic();card.Up=false;
        Test(classify(AuthPhase.Udp,null).Code=="link","physical fault takes priority over downstream symptom");
        card=DemoNic();card.Ip=null;card.LinkLocal=true;
        Test(state().Code=="config"&&state().Reason.Contains("链路本地"),"APIPA not treated as assigned IPv4");
        card=DemoNic();card.Gateway=null;
        Test(state().Code=="config"&&!LinkProbe.Eligible(card),"missing gateway not probed");
        card=DemoNic();card.Duplicate=true;
        Test(state().Reason.Contains("冲突")&&!LinkProbe.Eligible(card),"duplicate IPv4 recognized");
        card=DemoNic();card.Gateway="192.0.3.1";
        Test(state().Code=="config"&&!LinkProbe.Eligible(card),"unusual subnet never pinged");
        card=DemoNic();card.Multiple=true;
        Test(!LinkProbe.Eligible(card),"ambiguous route skipped");
        card=DemoNic();card.HasDns=false;
        Test(state().Code=="no-dns","empty DNS server list");
        card=DemoNic();samples[0].Drop=7;
        Test(state().Code=="counter"&&state().Reason.Contains("丢弃 7"),"adapter discards not equated to game loss rate");
        time=time.AddSeconds(16);
        Test(state().Level==0,"old and invalid counters expire");
        time=time.AddSeconds(-16);samples[0].Drop=0;
        probe.Tick(card,0);probe.Finish();
        Test(echoes==0&&requests==0,"default mode performs no diagnostic network I/O");
        probe.Enable(true);probe.Tick(card,0);probe.Finish();probe.Tick(card,1000);
        Test(echoes==1&&requests==1&&probe.Received==1&&probe.DnsState==DnsObservation.Resolved,"async results collected without duplicate calls");
        probe.Tick(card,3000);probe.Finish();probe.Tick(card,4000);
        Test(echoes==2&&requests==1,"separate DNS and echo cadences");
        probe.Tick(card,6000);probe.Finish();card=DemoNic();card.Id="second";
        probe.Tick(card,7000);
        Test(probe.Received==0&&probe.DnsState==DnsObservation.Pending,"discard old adapter results, including completed workers");
        probe.Finish();probe.Tick(card,8000);
        probe.Add(-1);probe.Add(-1);
        Test(state().Code=="gateway","repeated missing gateway replies after valid responses");
        for(int i=0;i<5;i++)probe.Add(-1);
        Test(!probe.Irregular&&state().Level==0&&probe.Summary.Contains("ICMP"),"no ICMP baseline does not prove a disconnect");
        probe.Add(105);probe.Add(115);
        Test(probe.Irregular&&probe.Summary.Contains("115"),"gateway delay clue only");
        Test(classify(AuthPhase.Udp,"UDP 回复超时").Code=="udp-gateway","correlate two symptoms instead of guessing a cause");
        probe.Add(-2);
        Test(!probe.Irregular&&probe.Unrouted,"wrong interface drops stale evidence");
        Test(LinkProbe.Classify(new[]{IPAddress.Parse("198.18.1.2")})==DnsObservation.Synthetic&&
            LinkProbe.Classify(new[]{IPAddress.IPv6Loopback})==DnsObservation.Failed,"synthetic and missing IPv4 distinguished");
        probe.MockDns(DnsObservation.Synthetic);
        Test(classify(AuthPhase.Udp,"UDP 回复超时").Code=="udp-proxy","suggest a comparison when both UDP and resolver show symptoms");
        Test(state().Code=="synthetic"&&Diagnosis.Analyze(time,card,samples,DriverState.Running,true,false,AuthPhase.Online,null,true,probe).Level==0,"fixed address does not blame resolver for authentication");
        probe.Enable(false);
        Test(probe.Received==0&&probe.DnsState==DnsObservation.Pending&&state().Level==0,"disable clears old probe data");
        var denied=new LinkProbe(n=>{throw new InvalidOperationException();},()=>{throw new InvalidOperationException();});
        denied.Enable(true);denied.Tick(card,0);denied.Finish();denied.Tick(card,1000);
        Test(denied.Unrouted&&denied.DnsState==DnsObservation.Failed,"unavailable diagnostic workers degrade to unknown status");
        var late=new LinkProbe(n=>1,()=>DnsObservation.Resolved);
        late.Enable(true);late.Tick(card,0);late.Finish();late.Tick(card,9000);late.Finish();
        Test(late.DnsState==DnsObservation.Expired&&late.Received==0,"late completions never masquerade as live samples");
        late.Enable(false);late.Tick(card,10000);
        Test(late.DnsState==DnsObservation.Pending&&!late.Enabled,"no stale sample after switch off");
        var log=new DiagnosticLog();
        Test(log.Update(heart)!=null&&log.Update(heart)==null&&log.Items.Count==1,"deduplicate ongoing incidents");
        time=time.AddSeconds(2);log.Update(state());
        time=time.AddSeconds(4);
        Test(log.Update(state())!=null&&log.Mark(time)==heart,"retain recent incident through recovery");
        var recovered=state();
        time=time.AddSeconds(31);log.Update(state());
        Test(log.Mark(time).Code=="online","expired issue not used for new marker");
        for(int i=0;i<25;i++)log.Mark(time);
        Test(log.Items.Count==20,"bounded per-device history");
        log=new DiagnosticLog();log.Update(heart);
        var lingering=classify(AuthPhase.Udp,"UDP 保活请求未收到有效回复");
        Test(log.Update(lingering)==null,"do not repeat an ongoing fault every sample");
        time=time.AddSeconds(2);log.Update(state());
        Test(log.Mark(time)==lingering&&log.Items[0].Time==time&&log.Items[1].Finding==heart,
            "mark uses last observed time for long incidents and retains original onset");
        log=new DiagnosticLog();log.Update(heart);
        using(var view=new DiagnosticView(log,probe,probe.Enable,delegate{})){
            ShowForTest(view);
            Snapshot(view,args,"diagnosis.png");
            Test(view.Fits(),"diagnostic panel fits heartbeat evidence and all readings");
            view.SelectSnapshot(1);log.Update(recovered);view.RefreshStatus();
            Test(view.ShownTitle==heart.Title,"history remains stable while live status updates");
            view.SelectSnapshot(0);Test(view.ShownTitle==recovered.Title,"return to live diagnosis");
            var cases=Enum.GetValues(typeof(AuthPhase)).Cast<AuthPhase>().Select(x=>classify(x,null)).
                Concat(Enum.GetValues(typeof(DriverState)).Cast<DriverState>().Select(x=>check(x,true,false))).ToArray();
            foreach(var d in cases){log.Update(d);view.RefreshStatus();if(!view.Fits())throw new Exception("layout: "+d.Code+" "+d.Title);}
            Test(true,"all phase and driver advice fits");
        }
        var empty=new DiagnosticLog();
        Test(empty.Mark(time)==null&&empty.Items.Count==0,"mark before first sample does not invent a cause");
        var real=Nic.Read().FirstOrDefault(LinkProbe.Eligible);
        if(real!=null){
            try{Console.WriteLine("Read-only route check available, selected="+LinkProbe.ViaSelected(real));}
            catch{Console.WriteLine("Read-only route check unavailable");}
        }
    }
}
}
#endif
