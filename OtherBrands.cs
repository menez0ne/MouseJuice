// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 menez0ne
//
// Batteria dei mouse Razer, SteelSeries e Corsair. Riscritto in C# nel dicembre 2026 a partire da:
//   Razer        OpenRazer, Copyright (c) 2015 Terri Cain e altri autori (GPL-2.0-or-later)
//                razer-battery-report, Copyright 2024 Timofey Gelazoniya (MIT)
//   SteelSeries  rivalcfg, Fabien Loison e altri autori (WTFPL)
//   Corsair      ckb-next, autori di ckb-next (GPL-2.0)
//                OpenRGB, Copyright 2022 Chris M (Dr_No) e altri autori (GPL-2.0-or-later)
// Vedi THIRD-PARTY-NOTICES.md. Vengono inviate solo richieste di lettura, mai modifiche alle impostazioni.
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

// Una raccolta HID con richieste e risposte a pacchetti, tutte con report ID 0.
public sealed class HidPipe : IDisposable
{
    readonly FileStream stream;
    readonly int outputLength;
    byte[] buffer;
    IAsyncResult read;

    public HidPipe(HidInfo d)
    {
        stream = Hid.Open(d.Path, d.InputLength);
        outputLength = d.OutputLength;
        buffer = new byte[d.InputLength];
        try { read = stream.BeginRead(buffer, 0, buffer.Length, null, null); }
        catch { stream.Dispose(); throw; }
    }

    // Prima risposta accettata da "match" (senza il report ID), oppure null allo scadere del tempo.
    public byte[] Call(byte[] request, int timeoutMs, Predicate<byte[]> match)
    {
        var packet = new byte[outputLength];
        Array.Copy(request, 0, packet, 1, request.Length);
        stream.Write(packet, 0, packet.Length);
        stream.Flush();
        int end = Environment.TickCount + timeoutMs;
        while (true)
        {
            int left = end - Environment.TickCount;
            if (left <= 0 || !read.AsyncWaitHandle.WaitOne(left)) return null;
            int n = stream.EndRead(read);
            var answer = new byte[Math.Max(0, n - 1)];
            Array.Copy(buffer, 1, answer, 0, answer.Length);
            read = stream.BeginRead(buffer, 0, buffer.Length, null, null);
            if (match(answer)) return answer;
        }
    }

    public void Dispose() { stream.Dispose(); }

    // Prova "query" sulle raccolte indicate finche' una risponde.
    public static bool TryEach(List<HidInfo> candidates, Predicate<HidPipe> query)
    {
        foreach (var d in candidates)
        {
            try { using (var pipe = new HidPipe(d)) if (query(pipe)) return true; }
            catch (IOException) { }                  // occupata, scollegata o non adatta
            catch (UnauthorizedAccessException) { }
        }
        return false;
    }

    // Raccolte riservate al produttore, adatte a richieste di almeno "size" byte.
    public static List<HidInfo> VendorCollections(List<HidInfo> hids, int vendor, int product, int iface, int size)
    {
        return hids.FindAll(delegate(HidInfo d)
        {
            return d.Vendor == vendor && d.Product == product && d.UsagePage >= 0xFF00
                && d.OutputLength > size && d.InputLength > size && (iface < 0 || Hid.InterfaceNumber(d.Path) == iface);
        });
    }

    // Lo stesso mouse puo' comparire due volte, via cavo e via ricevitore: si tiene la prima lettura.
    public static void Add(List<Battery> found, Battery b)
    {
        if (!found.Exists(delegate(Battery o) { return o.Name == b.Name; })) found.Add(b);
    }
}

// ---------------------------------------------------------------- Razer

public class RazerProvider : IBatteryProvider
{
    const byte BatteryLevel = 0x80, ChargingState = 0x84;
    public const int ReportLength = 90;

    public class Model
    {
        public readonly int Product, Interface, WaitMs;
        public readonly byte Transaction;
        public readonly bool HasCharging, Wired;
        public readonly string Name;

