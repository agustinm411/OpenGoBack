# Ficha del proyecto

- **Producto:** OpenGoBack 0.1.0.
- **Problema que resuelve:** deshacer fallos, borrados o infecciones volviendo a un estado anterior.
- **Modalidad:** proyecto nuevo, a partir del documento «OpenGoBack: Sistema de Restauración y Recuperación».
- **Plataformas:** Windows y Linux de escritorio.
- **Distribución:** GitHub, con `.deb` e instalador Inno Setup.
- **Stack:** .NET 10 (LTS, soporte hasta noviembre de 2028), WPF, Java 17 o posterior con Swing, SQLite del sistema.
- **Fuera de alcance por ahora:** nube, imágenes de disco, cifrado, otras distribuciones de Linux.
- **Tecnologías de asistencia objetivo:** NVDA, Narrador y Orca.
- **Identidad visual:** apariencia nativa de cada sistema. Icono provisorio. [PENDIENTE] aprobación.
- **Idiomas:** español, inglés y portugués. [PENDIENTE] revisión de portugués por una persona nativa.
- **Datos personales:** los puntos contienen archivos de la persona. Quedan en su equipo y no se transmiten.
- **Secretos:** ninguno.

## Estado de las características pedidas

| Característica | Estado |
|---|---|
| Instantáneas periódicas | Lista |
| Recuperación selectiva | Lista |
| Programación | Lista |
| Windows y Linux | Lista |
| Protección contra sobrescritura | Lista: solo lectura, verificación y puntos protegidos |
| Restauración desde el arranque | Linux: lista. Windows: experimental |
| Registro de cambios | Lista |

## Pruebas realizadas

| Qué | Dónde | Resultado |
|---|---|---|
| Pruebas del núcleo | Ubuntu 24.04 | Correctas |
| Pruebas del núcleo, con VSS y archivos en uso | Windows Server 2025 (compilación 26100), GitHub Actions | Correctas |
| Instalador, servicio, restauración y desinstalación | Windows Server 2025, GitHub Actions | Correctos |
| Paquete .deb, servicio y restauración | Ubuntu 24.04, GitHub Actions | Correctos |
| Interfaz WPF: capturas, nombres y orden en UI Automation | Windows Server 2025, GitHub Actions | Correcta |
| Crear y quitar la entrada de arranque de Windows, sin reiniciar | Windows Server 2025, GitHub Actions | Correcto |
| Restauración en el arranque, programada y con menú, con `/home` en otra partición | QEMU, kernel 6.8 | Correcta |
| Interfaz Swing: capturas y árbol AT-SPI | Ubuntu 24.04, Xvfb | Correcta |
| Lectores de pantalla en uso real (NVDA, Narrador, Orca) | | [PENDIENTE] |
| Menú de GRUB en un equipo real | | [PENDIENTE] |
| Restauración en el arranque de Windows (arrancar y restaurar) | | [PENDIENTE] |
