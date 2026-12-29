namespace Rodaje.Core.Serialization;

/// <summary>
/// Venció el presupuesto de adquisición de la exclusión antes de empezar a escribir: el destino, el temporal y el
/// respaldo no se tocaron. Deriva de <see cref="TimeoutException"/> para no romper a quien ya lo capturaba así.
/// </summary>
public sealed class SaveAcquisitionTimeoutException : TimeoutException
{
    public SaveAcquisitionTimeoutException()
        : this("No se pudo obtener la exclusión para guardar dentro del presupuesto de adquisición; no se modificó el archivo.")
    {
    }

    public SaveAcquisitionTimeoutException(string message)
        : base(message)
    {
    }

    public SaveAcquisitionTimeoutException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
