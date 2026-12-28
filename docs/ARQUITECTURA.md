# Arquitectura y estado

## Estructura

| Proyecto | Contenido |
|---|---|
| `src/NOVA.Core` | Motor sin interfaz: listado, búsqueda, comprimidos, duplicados, comparación, organizador, calculadora, ajustes |
| `src/NOVA.App` | WPF. `Files` explorador · `Desktop` dock, widgets, fondos y espacios · `Arrange` ventanas · `Clips` portapapeles · `Quick` buscador y menú · `Tools` herramientas · `Shell` integración con Windows · `Ui` temas y controles |
| `tests/NOVA.Tests` | Pruebas del motor y de las operaciones reales de Windows en carpetas temporales |

La idea inicial tenía 14 proyectos. Son dos porque todo se distribuye junto: más proyectos solo añadirían tiempo de compilación y de arranque. La frontera que importa es motor sin interfaz frente a aplicación.

## Decisiones

- **C# y WPF sobre .NET 10**, incluido en el instalador: no hay que instalar nada antes. A cambio, el instalador pesa unos 95 MB. Las actualizaciones bajan solo la diferencia.
- **Junto a Windows, no en su lugar.** El dock y los widgets son ventanas normales; no se inyecta código en `explorer.exe` ni se cambian archivos del sistema. Antes de tocar el fondo, los iconos o la barra se guarda cómo estaban.
- **Módulos** (`Modules.cs`): una sola lista con lo que tiene ventana propia. De ella salen el buscador, el dock y los argumentos `NOVA.exe --windows`, así que un módulo nuevo se añade en un sitio.
- **Ventanas** (`Arrange`, motor en `WindowLayouts.cs` con pruebas). Las zonas se guardan en fracciones del área de trabajo, no en píxeles. NOVA no toca el acoplamiento de Windows (Win+flechas, arrastrar al borde): sus zonas solo salen con Mayús. Mueve las ventanas en otro hilo, porque una que no responde haría esperar, y descuenta el borde invisible que Windows les añade. «Recordar dónde dejo cada aplicación» viene apagado: muchas ya lo hacen solas.
- **Buscador** (`Quick/Finder.cs` busca, `QuickWindow` lo enseña). Cada tecla recorre índices en memoria, nunca el disco, y fuera del hilo de la interfaz; si llega otra letra, lo anterior se descarta. Las erratas solo se perdonan cuando nada se parece de verdad. Las categorías se ordenan por su mejor resultado.
- **Portapapeles** (`Clips`, reglas en `NOVA.Core/Clips.cs` con pruebas). De serie nada toca el disco; si se pide conservar algo, va cifrado con DPAPI en `%APPDATA%\NOVA\portapapeles.dat`. Se respeta la marca con la que los gestores de contraseñas piden no ser guardados. Lo delicado se reconoce con las cuentas de control de tarjetas e IBAN y el formato de las claves más conocidas: una contraseña suelta no se distingue de un texto cualquiera.
- **Herramientas** (`Tools`, motores en `NOVA.Core/Tools` con pruebas). `Toolbox.All` es la lista única: de ella salen la ventana y el buscador, y `Toolbox.Open(id, entrada)` es como las abren el explorador y el portapapeles. Las que ya existían (duplicados, espacio, carpetas, renombrar) conservan su ventana. El visor de textos grandes solo apunta dónde empieza una de cada 128 líneas y lee lo que se ve. El texto de la pantalla lo reconoce Windows y el audio y el vídeo los convierte Media Foundation: sin códecs ni servicios añadidos. Las contraseñas se copian marcadas para que ningún historial las guarde y se borran a los 30 segundos.
- **Multimedia** (`Media`, reglas en `NOVA.Core/Media` con pruebas). La biblioteca solo lee: guarda un índice en `%APPDATA%\NOVA\multimedia-indice.json` y, aparte, lo que es del usuario (favoritos, listas y por dónde iba). Solo mira los discos al abrir la ventana o cuando se pide, y un disco desconectado no vacía nada. Películas y series se reconocen por el nombre; no se consulta ningún servicio de internet. Los datos y las miniaturas los da Windows, salvo la fecha de las fotos JPEG, que se lee de su cabecera porque es mucho más rápido. Reproduce el motor de Windows; el vídeo lo dibuja la gráfica en una ventana hija, y como WPF no puede pintar encima, los subtítulos y los mandos a pantalla completa van en otra transparente.
- **Connect** (`Connect`, rutas en `NOVA.Core/Connect.cs` con pruebas). Conectar, pedir cuenta y desconectar son funciones de Windows (`WNet…`): NOVA no recibe ninguna contraseña. Buscar equipos es un gesto del usuario, solo en la red por la que se sale y como mucho a 1.022 direcciones: un ping, si responden los puertos 445 y 80, y el nombre que anuncian; en una red pública pregunta antes. Con la ventana cerrada no hay nada en marcha. Copiar y mover usan el mismo motor que NOVA Files, así que Ctrl+Z lo deshace.
- **Buzón del móvil** (`Connect/PhoneInbox.cs`, reglas en `NOVA.Core/Inbox.cs` con pruebas). Usa la nube que ya tenga el usuario, a través de la carpeta que sincroniza su aplicación: así no hay servidor de NOVA, ni claves que guardar, ni puertos abiertos, y el PC puede estar apagado. Mira cada 15 s, solo si está activado; recoge lo que no ha cambiado entre dos miradas y no borra el original hasta tener la copia entera.
- **Consultas al shell** (`Sta.Ask`). Todas en un hilo que no termina: con uno por llamada, el que acababa se llevaba el objeto COM que otro estaba usando.
- **Widgets en casillas.** `WidgetGrid` (motor, con pruebas) decide casillas y huecos; `WidgetLayout` las lleva a píxeles de cada monitor y deja libre el sitio del dock y de la barra de modos. Las coordenadas sueltas de versiones anteriores se convierten al arrancar.
- **Los monitores se guardan por su identificador, no por su número** (`Shell/Displays.cs`): Windows cambia el orden cada vez que se conecta o se apaga una pantalla. «Principal» es siempre el que lo sea en ese momento.
- **El diseño no cambia de casillas al cambiar de resolución.** Cada monitor recuerda con cuántas se hizo (`Look.Grids`); en una pantalla más pequeña o con otra escala se encoge todo por igual, así que nada se pisa y al volver queda idéntico. «Ordenar todos» lo rehace para la pantalla actual. Los widgets de un monitor apagado se enseñan en huecos libres del principal, sin guardarlo, y vuelven a su sitio cuando se enciende.
- **Lo del escritorio va debajo.** Widgets y barra de modos usan `DesktopLayer`: las ventanas los tapan y no quitan el foco. Por eso la barra no aparece sobre un juego o una ventana maximizada; ahí se cambia de modo desde el menú.
- **Grupos de aplicaciones.** El contenido (`AppGroups`) es común a todos los espacios; cada espacio decide si muestra el grupo y dónde.
- **Webs.** `WebLinks` solo admite direcciones http y https. `WebIcons` pide el logo a la propia web, una vez, y lo guarda en `logos`; no se usa ningún servicio de iconos de terceros. Si la web lo niega (Crunchyroll), se dibuja su inicial.
- **Lanzadera**: el widget Pantallas lee `%APPDATA%\Lanzadera\modos.json` (`modes`, `lastMode`) sin escribir nunca en él y pide el cambio con `Lanzadera.exe --modo <id>`, como sus accesos directos. Sin Lanzadera instalada no se ofrece. El modo marcado es el último aplicado, no una lectura de las pantallas. El reparto de las tarjetas según la forma del widget lo decide `ModeTiles.Fit`.
- **Personalizar un widget** (`CustomizeWindow`): los cambios se aplican con `WidgetWindow.Refresh()`, que no recrea el contenido si el widget define `Restyle`. Sin fondo, el marco sustituye en sus propios recursos `Text`, `Dim`, `Raised`… por tonos claros u oscuros según la luz del fondo de escritorio que tiene debajo (`Backdrop`, `Legibility`).
- **Ventanas propias en el dock.** `NovaWindow.Opened` las registra: sin barra de Windows, una ventana minimizada solo puede volver desde ahí.
- **El dock no se puede perder** (`Desktop/Dock.cs`). Hay uno por monitor y todos comparten una sola lectura de las ventanas abiertas. Cada tres segundos se comprueba que existen, que están en su sitio y por encima, y se repone lo que falte. Lo que decide si se aparta es la ventana que manda en su monitor, no la activa: así un vídeo a pantalla completa en una pantalla no afecta a la otra, y las ventanas invisibles o transparentes no cuentan. `WindowTracker.FillsScreen` distingue la pantalla completa de una ventana normal colocada a todo el monitor (con pruebas).
- **Nada de red en el hilo de la interfaz.** Preguntar por una carpeta de otro equipo apagado tarda decenas de segundos; `NetPath.FolderExists` lo hace aparte. Si la interfaz se para más de cinco segundos, queda escrito en el registro.
- **Arrancar con Windows usa una tarea de inicio de sesión** (`Shell/DesktopShell.cs`), no la clave Run: esa cola abre los programas de uno en uno y con retraso (medido: 32 s con veinte programas). La tarea se crea sin administrador, sale con prioridad por encima de lo normal y NOVA la devuelve a los diez segundos. Quien venía de la clave Run pasa solo a la tarea; si no se puede crear, se sigue usando la clave. Como puede abrirse antes que el Explorador, NOVA espera a que existan su barra y su fondo. El registro anota lo que ha tardado («Escritorio listo…»).
- **La tecla Windows se vuelve a pedir cada veinte segundos** (`Shell/WinKey.cs`), porque Windows retira la escucha sin avisar cuando el equipo va muy cargado.
- **La barra de Windows se oculta, no se elimina** (`Shell/Taskbar.cs`). Un segundo proceso de NOVA espera a que el principal termine y la devuelve aunque haya sido por un fallo; en ese caso, además, vuelve a abrir NOVA, salvo que llevara menos de un minuto en marcha. Sin dock no se oculta. Los avisos y los iconos junto al reloj siguen siendo de Windows: el centro de control los enseña un momento.
- **Los widgets van debajo de las ventanas** (`Desktop/DesktopLayer.cs`). Solo suben cuando Win+D pone el escritorio por encima de ellas; pulsar el fondo también lo deja activo, pero no cuenta. Windows no avisa si pasa de lo uno a lo otro, así que se mira cada 100 ms y solo mientras el escritorio está activo.
- **Fondos animados** (`Desktop/LiveWallpaper.cs`). Una ventana de NOVA colgada del escritorio, entre el fondo y los iconos, en su propio hilo; el vídeo lo decodifica y lo dibuja la gráfica. Debajo queda como fondo de Windows una imagen fija del vídeo, que también sirve para decidir el color del texto. Cada vídeo se decodifica una vez aunque esté en varios monitores, y se para cuando no se ve en ninguno: con algo a pantalla completa, con sus monitores tapados, con la sesión bloqueada o con batería. Los GIF se convierten una vez a MP4 (`GifVideo.cs`) porque el reproductor de Windows no los admite.
- **Un fondo por monitor** (`WallpaperSettings`): el general es el del monitor principal y `Monitors` guarda los demás. Al cambiar el principal, los que usaban el general reciben antes una copia, para que no cambien con él.
- **Las ventanas de administrador** no aceptan `ShowWindow` de NOVA: se minimizan y restauran con la misma orden que envía su botón (`WM_SYSCOMMAND`).
- **La tecla Windows se escucha con un gancho de teclado** en un hilo propio (`Shell/WinKey.cs`). Solo actúa con la tecla sola, con Windows+A y, si NOVA muestra las notificaciones, con Windows+N; no guarda ni registra lo que se teclea, y en Escritorio remoto deja pasar todo.
- **Las notificaciones son las de Windows** (`Shell/Toasts.cs`, `Desktop/Notices.cs`). NOVA las lee con la API pública y no guarda copias; borrar en su historial borra en Windows. Mientras sale un aviso, la ventana emergente de Windows se vuelve transparente, y se deja como estaba al cerrarse, al salir de NOVA, desde el vigilante si NOVA falla y al volver a arrancar. Al pulsar una tarjeta se pulsa la de Windows por accesibilidad, así se abre justo lo que anuncia. Las alarmas, las llamadas, los avisos con respuesta escrita y cualquier caso dudoso los enseña Windows.
- **Cambiar la salida de audio usa `IPolicyConfig`**, una interfaz de Windows no documentada: no existe una pública. Si un día deja de funcionar, falla solo esa lista.
- **Copiar, mover, borrar y renombrar con `IFileOperation`**, el mismo motor del Explorador: diálogos de conflicto, permisos y papelera conocidos. NOVA añade deshacer.
- **Compilación**: el código va ya compilado (ReadyToRun) y .NET solo recompila lo que se llama más de 1.000 veces; con el valor normal gastaba más de un segundo de CPU en cada arranque.
- **Tres dependencias**: SharpCompress (leer comprimidos), Velopack (instalar y actualizar) y ZXing.Net (códigos QR y de barras).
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
| Buscar un nombre entre 150.000 en el buscador, por tecla (con erratas) | 7–42 ms (hasta 21 ms más) |
| Memoria privada con el explorador abierto | 130 MB |
| CPU en reposo, solo explorador | 0 % |
| CPU en reposo, dock y cuatro widgets | 0,2 % |
| Arranque con 13 ventanas de escritorio: la primera / todas | 0,75 / 1,6 s |
| CPU gastada en ese arranque | 3,7 s (5,0 en la 1.0.18) |
| Memoria física propia tras ese arranque | 86 MB (101 en la 1.0.18) |
| CPU de abrir y cerrar 60 veces ajustes, menú, centro y explorador, arranque incluido | 14,8 s (24,0 en la 1.0.18) |
| Abrir NOVA Multimedia con 20.000 fotos sin indexar, hasta tenerlas todas (versión de pruebas) | 1,8 s |
| Actualización con cambios pequeños | 106 KB |

