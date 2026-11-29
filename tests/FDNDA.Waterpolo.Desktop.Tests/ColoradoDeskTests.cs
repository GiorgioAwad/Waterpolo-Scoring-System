using FDNDA.Waterpolo.Application.Abstractions;
using FDNDA.Waterpolo.Application.Timing;
using FDNDA.Waterpolo.Desktop.ViewModels;
using FDNDA.Waterpolo.Domain.Common;
using FDNDA.Waterpolo.Infrastructure.Tests.Support;
using static FDNDA.Waterpolo.Desktop.ViewModels.ConnectionStatusViewModel;

namespace FDNDA.Waterpolo.Desktop.Tests;

/// <summary>
/// Hito B: la consola Colorado en la mesa y en el diagnóstico. La consola no emite durante el descanso
/// entre periodos y manda su propio periodo (docs/colorado-system6.md §7).
/// </summary>
public class ColoradoDeskTests
{
    private static readonly TimingView ConsoleLive = new(
        ClockSource.ColoradoSystem6, "Colorado System 6", SignalState.Live, null,
        new ClockReading(360_000), new ClockReading(28_000), null, TimingPrecision.Seconds, SourcePeriod: 1);

    private static readonly TimingView ConsoleInBreak = ConsoleLive with
    {
        Signal = SignalState.Intermission,
        GameClock = ClockReading.NotAvailable,
        ShotClock = ClockReading.NotAvailable,
        SourcePeriod = null,
    };

    [Fact]
    public async Task En_el_descanso_la_mesa_lo_dice_sin_alarma_y_sin_tiempos()
    {
        await using var storage = await TempStorage.CreateAsync();
        var desk = await new TestDesk(storage).SignInAsync(storage);
        var feed = new FakeTiming { Current = ConsoleLive };
        using var vm = Mesa(desk, storage, feed);

        feed.Raise(ConsoleInBreak);

        Assert.Equal("Descanso: la consola no envía tiempos", vm.SignalText);
        Assert.True(vm.IsSignalOk); // no se pinta como falla
        Assert.Null(vm.TimingNotice); // sin el aviso rojo de pérdida
        Assert.Equal(("--:--", "--"), (vm.GameClockText, vm.ShotClockText));
    }

    [Fact]
    public async Task La_mesa_avisa_si_el_periodo_de_la_consola_no_coincide_con_el_suyo_sin_cambiarlo()
    {
        await using var storage = await TempStorage.CreateAsync();
        var desk = await new TestDesk(storage).SignInAsync(storage);
        var feed = new FakeTiming { Current = ConsoleLive };
        using var vm = Mesa(desk, storage, feed);
        await desk.StartAsync(); // la mesa queda en el periodo 1

        Assert.Null(vm.PeriodMismatchText);

        feed.Raise(ConsoleLive with { SourcePeriod = 2 });
        Assert.Equal("La consola indica el periodo 2; la mesa está en el periodo 1. Revise si falta pulsar «Siguiente periodo».", vm.PeriodMismatchText);
        Assert.Equal(1, desk.Hub.Current!.CurrentPeriod); // la mesa no cambia sola

        feed.Raise(ConsoleLive with { SourcePeriod = 1 });
        Assert.Null(vm.PeriodMismatchText);
    }

    [Fact]
    public async Task Sin_partido_en_juego_no_hay_aviso_de_periodo()
    {
        await using var storage = await TempStorage.CreateAsync();
        var desk = await new TestDesk(storage).SignInAsync(storage);
        var feed = new FakeTiming { Current = ConsoleLive with { SourcePeriod = 3 } };
        using var vm = Mesa(desk, storage, feed);

        Assert.Null(vm.PeriodMismatchText);
    }

