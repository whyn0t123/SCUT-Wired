using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Runtime.InteropServices;
[assembly:System.Reflection.AssemblyTitle("华工有线 · 独立客户端")]
[assembly:System.Reflection.AssemblyVersion("2.7.0.0")]
[assembly:System.Reflection.AssemblyInformationalVersion("2.7.0-beta.1")]

namespace Wired {
class Nic {
    public string Id, Name, Description, Binding, Ip, Mac;
    public string Gateway,Mask;
    public int IfIndex;
    public bool AddressRead,LinkLocal,Duplicate,Multiple,HasDns;
    public bool Up;
    public long Speed, Rx, Tx, Err, Drop;
    public bool Stats;
    public override string ToString(){
        string shortName=Description.Replace(" Family Controller","").Replace(" Network Connection","");
        return Name+"  /  "+shortName;
    }
    internal static bool IsEthernet(NetworkInterface a){
        if(a.NetworkInterfaceType!=NetworkInterfaceType.Ethernet &&
               a.NetworkInterfaceType!=NetworkInterfaceType.GigabitEthernet &&
               a.NetworkInterfaceType!=NetworkInterfaceType.FastEthernetT &&
               a.NetworkInterfaceType!=NetworkInterfaceType.FastEthernetFx)return false;
        string desc=a.Description.ToLowerInvariant();
        return !new[]{"bluetooth","virtual","vmware","hyper-v","loopback","-wfp ","filter","-npcap","tap-windows","kernel debug","vpn","tunnel","packet scheduler"}.Any(x=>desc.Contains(x));
    }
    public static List<Nic> Read() {
        List<Nic> ret=new List<Nic>();
        foreach(NetworkInterface a in NetworkInterface.GetAllNetworkInterfaces()){
            if(!IsEthernet(a))continue;
            Nic n=new Nic {Name=a.Name,Description=a.Description,Id=a.Id,Up=a.OperationalStatus==OperationalStatus.Up};
            ret.Add(n);
            // A new subscriber needs the wired MAC before receiving any IP settings.
            try{
                n.Mac=Campus.Mac(a.GetPhysicalAddress().ToString()).Replace('-',':');
            }catch(NetworkInformationException){n.Mac="";}
            try {
                n.Speed=a.Speed;
                IPInterfaceProperties props=a.GetIPProperties();
                var addrs=props.UnicastAddresses.Where(x=>x.Address.AddressFamily==AddressFamily.InterNetwork &&
                  !IPAddress.IsLoopback(x.Address) && !x.Address.ToString().StartsWith("169.254.") &&
                  !x.Address.Equals(IPAddress.Any)).Select(x=>x.Address.ToString()).OrderBy(s=>s).ToArray();
                var gws=props.GatewayAddresses.Select(x=>x.Address).Where(x=>x.AddressFamily==AddressFamily.InterNetwork && !x.Equals(IPAddress.Any)).Select(x=>x.ToString()).OrderBy(s=>s).ToArray();
                n.Ip=addrs.FirstOrDefault();
                if(n.Up && addrs.Length>0 && gws.Length>0 && n.Mac.Length==17)
                    n.Binding=Package.Digest(a.Id+"|"+n.Mac+"|"+String.Join(",",gws));
                // Optional diagnostics must never affect network binding or authentication.
                try{
                    n.Gateway=gws.FirstOrDefault();
                    n.Multiple=addrs.Length>1||gws.Length>1;
                    n.LinkLocal=props.UnicastAddresses.Any(x=>x.Address.ToString().StartsWith("169.254."));
                    n.HasDns=props.DnsAddresses.Count>0;
                    n.AddressRead=true;
                    var v4=props.GetIPv4Properties();
                    if(v4!=null)n.IfIndex=v4.Index;
                    var ip=props.UnicastAddresses.FirstOrDefault(x=>x.Address.ToString()==n.Ip);
                    if(ip!=null){
                        n.Duplicate=ip.DuplicateAddressDetectionState==DuplicateAddressDetectionState.Duplicate;
                        if(ip.IPv4Mask!=null)n.Mask=ip.IPv4Mask.ToString();
                    }
                }catch(Exception){n.AddressRead=false;n.IfIndex=0;}
            } catch(NetworkInformationException){}
            try {
                var s=a.GetIPv4Statistics();
                n.Rx=s.BytesReceived; n.Tx=s.BytesSent;
                n.Err=s.IncomingPacketsWithErrors+s.OutgoingPacketsWithErrors;
                n.Drop=s.IncomingPacketsDiscarded+s.OutgoingPacketsDiscarded;
                n.Stats=true;
            } catch(NetworkInformationException){}
        }
        return ret.OrderByDescending(x=>x.Binding!=null).ThenByDescending(x=>x.Up)
          .ThenByDescending(x=>x.Description.IndexOf("realtek",StringComparison.OrdinalIgnoreCase)>=0).ToList();
    }
}

class Entry {
    public DateTime Time;
    public string Text;
    public Entry(DateTime t,string s){Time=t;Text=s;}
    public override string ToString(){return Time.ToString("MM-dd   HH:mm:ss")+"     "+Text;}
}
class Sample {
    public DateTime Time;
    public long Rx,Tx,Err,Drop,Speed;
    public bool Up,Valid;
    public Sample(DateTime t,Nic now,Nic prev,double seconds) {
        Time=t;Up=now!=null&&now.Up;Speed=Up?now.Speed:0;
        if(!Up||prev==null||!prev.Up||now.Id!=prev.Id||!now.Stats||!prev.Stats||
           now.Rx<prev.Rx||now.Tx<prev.Tx||seconds<0.35||seconds>3.0)return;
        Rx=(long)((now.Rx-prev.Rx)/seconds);Tx=(long)((now.Tx-prev.Tx)/seconds);
        Err=Math.Max(0,now.Err-prev.Err);Drop=Math.Max(0,now.Drop-prev.Drop);
        Valid=true;
    }
    public string Export(){
        return Time.ToString("yyyy-MM-dd HH:mm:ss.fff")+"\t"+(Up?"UP":"DOWN")+"\t"+Speed/1000000+"\t"+
          (Valid?Rx+"\t"+Tx+"\t"+Err+"\t"+Drop:"-\t-\t-\t-");
    }
}
class PauseDetector {
    int busy; DateTime? gap;
    public string Add(Sample s){
        if(!s.Valid){busy=0;gap=null;return null;}
        if(s.Rx>=131072) {
            string msg=null;
            if(gap.HasValue) {
                double d=(s.Time-gap.Value).TotalSeconds;
                if(d>=1.6 && d<=20)msg=String.Format("下载速率曾降至很低，约 {0:0} 秒后恢复。也可能是应用暂停。",d);
            }
            busy++;gap=null;return msg;
        }
        if(busy>=4 && s.Rx<4096)gap=s.Time;
        busy=0;
        if(gap.HasValue && ((s.Time-gap.Value).TotalSeconds>20 || s.Rx>=32768))gap=null;
        return null;
    }
}


// Keep persistence at the current user's ordinary interactive privilege level.
// Installation is explicit. Tests provide a private directory instead of Startup.
static class Ui {
    public static Color Ink=Color.FromArgb(19,43,63), Muted=Color.FromArgb(71,97,115),
        Sea=Color.FromArgb(0,113,106), Blue=Color.FromArgb(48,88,195), Paper=Color.FromArgb(241,246,249);
    public static Font Font(float size,bool strong=false){return new Font("Microsoft YaHei UI",size,strong?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Point);}
    public static Label Label(Control parent,string s,int x,int y,int w,int h,float size=10,bool bold=false,Color? color=null) {
        var l=new Label{Bounds=new Rectangle(x,y,w,h),Font=Font(size,bold),Text=s,TextAlign=ContentAlignment.MiddleLeft,
            ForeColor=color??Ink,BackColor=Color.Transparent,AutoEllipsis=true,UseMnemonic=false};
        parent.Controls.Add(l);return l;
    }
    public static Button Button(Control parent,string s,int x,int y,int w,int h,Action a,bool primary=false){
        var b=new Button{Bounds=new Rectangle(x,y,w,h),Text=s,FlatStyle=FlatStyle.Flat,BackColor=primary?Sea:Color.White,
            ForeColor=primary?Color.White:Ink,Font=Font(10,true),Cursor=Cursors.Hand};
        b.FlatAppearance.BorderSize=1;b.FlatAppearance.BorderColor=primary?Sea:Color.FromArgb(202,217,225);
        b.Click+=delegate{a();}; parent.Controls.Add(b);return b;
    }
    public static Panel Panel(Control parent,int x,int y,int w,int h){
        var p=new Panel{BackColor=Color.White,Bounds=new Rectangle(x,y,w,h)};parent.Controls.Add(p);return p;
    }
    public static void Info(IWin32Window w,string s){MessageBox.Show(w,s,"华工有线",MessageBoxButtons.OK,MessageBoxIcon.Information);}
}
class Plot:Control {
    public List<Sample> Data;
    public List<Entry> Timeline;
    public Plot(){DoubleBuffered=true;BackColor=Color.White;}
    protected override void OnPaint(PaintEventArgs a){
        base.OnPaint(a);
        Graphics g=a.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        int h=Height-2,w=Width-1;
        using(var grid=new Pen(Color.FromArgb(224,233,239)))for(int i=0;i<4;i++)g.DrawLine(grid,0,h*i/3,w,h*i/3);
        if(Data==null || Data.Count<2)return;
        DateTime end=Data.Last().Time;
        var points=Data.Where(s=>(end-s.Time).TotalSeconds<=90).ToList();
        double max=Math.Max(1024,points.Max(s=>Math.Max(s.Rx,s.Tx)));
        Func<DateTime,float> x=t=>w*(1f-(float)(end-t).TotalSeconds/90f);
        Func<long,float> y=v=>(float)(h-2-Math.Min(1,(double)v/max)*(h-7));
        using(var rx=new Pen(Ui.Sea,2.0f))using(var tx=new Pen(Ui.Blue,1.6f))using(var mark=new Pen(Color.DarkOrange,1.5f)){
            for(int i=1;i<points.Count;i++){
                Sample p=points[i-1],q=points[i];
                if(!q.Up){g.DrawLine(Pens.IndianRed,x(q.Time),0,x(q.Time),h);continue;}
                if(!p.Valid||!q.Valid||(q.Time-p.Time).TotalSeconds>3)continue;
                g.DrawLine(rx,x(p.Time),y(p.Rx),x(q.Time),y(q.Rx)); g.DrawLine(tx,x(p.Time),y(p.Tx),x(q.Time),y(q.Tx));
            }
            foreach(var e in Timeline)if(e.Text.StartsWith("手动标记") && (end-e.Time).TotalSeconds<90)
                g.DrawLine(mark,x(e.Time),0,x(e.Time),h);
        }
    }
}


}
