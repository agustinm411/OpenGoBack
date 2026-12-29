# 0001. Capturar archivos en vez de sectores

Fecha: 2026-12-29
Estado: implementada

## Contexto

Norton GoBack registraba cada escritura del disco con un controlador propio.

## Alternativas

- Controlador de sectores: vuelve a cualquier instante. Exige código de kernel por sistema, firma de Microsoft, y un error puede dañar el disco.
- Instantáneas de Btrfs, LVM o VSS: rápidas, pero dependen de cómo se instaló cada equipo.
- Archivos con almacén propio: funciona igual en todos los equipos y permite recuperación selectiva.

## Decisión

Archivos con almacén propio. En Windows se usa VSS solo para leer.

## Consecuencias

Se vuelve a puntos creados, no a cualquier segundo. No se restauran particiones ni cargadores de arranque.