        public Model(int product, byte transaction, int iface, int waitMs, bool hasCharging, bool wired, string name)
        {
            Product = product; Transaction = transaction; Interface = iface; WaitMs = waitMs;
            HasCharging = hasCharging; Wired = wired; Name = name;
        }
    }

    public void Read(List<HidInfo> hids, List<Battery> found)
    {
        // Prima il cavo: se c'e', e' il collegamento che risponde.
        foreach (bool wired in new[] { true, false })
            foreach (var m in Models)
            {
                if (m.Wired != wired) continue;
                var candidates = hids.FindAll(delegate(HidInfo d)
                {
                    return d.Vendor == 0x1532 && d.Product == m.Product && d.FeatureLength > ReportLength
                        && Hid.InterfaceNumber(d.Path) == m.Interface;
                });
                // Su Windows di solito risponde la raccolta "mouse" (pagina 1, uso 2).
                candidates.Sort(delegate(HidInfo a, HidInfo b) { return IsMouse(b).CompareTo(IsMouse(a)); });
                foreach (var d in candidates)
                {
                    using (var h = Hid.OpenForFeatures(d.Path))
                    {
                        if (h.IsInvalid) continue;
                        int length = d.FeatureLength;
                        var b = Query(m, delegate(byte[] request)
                        {
                            var wire = new byte[length];
                            Array.Copy(request, 0, wire, 1, request.Length);
                            if (!Hid.HidD_SetFeature(h, wire, wire.Length)) return null;
                            Thread.Sleep(m.WaitMs);
                            Array.Clear(wire, 0, wire.Length);
                            if (!Hid.HidD_GetFeature(h, wire, wire.Length)) return null;
                            var answer = new byte[ReportLength];
                            Array.Copy(wire, 1, answer, 0, answer.Length);
                            return answer;
                        });
                        if (b == null) continue;
                        HidPipe.Add(found, b);
                        break;
                    }
                }
            }
    }

    static bool IsMouse(HidInfo d) { return d.UsagePage == 1 && d.Usage == 2; }

    // exchange: invia un report e restituisce la risposta, null se la raccolta non lo accetta.
    public static Battery Query(Model m, Func<byte[], byte[]> exchange)
    {
        int raw = Value(m, BatteryLevel, exchange);
        if (raw <= 0) return null;                    // 0: il mouse dorme o non risponde
        return new Battery
        {
            Name = m.Name, Percent = (raw * 100 + 127) / 255, Source = "Razer",
            Charging = m.HasCharging && Value(m, ChargingState, exchange) > 0
        };
    }

    static int Value(Model m, byte command, Func<byte[], byte[]> exchange)
    {
        byte[] request = Request(m.Transaction, command);
        for (int attempt = 0; attempt < 5; attempt++)
        {
            if (attempt > 0) Thread.Sleep(10);
            byte[] r = exchange(request);
            if (r == null) return -1;
            if (r[88] != Checksum(r) || r[6] != 0x07 || r[7] != command) continue;   // risposta di altri
            if (r[0] == 2) return r[9];
            if (r[0] != 1 && r[0] != 4) return -1;    // 1 occupato, 4 nessuna risposta: si riprova
        }
        return -1;
    }

    public static byte[] Request(byte transaction, byte command)
    {
        var r = new byte[ReportLength];
        r[1] = transaction; r[5] = 2; r[6] = 0x07; r[7] = command;
        r[88] = Checksum(r);
        return r;
    }

    public static byte Checksum(byte[] r)
    {
        byte x = 0;
        for (int i = 2; i < 88; i++) x ^= r[i];
        return x;
    }

