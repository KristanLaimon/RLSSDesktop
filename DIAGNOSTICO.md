# RL Sideswipe en Windows

Desde la raíz del proyecto ejecuta `./Run-Sideswipe.ps1`. La compilación local llega al menú en español de México y muestra los FPS arriba a la izquierda. Con `./Run-Sideswipe.ps1 -HideFps` se oculta el contador.

## Rendimiento en Windows

El lanzador solicita la GPU de alto rendimiento en equipos híbridos. Windows y el controlador eligen el adaptador. En este equipo se verificó actividad de Lunaria en la RTX 3050. La CPU traduce el código ARM64 a x86-64 y la GPU procesa los gráficos mediante ANGLE.

Lunaria reutiliza la instalación del paquete en `cache/packages`. Cada proceso mantiene su propia caché de código traducido en RAM. Dynarmic ahora amplía la memoria en bloques de 1 MiB. En dos arranques aislados, el tiempo acumulado de compilación observado antes del primer fotograma pasó de 24,1 s a 6,6 s para unas 370 000 traducciones. Este dato excluye el resto de la carga.

El lanzador activa `LUNARIA_TIMER_1MS=1`. La espera de los hilos admite interrupciones cuando llega un plazo anterior. En el menú de acceso el retraso medio de los despertares bajó de unos 5,6 ms a 0,3 ms. En Windows, `Install-SideswipeRuntime.ps1` instala también el `libwinpthread-1.dll` del compilador UCRT64. Con la biblioteca anterior una espera de 1 ms podía tardar unos 15,6 ms. Con UCRT64 y el juego configurado a 60 FPS, los primeros 1450 fotogramas medidos en Entrenamiento tras la carga promediaron 16,95 ms por cuadro, unos 59 FPS.

Para medir el ritmo de fotogramas se puede activar `LUNARIA_TRACE_SWAP=1`. Cada línea muestra la media, el percentil 95 y el máximo de hasta 50 intervalos entre presentaciones consecutivas. Los FPS medios corresponden a 1000 dividido entre la media en milisegundos.

Con `LUNARIA_TRACE_PRESENT=1`, el runtime registra cada intervalo y los tiempos de preparación, espera de cadencia, presentación, limpieza y recuperación del lock de ejecución. En modo directo, el tiempo de presentación mide la llamada a EGL. Con el compositor activo, mide la entrega a la cola. El analizador Rust separa las dos rutas y calcula el porcentaje de intervalos completos de hasta 10 ms, el presupuesto por fotograma para 100 FPS.

```powershell
Get-Content dist/RLSSDesk-data/logs/latest.log |
  cargo run --release --manifest-path lunaria-source/Cargo.toml --example frame_times
```

Para evaluar FPS sostenidos, analiza una captura de Entrenamiento después de cargar la arena. Incluye solo ese tramo si el registro contiene el arranque y los menús.

Cuando el hilo de renderizado ARM64 tiene trabajo, ahora despierta el bucle gráfico de inmediato. Después de cargar la arena, una prueba de 3300 fotogramas dio 59,5 FPS de media. La media de los percentiles 95 de cada tanda bajó de unos 22 ms a 19,7 ms. Aún pueden aparecer cuadros más largos y tirones al cambiar de escena.

### Reproducir los tirones reportados con la RX 580

Compara los dos ejecutables con la RX 580 activa, en la misma arena de entrenamiento y con la misma resolución, perfil de rendimiento y mando. Empieza con el objetivo de FPS que usó el tester. Recoge una muestra después de cargar la arena y repite la misma secuencia de conducción, salto e impulso. Si aparecen tirones, repite la prueba a 60 FPS para medir cuánto cambia la regularidad al reducir la carga.

Con el mod `stats.lua` activo, el registro `RLSSDesk-data/lunaria-*.mods.log` incluye FPS, percentil 95 y máximo de cada tanda. Conserva el registro de cada ejecución y apunta si alguna pulsación llegó tarde o se perdió. El registro principal `lunaria-*.log` identifica el renderizador ANGLE y avisa si se llenó la cola de entrada.

