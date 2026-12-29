# 0004. Entorno de arranque separado

Fecha: 2026-12-29
Estado: implementada en Linux, experimental en Windows

## Contexto

Hay que restaurar aunque el sistema no arranque, sin arriesgar el arranque normal.

## Decisión

- Linux: copia propia del kernel y del initramfs con OpenGoBack dentro. No cambia la imagen normal ni depende de actualizaciones.
- Windows: copia de WinRE con OpenGoBack y una entrada adicional.
- Se instala solo si la persona lo pide.
- **Restaurar al reiniciar** no requiere interacción, porque ese entorno no tiene lector de pantalla.

## Consecuencias

El entorno ocupa unos 45 MB en `/boot`. No funciona con BitLocker. En Linux requiere GRUB e initramfs-tools.
