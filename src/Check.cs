using System;
using System.Text;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Windows.Forms;

namespace Wired {
internal static partial class Checks {
#if CHECKS
    sealed class SimCore:IEngine {
        public bool? value;
        public bool off,dead;
        public bool Exited{get{return dead;}}
        public bool? Online(){return value;}
        public bool? Eap{get;set;}
        public bool IdleExtended{get;set;}
        public string UdpIssue{get;set;}
        public int Delay;
        public bool FixedServer;
        public void Launch(string u,string p,string id,bool check,int timeout=60,bool fixedServer=false){Delay=timeout;FixedServer=fixedServer;}
        public bool Logoff(){off=true;return true;}
        public void Dispose(){dead=true;}
    }
    static void Rehearse(Profile p,Settings s){
        int starts=0;
        SimCore sim=null;
        var n=new Nic{Id=s.Card,Binding=s.Network,Up=true,Stats=true};
        var entries=new System.Collections.Generic.List<string>();
        using(var a=new Session(p,entries.Add,()=>DriverState.Running)){
            a.Mock=()=>{starts++;sim=new SimCore();return sim;};
            a.Start(s,false);
            for(int i=0;i<5;i++)a.Tick(n);
            Test(starts==1&&!a.Online,"mock launch is not counted as online");
            Test(sim.Delay==120,"selected EAP timing reaches core");
            Test(sim.FixedServer,"fixed server selection reaches engine");
            sim.value=true;a.Tick(n);
            Test(a.Online&&a.Clock.IsRunning,"mock full authentication");
            sim.Eap=true;sim.IdleExtended=true;a.Tick(n);a.Tick(n);
            Test(entries.Count(x=>x.Contains("UDP 心跳正常"))==1&&starts==1&&a.Online,"UDP extension logged once without restart");
            sim.IdleExtended=false;a.Tick(n);
            sim.value=null;a.Tick(n);
            Test(a.Online&&starts==1,"ignore one missing status sample");
            sim.Eap=true;sim.value=false;a.Tick(n);
            Test(entries.Any(x=>x.Contains("EAP 仍在线")),"EAP remains authenticated when full session is down");
            Test(!a.Online&&starts==1&&a.Active,"offline status delegates retry to same core");
            sim.UdpIssue="UDP 保活请求未收到有效回复";a.Tick(n);a.Tick(n);
            Test(!a.Online&&a.Status=="等待 UDP"&&entries.Count(x=>x.Contains("UDP 保活请求"))==1,"UDP recovery has a distinct status without duplicate messages");
            Test(a.Phase==AuthPhase.Udp&&a.Issue==sim.UdpIssue,"session exposes a typed UDP condition without a second status read");
            Test(starts==1&&!sim.off&&!sim.dead,"retry does not trigger UI logoff");
            sim.UdpIssue=null;
            sim.value=true;a.Tick(n);
            Test(a.Online&&starts==1,"resume without duplicate authentication process");
            Test(a.Phase==AuthPhase.Online&&a.Issue==null,"stale UDP evidence cleared on recovery");
            a.Tick(null);Test(sim.dead&&!a.Online&&a.Active,"stop core after cable removal");
            for(int i=0;i<5;i++)a.Tick(n);
            Test(starts==2&&!sim.dead,"cable return launches a single new core");
            Test(sim.FixedServer,"fixed server option survives cable reconnect");
            n.Binding="changed";a.Tick(n);
            Test(!a.Active&&sim.dead&&!sim.off,"network change stops without logoff on wrong network");
            Test(a.Phase==AuthPhase.Changed,"report binding change after core disposal");
            n.Binding=s.Network;a.Start(s,true);a.Tick(n);
            sim.Eap=true;sim.value=true;a.Tick(n);
            sim.Eap=false;sim.value=false;a.Tick(n);
            Test(entries.Any(x=>x.Contains("EAP 已离线")),"EAP disconnect recorded explicitly");
            Test(a.Phase==AuthPhase.EapLost,"online to EAP failure classified immediately");
            a.Disconnect(n);
            Test(!a.Active&&sim.off&&sim.dead,"manual logoff and cleanup");
            Test(!entries.Any(t=>t.Contains(s.User)||t.Contains(s.Secret)),"no credentials in event records");
        }
    }
    static void DriverChecks(Profile store,Settings s,string[] args){
        Test(!DriverState.Missing.CanLaunch()&&!DriverState.Incomplete.CanLaunch()&&
             !DriverState.Disabled.CanLaunch()&&!DriverState.Conflict.CanLaunch()&&!DriverState.Stopped.CanLaunch(),
             "unusable drivers never launch a core");
        Test(Npcap.Classify(false,null,false,false,false,false,false)==DriverState.Missing,"fresh machine");
        Test(Npcap.Classify(false,null,false,false,false,true,true)==DriverState.Missing,"legacy WinPcap alone is insufficient");
        Test(Npcap.Classify(true,true,false,true,false,false,false)==DriverState.Incomplete,"missing runtime");
        Test(Npcap.Classify(true,null,false,false,true,true,false)==DriverState.Incomplete,"stale registration without driver");
        Test(Npcap.Classify(false,null,false,true,true,true,false)==DriverState.Incomplete,"orphaned driver files");
        Test(Npcap.Classify(true,true,false,true,true,true,true)==DriverState.Conflict,"mismatched compatibility libraries");
        Test(Npcap.Classify(true,null,true,true,true,true,false)==DriverState.Disabled,"disabled service");
        Test(Npcap.Classify(true,false,false,true,true,true,false)==DriverState.Stopped,"stopped service");
        Test(Npcap.Classify(true,true,false,true,true,false,false)==DriverState.Running,"native Npcap directory");
        Test(Npcap.Classify(true,true,false,true,false,true,false)==DriverState.Running,"compatible directory");
        Test(Npcap.Classify(null,null,false,true,true,true,false)==DriverState.Unconfirmed&&
            DriverState.Unconfirmed.CanLaunch(),"denied service query does not force reinstall");
        string before=Environment.GetEnvironmentVariable("PATH");
        var child=Npcap.Prepare(new ProcessStartInfo{UseShellExecute=false});
        Test(child.EnvironmentVariables["PATH"]==Path.Combine(Environment.SystemDirectory,"Npcap")+";"+Environment.SystemDirectory&&
            Environment.GetEnvironmentVariable("PATH")==before,"only the child gets the two system runtime paths");
        Test(Npcap.Download=="https://npcap.com/#download","fixed official download page");
        DriverState test=DriverState.Missing;
        int starts=0;
        var net=new Nic{Id=s.Card,Binding=s.Network,Up=true};
        using(var a=new Session(store,delegate{},()=>test)){
            a.Mock=()=>{starts++;return new SimCore();};
            a.Start(s,true);a.Tick(net);
            Test(!a.Active&&a.Alert&&starts==0,"missing driver stops a manual start before launch");
            test=DriverState.Running;
            a.Tick(net);
            Test(starts==0,"detecting an installation does not submit credentials");
            a.Start(s,true);a.Tick(net);
            Test(starts==1&&a.Active,"manual connection allowed after repair");
            a.Tick(null);test=DriverState.Stopped;
            for(int i=0;i<6;i++)a.Tick(net);
            Test(!a.Active&&a.Alert&&starts==1,"reconnect checks driver again and stops retrying");
        }
        test=DriverState.Missing;
        using(var form=new Dashboard(store,true,true,()=>test)){
            ShowForTest(form);
            Test(form.Visible&&!form.WaitingHidden&&form.Controls.OfType<Button>().Any(x=>x.Text=="Npcap 引导"),
                "autorun stays visible without the driver");
            Snapshot(form,args,"missing-driver.png");
        }
        using(var guide=new NpcapGuide(test,()=>test)){
            ShowForTest(guide);
            var open=guide.Controls.OfType<Button>().Single(x=>x.Text=="打开 Npcap 官网");
            Test(open.Visible&&guide.AcceptButton==null,"installer page requires an explicit click");
            Snapshot(guide,args,"guide.png");
            test=DriverState.Disabled;guide.Recheck();
            Test(!open.Visible&&!guide.State.CanLaunch(),"disabled service asks for an administrator instead of a download");
            test=DriverState.Stopped;guide.Recheck();
            Test(guide.State==test&&open.Visible,"recheck reports stopped service");
            test=DriverState.Running;guide.Recheck();
            Test(!open.Visible&&guide.State.CanLaunch()&&guide.AcceptButton==guide.CancelButton,
                 "repair replaces download instructions with a return action");
            Snapshot(guide,args,"installed.png");
        }
        Test(store.Read().Secret==s.Secret&&store.Registered(),"driver guide leaves saved settings untouched");
    }
    static void ShowForTest(Form form){
        form.StartPosition=FormStartPosition.Manual;form.ShowInTaskbar=false;
        form.Location=new System.Drawing.Point(-15000,-15000);form.Show();Application.DoEvents();
    }
    static void Snapshot(Form form,string[] args,string name){
        if(args.Length==0)return;
        using(var bmp=new System.Drawing.Bitmap(form.Width,form.Height)){
            form.DrawToBitmap(bmp,new System.Drawing.Rectangle(0,0,form.Width,form.Height));
            bmp.Save(Path.Combine(args[0],name));
        }
    }
#endif
    static int count;
    static void Test(bool ok, string msg){
        if(!ok)throw new Exception("FAILED: "+msg);
        Console.WriteLine("OK  "+msg);count++;
    }
    const string Id="{11111111-2222-3333-4444-555555555555}";
    public static void Offline(string home,byte[] bytes){
        foreach(bool fixedServer in new[]{false,true})
        foreach(int timeout in new[]{60,120,300})
        using(var test=new Engine(home,bytes)){
            test.Launch("offline's-test","Mock+pass_!测试",Id,true,timeout,fixedServer);
            int code=test.Wait(9000);
            if(code!=0)throw new InvalidDataException("离线配置测试未通过，核心退出码 "+code+"。请检查 Npcap 和程序文件。");
        }
    }
    [STAThread] public static int Main(string[] args){
        string root=Path.Combine(Path.GetTempPath(),"scut-test-"+Guid.NewGuid().ToString("N"));
        try {
            Profile.Private(root);
            var store=new Profile(root,Path.Combine(root,"dummy-startup"),Application.ExecutablePath);
            var archive=Package.Locate(AppDomain.CurrentDomain.BaseDirectory);
            Test(!String.IsNullOrEmpty(archive),"pinned ZIP found");
            byte[] b=Package.Read(archive);
            b[33]^=1;
            bool fail=false;
            try{Package.Verify(b);}catch(InvalidDataException){fail=true;}
            Test(fail,"altered ZIP rejected");
            b[33]^=1;
            Test(Engine.Config("name's",Id).Contains("name''s")&&!Engine.Config("bob",Id).Contains("password"),"YAML escapes account; no password field");
            fail=false;
            try{Engine.CheckPassword("a\nb");}catch(InvalidDataException){fail=true;}
            Test(fail,"multi-line input blocked");
            Test(Engine.Decode("{\"online\":true}")==true&&Engine.Decode("{\"online\":false}")==false,"boolean status");
            Test(Engine.Decode("{") == null && Engine.Decode("{\"online\":\"true\"}")==null,"partial or non-boolean status ignored");
            Offline(root,b);
            Test(Engine.Config("test",Id).Contains("eap_timeout: 60")&&Engine.Config("test",Id,120).Replace("eap_timeout: 120","eap_timeout: 60")==Engine.Config("test",Id),"only EAP wait changes between modes");
            bool? eap;
            Test(Engine.Decode("{\"online\":false,\"eap_authenticated\":true}",out eap)==false&&eap==true,"independent EAP and full status");
            Test(Engine.Decode("{\"online\":false,\"eap_authenticated\":false}",out eap)==false&&eap==false,"EAP offline state");
            Test(Engine.Decode("{\"online\":false}",out eap)==false&&!eap.HasValue,"missing EAP state is unknown");
            Test(Directory.GetDirectories(root,"session-*").Length==0,"actual drcom4scut --check-config using mock stdin and cleanup");
            bool extended;
            Test(Engine.Decode("{\"online\":true,\"eap_authenticated\":true,\"eap_idle_extended\":true}",out eap,out extended)==true&&extended,"read core idle extension status");
            Test(Engine.Decode("{\"online\":false,\"eap_authenticated\":true,\"eap_idle_extended\":true}",out eap,out extended)==false&&!extended,"offline cannot indicate an extension");
            Test(Engine.Decode("{\"online\":true,\"eap_authenticated\":true}",out eap,out extended)==true&&!extended,"older status remains compatible");
            string issue;
            Test(Engine.Decode("{\"online\":false,\"eap_authenticated\":true,\"udp_issue\":\"hello\"}",out eap,out extended,out issue)==false&&issue!=null&&issue.Contains("握手"),"safe UDP failure stage displayed");
            Test(Engine.Decode("{\"online\":true,\"eap_authenticated\":true,\"udp_issue\":\"dns\"}",out eap,out extended,out issue)==true&&issue==null,"no stale warning when online");
            Test(Engine.Decode("{\"online\":false,\"eap_authenticated\":true,\"udp_issue\":\"private text\"}",out eap,out extended,out issue)==false&&issue==null,"untrusted server text not forwarded");
            var s=new Settings{User="mock-user",Secret="Mock!Test3388",Remember=true,Card=Id,Network=new string('a',64),Login=true};
            Test(s.WaitSeconds==60,"retain original default");
            Test(!s.FixedServer,"campus DNS remains default for new profiles");
            Test(!new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Settings>("{\"WaitSeconds\":120}").FixedServer,"existing 2.3 settings default to campus DNS");
            string regular=Engine.Config("test",Id,120);
            string direct=Engine.Config("test",Id,120,true);
            Test(!regular.Contains("host:")&&direct.Contains("host: '202.38.210.131'\n")&&direct.Replace("host: '202.38.210.131'\n","")==regular,"compatibility mode changes only UDP host");
            s.WaitSeconds=120;s.FixedServer=true;
            store.Save(s);
            var read=store.Read();
            Test(read.FixedServer,"remember fixed server opt-in");
            Test(read.WaitSeconds==120,"remember selected test value");
            Test(read.Login&&read.Secret==s.Secret&&read.User==s.User,"DPAPI roundtrip");
            Test(!Encoding.UTF8.GetString(File.ReadAllBytes(store.Data)).Contains(s.Secret),"no plaintext password in data");
            Test(store.Registered(),"test shortcut in temp folder only");
#if CHECKS
            Rehearse(store,s);
#endif
            s.Remember=false;s.Login=false;
            store.Save(s);
            Test(!store.Registered()&&!File.Exists(store.Link)&&store.Read().Secret=="","remove shortcut and saved password");
            store.Forget();Test(!File.Exists(store.Data),"forget profile");
            var n1=new Nic{Id=Id,Stats=true,Up=true,Rx=1234,Tx=200};
            var n2=new Nic{Id=Id,Stats=true,Up=true,Rx=5234,Tx=204};
            var stat=new Sample(DateTime.Now,n2,n1,2);
            Test(stat.Valid&&stat.Rx==2000&&stat.Tx==2,"traffic rates");
            Test(!new Sample(DateTime.Now,n1,n2,1).Valid&&!new Sample(DateTime.Now,n2,n1,25).Valid,"counter reset and sleep gap");
            var gate=new LinkGate();
            n1.Binding="same";gate.Reset(Id,"same",false);
            Test(Enumerable.Range(0,4).All(i=>gate.Next(n1,false)==Gate.Hold)&&gate.Next(n1,false)==Gate.Start,"start after five samples");
            Test(gate.Next(n1,true)==Gate.Continue,"no restart on zero throughput");
            Test(gate.Next(null,true)==Gate.Pause&&gate.Next(n1,false)==Gate.Hold,"link loss and hold");
            n1.Binding="other";
            Test(gate.Next(n1,true)==Gate.Changed,"block on network change");
            var cards=Nic.Read();
            Console.WriteLine("Ethernet available: "+cards.Count+"; matched active Realtek: "+cards.Any(n=>n.Binding!=null&&n.Description.Contains("Realtek")));
            if(cards.Count>0){
                using(var probe=new Engine(root,b))Test(probe.Listed(cards.First().Id),"Npcap name matches actual Windows adapter without authentication");
            }
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            s.Remember=true;s.Login=true;
            store.Save(s);
#if CHECKS
            Console.WriteLine("Local Npcap preflight: "+Npcap.Detect());
            DriverChecks(store,s,args);
            NetworkChecks(store,args);
            DiagnosticChecks(args);
#endif
            using(var hidden=new Dashboard(store,true,true)){
                hidden.StartPosition=FormStartPosition.Manual;hidden.ShowInTaskbar=false;
                hidden.Location=new System.Drawing.Point(-15000,-15000);
                hidden.Show();Application.DoEvents();
                Test(hidden.WaitingHidden,"hidden auto-start with a fake adapter and disabled network timer");
                hidden.Reveal();Application.DoEvents();Test(hidden.Visible,"restore hidden window");
            }
            store.Forget();
            using(var ui=new Dashboard(store,false,true)){
                ui.StartPosition=FormStartPosition.Manual;
                ui.ShowInTaskbar=false;
                ui.Location=new System.Drawing.Point(-15000,-15000);
                ui.Show();
                Application.DoEvents();
                using(var bmp=new System.Drawing.Bitmap(ui.Width,ui.Height)){
                    ui.DrawToBitmap(bmp,new System.Drawing.Rectangle(0,0,ui.Width,ui.Height));
                    if(args.Length>0)bmp.Save(Path.Combine(args[0],"initial.png"));
                    ui.Simulate();ui.DrawToBitmap(bmp,new System.Drawing.Rectangle(0,0,ui.Width,ui.Height));
                    if(args.Length>0)bmp.Save(Path.Combine(args[0],"offline.png"));
                }
            }
            Test(!File.Exists(store.Data)&&!File.Exists(store.Link),"render dashboard without login or side effects");
            Test(Directory.GetDirectories(root,"session-*").Length==0,"no leftover core session folder");
            Console.WriteLine("PASS "+count);
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e.ToString());return 1;}
        finally {
            try{Directory.Delete(Path.Combine(root,"dummy-startup"),false);}catch{}
            try{Directory.Delete(root,false);}catch{}
        }
    }
}
}