### Renderizado por CPU con WARP

Con WARP, un Ryzen 5 5500 llegó a la pantalla de inicio de sesión a 640 × 360. Después de la carga, 1.700 fotogramas promediaron 29,99 FPS con un objetivo de 30. La mediana del percentil 95 de las tandas de 50 fotogramas fue de 35,92 ms y el intervalo máximo fue de 54,13 ms.

Con el mismo procesador y objetivo, 1.700 fotogramas a 1280 × 720 promediaron 19,86 FPS en la pantalla de inicio de sesión. A 1920 × 1080, 1.150 fotogramas del tutorial promediaron 10,52 FPS. La mediana del percentil 95 de las tandas fue de 54,24 ms a 720p y 103,53 ms a 1080p. La pantalla de inicio de sesión y el tutorial tienen cargas distintas.

En otra comparación del tutorial con WARP, una ventana de 1920 × 1080 y un objetivo de 30 FPS, el renderizado a 1080p promedió 9,97 FPS en 750 fotogramas. Con **Ventana** en 1080p y **Resolución** en 640 × 360, el promedio subió a 28,95 FPS en 600 fotogramas. La mediana del percentil 95 bajó de 111,00 a 36,80 ms y la mediana del tiempo de presentación por tanda bajó de 79,55 a 11,37 ms.

## Lanzador Go y mando

Compila con `go build -o Sideswipe.exe ./cmd/sideswipe` y abre `Sideswipe.exe` desde la raíz del proyecto. El lanzador abre su interfaz en el navegador local y permite buscar mandos, seleccionar uno o usar detección automática. El gráfico del mando viene de WinControllerNativeMapper. Los controles se entregan como eventos de mando de Android y Sideswipe decide qué acción corresponde a cada botón.

En Linux compila con `go build -o Sideswipe ./cmd/sideswipe` y pasa `-lunaria /ruta/al/ejecutable` si el runtime Linux está fuera de `lunaria/linux-x86_64`. Usa el APK de la raíz. El lanzador puede compilarse para ambos sistemas. El runtime y las bibliotecas de gráficos deben corresponder al sistema anfitrión.

El objetivo de FPS admite valores de 30 a 180, con 60 por defecto. El lanzador sincroniza el ajuste de Sideswipe con la frecuencia que Lunaria anuncia en el display virtual, Choreographer y EGL. Por encima de 60 FPS, la presentación directa de EGL usa un techo de 180 FPS con el reloj de Lunaria y el planificador usa turnos de 4 ms. En la arena del tutorial, con objetivo de 120, tamaño inicial de 640 × 360 y perfil Paralelo, una muestra de 2.500 cuadros promedió 112,7 FPS. El resultado superó los 100 FPS en 48 de 50 tandas. El ritmo depende de la escena, la resolución y los recursos del equipo.

En Windows, **Resolución** define la resolución de renderizado inicial y **Ventana** permite elegir el tamaño inicial de la ventana. Con un tamaño de ventana explícito, ANGLE mantiene la resolución de renderizado al redimensionar o maximizar. La opción predeterminada ajusta la resolución de renderizado al área interior de la ventana.

## Acceso a Epic

Pulsa **Iniciar sesión con Epic Games** y completa el acceso en la nueva pestaña. Si Windows pide permiso para abrir `lunaria-epic-return.exe`, acepta una vez. Deja el juego abierto. Cada reintento necesita su propia pestaña.

El lanzador activa `LUNARIA_EPIC_BROWSER` y `LUNARIA_EPIC_RETURN`. La integración usa el protocolo declarado por el APK, lo registra temporalmente en el perfil de Windows y entrega la respuesta a `EOSAuthHandlerActivity`. No sustituye asociaciones existentes. La asociación se retira al recibir la respuesta, al cerrar normalmente o al vencer el plazo de diez minutos con el juego activo. No compartas la URL ni los códigos del navegador.

