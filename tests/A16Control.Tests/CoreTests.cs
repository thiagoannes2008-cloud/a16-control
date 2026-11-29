using A16Control.Core;

namespace A16Control.Tests;

sealed class FakeWmi : IGbWmi
{
    public readonly List<(string Method, long Value)> Sets = [];
    public readonly Dictionary<string, int> Values = new();
    public readonly List<(int Index, int Temp, int Value)> FanWrites = [];
    public Dictionary<int, (int Temp, int Value)>? FanTable;   // null = la BIOS no deja leer la curva
    public bool Available() => true;
    public int? Get(string method, bool quiet = true) => Values.TryGetValue(method, out var v) ? v : null;
    public bool Set(string method, long value)
    {
        Sets.Add((method, value));
        return true;
    }
    public bool Invoke(string method, IReadOnlyDictionary<string, long> args)
    {
        if (method == "SetFanIndexValue")
        {
            var w = ((int)args["Index"], (int)args["Temperture"], (int)args["Value"]);
            FanWrites.Add(w);
            if (FanTable != null) FanTable[w.Item1] = (w.Item2, w.Item3);
        }
        return true;
    }
    public IReadOnlyDictionary<string, int>? Query(string method, string argName, long argValue) =>
        FanTable != null && method == "GetFanIndexValue" && FanTable.TryGetValue((int)argValue, out var p)
            ? new Dictionary<string, int> { ["Temperture"] = p.Temp, ["Value"] = p.Value } : null;
}

sealed class FakeSys : ISystemOps
{
    public bool Present = true;
    public bool Display;
    public List<GpuProc> Procs = [];
    public readonly List<string> PnpCalls = [];
    public readonly List<int> Killed = [];
    public bool PowerOffWorks = true;
    public bool GpuPresent() => Present;
    public string? NpcfId() => @"ACPI\NVDA0820\NPCF";
    public void Pnp(string args)
    {
        PnpCalls.Add(args);
        if (args == "/scan-devices" && PowerOffWorks) Present = !Present ? Present : Present;
    }
    public bool NvidiaDrivesDisplay(out string? which) { which = Display ? @"\\.\DISPLAY2" : null; return Display; }
    public List<GpuProc> GpuProcesses() => Procs;
    public bool Kill(int pid) { Killed.Add(pid); Procs.RemoveAll(p => p.Pid == pid); return true; }
    public void Sleep(int ms) { }
}

/// <summary>WMI que simula la BIOS apagando/encendiendo la GPU con SetNvPowerConfig.</summary>
sealed class GpuBiosWmi(FakeSys sys) : IGbWmi
{
    public readonly List<(string, long)> Sets = [];
    public int Mux;
    public bool Available() => true;
    public bool Invoke(string method, IReadOnlyDictionary<string, long> args) => true;
    public IReadOnlyDictionary<string, int>? Query(string method, string argName, long argValue) => null;
    public int? Get(string method, bool quiet = true) => method == "GetPEG2orSG2" ? Mux : null;
    public bool Set(string method, long value)
    {
        Sets.Add((method, value));
        if (method == "SetNvPowerConfig" && value == 3 && sys.PowerOffWorks) sys.Present = false;
        if (method == "SetNvPowerConfig" && value == 4) sys.Present = true;
        return true;
    }
}

sealed class FakeKeyboard : IKeyboardDevice
{
    public readonly List<string> Calls = [];
    public bool IsOpen => true;
    public string? Firmware => "0CDB";
    public bool SetEffect(byte type, byte speed, byte brightness, byte color, byte direction, bool save)
    { Calls.Add($"effect {type} {speed} {brightness} {color} {direction} {save}"); return true; }
    public bool SetPalette(byte index, byte r, byte g, byte b) { Calls.Add($"palette {index} {r} {g} {b}"); return true; }
    public bool SetAutoOff(bool on) { Calls.Add($"autooff {on}"); return true; }
    public KbState? ReadEffect() => null;
}

public class PerformanceTests
{
    [Theory]
    [InlineData(Perf.Gaming, false, Perf.Equilibrado)]
    [InlineData(Perf.Turbo, false, Perf.Equilibrado)]
    [InlineData(Perf.Silencioso, false, Perf.Silencioso)]
    [InlineData(Perf.Turbo, true, Perf.Turbo)]
    [InlineData(Perf.Equilibrado, true, Perf.Equilibrado)]
    public void Effective_NoGamingNiTurboConBateria(Perf pedido, bool ac, Perf esperado) =>
        Assert.Equal(esperado, PerformanceService.Effective(pedido, ac));

