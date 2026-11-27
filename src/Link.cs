using System;
using System.IO;
using System.Linq;
using Org.BouncyCastle.Tls;
using Org.BouncyCastle.Tls.Crypto.Impl.BC;
using System.Net.Sockets;

using System.Security.Cryptography;

using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace LanLink {
    internal sealed class Link : IDisposable {
        internal const int Port = 43827, MaxText = 2 * 1024 * 1024, MaxImage = 12 * 1024 * 1024;
        const int Block = 65536;
        static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        readonly IDisposable transport;
        readonly Stream wire;
        readonly bool bluetooth;
        readonly bool host;
        readonly object writeLock = new object(), transferLock = new object();
        readonly CancellationTokenSource closed = new CancellationTokenSource();
        Stream tls;
        BinaryReader reader;
        BinaryWriter writer;
        TaskCompletionSource<bool> permit, receipt;
        public Action<string> Status;
        public Action<byte, byte[], long> ClipboardData;
        public Func<string, long, string> ChooseFolder;
        public Action<string, long, long> Progress;
        public Link(TcpClient client, bool isHost) {
            transport=client; host=isHost;
            client.NoDelay=true; client.SendTimeout=30000;
            client.Client.SetSocketOption(SocketOptionLevel.Socket,SocketOptionName.KeepAlive,true);
            wire=client.GetStream();
        }
        public Link(InTheHand.Net.Sockets.BluetoothClient client,bool isHost) {
            transport=client; wire=client.GetStream(); host=isHost; bluetooth=true;
        }
        const string Alphabet="23456789ABCDEFGHJKLMNPQRSTUVWXYZ";
        static readonly byte[] Identity=Encoding.ASCII.GetBytes("LanLink-v1");
        public static string NewCode() {
            byte[] data=new byte[16];
            using(var rng=RandomNumberGenerator.Create()) rng.GetBytes(data);
            string s=new string(data.Select(b=>Alphabet[b & 31]).ToArray());
            return String.Join("-",Enumerable.Range(0,4).Select(i=>s.Substring(4*i,4)));
        }
        public static string Normalize(string code) {
            string s=code.Trim().Replace("-","").Replace(" ","").ToUpperInvariant();
            if(s.Length!=16 || s.Any(c=>Alphabet.IndexOf(c)<0)) throw new ArgumentException("请输入等待方的四组配对码。");
            return s;
        }
        sealed class Keys : TlsPskIdentityManager {
            readonly byte[] key;
            internal Keys(byte[] value){key=value;}
            public byte[] GetHint(){return null;}
            public byte[] GetPsk(byte[] id){return Identity.SequenceEqual(id) ? (byte[])key.Clone() : null;}
        }
        sealed class Server : PskTlsServer {
            internal Server(byte[] key):base(new BcTlsCrypto(),new Keys(key)){}
            protected override int[] GetSupportedCipherSuites(){return Suites();}
            protected override ProtocolVersion[] GetSupportedVersions(){return ProtocolVersion.TLSv12.Only();}
        }
        sealed class Client : PskTlsClient {
            internal Client(byte[] key):base(new BcTlsCrypto(),Identity,key){}
            protected override int[] GetSupportedCipherSuites(){return Suites();}
            protected override ProtocolVersion[] GetSupportedVersions(){return ProtocolVersion.TLSv12.Only();}
        }
        static int[] Suites(){return new[]{CipherSuite.TLS_ECDHE_PSK_WITH_CHACHA20_POLY1305_SHA256};}
        byte[] ReadExact(int count) {
            byte[] data=reader.ReadBytes(count);
            if(data.Length!=count) throw new EndOfStreamException("对方已断开。");
            return data;
        }
        public void Pair(string code) {
            byte[] key=Encoding.ASCII.GetBytes(Normalize(code));
            int handshake=0;
            using(var deadline=new Timer(_=>{
                if(Interlocked.CompareExchange(ref handshake,2,0)==0) transport.Dispose();
            },null,bluetooth ? 45000 : 12000,Timeout.Infinite)) try {
                if(host) {
                    var protocol=new TlsServerProtocol(wire);protocol.Accept(new Server(key));tls=protocol.Stream;
                } else {
                    var protocol=new TlsClientProtocol(wire);protocol.Connect(new Client(key));tls=protocol.Stream;
                }
                if(Interlocked.CompareExchange(ref handshake,1,0)!=0) throw new TimeoutException("配对握手超时。");
            } catch(TlsException ex){throw new IOException("设备已连通，但配对握手失败。请核对等待方新生成的配对码。",ex);}
            reader=new BinaryReader(tls,Utf8,true);writer=new BinaryWriter(tls,Utf8,true);
        }
        static int Limit(byte kind) {
            switch(kind) {
            case 1: return MaxText + 8;
            case 2: return MaxImage + 8;
            case 3: return 1032; // file size then UTF-8 leaf name
            case 4: case 7: return 1; // permission / receipt
            case 5: return Block;
            case 6: return 0;
            default: throw new InvalidDataException("未知消息。");
            }
        }
        void Send(byte kind, byte[] data, int count) {
            lock (writeLock) {
                closed.Token.ThrowIfCancellationRequested();
                writer.Write(kind); writer.Write(count); writer.Write(data, 0, count); writer.Flush();
            }
        }
        public void SendClipboard(byte kind, byte[] data, long revision) {
            if ((kind != 1 && kind != 2) || data.Length > Limit(kind)-8) throw new InvalidDataException("剪贴板内容过大。");
            var payload = new byte[data.Length+8];
            Buffer.BlockCopy(BitConverter.GetBytes(revision),0,payload,0,8);
            Buffer.BlockCopy(data,0,payload,8,data.Length);
            Send(kind,payload,payload.Length);
        }
        static string SafeLeaf(string name) {
            if (name.Length < 1 || name.Length > 240 || name.EndsWith(".") || name.EndsWith(" ") ||
                name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|COM[0-9¹²³]|LPT[0-9¹²³]) *(?:\.|$)", RegexOptions.IgnoreCase))
                throw new InvalidDataException("文件名无效。");
            return name;
        }
        static string Publish(string temp, string folder, string leaf) {
            for (int n=0;;n++) {
                string name = n == 0 ? leaf : Path.GetFileNameWithoutExtension(leaf) + " (" + n + ")" + Path.GetExtension(leaf);
                string path = Path.Combine(folder,name);
                try { File.Move(temp,path); return path; }
                catch (IOException) { if (!File.Exists(path) && !Directory.Exists(path)) throw; }
            }
        }
        public void Receive() {
            string temp=null, folder=null, leaf=null;
            long total=0, written=0;
            FileStream output=null;
            try {
                while (true) {
                    byte kind=reader.ReadByte(); int length=reader.ReadInt32();
                    if (length < 0 || length > Limit(kind)) throw new InvalidDataException("消息长度无效。");
                    var bytes=ReadExact(length);
                    if (kind == 1 || kind == 2) {
                        if (length < 8) throw new InvalidDataException();
                        long rev=BitConverter.ToInt64(bytes,0);
                        if (rev <= 0 || rev == Int64.MaxValue) throw new InvalidDataException();
                        var data=new byte[length-8]; Buffer.BlockCopy(bytes,8,data,0,data.Length);
                        ClipboardData(kind,data,rev);
                    } else if (kind == 3) {
                        if (output != null || length < 9) throw new InvalidDataException();
                        total=BitConverter.ToInt64(bytes,0); written=0;
                        if (total < 0) throw new InvalidDataException();
                        leaf=SafeLeaf(Utf8.GetString(bytes,8,length-8));
                        folder=ChooseFolder(leaf,total);
                        if (folder != null) {
                            Directory.CreateDirectory(folder);
                            temp=Path.Combine(folder,".lanlink-"+Guid.NewGuid().ToString("N")+".part");
                            output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                        }
                        Send(4,new[]{(byte)(folder==null ? 0 : 1)},1);
                    } else if (kind == 4 || kind == 7) {
                        if (length != 1 || bytes[0]>1) throw new InvalidDataException();
                        lock (transferLock) {
                            var waiter = kind==4 ? permit : receipt;
                            if (waiter==null || !waiter.TrySetResult(bytes[0]==1)) throw new InvalidDataException();
                        }
                    } else if (kind == 5) {
                        if (output==null || length==0 || length>total-written) throw new InvalidDataException();
                        output.Write(bytes,0,length); written+=length; Progress("接收",written,total);
                    } else {
                        if (output==null || written!=total) throw new InvalidDataException();
                        output.Dispose(); output=null;
                        string saved=Publish(temp,folder,leaf); temp=null;
                        Status("已保存到 "+saved); Send(7,new byte[]{1},1);
                    }
                }
            } finally {
                if (output!=null) output.Dispose();
                if (temp!=null) try { File.Delete(temp); } catch(IOException) {}
                Dispose();
            }
        }
        public void SendFile(string path) {
            // Open before offering, keeping the length and contents stable while transmitting.
            using (var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                var name=Utf8.GetBytes(SafeLeaf(Path.GetFileName(path)));
                var offer=new byte[name.Length+8];
                Buffer.BlockCopy(BitConverter.GetBytes(file.Length),0,offer,0,8);
                Buffer.BlockCopy(name,0,offer,8,name.Length);
                var allowed=new TaskCompletionSource<bool>(); var saved=new TaskCompletionSource<bool>();
                lock(transferLock) {
                    if (permit!=null) throw new IOException("已有文件正在发送。");
                    permit=allowed; receipt=saved;
                }
                try {
                    Status("等待对方接收 "+Path.GetFileName(path)); Send(3,offer,offer.Length);
                    allowed.Task.Wait(closed.Token);
                    if (!allowed.Task.Result) { Status("对方已拒收 "+Path.GetFileName(path)); return; }
                    byte[] buffer=new byte[Block]; int count;
                    while ((count=file.Read(buffer,0,buffer.Length))>0) {
                        Send(5,buffer,count); Progress("发送",file.Position,file.Length);
                    }
                    Send(6,new byte[0],0); saved.Task.Wait(closed.Token);
                    if (!saved.Task.Result) throw new IOException("对方保存失败。");
                    Status("对方已保存 "+Path.GetFileName(path));
                } catch { Dispose(); throw; }
                finally { lock(transferLock) { permit=null; receipt=null; } }
            }
        }
        int disposed;
        public void Dispose() {
            if (Interlocked.Exchange(ref disposed,1)!=0) return;
            closed.Cancel();
            transport.Dispose();
            try { if(tls!=null) tls.Dispose(); } catch(IOException) {} catch(ObjectDisposedException) {}
        }
    }
}