En la prueba del 19 de diciembre de 2026, el navegador devolvió el control al juego. El registro mostró `LoggedIn` y la carga de `Map_MainMenu`. El jugador confirmó el acceso.

La compilación con `build-lunaria.sh` genera dos ejecutables en `lunaria-source`. Con el juego cerrado, ejecuta `./Install-SideswipeRuntime.ps1` para instalarlos junto con la biblioteca de hilos UCRT64. Las pruebas locales se ejecutan con `./tests/test-launcher.ps1` y `./tests/test-runtime.ps1`.

## Historial de las primeras pruebas

Las instrucciones y errores que siguen corresponden a compilaciones anteriores.

El APK local es `com.Psyonix.RL2D`, versión 1.12.5 (504379), ARM64 y Unreal Engine 4; incluye `assets/main.obb.png`. Se probó con la distribución Windows de Lunaria 2026-12-12 y ANGLE D3D11 sobre NVIDIA.

La ejecución normal se quedó consumiendo CPU después de cargar `liblunaria_guest.so`, sin llegar a cargar `libUE4.so`. Al desactivar esa biblioteca se avanzó hasta `GameActivity` y la inicialización nativa de UE4, pero el proceso terminó con acceso inválido (`0xC0000005`). No se llegó a comprobar la pantalla de juego, autenticación, controles ni rendimiento.

Para reproducir la segunda prueba desde PowerShell:

```powershell
Set-Location lunaria/lunaria-2026-12-12-windows-x86_64
$env:LUNARIA_GUEST_LIBC = '0'
./lunaria.exe ../../RL_Sideswipe.apk
```

La traza también muestra intentos de crear directorios debajo de `base.apk`, y fallos de verificación TLS de Firebase. Son problemas observados, no se ha demostrado que causen el acceso inválido. Hay que investigar el mapeo de rutas y obtener una traza del fallo nativo; no desactivar la verificación TLS como solución.

## Avance: identidad de archivos en Windows

La comparación de dispositivo e inodo con `stat` confundía directorios con `base.apk` en Windows. La corrección en `lunaria-source` usa la identidad nativa del archivo y evita entrar al resolvedor de enlaces desde el mapeo inverso. Una prueba con el código real de archivos de Windows comprobó que distingue dos archivos y un directorio, y que reconoce un enlace duro al mismo archivo.

El ejecutable recompilado con la corrección confirmó que las rutas del juego pasan a `/data/data/com.Psyonix.RL2D/files` y `/storage/emulated/0/Android/data/com.Psyonix.RL2D/files`. El cierre `0xC0000005` continúa con `LUNARIA_GUEST_LIBC=0` y `LUNARIA_A64_FASTMEM=0`; no es todavía una configuración jugable. En una prueba anterior con una modificación temporal de diagnóstico, UE4 alcanzó la creación de hilos de TaskGraph antes del cierre. La compilación y prueba corregidas se registraron en `lunaria-build.log` y `sideswipe-corrected.log`.

Bajo GDB el proceso avanzó más: montó `pakchunk0-Android_ASTC.pak`, inicializó OpenGL ES y mostró el diálogo **Unsupported Texture Format**: contenido ASTC, soporte anunciado ETC2/DXT. El registro `sideswipe-gdb.log` documenta el diálogo. El puente gráfico tendrá que proporcionar soporte ASTC real para este APK; anunciar la extensión sin decodificar las texturas no basta. La causa del cierre observado fuera de GDB sigue sin identificarse.

