#!/bin/sh
# SPDX-License-Identifier: GPL-2.0-only
# Compila OpenGoBack y genera dist/opengoback_VERSIÓN_ARQ.deb. Requiere .NET SDK 10, JDK 17+, Maven, pandoc y dpkg-deb.
set -eu
cd "$(dirname "$0")/../.."
src=packaging/linux
version=$(sed -n 's/.*<Version>\(.*\)<\/Version>.*/\1/p' Directory.Build.props)
arch=${1:-$(dpkg --print-architecture)}
case $arch in amd64) rid=linux-x64 ;; arm64) rid=linux-arm64 ;; *) echo "Arquitectura no compatible: $arch" >&2; exit 1 ;; esac

dotnet publish src/OpenGoBack.Cli -c Release -r $rid -o dist/$rid -nologo -v q
mvn -q -B -f linux-gui/pom.xml package
packaging/build-docs.sh dist/docs

p=dist/deb; rm -rf $p
lib=$p/usr/lib/opengoback
install -Dm755 dist/$rid/opengoback $lib/opengoback
install -Dm644 linux-gui/target/opengoback-gui.jar $lib/opengoback-gui.jar
install -Dm755 $src/initramfs/hook $lib/initramfs/hook
install -Dm755 $src/initramfs/recovery $lib/initramfs/recovery
install -Dm755 $src/grub-entry $lib/grub-entry
install -Dm755 $src/opengoback-gui $p/usr/bin/opengoback-gui
ln -s ../lib/opengoback/opengoback $p/usr/bin/opengoback
install -Dm755 $src/opengoback-boot $p/usr/sbin/opengoback-boot
install -Dm644 $src/opengoback.service $p/usr/lib/systemd/system/opengoback.service
install -Dm644 $src/opengoback-user.service $p/usr/lib/systemd/user/opengoback.service
install -Dm644 $src/org.opengoback.policy $p/usr/share/polkit-1/actions/org.opengoback.policy
install -Dm644 $src/opengoback.desktop $p/usr/share/applications/opengoback.desktop
install -Dm644 packaging/opengoback.svg $p/usr/share/icons/hicolor/scalable/apps/opengoback.svg
install -Dm644 packaging/opengoback.png $p/usr/share/icons/hicolor/256x256/apps/opengoback.png
install -d $p/usr/share/doc/opengoback
install -m644 dist/docs/*.html $p/usr/share/doc/opengoback/
cat > $p/usr/share/doc/opengoback/copyright <<C
Format: https://www.debian.org/doc/packaging-manuals/copyright-format/1.0/
Upstream-Name: OpenGoBack
Source: https://github.com/agustinm411/OpenGoBack

Files: *
Copyright: OpenGoBack
License: GPL-2
 El texto completo está en /usr/share/common-licenses/GPL-2.
Comment: El ejecutable incluye el entorno de .NET, de Microsoft y la .NET Foundation, con licencia MIT.
C
install -d $p/DEBIAN
cat > $p/DEBIAN/control <<C
Package: opengoback
Version: $version
Architecture: $arch
Maintainer: OpenGoBack <https://github.com/agustinm411/OpenGoBack/issues>
Installed-Size: $(du -sk $p/usr | cut -f1)
Depends: libc6 (>= 2.31), libstdc++6, libsqlite3-0, libssl3t64 | libssl3
Recommends: default-jre | java17-runtime, libatk-wrapper-java, libatk-wrapper-java-jni, pkexec | policykit-1
Suggests: initramfs-tools, grub-common
Section: utils
Priority: optional
Homepage: https://github.com/agustinm411/OpenGoBack
Description: vuelve el sistema o tus archivos a un punto anterior
 Captura puntos de restauración periódicos, recupera archivos sueltos o
 todo el sistema, registra los cambios y permite restaurar antes de que
 arranque el sistema. Interfaz compatible con lectores de pantalla.
C
cat > $p/DEBIAN/postinst <<'C'
#!/bin/sh
set -e
if [ "$1" = configure ]; then
    if [ -d /run/systemd/system ]; then
        systemctl daemon-reload || true
        if [ -z "$2" ]; then systemctl enable --now opengoback.service || true
        else systemctl try-restart opengoback.service || true; fi
    fi
    # Actualiza el entorno de arranque solo si ya estaba instalado.
    if [ -e /boot/opengoback/initrd.img ]; then opengoback-boot install || echo "opengoback: no se pudo actualizar la recuperación en el arranque" >&2; fi
fi
C
cat > $p/DEBIAN/prerm <<'C'
#!/bin/sh
set -e
if [ "$1" = remove ]; then
    if [ -d /run/systemd/system ]; then systemctl disable --now opengoback.service || true; fi
    if [ -e /etc/grub.d/42_opengoback ]; then opengoback-boot remove || true; fi
fi
C
cat > $p/DEBIAN/postrm <<'C'
#!/bin/sh
set -e
if [ -d /run/systemd/system ]; then systemctl daemon-reload || true; fi
if [ "$1" = purge ] && [ -d /var/lib/opengoback ]; then
    echo "Tus puntos de restauración siguen en /var/lib/opengoback. Elimina esa carpeta si ya no los necesitas."
fi
C
chmod 755 $p/DEBIAN/postinst $p/DEBIAN/prerm $p/DEBIAN/postrm
dpkg-deb --root-owner-group --build $p "dist/opengoback_${version}_$arch.deb"
