using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Wired {
sealed class DiagnosticView:Form {
    readonly DiagnosticLog log;
    readonly ComboBox history;
    readonly Label title,reason,advice,stamp;
    readonly Label[] values=new Label[Diagnosis.Labels.Length];
    readonly Button copy;
    readonly CheckBox monitor;
    readonly Color amber=Color.FromArgb(153,79,10);
    Incident top;
    Diagnosis displayed;
    bool rendering;
    internal DiagnosticView(DiagnosticLog findings,LinkProbe probe,Action<bool> setProbe,Action mark){
        log=findings;
        SuspendLayout();
        Text="华工有线  ·  自动诊断";
        StartPosition=FormStartPosition.CenterParent;FormBorderStyle=FormBorderStyle.FixedDialog;
        AutoScaleMode=AutoScaleMode.None;MaximizeBox=false;MinimizeBox=false;ShowIcon=false;ShowInTaskbar=false;
        ClientSize=new Size(744,586);BackColor=Ui.Paper;Font=Ui.Font(10);
        Ui.Label(this,"故障诊断",22,12,136,38,15,true);
        history=new ComboBox{Bounds=new Rectangle(193,17,387,30),Font=Ui.Font(10),DropDownStyle=ComboBoxStyle.DropDownList,
            AccessibleName="实时诊断与最近异常"};
        Controls.Add(history);
        history.SelectedIndexChanged+=delegate{if(!rendering)RefreshStatus();};
        Ui.Button(this,"标记卡顿",596,13,128,34,delegate{mark();RefreshStatus();if(history.Items.Count>1)history.SelectedIndex=1;});
        var summary=Ui.Panel(this,20,63,704,153);
        title=Ui.Label(summary,"正在读取状态",18,9,532,35,14,true,Ui.Sea);
        stamp=Ui.Label(summary,"",550,11,135,30,9,false,Ui.Muted);stamp.TextAlign=ContentAlignment.MiddleRight;
        Ui.Label(summary,"依据",18,48,66,40,10,true,Ui.Muted);
        Ui.Label(summary,"建议",18,95,66,44,10,true,Ui.Sea);
        reason=Ui.Label(summary,"",87,46,596,44,10);
        advice=Ui.Label(summary,"",87,92,596,50,10);
        var rows=Ui.Panel(this,20,226,704,221);
        for(int i=0;i<values.Length;i++){
            int y=5+i*30;
            Ui.Label(rows,Diagnosis.Labels[i],18,y,113,30,9.7f,true,Ui.Muted);
            values[i]=Ui.Label(rows,"—",137,y,553,30,9.7f);
        }
        monitor=new CheckBox{Text="开启网关延迟与认证域名监测",Checked=probe.Enabled,Bounds=new Rectangle(23,454,302,29),
            Font=Ui.Font(10,true),ForeColor=Ui.Ink};
        Controls.Add(monitor);
        Ui.Label(this,"仅本次运行有效，可关闭窗口在托盘继续监测。",325,454,399,29,9,false,Ui.Muted);
        Ui.Label(this,"开启后约每 3 秒 ping 所选网关，每 30 秒用系统 DNS 查询 s.scut.edu.cn。网关不回应不代表断网。",21,483,709,32,9,false,Ui.Muted);
        Ui.Label(this,"默认只分析本机状态，不会改配置或触发重连。",20,527,390,36,9,false,Ui.Muted);
        copy=Ui.Button(this,"复制诊断",439,527,133,37,Copy,true);
        Ui.Button(this,"关闭",586,527,138,37,Close);
        monitor.CheckedChanged+=delegate{
            history.SelectedIndex=0;
            setProbe(monitor.Checked);RefreshStatus();
        };
        FormClosed+=delegate{displayed=null;};
        ResumeLayout(false);RefreshStatus();
    }
    internal void RefreshStatus(){
        if(rendering||IsDisposed)return;
        var latest=log.Items.FirstOrDefault();
        if(history.Items.Count==0||top!=latest){
            var old=history.SelectedItem as Incident;
            rendering=true;history.BeginUpdate();
            try{
                top=latest;history.Items.Clear();history.Items.Add("实时诊断  ·  查看最近异常请展开");
                foreach(var item in log.Items)history.Items.Add(item);
                history.SelectedIndex=old!=null&&log.Items.Contains(old)?1+log.Items.IndexOf(old):0;
            }finally{history.EndUpdate();rendering=false;}
        }
        var saved=history.SelectedItem as Incident;
        var d=saved==null?log.Current:saved.Finding;
        copy.Enabled=d!=null;
        if(d==null)return;
        stamp.Text=(saved==null?"实时  ":"快照  ")+d.At.ToString("HH:mm:ss");
        if(d==displayed)return;
        displayed=d;
        title.Text=d.Title;title.ForeColor=d.Level==0?Ui.Sea:amber;
        reason.Text=d.Reason;advice.Text=d.Advice;
        for(int i=0;i<values.Length;i++)values[i].Text=d.Rows[i];
    }
    void Copy(){
        if(displayed==null)return;
        try{Clipboard.SetText(displayed.Text());Ui.Info(this,"已复制这次诊断的时间、判断、建议和各项状态。");}
        catch{Ui.Info(this,"剪贴板暂时不可用，请稍后再试。");}
    }
#if CHECKS
    internal void SelectSnapshot(int index){history.SelectedIndex=index;}
    internal string ShownTitle{get{return title.Text;}}
    internal bool Fits(){
        return new[]{title,reason,advice}.Concat(values).All(l=>{
            var size=TextRenderer.MeasureText(l.Text,l.Font,new Size(l.Width,1000),TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix);
            return size.Height<=l.Height;
        });
    }
#endif
}
}
