using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.ServiceProcess;
using Microsoft.Win32;

namespace Wired {
// Read-only preflight. Listing adapters uses IP Helper and cannot prove Npcap is installed.
enum DriverState { Running, Unconfirmed, Missing, Incomplete, Conflict, Disabled, Stopped }

static class Npcap {
    internal const string Download="https://npcap.com/#download";
    const string Key=@"SYSTEM\CurrentControlSet\Services\npcap";
    static readonly string SystemDir=Environment.SystemDirectory;
    static readonly string NativeDir=Path.Combine(SystemDir,"Npcap");

    internal static bool CanLaunch(this DriverState state){
        return state==DriverState.Running||state==DriverState.Unconfirmed;
    }
    internal static string Title(this DriverState state){
        switch(state){
            case DriverState.Running:return "Npcap 正在运行";
            case DriverState.Unconfirmed:return "已检测到 Npcap";
            case DriverState.Missing:return "未检测到 Npcap";
            case DriverState.Disabled:return "Npcap 服务已禁用";
            case DriverState.Stopped:return "Npcap 尚未运行";
            case DriverState.Conflict:return "请检查兼容模式";
            default:return "Npcap 安装不完整";
        }
    }
    internal static string Detail(this DriverState state){
        switch(state){
            case DriverState.Running:return "驱动服务正在运行，运行库齐全。无需重复安装，可返回客户端选择有线网卡。";
            case DriverState.Unconfirmed:return "已找到驱动和运行库。当前无法确认服务状态，可以继续使用。";
            case DriverState.Missing:return "有线认证需要 Npcap 驱动。安装前无需填写校园网账号和密码。";
            case DriverState.Disabled:return "驱动服务已禁用。请联系电脑管理员确认设置后重新检测。";
            case DriverState.Stopped:return "已找到驱动，请稍后重新检测。如果仍未运行，请重启电脑或修复安装。";
            case DriverState.Conflict:return "发现旧版 WinPcap 或不匹配的运行库。请用官方安装程序修复并勾选兼容模式。";
            default:return "驱动、服务或运行库不完整。请等安装结束后重新检测，仍有问题时用官方安装程序修复。";
        }
    }

    // The SCM can deny queries to an ordinary user even on a working installation.
    // Distinguish "unknown" from an explicit stopped/absent result.
    static bool? Running(ref bool? registered){
        try{
            using(var controller=new ServiceController("npcap")){
                var status=controller.Status;
                registered=true;
                return status==ServiceControllerStatus.Running;
            }
        }catch(InvalidOperationException e){
            var error=e.InnerException as Win32Exception;
            if(error!=null&&error.NativeErrorCode==1060)registered=false;
        }catch(Win32Exception e){if(e.NativeErrorCode==1060)registered=false;}
        catch(UnauthorizedAccessException){}catch(SecurityException){}
        return null;
    }
    static bool LegacyPacket(string file){
        try{
            string product=FileVersionInfo.GetVersionInfo(file).ProductName;
            return product!=null&&product.IndexOf("WinPcap",StringComparison.OrdinalIgnoreCase)>=0;
        }catch(IOException){}catch(Win32Exception){}catch(UnauthorizedAccessException){}catch(SecurityException){}
        return false;
    }
    internal static DriverState Detect(){
        bool? registered=null;
        bool disabled=false;
        try{
            using(var driver=Registry.LocalMachine.OpenSubKey(Key)){
                registered=driver!=null;
                disabled=driver!=null&&Object.Equals(driver.GetValue("Start"),4);
            }
        }catch(SecurityException){}catch(UnauthorizedAccessException){}catch(IOException){}
        bool? running=Running(ref registered);
        string packet=Path.Combine(SystemDir,"Packet.dll");
        bool sysPacket=File.Exists(packet),sysPcap=File.Exists(Path.Combine(SystemDir,"wpcap.dll"));
        bool native=File.Exists(Path.Combine(NativeDir,"Packet.dll"))&&File.Exists(Path.Combine(NativeDir,"wpcap.dll"));
        bool driverFile=File.Exists(Path.Combine(SystemDir,@"drivers\npcap.sys"));
        bool conflict=sysPacket!=sysPcap || (sysPacket&&LegacyPacket(packet));
        return Classify(registered,running,disabled,driverFile,native,sysPacket&&sysPcap,conflict);
    }
    internal static DriverState Classify(bool? registered,bool? running,bool disabled,
                                          bool driverFile,bool native,bool compatible,bool conflict){
        if(!driverFile && registered!=true && !native)return DriverState.Missing;
        if(registered==false||!driverFile)return DriverState.Incomplete;
        if(disabled)return DriverState.Disabled;
        if(conflict)return DriverState.Conflict;
        if(!native&&!compatible)return DriverState.Incomplete;
        if(running==false)return DriverState.Stopped;
        return running==true?DriverState.Running:DriverState.Unconfirmed;
    }

    // The GNU build imports wpcap.dll before Rust main(). Support a native-only install
    // in the child process, without changing the desktop client's or the system's PATH.
    internal static ProcessStartInfo Prepare(ProcessStartInfo start){
        start.EnvironmentVariables["PATH"]=NativeDir+Path.PathSeparator+SystemDir;
        return start;
    }
}
}
