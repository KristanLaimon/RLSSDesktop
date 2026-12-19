# RL Sideswipe en Lunaria: prueba inicial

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
