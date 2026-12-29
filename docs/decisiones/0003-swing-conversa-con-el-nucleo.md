# 0003. La interfaz Swing conversa con el núcleo por JSON

Fecha: 2026-12-29
Estado: implementada

## Contexto

El documento pide el núcleo en C# y la interfaz de Linux en Java.

## Alternativas

- Un comando por acción: pediría la contraseña muchas veces y no informaría el avance.
- Un servicio con D-Bus o red local: más superficie de ataque.
- Un proceso `opengoback serve` por ventana, por entrada y salida estándar.

## Decisión

Un proceso por ventana. Con `pkexec` se pide la contraseña una vez y la interfaz no se ejecuta como root.

## Consecuencias

Otras interfaces pueden usar el mismo protocolo.
