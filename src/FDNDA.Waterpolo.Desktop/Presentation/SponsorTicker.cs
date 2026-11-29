namespace FDNDA.Waterpolo.Desktop.Presentation;

/// <summary>Cómo se muestra la franja de auspiciadores: quieta y centrada, o en cinta continua.</summary>
/// <param name="Scrolls">Verdadero si los logos no entran y avanzan en cinta.</param>
/// <param name="Offset">Desplazamiento inicial de la fila (centrado si está quieta; 0 si avanza).</param>
/// <param name="Cycle">Tiempo en recorrer una vuelta completa (una fila de logos); cero si está quieta.</param>
public readonly record struct TickerPlan(bool Scrolls, double Offset, TimeSpan Cycle);

/// <summary>
/// Franja de auspiciadores del marcador del público. Si todos los logos entran, quedan quietos y
/// centrados; si no, avanzan de derecha a izquierda a velocidad constante y la fila se repite detrás de
/// sí misma, sin corte. Las medidas están en las unidades del diseño de 1920 × 1080.
/// </summary>
public static class SponsorTicker
{
    /// <summary>Velocidad de la cinta, en unidades del diseño por segundo (lenta, legible desde la tribuna).</summary>
    public const double SpeedPerSecond = 70;

    /// <summary>Calcula el plan para una fila de <paramref name="rowWidth"/> en una franja de <paramref name="viewportWidth"/>.</summary>
    public static TickerPlan Plan(double rowWidth, double viewportWidth)
    {
        if (rowWidth <= 0 || viewportWidth <= 0 || double.IsNaN(rowWidth) || double.IsNaN(viewportWidth))
        {
            return new TickerPlan(false, 0, TimeSpan.Zero);
        }

        if (rowWidth <= viewportWidth + 0.5)
        {
            return new TickerPlan(false, (viewportWidth - rowWidth) / 2, TimeSpan.Zero);
        }

        return new TickerPlan(true, 0, TimeSpan.FromSeconds(rowWidth / SpeedPerSecond));
    }
}