    // Prodotto, transazione, interfaccia, attesa in ms, stato di carica leggibile, via cavo, nome.
    // Il collegamento Bluetooth passa da WindowsProvider.
    public static readonly Model[] Models = {
        new Model(0x001F, 0xFF, 0, 1, true, true, "Razer Naga Epic"),
        new Model(0x0024, 0xFF, 0, 1, true, true, "Razer Mamba 2012"),
        new Model(0x0025, 0xFF, 0, 1, true, false, "Razer Mamba 2012"),
        new Model(0x0032, 0xFF, 0, 1, true, true, "Razer Ouroboros"),
        new Model(0x003E, 0xFF, 0, 1, true, true, "Razer Naga Epic Chroma"),
        new Model(0x003F, 0xFF, 0, 1, true, false, "Razer Naga Epic Chroma"),
        new Model(0x0044, 0xFF, 0, 1, true, true, "Razer Mamba Chroma"),
        new Model(0x0045, 0xFF, 0, 1, true, false, "Razer Mamba Chroma"),
        new Model(0x0059, 0x3F, 0, 1, true, true, "Razer Lancehead"),
        new Model(0x005A, 0x3F, 0, 1, true, false, "Razer Lancehead"),
        new Model(0x0062, 0x1F, 0, 400, false, false, "Razer Atheris"),
        new Model(0x006F, 0x1F, 0, 31, true, false, "Razer Lancehead Wireless"),
        new Model(0x0070, 0x1F, 0, 31, true, true, "Razer Lancehead Wireless"),
        new Model(0x0072, 0x3F, 0, 31, true, false, "Razer Mamba Wireless"),
        new Model(0x0073, 0x3F, 0, 31, true, true, "Razer Mamba Wireless"),
        new Model(0x0077, 0x1F, 0, 31, true, false, "Razer Pro Click"),
        new Model(0x007A, 0xFF, 0, 60, true, true, "Razer Viper Ultimate"),
        new Model(0x007B, 0xFF, 0, 60, true, false, "Razer Viper Ultimate"),
        new Model(0x007C, 0x3F, 0, 60, true, true, "Razer DeathAdder V2 Pro"),
        new Model(0x007D, 0x3F, 0, 60, true, false, "Razer DeathAdder V2 Pro"),
        new Model(0x0080, 0x1F, 0, 31, true, true, "Razer Pro Click"),
        new Model(0x0083, 0xFF, 0, 31, false, false, "Razer Basilisk X HyperSpeed"),
        new Model(0x0086, 0x1F, 0, 31, true, true, "Razer Basilisk Ultimate"),
        new Model(0x0088, 0x1F, 0, 31, true, false, "Razer Basilisk Ultimate"),
        new Model(0x008F, 0x1F, 0, 1, true, true, "Razer Naga Pro"),
        new Model(0x0090, 0x1F, 0, 31, true, false, "Razer Naga Pro"),
        new Model(0x0094, 0x1F, 0, 400, false, false, "Razer Orochi V2"),
        new Model(0x009A, 0x1F, 0, 31, true, false, "Razer Pro Click Mini"),
        new Model(0x009C, 0x1F, 0, 31, false, false, "Razer DeathAdder V2 X HyperSpeed"),
        new Model(0x009E, 0x1F, 0, 60, true, true, "Razer Viper Mini SE"),
        new Model(0x009F, 0x1F, 0, 60, true, false, "Razer Viper Mini SE"),
        new Model(0x00A5, 0x1F, 0, 31, true, true, "Razer Viper V2 Pro"),
        new Model(0x00A6, 0x1F, 0, 31, true, false, "Razer Viper V2 Pro"),
        new Model(0x00A7, 0x1F, 0, 31, true, true, "Razer Naga V2 Pro"),
        new Model(0x00A8, 0x1F, 0, 31, true, false, "Razer Naga V2 Pro"),
        new Model(0x00AA, 0x1F, 0, 31, true, true, "Razer Basilisk V3 Pro"),
        new Model(0x00AB, 0x1F, 0, 31, true, false, "Razer Basilisk V3 Pro"),
        new Model(0x00AF, 0x1F, 0, 31, true, true, "Razer Cobra Pro"),
        new Model(0x00B0, 0x1F, 0, 31, true, false, "Razer Cobra Pro"),
        new Model(0x00B3, 0x1F, 0, 60, true, false, "Razer HyperPolling Wireless Dongle"),
        new Model(0x00B4, 0x1F, 0, 31, false, false, "Razer Naga V2 HyperSpeed"),
        new Model(0x00B6, 0x1F, 0, 31, true, true, "Razer DeathAdder V3 Pro"),
        new Model(0x00B7, 0x1F, 0, 31, true, false, "Razer DeathAdder V3 Pro"),
        new Model(0x00B8, 0x1F, 0, 60, false, false, "Razer Viper V3 HyperSpeed"),
        new Model(0x00B9, 0x1F, 0, 31, false, false, "Razer Basilisk V3 X HyperSpeed"),
        new Model(0x00BE, 0x1F, 0, 31, true, true, "Razer DeathAdder V4 Pro"),
        new Model(0x00BF, 0x1F, 0, 31, true, false, "Razer DeathAdder V4 Pro"),
        new Model(0x00C0, 0x1F, 0, 31, true, true, "Razer Viper V3 Pro"),
        new Model(0x00C1, 0x1F, 0, 60, true, false, "Razer Viper V3 Pro"),
        new Model(0x00C2, 0x1F, 0, 31, true, true, "Razer DeathAdder V3 Pro"),
        new Model(0x00C3, 0x1F, 0, 31, true, false, "Razer DeathAdder V3 Pro"),
        new Model(0x00C4, 0x1F, 0, 31, true, true, "Razer DeathAdder V3 HyperSpeed"),
        new Model(0x00C5, 0x1F, 0, 31, true, false, "Razer DeathAdder V3 HyperSpeed"),
        new Model(0x00C7, 0x1F, 0, 31, true, true, "Razer Pro Click V2 Vertical Edition"),
        new Model(0x00C8, 0x1F, 0, 31, true, false, "Razer Pro Click V2 Vertical Edition"),
        new Model(0x00CC, 0x1F, 0, 31, true, true, "Razer Basilisk V3 Pro 35K"),
        new Model(0x00CD, 0x1F, 0, 31, true, false, "Razer Basilisk V3 Pro 35K"),
        new Model(0x00D0, 0x1F, 0, 31, true, true, "Razer Pro Click V2"),
        new Model(0x00D1, 0x1F, 0, 31, true, false, "Razer Pro Click V2"),
        new Model(0x00D3, 0x1F, 0, 31, false, true, "Razer Basilisk Mobile"),
        new Model(0x00D4, 0x1F, 0, 31, false, false, "Razer Basilisk Mobile"),
        new Model(0x00D6, 0x1F, 0, 31, true, true, "Razer Basilisk V3 Pro 35K Phantom Green Edition"),
        new Model(0x00D7, 0x1F, 0, 31, true, false, "Razer Basilisk V3 Pro 35K Phantom Green Edition"),
        new Model(0x00DA, 0x1F, 0, 31, true, true, "Razer Cobra HyperSpeed"),
        new Model(0x00DB, 0x1F, 0, 31, true, false, "Razer Cobra HyperSpeed"),
        new Model(0x00DE, 0x1F, 0, 31, true, true, "Razer Viper V3 Pro SE"),
        new Model(0x00DF, 0x1F, 0, 60, true, false, "Razer Viper V3 Pro SE"),
        new Model(0x00E2, 0x1F, 3, 60, true, true, "Razer Basilisk V4 Pro"),
        new Model(0x00E3, 0x1F, 3, 60, true, false, "Razer Basilisk V4 Pro"),
        new Model(0x00E5, 0x1F, 3, 60, true, true, "Razer Viper V4 Pro"),
        new Model(0x00E6, 0x1F, 3, 60, true, false, "Razer Viper V4 Pro"),
        new Model(0x00E7, 0x1F, 0, 31, true, true, "Razer Naga V3 Pro"),
        new Model(0x00E8, 0x1F, 3, 100, true, false, "Razer Naga V3 Pro"),
    };
}