    [Fact]
    public void Turbo_SecuenciaComoGcc()
    {
        var w = new FakeWmi();
        PerformanceService.Apply(w, Perf.Turbo, ac: true, gpuOn: false, applyCpuLimits: true);
        Assert.Equal(
        [
            ("SetAutoFanStatus", 0), ("SetNvThermalTarget", 0), ("SetFixedFanSpeed", 229), ("SetGPUFanDuty", 229),
            ("SetStepFanStatus", 1), ("SetFixedFanStatus", 1), ("SetFanModeNotify", 3),
            ("SetApuParameter1", 80000), ("SetApuParameter2", 80000), ("SetApuParameter3", 25000),
        ], w.Sets);
    }

    [Fact]
    public void Silencioso_ConBateria_Usa30W()
    {
        var w = new FakeWmi();
        PerformanceService.Apply(w, Perf.Silencioso, ac: false, gpuOn: false, applyCpuLimits: true);
        Assert.Contains(("SetNvThermalTarget", 1L), w.Sets);
        Assert.Contains(("SetApuParameter1", 30000L), w.Sets);
        Assert.Contains(("SetApuParameter3", 15000L), w.Sets);
    }

    [Fact]
    public void ConDgpu_UsaColumnaDouble()
    {
        var w = new FakeWmi();
        PerformanceService.Apply(w, Perf.Gaming, ac: true, gpuOn: true, applyCpuLimits: true);
        Assert.Contains(("SetApuParameter2", 65000L), w.Sets);   // con dGPU, sPPT baja a 65 W
    }

    [Fact]
    public void SinPerfilVerificado_NoTocaLaCpu()
    {
        var w = new FakeWmi();
        PerformanceService.Apply(w, Perf.Turbo, ac: true, gpuOn: false, applyCpuLimits: false);
        Assert.DoesNotContain(w.Sets, s => s.Method.StartsWith("SetApuParameter"));
    }

    [Fact]
    public void NvPowerConfig_SoloSiLaBiosLoExpone()
    {
        var w = new FakeWmi();
        PerformanceService.Apply(w, Perf.Gaming, true, gpuOn: true, applyCpuLimits: false);
        Assert.DoesNotContain(w.Sets, s => s.Method == "SetNvPowerConfig");

        w.Values["GetNvPowerConfig"] = 0;
        PerformanceService.Apply(w, Perf.Gaming, true, gpuOn: true, applyCpuLimits: false);
        Assert.Contains(("SetNvPowerConfig", 1L), w.Sets);
    }
}

public class GpuTests
{
    [Fact]
    public void Apagar_DesactivaNpcf_YLlamaALaBios()
    {
        var sys = new FakeSys();
        var w = new GpuBiosWmi(sys);
        var r = new GpuService(w, sys).TurnOff(null, out _, out _);
        Assert.Equal(GpuResult.Ok, r);
        Assert.False(sys.Present);
        Assert.Contains(("SetNvPowerConfig", 3L), w.Sets);
        Assert.Equal("/disable-device \"ACPI\\NVDA0820\\NPCF\"", sys.PnpCalls[0]);
    }

    [Fact]
    public void Automatico_NuncaCierraProgramas()
    {
        var sys = new FakeSys { Procs = [new(1234, "juego")] };
        var w = new GpuBiosWmi(sys);
        var r = new GpuService(w, sys).TurnOff(null, out var msg, out _);
        Assert.Equal(GpuResult.Busy, r);
        Assert.Empty(sys.Killed);
        Assert.True(sys.Present);
        Assert.Contains("juego", msg);
    }

    [Fact]
    public void Manual_PreguntaYCierra()
    {
        var sys = new FakeSys { Procs = [new(1234, "juego")] };
        var w = new GpuBiosWmi(sys);
        var r = new GpuService(w, sys).TurnOff(_ => true, out _, out _);
        Assert.Equal(GpuResult.Ok, r);
        Assert.Equal([1234], sys.Killed);
    }

    [Fact]
    public void Manual_SiDiceQueNo_NoHaceNada()
    {
        var sys = new FakeSys { Procs = [new(1234, "juego")] };
        var w = new GpuBiosWmi(sys);
        Assert.Equal(GpuResult.Cancelled, new GpuService(w, sys).TurnOff(_ => false, out _, out _));
        Assert.Empty(w.Sets);
    }

