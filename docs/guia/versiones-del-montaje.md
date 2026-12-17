# Versiones del montaje

En **Archivo → Versiones del montaje** puedes guardar un corte para revisarlo antes de ensayar otro ritmo, cambiar el color o aplicar correcciones. Si el proyecto aún no tiene archivo, Rodaje te pedirá que lo guardes primero. Si estás en una sala, sal antes de gestionar las versiones locales.

## Guardar un corte

Escribe un nombre de hasta 64 caracteres, por ejemplo `Montaje sin narración`, y pulsa **Guardar versión**. La versión incluye los cambios pendientes de guardar. Puedes seguir trabajando, deshacerlos o guardar el proyecto como de costumbre.

## Una versión vertical, cuadrada o de retrato

Con el proyecto guardado y el módulo Visión instalado, selecciona uno o varios clips. En **Herramientas › Imagen › Reencuadre automático** elige el formato y marca **Guardar como versión independiente** antes de aplicar. La versión conserva el montaje completo. El formato cambia para toda la secuencia y el [seguimiento entre planos](seguimiento.md) se aplica a los clips que aceptes. El proyecto abierto conserva su encuadre. Recupera la versión como copia para ajustar el resto de los planos y revisar los títulos.

## Comparar dos cortes

Elige la **Versión de partida** y, en **Comparar con**, selecciona **Montaje actual** u otra versión. Los cambios se cuentan desde la primera hacia la segunda. Verás cuántos clips se añadieron, se quitaron o se modificaron, y hasta tres ejemplos con su pista y posición.

La duración corresponde a la secuencia activa. Un guion indica que esa secuencia no existe en uno de los cortes. Los totales de medios, pistas, transiciones y marcas abarcan el proyecto. Los recuentos resumen la edición y pueden coincidir aunque cambien otros ajustes o el contenido de un archivo de medios.

## Recuperar una versión

1. Selecciona como **Versión de partida** el corte que quieres recuperar.
2. Pulsa **Restaurar como copia**. Rodaje crea un proyecto junto al original. Si el nombre ya existe, añade un número.
3. En el aviso elige **Mostrar** para localizarlo o **Abrir copia** para editarlo. Hasta que decidas abrir la copia, el proyecto actual y sus cambios siguen en pantalla.

## Dónde quedan los archivos

Las versiones de `Corto.rodaje` se guardan en `Corto.versiones`, junto al proyecto. Cada una es un archivo `.rodaje` con fecha y nombre. El historial es independiente del autoguardado. Rodaje no lo envía a Sala. Si guardas el proyecto en una carpeta sincronizada, la sincronización externa también puede incluir estas versiones.

Las versiones hacen referencia a los mismos medios y recursos del proyecto. Si trasladas el montaje o haces una copia de seguridad, conserva la carpeta de versiones junto al proyecto y lleva también los originales. Al renombrar el proyecto, cambia el nombre de la carpeta para que vuelva a coincidir.
