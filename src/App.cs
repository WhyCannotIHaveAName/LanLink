using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using InTheHand.Net;
using InTheHand.Net.Bluetooth;
using InTheHand.Net.Sockets;

namespace LanLink {
    internal class MainWindow : Form {
        [DllImport("user32.dll")] static extern bool AddClipboardFormatListener(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
        [DllImport("user32.dll")] static extern IntPtr GetClipboardOwner();
        readonly Button push=new Button();
        Clip pending;
        bool manual, processing;
        DateTime readBusySince, writeBusySince;
        bool readWarning, writeWarning;
        protected override void OnHandleCreated(EventArgs e) {
            base.OnHandleCreated(e); AddClipboardFormatListener(Handle);
        }
        protected override void OnHandleDestroyed(EventArgs e) {
            RemoveClipboardFormatListener(Handle);base.OnHandleDestroyed(e);
        }
        protected override void WndProc(ref Message m) {
            base.WndProc(ref m);
            if(m.Msg==0x031D && connected!=null) BeginInvoke((Action)ServiceClipboard);
        }
        readonly ComboBox adapters = new ComboBox();
        readonly CheckBox bluetooth = new CheckBox();
        readonly TextBox myBluetooth = new TextBox();
        static readonly Guid ServiceId=new Guid("76eac764-a244-4e0b-b729-d3b85434f348");
        BluetoothClient bluetoothSocket;
        BluetoothListener bluetoothListener;
        readonly TextBox address = new TextBox(), localCode=new TextBox(), remoteCode=new TextBox();
        readonly Button host = new Button(), join = new Button(), stop = new Button(), send = new Button(), pick = new Button();
        readonly CheckBox sync = new CheckBox();
        readonly Label state = new Label(), where = new Label(), detail = new Label(), progress = new Label();
        readonly ListBox log = new ListBox();
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads","同网传");
        sealed class Adapter {
            internal string Name; internal IPAddress Ip;
            public override string ToString() { return Name+"   ·   "+Ip; }
        }
        sealed class Clip {
            internal byte Kind; internal byte[] Data; internal long Revision;
        }
        int generation;
        bool isHost, sendingFile, clipBusy;
        uint seen;
        long clock;
        bool lastHost;
        Clip queued;
        Link connected;
        TcpListener listener;
        TcpClient socket;
        static readonly Color Ink=Color.FromArgb(28,43,60), Accent=Color.FromArgb(0,99,103);
        static readonly Encoding Utf8=new UTF8Encoding(false,true);
        [STAThread] static void Main(string[] args) {
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            var window=new MainWindow();
            if(args.Contains("--wait-bluetooth")) window.Shown+=(s,e)=>{
                window.bluetooth.Checked=true;
                window.Start(true);
            };
            Application.Run(window);
        }
        void Place(Control c, int x,int y,int w,int h,string caption) {
            c.SetBounds(x,y,w,h); c.Text=caption; Controls.Add(c);
        }
        void LabelAt(string caption,int x,int y,int w,int h,bool heading) {
            var l=new Label(); Place(l,x,y,w,h,caption);
            if(heading) l.Font=new Font(Font.FontFamily,12,FontStyle.Bold);
        }
        void ButtonAt(Button b,string title,int x,int y,int w,bool primary,EventHandler action) {
            Place(b,x,y,w,33,title); b.FlatStyle=FlatStyle.Flat;
            b.BackColor=primary ? Accent : Color.White; b.ForeColor=primary ? Color.White : Ink;
            b.FlatAppearance.BorderColor=primary ? Accent : Color.LightGray;
            b.Click+=action;
        }
        public MainWindow() {
            Text="同网传  ·  LanLink 1.2"; Font=new Font("Microsoft YaHei UI",9.5f);
            AutoScaleMode=AutoScaleMode.Dpi; BackColor=Color.FromArgb(248,250,250); ForeColor=Ink;
            ClientSize=new Size(664,545); FormBorderStyle=FormBorderStyle.FixedSingle; MaximizeBox=false;
            StartPosition=FormStartPosition.CenterScreen;
            var h=new Label(); Place(h,22,15,170,46,"同网传"); h.Font=new Font(Font.FontFamily,22,FontStyle.Bold);
            Place(bluetooth,180,24,150,28,"蓝牙直连");
            Place(state,338,24,301,28,"未连接"); state.TextAlign=ContentAlignment.MiddleRight; state.ForeColor=Accent;
            LabelAt("本机等待连接",24,74,305,26,true); LabelAt("加入另一台电脑",345,74,290,26,true);
            adapters.DropDownStyle=ComboBoxStyle.DropDownList; Place(adapters,24,109,293,28,"");
            Populate(); adapters.DropDown+=(s,e)=>Populate();
            Place(myBluetooth,24,109,293,28,""); myBluetooth.ReadOnly=true; myBluetooth.Visible=false;
            Place(address,345,109,294,28,""); address.AccessibleName="等待方的 IPv4 地址";
            ButtonAt(host,"等待连接",24,148,115,true,(s,e)=>Start(true));
            ButtonAt(join,"连接此地址",345,148,122,true,(s,e)=>Start(false));
            ButtonAt(stop,"断开 / 取消",513,148,126,false,(s,e)=>Reset("已断开"));
            Place(detail,24,191,615,46,"一台点「等待连接」，另一台输入它显示的 WLAN 地址和配对码。");
            Place(sync,24,240,293,32,"自动同步剪贴板文字和截图"); sync.Checked=true;
            sync.CheckedChanged+=(s,e)=>{ seen=DesktopClipboard.GetClipboardSequenceNumber(); ClearClipboardWork(); push.Enabled=connected!=null && sync.Checked; };
            ButtonAt(push,"发送当前剪贴板",318,239,153,false,(s,e)=>{manual=true;ServiceClipboard();});
            ButtonAt(send,"发送文件…",484,239,155,true,(s,e)=>SelectFile());
            LabelAt("接收位置",24,294,108,24,true);
            Place(where,24,322,490,26,folder); where.AutoEllipsis=true;
            ButtonAt(pick,"更改位置…",518,306,121,false,(s,e)=>{
                using(var d=new FolderBrowserDialog()) if(d.ShowDialog(this)==DialogResult.OK) where.Text=folder=d.SelectedPath;
            });
            Place(progress,24,355,615,24,""); progress.ForeColor=Accent;
            Place(log,24,384,615,97,""); log.HorizontalScrollbar=true; log.IntegralHeight=false;
            foreach(Control c in Controls) if(c.Top>=148) c.Top+=40;
            LabelAt("配对码",24,151,62,25,false); Place(localCode,88,147,229,28,""); localCode.ReadOnly=true;
            LabelAt("配对码",345,151,62,25,false); Place(remoteCode,410,147,229,28,"");
            remoteCode.CharacterCasing=CharacterCasing.Upper; remoteCode.MaxLength=25;
            remoteCode.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter && join.Enabled){e.SuppressKeyPress=true;Start(false);}};
            AllowDrop=true; DragEnter+=(s,e)=>{
                e.Effect=connected!=null && !sendingFile && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            };
            DragDrop+=(s,e)=>Files((string[])e.Data.GetData(DataFormats.FileDrop));
            address.KeyDown+=(s,e)=>{ if(e.KeyCode==Keys.Enter && join.Enabled){e.SuppressKeyPress=true;Start(false);} };
            bluetooth.CheckedChanged+=(s,e)=>{
                bool bt=bluetooth.Checked; adapters.Visible=!bt;myBluetooth.Visible=bt;
                myBluetooth.Clear(); address.Clear();remoteCode.Clear();
                address.AccessibleName=bt ? "等待方的蓝牙地址" : "等待方的 IPv4 地址";
                detail.Text=IdleHint();
                if(bt) try { myBluetooth.Text=LocalRadio().LocalAddress.ToString(); }
                catch(Exception ex){Note(ex.GetBaseException().Message);}
            };
            timer.Interval=300; timer.Tick+=(s,e)=>ServiceClipboard(); timer.Start();
            FormClosing+=(s,e)=>{ timer.Stop(); Reset("已断开"); }; ControlsFor(false);
        }
        void Populate() {
            string old=adapters.SelectedItem==null ? "" : adapters.SelectedItem.ToString();
            var items=new List<Adapter>();
            try {
                var nics=NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.OperationalStatus==OperationalStatus.Up &&
                    n.NetworkInterfaceType!=NetworkInterfaceType.Loopback).OrderByDescending(n=>n.NetworkInterfaceType==NetworkInterfaceType.Wireless80211);
                foreach(var n in nics) foreach(var a in n.GetIPProperties().UnicastAddresses)
                    if(a.Address.AddressFamily==AddressFamily.InterNetwork) items.Add(new Adapter{Name=n.Name,Ip=a.Address});
            } catch(NetworkInformationException) {}
            adapters.Items.Clear(); foreach(var a in items) adapters.Items.Add(a);
            if(items.Count>0) adapters.SelectedIndex=Math.Max(0,items.FindIndex(a=>a.ToString()==old));
        }
        void ControlsFor(bool busy) {
            host.Enabled=join.Enabled=bluetooth.Enabled=adapters.Enabled=address.Enabled=remoteCode.Enabled=!busy;
            push.Enabled=connected!=null && sync.Checked; stop.Enabled=busy; send.Enabled=connected!=null && !sendingFile;
        }
        void Note(string msg) {
            log.Items.Insert(0,DateTime.Now.ToString("HH:mm:ss")+"   "+msg);
            if(log.Items.Count>60) log.Items.RemoveAt(log.Items.Count-1);
        }
        string IdleHint() {
            return bluetooth.Checked ? "先在 Windows 设置中配对两台电脑。两边勾选蓝牙直连，加入方输入等待方的蓝牙地址和配对码。"
                : "一台点「等待连接」，另一台输入它显示的 WLAN 地址和配对码。";
        }
        static BluetoothRadio LocalRadio() {
            var radio=BluetoothRadio.PrimaryRadio;
            if(radio==null || radio.Mode==RadioMode.PowerOff) throw new IOException("未找到可用的经典蓝牙适配器，请在 Windows 设置中开启蓝牙。");
            return radio;
        }
        void Reset(string msg) {
            generation++; connected=null; ClearClipboardWork(); sendingFile=false; clipBusy=false;
            if(listener!=null){listener.Stop();listener=null;}
            if(socket!=null){socket.Close();socket=null;}
            if(bluetoothListener!=null){bluetoothListener.Stop();bluetoothListener=null;}
            if(bluetoothSocket!=null){bluetoothSocket.Close();bluetoothSocket=null;}
            localCode.Clear(); state.Text=msg; progress.Text=""; ControlsFor(false);
            detail.Text=IdleHint();
        }
        void Post(int gen,Action f) {
            try { BeginInvoke((Action)(()=>{if(generation==gen) f();})); } catch(InvalidOperationException) {}
        }
        T Ask<T>(int gen,Func<T> f,T fallback) {
            try { return (T)Invoke((Func<T>)(()=>generation==gen ? f() : fallback)); }
            catch(InvalidOperationException) { return fallback; }
        }
        void Start(bool hosting) {
            IPAddress ip=null; var a=adapters.SelectedItem as Adapter;
            bool bt=bluetooth.Checked;
            BluetoothAddress btAddress=null;
            if(bt) {
                try {
                    var radio=LocalRadio();
                    myBluetooth.Text=radio.LocalAddress.ToString();
                    string entered=address.Text.Trim().Replace(":","").Replace("-","").Replace(" ","");
                    if(!hosting && (entered.Length!=12 || !entered.All(Uri.IsHexDigit))) throw new ArgumentException("请输入对方窗口显示的 12 位蓝牙地址。");
                    btAddress=hosting ? radio.LocalAddress : BluetoothAddress.Parse(entered);
                } catch(Exception ex){Note(ex.GetBaseException().Message);return;}
            } else if(hosting) {
                if(a==null){Note("没有可用 IPv4 网卡，请连接 Wi-Fi 后展开网卡列表。");return;}
                ip=a.Ip;
            } else if(!IPAddress.TryParse(address.Text.Trim(),out ip) || ip.AddressFamily!=AddressFamily.InterNetwork) {
                Note("请输入等待方显示的 IPv4 地址，例如 192.168.1.25。");address.Focus();return;
            }
            string key;
            try {key=hosting ? Link.NewCode() : Link.Normalize(remoteCode.Text);} catch(ArgumentException ex){Note(ex.Message);remoteCode.Focus();return;}
            if(hosting) localCode.Text=key;
            int gen=++generation; isHost=hosting; ControlsFor(true);
            state.Text=hosting ? "等待另一台电脑" : "正在连接";
            string destination=bt ? btAddress.ToString() : ip.ToString();
            detail.Text=hosting ? "在另一台电脑输入 "+destination+" 和左侧配对码，然后点「连接此地址」。" : "正在连接 "+destination+" …";
            TcpListener server=null; TcpClient client=null;
            BluetoothListener btServer=null; BluetoothClient btClient=null;
            try {
                if(bt && hosting) {
                    btServer=bluetoothListener=new BluetoothListener(ServiceId);
                    btServer.ServiceName="LanLink"; btServer.Authenticate=true; btServer.Start(1);
                } else if(bt) {btClient=bluetoothSocket=new BluetoothClient();btClient.Authenticate=true;}
                else if(hosting){server=listener=new TcpListener(ip,Link.Port);server.Start(1);}
                else client=socket=new TcpClient(AddressFamily.InterNetwork);
            } catch(Exception ex){Reset("启动失败");Note(ex.Message);return;}
            Task.Run(()=> {
                Link link=null;
                try {
                    if(bt && hosting) {
                        btClient=btServer.AcceptBluetoothClient();
                        if(!Ask(gen,()=>{bluetoothSocket=btClient;btServer.Stop();bluetoothListener=null;return true;},false)) return;
                    } else if(bt) {
                        var attempt=btClient.BeginConnect(btAddress,ServiceId,null,null);
                        using(var wait=attempt.AsyncWaitHandle) {
                            if(!wait.WaitOne(45000)) throw new TimeoutException("蓝牙连接超时。请核对系统配对状态，并让对方先点「等待连接」。");
                            btClient.EndConnect(attempt);
                        }
                    } else if(hosting) {
                        client=server.AcceptTcpClient(); server.Stop();
                        if(!Ask(gen,()=>{socket=client;return true;},false)) return;
                    } else {
                        var attempt=client.ConnectAsync(ip,Link.Port);
                        if(!attempt.Wait(7000)) throw new TimeoutException("未连通 "+ip+" 的 TCP 43827 端口。尚未开始验证配对码。");
                    }
                    link=bt ? new Link(btClient,hosting) : new Link(client,hosting);
                    string peer=bt ? "蓝牙 "+btClient.RemoteEndPoint.Address : ((IPEndPoint)client.Client.RemoteEndPoint).Address.ToString();
                    link.Pair(key);
                    var paired=link;
                    link.Status=msg=>Post(gen,()=>{progress.Text="";Note(msg);});
                    link.ChooseFolder=(name,size)=>Ask<string>(gen,()=>MessageBox.Show(this,"接收 "+name+"  （"+SizeText(size)+"）？\n\n保存位置  "+folder,
                        "收到文件",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes ? folder : null,null);
                    long lastTick=0;
                    link.Progress=(direction,done,total)=>{
                        long now=DateTime.UtcNow.Ticks;
                        if(now-Interlocked.Read(ref lastTick)<2500000 && done!=total) return;
                        Interlocked.Exchange(ref lastTick,now);
                        Post(gen,()=>progress.Text=direction+"中   "+SizeText(done)+" / "+SizeText(total));
                    };
                    link.ClipboardData=(kind,data,rev)=>Ask(gen,()=>{ApplyClipboard(kind,data,rev);return true;},false);
                    if(!Ask(gen,()=>{
                        connected=paired; localCode.Clear();remoteCode.Clear(); clock=0; lastHost=false; seen=DesktopClipboard.GetClipboardSequenceNumber(); ControlsFor(true);
                        state.Text="已配对  ·  "+peer;
                        detail.Text="现在复制文字或截图即可同步。文件可拖入此窗口，也可点击「发送文件」。";
                        Note("已连接");return true;
                    },false)) return;
                    link.Receive();
                } catch(Exception ex) {
                    string why=ex is AggregateException ? ex.GetBaseException().Message : ex.Message;
                    Post(gen,()=>{bool before=connected==null;Reset(before ? "未能连接" : "连接已结束");Note(why);
                        if(before) detail.Text=bt ? IdleHint() : "校园 Wi-Fi 连续超时，可在两台电脑勾选「蓝牙直连」，或改用一台电脑的移动热点。";});
                } finally { if(link!=null)link.Dispose(); if(client!=null)client.Close(); if(btClient!=null)btClient.Close(); }
            });
        }
        static string SizeText(long v) {
            if(v<1024) return v+" B"; if(v<1048576) return (v/1024.0).ToString("0.#")+" KB";
            if(v<1073741824) return (v/1048576.0).ToString("0.#")+" MB";
            return (v/1073741824.0).ToString("0.##")+" GB";
        }
        void SelectFile() {
            using(var d=new OpenFileDialog{Multiselect=true,Title="选择要发送的文件"})
                if(d.ShowDialog(this)==DialogResult.OK) Files(d.FileNames);
        }
        void Files(string[] paths) {
            if(connected==null || sendingFile || paths==null) return;
            if(paths.Any(p=>!File.Exists(p))) {Note("请选择普通文件。文件夹可先压缩再发送。");return;}
            int gen=generation;var link=connected;sendingFile=true;ControlsFor(true);
            Task.Run(()=>{try {foreach(var p in paths) link.SendFile(p);}
                catch(Exception ex){Post(gen,()=>Note("发送失败："+ex.GetBaseException().Message));}
                finally{Post(gen,()=>{sendingFile=false;ControlsFor(true);});}});
        }
        static string Describe(Clip c) {
            return (c.Kind==1 ? "文字" : "图片")+"（"+SizeText(c.Data.LongLength)+"）";
        }
        void ClearClipboardWork(){
            queued=null;pending=null;manual=false;readBusySince=writeBusySince=DateTime.MinValue;
            readWarning=writeWarning=false;
        }
        void Busy(bool reading){
            var since=reading ? readBusySince : writeBusySince;
            if(since==DateTime.MinValue){if(reading)readBusySince=DateTime.UtcNow;else writeBusySince=DateTime.UtcNow;return;}
            if((DateTime.UtcNow-since).TotalSeconds<2 || (reading ? readWarning : writeWarning))return;
            if(reading)readWarning=true;else writeWarning=true;
            Note("Windows 剪贴板被占用，正在重试"+(reading ? "读取。" : "写入。"));
        }
        bool CaptureClipboard() {
            uint seq=DesktopClipboard.GetClipboardSequenceNumber();
            if(!manual && seq==seen)return true;
            if(!manual && GetClipboardOwner()==Handle){seen=seq;return true;}
            try {
                byte kind;byte[] data;
                if(!DesktopClipboard.TryRead(Handle,out seq,out kind,out data)){Busy(true);return false;}
                seen=seq;readBusySince=DateTime.MinValue;readWarning=false;
                if(kind==3){Note("复制了文件。请拖入窗口或点「发送文件」。");}
                else if(kind==0){if(manual)Note("当前剪贴板没有可发送的文字或图片。");}
                else {
                    lastHost=isHost;
                    queued=new Clip{Kind=kind,Data=data,Revision=++clock};PumpClip();
                }
                manual=false;return true;
            }catch(System.ComponentModel.Win32Exception){Busy(true);return false;}
            catch(Exception ex){seen=seq;manual=false;Note("剪贴板读取失败："+ex.Message);return true;}
        }
        void ServiceClipboard() {
            if(connected==null || !sync.Checked || processing)return;
            processing=true;
            try{
                if(!CaptureClipboard() || pending==null)return;
                var c=pending;
                if(c.Revision<clock || (c.Revision==clock && (isHost || lastHost))){pending=null;return;}
                uint seq;
                if(!DesktopClipboard.TryWrite(Handle,c.Kind,c.Data,seen,out seq)){Busy(false);return;}
                seen=seq;clock=c.Revision;lastHost=!isHost;pending=null;
                writeBusySince=DateTime.MinValue;writeWarning=false;
                Note("已写入本机剪贴板 · "+Describe(c));
            }catch(System.ComponentModel.Win32Exception){Busy(false);}
            catch(Exception ex){pending=null;Note("剪贴板未写入："+ex.Message);}
            finally{processing=false;}
        }
        void PumpClip() {
            if(clipBusy || queued==null || connected==null) return;
            var clip=queued;queued=null;clipBusy=true;int gen=generation;var link=connected;
            Task.Run(()=>{try{link.SendClipboard(clip.Kind,clip.Data,clip.Revision);Post(gen,()=>Note("已发送"+Describe(clip)));}
                catch(Exception ex){Post(gen,()=>Note("剪贴板发送失败："+ex.GetBaseException().Message));link.Dispose();}
                finally{Post(gen,()=>{clipBusy=false;PumpClip();});}});
        }
        void ApplyClipboard(byte kind,byte[] data,long rev) {
            if(!sync.Checked){clock=Math.Max(clock,rev);Note("剪贴板同步已暂停，未写入收到的内容。");return;}
            if(pending==null || rev>=pending.Revision)pending=new Clip{Kind=kind,Data=data,Revision=rev};
            ServiceClipboard();
        }
    }
}
