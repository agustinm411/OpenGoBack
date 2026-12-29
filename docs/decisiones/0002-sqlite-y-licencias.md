# 0002. SQLite del sistema y dependencias compatibles

Fecha: 2026-12-29
Estado: implementada

## Contexto

El proyecto usa GPL-2.0. La licencia Apache-2.0 es incompatible con ella, y la usan los paquetes habituales: SQLitePCLRaw (del que depende Microsoft.Data.Sqlite), Gson y FlatLaf.

## Alternativas

- Cambiar a GPL-2.0 o posterior, o agregar una excepción: contradice lo definido o lo complica.
- Prescindir de esos paquetes.

## Decisión

Un enlace propio y pequeño con la biblioteca SQLite de cada sistema, un lector JSON propio en Java y la apariencia GTK de Java.

## Consecuencias

El producto solo incluye componentes MIT (.NET). Las bibliotecas de prueba no se distribuyen.
