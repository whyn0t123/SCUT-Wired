using System;
using System.Drawing;
using System.Windows.Forms;
using System.Linq;
using System.IO;
using System.Text;
using System.Diagnostics;
using System.Collections.Generic;
using System.Threading.Tasks;
using Timer=System.Windows.Forms.Timer;

namespace Wired {
sealed class Dashboard:Form {
    readonly Profile profile;
    readonly bool preview;
    readonly Session session;
    readonly Func<DriverState> detectDriver;
    DriverState driver;
    readonly Timer timer=new Timer{Interval=1000};
    readonly List<Sample> data=new List<Sample>();
    readonly List<Entry> timeline=new List<Entry>();
    PauseDetector detector=new PauseDetector();
    DiagnosticLog diagnostics=new DiagnosticLog();
    readonly LinkProbe probe=new LinkProbe();
    DiagnosticView diagnosticView;
    Button diagnosisButton;
    bool packageReady,otherClient;
    DriverState? sampledDriver;
    long nextLocal;
    int localVersion,launchedVersion;
    Task<Tuple<DriverState,bool,bool>> local;
    readonly Stopwatch elapsed=Stopwatch.StartNew();
    Nic previous;
    long last;
    Icon mainIcon;
    NotifyIcon tray;
    ToolStripItem trayStop;
    ContextMenuStrip menu;
    Button run,save,clear,rescan,manager,verify,driverButton,networkButton;
    Label badge,note,speed,down,up,duration,coreLabel,drive;
    ComboBox adapter;
    ComboBox timing;
    static readonly int[] Delays={60,120,300};
    TextBox username,secret;
    CheckBox remember,login,fixedServer;
    ListBox events;
    Plot plot;
    bool quitting,hiddenStartup,busy,refreshing;
    string selected="",savedNetwork="";
    string journal;
    bool showNotice;
    readonly Color warn=Color.FromArgb(158,80,20);
    static string Rate(long v){
        if(v>=1048576)return (v/1048576.0).ToString("0.00")+" MB/s";
        if(v>=1024)return (v/1024.0).ToString("0.0")+" KB/s";
        return v+" B/s";
    }
    public Dashboard(Profile p,bool autorun,bool test,Func<DriverState> probe=null){
        profile=p;preview=test;journal=Path.Combine(p.Home,"events.txt");
        detectDriver=probe??Npcap.Detect;
        session=new Session(p,Record,RefreshDriver);
        Build();
        if(!test)InitTray();
        Settings s;
        try{s=p.Read();}
        catch{s=new Settings();Record("读取设置失败，请检查后重新保存。");}
        username.Text=s.User;secret.Text=s.Secret;remember.Checked=s.Remember;fixedServer.Checked=s.FixedServer;
        timing.SelectedIndex=Math.Max(0,Array.IndexOf(Delays,s.WaitSeconds));
        savedNetwork=s.Network;selected=s.Card;
        try{login.Checked=s.Login&&p.Registered();}catch{Record("无法读取自启动快捷方式。");}
        RefreshCards();
        UpdatePackage();
        bool setup=String.IsNullOrEmpty(s.Card)&&(adapter.SelectedItem==null||((Nic)adapter.SelectedItem).Binding==null);
        if(setup&&!test)Shown+=delegate{ShowNetwork();};
        if(!RefreshDriver().CanLaunch()){
            Record(driver.Title()+"，已暂停认证。");
            if(!test&&!setup)Shown+=delegate{if(!driver.CanLaunch())ShowDriver();};
        }else if(autorun&&login.Checked){
            try{session.Start(s,false);hiddenStartup=true;}catch{Record("自动连接配置不完整，请重新保存。");}
        }
        if(!session.Active && packageReady)Record("华工有线 2.7 · 已核对 2.3 核心");
        if(!test){
            timer.Tick+=delegate{Poll();};timer.Start();
            Poll();
        }else{Render();}
        FormClosing+=delegate(object sender,FormClosingEventArgs e){
            if(e.CloseReason==CloseReason.UserClosing&&!quitting&&!preview){e.Cancel=true;ToTray();}
        };
        Resize+=delegate{if(!preview&&WindowState==FormWindowState.Minimized)ToTray();};
    }
    protected override void SetVisibleCore(bool value){
        if(hiddenStartup&&value){hiddenStartup=false;if(!IsHandleCreated)CreateHandle();base.SetVisibleCore(false);return;}
        base.SetVisibleCore(value);
    }
    internal bool WaitingHidden { get { return !Visible && session.Active && !session.Online; } }
    void ToTray(){
        Hide();
        if(!showNotice){Balloon("仍在托盘运行。双击图标可返回，右键可退出。");showNotice=true;}
    }
    public void Reveal(){
        hiddenStartup=false;Show();WindowState=FormWindowState.Normal;Activate();
    }
    void Balloon(string text){
        if(tray!=null)tray.ShowBalloonTip(4000,"华工有线",text,ToolTipIcon.Info);
    }
    void InitTray(){
        menu=new ContextMenuStrip();
        menu.Items.Add("打开华工有线",null,delegate{Reveal();});
        menu.Items.Add("自动诊断",null,delegate{Reveal();ShowDiagnosis();});
        menu.Items.Add("标记刚才的卡顿",null,delegate{Mark();});
        trayStop=menu.Items.Add("断开连接",null,delegate{if(session.Active)Toggle();});
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出程序",null,delegate{ExitApp();});
        tray=new NotifyIcon{Icon=mainIcon,Text="华工有线",ContextMenuStrip=menu,Visible=true};
        tray.DoubleClick+=delegate{Reveal();};tray.BalloonTipClicked+=delegate{Reveal();};
    }
    void ExitApp(){
        if(busy)return;
        quitting=true;Close();
    }
    protected override void Dispose(bool disposing){
        if(disposing&&timer!=null){
            timer.Stop();timer.Dispose();
            if(tray!=null){tray.Visible=false;tray.Dispose();}
            if(menu!=null)menu.Dispose();
            if(session!=null)session.Dispose();
        }
        base.Dispose(disposing);
        if(disposing&&mainIcon!=null){mainIcon.Dispose();mainIcon=null;}
    }
    TextBox Field(Panel parent,int y,bool masked){
        var t=new TextBox{Location=new Point(20,y),Width=290,Font=Ui.Font(11),UseSystemPasswordChar=masked,
            MaxLength=masked?512:256,BorderStyle=BorderStyle.FixedSingle};
        parent.Controls.Add(t);return t;
    }
    CheckBox Option(Panel p,string text,int y){
        var c=new CheckBox{Text=text,Bounds=new Rectangle(20,y,290,26),ForeColor=Ui.Ink,Font=Ui.Font(9.7f)};
        p.Controls.Add(c);return c;
    }
    void Build(){
        SuspendLayout();
        AutoScaleMode=AutoScaleMode.None;
        Text="华工有线  2.7  ·  测试版";StartPosition=FormStartPosition.CenterScreen;
        mainIcon=Icon.ExtractAssociatedIcon(Application.ExecutablePath)??(Icon)SystemIcons.Application.Clone();
        Icon=mainIcon;BackColor=Ui.Paper;Font=Ui.Font(10);ForeColor=Ui.Ink;
        MaximizeBox=false;FormBorderStyle=FormBorderStyle.FixedSingle;
        ClientSize=new Size(856,592);
        var icon=new PictureBox{Image=mainIcon.ToBitmap(),SizeMode=PictureBoxSizeMode.Zoom,Bounds=new Rectangle(22,17,35,35)};
        Controls.Add(icon);
        Ui.Label(this,"华工有线",66,11,130,44,17,true);
        Ui.Label(this,"SCUT  /  2.7  测试版",196,19,167,32,9,true,Ui.Sea);
        coreLabel=Ui.Label(this,"",370,17,230,34,9,false,Ui.Muted);
        coreLabel.TextAlign=ContentAlignment.MiddleRight;
        manager=Ui.Button(this,"管理核心",615,17,105,34,ManageCore);
        Ui.Button(this,"退出程序",730,17,104,34,ExitApp);

        var left=Ui.Panel(this,22,68,330,476);
        Ui.Label(left,"校园网登录",20,12,110,38,13,true);
        networkButton=Ui.Button(left,"配网向导",126,16,85,30,ShowNetwork);
        networkButton.Font=Ui.Font(9,true);
        networkButton.ForeColor=Ui.Sea;
        rescan=Ui.Button(left,"刷新网卡",219,16,91,30,RefreshCards);
        rescan.Font=Ui.Font(9);
        Ui.Label(left,"有线网卡",20,55,100,24,9,false,Ui.Muted);
        speed=Ui.Label(left,"",121,55,189,24,9,true,Ui.Sea);
        speed.TextAlign=ContentAlignment.MiddleRight;
        adapter=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Bounds=new Rectangle(20,82,290,32),Font=Ui.Font(10),DropDownWidth=464};
        left.Controls.Add(adapter);
        adapter.SelectedIndexChanged+=delegate{
            if(refreshing||session.Active)return;
            var n=adapter.SelectedItem as Nic;
            if(n!=null){selected=n.Id;ResetChart();Poll();}
        };
        Ui.Label(left,"校园网账号",20,121,290,23,9,false,Ui.Muted);
        username=Field(left,147,false);
        Ui.Label(left,"密码",20,185,290,23,9,false,Ui.Muted);
        secret=Field(left,211,true);
        remember=Option(left,"在本机加密记住密码",242);
        login=Option(left,"登录 Windows 后在托盘自动连接",268);
        fixedServer=Option(left,"TUN 兼容（固定认证 IP "+Engine.VerifiedServer+"）",294);
        remember.CheckedChanged+=delegate{if(!remember.Checked)login.Checked=false;};
        login.CheckedChanged+=delegate{if(login.Checked)remember.Checked=true;};
        run=Ui.Button(left,"连接校园网",20,326,290,46,Toggle,true);
        run.Font=Ui.Font(11,true);
        save=Ui.Button(left,"保存设置",20,383,140,36,SaveOnly);
        clear=Ui.Button(left,"清除设置",170,383,140,36,Forget);
        Ui.Label(left,"EAP 等待基准",20,429,109,31,9.2f,true,Ui.Muted);
        timing=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Bounds=new Rectangle(132,432,178,28),Font=Ui.Font(9.5f)};
        timing.Items.AddRange(new object[]{"60 秒（默认）","120 秒（对照测试）","300 秒（延长等待）"});
        left.Controls.Add(timing);timing.SelectedIndex=0;
        AcceptButton=run;