    [Fact]
    public void ConMonitorEnLaNvidia_NoSeApaga()
    {
        var sys = new FakeSys { Display = true };
        var w = new GpuBiosWmi(sys);
        Assert.Equal(GpuResult.Error, new GpuService(w, sys).TurnOff(_ => true, out var msg, out _));
        Assert.Empty(w.Sets);
        Assert.Contains("pantalla", msg);
    }

    [Fact]
    public void EnModoSoloDgpu_NoSeApaga()
    {
        var sys = new FakeSys();
        var w = new GpuBiosWmi(sys) { Mux = 1 };
        Assert.Equal(GpuResult.Error, new GpuService(w, sys).TurnOff(_ => true, out _, out _));
        Assert.True(sys.Present);
    }

    [Fact]
    public void SiNoDesaparece_ReactivaNpcf()
    {
        var sys = new FakeSys { PowerOffWorks = false };
        var w = new GpuBiosWmi(sys);
        Assert.Equal(GpuResult.Error, new GpuService(w, sys).TurnOff(null, out _, out _));
        Assert.Contains("/enable-device \"ACPI\\NVDA0820\\NPCF\"", sys.PnpCalls);
    }

    [Fact]
    public void Encender()
    {
        var sys = new FakeSys { Present = false };
        var w = new GpuBiosWmi(sys);
        Assert.Equal(GpuResult.Ok, new GpuService(w, sys).TurnOn(out _));
        Assert.True(sys.Present);
        Assert.Contains(("SetNvPowerConfig", 4L), w.Sets);
    }
}

public class BatteryAndSensorTests
{
    [Fact]
    public void LimiteDeCarga()
    {
        var w = new FakeWmi();
        BatteryService.ApplyChargeLimit(w, 80);
        BatteryService.ApplyChargeLimit(w, 100);
        Assert.Equal([("SetChargePolicy", 4), ("SetChargeStop", 80), ("SetChargePolicy", 0), ("SetChargeStop", 100)], w.Sets);
    }

    [Fact]
    public void LeerLimite()
    {
        var w = new FakeWmi();
        w.Values["GetChargePolicy"] = 0; w.Values["GetChargeStop"] = 100;
        Assert.Equal(100, BatteryService.ReadChargeLimit(w));
        w.Values["GetChargePolicy"] = 4; w.Values["GetChargeStop"] = 80;
        Assert.Equal(80, BatteryService.ReadChargeLimit(w));
    }

    [Theory]
    [InlineData(2439, 2439)]     // lectura real del A16 3WH: la BIOS da las RPM tal cual
    [InlineData(2752, 2752)]
    [InlineData(0x2C0B, 2860)]   // otros modelos: 0x0B2C con los bytes invertidos
    [InlineData(0, 0)]
    [InlineData(0xFFFF, null)]
    public void Rpm_ConBytesInvertidos(int raw, int? esperado) => Assert.Equal(esperado, SensorService.Rpm(raw));

    [Fact]
    public void Toggle_DevuelveNullSiLaBiosNoLoTiene()
    {
        var w = new FakeWmi();
        var fn = BiosToggles.All.First(t => t.Key == "fnlock");
        Assert.Null(BiosToggles.Read(w, fn));
        w.Values["getFnKeyLockStatus"] = 1;
        Assert.True(BiosToggles.Read(w, fn));
    }
}

public class KeyboardTests
{
    [Fact]
    public void Paquete_ChecksumComoGcc()
    {
        // Lectura del efecto: 00 88 00 00 00 00 00 00 77
        Assert.Equal(new byte[] { 0, 0x88, 0, 0, 0, 0, 0, 0, 0x77 }, IteKeyboard.Packet(0x88));
        // Efecto ola, velocidad 6, brillo 50, color 1, dirección 0, guardar
        var p = IteKeyboard.Packet(0x08, 2, 3, 6, 50, 1, 0);
        Assert.Equal(0xFF - ((0x08 + 2 + 3 + 6 + 50 + 1 + 0) & 0xFF), p[8]);
    }

    [Theory]
    [InlineData(100, 1)]
    [InlineData(0, 11)]
    [InlineData(50, 6)]
    public void Velocidad(int pct, int esperado) => Assert.Equal(esperado, KeyboardService.SpeedByte(pct));

    [Theory]
    [InlineData(100, 50)]
    [InlineData(0, 0)]
    [InlineData(41, 20)]
    public void Brillo(int pct, int esperado) => Assert.Equal(esperado, KeyboardService.BrightnessByte(pct));