## Comprobado

Pruebas automáticas; y a mano, con la aplicación en marcha: explorador, ZIP como carpeta y su vista previa, galería, dos paneles, herramientas, dock, widgets, lanzador, ajustes, temas, espacios y su activación automática, bienvenida y restauración del escritorio original. También instalar, actualizar, rechazar un paquete alterado y desinstalar.

## Pendiente o limitado
- Multimedia: abre lo que Windows sepa leer; si falta un códec lo dice y ofrece otro programa. Las carátulas son las que haya en la carpeta o dentro del archivo. Sin probar con vídeo HDR ni con monitores de escala distinta.
- Connect: probado con el propio equipo como si fuera otro, un disco virtual y letras de red. Sin probar con un USB, un móvil, un NAS con contraseña ni la búsqueda en una red real. Los móviles los abre el Explorador de Windows, porque no son una carpeta de verdad. Solo busca en IPv4.
- Buzón del móvil: probado con una carpeta que hace de nube, no con una nube y un teléfono reales. No recoge subcarpetas ni documentos propios de Google (son enlaces).
- Herramientas: no se exporta a WebP, HEIC ni AVIF porque Windows no trae con qué; abrirlos depende de sus códecs. «Ocultar» en las capturas usa cuadros grandes, pero para algo muy delicado es mejor recortar. Falta probar la captura con monitores de escala distinta y con HDR.
- Portapapeles: los datos propios de un programa (celdas de Excel con fórmulas, capas de un editor) se guardan como texto con formato o como imagen, no como el original.
- Buscador: el índice cubre las carpetas personales y las favoritas del explorador, hasta 150.000 elementos, y se rehace cada diez minutos al usarlo; lo recién creado puede tardar en salir.
- Ventanas: las que se ejecutan como administrador no se dejan mover, y NOVA lo avisa. Una maximizada se recuerda como tal, pero no su tamaño anterior. Los perfiles no distinguen dos ventanas de un mismo programa más que por su orden. Probado con dos monitores al 100 %; falta con escalas distintas.
- Notificaciones: si Windows ya ha retirado el aviso, pulsarlo abre la aplicación y no el mensaje concreto; no hay forma pública de hacerlo. Las imágenes grandes y las barras de progreso no se enseñan, y el sonido lo pone Windows. Reconocer su ventana depende de detalles internos: si una versión de Windows los cambia, se verán las de Windows. Probado con avisos enviados desde un programa de prueba en Windows 11 (26300), con escala del 100 %.

