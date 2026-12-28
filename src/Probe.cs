using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Wired {
// Optional, per-process monitoring. No login, packet capture, adapter change or external ping.
enum DnsObservation { Pending, Resolved, Synthetic, Failed, Expired }
sealed class LinkProbe {
    const int Miss=-1, Skipped=-2;
    readonly Queue<int> replies=new Queue<int>();
    readonly Func<Nic,int> echo;
    readonly Func<DnsObservation> resolve;
    Task<int> ping;
    Task<DnsObservation> dns;
    long nextPing,nextDns,pingSince,dnsSince,lastTick=-1;
    int generation,pingContext,dnsContext;
    string target;
    internal bool Enabled {get;private set;}
    internal DnsObservation DnsState {get;private set;}
    internal bool Unrouted {get;private set;}
    internal int Received {get{return replies.Count(x=>x>=0);}}
    internal int Missing {get{return replies.Count-Received;}}
    internal int Slow {get{return replies.Count(x=>x>=80);}}
    internal bool Irregular {get{return Received>0&&(Missing>=2||Slow>=2);}}
    internal string Summary {
        get{
            if(!Enabled)return "未开启";
            if(target==null)return "等待单一、已就绪的有线 IPv4 网关";
            if(Unrouted)return "无法确认所选出口或无法探测，已跳过";
            if(replies.Count==0)return "正在采样";
            string s="最近 "+replies.Count+" 次 · 回复 "+Received+" 次";
            return Received==0?s+" · 可能禁用 ICMP":s+" · 峰值 "+replies.Max()+" ms";
        }
    }
    internal string DnsText {
        get{
            if(!Enabled)return "未开启";
            switch(DnsState){
                case DnsObservation.Failed:return "系统未能解析出 IPv4 地址";
                case DnsObservation.Expired:return "系统解析超时，结果未知";
                case DnsObservation.Synthetic:return "命中常见虚拟地址段，可能由代理接管";
                case DnsObservation.Resolved:return "系统解析返回 IPv4，未验证服务器可达性";
                default:return target==null?"等待有线网络就绪":"等待系统解析";
            }
        }
    }
    internal LinkProbe(Func<Nic,int> sender=null,Func<DnsObservation> resolver=null){
        echo=sender??GatewayEcho;resolve=resolver??SchoolDns;
    }
    internal void Enable(bool enabled){
        Enabled=enabled;
        Reset(null);
    }
    void Reset(string key){
        generation++;target=key;
        replies.Clear();nextPing=nextDns=0;Unrouted=false;DnsState=DnsObservation.Pending;
        // Leave pending workers in their slots until completion, even on adapter switches.
    }
    internal static bool Eligible(Nic n){
        return n!=null&&n.Up&&n.Binding!=null&&n.IfIndex>0&&!n.Multiple&&!n.Duplicate&&
            Campus.Check(n.Ip,n.Mask,n.Gateway,"","",true)=="";
    }
    internal static DnsObservation Classify(IPAddress[] ips){
        var ipv4=ips.Where(x=>x.AddressFamily==AddressFamily.InterNetwork).ToArray();
        if(ipv4.Length==0)return DnsObservation.Failed;
        foreach(var ip in ipv4){
            var b=ip.GetAddressBytes();
            if(b[0]==198&&(b[1]==18||b[1]==19))return DnsObservation.Synthetic;
        }
        return DnsObservation.Resolved;
    }
    static DnsObservation SchoolDns(){
        return Classify(Dns.GetHostAddresses("s.scut.edu.cn"));
    }
    [DllImport("iphlpapi.dll")]
    static extern uint GetBestInterfaceEx(byte[] address,out uint index);
    internal static bool ViaSelected(Nic n){
        var endpoint=new IPEndPoint(IPAddress.Parse(n.Gateway),0).Serialize();
        var bytes=new byte[endpoint.Size];
        for(int i=0;i<bytes.Length;i++)bytes[i]=endpoint[i];
        uint index;
        return GetBestInterfaceEx(bytes,out index)==0&&index==n.IfIndex;
    }
    static int GatewayEcho(Nic n){
        if(!ViaSelected(n))return Skipped;
        using(var client=new Ping()){
            var result=client.Send(IPAddress.Parse(n.Gateway),1000);
            return result!=null&&result.Status==IPStatus.Success?(int)result.RoundtripTime:Miss;
        }
    }
    internal void Tick(Nic n,long ms){
        if(!Enabled)return;
        string key=Eligible(n)?n.Id+"|"+n.Binding+"|"+n.IfIndex+"|"+n.Ip+"|"+n.Gateway:null;
        if(key!=target||(lastTick>=0&&ms-lastTick>10000))Reset(key);
        lastTick=ms;
        if(key==null)return;
        if(ping!=null&&ping.IsCompleted){
            if(generation==pingContext&&ms-pingSince<=6000)Add(ping.Result);
            ping=null;
        }
        if(dns!=null){
            bool done=dns.IsCompleted;
            if(generation==dnsContext){
                if(ms-dnsSince>8000)DnsState=DnsObservation.Expired;
                else if(done)DnsState=dns.Result;
            }
            if(done)dns=null;
        }
        if(ping==null&&ms>=nextPing){
            pingSince=ms;nextPing=ms+3000;pingContext=generation;
            ping=Task.Run(()=>{try{return echo(n);}catch{return Skipped;}});
        }
        if(dns==null&&ms>=nextDns){
            dnsSince=ms;nextDns=ms+30000;dnsContext=generation;
            dns=Task.Run(()=>{try{return resolve();}catch{return DnsObservation.Failed;}});
        }
    }
    internal void Add(int value){
        Unrouted=value==Skipped;
        if(Unrouted){replies.Clear();return;}
        replies.Enqueue(value);
        while(replies.Count>5)replies.Dequeue();
    }
#if CHECKS
    internal void MockDns(DnsObservation state){DnsState=state;}
    internal void Finish(){Task.WaitAll(new Task[]{ping,dns}.Where(t=>t!=null).ToArray(),3000);}
#endif
}
}
