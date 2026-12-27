using System;
using System.Linq;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Web.Script.Serialization;

namespace Wired {
sealed class Settings {
    public int WaitSeconds=60;
    public string User="",Secret="",Card="",Network="";
    public bool Login,Remember,FixedServer;
}
sealed class Profile {
    internal readonly string Home, Link, Exe, Data;
    const string Tag="SCUT Wired 2.0";
    public Profile(string home,string startup,string exe) {
        Home=home;
        Data=Path.Combine(Home,"settings.dat");
        Exe=exe;
        Link=String.IsNullOrEmpty(startup)?null:Path.Combine(startup,"SCUT-Wired-2.lnk");
    }
    public static Profile Current() {
        return new Profile(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SCUT-Wired-2"),
            Environment.GetFolderPath(Environment.SpecialFolder.Startup),Application.ExecutablePath);
    }
    public static void Private(string dir) {
        var acl=new DirectorySecurity();
        acl.SetAccessRuleProtection(true,false);
        var owner=WindowsIdentity.GetCurrent().User;
        var flags=InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit;
        acl.AddAccessRule(new FileSystemAccessRule(owner,FileSystemRights.FullControl,flags,PropagationFlags.None,AccessControlType.Allow));
        acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null),FileSystemRights.FullControl,flags,PropagationFlags.None,AccessControlType.Allow));
        Directory.CreateDirectory(dir,acl);
        if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)throw new IOException("请使用当前 Windows 用户的本地文件夹。");
        Directory.SetAccessControl(dir,acl);
    }
    public static void Atomic(string path,byte[] bytes){
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllBytes(tmp,bytes);if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);}
        finally {if(File.Exists(tmp))File.Delete(tmp);}
    }
    static readonly byte[] Entropy=Encoding.UTF8.GetBytes("SCUT-Wired-v2.user-settings.1");
    public Settings Read() {
        if(!File.Exists(Data))return new Settings();
        if(new FileInfo(Data).Length>65536)throw new InvalidDataException();
        byte[] data=ProtectedData.Unprotect(File.ReadAllBytes(Data),Entropy,DataProtectionScope.CurrentUser);
        try{
            var s=new JavaScriptSerializer().Deserialize<Settings>(Encoding.UTF8.GetString(data));
            if(s==null||s.User==null||s.Secret==null||s.Card==null||s.Network==null)throw new InvalidDataException();
            if(!s.Remember){s.Secret="";s.Login=false;}
            if(s.WaitSeconds!=120 && s.WaitSeconds!=300)s.WaitSeconds=60;
            return s;
        }finally{Array.Clear(data,0,data.Length);}
    }
    public void Write(Settings s){
        if(s.Login && (!s.Remember||String.IsNullOrWhiteSpace(s.User)||s.Secret.Length==0||s.Network.Length!=64))throw new InvalidDataException("自动登录需要记住密码和有线网络配置。");
        var safe=new Settings{User=s.User,Secret=s.Remember?s.Secret:"",Card=s.Card,Network=s.Network,Remember=s.Remember,Login=s.Login,WaitSeconds=s.WaitSeconds,FixedServer=s.FixedServer};
        byte[] plain=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(safe));
        try{Atomic(Data,ProtectedData.Protect(plain,Entropy,DataProtectionScope.CurrentUser));}
        finally{Array.Clear(plain,0,plain.Length);}
    }
    dynamic OpenLink(){
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
        return shell.CreateShortcut(Link);
    }
    public bool Registered(){
        if(Link==null||!File.Exists(Link))return false;
        dynamic l=OpenLink();
        return (string)l.Description==Tag && (string)l.Arguments=="--login" &&
            String.Equals((string)l.TargetPath,Exe,StringComparison.OrdinalIgnoreCase);
    }
    public void Startup(bool active) {
        if(Link==null){if(active)throw new IOException("无法定位启动文件夹。");return;}
        if(!active&&!File.Exists(Link))return;
        if(File.Exists(Link)){
            dynamic old=OpenLink();
            if((string)old.Description!=Tag || (string)old.Arguments!="--login")throw new IOException("已有其他同名启动项。");
            if(!active){File.Delete(Link);return;}
        }
        if(active){
            Directory.CreateDirectory(Path.GetDirectoryName(Link));
            dynamic l=OpenLink();l.TargetPath=Exe;l.Arguments="--login";
            l.Description=Tag;l.WorkingDirectory=Path.GetDirectoryName(Exe);l.Save();
            if(!Registered())throw new IOException("无法保存启动快捷方式。");
        }
    }
    public void Save(Settings s){
        byte[] old=File.Exists(Data)?File.ReadAllBytes(Data):null;
        Write(s);
        try{Startup(s.Login);}catch{
            if(old==null)File.Delete(Data);else Atomic(Data,old);
            throw;
        }
    }
    public void Forget(){Startup(false);if(File.Exists(Data))File.Delete(Data);NetworkChange.ClearBackups(Home);}
}
static class Package {
    public const string FileName="drcom4scut-0.6.1-scut23-x64.zip";
    public const string Checksum="ad29f21ab5c0858f20b1c17f163b4b74b7e35720eb6a913077b470ac37e20b1b";
    const int Bound=8*1024*1024;
    static string Hash(byte[] b){using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(b)).Replace("-","").ToLowerInvariant();}
    public static string Digest(string text){return Hash(Encoding.UTF8.GetBytes(text));}
    public static byte[] Verify(byte[] b){
        if(b.Length>Bound || Hash(b)!=Checksum)throw new InvalidDataException("校验不符。请使用 2.6 随附的 2.3 核心 ZIP。");
        return b;
    }
    public static byte[] Read(string file){
        if(new FileInfo(file).Length>Bound)throw new InvalidDataException("请选 2.6 随附的 2.3 核心 ZIP。");
        return Verify(File.ReadAllBytes(file));
    }
    public static string Locate(string home){
        foreach(string dir in new[]{home,AppDomain.CurrentDomain.BaseDirectory}){
            string file=Path.Combine(dir,FileName);
            if(File.Exists(file)){try{Read(file);return file;}catch{}}
        }
        return null;
    }
    public static void Cache(string home,byte[] zip){Profile.Atomic(Path.Combine(home,FileName),Verify(zip));}
}
}
