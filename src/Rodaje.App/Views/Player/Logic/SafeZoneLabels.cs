namespace Rodaje.App.Views.Player;

/// <summary>
/// Etiquetas de esquina de las zonas seguras, sin WinUI: dos márgenes parecidos (los clásicos de 93 % y 90 %) dejaban una
/// etiqueta encima de la otra.
/// </summary>
public static class SafeZoneLabels
{
    /// <summary>
    /// La altura de una etiqueta de <paramref name="width"/>×<paramref name="height"/> que pide (<paramref name="left"/>,
    /// <paramref name="top"/>): baja bajo las ya puestas que pisa y queda apuntada en <paramref name="taken"/>. Nula si al
    /// bajar pasaría de <paramref name="bottom"/>, el borde de su zona.
    /// </summary>
    public static double? Place(List<(double Left, double Top, double Width, double Height)> taken, double left, double top, double width, double height, double bottom)
    {
        ArgumentNullException.ThrowIfNull(taken);
        double wanted = top;
        bool moved;
        do
        {
            moved = false;
            foreach ((double l, double t, double w, double h) in taken)
            {
                if (left < l + w && l < left + width && top < t + h && t < top + height)
                {
                    top = t + h;
                    moved = true;
                }
            }
        }
        while (moved);

        // En su sitio se dibuja aunque la zona sea más baja que el texto (como antes); bajada, solo si cabe.
        if (top != wanted && top + height > bottom)
        {
            return null;
        }

        taken.Add((left, top, width, height));
        return top;
    }
}