        var top=Ui.Panel(this,366,68,468,119);
        badge=Ui.Label(top,"未连接",19,12,255,45,18,true,Ui.Sea);
        Ui.Label(top,"本次在线",302,14,145,21,9,false,Ui.Muted).TextAlign=ContentAlignment.MiddleRight;
        duration=Ui.Label(top,"00:00:00",284,34,164,34,14,true);
        duration.TextAlign=ContentAlignment.MiddleRight;
        note=Ui.Label(top,"",20,65,428,45,9.4f,false,Ui.Muted);

        var graph=Ui.Panel(this,366,199,468,160);
        Ui.Label(graph,"↓  下载",19,10,80,25,9,true,Ui.Sea);
        Ui.Label(graph,"↑  上传",185,10,80,25,9,true,Ui.Blue);
        Ui.Label(graph,"最近 90 秒",337,10,111,25,9,false,Ui.Muted).TextAlign=ContentAlignment.MiddleRight;
        down=Ui.Label(graph,"—",19,33,164,30,12,true,Ui.Sea);
        up=Ui.Label(graph,"—",185,33,165,30,12,true,Ui.Blue);
        plot=new Plot{Data=data,Timeline=timeline,Bounds=new Rectangle(20,72,428,73)};
        graph.Controls.Add(plot);
        var history=Ui.Panel(this,366,371,468,173);
        Ui.Label(history,"连接记录",19,9,113,36,12,true);
        diagnosisButton=Ui.Button(history,"自动诊断",141,12,101,30,ShowDiagnosis);
        diagnosisButton.Font=Ui.Font(9,true);diagnosisButton.ForeColor=Ui.Sea;
        var mark=Ui.Button(history,"标记卡顿",251,12,94,30,Mark);mark.Font=Ui.Font(9);
        var exp=Ui.Button(history,"导出记录",354,12,94,30,Export);exp.Font=Ui.Font(9);
        events=new ListBox{Bounds=new Rectangle(19,54,432,106),Font=Ui.Font(9),BorderStyle=BorderStyle.None,ForeColor=Ui.Muted,
            HorizontalScrollbar=true,IntegralHeight=false,ItemHeight=21,DrawMode=DrawMode.OwnerDrawFixed};
        events.DrawItem+=delegate(object o,DrawItemEventArgs e){
            if(e.Index<0)return;
            e.DrawBackground();
            TextRenderer.DrawText(e.Graphics,events.Items[e.Index].ToString(),events.Font,e.Bounds,
                (e.State&DrawItemState.Selected)!=0?SystemColors.HighlightText:Ui.Muted,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix);
        };
        history.Controls.Add(events);
        drive=Ui.Label(this,"",22,551,403,31,9,false,Ui.Muted);
        Ui.Label(this,"关闭窗口后驻留托盘",432,551,148,31,9,false,Ui.Muted).TextAlign=ContentAlignment.MiddleRight;
        driverButton=Ui.Button(this,"Npcap 检测",592,550,128,32,ShowDriver);
        driverButton.Font=Ui.Font(9,true);
        verify=Ui.Button(this,"离线自检",730,550,104,32,Verify);
        ResumeLayout(false);
    }
    void ResetChart(){
        diagnostics=new DiagnosticLog();probe.Enable(false);otherClient=false;nextLocal=0;localVersion++;
        data.Clear();previous=null;last=0;detector=new PauseDetector();plot.Invalidate();
    }
    void ShowNetwork(){
        if(busy||preview)return;
        using(var guide=new NetworkGuide(profile.Home,selected,session.Active)){
            guide.ShowDialog(this);
        }
        if(!session.Active){RefreshCards();RefreshDriver();Poll();}
    }
    void RefreshCards(){
        if(session.Active)return;
        refreshing=true;
        try{
            var items=Nic.Read();
            adapter.Items.Clear();adapter.Items.AddRange(items.ToArray());
            var choice=String.IsNullOrEmpty(selected)?items.FirstOrDefault():items.FirstOrDefault(x=>x.Id==selected);
            if(choice!=null){if(selected!=choice.Id)ResetChart();adapter.SelectedItem=choice;selected=choice.Id;ShowNic(choice);}
            else{
                ShowNic(null);
                Record(items.Count==0?"未找到有线网卡，请检查驱动。":"原网卡不可用，请手动选择。");
            }
        }catch{Record("读取网卡失败，请稍后刷新。");}
        finally{refreshing=false;}
    }
    void ShowNic(Nic n){
        speed.Text=n==null?"未找到网卡":!n.Up?"网线未连接":n.Binding==null?"等待地址和网关":
            n.Speed>=1000000000?(n.Speed/1e9).ToString("0.##")+" Gbps":n.Speed>0?n.Speed/1000000+" Mbps":"网线已连接";
        drive.Text=n==null?"插好网线后请刷新网卡。":n.Description+"    /    "+(n.Binding==null?"等待网络":"有线网络就绪");
    }
    void Record(string text){
        var row=new Entry(DateTime.Now,text);timeline.Add(row);
        if(timeline.Count>300)timeline.RemoveAt(0);
        events.Items.Insert(0,row);
        if(events.Items.Count>300)events.Items.RemoveAt(300);
        events.HorizontalExtent=Math.Max(events.HorizontalExtent,TextRenderer.MeasureText(row.ToString(),events.Font).Width+12);
        events.TopIndex=0;
        if(preview)return;
        try{
            if(File.Exists(journal)&&new FileInfo(journal).Length>131072)File.WriteAllLines(journal,File.ReadLines(journal).Reverse().Take(250).Reverse().ToArray(),Encoding.UTF8);
            File.AppendAllText(journal,row.Time.ToString("yyyy-MM-dd HH:mm:ss")+"   "+text+Environment.NewLine,Encoding.UTF8);
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    void Mark(){
        var recent=data.Where(x=>(DateTime.Now-x.Time).TotalSeconds<=15).ToList();
        string detail=recent.Count==0?"尚无采样":recent.Any(x=>!x.Up)?"发现断链":recent.All(x=>!x.Valid)?"采样不足":
            "错误 "+recent.Sum(x=>x.Err)+"，丢弃 "+recent.Sum(x=>x.Drop);
        Record("手动标记 · 近 15 秒"+detail);
        var d=diagnostics.Mark(DateTime.Now);
        if(d!=null)Record("卡顿诊断 · "+d.At.ToString("HH:mm:ss")+" · "+d.Title);
        plot.Invalidate();if(!Visible)Balloon("已标记卡顿，"+(d==null?detail:d.Title)+"。");
    }
    void ShowDiagnosis(){
        if(busy||preview)return;
        if(diagnosticView!=null){diagnosticView.Activate();return;}
        if(!Enabled)return;
        nextLocal=0;
        using(var view=new DiagnosticView(diagnostics,probe,delegate(bool enabled){
            probe.Enable(enabled);Diagnose(previous,false);
        },Mark)){
            diagnosticView=view;
            try{view.ShowDialog(this);}finally{diagnosticView=null;}
        }
    }
    void LocalStatus(long ms){
        if(local!=null&&local.IsCompleted){
            var result=local.Result;local=null;
            if(result!=null&&launchedVersion==localVersion){
                sampledDriver=result.Item1;
                if(!session.Active){
                    PackageStatus(result.Item2);
                    otherClient=result.Item3;
                }
            }
        }
        if(session.Active)otherClient=false;
        if(local!=null||ms<nextLocal)return;
        nextLocal=ms+30000;
        launchedVersion=localVersion;
        bool active=session.Active,ready=packageReady;
        local=Task.Run(()=>{
            try{return Tuple.Create(detectDriver(),active?ready:Package.Locate(profile.Home)!=null,!active&&Session.Conflict());}
            catch{return null;}
        });
    }
    void Diagnose(Nic n,bool failed){
        // Diagnosis is observational. Its failures must not enter Poll's authentication error path.
        try{
            long ms=elapsed.ElapsedMilliseconds;
            LocalStatus(ms);probe.Tick(n,ms);
            var d=Diagnosis.Analyze(DateTime.Now,n,data,sampledDriver??driver,packageReady,otherClient,
                session.Phase,session.Issue,fixedServer.Checked,probe,failed);
            var entry=diagnostics.Update(d);
            diagnosisButton.ForeColor=d.Level==0?Ui.Sea:warn;
            diagnosisButton.Text=d.Level==0?"自动诊断":d.Level==1?"诊断提示":"故障诊断";
            if(entry!=null)Record(entry);
            if(diagnosticView!=null)diagnosticView.RefreshStatus();
        }catch{diagnosisButton.Text="诊断不可用";}
    }
    void Export(){
        using(var dialog=new SaveFileDialog{Filter="纯文本 (*.txt)|*.txt",FileName="SCUT-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".txt"}){
            if(dialog.ShowDialog(this)!=DialogResult.OK)return;
            try{
                string[] entries=timeline.Select(e=>e.ToString()).ToArray();
                if(File.Exists(journal)){
                    try{entries=File.ReadAllLines(journal,Encoding.UTF8).Reverse().Take(300).Reverse().ToArray();}catch(IOException){}
                }
                var rows=new List<string>{"华工有线 2.7    最近事件与本次网卡采样","事件使用电脑本地时间。网速下降本身不代表掉线。",""};
                if(diagnostics.Current!=null){rows.Add("当前诊断");rows.Add(diagnostics.Current.Text());}
                foreach(var item in diagnostics.Items){
                    rows.Add("");rows.Add(item.Mark?"手动标记于 "+item.Time.ToString("yyyy-MM-dd HH:mm:ss")+"，关联以下采样":"历史异常");rows.Add(item.Finding.Text());
                }
                rows.Add("");rows.Add("连接事件");
                rows.AddRange(entries);rows.Add("");rows.Add("时间\t链路\t协商速率(Mbps)\t下载(B/s)\t上传(B/s)\t错误包增量\t丢弃包增量");
                rows.AddRange(data.Select(x=>x.Export()));File.WriteAllLines(dialog.FileName,rows.ToArray(),Encoding.UTF8);
                Record("诊断记录已导出。");
            }catch{Ui.Info(this,"无法导出，请另选可写入的文件夹。");}
        }
    }
    Nic Current(){
        return Nic.Read().FirstOrDefault(x=>x.Id==selected);
    }
    void Poll(){
        if(preview||busy)return;
        Nic observed=null;
        bool failed=false;
        try{
            var n=Current();observed=n;ShowNic(n);
            long now=elapsed.ElapsedMilliseconds;
            var sample=new Sample(DateTime.Now,n,previous,(now-last)/1000.0);
            if(previous!=null&&previous.Up&&!sample.Up)Record("本机有线链路断开");
            if(previous!=null&&!previous.Up&&sample.Up)Record("有线链路恢复");
            string alert=detector.Add(sample);if(alert!=null)Record(alert);
            data.Add(sample);if(data.Count>600)data.RemoveAt(0);
            previous=n;last=now;
            down.Text=sample.Valid?Rate(sample.Rx):"—";up.Text=sample.Valid?Rate(sample.Tx):"—";plot.Invalidate();
            bool wasActive=session.Active;
            session.Tick(n);
            if(wasActive&&!session.Active){
                nextLocal=0;localVersion++;
                if(session.Phase==AuthPhase.Conflict)otherClient=true;
                if(session.Phase==AuthPhase.Package)PackageStatus(false);
            }
            if(wasActive&&!session.Active&&session.Alert&&!Visible)Balloon(session.Note);
        }catch(System.Net.NetworkInformation.NetworkInformationException){drive.Text="暂时无法读取网卡统计。";failed=true;}
        catch(Exception){if(session.Active)session.Stop("核心启动或运行失败，请执行离线自检。",true);}
        Diagnose(observed,failed);
        Render();
    }
    void Render(){
        bool can=!session.Active&&!busy;
        networkButton.Enabled=!busy;
        diagnosisButton.Enabled=!busy;
        foreach(Control c in new Control[]{adapter,username,secret,remember,login,fixedServer,timing,rescan,save,clear,manager,verify,driverButton})c.Enabled=can;
        bool blocked=!session.Active&&!driver.CanLaunch();
        driverButton.Text=blocked?"Npcap 引导":"Npcap 已安装";
        driverButton.ForeColor=blocked?warn:Ui.Sea;
        run.Enabled=!busy;
        AcceptButton=can?run:null;
        run.Text=session.Active?"断开连接":blocked?"查看 Npcap 引导":"连接校园网";
        badge.Text=blocked?driver.Title():session.Status;badge.ForeColor=blocked||session.Alert?warn:session.Online?Ui.Sea:session.Active?Ui.Blue:Ui.Ink;
        note.Text=blocked?driver.Detail():session.Note;
        var t=session.Clock.Elapsed;duration.Text=String.Format("{0:00}:{1:00}:{2:00}",(int)t.TotalHours,t.Minutes,t.Seconds);
        if(tray!=null){tray.Text="华工有线 · "+badge.Text;trayStop.Enabled=session.Active&&!busy;}
    }
    Settings Gather(bool connect){
        var card=Current();
        if(connect||login.Checked){
            if(card==null||String.IsNullOrEmpty(card.Binding))
                throw new InvalidDataException("请连接网线，点击「配网向导」核对有线 MAC、IPv4 地址和默认网关。");
            Engine.Config(username.Text.Trim(),selected);Engine.CheckPassword(secret.Text);
            if(savedNetwork!=""&&savedNetwork!=card.Binding &&
                MessageBox.Show(this,"网卡或网关已变更。确认这是可信的校园有线网络，并更新绑定吗？","确认网络",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return null;
        }
        if(remember.Checked&&String.IsNullOrEmpty(secret.Text))throw new InvalidDataException("请输入密码，或取消勾选记住密码。");
        var s=new Settings{Card=selected,User=username.Text.Trim(),Secret=secret.Text,Remember=remember.Checked,Login=login.Checked,FixedServer=fixedServer.Checked,WaitSeconds=Delays[timing.SelectedIndex],
            Network=(connect||login.Checked)?card.Binding:(savedNetwork??"")};
        if(s.Login&&!profile.Registered()){
            if(MessageBox.Show(this,"登录 Windows 后将自动连接当前有线网络。请确认当前网络可信，并关闭其他校园网程序的自启动。继续吗？","启用自动连接",MessageBoxButtons.OKCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.OK)return null;
        }
        profile.Save(s);savedNetwork=s.Network;
        return s;
    }
    void SaveOnly(){
        try{
            var s=Gather(false);
            if(s!=null){Record(s.Login?"设置已保存，登录 Windows 后自动连接。":"设置已保存，自动连接已关闭。");}
        }catch(InvalidDataException ex){Ui.Info(this,ex.Message);}
        catch{Ui.Info(this,"保存失败，请检查当前用户的设置目录和启动文件夹。");}
    }
    void Forget(){
        if(MessageBox.Show(this,"清除已保存的账号、密码、网卡选择及 IPv4 恢复备份，并关闭自启动？此操作不会改动系统网络。若需恢复，请先在配网向导中恢复。","清除设置",MessageBoxButtons.OKCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.OK)return;
        try{
            profile.Forget();selected="";savedNetwork="";remember.Checked=false;login.Checked=false;fixedServer.Checked=false;timing.SelectedIndex=0;
            username.Clear();secret.Clear();ResetChart();RefreshCards();Record("已清除设置和自启动。");
        }catch{Ui.Info(this,"清除未完成，请检查启动文件夹和设置目录的访问权限。");}
    }
    void Toggle(){
        if(preview||busy)return;
        if(session.Active){
            busy=true;Render();
            try{session.Disconnect(Current());}catch{session.Stop("本机认证已停止。",false);}
            finally{busy=false;localVersion++;nextLocal=0;Render();}
            return;
        }
        try{
            if(!DriverReady())return;
            if(Session.Conflict()){otherClient=true;nextLocal=0;Diagnose(previous,false);Ui.Info(this,"请先退出原 Dr.COM 和其他 drcom4scut 实例，避免同时认证。");return;}
            if(Package.Locate(profile.Home)==null){ManageCore();return;}
            var s=Gather(true);
            if(s==null)return;
            session.Start(s,true);if(!s.Remember)secret.Clear();Poll();
        }catch(InvalidDataException e){Ui.Info(this,e.Message);}
        catch{Ui.Info(this,"未能保存配置或启动认证，请先执行离线自检。");}
    }
    DriverState RefreshDriver(){
        sampledDriver=null;localVersion++;nextLocal=0;
        driver=detectDriver();
        return driver;
    }
    bool DriverReady(){
        if(!driver.CanLaunch() || !RefreshDriver().CanLaunch()){
            ShowDriver();
            return false;
        }
        return true;
    }
    void ShowDriver(){
        if(session.Active||busy||preview)return;
        using(var guide=new NpcapGuide(RefreshDriver(),detectDriver)){
            Render();
            guide.ShowDialog(this);
        }
        RefreshDriver();
        Record(driver.Title());
        if(driver.CanLaunch())RefreshCards();
        Render();
    }
    void UpdatePackage(){
        localVersion++;nextLocal=0;
        PackageStatus(Package.Locate(profile.Home)!=null);
    }
    void PackageStatus(bool ok){
        packageReady=ok;
        coreLabel.Text=ok?"核心  2.3   ·   校验通过":"缺少核心或校验不符";
        coreLabel.ForeColor=ok?Ui.Sea:warn;
    }
    void ManageCore(){
        if(session.Active||busy||preview)return;
        using(var f=new OpenFileDialog{Title="选择华工有线 2.7 随附的 2.3 核心 ZIP",Filter="核心 ZIP (*.zip)|*.zip",FileName=Package.FileName}){
            if(f.ShowDialog(this)!=DialogResult.OK)return;
            try{
                Package.Cache(profile.Home,Package.Read(f.FileName));
                Record("2.3 核心校验通过并已保存。");
            }catch{Ui.Info(this,"核心不匹配。请使用本版随附的核心 ZIP。");}
            UpdatePackage();
        }
    }
    async void Verify(){
        if(busy||session.Active||preview)return;
        if(!DriverReady())return;
        busy=true;localVersion++;nextLocal=0;Render();verify.Text="检查中…";
        try{
            var path=Package.Locate(profile.Home);
            if(path==null)throw new InvalidDataException();
            string id=selected;
            bool found=await Task.Run(()=>{
                byte[] b=Package.Read(path);Checks.Offline(profile.Home,b);
                if(String.IsNullOrEmpty(id))return false;
                using(var probe=new Engine(profile.Home,b))return probe.Listed(id);
            });
            Record(found?"离线自检通过 · 未提交账号":"核心可用，未匹配所选网卡");
            Ui.Info(this,"核心校验和虚拟账号配置检查通过。\n"+(found?"核心已识别所选网卡。":"未匹配所选网卡，请检查 Npcap 及网卡设置。")+"\n本次未进行校园网登录，也没有测试实际收发权限。");
        }catch{Record("离线自检失败");Ui.Info(this,"请检查原始 ZIP、Npcap、程序权限和防护软件记录。");}
        finally{busy=false;verify.Text="离线自检";Render();}
    }
    internal void Simulate(){
        if(!preview)throw new InvalidOperationException();
        var now=DateTime.Now;
        for(int i=0;i<=90;i++){
            var t=now.AddSeconds(i-90);
            var n=new Nic{Id="mock",Rx=(long)(200000+120000*Math.Sin(i*0.31)),Tx=30000,Stats=true,Up=true};
            data.Add(new Sample(t,n,new Nic{Id="mock",Stats=true,Up=true},1));
        }
        Record("手动标记 · 近 15 秒错误 0，丢弃 0");
        Record("完整认证成功");badge.Text="已在线";badge.ForeColor=Ui.Sea;note.Text="模拟界面，仅用于离线测试。";
        down.Text="118.25 MB/s";up.Text="36.3 KB/s";duration.Text="01:08:49";
    }
}
}