Se integró experimentalmente `lunaria-source/src/luna_astc.cpp` con el decodificador de Arm `astc-encoder` en el commit `506714d329c53eeb0904fa1cfb41910e184f4a99` (Apache-2.0). La prueba `test-astc.sh` cubre los 14 tamaños ASTC 2D lineales y sRGB, varias capas, bloques inválidos y entradas de tamaño incorrecto. El puente implementa cargas comprimidas 2D y 3D, almacenamiento inmutable y lectura desde PBO; se activa solo al compilar con `ASTC_LIB` y ejecutar con `LUNARIA_SIDESWIPE_ASTC=1`. La corrección visual y la preservación del estado GL aún no están verificadas.

Con `LUNARIA_COMPOSITOR=0`, `LUNARIA_GUEST_LIBC=0`, `LUNARIA_A64_FASTMEM=0` y la opción ASTC activa, el juego superó la comprobación de formato, inicializó audio, pidió numerosas cargas ASTC desde PBO y guardó `SaveData_Global`. Después falló el hilo principal ARM por una llamada a dirección cero; su registro también muestra errores al crear el socket `UdpPing`. La instrucción ARM lee un objeto nulo y llama a una entrada de su tabla virtual, pero no se ha demostrado que el error de socket sea la causa. Con el compositor activo se capturó otro cierre en `luna_render` dentro de ANGLE. Los registros están en `sideswipe-astc-no-compositor.log` y `sideswipe-astc-gdb.log`. No se alcanzó una pantalla interactiva ni se ha comprobado el aspecto de las texturas.

La traza `sideswipe-net.log` muestra que `UdpPing` crea el socket, activa `SO_REUSEADDR`, solicita después la opción Android `SO_REUSEPORT` (15), cierra el socket y falla. La instrucción que llama al objeto nulo está en una función que contiene la cadena `UdpPing Send`. Se añadió para el paquete de Sideswipe una adaptación de `SO_REUSEPORT` a `SO_REUSEADDR`, además de traducciones Windows de opciones multicast IPv4. Winsock no reproduce la distribución de paquetes de Linux `SO_REUSEPORT`; esta adaptación solo cubre el uso observado. Una prueba local de Winsock configuró reutilización, bind y multicast correctamente.

La prueba integrada `sideswipe-socket-run.log` superó la creación de `UdpPing`, cargó `Map_Auth`, presentó un primer fotograma y abrió audio; después terminó con `0xC0000005`. El SDK de Epic registró un fallo de memoria al reservar para 1.073.741.824 descriptores, valor que Lunaria devolvía por defecto para `RLIMIT_NOFILE`. Se cambió ese límite predeterminado a 1024 y se corrigió la lectura separada de límites suave y duro. La prueba unitaria del límite pasó.

La ejecución `sideswipe-rlimit-run.log` confirmó el límite 1024 y eliminó ese error de reserva; a continuación, EOS informó que no podía abrir `/dev/urandom`. También confirmó respuestas TLS correctas de Firebase al establecer `SSL_CERT_FILE` al almacén de certificados de MSYS2. El primer fotograma capturado fue negro y el proceso terminó con `0xC0000005`; no se ha confirmado una pantalla visible. Se añadió un descriptor aleatorio Windows respaldado por `luna_os_random` (RtlGenRandom); una prueba verificó lecturas, duplicación, cierre y permisos. Falta probarlo integrado con el APK.

Se corrigió además la consulta de indicadores del descriptor aleatorio para devolver el modo de acceso real y conservar `O_NONBLOCK` entre descriptores duplicados. La prueba local comprueba `poll`, los tres modos de apertura, los indicadores compartidos, las restricciones de acceso y `EFAULT` ante buffers nulos con longitud no nula. Las rutas ARM de `read` y `readv` delegan en este descriptor. Esta prueba no cubre abrir el dispositivo como flujo `FILE*`; el uso observado de EOS aún requiere una nueva ejecución para confirmarlo.

