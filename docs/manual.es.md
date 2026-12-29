# Manual de OpenGoBack

Versión 0.1.0, diciembre de 2026.

OpenGoBack guarda puntos de restauración de tus carpetas y te permite volver a ellos. Sirve para deshacer cambios, recuperar archivos borrados o devolver el equipo a un estado que funcionaba.

**Importante:** los puntos se guardan en el mismo equipo. Si el disco falla, se pierden. OpenGoBack no reemplaza una copia de seguridad en otro disco.

## Primeros pasos

1. Abre OpenGoBack. En Windows pide permisos de administrador. En Linux administra solo tus archivos, salvo que elijas **Administrar todo el equipo** en el menú **Archivo**.
2. En la pestaña **Configuración**, revisa **Carpetas protegidas**. Usa **Agregar carpeta** o **Proteger todo el equipo**.
3. Presiona **Guardar configuración**.
4. Presiona Ctrl+N, escribe una descripción si quieres y acepta.

El primer punto tarda más, porque guarda todo. Los siguientes guardan solo lo que cambió.

## Crear puntos automáticamente

En **Configuración**, elige una opción en **Crear puntos automáticamente**: **Nunca**, **Cada cierto tiempo** o **Todos los días**. Si no hubo cambios, no se crea un punto nuevo.

Esto lo hace un servicio. La pestaña **Puntos de restauración** indica si la protección automática está activa.

- Windows y Linux (todo el equipo): el instalador activa el servicio. Empieza a crear puntos cuando guardas la configuración por primera vez.
- Linux, solo tus archivos: actívalo una vez con este comando:

```bash
systemctl --user enable --now opengoback
```

## Volver a un punto

1. En **Puntos de restauración**, selecciona un punto.
2. Presiona **Volver a este punto**.
3. Revisa la lista de cambios. Todavía no se modifica nada.
4. Desmarca **Eliminar lo creado después de ese punto** si quieres conservar los archivos nuevos.
5. Presiona **Restaurar ahora**.

Si dejas marcada **Crear antes un punto de seguridad**, puedes deshacer la restauración volviendo a ese punto.

## Restaurar el sistema al reiniciar

Es la forma recomendada si el punto incluye archivos del sistema. La restauración ocurre antes de que cargue el sistema, sin archivos en uso.

1. Una sola vez: menú **Herramientas**, **Instalar la recuperación en el arranque**.
2. Selecciona el punto y presiona **Volver a este punto**.
3. Presiona **Restaurar al reiniciar**.
4. Reinicia. La restauración empieza sola y luego el equipo vuelve a reiniciarse.

Para arrepentirte antes de reiniciar: **Herramientas**, **Cancelar la restauración al reiniciar**.

### Si el sistema no arranca

En el menú de arranque elige **OpenGoBack**. Aparece una lista numerada de puntos. Escribe el número, presiona Entrar y confirma escribiendo SÍ.

**Accesibilidad:** ese entorno muestra solo texto y no tiene lector de pantalla. Mientras el equipo funcione, usa **Restaurar al reiniciar**, que no requiere leer ni escribir nada durante el arranque.

### Requisitos

- Linux: Debian, Ubuntu o derivados, con GRUB e initramfs-tools.
- Windows: experimental, no se ha probado en un equipo real. No se instala si BitLocker protege la unidad del sistema. Prueba primero en un equipo sin datos importantes.

## Recuperar archivos sueltos

1. En **Puntos de restauración**, selecciona un punto y presiona **Explorar archivos**.
2. Recorre las carpetas con Entrar y vuelve con Retroceso, o escribe en **Buscar por nombre**.
3. Selecciona uno o más elementos.
4. Presiona **Restaurar en su lugar** o **Restaurar en otra carpeta**.

**Ver versiones** muestra todas las versiones guardadas de un archivo.

## Revisar los cambios

La pestaña **Registro de cambios** muestra los archivos creados, modificados, renombrados y eliminados, mientras el servicio está activo. En **Mostrar** puedes elegir también la actividad de OpenGoBack.

**Comparar con el anterior**, en **Puntos de restauración**, muestra las diferencias entre dos puntos.

## Controlar el espacio

- **Puntos que se conservan**, **Días que se conservan** y **Espacio máximo en MB** limitan lo guardado. Se aplican después de cada captura automática.
- Un punto protegido no se elimina automáticamente. Para protegerlo, presiona **Editar** y marca **Proteger**.
- El punto más reciente siempre se conserva.
- Si queda menos de un 5 % libre en el disco, no se crean puntos nuevos.

## Excluir archivos

En **Exclusiones** escribe una por línea:

- Una ruta completa excluye esa carpeta y todo su contenido. Admite `*`, por ejemplo `/home/*/Descargas`.
- Un nombre sin ruta excluye todo lo que se llame así, por ejemplo `node_modules` o `*.iso`.

Lo excluido no se guarda ni se elimina al restaurar.

## Teclado

| Tecla | Acción |
|---|---|
| Ctrl+N | Crear punto |
| F5 | Actualizar |
| F1 | Abrir este manual |
| Ctrl+RePág y Ctrl+AvPág (Linux), Ctrl+Tab (Windows) | Cambiar de pestaña |
| Entrar | En puntos, explorar archivos. En archivos, abrir la carpeta o ver versiones |
| Retroceso | En archivos, subir un nivel |
| Suprimir | En puntos, eliminar |
| Escape | Cerrar una ventana o cancelar una operación |

Los botones tienen tecla de acceso: Alt más la letra subrayada.

En Linux, Orca necesita el paquete `libatk-wrapper-java`. El instalador lo recomienda.

## Línea de comandos

`opengoback help` muestra todos los comandos. Ejemplo para ver qué cambiaría y luego restaurar una carpeta:

```bash
opengoback plan 3 ~/Documentos
```

```bash
opengoback restore 3 ~/Documentos --yes
```

Con `sudo`, o como administrador en Windows, se usan los puntos de todo el equipo.

## Problemas frecuentes

**Hay archivos que no se pudieron leer.** Al crear el punto se indica cuáles y por qué. Conservan su última versión guardada. Al restaurar todo, no se reemplazan si existen en el disco.

**Algunos archivos no se restauraron en Windows.** Si estaban en uso, se reemplazan al reiniciar.

**Los datos guardados están dañados.** Usa **Herramientas**, **Verificar los datos guardados**. Si hay daños, crea un punto nuevo para volver a guardar lo que aún existe.

**Desinstalé OpenGoBack y falta espacio.** Los puntos no se borran al desinstalar. Están en `/var/lib/opengoback`, `~/.local/share/opengoback` o `C:\ProgramData\OpenGoBack`.

## Privacidad

Los puntos incluyen copias de tus archivos, sin cifrar, en una carpeta a la que solo accede el administrador o tu usuario. OpenGoBack no envía datos a ninguna parte.

## Ayuda

Informa los problemas en <https://github.com/agustinm411/OpenGoBack/issues>.
