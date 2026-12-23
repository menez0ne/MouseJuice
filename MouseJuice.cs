// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 menez0ne
//
// MouseJuice: livello di carica del mouse wireless nell'area di notifica di Windows.
// Compilato da build.cmd con il compilatore C# incluso in Windows (C# 5).
// Razer, SteelSeries e Corsair sono in OtherBrands.cs.
// Per aggiungere una marca: implementare IBatteryProvider e inserirla in Batteries.Providers.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

[assembly: AssemblyTitle("MouseJuice")]
[assembly: AssemblyCopyright("Copyright (C) 2026 menez0ne, GPL-2.0-only")]
[assembly: AssemblyVersion("0.2.1.0")]

// Inglese predefinito; l'italiano si sceglie dal menu.
public static class Lang
{
    const string Key = @"HKEY_CURRENT_USER\Software\MouseJuice";
    static bool italian = (Registry.GetValue(Key, "Language", null) as string) == "it";

    public static bool Italian
    {
        get { return italian; }
        set { italian = value; Registry.SetValue(Key, "Language", value ? "it" : "en"); }
    }

    public static string T(string en, string it) { return italian ? it : en; }
}

public class Battery
{
    public string Name;
    public int Percent;
    public bool Charging;
    public bool Estimated;   // ricavato da tensione o livello, non riportato dal mouse
    public bool Bluetooth;
    public string Source;

    public override string ToString()
    {
        return Name + ": " + (Estimated ? "~" : "") + Percent + "%" + (Charging ? Lang.T(" (charging)", " (in carica)") : "");
    }
}

public interface IBatteryProvider
{
    // hids: tutte le raccolte HID presenti, elencate una volta sola per lettura.
    void Read(List<HidInfo> hids, List<Battery> found);
}

public static class Batteries
{
    static readonly IBatteryProvider[] Providers = {
        new LogitechProvider(), new RazerProvider(), new SteelSeriesProvider(), new CorsairProvider(), new WindowsProvider() };

    public static List<Battery> ReadAll(Action<string> onError)
    {
        var found = new List<Battery>();
        var hids = Hid.Enumerate();
        foreach (var p in Providers)
        {
            try { p.Read(hids, found); }
            catch (Exception e) { if (onError != null) onError(p.GetType().Name + ": " + e.Message); }
        }
        return found;
    }
}

// ---------------------------------------------------------------- Logitech (HID++ 2.0)

public class LogitechProvider : IBatteryProvider
{
    public void Read(List<HidInfo> hids, List<Battery> found)
    {
        // Le raccolte HID "corta" e "lunga" della stessa interfaccia vanno usate insieme.
        var groups = new Dictionary<string, List<HidInfo>>();
        foreach (var d in hids)
        {
            if (d.Vendor != 0x046D) continue;
            bool shortRep = d.OutputLength == 7, longRep = d.OutputLength == 20;
            if ((d.UsagePage != 0xFF00 && d.UsagePage != 0xFF43) || !(shortRep || longRep)) continue;
            string key = Hid.InterfaceKey(d.Path);
            if (!groups.ContainsKey(key)) groups[key] = new List<HidInfo>();
            groups[key].Add(d);
        }

        foreach (var g in groups.Values)
        {
            if (!g.Exists(delegate(HidInfo d) { return d.OutputLength == 20; })) continue;
            try
            {
                using (var ch = new HidPpChannel(g))
                {
                    bool bt = g[0].Path.IndexOf("{00001812", StringComparison.OrdinalIgnoreCase) >= 0;
                    // 0xFF = mouse collegato direttamente (cavo o Bluetooth), 1-6 = dietro un ricevitore.
                    if (ReadDevice(ch, 0xFF, bt, found)) continue;
                    for (byte i = 1; i <= 6; i++) ReadDevice(ch, i, bt, found);
                }
            }
            catch (IOException) { }                  // scollegato durante la lettura
            catch (UnauthorizedAccessException) { }
        }
    }

