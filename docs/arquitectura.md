# Arquitectura

Versión 0.1.0, diciembre de 2026.

## Componentes

- **Núcleo** (`OpenGoBack.Core`, C#): captura, restauración, almacén, registro, programación y textos. No depende de paquetes externos.
- **Ejecutable `opengoback`**: línea de comandos, servicio (`daemon`), protocolo para interfaces (`serve`) y recuperación (`recovery`).
- **Interfaz WPF**: usa el núcleo directamente, en el mismo proceso y con permisos de administrador.
- **Interfaz Swing**: inicia `opengoback serve` y conversa por entrada y salida estándar. Para administrar todo el equipo lo inicia con `pkexec`; la interfaz nunca se ejecuta como root.
- **Entorno de arranque**: en Linux, un kernel y un initramfs propios en `/boot/opengoback`. En Windows, una copia de WinRE.

## Carpeta de datos

`/var/lib/opengoback`, `~/.local/share/opengoback` o `C:\ProgramData\OpenGoBack`. Se cambia con `--data` o `OPENGOBACK_DATA`. Solo la abre su dueño o el administrador.

- `config.json`: configuración.
- `opengoback.db`: SQLite.
- `objects/`: bloques de hasta 4 MiB, comprimidos con zlib, de solo lectura y con su SHA-256 como nombre.
- `opengoback.lock` y `daemon.lock`: impiden operaciones simultáneas y servicios duplicados.
- `pending-restore.json`: restauración pedida para el próximo arranque.

## Modelo de datos

- `snapshots`: puntos, con las carpetas y exclusiones vigentes al crearlos.
- `versions`: cada versión de una ruta, válida desde el punto `from_id` hasta antes de `to_id`. Un archivo que no cambia ocupa una sola fila, aunque haya cientos de puntos.
- `objects`: bloques registrados.
- `skipped`: rutas que no se pudieron leer en cada punto.
- `changes` y `operations`: cambios en archivos y actividad.

`versions`, `skipped` y `changes` contienen rutas, que pueden revelar datos personales.

## Captura

1. Recorre las carpetas y compara tamaño, fechas y metadatos con la última versión. En Windows lee desde una instantánea de volumen (VSS).
2. Guarda los bloques nuevos.
3. Vacía los datos a disco y registra el punto en una sola transacción. Un corte de energía deja, como mucho, bloques sueltos que **Verificar** elimina.

Una ruta ilegible, o una carpeta protegida ausente, conserva su versión anterior: no se interpreta como borrado.

## Restauración

1. Crea el punto de seguridad.
2. Compara el punto con el disco y calcula el plan.
3. Elimina lo sobrante (solo en modo completo), escribe cada archivo en un temporal, comprueba su SHA-256 y lo pone en su lugar.
4. Aplica permisos y fechas de las carpetas al final.

Nunca elimina lo excluido, lo que no se pudo leer al capturar, los discos montados después ni `lost+found`. No escribe a través de enlaces que hayan reemplazado una carpeta.

## Protocolo `serve`

Una línea JSON por mensaje, en UTF-8:

```json
{"id":1,"method":"snapshots.create","params":{"label":"Antes de actualizar"}}
```

Respuestas: `{"id":1,"progress":{…}}`, `{"id":1,"result":{…}}` o `{"id":1,"error":{"code":"…","message":"…"}}`. `cancel` detiene una operación en curso. Los métodos están en `Api.cs`.

## Limitaciones conocidas

- Trabaja con archivos, no con sectores: no restaura particiones, tablas de disco ni cargadores de arranque.
- Los enlaces duros se restauran como archivos independientes.
- No guarda flujos alternativos de NTFS ni archivos que solo están en la nube.
- En Linux no guarda nombres de archivo que no sean UTF-8.
- En Linux no hay instantánea de volumen: un archivo que cambia durante la lectura se vuelve a leer y, si sigue cambiando, se avisa. Las bases de datos en uso conviene detenerlas antes.
- Los datos guardados no se cifran.
