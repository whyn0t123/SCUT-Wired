using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Wired {
// The only supported writable profile is one ordinary wired IPv4 connection.
sealed class IpPlan {
    internal readonly string Ip,Mask,Gateway,Primary,Alternate;
    readonly string[] moreDns;
    internal bool Dhcp {get{return Ip=="";}}
    internal bool AutoDns {get{return Primary=="";}}
    internal string Key {get{return String.Join("|",Ip,Mask,Gateway,Primary,Alternate,String.Join(",",moreDns));}}
    internal IpPlan(string ip,string mask,string gateway,string primary,string alternate,params string[] extra){
        Ip=ip;Mask=mask;Gateway=gateway;Primary=primary;Alternate=alternate;
        moreDns=extra.ToArray();
    }
    internal static IpPlan Current(WiredNetwork n){
        return new IpPlan(n.Dhcp?"":n.Ip,n.Dhcp?"":n.Mask,n.Dhcp?"":n.Gateway,
            n.AutoDns?"":n.Dns1,n.AutoDns?"":n.Dns2,n.AutoDns?new string[0]:n.MoreDns);
    }
    internal bool SchoolSettings {get{return !Dhcp&&!AutoDns&&moreDns.Length==0;}}
    internal bool Valid(){
        if(new[]{Ip,Mask,Gateway,Primary,Alternate}.Any(x=>x==null))return false;
        if(moreDns.Length>0&&(moreDns.Length>10||AutoDns||Alternate==""||!moreDns.All(Campus.Address)||
            new[]{Primary,Alternate}.Concat(moreDns).Distinct().Count()!=2+moreDns.Length))return false;
        if(!Dhcp)return Campus.Check(Ip,Mask,Gateway,Primary,Alternate,AutoDns)=="";
        return Mask==""&&Gateway==""&&(AutoDns?Alternate=="":Campus.Address(Primary)&&
            (Alternate==""||Campus.Address(Alternate)&&Alternate!=Primary));
    }
    internal static IpPlan Parse(string key){
        var parts=key.Split('|');
        if(parts.Length!=6)throw new InvalidDataException();
        var plan=new IpPlan(parts[0],parts[1],parts[2],parts[3],parts[4],parts[5]==""?new string[0]:parts[5].Split(','));
        if(!plan.Valid())throw new InvalidDataException();
        return plan;
    }
    internal string Summary(){
        return (Dhcp?"IP 自动获取 (DHCP)":"IP "+Ip+"   掩码 "+Mask+"\n网关 "+Gateway)+"\n"+
            (AutoDns?"DNS 自动获取":"DNS "+String.Join("  /  ",new[]{Primary,Alternate}.Where(v=>v!="").Concat(moreDns)));
    }
    internal static string Block(WiredNetwork n){
        if(n==null||n.Index<=0||Campus.Mac(n.Mac)=="")return "请重新选择实际接网线的以太网卡。";
        if(!n.Up)return "请先接好网线。";
        if(n.Multiple)return "有多个 IPv4 地址或网关，请手动设置。";
        if(!n.Known||(!n.AutoDns&&String.IsNullOrEmpty(n.Dns1))||(!n.Dhcp&&String.IsNullOrEmpty(n.Ip))||
           !Current(n).Valid())return "无法完整备份当前配置，请使用手动设置。";
        return "";
    }
    internal bool Matches(WiredNetwork n){
        return n!=null&&n.Known&&!n.Multiple&&n.Dhcp==Dhcp&&n.AutoDns==AutoDns&&
            (Dhcp||n.Stable)&&Current(n).Key==Key;
    }
    internal bool SameAddress(WiredNetwork n){
        return n!=null&&n.Dhcp==Dhcp&&(Dhcp||n.Stable&&Ip==n.Ip&&Mask==n.Mask&&Gateway==n.Gateway);
    }
    // Arguments are strictly validated decimal octets and an interface index.
    // Never concatenate interface aliases, pasted strings or paths into a shell command.
    internal string[] Commands(int index){
        if(!Valid()||index<=0)throw new InvalidDataException();
        string nic=" name="+index.ToString(CultureInfo.InvariantCulture);
        var steps=new List<string>();
        steps.Add("interface ipv4 set address"+nic+(Dhcp?" source=dhcp":
            " source=static address="+Ip+" mask="+Mask+" gateway="+Gateway)+" store=persistent");
        steps.Add("interface ipv4 set dnsservers"+nic+(AutoDns?" source=dhcp":
            " source=static address="+Primary+" validate=no"));
        if(Alternate!="")steps.Add("interface ipv4 add dnsservers"+nic+" address="+Alternate+" index=2 validate=no");
        for(int i=0;i<moreDns.Length;i++)
            steps.Add("interface ipv4 add dnsservers"+nic+" address="+moreDns[i]+" index="+(i+3).ToString(CultureInfo.InvariantCulture)+" validate=no");
        return steps.ToArray();
    }
}

enum ChangeResult { Success=0, Cancelled=10, Stale, Restored, RecoveryNeeded, Denied, Unavailable }

static class NetworkChange {
    internal const string Switch="--wired-ipv4";
    static readonly byte[] BackupPurpose=Encoding.UTF8.GetBytes("SCUT-Wired.IPv4.backup.1");
    static readonly byte[] RequestPurpose=Encoding.UTF8.GetBytes("SCUT-Wired.IPv4.request.1");
    static byte[] Lock(string value,byte[] purpose){
        return ProtectedData.Protect(Encoding.UTF8.GetBytes(value),purpose,DataProtectionScope.CurrentUser);
    }
    static string Unlock(byte[] bytes,byte[] purpose){
        if(bytes.Length>8192)throw new InvalidDataException();
        return Encoding.UTF8.GetString(ProtectedData.Unprotect(bytes,purpose,DataProtectionScope.CurrentUser));
    }
    static string Identity(WiredNetwork n){return new Guid(n.Id).ToString("N")+";"+n.Mac+";";}
    static string BackupPath(string home,WiredNetwork n){
        return Path.Combine(home,"ipv4-"+new Guid(n.Id).ToString("N")+".dat");
    }
    internal static bool HasBackup(string home,WiredNetwork n){
        return n!=null&&File.Exists(BackupPath(home,n));
    }
    internal static IpPlan ReadBackup(string home,WiredNetwork n){
        var path=BackupPath(home,n);
        if(new FileInfo(path).Length>8192)throw new InvalidDataException();
        var data=Unlock(File.ReadAllBytes(path),BackupPurpose);
        string prefix=Identity(n);
        if(!data.StartsWith(prefix,StringComparison.Ordinal))throw new InvalidDataException();
        return IpPlan.Parse(data.Substring(prefix.Length));
    }
    internal static void SaveFirst(string home,WiredNetwork n){
        if(IpPlan.Block(n)!="")throw new InvalidDataException();
        if(HasBackup(home,n)){ReadBackup(home,n);return;}
        Profile.Atomic(BackupPath(home,n),Lock(Identity(n)+IpPlan.Current(n).Key,BackupPurpose));
        if(ReadBackup(home,n).Key!=IpPlan.Current(n).Key)throw new InvalidDataException();
    }
    internal static void ClearBackups(string home){
        foreach(var path in Directory.GetFiles(home,"ipv4-*.dat")){
            Guid id;
            if(Guid.TryParseExact(Path.GetFileNameWithoutExtension(path).Substring(5),"N",out id))File.Delete(path);
        }
    }
    static string Stamp(WiredNetwork n){
        return Package.Digest(Identity(n)+n.Index.ToString(CultureInfo.InvariantCulture)+";"+IpPlan.Current(n).Key);
    }
    internal static bool SameCard(WiredNetwork a,WiredNetwork b){
        return a!=null&&b!=null&&a.Id==b.Id&&a.Index==b.Index&&a.Mac==b.Mac&&a.Index>0&&Campus.Mac(a.Mac)!="";
    }
    internal static bool Unchanged(WiredNetwork a,WiredNetwork b){
        return SameCard(a,b)&&IpPlan.Block(b)==""&&Stamp(a)==Stamp(b);
    }
    internal static string Request(WiredNetwork n,IpPlan target,bool restore){
        if(IpPlan.Block(n)!=""||!target.Valid()||(!restore&&!target.SchoolSettings))throw new InvalidDataException();
        string data=Identity(n)+Stamp(n)+";"+DateTime.UtcNow.AddMinutes(3).Ticks.ToString(CultureInfo.InvariantCulture)+
            ";"+(restore?"R":"S")+";"+target.Key;
        return Convert.ToBase64String(Lock(data,RequestPurpose));
    }
    internal static ChangeResult Start(string token){
        try{
            var start=new ProcessStartInfo(Application.ExecutablePath,Switch+" "+token){
                UseShellExecute=true,Verb="runas",WorkingDirectory=Environment.SystemDirectory
            };
            using(var p=Process.Start(start)){
                if(p==null)return ChangeResult.Unavailable;
                p.WaitForExit();
                return Enum.IsDefined(typeof(ChangeResult),p.ExitCode)?(ChangeResult)p.ExitCode:ChangeResult.RecoveryNeeded;
            }
        }catch(Win32Exception e){return e.NativeErrorCode==1223?ChangeResult.Cancelled:ChangeResult.Denied;}
        catch{return ChangeResult.Unavailable;}
    }
    // A dedicated elevated invocation never reads the login profile or runs authentication.
    internal static int Elevated(string token){
        try{
            using(var identity=WindowsIdentity.GetCurrent()){
                if(!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))return (int)ChangeResult.Denied;
            }
            Guid id;long expires;
            var parts=Unlock(Convert.FromBase64String(token),RequestPurpose).Split(';');
            if(parts.Length!=6||!Guid.TryParseExact(parts[0],"N",out id)||
               !Int64.TryParse(parts[3],NumberStyles.None,CultureInfo.InvariantCulture,out expires)||
               expires<DateTime.UtcNow.Ticks||(parts[4]!="S"&&parts[4]!="R"))return (int)ChangeResult.Stale;
            bool restore=parts[4]=="R";
            var goal=IpPlan.Parse(parts[5]);
            if(!restore&&!goal.SchoolSettings)return (int)ChangeResult.Denied;
            string key=id.ToString("B");
            var n=WiredNetwork.Read(key);
            if(IpPlan.Block(n)!=""||n.Mac!=parts[1]||Stamp(n)!=parts[2]||!Physical(n)||Session.Conflict())
                return (int)ChangeResult.Stale;
            if(goal.Matches(n))return (int)ChangeResult.Success;
            var old=IpPlan.Current(n);
            string title=restore?"恢复此网卡的原配置":"写入此网卡的 IPv4 和 DNS";
            string summary=n.Name+"   /   "+n.Mac+"\n"+n.Description+"\n\n当前设置\n"+old.Summary()+
                "\n\n"+(restore?"恢复为":"将改为")+"\n"+goal.Summary()+
                "\n\n操作可能导致断网。请核对网卡和参数，确认继续吗？";
            if(MessageBox.Show(summary,title,MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)
                !=DialogResult.Yes)return (int)ChangeResult.Cancelled;
            if(expires<DateTime.UtcNow.Ticks||!Unchanged(n,WiredNetwork.Read(key))||Session.Conflict())
                return (int)ChangeResult.Stale;
            return (int)Transaction(old,goal,p=>Apply(n,p));
        }catch{return (int)ChangeResult.Unavailable;}
    }
    static bool Physical(WiredNetwork n){
        using(var query=new ManagementObjectSearcher("SELECT PhysicalAdapter, GUID FROM Win32_NetworkAdapter WHERE InterfaceIndex="+
            n.Index.ToString(CultureInfo.InvariantCulture)))
        using(var results=query.Get()){
            foreach(ManagementObject row in results)using(row){
                if(Object.Equals(row["PhysicalAdapter"],true)&&String.Equals(row["GUID"] as string,n.Id,StringComparison.OrdinalIgnoreCase))return true;
            }
        }
        return false;
    }
    internal static ChangeResult Transaction(IpPlan before,IpPlan after,Func<IpPlan,bool> write){
        try{if(write(after))return ChangeResult.Success;}catch{}
        try{if(write(before))return ChangeResult.Restored;}catch{}
        return ChangeResult.RecoveryNeeded;
    }
    static WiredNetwork ReadSameCard(WiredNetwork expected){
        for(int i=0;i<6;i++){
            try{
                var current=WiredNetwork.Read(expected.Id);
                if(current!=null)return SameCard(expected,current)?current:null;
            }catch(NetworkInformationException){}
            Thread.Sleep(200);
        }
        return null;
    }
    static bool Apply(WiredNetwork expected,IpPlan plan){
        var start=ReadSameCard(expected);
        if(start==null)return false;
        if(plan.Matches(start))return true;
        foreach(string args in plan.Commands(expected.Index).Skip(plan.SameAddress(start)?1:0)){
            if(ReadSameCard(expected)==null)return false;
            var cmd=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"netsh.exe"),args){
                WorkingDirectory=Environment.SystemDirectory,UseShellExecute=false,CreateNoWindow=true
            };
            using(var p=Process.Start(cmd)){
                if(p==null)return false;
                if(!p.WaitForExit(20000)){p.Kill();p.WaitForExit(2500);return false;}
                if(p.ExitCode!=0)return false;
            }
        }
        for(int i=0;i<20;i++){
            Thread.Sleep(450);
            var now=ReadSameCard(expected);
            if(now==null)return false;
            if(plan.Matches(now))return true;
        }
        return false;
    }
}
}
