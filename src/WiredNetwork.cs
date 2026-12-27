using System;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Wired {
// Only compare the wired MAC with the campus registration. Never change it.
static class Campus {
    internal const string Portal="https://net.scut.edu.cn/CampusNetWork/index?id=scut";
    internal static readonly string[] Labels={"MAC 地址","IP 地址","掩码","网关","主 DNS","备 DNS"};
    // Process only labeled network cells. Ignore identity fields and their values.
    internal static string[] ParseTable(string text){
        if(String.IsNullOrWhiteSpace(text)||text.Length>16384)return null;
        string[] fields=new string[6];
        var rows=Regex.Matches(text,@"(?im)(?:^|[\s|])(?<key>MAC\s*地址|IP\s*地址|(?:子网)?掩码|(?:默认)?网关|主\s*DNS|备\s*DNS)[ \t\r\n:：|]+(?<val>[^\s|]{1,24})(?=$|[\s|])",
            RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(200));
        foreach(Match row in rows){
            string key=Regex.Replace(row.Groups["key"].Value,@"\s+","").ToUpperInvariant();
            int i=key.StartsWith("MAC")?0:key.StartsWith("IP")?1:key.EndsWith("掩码")?2:
                key.EndsWith("网关")?3:key.StartsWith("主")?4:5;
            if(fields[i]!=null)return null;
            var val=row.Groups["val"].Value;
            if(i==0){val=Mac(val);if(val=="")return null;}
            else if(i==5&&(val=="-"||val=="无"||val=="进校年份"))val="";
            else if(i==2?Prefix(val)<0:!Address(val))return null;
            fields[i]=val;
        }
        if(fields.Take(5).Any(v=>v==null))return null;
        fields[5]=fields[5]??"";
        return fields;
    }
    internal static string Mac(string text){
        string value=(text??"").Trim();
        if(!Regex.IsMatch(value,@"\A(?:[0-9A-Fa-f]{12}|[0-9A-Fa-f]{2}([:-])(?:[0-9A-Fa-f]{2}\1){4}[0-9A-Fa-f]{2}|[0-9A-Fa-f]{4}(?:\.[0-9A-Fa-f]{4}){2})\z"))return "";
        value=value.Replace("-","").Replace(":","").Replace(".","").ToUpperInvariant();
        if(value=="000000000000"||(Convert.ToByte(value.Substring(0,2),16)&1)!=0)return "";
        return String.Join("-",Enumerable.Range(0,6).Select(i=>value.Substring(i*2,2)));
    }
    // IPAddress.TryParse alone accepts abbreviated addresses and hexadecimal/octal parts.
    static bool Number(string text,out uint number){
        number=0;
        if(String.IsNullOrEmpty(text))return false;
        var parts=text.Split('.');
        if(parts.Length!=4)return false;
        foreach(string p in parts){
            byte b;
            if(p.Length<1||p.Length>3||(p.Length>1&&p[0]=='0')||p.Any(c=>c<'0'||c>'9')||
                !Byte.TryParse(p,NumberStyles.None,CultureInfo.InvariantCulture,out b))return false;
            number=(number<<8)|b;
        }
        return true;
    }
    internal static bool Address(string text){
        uint v;
        if(!Number(text,out v))return false;
        uint first=v>>24;
        return first!=0&&first!=127&&first<224&&(v>>16)!=0xa9fe;
    }
    internal static int Prefix(string mask){
        uint number;
        if(!Number(mask,out number))return -1;
        int n=0;
        while((number&0x80000000)!=0){n++;number<<=1;}
        return number==0&&n>=1&&n<=30?n:-1;
    }
    internal static string Check(string ip,string mask,string gateway,string primary,string alternate,bool autoDns=false){
        if(!Address(ip))return "请填写学校分配的 IPv4 地址。";
        if(Prefix(mask)<0)return "请核对子网掩码，使用四段点分格式。特殊网段请手动设置。";
        if(!Address(gateway))return "请填写有效的默认网关。";
        if(ip==gateway)return "IP 地址与网关不能相同。";
        uint address,bits,gw;
        Number(ip,out address);Number(mask,out bits);Number(gateway,out gw);
        if((address&bits)!=(gw&bits))return "IP 与网关不在同一子网，请核对 IP、掩码和网关。";
        if((address&~bits)==0||(address&~bits)==~bits||(gw&~bits)==0||(gw&~bits)==~bits)
            return "IP 或网关是网络地址或广播地址，请核对学校分配的参数。";
        if(autoDns&&primary==""&&alternate=="")return "";
        if(!Address(primary))return "请填写首选 DNS，未提供时请向学校确认。";
        if(alternate!=""&&!Address(alternate))return "备用 DNS 格式有误，未提供时可留空。";
        if(primary==alternate)return "首选与备用 DNS 相同，请核对或留空备用项。";
        return "";
    }
}

// Read the selected adapter by ID, never the first route or a matching display name.
sealed class WiredNetwork {
    internal string Id,Name,Description,Mac,Ip,Mask,Gateway,Dns1,Dns2;
    internal string[] MoreDns=new string[0];
    internal bool Up,Dhcp,Multiple,AutoDns,Known;
    internal int Index;
    internal bool Stable;
    internal string[] Fields {get{return new[]{Mac,Ip,Mask,Gateway,Dns1,Dns2};}}
    static bool V4(IPAddress a){return a.AddressFamily==AddressFamily.InterNetwork&&!a.Equals(IPAddress.Any);}
    internal static WiredNetwork Read(string selected){
        Guid id;
        if(!Guid.TryParse(selected,out id))return null;
        var card=NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n=>
            String.Equals(n.Id,id.ToString("B"),StringComparison.OrdinalIgnoreCase)&&Nic.IsEthernet(n));
        if(card==null)return null;
        var info=card.GetIPProperties();
        var options=info.GetIPv4Properties();
        var ips=info.UnicastAddresses.Where(x=>V4(x.Address)).ToArray();
        var gw=info.GatewayAddresses.Where(x=>V4(x.Address)).ToArray();
        var dns=info.DnsAddresses.Where(V4).Select(x=>x.ToString()).ToArray();
        var first=ips.FirstOrDefault();
        var snapshot=new WiredNetwork{
            Id=card.Id,Name=card.Name,Description=card.Description,
            Mac=Campus.Mac(card.GetPhysicalAddress().ToString()),
            Up=card.OperationalStatus==OperationalStatus.Up,Dhcp=options!=null&&options.IsDhcpEnabled,
            Index=options==null?0:options.Index,
            Stable=first!=null&&first.DuplicateAddressDetectionState==DuplicateAddressDetectionState.Preferred,
            Multiple=ips.Length>1||gw.Length>1,
            Ip=first==null?"":first.Address.ToString(),
            Mask=first==null||first.IPv4Mask==null?"":first.IPv4Mask.ToString(),
            Gateway=gw.Length==0?"":gw[0].Address.ToString(),
            Dns1=dns.Length>0?dns[0]:"",Dns2=dns.Length>1?dns[1]:"",MoreDns=dns.Skip(2).ToArray()
        };
        snapshot.ReadSources();
        return snapshot;
    }
    // Distinguish DNS learned via DHCP from explicitly configured DNS. Do not infer
    // this from the current server list. If the two views disagree, keep manual mode.
    void ReadSources(){
        try{
            using(var key=Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\"+new Guid(Id).ToString("B"))){
                if(key==null||!Object.Equals(key.GetValue("EnableDHCP"),Dhcp?1:0))return;
                string servers=key.GetValue("NameServer","") as string;
                if(servers==null)return;
                var list=servers.Split(new[]{' ',','},StringSplitOptions.RemoveEmptyEntries);
                AutoDns=list.Length==0;
                if(!AutoDns&&!list.SequenceEqual(new[]{Dns1,Dns2}.Where(v=>v!="").Concat(MoreDns)))return;
                if(!Dhcp){
                    if(!Single(key,"IPAddress",Ip)||!Single(key,"SubnetMask",Mask)||
                       !Single(key,"DefaultGateway",Gateway))return;
                }
                Known=true;
            }
        }catch(System.Security.SecurityException){}catch(UnauthorizedAccessException){}catch(System.IO.IOException){}
    }
    static bool Single(RegistryKey key,string name,string match){
        string[] values=key.GetValue(name) as string[];
        return values!=null&&values.Length==1&&values[0]==match;
    }
}
}
