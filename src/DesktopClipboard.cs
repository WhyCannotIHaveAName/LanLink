using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace LanLink {
    internal static class DesktopClipboard {
        const uint UnicodeText=13, BitmapFormat=2, FileDrop=15, Dib=8;
        static readonly uint Png=RegisterClipboardFormat("PNG");
        static readonly Encoding Utf8=new UTF8Encoding(false,true);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern uint RegisterClipboardFormat(string name);
        [DllImport("user32.dll")] internal static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll",SetLastError=true)] static extern bool OpenClipboard(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool CloseClipboard();
        [DllImport("user32.dll",SetLastError=true)] static extern bool EmptyClipboard();
        [DllImport("user32.dll")] static extern bool IsClipboardFormatAvailable(uint format);
        [DllImport("user32.dll",SetLastError=true)] static extern IntPtr GetClipboardData(uint format);
        [DllImport("user32.dll",SetLastError=true)] static extern IntPtr SetClipboardData(uint format,IntPtr handle);
        [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr GlobalAlloc(uint flags,UIntPtr size);
        [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr GlobalLock(IntPtr h);
        [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr h);
        [DllImport("kernel32.dll",SetLastError=true)] static extern UIntPtr GlobalSize(IntPtr h);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalFree(IntPtr h);
        static void CheckDimensions(int w,int h) {
            if(w<1 || h<1 || w>16384 || h>16384 || (long)w*h>24000000)
                throw new InvalidDataException("图片尺寸超过上限。");
        }
        static byte[] Bytes(uint fmt,int limit) {
            IntPtr h=GetClipboardData(fmt);
            if(h==IntPtr.Zero) throw new Win32Exception();
            ulong n=GlobalSize(h).ToUInt64();
            if(n>(ulong)limit)throw new InvalidDataException("剪贴板内容过大，可作为文件发送。");
            IntPtr p=GlobalLock(h); if(p==IntPtr.Zero)throw new Win32Exception();
            try {var d=new byte[(int)n];Marshal.Copy(p,d,0,d.Length);return d;} finally {GlobalUnlock(h);}
        }
        // The sequence number is sampled during the same native transaction as the data.
        // A failed lock is transient. Leave the change pending for the next timer tick.
        internal static bool TryRead(IntPtr owner,out uint sequence,out byte kind,out byte[] data) {
            kind=0;data=null;sequence=0;
            if(!OpenClipboard(owner))return false;
            Bitmap image=null;
            try {
                if(IsClipboardFormatAvailable(FileDrop)) {
                    sequence=GetClipboardSequenceNumber();kind=3;return true;
                }
                if(IsClipboardFormatAvailable(UnicodeText)) {
                    var bytes=Bytes(UnicodeText,Link.MaxText*2+16);
                    string t=Encoding.Unicode.GetString(bytes);int end=t.IndexOf('\0');
                    if(end>=0)t=t.Substring(0,end);
                    if(Utf8.GetByteCount(t)>Link.MaxText)throw new InvalidDataException("文字超过 2 MiB。");
                    if(t.Length>0){kind=1;data=Utf8.GetBytes(t);}
                }
                if(kind==0 && Png!=0 && IsClipboardFormatAvailable(Png)) {
                    data=Bytes(Png,Link.MaxImage);kind=2;
                } else if(kind==0 && IsClipboardFormatAvailable(BitmapFormat)) {
                    var h=GetClipboardData(BitmapFormat);
                    if(h==IntPtr.Zero)throw new Win32Exception();
                    using(var borrowed=Image.FromHbitmap(h)){
                        CheckDimensions(borrowed.Width,borrowed.Height); image=new Bitmap(borrowed);
                    }
                }
                sequence=GetClipboardSequenceNumber();
            } finally {CloseClipboard();}
            if(image!=null) using(image) using(var ms=new MemoryStream()){
                image.Save(ms,ImageFormat.Png);
                if(ms.Length>Link.MaxImage)throw new InvalidDataException("图片超过 12 MiB。");
                kind=2;data=ms.ToArray();
            }
            return true;
        }
        static IntPtr CopyBlock(byte[] data) {
            IntPtr h=GlobalAlloc(2,(UIntPtr)(uint)data.Length);
            if(h==IntPtr.Zero)throw new Win32Exception();
            IntPtr p=GlobalLock(h);
            if(p==IntPtr.Zero){GlobalFree(h);throw new Win32Exception();}
            try{Marshal.Copy(data,0,p,data.Length);}finally{GlobalUnlock(h);}
            return h;
        }
        static int BigEndian(byte[] d,int i){return System.Net.IPAddress.NetworkToHostOrder(BitConverter.ToInt32(d,i));}
        static byte[] MakeDib(byte[] png) {
            if(png.Length<33 || BitConverter.ToUInt64(png,0)!=0x0a1a0a0d474e5089UL ||
               Encoding.ASCII.GetString(png,12,4)!="IHDR")throw new InvalidDataException("收到的图片格式无效。");
            CheckDimensions(BigEndian(png,16),BigEndian(png,20));
            using(var input=new MemoryStream(png)) using(var img=Image.FromStream(input,true,true))
            using(var rgb=new Bitmap(img.Width,img.Height,PixelFormat.Format24bppRgb))
            using(var output=new MemoryStream()){
                using(var graphics=Graphics.FromImage(rgb)){graphics.Clear(Color.White);graphics.DrawImageUnscaled(img,0,0);}
                rgb.Save(output,ImageFormat.Bmp);
                // CF_DIB starts at the DIB header, after the 14-byte BMP file header.
                var bytes=new byte[(int)output.Length-14];Buffer.BlockCopy(output.GetBuffer(),14,bytes,0,bytes.Length);return bytes;
            }
        }
        internal static bool TryWrite(IntPtr owner,byte kind,byte[] data,uint expected,out uint sequence) {
            sequence=0;
            // Catch a user copy between CaptureClipboard and the native write.
            if(expected!=GetClipboardSequenceNumber())return false;
            byte[] standard=kind==1 ? Encoding.Unicode.GetBytes(Utf8.GetString(data)+"\0") : MakeDib(data);
            var primary=IntPtr.Zero;var extra=IntPtr.Zero;
            try {
                primary=CopyBlock(standard);
                if(kind==2 && Png!=0)extra=CopyBlock(data);
                if(!OpenClipboard(owner))return false;
                try {
                    if(expected!=GetClipboardSequenceNumber())return false;
                    if(!EmptyClipboard() || SetClipboardData(kind==1 ? UnicodeText : Dib,primary)==IntPtr.Zero)throw new Win32Exception();
                    primary=IntPtr.Zero; // ownership has passed to Windows
                    if(extra!=IntPtr.Zero && SetClipboardData(Png,extra)!=IntPtr.Zero)extra=IntPtr.Zero;
                    sequence=GetClipboardSequenceNumber();
                    return true;
                } finally {CloseClipboard();}
            } finally {
                if(primary!=IntPtr.Zero)GlobalFree(primary);
                if(extra!=IntPtr.Zero)GlobalFree(extra);
            }
        }
    }
}
