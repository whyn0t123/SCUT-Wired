using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Wired {
sealed class NetworkGuide:Form {
    readonly string home;
    readonly Func<WiredNetwork> read;
    readonly bool connected;
    readonly Panel macPage,ipPage;
    readonly Label adapter,mac,macHint,tip,maskHint;
    readonly Label[] live=new Label[6],comparison=new Label[6];
    readonly TextBox[] boxes=new TextBox[6];
    readonly Button copy,copyBare,macTab,ipTab,apply,restore,manual;
    readonly Color amber=Color.FromArgb(155,73,15);
    WiredNetwork current;
    bool busy,ready;

    internal NetworkGuide(string profile,string id,bool active,Func<WiredNetwork> reader=null){
        home=profile;connected=active;
        read=reader??delegate{
            try{return WiredNetwork.Read(id);}
            catch{
                var n=Nic.Read().FirstOrDefault(x=>x.Id==id);
                if(n==null)return null;
                return new WiredNetwork{Id=n.Id,Name=n.Name,Description=n.Description,Mac=Campus.Mac(n.Mac),Up=n.Up};
            }
        };
        SuspendLayout();
        Text="华工有线  ·  配网向导";
        AutoScaleMode=AutoScaleMode.None;FormBorderStyle=FormBorderStyle.FixedDialog;
        StartPosition=FormStartPosition.CenterParent;
        ShowInTaskbar=false;MaximizeBox=false;MinimizeBox=false;ShowIcon=false;
        ClientSize=new Size(764,579);BackColor=Ui.Paper;ForeColor=Ui.Ink;Font=Ui.Font(10);
        macTab=Ui.Button(this,"1   获取并登记 MAC",20,16,195,37,()=>Page(false));
        ipTab=Ui.Button(this,"2   设置 IP 和 DNS",224,16,187,37,()=>Page(true));
        Ui.Button(this,"打开学校营业厅",476,16,150,37,OpenPortal);
        Ui.Button(this,"重新读取",636,16,108,37,Reload);
        adapter=Ui.Label(this,"",22,61,720,30,9.6f,true,Ui.Muted);
        macPage=Ui.Panel(this,20,99,724,414);
        Ui.Label(macPage,"本机有线 MAC 地址",22,16,330,30,12,true);
        mac=Ui.Label(macPage,"",20,46,353,58,20,true,Ui.Sea);
        copy=Ui.Button(macPage,"复制 MAC",411,54,133,39,()=>Copy(false),true);
        copyBare=Ui.Button(macPage,"复制无分隔符",553,54,148,39,()=>Copy(true));
        macHint=Ui.Label(macPage,"",22,106,682,31,9.5f,false,Ui.Muted);
        Ui.Label(macPage,"先登记设备，再获取学校分配的 IP",22,155,674,31,11.5f,true);
        Ui.Label(macPage,"①  核对上方网卡。用 USB 转网口或扩展坞时，请插入实际使用的设备。",22,190,676,27);
        Ui.Label(macPage,"②  复制 MAC，打开学校网上营业厅，在新开网或更换 MAC 业务中填入并提交。",22,217,676,27);
        Ui.Label(macPage,"③  业务办结后，进入「快捷通道 → 个人信息」核对 MAC，并查看 IP、掩码、网关和 DNS。",22,244,684,27);
        Ui.Label(macPage,"如何手动查 MAC",22,295,306,27,11,true);
        Ui.Label(macPage,"按 Win + R，输入 cmd 并回车，执行 ipconfig /all。在对应的「以太网适配器」下找「物理地址」。",22,326,680,28,9.5f);
        Ui.Label(macPage,"也可按 Win + R，输入 ncpa.cpl，双击已连接的以太网 → 详细信息 → 物理地址。",22,354,680,27,9.5f);
        Ui.Label(macPage,"请勿使用 Wi-Fi、蓝牙、VPN 或虚拟网卡的地址。尚未联网时，可用手机登录营业厅。",22,380,680,26,9,false,Ui.Muted);
        ipPage=Ui.Panel(this,20,99,724,414);
        Ui.Label(ipPage,"营业厅  /  快捷通道 → 个人信息",18,9,397,36,11.5f,true);
        Ui.Button(ipPage,"粘贴网络参数",438,11,141,32,PasteFields);
        Ui.Button(ipPage,"清空输入",588,11,117,32,ClearFields);
        Ui.Label(ipPage,"复制从「IP地址」所在行到「备DNS」的表格，或逐项输入。仅核对登记的 MAC，不修改本机 MAC。",19,49,689,24,9,false,Ui.Muted);
        string[] heads={"栏目","本机当前值","学校分配 / 登记值","对照"};
        int[] xs={19,140,342,573};
        for(int i=0;i<heads.Length;i++)Ui.Label(ipPage,heads[i],xs[i],80,i==0?105:161,24,9,true,Ui.Muted);
        for(int i=0;i<6;i++){
            int y=108+i*34;
            Ui.Label(ipPage,Campus.Labels[i],19,y,114,28,10,true);
            live[i]=Ui.Label(ipPage,"",140,y,195,28,10);
            var box=new TextBox{Bounds=new Rectangle(342,y+1,210,27),BorderStyle=BorderStyle.FixedSingle,
                Font=Ui.Font(10),MaxLength=24,AccessibleName="营业厅 "+Campus.Labels[i]};
            ipPage.Controls.Add(box);boxes[i]=box;
            box.TextChanged+=delegate{if(ready)CompareFields();};
            comparison[i]=Ui.Label(ipPage,"",573,y,135,28,9.3f,true,Ui.Muted);
        }
        maskHint=Ui.Label(ipPage,"",19,312,684,25,9,false,Ui.Muted);
        tip=Ui.Label(ipPage,"",19,337,684,42,9.5f,true,amber);
        Ui.Label(ipPage,"自动写入会请求管理员确认，可能短暂断网。原 IPv4 和 DNS 模式保存在本机，可在下方恢复。",19,381,689,24,9,false,Ui.Muted);
        manual=Ui.Button(this,"手动设置…",20,527,135,36,Manual);
        restore=Ui.Button(this,"恢复原配置…",165,527,143,36,()=>Change(true));
        apply=Ui.Button(this,"自动写入…",455,527,155,36,()=>Change(false),true);
        Ui.Button(this,"返回主界面",620,527,124,36,Close);
        var next=Ui.Button(this,"已登记，下一步",455,527,155,36,()=>Page(true),true);
        var help=Ui.Label(this,"本机自动读取，无需先安装 Npcap。",21,529,421,31,9,false,Ui.Muted);
        macPage.VisibleChanged+=delegate{next.Visible=help.Visible=macPage.Visible;};
        CancelButton=null;
        FormClosing+=delegate(object sender,FormClosingEventArgs e){if(busy&&e.CloseReason==CloseReason.UserClosing)e.Cancel=true;};
        ready=true;Page(false);ResumeLayout(false);
        Activated+=delegate{if(!busy)Reload();};
    }
    void Page(bool ip){
        macPage.Visible=!ip;ipPage.Visible=ip;
        manual.Visible=apply.Visible=restore.Visible=ip;
        macTab.BackColor=ip?Color.White:Ui.Sea;macTab.ForeColor=ip?Ui.Ink:Color.White;
        ipTab.BackColor=ip?Ui.Sea:Color.White;ipTab.ForeColor=ip?Color.White:Ui.Ink;
        Reload();
    }
    void Reload(){
        try{current=read();}catch{current=null;}
        var n=current;
        adapter.Text=n==null?"尚未找到所选有线网卡，请返回主界面刷新并选择网卡。":
            n.Name+"  /  "+n.Description+"    ·    "+(n.Up?"网线已连接":"网线未连接")+(n.Index<=0?"":"    ·    "+(n.Dhcp?"自动获取 IP":"手动 IP"));
        string value=n==null?"":Campus.Mac(n.Mac);
        mac.Text=value==""?"暂未读取到 MAC":value.Replace('-',':');
        copy.Enabled=copyBare.Enabled=value!="";
        macHint.Text=value==""?"请连接有线网卡再点「重新读取」，也可按下方步骤手动查看。":
            "如营业厅要求 12 位字符，选「复制无分隔符」。换用其他网卡时，物理地址可能改变。";
        CompareFields();
    }
    void Copy(bool compact){
        var prior=current;Reload();
        if(current==null||prior==null||prior.Mac!=current.Mac||!copy.Enabled){Ui.Info(this,"网卡信息有变化，请重新核对。");return;}
        try{
            Clipboard.SetText(compact?current.Mac.Replace("-",""):current.Mac.Replace('-',':'));
            macHint.Text="已复制到剪贴板，请在学校营业厅办理业务时粘贴。";
        }catch{Ui.Info(this,"剪贴板暂不可用，请稍后重试。");}
    }
    void OpenPortal(){
        try{using(Process.Start(new ProcessStartInfo(Campus.Portal){UseShellExecute=true})){}}
        catch{Ui.Info(this,"请手动打开学校网上营业厅\n"+Campus.Portal);}
    }
    void PasteFields(){
        string[] values=null;
        try{values=Campus.ParseTable(Clipboard.GetText());}catch{}
        if(values==null){Ui.Info(this,"未识别完整的网络参数。请复制包含字段名和数值的表格文字，或逐项填写。无需粘贴截图、账号或密码。");return;}
        SetFields(values);
    }
    void ClearFields(){SetFields(new string[6]);}
    void SetFields(string[] values){
        ready=false;
        for(int i=0;i<6;i++)boxes[i].Text=values[i]??"";
        ready=true;CompareFields();
    }
    string[] Input(){return boxes.Select(b=>b.Text.Trim()).ToArray();}
    static IpPlan Plan(string[] v){return new IpPlan(v[1],v[2],v[3],v[4],v[5]);}
    internal static string CheckInput(WiredNetwork n,string[] v){
        if(n==null||Campus.Mac(n.Mac)=="")return "请先在主界面选择有线网卡。";
        if(Campus.Mac(v[0])=="")return "请先填写营业厅已登记的 MAC 地址，确认学生账号绑定的设备。";
        if(Campus.Mac(v[0])!=Campus.Mac(n.Mac))return "登记 MAC 与本机不一致，请核对网卡，或在营业厅办理更换 MAC，等业务完成后再配置。";
        return Campus.Check(v[1],v[2],v[3],v[4],v[5]);
    }
    void CompareFields(){
        var n=current;
        var v=Input();
        var local=n==null?new string[6]:n.Fields;
        for(int i=0;i<6;i++){
            string here=local[i]??"";
            live[i].Text=here==""?"—":here;
            string item=i==0?Campus.Mac(v[i]):v[i];
            bool equal=here!=""&&item==here;
            bool valid=i==0?item!="":i==2?Campus.Prefix(item)>0:Campus.Address(item);
            comparison[i].Text=v[i]==""?(i==5?"选填":"待填写"):!valid?"请核对格式":equal?"一致":i==0?"登记不符":"待更新";
            comparison[i].ForeColor=v[i]==""?Ui.Muted:!valid||i==0&&!equal?amber:equal?Ui.Sea:Ui.Blue;
        }
        int prefix=Campus.Prefix(v[2]);
        maskHint.Text=prefix>0?"对应的子网前缀长度为 "+prefix+"。系统若显示「子网掩码」，仍填完整掩码。":
            "主 DNS 对应首选 DNS，备 DNS 对应备用 DNS。学校未提供备用项时可留空。";
        string reason=CheckInput(n,v);
        string gate=connected?"请先在主界面断开连接，再配置网卡。":IpPlan.Block(n);
        bool extra=n!=null&&!n.AutoDns&&n.MoreDns.Length>0;
        bool same=reason==""&&(Plan(v).Matches(n)||extra&&Plan(v).SameAddress(n)&&n.Dns1==v[4]&&n.Dns2==v[5]);
        apply.Enabled=gate==""&&reason==""&&!same;
        manual.Enabled=!connected;
        restore.Enabled=gate==""&&NetworkChange.HasBackup(home,n);
        tip.Text=connected?gate:reason!=""?reason:gate!=""?gate:
            same?(extra?"学校参数已匹配。保留其余 DNS，无需写入。":"当前设置与填写的学校参数一致。"):
            extra?"本机另有 "+n.MoreDns.Length+" 项 DNS。写入将替换整份列表，请在确认窗口核对全部地址。":
            "格式与登记 MAC 核对通过。请再次确认参数属于本人，再选择手动设置或自动写入。";
        tip.ForeColor=reason==""&&gate==""&&(!extra||same)?Ui.Sea:amber;
    }
    void Manual(){
        if(connected)return;
        var values=Input();
        var n=current;
        string name=n==null?"实际接网线的以太网":n.Name;
        string steps="1. 先记下原来的 IP 和 DNS 设置，方便恢复。\n\n"+
            "2. 在「网络连接」里右键 “"+name+"” → 属性。双击「Internet 协议版本 4 (TCP/IPv4)」。\n\n"+
            "3. 选「使用下面的 IP 地址」，依次填写学校的 IP 地址、掩码、默认网关。\n\n"+
            "4. 选「使用下面的 DNS 服务器地址」，主 DNS 填首选，备 DNS 填备用。没有备用值可留空。\n\n"+
            "5. 点「确定」并关闭属性窗口，回到向导点「重新读取」核对。修改可能短暂断网。\n\n"+
            (CheckInput(n,values)==""?"已填写的参数\n"+Plan(values).Summary()+"\n\n":"请以营业厅「个人信息」为准。\n\n")+
            "现在打开 Windows 网络连接窗口吗？";
        if(MessageBox.Show(this,steps,"手动设置 IPv4 和 DNS",MessageBoxButtons.YesNo,MessageBoxIcon.Information)!=DialogResult.Yes)return;
        try{
            using(Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"control.exe"),"ncpa.cpl"){
                UseShellExecute=false,WorkingDirectory=Environment.SystemDirectory})){}
        }catch{Ui.Info(this,"请按 Win + R，输入 ncpa.cpl 并回车。");}
    }
    async void Change(bool reverting){
        if(busy||connected)return;
        var previous=current;Reload();
        var n=current;
        if(!NetworkChange.Unchanged(previous,n)){Ui.Info(this,"当前网卡或参数有变化，请重新核对。");return;}
        var values=Input();
        if(!reverting&&CheckInput(n,values)!=""){Ui.Info(this,CheckInput(n,values));return;}
        if(Session.Conflict()){Ui.Info(this,"请先断开并退出其他校园网认证程序。");return;}
        ChangeResult result;
        try{
            var target=reverting?NetworkChange.ReadBackup(home,n):Plan(values);
            if(target.Matches(n)){Ui.Info(this,"当前配置已经一致，无需修改。");return;}
            if(!reverting)NetworkChange.SaveFirst(home,n);
            string request=NetworkChange.Request(n,target,reverting);
            busy=true;Enabled=false;UseWaitCursor=true;
            result=await Task.Run(()=>NetworkChange.Start(request));
        }catch{Ui.Info(this,"无法准备或校验本机备份，请核对设置目录和网卡，或使用手动设置。");return;}
        finally{busy=false;Enabled=true;UseWaitCursor=false;}
        Reload();
        string msg;
        switch(result){
            case ChangeResult.Success:msg=reverting?"已恢复原配置。自动获取地址可能需要一些时间。":"已写入并核对 IPv4 和 DNS。返回主界面后请手动连接校园网。";break;
            case ChangeResult.Cancelled:msg="已取消，未更改网卡。";break;
            case ChangeResult.Stale:msg="网卡、权限、连接状态或原设置有变化，操作已停止。请重新核对。";break;
            case ChangeResult.Restored:msg="未能完成设置，已回退到操作前的配置。";break;
            case ChangeResult.RecoveryNeeded:msg="未能确认恢复结果，请重新读取并检查 Windows 网络设置，必要时手动恢复。";break;
            default:msg="无法完成操作。请使用同一 Windows 账户确认管理员权限，或选择手动设置。";break;
        }
        Ui.Info(this,msg);
    }
#if CHECKS
    internal void PreviewIp(string[] fields){Page(true);SetFields(fields);}
    internal bool CanWrite {get{return apply.Enabled;}}
#endif
}
}
