// SPDX-License-Identifier: GPL-2.0-only
// Prove dei protocolli con mouse simulati: non sostituiscono la prova con il mouse vero.
using System;
using System.Collections.Generic;
using System.Drawing;

static class Tests
{
    static int failed;

    static void Check(string what, object actual, object expected)
    {
        bool ok = Equals(actual, expected);
        if (!ok) failed++;
        Console.WriteLine((ok ? "ok    " : "ERROR ") + what + (ok ? "" : ": " + actual + " instead of " + expected));
    }

    static string Show(Battery b) { return b == null ? "none" : b.Percent + (b.Charging ? "+" : "") + (b.Estimated ? "~" : ""); }

    // Razer simulato: risponde al report con stato, livello e carica dati.
    static Func<byte[], byte[]> Razer(byte level, byte charging, params byte[] firstStatuses)
    {
        int n = 0;
        return delegate(byte[] q)
        {
            var r = (byte[])q.Clone();
            r[0] = n < firstStatuses.Length ? firstStatuses[n] : (byte)2;
            n++;
            r[9] = q[7] == 0x80 ? level : charging;
            r[88] = RazerProvider.Checksum(r);
            return r;
        };
    }

    // Corsair simulato: proprieta' per posto; ogni pacchetto deve essere una lettura.
    static Func<byte[], byte[]> Corsair(Dictionary<int, int> values)
    {
        return delegate(byte[] q)
        {
            if (q[1] != 2) throw new Exception("not a read request");
            int v;
            var r = new byte[64];
            r[1] = 2;
            if (!values.TryGetValue((q[0] & 7) << 8 | q[2], out v)) { r[2] = 5; return r; }
            r[3] = (byte)v; r[4] = (byte)(v >> 8);
            return r;
        };
    }

