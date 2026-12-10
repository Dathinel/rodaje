namespace Rodaje.App.Services.Collab;

/// <summary>Lo que dice la fila de cada medio en «Busca tus archivos».</summary>
public static class MediaSearchText
{
    public const string Searching = "Buscando…";
    public const string Missing = "No está en tu equipo";
    public const string ProxyOnly = "Copia ligera recibida (el original sigue faltando)";

    /// <summary>Un medio que la búsqueda no encontró: sigue con su copia ligera, si la tiene, o no está.</summary>
    public static string Unfound(bool hasProxy) => hasProxy ? ProxyOnly : Missing;

    /// <summary>
    /// La fila cuando la búsqueda se cancela: la que seguía en «Buscando…» deja de decirlo (ya no busca nadie); las demás
    /// se quedan como estaban.
    /// </summary>
    public static string AfterCancel(string current, bool hasProxy) => current == Searching ? Unfound(hasProxy) : current;
}