// ---------------------------------------------------------------- SteelSeries

public class SteelSeriesProvider : IBatteryProvider
{
    public void Read(List<HidInfo> hids, List<Battery> found)
    {
        foreach (var d in hids)
        {
            string name;
            int iface;
            byte[] command;
            if (d.Vendor != 0x1038 || !Find(d.Product, out name, out iface, out command)) continue;
            if (found.Exists(delegate(Battery o) { return o.Name == name; })) continue;
            HidPipe.TryEach(HidPipe.VendorCollections(hids, d.Vendor, d.Product, iface, 3), delegate(HidPipe pipe)
            {
                byte[] r = pipe.Call(command, 300, delegate { return true; });
                Battery b = r == null ? null : Decode(command, r, name);
                if (b != null) HidPipe.Add(found, b);
                return b != null;
            });
        }
    }

    public static Battery Decode(byte[] command, byte[] r, string name)
    {
        if (r.Length < 3) return null;
        bool old = command[0] == 0xAA;
        int percent = old ? r[0] : ((r[1] & 0x7F) - 1) * 5;
        if (percent <= 0 || percent > 100) return null;    // mouse spento o risposta non valida
        return new Battery { Name = name, Percent = percent, Charging = old ? r[2] != 0 : (r[1] & 0x80) != 0, Source = "SteelSeries" };
    }

