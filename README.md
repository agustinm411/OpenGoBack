# OpenGoBack

Devuelve tu equipo o tus archivos a un punto anterior. Alternativa libre a Norton GoBack para Windows y Linux, con interfaz compatible con lectores de pantalla.

*English: OpenGoBack takes your computer or files back to an earlier point. See the [English manual](docs/manual.en.md).*

Versión 0.1.0. Es una primera versión: pruébala antes con datos que no te importe perder, y mantén una copia de seguridad en otro disco.

## Qué hace

- Crea puntos de restauración periódicos o cuando lo pides. Guarda solo lo que cambió, comprimido y sin duplicados.
- Restaura todo, o solo los archivos que elijas, en su lugar o en otra carpeta.
- Muestra qué cambiará antes de restaurar y crea un punto de seguridad para deshacer.
- Restaura antes de que cargue el sistema.
- Registra los archivos creados, modificados, renombrados y eliminados.
- Verifica los datos guardados con SHA-256.
- Está en español, inglés y portugués.

## Requisitos

| | Windows | Linux |
|---|---|---|
| Sistema | Windows 10 1809 o posterior, 64 bits | Debian 12, Ubuntu 22.04 o posteriores |
| Interfaz | Incluida (WPF) | Java 17 o posterior |
| Restauración en el arranque | Experimental, sin BitLocker | GRUB e initramfs-tools |

## Instalación

**Linux:** descarga el paquete `.deb` e instálalo:

```bash
sudo apt install ./opengoback_0.1.0_amd64.deb
```

**Windows:** ejecuta `OpenGoBack-0.1.0-setup.exe`. No está firmado, así que Windows mostrará una advertencia.

Por ahora los instaladores se generan en cada ejecución de [GitHub Actions](https://github.com/agustinm411/OpenGoBack/actions).

## Uso

Sigue el [manual de usuario](docs/manual.es.md).

## Compilación

Necesitas .NET SDK 10. En Linux, también JDK 17, Maven y pandoc:

```bash
packaging/linux/build-deb.sh
```

En Windows, con Inno Setup 6 para crear el instalador:

```powershell
packaging\windows\build.ps1
```

## Pruebas

```bash
dotnet test tests/OpenGoBack.Core.Tests
```

Cubren captura, restauración, retención, daños, enlaces, permisos, servicio y protocolo. La integración continua prueba además los instaladores en Linux y Windows.

## Estructura

- `src/OpenGoBack.Core`: núcleo en C#.
- `src/OpenGoBack.Cli`: línea de comandos, servicio y recuperación en el arranque.
- `src/OpenGoBack.Windows`: interfaz WPF.
- `linux-gui`: interfaz Swing.
- `i18n`: textos de todas las partes.
- `packaging`: instaladores y entorno de arranque.
- `docs`: [manual](docs/manual.es.md), [arquitectura](docs/arquitectura.md), [ficha](docs/ficha.md) y [decisiones](docs/decisiones/).

## Colaborar

Lee [CONTRIBUTING.md](CONTRIBUTING.md).

## Licencia

[GPL-2.0](LICENSE).
