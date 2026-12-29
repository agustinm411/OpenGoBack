# Cómo colaborar

- Informa errores en *issues*. Indica sistema, versión y el resultado de `opengoback log`. Revisa que no incluya rutas privadas.
- Para cambios grandes, abre antes un *issue*.
- Cada cambio del núcleo necesita una prueba. Los errores que pueden perder datos tienen prioridad.
- Todo texto visible va en `i18n/`, en los tres idiomas. Una prueba comprueba que estén completos.
- La interfaz debe poder usarse solo con teclado y cada control debe tener nombre accesible. Prueba con NVDA u Orca si puedes.
- No agregues dependencias con licencia incompatible con GPL-2.0, como Apache-2.0. Mira la [decisión 0002](docs/decisiones/0002-sqlite-y-licencias.md).

## Agregar un idioma

1. Copia `i18n/en.json` con el código del idioma y tradúcelo.
2. Agrega el código en `I18n.Languages` (C#), `I18n.LANGUAGES` (Java) y las listas de Configuración de ambas interfaces.