    // true se all'indirizzo risponde un dispositivo HID++ 2.0, anche se non e' un mouse.
    static bool ReadDevice(HidPpChannel ch, byte dev, bool bt, List<Battery> found)
    {
        byte nameIdx;
        if (!ch.Feature(dev, 0x0005, out nameIdx)) return false;
        if (nameIdx == 0) return true;

        byte[] r = ch.Call(dev, nameIdx, 2);
        if (r == null || r[0] < 3 || r[0] > 5) return true;   // 3 mouse, 4 touchpad, 5 trackball

        var b = new Battery { Name = ReadName(ch, dev, nameIdx), Bluetooth = bt, Source = "Logitech HID++" };
        if (ReadBattery(ch, dev, b)) found.Add(b);
        return true;
    }

    static string ReadName(HidPpChannel ch, byte dev, byte idx)
    {
        byte[] r = ch.Call(dev, idx, 0);
        int len = r == null ? 0 : r[0];
        var sb = new StringBuilder();
        while (sb.Length < len)
        {
            r = ch.Call(dev, idx, 1, (byte)sb.Length);
            if (r == null) break;
            int n = Math.Min(16, len - sb.Length);
            sb.Append(Encoding.ASCII.GetString(r, 0, n));
        }
        string s = sb.ToString().Trim('\0', ' ');
        return s.Length > 0 ? s : "Logitech mouse";
    }

    static bool ReadBattery(HidPpChannel ch, byte dev, Battery b)
    {
        byte idx;
        byte[] r;
        if (ch.Feature(dev, 0x1004, out idx) && idx != 0 && (r = ch.Call(dev, idx, 1)) != null)
        {
            return DecodeUnified(r, b);
        }
        if (ch.Feature(dev, 0x1000, out idx) && idx != 0 && (r = ch.Call(dev, idx, 0)) != null)
        {
            b.Percent = r[0];
            b.Charging = r[2] >= 1 && r[2] <= 4;
            return r[0] > 0 && r[0] <= 100;           // 0 = livello sconosciuto
        }
        if (ch.Feature(dev, 0x1001, out idx) && idx != 0 && (r = ch.Call(dev, idx, 0)) != null)
        {
            b.Percent = FromMillivolts(r[0] << 8 | r[1]);
            b.Charging = (r[2] & 0x80) != 0;
            b.Estimated = true;
            return true;
        }
        return false;
    }

    public static bool DecodeUnified(byte[] r, Battery b)
    {
        b.Percent = r[0];
        b.Charging = r[2] >= 1 && r[2] <= 3;
        if (r[0] == 0)                                // alcuni modelli danno solo il livello
        {
            b.Percent = (r[1] & 8) != 0 ? 90 : (r[1] & 4) != 0 ? 50 : (r[1] & 2) != 0 ? 20 : 5;
            b.Estimated = true;
        }
        return b.Percent <= 100;
    }

    static readonly int[,] Curve = {
        { 4186, 100 }, { 4067, 90 }, { 3989, 80 }, { 3922, 70 }, { 3859, 60 }, { 3811, 50 }, { 3778, 40 },
        { 3751, 30 }, { 3717, 20 }, { 3671, 10 }, { 3646, 5 }, { 3579, 2 }, { 3500, 0 } };

    public static int FromMillivolts(int mv)
    {
        if (mv >= Curve[0, 0]) return 100;
        for (int i = 1; i < Curve.GetLength(0); i++)
            if (mv >= Curve[i, 0])
                return Curve[i, 1] + (mv - Curve[i, 0]) * (Curve[i - 1, 1] - Curve[i, 1]) / (Curve[i - 1, 0] - Curve[i, 0]);
        return 0;
    }
}

public sealed class HidPpChannel : IDisposable
{
    const byte SoftwareId = 0x0B;      // distingue le nostre risposte da quelle per G HUB
    const int TimeoutMs = 400;

    readonly List<FileStream> streams = new List<FileStream>();
    readonly List<byte[]> buffers = new List<byte[]>();
    readonly List<IAsyncResult> reads = new List<IAsyncResult>();
    FileStream output;

    public HidPpChannel(List<HidInfo> collections)
    {
        try
        {
            foreach (var c in collections)
            {
                var s = Hid.Open(c.Path, c.InputLength);
                streams.Add(s);
                if (c.OutputLength == 20) output = s;
                var buf = new byte[c.InputLength];
                buffers.Add(buf);
                reads.Add(s.BeginRead(buf, 0, buf.Length, null, null));
            }
        }
        catch { Dispose(); throw; }
    }

