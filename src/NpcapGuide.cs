using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace Wired {
sealed class NpcapGuide:Form {
    readonly Func<DriverState> probe;
    readonly Label title,detail,feedback,first,second,third,tip;
    readonly Button open,back;
    readonly Panel steps,ready;
    bool shown;
    internal DriverState State {get;private set;}

    internal NpcapGuide(DriverState initial,Func<DriverState> detect){
        probe=detect;
        Text="华工有线  ·  Npcap 检测";
        AutoScaleMode=AutoScaleMode.None;
        FormBorderStyle=FormBorderStyle.FixedDialog;
        StartPosition=FormStartPosition.CenterParent;
        ShowInTaskbar=false;MaximizeBox=false;MinimizeBox=false;ShowIcon=false;
        ClientSize=new Size(546,334);BackColor=Ui.Paper;ForeColor=Ui.Ink;Font=Ui.Font(10);
        title=Ui.Label(this,"",22,12,502,38,15,true);
        detail=Ui.Label(this,"",23,52,500,43,10);
        steps=Ui.Panel(this,22,106,502,128);
        first=Ui.Label(steps,"",14,7,475,29,10,true);
        second=Ui.Label(steps,"",14,36,475,28);
        third=Ui.Label(steps,"",14,64,475,28);
        tip=Ui.Label(steps,"",14,93,475,26,9,false,Ui.Muted);
        ready=Ui.Panel(this,22,106,502,128);
        Ui.Label(ready,"无需重复安装",16,13,464,30,11,true,Ui.Sea);
        Ui.Label(ready,"返回后选择接网线的以太网卡，点击「离线自检」。",16,48,468,30);
        Ui.Label(ready,"本次检查未登录校园网，也未测试实际收发权限。",16,82,468,30,9,false,Ui.Muted);
        feedback=Ui.Label(this,"",22,240,502,28,9,false,Ui.Muted);
        open=Ui.Button(this,"打开 Npcap 官网",22,279,177,38,OpenOfficial,true);
        Ui.Button(this,"重新检测",260,279,122,38,Recheck);
        back=Ui.Button(this,"稍后再说",394,279,130,38,Close);
        CancelButton=back;
        ShowState(initial,false);
        Shown+=delegate{shown=true;};
        Activated+=delegate{if(shown&&!State.CanLaunch())Recheck();};
    }
    internal void Recheck(){ShowState(probe(),true);}
    void ShowState(DriverState state,bool checkedAgain){
        State=state;
        bool ok=state.CanLaunch();
        bool service=state==DriverState.Disabled||state==DriverState.Stopped;
        title.Text=state.Title();title.ForeColor=ok?Ui.Sea:Color.FromArgb(155,74,17);
        detail.Text=state.Detail();
        ready.Visible=ok;steps.Visible=!ok;open.Visible=!ok&&state!=DriverState.Disabled;
        if(service){
            first.Text="已找到 Npcap 文件，暂时无法使用驱动服务。";
            second.Text=state==DriverState.Disabled?"请让管理员检查 npcap 服务是否允许启动。":"刚完成安装或刚开机时，驱动可能还在启动。";
            third.Text="服务恢复后，点击「重新检测」，再手动连接。";
            tip.Text="客户端不会自行修改服务设置或请求管理员权限。";
        }else{
            first.Text="1   打开官网，选择第一行带 installer 的安装程序。";
            second.Text="2   运行安装程序，保留 WinPcap API 兼容模式。";
            third.Text="3   安装结束后返回这里，点击「重新检测」。";
            tip.Text="暂时没网？可用手机热点，或从其他电脑拷贝安装程序。";
        }
        feedback.Text=(checkedAgain?"已重新检测  "+DateTime.Now.ToString("HH:mm:ss")+"     ":"")+
            (ok?"本机检测完成":service?"认证已暂停":Npcap.Download);
        back.Text=ok?"返回客户端":"稍后再说";
        back.BackColor=ok?Ui.Sea:Color.White;back.ForeColor=ok?Color.White:Ui.Ink;
        AcceptButton=ok?back:null;
    }
    void OpenOfficial(){
        if(State.CanLaunch())return;
        try{
            using(Process.Start(new ProcessStartInfo(Npcap.Download){UseShellExecute=true})){}
        }catch(Win32Exception){BrowserError();}
        catch(InvalidOperationException){BrowserError();}
        catch(System.Security.SecurityException){BrowserError();}
    }
    void BrowserError(){Ui.Info(this,"无法打开默认浏览器，请手动访问 "+Npcap.Download);}
}
}
