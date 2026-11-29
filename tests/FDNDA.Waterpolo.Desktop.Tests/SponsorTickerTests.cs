using FDNDA.Waterpolo.Desktop.Presentation;

namespace FDNDA.Waterpolo.Desktop.Tests;

/// <summary>
/// Franja de auspiciadores del marcador: quieta y centrada si los logos entran; en cinta continua si no.
/// Medidas en unidades del diseño 1920 × 1080 (franja útil de 1766).
/// </summary>
public class SponsorTickerTests
{
    private const double Franja = 1766;

    [Fact]
    public void Si_los_logos_entran_quedan_quietos_y_centrados()
    {
        var plan = SponsorTicker.Plan(rowWidth: 966, viewportWidth: Franja);

        Assert.False(plan.Scrolls);
        Assert.Equal(400, plan.Offset);
        Assert.Equal(TimeSpan.Zero, plan.Cycle);
    }

    [Fact]
    public void Una_fila_justo_del_ancho_de_la_franja_no_avanza()
    {
        Assert.False(SponsorTicker.Plan(Franja, Franja).Scrolls);
    }

    [Fact]
    public void Si_no_entran_avanzan_una_fila_por_vuelta_a_velocidad_constante()
    {
        var corta = SponsorTicker.Plan(rowWidth: 2100, viewportWidth: Franja);
        var larga = SponsorTicker.Plan(rowWidth: 4200, viewportWidth: Franja);

        Assert.True(corta.Scrolls);
        Assert.Equal(0, corta.Offset);
        Assert.Equal(TimeSpan.FromSeconds(2100 / SponsorTicker.SpeedPerSecond), corta.Cycle);
        Assert.Equal(corta.Cycle * 2, larga.Cycle); // el doble de logos tarda el doble: misma velocidad en pantalla
    }

    [Theory]
    [InlineData(0, Franja)]
    [InlineData(1200, 0)]
    [InlineData(double.NaN, Franja)]
    public void Sin_medidas_validas_no_hay_cinta(double rowWidth, double viewportWidth)
    {
        var plan = SponsorTicker.Plan(rowWidth, viewportWidth);

        Assert.False(plan.Scrolls);
        Assert.Equal(TimeSpan.Zero, plan.Cycle);
    }
}