    // false = nessuna risposta dal dispositivo; index 0 = funzione non presente.
    public bool Feature(byte dev, int id, out byte index)
    {
        byte[] r = Call(dev, 0, 0, (byte)(id >> 8), (byte)id);
        index = r == null ? (byte)0 : r[0];
        return r != null;
    }

    public byte[] Call(byte dev, byte feature, int function, params byte[] args)
    {
        byte fs = (byte)(function << 4 | SoftwareId);
        var req = new byte[20];
        req[0] = 0x11; req[1] = dev; req[2] = feature; req[3] = fs;
        args.CopyTo(req, 4);
        output.Write(req, 0, req.Length);
        output.Flush();

        var clock = Stopwatch.StartNew();
        while (true)
        {
            int left = TimeoutMs - (int)clock.ElapsedMilliseconds;
            if (left <= 0) return null;
            var handles = new WaitHandle[reads.Count];
            for (int i = 0; i < handles.Length; i++) handles[i] = reads[i].AsyncWaitHandle;
            int k = WaitHandle.WaitAny(handles, left);
            if (k == WaitHandle.WaitTimeout) return null;

            int n = streams[k].EndRead(reads[k]);
            byte[] m = buffers[k];
            buffers[k] = new byte[m.Length];
            reads[k] = streams[k].BeginRead(buffers[k], 0, buffers[k].Length, null, null);

            if (n < 7 || m[1] != dev) continue;
            if ((m[2] == 0x8F || m[2] == 0xFF) && m[3] == feature && m[4] == fs) return null;  // errore
            if (m[2] != feature || m[3] != fs) continue;                                     // non per noi
            var data = new byte[16];
            Array.Copy(m, 4, data, 0, Math.Min(16, n - 4));
            return data;
        }
    }

    public void Dispose()
    {
        foreach (var s in streams) s.Dispose();
    }
}

// ---------------------------------------------------------------- Batteria nota a Windows (Bluetooth)

public class WindowsProvider : IBatteryProvider
{
    static readonly Guid MouseClass = new Guid("4d36e96f-e325-11ce-bfc1-08002be10318");

    public void Read(List<HidInfo> hids, List<Battery> found)
    {
        bool logitechBt = found.Exists(delegate(Battery b) { return b.Bluetooth; });
        var seen = new HashSet<uint>();
        foreach (var mouse in Hid.DevNodes(MouseClass))
        {
            // La percentuale sta su un nodo "genitore" del mouse, di solito BTHLE\DEV_...
            string id = Hid.InstanceId(mouse);
            if (logitechBt && id.IndexOf("046D", StringComparison.OrdinalIgnoreCase) >= 0) continue;
            uint node = mouse;
            for (int depth = 0; depth < 5; depth++)
            {
                byte[] v = Hid.Property(node, Hid.BatteryKey);
                if (v != null && v.Length == 1 && v[0] <= 100)
                {
                    if (seen.Add(node))
                    {
                        byte[] n = Hid.Property(node, Hid.FriendlyNameKey);
                        string name = n == null ? "Bluetooth mouse" : Encoding.Unicode.GetString(n).TrimEnd('\0');
                        found.Add(new Battery { Name = name, Percent = v[0], Bluetooth = true, Source = "Windows" });
                    }
                    break;
                }
                if (Hid.CM_Get_Parent(out node, node, 0) != 0) break;
            }
        }
    }
}

// ---------------------------------------------------------------- Accesso a HID e dispositivi

public class HidInfo
{
    public string Path;
    public int Vendor, Product, UsagePage, Usage, InputLength, OutputLength, FeatureLength;
}

