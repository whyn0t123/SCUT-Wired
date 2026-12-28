using System;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Web.Script.Serialization;
using System.Runtime.InteropServices;

namespace Wired {
    // Each invocation gets an isolated directory. Accept only the pinned local build.
    internal interface IEngine : IDisposable {
        bool? Eap {get;}
        bool IdleExtended {get;}
        string UdpIssue {get;}
        bool Exited{get;}
        bool? Online();
        void Launch(string account,string password,string id,bool check,int timeout=60,bool fixedServer=false);
        bool Logoff();
    }
    internal sealed class Engine : IEngine {
        private readonly string folder, binary, cfg, state;
        private Process child;
        private Job job;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false,true);
        public Engine(string home, byte[] zip) {
            Package.Verify(zip);
            folder=Path.Combine(home,"session-"+Guid.NewGuid().ToString("N"));
            binary=Path.Combine(folder,"drcom4scut.exe");
            cfg=Path.Combine(folder,"session.yml");
            state=Path.Combine(folder,"status.json");
            Profile.Private(folder);
            try {
                using(var a=new ZipArchive(new MemoryStream(zip),ZipArchiveMode.Read)) {
                    var e=a.Entries.Single(x=>x.Name.Equals("drcom4scut.exe",StringComparison.OrdinalIgnoreCase));
                    if(e.Length>40000000 || e.Length<100000)throw new InvalidDataException();
                    using(var src=e.Open())using(var dest=new FileStream(binary,FileMode.CreateNew,FileAccess.Write,FileShare.None))src.CopyTo(dest);
                }
            } catch { Clean();throw; }
        }
        public static string Device(string id) { return @"\Device\NPF_"+new Guid(id).ToString("B").ToUpperInvariant(); }
        // Enumerates adapter names only. No capture and no authentication.
        public bool Listed(string id){
            var start=new ProcessStartInfo(binary,"--list-interfaces"){
                UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=folder,
                RedirectStandardOutput=true,RedirectStandardError=true
            };
            using(var p=Process.Start(Npcap.Prepare(start))){
                var output=p.StandardOutput.ReadToEndAsync();
                var errors=p.StandardError.ReadToEndAsync();
                if(!p.WaitForExit(6500)){p.Kill();return false;}
                return p.ExitCode==0&&output.Wait(1500)&&errors.Wait(1500)&&
                    output.Result.IndexOf(Device(id),StringComparison.OrdinalIgnoreCase)>=0;
            }
        }
        // s.scut.edu.cn, checked on four campus resolvers on 2026-12-25.
        // Opt-in for a wired DrCOM connection. Does not touch OS networking.
        public const string VerifiedServer="202.38.210.131";
        public static string Config(string account,string id,int timeout=60,bool fixedServer=false) {
            if(timeout!=60 && timeout!=120 && timeout!=300)throw new InvalidDataException("请选择预设的心跳等待时间。");
            if(String.IsNullOrWhiteSpace(account)||account.Any(Char.IsControl)||account.Length>256) throw new InvalidDataException("请核对校园网账号。");
            return "mode: eap\ninterface: '"+Device(id)+"'\nusername: '"+account.Replace("'","''")+"'\n"+
              (fixedServer?"host: '"+VerifiedServer+"'\n":"")+
              "no_udp: false\nonce: false\nno_log: true\nreconnect: 15\nreconnect_max: 300\nupdate:\n  enabled: false\n"+
              "heartbeat:\n  eap_timeout: "+timeout+"\n  udp_timeout: 12\nretry:\n  count: 2\n  interval: 5000\n";
        }
        public static void CheckPassword(string value){
            if(String.IsNullOrEmpty(value)||value.Length>512||value.IndexOfAny(new[]{'\r','\n','\0'})>=0)
                throw new InvalidDataException("请检查密码，不能含换行。");
        }
        public void Launch(string account,string password,string id,bool check,int timeout=60,bool fixedServer=false) {
            if(child!=null)throw new InvalidOperationException();
            CheckPassword(password);
            File.WriteAllText(cfg,Config(account,id,timeout,fixedServer),Utf8);
            job=new Job();
            child=new Process();
            child.StartInfo=Npcap.Prepare(new ProcessStartInfo(binary,"--config session.yml --password-stdin --no-log --no-update-check "+(check?"--check-config":"--status-file status.json")){
                UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=folder,
                RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true
            });
            // Never forward core messages to the disk or UI. Status is read separately.
            child.OutputDataReceived+=delegate{};
            child.ErrorDataReceived+=delegate{};
            if(!child.Start())throw new InvalidOperationException();
            job.Assign(child);
            child.BeginOutputReadLine();
            child.BeginErrorReadLine();
            byte[] data=Utf8.GetBytes(password+"\n");
            try {
                var stdin=child.StandardInput;
                stdin.BaseStream.Write(data,0,data.Length);
                stdin.BaseStream.Flush();
                stdin.Close();
            } finally {Array.Clear(data,0,data.Length);}
        }
        public int Wait(int ms) {return child.WaitForExit(ms)?child.ExitCode:-1;}
        public bool Exited {get{return child==null||child.HasExited;}}
        public bool? Eap { get;private set; }
        public bool IdleExtended {get;private set;}
        public string UdpIssue {get;private set;}
        internal static bool KnownIssue(string text){
            foreach(string code in new[]{"dns","bind","send","receive","hello","info","startup","heartbeat-alive","heartbeat-2","heartbeat-4","timeout","waiting"})
                if(DescribeIssue(code)==text)return true;
            return false;
        }
        static string DescribeIssue(string code){
            switch(code){
                case "dns":return "校园网认证域名解析失败";
                case "bind":return "UDP 端口绑定或连接失败";
                case "send":return "UDP 发送失败";
                case "receive":return "UDP 接收失败";
                case "hello":return "UDP 初始握手未收到有效回复";
                case "info":return "UDP 信息确认未收到有效回复";
                case "startup":return "UDP 启动心跳未收到有效回复";
                case "heartbeat-alive":return "UDP 保活请求未收到有效回复";
                case "heartbeat-2":return "UDP 第 2 步心跳未收到有效回复";
                case "heartbeat-4":return "UDP 第 4 步心跳未收到有效回复";
                case "timeout":return "UDP 回复超时";
                case "waiting":return "等待新的 UDP 心跳确认";
                default:return null;
            }
        }
        public static bool? Decode(string json){
            bool? eap;
            return Decode(json,out eap);
        }
        public static bool? Decode(string json,out bool? eap){
            bool extended;
            return Decode(json,out eap,out extended);
        }
        public static bool? Decode(string json,out bool? eap,out bool extended){
            string issue;
            return Decode(json,out eap,out extended,out issue);
        }
        public static bool? Decode(string json,out bool? eap,out bool extended,out string issue){
            issue=null;extended=false;eap=null;
            if(String.IsNullOrEmpty(json)||json.Length>16384)return null;
            try {
                var d=new JavaScriptSerializer{MaxJsonLength=16384,RecursionLimit=12}.DeserializeObject(json) as Dictionary<string,object>;
                object b;
                if(d!=null && d.TryGetValue("eap_authenticated",out b) && b is bool)eap=(bool)b;
                if(d!=null && d.TryGetValue("online",out b) && b is bool){
                    bool online=(bool)b;
                    extended=online && eap==true && d.TryGetValue("eap_idle_extended",out b) && b is bool && (bool)b;
                    if(!online && eap==true && d.TryGetValue("udp_issue",out b))
                        issue=DescribeIssue(b as string);
                    return online;
                }
            } catch(ArgumentException){}catch(InvalidOperationException){}
            return null;
        }
        public bool? Online(){
            Eap=null;IdleExtended=false;UdpIssue=null;
            if(Exited)return false;
            try{
                var file=new FileInfo(state);
                if(!file.Exists||file.Length>16384||(file.Attributes&FileAttributes.ReparsePoint)!=0)return null;
                if((DateTime.UtcNow-file.LastWriteTimeUtc).TotalSeconds>180)return null;
                using(var f=new FileStream(state,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                using(var r=new StreamReader(f,Utf8)){
                    bool? eap;
                    bool extended;
                    string issue;
                    bool? online=Decode(r.ReadToEnd(),out eap,out extended,out issue);
                    UdpIssue=issue;
                    Eap=eap;IdleExtended=extended;
                    return online;
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}catch(DecoderFallbackException){}
            return null;
        }
        private void Clean(){
            foreach(var path in new[]{cfg,state,binary})try{File.Delete(path);}catch(IOException){}catch(UnauthorizedAccessException){}
            try{Directory.Delete(folder,false);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
        private void CloseProcess(){
            if(job!=null){job.Dispose();job=null;}
            if(child!=null){
                try{if(!child.HasExited && !child.WaitForExit(350)){child.Kill();child.WaitForExit(1200);}}
                catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
                child.Dispose();child=null;
            }
        }
        // Only an explicit disconnect requests an EAP logoff on the same network.
        public bool Logoff(){
            CloseProcess();
            try{
                var start=new ProcessStartInfo(binary,"--config session.yml --logoff --no-log --no-update-check"){
                    UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=folder
                };
                using(var p=Process.Start(Npcap.Prepare(start))){
                    if(!p.WaitForExit(3000)){p.Kill();p.WaitForExit(1000);return false;}
                    return p.ExitCode==0;
                }
            }catch{return false;}
        }
        public void Dispose(){
            CloseProcess();Clean();
        }
    }

    // The child must never keep authenticating after a GUI crash.
    sealed class Job:IDisposable {
        [DllImport("kernel32.dll",SetLastError=true)]static extern IntPtr CreateJobObject(IntPtr security,string name);
        [DllImport("kernel32.dll",SetLastError=true)]static extern bool SetInformationJobObject(IntPtr job,int info,IntPtr buffer,uint size);
        [DllImport("kernel32.dll",SetLastError=true)]static extern bool AssignProcessToJobObject(IntPtr job,IntPtr process);
        [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr handle);
        IntPtr handle;
        public Job(){
            if(IntPtr.Size!=8)throw new PlatformNotSupportedException();
            handle=CreateJobObject(IntPtr.Zero,null);
            if(handle==IntPtr.Zero)throw new System.ComponentModel.Win32Exception();
            // JOBOBJECT_EXTENDED_LIMIT_INFORMATION on x64, JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE.
            byte[] bytes=new byte[144];
            Buffer.BlockCopy(BitConverter.GetBytes(0x2000),0,bytes,16,4);
            IntPtr mem=Marshal.AllocHGlobal(bytes.Length);
            try{
                Marshal.Copy(bytes,0,mem,bytes.Length);
                if(!SetInformationJobObject(handle,9,mem,(uint)bytes.Length))throw new System.ComponentModel.Win32Exception();
            }catch{Dispose();throw;}finally{Marshal.FreeHGlobal(mem);}
        }
        public void Assign(Process p){if(!AssignProcessToJobObject(handle,p.Handle))throw new System.ComponentModel.Win32Exception();}
        public void Dispose(){if(handle!=IntPtr.Zero){CloseHandle(handle);handle=IntPtr.Zero;}}
    }
}