    [Fact]
    public void ColorLibre_VaPorLaPaleta()
    {
        var dev = new FakeKeyboard();
        var kb = new KeyboardService(dev);
        var s = new KeyboardSettings { Effect = KbEffect.Respiracion, Color = "#FF8000", Brightness = 100, Speed = 50, Direction = 0 };
        kb.Apply(s, ac: true, Perf.Equilibrado, null, 80);
        Assert.Equal(["palette 1 255 128 0", "effect 2 6 50 1 0 True"], dev.Calls);
    }

    [Fact]
    public void NoReenviaSiNadaCambia()
    {
        var dev = new FakeKeyboard();
        var kb = new KeyboardService(dev);
        var s = new KeyboardSettings();
        kb.Apply(s, true, Perf.Equilibrado, null, 80);
        kb.Apply(s, true, Perf.Equilibrado, null, 80);
        Assert.Equal(2, dev.Calls.Count);
    }

    [Fact]
    public void ApagadoConBateria()
    {
        var dev = new FakeKeyboard();
        var s = new KeyboardSettings { OffOnBattery = true };
        new KeyboardService(dev).Apply(s, ac: false, Perf.Silencioso, null, 50);
        Assert.Contains(dev.Calls, c => c.StartsWith("effect") && c.Split(' ')[3] == "0");
    }

    [Fact]
    public void ColorPorModo()
    {
        var dev = new FakeKeyboard();
        var s = new KeyboardSettings { Source = KbSource.ModoRendimiento };
        new KeyboardService(dev).Apply(s, true, Perf.Turbo, null, 50);
        Assert.Equal("palette 1 255 30 60", dev.Calls[0]);
    }

    [Fact]
    public void PrimerArranque_AdoptaLaLuzActual()
    {
        // Lectura real del A16: ola, velocidad 6, brillo 50, color 1, dirección 0
        var s = new KeyboardSettings();
        KeyboardService.Adopt(s, new KbState(0, 3, 6, 50, 1, 0));
        Assert.Equal(KbEffect.Ola, s.Effect);
        Assert.Equal(100, s.Brightness);
        Assert.Equal(6, KeyboardService.SpeedByte(s.Speed));
        Assert.Equal("#FF0000", s.Color);
        Assert.True(s.Known);
    }

    [Fact]
    public void EfectosMulticolor_NoPisanLaPaleta()
    {
        var dev = new FakeKeyboard();
        var s = new KeyboardSettings { Effect = KbEffect.Ola, Color = "#00FF88" };
        new KeyboardService(dev).Apply(s, true, Perf.Equilibrado, null, 80);
        Assert.Equal("palette 1 255 0 0", dev.Calls[0]);   // rojo de fábrica, no el color elegido
    }

    [Fact]
    public void ColorPorTemperatura()
    {
        Assert.Equal(KeyboardService.ParseColor("#1E64FF"), KeyboardService.CpuTempColor(30));
        Assert.Equal(KeyboardService.ParseColor("#FF1E1E"), KeyboardService.CpuTempColor(95));
        var mid = KeyboardService.CpuTempColor(67);
        Assert.True(mid.r > 0 && mid.g > 150);
    }
}

public class CustomProfileTests
{
    [Fact]
    public void VatiosFueraDeMargen_SeRecortan()
    {
        var p = SafeLimits.Sanitize(new CustomProfile { CpuFast = 150, CpuSlow = 120, CpuSustained = 60 }, gpuOn: false);
        Assert.Equal((80, 80, 25), (p.CpuFast, p.CpuSlow, p.CpuSustained));
        var q = SafeLimits.Sanitize(new CustomProfile { CpuFast = 5, CpuSlow = 1, CpuSustained = 0 }, gpuOn: false);
        Assert.Equal((30, 30, 15), (q.CpuFast, q.CpuSlow, q.CpuSustained));
    }

    [Fact]
    public void ConLaRtxEncendida_SostenidoMaximo65()
    {
        var p = SafeLimits.Sanitize(new CustomProfile { CpuFast = 80, CpuSlow = 80 }, gpuOn: true);
        Assert.Equal(65, p.CpuSlow);
    }

    [Fact]
    public void OrdenDeVatios_SostenidoNoSuperaAlPico()
    {
        var p = SafeLimits.Sanitize(new CustomProfile { CpuFast = 40, CpuSlow = 70, CpuSustained = 25 }, gpuOn: false);
        Assert.Equal(40, p.CpuSlow);
        Assert.True(p.CpuSustained <= p.CpuSlow);
    }