public static class Hid
{
    public static readonly PropertyKey BatteryKey =
        new PropertyKey { Fmt = new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"), Pid = 2 };
    public static readonly PropertyKey FriendlyNameKey =
        new PropertyKey { Fmt = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Pid = 14 };

    const int DIGCF_PRESENT = 2, DIGCF_DEVICEINTERFACE = 0x10;
    static readonly IntPtr Invalid = new IntPtr(-1);

    public static List<HidInfo> Enumerate()
    {
        var list = new List<HidInfo>();
        Guid guid;
        HidD_GetHidGuid(out guid);
        IntPtr set = SetupDiGetClassDevs(ref guid, null, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        if (set == Invalid) return list;
        try
        {
            var di = new InterfaceData { Size = Marshal.SizeOf(typeof(InterfaceData)) };
            for (int i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, i, ref di); i++)
            {
                int size;
                SetupDiGetDeviceInterfaceDetail(set, ref di, IntPtr.Zero, 0, out size, IntPtr.Zero);
                if (size <= 0) continue;
                IntPtr buf = Marshal.AllocHGlobal(size);
                try
                {
                    Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetail(set, ref di, buf, size, out size, IntPtr.Zero)) continue;
                    var info = Describe(Marshal.PtrToStringUni(new IntPtr(buf.ToInt64() + 4)));
                    if (info != null) list.Add(info);
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return list;
    }

    static HidInfo Describe(string path)
    {
        // Accesso 0: basta per leggere le caratteristiche, senza disturbare il dispositivo.
        using (var h = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
        {
            if (h.IsInvalid) return null;
            var a = new Attributes { Size = Marshal.SizeOf(typeof(Attributes)) };
            if (!HidD_GetAttributes(h, ref a)) return null;
            IntPtr pre;
            if (!HidD_GetPreparsedData(h, out pre)) return null;
            try
            {
                Caps c;
                if (HidP_GetCaps(pre, out c) != 0x00110000) return null;
                return new HidInfo { Path = path, Vendor = a.Vendor, Product = a.Product, UsagePage = c.UsagePage, Usage = c.Usage,
                    InputLength = c.InputLength, OutputLength = c.OutputLength, FeatureLength = c.FeatureLength };
            }
            finally { HidD_FreePreparsedData(pre); }
        }
    }

    // Percorso senza "&colNN" e senza il numero finale della raccolta.
    public static string InterfaceKey(string path)
    {
        string s = System.Text.RegularExpressions.Regex.Replace(path.ToLowerInvariant(), "&col[0-9a-f]+", "");
        return System.Text.RegularExpressions.Regex.Replace(s, "&[0-9a-f]+#\\{", "#{");
    }

    // Numero dell'interfaccia USB, oppure 0 se il dispositivo ne ha una sola.
    public static int InterfaceNumber(string path)
    {
        var m = System.Text.RegularExpressions.Regex.Match(path, "&mi_([0-9a-f]{2})", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return m.Success ? Convert.ToInt32(m.Groups[1].Value, 16) : 0;
    }

    // Senza accesso in lettura: Windows riserva per se' la raccolta "mouse", ma accetta le feature report.
    public static SafeFileHandle OpenForFeatures(string path)
    {
        return CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
    }

    [DllImport("hid.dll", SetLastError = true)] public static extern bool HidD_SetFeature(SafeFileHandle h, byte[] buf, int len);
    [DllImport("hid.dll", SetLastError = true)] public static extern bool HidD_GetFeature(SafeFileHandle h, byte[] buf, int len);

    public static FileStream Open(string path, int inputLength)
    {
        var h = CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero);
        if (h.IsInvalid) throw new IOException("Device not accessible, error " + Marshal.GetLastWin32Error());
        return new FileStream(h, FileAccess.ReadWrite, 1, true);
    }

    public static List<uint> DevNodes(Guid cls)
    {
        var list = new List<uint>();
        IntPtr set = SetupDiGetClassDevs(ref cls, null, IntPtr.Zero, DIGCF_PRESENT);
        if (set == Invalid) return list;
        var d = new DevInfo { Size = Marshal.SizeOf(typeof(DevInfo)) };
        for (int i = 0; SetupDiEnumDeviceInfo(set, i, ref d); i++) list.Add(d.DevInst);
        SetupDiDestroyDeviceInfoList(set);
        return list;
    }

    public static string InstanceId(uint node)
    {
        var sb = new StringBuilder(512);
        return CM_Get_Device_ID(node, sb, sb.Capacity, 0) == 0 ? sb.ToString() : "";
    }

    public static byte[] Property(uint node, PropertyKey key)
    {
        uint type;
        int size = 512;
        var buf = new byte[size];
        if (CM_Get_DevNode_Property(node, ref key, out type, buf, ref size, 0) != 0) return null;
        Array.Resize(ref buf, size);
        return buf;
    }

    [StructLayout(LayoutKind.Sequential)] public struct PropertyKey { public Guid Fmt; public uint Pid; }
    [StructLayout(LayoutKind.Sequential)] struct InterfaceData { public int Size; public Guid Guid; public int Flags; public IntPtr Reserved; }
    [StructLayout(LayoutKind.Sequential)] struct DevInfo { public int Size; public Guid Guid; public uint DevInst; public IntPtr Reserved; }
    [StructLayout(LayoutKind.Sequential)] struct Attributes { public int Size; public ushort Vendor, Product, Version; }
    [StructLayout(LayoutKind.Sequential)]
    struct Caps
    {
        public ushort Usage, UsagePage, InputLength, OutputLength, FeatureLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 27)] public ushort[] Rest;
    }

    [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("hid.dll")] static extern bool HidD_GetAttributes(SafeFileHandle h, ref Attributes a);
    [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr p);
    [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr p);
    [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr p, out Caps c);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFile(string name, uint access, int share, IntPtr sec, int mode, int flags, IntPtr template);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr SetupDiGetClassDevs(ref Guid g, string e, IntPtr parent, int flags);
    [DllImport("setupapi.dll", SetLastError = true)]
    static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr dev, ref Guid g, int i, ref InterfaceData d);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref InterfaceData d, IntPtr detail, int size, out int needed, IntPtr dev);
    [DllImport("setupapi.dll", SetLastError = true)]
    static extern bool SetupDiEnumDeviceInfo(IntPtr set, int i, ref DevInfo d);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    [DllImport("cfgmgr32.dll")] public static extern int CM_Get_Parent(out uint parent, uint node, int flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    static extern int CM_Get_Device_ID(uint node, StringBuilder buf, int len, int flags);
    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_DevNode_PropertyW")]
    static extern int CM_Get_DevNode_Property(uint node, ref PropertyKey key, out uint type, byte[] buf, ref int size, int flags);
}

// ---------------------------------------------------------------- Icona

public static class IconPainter
{
    // Sagoma di un mouse che si riempie dal basso, colorata in base alla carica.
    public static Bitmap Draw(int s, Battery b, bool stale, bool lightTaskbar)
    {
        var bmp = new Bitmap(s, s);
        bool gray = stale || b == null, low = !gray && !b.Charging && b.Percent <= 15;
        Color level = gray ? Color.Gray : b.Charging ? Color.FromArgb(56, 182, 255)
            : low ? Color.FromArgb(255, 69, 58) : b.Percent <= 30 ? Color.FromArgb(255, 159, 10) : Color.FromArgb(48, 209, 88);
        Color ink = gray ? Color.Gray : low ? level : lightTaskbar ? Color.FromArgb(30, 30, 30) : Color.White;

        int t = Math.Max(1, (int)Math.Round(s / 16.0));       // spessore del contorno
        int w = (int)Math.Round(s * 0.6875);
        if ((s - w) % 2 != 0) w++;                            // centrato su pixel interi
        int x = (s - w) / 2, m = 2 * t;

        using (var g = Graphics.FromImage(bmp))
        using (var inkBrush = new SolidBrush(ink))
        using (var levelBrush = new SolidBrush(level))
        using (var body = Capsule(x, 0, w, s))
        using (var hole = Capsule(x + t, t, w - 2 * t, s - 2 * t))
        using (var inside = Capsule(x + m, m, w - 2 * m, s - 2 * m))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            body.FillMode = FillMode.Alternate;
            body.AddPath(hole, false);
            g.FillPath(inkBrush, body);

            if (b != null)
            {
                float full = s - 2 * m, h = Math.Max(1, full * b.Percent / 100f);
                g.SetClip(new RectangleF(0, m + full - h, s, h));
                g.FillPath(levelBrush, inside);
                g.ResetClip();
            }

            if (b != null && b.Charging && !stale) Bolt(g, s / 2f, s / 2f, s * 0.7f, inkBrush);
            else
            {
                float wheel = w % 2 == 0 ? 2 : 1;
                g.FillRectangle(inkBrush, s / 2f - wheel / 2, s * 0.2f, wheel, s * 0.22f);
            }
        }
        return bmp;
    }

