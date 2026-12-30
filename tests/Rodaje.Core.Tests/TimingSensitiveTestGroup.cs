namespace Rodaje.Core.Tests;

// CsCheck usa todos los procesadores por muestra: las barreras y mediciones necesitan CPU disponible.
// La concurrencia que comprueban estas pruebas se crea dentro de cada caso, no entre clases de xUnit.
[CollectionDefinition(nameof(TimingSensitiveTestGroup), DisableParallelization = true)]
public sealed class TimingSensitiveTestGroup
{
}
