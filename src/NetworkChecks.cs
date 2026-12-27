#if CHECKS
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace Wired {
internal static partial class Checks {
    // Documentation ranges and a locally administered dummy MAC. Never start a
    // privileged process, write the clipboard, contact the campus or change an adapter.
    static WiredNetwork Example(){
        return new WiredNetwork{Id=Id,Index=45,Name="以太网",Description="USB Gigabit Ethernet（示例网卡）",
            Mac="02-00-00-00-00-11",Up=true,Known=true,Dhcp=true,AutoDns=true,
            Ip="",Mask="",Gateway="",Dns1="",Dns2=""};
    }
    static void NetworkChecks(Profile store,string[] args){
        var n=Example();
        Test(Campus.Portal=="https://net.scut.edu.cn/CampusNetWork/index?id=scut","exact SCUT service portal");
        Test(new[]{"02:00:00:00:00:11","02-00-00-00-00-11","0200.0000.0011","020000000011"}.All(x=>Campus.Mac(x)==n.Mac),"MAC formats agree without an IP");
        Test(new[]{"","00:00:00:00:00:00","ff:ff:ff:ff:ff:ff","01-00-00-00-00-00","02-00:00:00:00:11"}.All(x=>Campus.Mac(x)==""),"invalid, multicast or malformed MAC rejected");
        string table="姓名\t模拟学生\t账号\tEXAMPLE\n端口编号\t\tIP地址\t192.0.2.16\nMAC地址\t02:00:00:00:00:11\t网关\t192.0.2.1\n掩码\t255.255.255.0\t主DNS\t198.51.100.53\n备DNS\t203.0.113.53\t进校年份\t2000";
        var fields=Campus.ParseTable(table);
        Test(fields!=null&&fields.SequenceEqual(new[]{n.Mac,"192.0.2.16","255.255.255.0","192.0.2.1","198.51.100.53","203.0.113.53"}),"six labeled portal cells, no identity data");
        Test(Campus.ParseTable(table+"\n主DNS 192.0.2.1")==null&&Campus.ParseTable("姓名 张三")==null,"ambiguous or unrelated clipboard text rejected");
        Test(Campus.ParseTable(table.Split(new[]{"备DNS"},StringSplitOptions.None)[0])[5]=="","optional second DNS");
        Test(Campus.ParseTable(table.Replace("203.0.113.53",""))[5]=="","empty alternate cell before entry year");
        Test(NetworkGuide.CheckInput(n,fields)=="","registered MAC and valid assigned settings");
        var wrong=(string[])fields.Clone();wrong[0]="02:00:00:00:00:12";
        Test(NetworkGuide.CheckInput(n,wrong)!="","different registration blocks automatic changes");
        Test(new[]{"10.0.01.1","127.0.0.1","10.1","0x0a000001","169.254.2.4","255.255.255.255","::1","1.1.1.1&x","1.1.1.256"}.All(x=>!Campus.Address(x)),"only ordinary dotted decimal unicast IPv4 accepted");
        Test(Campus.Prefix("255.255.248.0")==21&&Campus.Prefix("255.255.254.0")==23&&Campus.Prefix("255.0.255.0")==-1,"contiguous mask converted to prefix length");
        Test(Campus.Check("192.0.2.16","255.255.255.0","192.0.3.1","198.51.100.53","")!="","off-subnet gateway rejected");
        Test(new[]{"192.0.2.0","192.0.2.255","192.0.2.1"}.All(x=>Campus.Check(x,fields[2],fields[3],fields[4],"")!=""),"network, broadcast and gateway cannot be assigned as host");
        Test(Campus.Check(fields[1],fields[2],fields[3],fields[4],fields[4])!="","duplicate DNS rejected");
        var target=new IpPlan(fields[1],fields[2],fields[3],fields[4],fields[5]);
        var old=IpPlan.Current(n);
        Test(old.Dhcp&&old.AutoDns&&old.Valid()&&target.Valid(),"backup supports DHCP without lease");
        Test(old.Commands(45).Length==2&&old.Commands(45).All(x=>x.Contains("source=dhcp")),"restore both DHCP modes");
        Test(target.Commands(45).Length==3&&target.Commands(45).All(x=>x.Contains("ipv4")&&x.Contains("name=45")&&!x.Contains(n.Mac)),"commands scoped to selected interface and IPv4");
        Test(new IpPlan("","","",fields[4],"").Commands(45)[1].Contains("source=static"),"DHCP with manual DNS retained");
        Test(new IpPlan(fields[1],fields[2],fields[3],"","").Commands(45)[1].Contains("source=dhcp"),"static IPv4 with automatic DNS retained");
        bool invalid=false;
        try{new IpPlan(fields[1],fields[2],fields[3],"1.1.1.1 & bad","").Commands(45);}catch(InvalidDataException){invalid=true;}
        Test(invalid,"untrusted DNS never becomes an argument");
        var other=Example();other.Index=46;
        Test(!NetworkChange.Unchanged(n,other),"changed adapter index invalidates pending operation");
        other=Example();other.Multiple=true;
        Test(IpPlan.Block(other)!="","multiple IP addresses or gateways require manual mode");
        other=Example();other.Known=false;
        Test(IpPlan.Block(other)!="","unreadable source modes require manual mode");
        other=Example();other.Up=false;
        Test(IpPlan.Block(other)!="","cable must be connected before applying");
        var token=NetworkChange.Request(n,target,false);
        Test(!token.Contains(n.Mac)&&!token.Contains(fields[1]),"no clear network data in a helper argument");
        NetworkChange.SaveFirst(store.Home,n);
        var backup=Directory.GetFiles(store.Home,"ipv4-*.dat").Single();
        Test(!Encoding.UTF8.GetString(File.ReadAllBytes(backup)).Contains(n.Mac)&&NetworkChange.ReadBackup(store.Home,n).Key==old.Key,"private adapter backup roundtrip");
        other=Example();other.Mac=wrong[0];
        invalid=false;
        try{NetworkChange.ReadBackup(store.Home,other);}catch(InvalidDataException){invalid=true;}
        Test(invalid,"backup bound to device MAC");
        other=Example();other.Dhcp=false;other.AutoDns=false;other.Ip=target.Ip;other.Mask=target.Mask;
        other.Gateway=target.Gateway;other.Dns1=target.Primary;other.Dns2=target.Alternate;
        Test(!target.Matches(other),"tentative or duplicate IPv4 not considered confirmed");
        other.Stable=true;
        Test(target.Matches(other)&&!NetworkChange.Unchanged(n,other),"readback matches and stale preview is invalidated");
        other.MoreDns=new[]{"192.0.2.53","192.0.2.54"};
        var four=IpPlan.Current(other);
        Test(IpPlan.Block(other)==""&&!target.Matches(other)&&IpPlan.Parse(four.Key).Matches(other),"all manual DNS entries round trip in order");
        Test(!four.SchoolSettings&&four.SameAddress(other)&&four.Commands(45).Length==5&&
            four.Commands(45)[4].Contains("address=192.0.2.54 index=4 "),"extra DNS restored only from backup, unchanged address can be skipped");
        Test(new[]{"192.0.2.54&bad",other.Dns1,""}.All(x=>!new IpPlan("","","",other.Dns1,other.Dns2,x).Valid()),"reject invalid or duplicate extra DNS");
        using(var ui=new NetworkGuide(store.Home,Id,false,()=>other)){
            ShowForTest(ui);ui.PreviewIp(fields);
            Test(!ui.CanWrite,"matching campus fields keep additional DNS without a write");
        }
        other.MoreDns=new string[0];
        NetworkChange.SaveFirst(store.Home,other);
        Test(NetworkChange.ReadBackup(store.Home,other).Key==old.Key,"repeated setup preserves original backup");
        var calls=new System.Collections.Generic.List<IpPlan>();
        var outcome=NetworkChange.Transaction(old,target,p=>{calls.Add(p);return p==old;});
        Test(outcome==ChangeResult.Restored&&calls.SequenceEqual(new[]{target,old}),"failed write rolls back exactly once");
        Test(NetworkChange.Transaction(old,target,p=>{throw new IOException();})==ChangeResult.RecoveryNeeded,"failed rollback reports manual recovery");
        Test(NetworkChange.Transaction(old,target,p=>p==target)==ChangeResult.Success,"successful write avoids rollback");
        using(var ui=new NetworkGuide(store.Home,Id,false,()=>n)){
            ShowForTest(ui);
            Snapshot(ui,args,"mac.png");
            ui.PreviewIp(fields);Application.DoEvents();
            Test(ui.CanWrite,"confirmed registration allows preview on an empty interface");
            Snapshot(ui,args,"address.png");
            ui.PreviewIp(wrong);Test(!ui.CanWrite,"MAC mismatch disables Apply in UI");
            ui.PreviewIp(new string[6]);Test(!ui.CanWrite,"empty fields disable Apply in UI");
        }
        using(var ui=new NetworkGuide(store.Home,Id,true,()=>n)){
            ShowForTest(ui);ui.PreviewIp(fields);Test(!ui.CanWrite,"active login stays read-only");
        }
        using(var ui=new NetworkGuide(store.Home,"",false,()=>null)){
            ShowForTest(ui);ui.PreviewIp(fields);Test(!ui.CanWrite,"disappeared adapter stays read-only");
        }
        NetworkChange.ClearBackups(store.Home);Test(!File.Exists(backup),"explicit cleanup removes the backup");
        var real=Nic.Read().FirstOrDefault();
        if(real!=null){
            var sample=WiredNetwork.Read(real.Id);
            Test(sample!=null&&sample.Id==real.Id&&sample.Mac==Campus.Mac(real.Mac),"read selected Windows adapter without opening the portal");
            Console.WriteLine("Read-only preflight: "+(sample.Known?"modes known":"manual only")+", multiple="+sample.Multiple);
        }
    }
}
}
#endif