    public static bool Find(int product, out string name, out int iface, out byte[] command)
    {
        iface = 3;
        byte cable = 0x92, radio = 0xD2;              // stesso comando, con il bit 0x40 via ricevitore
        command = new[] { cable };
        switch (product)
        {
            case 0x1838: case 0x1878: command[0] = radio; name = "SteelSeries Aerox 3 Wireless"; return true;
            case 0x183A: case 0x187A: name = "SteelSeries Aerox 3 Wireless"; return true;
            case 0x1852: case 0x185C: case 0x1860: command[0] = radio; name = "SteelSeries Aerox 5 Wireless"; return true;
            case 0x1854: case 0x185E: case 0x1862: name = "SteelSeries Aerox 5 Wireless"; return true;
            case 0x1858: case 0x1874: command[0] = radio; name = "SteelSeries Aerox 9 Wireless"; return true;
            case 0x185A: case 0x1876: name = "SteelSeries Aerox 9 Wireless"; return true;
            case 0x1840: command[0] = radio; name = "SteelSeries Prime Wireless"; return true;
            case 0x1842: name = "SteelSeries Prime Wireless"; return true;
            case 0x1848: command[0] = radio; name = "SteelSeries Prime Mini Wireless"; return true;
            case 0x184A: name = "SteelSeries Prime Mini Wireless"; return true;
        }
        command = new byte[] { 0xAA, 0x01 };
        switch (product)
        {
            case 0x1830: name = "SteelSeries Rival 3 Wireless"; return true;
            case 0x1872: name = "SteelSeries Rival 3 Wireless Gen 2"; return true;
            case 0x1726: case 0x172B: iface = 0; name = "SteelSeries Rival 650 Wireless"; return true;
        }
        name = null;
        return false;
    }
}

// ---------------------------------------------------------------- Corsair

public class CorsairProvider : IBatteryProvider
{
    const int Vendor = 0x1B1C, TimeoutMs = 400;
    const byte Level = 0x0F, Status = 0x10, ProductId = 0x12, Connected = 0x36;   // proprieta' "Bragi"

    static readonly int[] Receivers = { 0x1BA6, 0x1B66, 0x1B65, 0x1BDC, 0x2B00, 0x1B81, 0x1B7F };