El análisis estático de `libEOSSDK.so` (SHA-256 `f0945e33ef07e56de92d590dc216c4f5c71c1f82fd2839bdcd60c1609b6969e4`) identificó la ruta concreta de WebSockets: la instrucción en el desplazamiento ARM64 `0x14473b8` llama a `open` con `/dev/urandom` y flags cero; ante el fallo registra el mensaje observado. `tests/inspect-eos-random.py` comprueba sin ejecutar el APK esa cadena, las instrucciones y la vinculación de la llamada a `open`, para esta versión exacta de la biblioteca. Otra ruta de entropía usa `open`, `fstat` y `read`. La prueba local del descriptor confirmó también que `fstat` lo informa como dispositivo de caracteres y devuelve metadatos consistentes. Esto respalda que la implementación cubre esas llamadas, pero no demuestra que EOS complete su inicialización.

La prueba posterior bajo GDB se cerró normalmente al cerrarse la ventana, antes de llegar a la inicialización de EOS; no aporta evidencia sobre `/dev/urandom`. Una prueba aislada de la carga ASTC cubre lectura desde PBO, restauración de los seis parámetros de desempaquetado, restauración del PBO y rutas de entrada inválida. Se evitó que un fallo de memoria informe además un error GL de valor inválido. Esta prueba usa funciones GL simuladas; no verifica el resultado visual del controlador ni la compatibilidad integral del juego.

Una prueba adicional con GLES real sobre ANGLE y RTX 3050 (`test/sideswipe_astc_gl_test.cpp`) verificó cargas desde PBO, lectura de píxeles y restauración de estado para texturas 2D, arreglos de dos capas y las seis caras de cubemap sRGB ASTC 6×6, incluidos mipmaps de 3×3 y 1×1. También comprobó una textura ASTC no uniforme incluida en las muestras del decodificador. Estas pruebas no validan visualmente los recursos del juego. Puede ejecutarse con `LUNARIA_TEST_GLES=1` al usar `test-astc.sh` en un entorno con EGL y GLES disponibles.

La carga ASTC también rechaza ahora el caso en que el controlador informa que el contenido del PBO quedó inválido al desmapearlo, y limita los fallos de asignación a un error GL. La prueba simulada cubre este fallo y la restauración del estado; el ejecutable se recompiló con la corrección, sin ejecutar el juego.

`Run-Sideswipe.ps1` prepara las opciones de la prueba, el certificado local y las rutas del ejecutable actual. `tests/test-launcher.ps1` lo comprobó con un ejecutable simulado local: rutas, entorno, restauración del entorno y directorio, código de salida y rechazo de un certificado ausente. La prueba no ejecutó el APK ni garantiza que sea jugable. La prueba con red se reanudó después de recibir autorización para los servicios del juego.

La inicialización de la libc invitada construye una tabla horaria para 1970–2100. En Windows, cada día enumeraba de nuevo las zonas y consultaba las reglas anuales. Una prueba local tardó 20,27 segundos para 365 conversiones antes del cambio; con reutilización limitada a la construcción de la tabla, 47.482 conversiones tardaron 0,216 segundos en esta máquina. La prueba comprueba también cambios de zona y horario de verano. En rl-dx.log la libc invitada cargó 164 funciones y el juego alcanzó el mapa de autenticación. El arranque todavía tardó varios minutos.

Los detalles de las ejecuciones locales están en `sideswipe-run.log` y `sideswipe-no-guest-libc.log`. Lunaria es multiplataforma, pero esta prueba se realizó únicamente en Windows.

## Cierre después de cargar Map_Auth

Windows registró el mismo acceso inválido en libGLESv2.dll+0x30c022 en dos ejecuciones con Direct3D 11. En rl-dx.log, GDB ubicó el fallo en GL_DispatchCompute. Una prueba con ANGLE y GLES 3.1 reprodujo el mismo acceso nulo al usar glTexBuffer de GLES 3.2. El símbolo existe, pero la llamada devuelve GL_INVALID_OPERATION y deja la textura sin búfer. Las variantes glTexBufferEXT y glTexBufferRangeEXT completaron el cálculo y la lectura del píxel RGBA. El puente ahora elige la función según la versión y las extensiones del contexto actual.