    static GraphicsPath Capsule(float x, float y, float w, float h)
    {
        var p = new GraphicsPath();
        p.AddArc(x, y, w, w, 180, 180);
        p.AddArc(x, y + h - w, w, w, 0, 180);
        p.CloseFigure();
        return p;
    }

    static void Bolt(Graphics g, float cx, float cy, float h, Brush ink)
    {
        float w = h * 0.62f;
        var pts = new[] {
            new PointF(cx + w * 0.15f, cy - h / 2), new PointF(cx - w / 2, cy + h * 0.1f), new PointF(cx - w * 0.02f, cy + h * 0.1f),
            new PointF(cx - w * 0.15f, cy + h / 2), new PointF(cx + w / 2, cy - h * 0.1f), new PointF(cx + w * 0.02f, cy - h * 0.1f) };
        using (var gap = new Pen(Color.Transparent, Math.Max(1.5f, h / 6)))
        {
            gap.LineJoin = LineJoin.Round;
            g.CompositingMode = CompositingMode.SourceCopy;    // stacca il fulmine dallo sfondo
            g.DrawPolygon(gap, pts);
            g.CompositingMode = CompositingMode.SourceOver;
        }
        g.FillPolygon(ink, pts);
    }
}

// Un mouse fermo si addormenta (il Superlight 2 dopo circa 90 secondi) e non risponde: non e' un guasto.
// L'ultima lettura resta valida e si riprova appena il puntatore si muove.
public class SleepTracker
{
    const int QuickTries = 3;
    static readonly TimeSpan QuickRetry = TimeSpan.FromSeconds(1), SlowRetry = TimeSpan.FromSeconds(30),
        MaxAge = TimeSpan.FromMinutes(30);