    [Fact]
    public void Curva_NoBajaDel25NiSeQuedaSinRefrigerarEnCaliente()
    {
        var c = FanCurve.Sanitize([new(60, 5), new(50, 10), new(70, 20), new(75, 20), new(76, 20), new(77, 20), new(78, 20), new(79, 20)]);
        Assert.All(c, p => Assert.InRange(p.Duty, SafeLimits.FanDutyMin, 100));
        Assert.True(c[0].Temp <= SafeLimits.FirstPointMaxTemp);
        for (int i = 1; i < c.Count; i++)
        {
            Assert.True(c[i].Temp > c[i - 1].Temp);
            Assert.True(c[i].Duty >= c[i - 1].Duty);
        }
        Assert.True(c[^1].Temp >= 85 && c[^1].Duty >= 80);
    }

    [Fact]
    public void Curva_SeEnviaComoGcc_15PuntosEscala229()
    {
        var pts = FanCurve.ToBiosPoints(FanCurve.Factory());
        Assert.Equal(15, pts.Count);
        Assert.Equal((40, 57), pts[0]);      // 25 % → 57
        Assert.Equal((89, 229), pts[14]);    // 100 % → 229, el último repetido
    }

    [Fact]
    public void Personalizado_EscribeCurvaYVatios()
    {
        var w = new FakeWmi();
        var prof = new CustomProfile { CpuFast = 70, CpuSlow = 60, CpuSustained = 22, Fans = FanControlMode.Curva };
        PerformanceService.Apply(w, Perf.Personalizado, ac: true, gpuOn: false, applyCpuLimits: true, prof, _ => { });
        Assert.Contains(("SetStepFanStatus", 1L), w.Sets);
        Assert.Contains(("SetFanModeNotify", 5L), w.Sets);
        Assert.Equal(15, w.FanWrites.Count);
        Assert.Contains(("SetApuParameter1", 70000L), w.Sets);
        Assert.Contains(("SetApuParameter2", 60000L), w.Sets);
        Assert.Contains(("SetApuParameter3", 22000L), w.Sets);
    }

    [Fact]
    public void Personalizado_NoReescribeSiLaBiosYaTieneLaCurva()
    {
        var w = new FakeWmi { FanTable = new() };
        var prof = new CustomProfile { Fans = FanControlMode.Curva };
        PerformanceService.Apply(w, Perf.Personalizado, true, false, true, prof, _ => { });
        PerformanceService.Apply(w, Perf.Personalizado, true, false, true, prof, _ => { });
        Assert.Equal(15, w.FanWrites.Count);   // solo la primera vez
    }

    [Fact]
    public void Personalizado_ConBateria_PasaAEquilibrado()
    {
        Assert.Equal(Perf.Equilibrado, PerformanceService.Effective(Perf.Personalizado, ac: false));
    }

    [Fact]
    public void GpuRango_DelDriverPeroNuncaMenosDe30()
    {
        Assert.Equal((30, 85), SafeLimits.GpuRange(new GpuPowerInfo(50, 5, 85, 57.4, 3)));
        var p = SafeLimits.Sanitize(new CustomProfile { GpuLimit = 200 }, false, new GpuPowerInfo(50, 5, 85, 57.4, 3));
        Assert.Equal(85, p.GpuLimit);
    }
}

public class SettingsTests
{
    [Fact]
    public void MigraConfigDeV1()
    {
        string f = Path.GetTempFileName();
        File.WriteAllText(f, "ModeAC=Turbo\r\nModeDC=Equilibrado\r\nGpuAuto=0\r\nChargeStop=80\r\nChargeKnown=1\r\n");
        var s = AppSettings.MigrateFromV1(f)!;
        File.Delete(f);
        Assert.Equal(Perf.Turbo, s.ModeAC);
        Assert.Equal(Perf.Equilibrado, s.ModeDC);
        Assert.False(s.GpuAuto);
        Assert.Equal(80, s.ChargeStop);
    }

    [Fact]
    public void ExportarEImportar()
    {
        var s = new AppSettings { ModeAC = Perf.Gaming, ChargeStop = 70 };
        s.Keyboard.Effect = KbEffect.Neon;
        var back = AppSettings.Import(s.Export())!;
        Assert.Equal(Perf.Gaming, back.ModeAC);
        Assert.Equal(70, back.ChargeStop);
        Assert.Equal(KbEffect.Neon, back.Keyboard.Effect);
    }

    [Fact]
    public void ImportarSaneaValoresPeligrosos()
    {
        var back = AppSettings.Import("""{ "ModeDC": "Turbo", "ChargeStop": 5 }""")!;
        Assert.Equal(Perf.Equilibrado, back.ModeDC);
        Assert.Equal(50, back.ChargeStop);
    }
}