- Crear comprimidos con contraseña, y modificar 7Z o RAR (los ZIP sí se modifican).
- Firma digital del instalador: requiere un certificado de pago.
- El dock funciona con lectores de pantalla y control por voz, pero no se recorre con el teclado; todo lo que ofrece está también en el lanzador.
- El centro de control enciende y apaga Bluetooth, pero conectar un dispositivo concreto se hace en la pantalla de Windows: no hay forma pública de hacerlo desde otra aplicación.
- El brillo se ajusta en monitores externos (DDC/CI, o el nivel de blanco de Windows si la pantalla está en HDR); la pantalla interna de un portátil no.
- Widget Pantallas: probado con una Lanzadera simulada; falta comprobar un cambio real y el arranque con Lanzadera cerrada.
- Color de texto automático: supone el fondo en «Rellenar» y no ve fondos animados de otros programas. Falta probar que se ajusta al cambiar de fondo con NOVA abierta.
- Cambio de pantallas: probado con pantallas simuladas (ordenador, el tamaño útil de una TV 4K al 175 %, todas, 720p y 4K) y con los identificadores de monitores reales; falta un cambio real a la tele, con su escala de verdad. Un monitor enchufado a otra salida de la gráfica cuenta como nuevo.
- Los emoji del tiempo salen en un solo color (limitación de WPF).
- Falta comprobar los widgets y la barra de modos con monitores de escala distinta entre sí, y soltar en un grupo archivos desde el Explorador.
- El dock se ha probado con ventanas de prueba que imitan juegos y vídeos a pantalla completa. Faltan juegos reales, el silencio de los avisos mientras se juega y la vuelta de una suspensión larga. Con un programa abierto como administrador delante, Windows no deja que NOVA reciba la tecla Windows.
- El arranque temprano se ha probado en un escritorio oculto que imita a Windows sin barra ni fondo todavía; falta medirlo en un inicio de sesión de verdad.
- Falta comprobar en uso real: que la barra vuelva a ocultarse tras reiniciarse el Explorador de Windows, los interruptores de Wi-Fi y Bluetooth, la batería, el aviso de una aplicación que pide atención, aviso de unidad USB, orden automático de Descargas, widget multimedia con música y monitores con escalas distintas.
- Fondos animados: siempre en «Rellenar» y sin sonido. Los formatos dependen de los códecs de Windows (MP4 con H.264 funciona siempre). Con un vídeo 4K, NOVA usa unos 350 MB más de memoria, y al quitarlo no la devuelve toda en el momento. Probado en Windows 11 (26300); falta en versiones anteriores, donde la capa del escritorio es otra, y la pausa con batería o con la sesión bloqueada. Si la pantalla se apaga sin bloquear la sesión, sigue reproduciendo.
- Fuera de esta versión: herramientas de desarrollo (Git, SSH) y extensiones.