    public bool Waiting { get; private set; }
    public DateTime LastSeen { get; private set; }
    int missesWhileMoving;
    Point cursor;
    DateTime nextTry;

    public void Seen(DateTime now)
    {
        Waiting = false;
        missesWhileMoving = 0;
        LastSeen = now;
    }

    public void Missed(DateTime now, Point position)
    {
        if (Waiting && position != cursor) missesWhileMoving++;
        Waiting = true;
        cursor = position;
        nextTry = now + (missesWhileMoving < QuickTries ? QuickRetry : SlowRetry);
    }

    public bool ShouldRetry(DateTime now, Point position)
    {
        return Waiting && position != cursor && now >= nextTry;
    }

    // Grigia solo se il puntatore si muove ma il mouse continua a tacere, o se la lettura e' vecchia.
    public bool Unreachable(DateTime now)
    {
        return Waiting && (missesWhileMoving >= QuickTries || now - LastSeen > MaxAge);
    }
}

public class TrayForm : Form
{
    const int PollMs = 2 * 60 * 1000, LowPercent = 15;
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "MouseJuice";

    readonly NotifyIcon tray = new NotifyIcon();
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    readonly System.Windows.Forms.Timer wake = new System.Windows.Forms.Timer { Interval = 1000 };
    readonly SleepTracker sleep = new SleepTracker();
    readonly HashSet<string> warned = new HashSet<string>();
    List<Battery> last = new List<Battery>();
    bool reading, readAgain;