    public void Read(List<HidInfo> hids, List<Battery> found)
    {
        var done = new HashSet<int>();
        foreach (var d in hids)
        {
            if (d.Vendor != Vendor || !done.Add(d.Product)) continue;
            int product = d.Product;
            bool receiver = Array.IndexOf(Receivers, product) >= 0;
            string bragi = BragiName(product), dark = DarkCoreName(product);
            if (receiver || bragi != null)
            {
                var list = HidPipe.VendorCollections(hids, Vendor, product, 1, 6);
                list.RemoveAll(delegate(HidInfo i) { return i.UsagePage != 0xFF42; });
                HidPipe.TryEach(list, delegate(HidPipe pipe)
                {
                    Func<byte[], byte[]> call = delegate(byte[] q)
                    {
                        // La risposta non ripete la proprieta', solo il comando (2 = lettura).
                        return pipe.Call(q, TimeoutMs, delegate(byte[] r) { return r.Length > 5 && r[1] == 2; });
                    };
                    var read = receiver ? ReadReceiver(call) : One(ReadBragi(call, 0, bragi));
                    foreach (var b in read) HidPipe.Add(found, b);
                    return read.Count > 0;
                });
            }
            else if (dark != null)
            {
                HidPipe.TryEach(HidPipe.VendorCollections(hids, Vendor, product, -1, 6), delegate(HidPipe pipe)
                {
                    byte[] r = pipe.Call(new byte[] { 0x0E, 0x50 }, TimeoutMs, delegate(byte[] a) { return a.Length > 5 && a[0] == 0x0E && a[1] == 0x50; });
                    Battery b = r == null ? null : DecodeDarkCore(r, dark);
                    if (b != null) HidPipe.Add(found, b);
                    return b != null;
                });
            }
        }
    }

    static List<Battery> One(Battery b)
    {
        var list = new List<Battery>();
        if (b != null) list.Add(b);
        return list;
    }

    // Un ricevitore puo' avere fino a 7 dispositivi, tastiere comprese: si leggono solo i mouse noti.
    public static List<Battery> ReadReceiver(Func<byte[], byte[]> call)
    {
        var list = new List<Battery>();
        int connected = Get(call, 0, Connected);
        if (connected < 0) connected = 1 << 1;        // non supportato: si prova il primo posto
        for (int slot = 1; slot <= 7; slot++)
        {
            if ((connected >> slot & 1) == 0) continue;
            string name = BragiName(Get(call, slot, ProductId));
            Battery b = name == null ? null : ReadBragi(call, slot, name);
            if (b != null) list.Add(b);
        }
        return list;
    }

    public static Battery ReadBragi(Func<byte[], byte[]> call, int slot, string name)
    {
        // Due letture uguali: se iCUE e' aperto potremmo ricevere una risposta destinata a lui.
        int level = Get(call, slot, Level);
        if (level <= 0 || level > 1000 || Get(call, slot, Level) != level) return null;
        return new Battery { Name = name, Percent = Math.Max(1, level / 10), Charging = Get(call, slot, Status) == 1, Source = "Corsair" };
    }

    // Valore a 16 bit di una proprieta', -1 se manca la risposta o c'e' un errore.
    static int Get(Func<byte[], byte[]> call, int slot, byte property)
    {
        byte[] r = call(new byte[] { (byte)(0x08 | slot), 0x02, property });
        return r == null || r[2] != 0 ? -1 : r[3] | r[4] << 8;
    }

    public static Battery DecodeDarkCore(byte[] r, string name)
    {
        int[] percent = { 0, 15, 30, 50, 100 };       // questi modelli danno solo cinque livelli
        if (r[4] == 0 || r[4] >= percent.Length) return null;
        return new Battery { Name = name, Percent = percent[r[4]], Charging = r[5] == 2, Estimated = true, Source = "Corsair" };
    }

    static string BragiName(int product)
    {
        switch (product)
        {
            case 0x1B4C: return "Corsair Ironclaw RGB Wireless";
            case 0x2B32: return "Corsair Ironclaw Wireless SE";
            case 0x1B5E: return "Corsair Harpoon RGB Wireless";
            case 0x1B80: return "Corsair Dark Core RGB Pro";
            case 0x1B7E: return "Corsair Dark Core RGB Pro SE";
            case 0x1BB5: return "Corsair M65 RGB Ultra Wireless";
            case 0x1BF1: return "Corsair M75 Wireless";
        }
        return null;
    }

    static string DarkCoreName(int product)
    {
        switch (product)
        {
            case 0x1B35: case 0x1B64: return "Corsair Dark Core RGB";
            case 0x1B4B: case 0x1B51: return "Corsair Dark Core RGB SE";
        }
        return null;
    }
}
