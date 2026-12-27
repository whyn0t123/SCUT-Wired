using System;
using System.Windows.Forms;
using System.Threading;
using System.IO;

namespace Wired {
static class Program {
    [STAThread] static int Main(string[] args){
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        if(args.Length==2&&args[0]==NetworkChange.Switch)return NetworkChange.Elevated(args[1]);
        bool autorun=args.Length==1&&args[0]=="--login";
        if(args.Length>0&&!autorun)return 2;
        bool created;
        using(var wake=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\SCUT-Wired-2-Window",out created)){
            if(!created){if(!autorun)wake.Set();return 0;}
            try{
                Profile p=Profile.Current();
                Profile.Private(p.Home);
                Cleanup(p.Home);
                using(var form=new Dashboard(p,autorun,false))
                using(var tick=new System.Windows.Forms.Timer{Interval=500}){
                    tick.Tick+=delegate{if(wake.WaitOne(0))form.Reveal();};
                    tick.Start();Application.Run(form);
                }
                return 0;
            }catch{
                MessageBox.Show("启动失败。请检查程序是否完整解压，以及当前 Windows 用户对本地设置文件夹的权限。","华工有线",MessageBoxButtons.OK,MessageBoxIcon.Error);
                return 1;
            }
        }
    }
    // Remove only known temporary files left by an interrupted run.
    internal static void Cleanup(string home){
        foreach(var dir in Directory.GetDirectories(home,"session-*")){
            Guid g;
            if(!Guid.TryParseExact(Path.GetFileName(dir).Substring(8),"N",out g))continue;
            try{
                if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)continue;
                string exe=Path.Combine(dir,"drcom4scut.exe");
                if(File.Exists(exe))File.Delete(exe);
                foreach(string name in new[]{"session.yml","status.json"})File.Delete(Path.Combine(dir,name));
                Directory.Delete(dir,false);
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
}
}