    static int Main()
    {
        byte[] q = RazerProvider.Request(0x1F, 0x80);
        Check("Razer request", BitConverter.ToString(q, 0, 9), "00-1F-00-00-00-02-07-80-00");
        Check("Razer checksum", q[88], (byte)0x85);
        var m = new RazerProvider.Model(1, 0x1F, 0, 0, true, false, "R");
        Check("Razer full", Show(RazerProvider.Query(m, Razer(255, 0))), "100");
        Check("Razer half, charging", Show(RazerProvider.Query(m, Razer(128, 1))), "50+");
        Check("Razer busy, then answers", Show(RazerProvider.Query(m, Razer(51, 0, 1, 4))), "20");
        Check("Razer asleep", Show(RazerProvider.Query(m, Razer(51, 0, 4, 4, 4, 4, 4))), "none");
        Check("Razer not supported", Show(RazerProvider.Query(m, Razer(51, 0, 5))), "none");
        Check("Razer collection refuses", Show(RazerProvider.Query(m, delegate { return null; })), "none");
        Check("Razer broken checksum", Show(RazerProvider.Query(m, delegate { var r = new byte[90]; r[0] = 2; r[88] = 9; return r; })), "none");
        var ids = new HashSet<int>();
        foreach (var x in RazerProvider.Models) if (!ids.Add(x.Product)) Check("duplicate Razer id", x.Product, 0);

        string name; int iface; byte[] cmd;
        SteelSeriesProvider.Find(0x1838, out name, out iface, out cmd);
        Check("Aerox 3 receiver command", cmd[0], (byte)0xD2);
        Check("Aerox 3 at 75%", Show(SteelSeriesProvider.Decode(cmd, new byte[] { 0xD2, 16, 0 }, name)), "75");
        Check("Aerox 3 charging", Show(SteelSeriesProvider.Decode(cmd, new byte[] { 0xD2, 0x80 | 21, 0 }, name)), "100+");
        Check("Aerox 3 off", Show(SteelSeriesProvider.Decode(cmd, new byte[] { 0xD2, 0, 0 }, name)), "none");
        SteelSeriesProvider.Find(0x183A, out name, out iface, out cmd);
        Check("Aerox 3 cable command", cmd[0], (byte)0x92);
        SteelSeriesProvider.Find(0x1726, out name, out iface, out cmd);
        Check("Rival 650 interface", iface, 0);
        Check("Rival 650", Show(SteelSeriesProvider.Decode(cmd, new byte[] { 64, 0, 1 }, name)), "64+");

        var v = new Dictionary<int, int> { { 0x0F, 870 }, { 0x10, 2 } };
        Check("Corsair cable", Show(CorsairProvider.ReadBragi(Corsair(v), 0, "C")), "87");
        v[0x10] = 1;
        Check("Corsair charging", Show(CorsairProvider.ReadBragi(Corsair(v), 0, "C")), "87+");
        v[0x0F] = 5000;
        Check("Corsair impossible level", Show(CorsairProvider.ReadBragi(Corsair(v), 0, "C")), "none");
        // Tastiera al posto 1, Ironclaw al posto 2.
        var list = CorsairProvider.ReadReceiver(Corsair(new Dictionary<int, int> {
            { 0x36, 6 }, { 0x112, 0x1B6E }, { 0x10F, 500 }, { 0x212, 0x1B4C }, { 0x20F, 430 }, { 0x210, 2 } }));
        Check("Corsair receiver, mice only", list.Count == 1 ? list[0].Name + " " + Show(list[0]) : "" + list.Count, "Corsair Ironclaw RGB Wireless 43");
        list = CorsairProvider.ReadReceiver(Corsair(new Dictionary<int, int> { { 0x112, 0x1B5E }, { 0x10F, 1000 } }));
        Check("Corsair receiver without device list", list.Count == 1 ? Show(list[0]) : "" + list.Count, "100");
        Check("Dark Core", Show(CorsairProvider.DecodeDarkCore(new byte[] { 0x0E, 0x50, 0, 0, 3, 2 }, "D")), "50+~");
        Check("Dark Core off", Show(CorsairProvider.DecodeDarkCore(new byte[] { 0x0E, 0x50, 0, 0, 0, 0 }, "D")), "none");

        var t = new DateTime(2026, 1, 1, 12, 0, 0);
        Point still = new Point(5, 5), moved = new Point(9, 5);
        var s = new SleepTracker();
        s.Seen(t);
        s.Missed(t.AddMinutes(2), still);
        Check("asleep: icon keeps its color", s.Unreachable(t.AddMinutes(2)), false);
        Check("asleep: no retry while still", s.ShouldRetry(t.AddMinutes(9), still), false);
        Check("moved: retry within 2 seconds", s.ShouldRetry(t.AddMinutes(9), moved), true);
        s.Seen(t.AddMinutes(9));
        Check("awake: nothing pending", s.Waiting || s.Unreachable(t.AddHours(9)), false);
        s.Missed(t.AddMinutes(11), still);
        Check("old reading turns gray", s.Unreachable(t.AddMinutes(40)), true);
        for (int i = 1; i <= 3; i++) s.Missed(t.AddMinutes(11).AddSeconds(2 * i), new Point(i, 0));
        Check("moving but silent: gray", s.Unreachable(t.AddMinutes(12)), true);
        Check("moving but silent: slow retry", s.ShouldRetry(t.AddMinutes(11).AddSeconds(20), moved), false);
        Check("moving but silent: still retries", s.ShouldRetry(t.AddMinutes(12), moved), true);
        s.Seen(t.AddMinutes(13));
        Check("answers again: color back", s.Unreachable(t.AddMinutes(13)), false);

        Check("USB interface", Hid.InterfaceNumber(@"\\?\hid#vid_1532&pid_00e6&mi_03&col02#a&1&0&0001#{x}"), 3);
        Console.WriteLine(failed == 0 ? "All tests passed" : failed + " failed");
        return failed;
    }
}
