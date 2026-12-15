using Offside.Core.Settings;

namespace Offside.Core.Tests.Settings;

public sealed class SettingsStoreTest : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "offside-tests-" + Guid.NewGuid().ToString("N"));

    private string FilePath => Path.Combine(folder, "settings.json");

    public void Dispose()
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public void SemFicheiroFicamAsDefinicoesPorOmissao()
    {
        var settings = new SettingsStore(FilePath).Load();
        Assert.Equal(new PlayerSettings(), settings);
        Assert.Equal(LatencyMode.Minimum, settings.Latency);
        Assert.Equal(StatsMode.Off, settings.Stats);
        Assert.True(settings.HardwareDecoding);
        Assert.Null(settings.Language);
        Assert.Equal(100, settings.Volume);
    }

    [Fact]
    public void GuardaELeAsMesmasDefinicoes()
    {
        var store = new SettingsStore(FilePath);
        var settings = new PlayerSettings(
            LatencyMode.Stable,
            FrameRateMode.OnlyIfSeamless,
            FormatPreference.Hls,
            HardwareDecoding: false,
            StatsMode.Always,
            VideoFit.Stretch,
            Diagnostics: true,
            Language: "pt",
            Volume: 40);
        store.Save(settings);
        Assert.Equal(settings, store.Load());
        Assert.Single(Directory.GetFiles(folder));
    }

    [Fact]
    public void AsEnumeracoesFicamPeloNome()
    {
        new SettingsStore(FilePath).Save(new PlayerSettings(Stats: StatsMode.OnZap));
        Assert.Contains("\"OnZap\"", File.ReadAllText(FilePath));
    }

    [Fact]
    public void NomesDesconhecidosVoltamAoValorPorOmissaoSoNesseCampo()
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(
            FilePath,
            """{"latency":"Turbo","stats":"ON_ZAP","videoFit":"Fill","format":1,"volume":"alto","language":""}""");
        var settings = new SettingsStore(FilePath).Load();
        Assert.Equal(LatencyMode.Minimum, settings.Latency);
        Assert.Equal(StatsMode.Off, settings.Stats);
        Assert.Equal(VideoFit.Fill, settings.VideoFit);
        Assert.Equal(FormatPreference.Automatic, settings.Format);
        Assert.Equal(100, settings.Volume);
        Assert.Null(settings.Language);
    }

    [Fact]
    public void UmFicheiroEstragadoDaAsDefinicoesPorOmissao()
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(FilePath, "{\"latency\":");
        Assert.Equal(new PlayerSettings(), new SettingsStore(FilePath).Load());
        File.WriteAllText(FilePath, "[]");
        Assert.Equal(new PlayerSettings(), new SettingsStore(FilePath).Load());
    }

    [Fact]
    public void GuardarAvisaQuemEstaAOuvir()
    {
        var store = new SettingsStore(FilePath);
        PlayerSettings? received = null;
        store.Changed += settings => received = settings;
        var saved = new PlayerSettings(Diagnostics: true);
        store.Save(saved);
        Assert.Equal(saved, received);
    }

    [Fact]
    public void OVolumeFicaEntreZeroECem()
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(FilePath, """{"volume":250}""");
        Assert.Equal(100, new SettingsStore(FilePath).Load().Volume);
        File.WriteAllText(FilePath, """{"volume":-5}""");
        Assert.Equal(0, new SettingsStore(FilePath).Load().Volume);
    }
}

public sealed class EnumCycleTest
{
    [Fact]
    public void OSeguinteDoUltimoEOPrimeiro()
    {
        Assert.Equal(StatsMode.OnZap, StatsMode.Off.Next());
        Assert.Equal(StatsMode.Always, StatsMode.OnZap.Next());
        Assert.Equal(StatsMode.Off, StatsMode.Always.Next());
        Assert.Equal(VideoFit.Fit, VideoFit.Stretch.Next());
    }

    [Fact]
    public void OsPerfisDeLatenciaSaoOsDaAppAndroid()
    {
        Assert.Equal(new LatencyProfile(3_000_000, 6_000, 1_500, 2_500, 4_000), LatencyMode.Minimum.Profile());
        Assert.Equal(new LatencyProfile(6_000_000, 8_000, 2_000, 3_000, 6_000), LatencyModes.Profile(LatencyMode.Balanced));
        Assert.Equal(new LatencyProfile(0, 12_000, 2_500, 4_000, 10_000), LatencyMode.Stable.Profile());
    }
}