    public TrayForm()
    {
        ShowInTaskbar = false;
        CreateHandle();
        var menu = new ContextMenu();
        menu.Popup += delegate { FillMenu(menu); };
        FillMenu(menu);
        tray.ContextMenu = menu;
        tray.MouseClick += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) Poll(); };
        timer.Tick += delegate { Poll(); };
        // Attivo solo mentre il mouse non risponde; guarda il puntatore, senza interrogare il mouse.
        wake.Tick += delegate { if (!reading && sleep.ShouldRetry(DateTime.Now, Cursor.Position)) Poll(); };
        Render();
        tray.Visible = true;
        Poll();
    }

    protected override void SetVisibleCore(bool value) { base.SetVisibleCore(false); }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        // Dispositivo collegato o scollegato (es. cavo di ricarica): rilegge dopo un attimo.
        if (m.Msg == 0x0219)
        {
            if (reading) readAgain = true;
            else { timer.Stop(); timer.Interval = 2000; timer.Start(); }
        }
        if (m.Msg == 0x001A) Render();   // cambio tema chiaro/scuro
    }

    void Poll()
    {
        timer.Stop();
        if (reading) { readAgain = true; return; }
        reading = true;
        ThreadPool.QueueUserWorkItem(delegate
        {
            var found = Batteries.ReadAll(null);
            try { BeginInvoke((Action)delegate { Done(found); }); }
            catch (InvalidOperationException) { }    // in chiusura
        });
    }

    void Done(List<Battery> found)
    {
        reading = false;
        if (found.Count > 0) { last = found; sleep.Seen(DateTime.Now); }
        else sleep.Missed(DateTime.Now, Cursor.Position);
        wake.Enabled = sleep.Waiting;
        Render();
        foreach (var b in found)
        {
            if (b.Charging || b.Percent > LowPercent + 5) warned.Remove(b.Name);
            else if (b.Percent <= LowPercent && warned.Add(b.Name))
                tray.ShowBalloonTip(10000, Lang.T("Mouse battery low", "Batteria del mouse scarica"), b.ToString(), ToolTipIcon.Warning);
        }
        timer.Interval = readAgain ? 2000 : PollMs;
        readAgain = false;
        timer.Start();
    }

    Battery Lowest()
    {
        Battery low = null;
        foreach (var b in last) if (low == null || b.Percent < low.Percent) low = b;
        return low;
    }

    void Render()
    {
        object light = Registry.GetValue(
            @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0);
        using (var bmp = IconPainter.Draw(SystemInformation.SmallIconSize.Width, Lowest(), sleep.Unreachable(DateTime.Now), light is int && (int)light == 1))
        {
            IntPtr h = bmp.GetHicon();
            Icon old = tray.Icon;
            using (var tmp = Icon.FromHandle(h)) tray.Icon = (Icon)tmp.Clone();
            DestroyIcon(h);
            if (old != null) old.Dispose();
        }
        string text = string.Join("\n", last);
        if (last.Count == 0) text = Lang.T("No supported mouse found", "Nessun mouse compatibile trovato");
        else if (sleep.Waiting) text = Lang.T("Last reading ", "Ultima lettura ") + sleep.LastSeen.ToString("HH:mm") + "\n" + text;
        tray.Text = text.Length > 63 ? text.Substring(0, 62) + "…" : text;
    }

    void FillMenu(ContextMenu menu)
    {
        menu.MenuItems.Clear();
        if (last.Count == 0) menu.MenuItems.Add(new MenuItem(Lang.T("No supported mouse found", "Nessun mouse compatibile trovato")) { Enabled = false });
        foreach (var b in last) menu.MenuItems.Add(new MenuItem(b.ToString()) { Enabled = false });
        menu.MenuItems.Add("-");
        menu.MenuItems.Add(Lang.T("Refresh now", "Aggiorna ora"), delegate { Poll(); });
        bool auto;
        using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) auto = k != null && k.GetValue(RunName) != null;
        menu.MenuItems.Add(new MenuItem(Lang.T("Start with Windows", "Avvia con Windows"), delegate
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (auto) k.DeleteValue(RunName, false);
                else k.SetValue(RunName, "\"" + Application.ExecutablePath + "\"");
            }
        }) { Checked = auto });
        var language = new MenuItem(Lang.T("Language", "Lingua"));
        language.MenuItems.Add(new MenuItem("English", delegate { SetItalian(false); }) { RadioCheck = true, Checked = !Lang.Italian });
        language.MenuItems.Add(new MenuItem("Italiano", delegate { SetItalian(true); }) { RadioCheck = true, Checked = Lang.Italian });
        menu.MenuItems.Add(language);
        menu.MenuItems.Add(Lang.T("Exit", "Esci"), delegate { tray.Visible = false; Application.Exit(); });
    }

    void SetItalian(bool value)
    {
        Lang.Italian = value;
        Render();
    }

    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
}

public static class Program
{
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

    [STAThread]
    static void Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--status")   // diagnostica: MouseJuice.exe --status > status.txt
        {
            var clock = Stopwatch.StartNew();
            foreach (var b in Batteries.ReadAll(Console.WriteLine)) Console.WriteLine(b + " [" + b.Source + "]");
            Console.WriteLine("Read completed in " + clock.ElapsedMilliseconds + " ms");
            return;
        }
        bool first;
        using (new Mutex(true, "MouseJuice.SingleInstance", out first))
        {
            if (!first) return;
            SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.Run(new TrayForm());
        }
    }
}
