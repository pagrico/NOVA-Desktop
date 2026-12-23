# Arquitectura y estado

## Estructura

| Proyecto | Contenido |
|---|---|
| `src/NOVA.Core` | Motor sin interfaz: listado, búsqueda, comprimidos, duplicados, comparación, organizador, calculadora, ajustes |
| `src/NOVA.App` | WPF. `Files` explorador · `Desktop` dock, widgets, fondos y espacios · `Quick` lanzador · `Tools` herramientas · `Shell` integración con Windows · `Ui` temas y controles |
| `tests/NOVA.Tests` | Pruebas del motor y de las operaciones reales de Windows en carpetas temporales |

La idea inicial tenía 14 proyectos. Son dos porque todo se distribuye junto: más proyectos solo añadirían tiempo de compilación y de arranque. La frontera que importa es motor sin interfaz frente a aplicación.

## Decisiones

- **C# y WPF sobre .NET 10**, incluido en el instalador: no hay que instalar nada antes. A cambio, el instalador pesa unos 95 MB. Las actualizaciones bajan solo la diferencia.
- **Junto a Windows, no en su lugar.** El dock y los widgets son ventanas normales; no se inyecta código en `explorer.exe` ni se cambian archivos del sistema. Antes de tocar el fondo, los iconos o la barra se guarda cómo estaban.
- **Copiar, mover, borrar y renombrar con `IFileOperation`**, el mismo motor del Explorador: diálogos de conflicto, permisos y papelera conocidos. NOVA añade deshacer.
- **Dos dependencias**: SharpCompress (leer comprimidos) y Velopack (instalar y actualizar).
- **Ajustes en `%APPDATA%\NOVA\settings.json`**, con escritura atómica y copia `.bak` para recuperarse si se daña.
- **Actualizaciones por GitHub Releases.** Al etiquetar `v1.2.3`, GitHub prueba, compila y publica. La app comprueba el SHA-256 de cada paquete antes de aplicarlo.

## Seguridad de los comprimidos

Las rutas que intentan salir de la carpeta de destino (*Zip Slip*) se rechazan, hay límites de tamaño y proporción contra bombas de descompresión, y nada de lo extraído se ejecuta solo.

## Medidas

En un equipo de 16 hilos y 32 GB con Windows 11, versión final:

| Medida | Resultado |
|---|---|
| Arranque hasta ver el explorador | 1,1–1,4 s |
| Listar / ordenar / buscar en 20.000 archivos | 22 / 46 / 32 ms |
| Memoria privada con el explorador abierto | 130 MB |
| CPU en reposo, solo explorador | 0 % |
| CPU en reposo, dock y cuatro widgets | 0,2 % |
| Actualización con cambios pequeños | 106 KB |

## Comprobado

Pruebas automáticas; y a mano, con la aplicación en marcha: explorador, ZIP como carpeta y su vista previa, galería, dos paneles, herramientas, dock, widgets, lanzador, ajustes, temas, espacios y su activación automática, bienvenida y restauración del escritorio original. También instalar, actualizar, rechazar un paquete alterado y desinstalar.

## Pendiente o limitado

- Crear comprimidos con contraseña, y modificar 7Z o RAR (los ZIP sí se modifican).
- Firma digital del instalador: requiere un certificado de pago.
- El dock funciona con lectores de pantalla y control por voz, pero no se recorre con el teclado; todo lo que ofrece está también en el lanzador.
- Los emoji del tiempo salen en un solo color (limitación de WPF).
- Falta comprobar en uso real: aviso de unidad USB, orden automático de Descargas, historial del portapapeles, widget multimedia con música y monitores con escalas distintas.
- Fuera de esta versión: fondos de vídeo, herramientas de desarrollo (Git, SSH) y extensiones.