    [Fact]
    public void En_el_descanso_el_diagnostico_no_cuenta_una_contingencia()
    {
        var status = Status(new FakeTiming { Current = ConsoleLive }, out var timing);

        timing.Raise(ConsoleInBreak);

        var console = status.Item(ColoradoKey);
        Assert.Equal((ConnectionLevel.Ok, "En descanso"), (console.Level, console.StateText));
        Assert.Contains("descanso entre periodos", console.Detail, StringComparison.Ordinal);
        Assert.Equal((ConnectionLevel.Ok, "Descanso"), (status.Item(SignalKey).Level, status.Item(SignalKey).StateText));
        Assert.Equal(ConnectionLevel.Inactive, status.Item(GameClockKey).Level);
        Assert.Equal(ConnectionLevel.Inactive, status.Item(ShotClockKey).Level);
        Assert.DoesNotContain(status.History, e => e.Level is ConnectionLevel.Fault or ConnectionLevel.Warning);
    }

    [Fact]
    public void Con_la_consola_conectada_el_diagnostico_muestra_las_tramas_recibidas_y_descartadas()
    {
        var time = new ManualTimeProvider();
        var frames = new FakeFrames { Counters = new FrameCounters(1234, 0, 0, 0, null) };
        var status = StatusWithFrames(new FakeTiming { Current = ConsoleLive }, frames, time, out _);

        var console = status.Item(ColoradoKey);
        Assert.Equal((ConnectionLevel.Ok, "Conectada"), (console.Level, console.StateText));
        Assert.Contains("Tramas válidas: 1,234 · descartadas: 0 · bytes sueltos: 0 · reconexiones: 0.", console.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Las_tramas_descartadas_con_la_consola_conectada_se_anotan_en_el_historial_una_vez_por_minuto()
    {
        var time = new ManualTimeProvider();
        var frames = new FakeFrames { Counters = new FrameCounters(100, 0, 0, 0, null) };
        var status = StatusWithFrames(new FakeTiming { Current = ConsoleLive }, frames, time, out _);

        frames.Counters = new FrameCounters(110, 2, 0, 0, time.GetUtcNow());
        status.RefreshFrameCounters();
        time.AdvanceMs(10_000);
        frames.Counters = new FrameCounters(120, 3, 0, 0, time.GetUtcNow());
        status.RefreshFrameCounters(); // dentro del mismo minuto: no se anota otra vez
        var withinMinute = status.History.Count(e => e.Message.Contains("descartaron", StringComparison.Ordinal));
        time.AdvanceMs(60_000);
        status.RefreshFrameCounters();

        var entries = status.History.Where(e => e.Message.Contains("descartaron", StringComparison.Ordinal)).Select(e => e.Message).ToList();
        Assert.Equal(1, withinMinute);
        Assert.Equal(
            [
                "Consola Colorado System 6: se descartaron 1 trama dañada (en total 3); las lecturas válidas siguen llegando.",
                "Consola Colorado System 6: se descartaron 2 tramas dañadas (en total 2); las lecturas válidas siguen llegando.",
            ],
            entries);
        Assert.Equal(ConnectionLevel.Ok, status.Item(ColoradoKey).Level); // las lecturas válidas siguen: no es contingencia
        Assert.Contains("último descarte a las", status.Item(ColoradoKey).Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Si_solo_llegan_datos_danados_el_diagnostico_lo_distingue_de_no_recibir_nada()
    {
        var time = new ManualTimeProvider();
        var frames = new FakeFrames { Counters = new FrameCounters(50, 0, 0, 0, null) };
        var status = StatusWithFrames(new FakeTiming { Current = ConsoleLive }, frames, time, out var timing);
        var lost = ConsoleLive with { Signal = SignalState.Lost, GameClock = ClockReading.NotAvailable, ShotClock = ClockReading.NotAvailable };

        timing.Raise(lost);
        var silent = status.Item(ColoradoKey).StateText;

        frames.Counters = new FrameCounters(50, 4, 300, 0, time.GetUtcNow()); // p. ej. el cable en otro puerto de la consola
        status.RefreshFrameCounters();
        var damaged = (status.Item(ColoradoKey).Level, status.Item(ColoradoKey).StateText, status.Item(ColoradoKey).Detail);

        time.AdvanceMs(6_000); // dejan de llegar incluso los datos dañados
        status.RefreshFrameCounters();

        Assert.StartsWith("SIN DATOS", silent, StringComparison.Ordinal);
        Assert.Equal(ConnectionLevel.Fault, damaged.Level);
        Assert.StartsWith("DATOS DAÑADOS", damaged.StateText, StringComparison.Ordinal);
        Assert.Contains("COM PORT 2", damaged.Detail, StringComparison.Ordinal);
        Assert.Contains("descartadas: 4 · bytes sueltos: 300", damaged.Detail, StringComparison.Ordinal);
        Assert.StartsWith("SIN DATOS", status.Item(ColoradoKey).StateText, StringComparison.Ordinal);
        Assert.Contains(status.History, e => e.Message.StartsWith("Consola Colorado System 6: DATOS DAÑADOS", StringComparison.Ordinal));
    }

    [Fact]
    public void Sin_contadores_de_tramas_el_detalle_de_la_consola_no_cambia()
    {
        var status = Status(new FakeTiming { Current = ConsoleLive }, out _);

        Assert.Equal("Se reciben datos válidos de la consola.", status.Item(ColoradoKey).Detail);
    }

    private static ConnectionStatusViewModel StatusWithFrames(FakeTiming feed, FakeFrames frames, ManualTimeProvider time, out FakeTiming timing)
    {
        timing = feed;
        return WithImmediateContext(() => new ConnectionStatusViewModel(
            feed, new ScoreboardHost(), new FakeStorage(), time, watchStorage: false, frames: frames, watchFrames: false));
    }

    private sealed class FakeFrames : IFrameStatistics
    {
        public FrameCounters Counters { get; set; }
    }

    private static MesaViewModel Mesa(TestDesk desk, TempStorage storage, FakeTiming feed) =>
        WithImmediateContext(() => new MesaViewModel(desk.Operations, desk.Queries, desk.Hub, feed, null, desk.Operator,
            new ScoreboardHost(), new Prompts(), new ScoreboardSettings(),
            new AppInfo("Prueba", AppProfile.Produccion, storage.Root, storage.Paths.DatabasePath, 4, "", desk.Operator.Name)));

    private static ConnectionStatusViewModel Status(FakeTiming feed, out FakeTiming timing)
    {
        timing = feed;
        return WithImmediateContext(() => new ConnectionStatusViewModel(feed, new ScoreboardHost(), new FakeStorage(), new ManualTimeProvider(), watchStorage: false));
    }

    private static T WithImmediateContext<T>(Func<T> create)
    {
        var previous = SynchronizationContext.Current;
        try
        {
            SynchronizationContext.SetSynchronizationContext(new ImmediateContext());
            return create();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    private sealed class ImmediateContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback callback, object? state) => callback(state);
    }

    private sealed class ScoreboardHost : IScoreboardHost
    {
        public bool IsOpen => false;
        public IReadOnlyList<MonitorOption> GetMonitors() => [];
        public void Open(MonitorOption? monitor, bool fullScreen) { }
        public void Close() { }
        public event EventHandler<string>? Notice { add { } remove { } }
        public event EventHandler? StateChanged { add { } remove { } }
    }

    private sealed class Prompts : IPromptService
    {
        public string? AskReason(string title, string message) => "Motivo ficticio";
        public bool Confirm(string title, string message) => true;
        public void OpenFolder(string path) { }
    }

    private sealed class FakeStorage : IStorageProbe
    {
        public StorageStatus Check() => new(true, 80L * 1024 * 1024 * 1024, "G:");
    }

    private sealed class FakeTiming : ITimingFeed
    {
        public TimingView Current { get; set; } = null!;

        public event EventHandler<TimingView>? Changed;

        public void Raise(TimingView view)
        {
            Current = view;
            Changed?.Invoke(this, view);
        }
    }
}
