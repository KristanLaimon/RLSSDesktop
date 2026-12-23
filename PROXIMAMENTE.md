# PROXIMAMENTE

Ideas y funcionalidades aparcadas, con lo investigado y el plan para retomarlas.

## Control de Menú del Juego Completo (aparcado)

**Estado:** pospuesto (22 dic 2026). Solo investigación, sin código todavía.

### Problema

Sideswipe en Android es táctil en menús: el mando solo actúa en partida. Hoy los menús
se manejan con ratón (el port convierte ratón → toque táctil). Se quiere poder navegar
todos los menús con el mando, **sin cursor**: resaltar la zona seleccionada con el
joystick/D-pad y confirmar con A.

### Hallazgos

- **No hay navegación nativa de menús con mando.** El port ya envía los keycodes
  correctos (`KEYCODE_BUTTON_*`, `KEYCODE_DPAD_*`, stick como `MotionEvent`) y el log
  del juego registra `Using Gamepad`, pero los menús no responden.
- **La UI es UMG + CommonUI.** En el OBB hay ~150 `WBP_*` (`WBP_MainMenu`, `WBP_Garage`,
  `WBP_StoreFront`, `WBP_BackButton`, …) y el log muestra `LogUIActionRouter` /
  `UCommonInputSubsystem`. El foco/navegación de CommonUI no está enganchado en móvil.
- **El port ya engancha el ciclo de vida de los widgets** (`UUserWidget::Construct/Destruct`
  en `lunaria-source/src/arm_exec.cpp`, con offsets de `libUE4.so`). Hoy solo reconoce
  3 pantallas (`garage`, `store`, `season_pass`) para Discord/UI, pero el hook recibe
  todos los `UUserWidget` y sabe leer el nombre de clase en memoria.
- **Ratón → toque ya funciona** (`arm_exec_pointer_button` → `touch_contact`), y el
  botón Atrás es `arm_exec_android_key(4)`. El overlay de Lunaria (`luna_overlay.c`)
  ya dibuja HTML/CSS y toasts, así que sirve para el marco de selección.
- **No hay cursor que reutilizar**: el foco visual habría que pintarlo en el overlay.

### Cómo conseguir las zonas clicables

- **A. Automático vía árbol UMG** (leer `WidgetTree`, hijos, botones y geometría Slate en
  memoria): lo único que cubre todo automáticamente, pero exige RE de offsets extra de
  UE4 y es frágil ante actualizaciones. Trabajo alto.
- **B. Perfiles de zonas por pantalla** (rectángulos normalizados por pantalla +
  navegación espacial): sin RE, robusto y rápido; cubre las pantallas definidas y es
  editable. No es automático ni cubre listas infinitas (tienda con scroll) sin añadir zonas.

### Plan propuesto (si se retoma por la vía práctica)

1. **Fase 0 – Prueba nativa**: experimento mínimo para ver si CommonUI reacciona
   enviando teclas de navegación Android (`DPAD_*`/`Tab`/`Enter`) o si algún `WBP_*`
   recibe foco. Probabilidad baja, pero descarta antes de construir nada.
2. **Núcleo "modo Foco"** (`lunaria-source/src/arm_exec.cpp` + header testeable `luna_focus.h`):
   - Detectar la pantalla activa ampliando `sideswipe_widget_event` a los `WBP_*` raíz
     (`WBP_MainMenu`, ajustes, garaje, tienda, …).
   - Cargar zonas por pantalla desde `RLSSDesk-data/focus/<pantalla>.json` (rectángulos
     normalizados) con perfiles base para las pantallas principales.
   - Navegación espacial con stick o D-pad (izq/der/arriba/abajo, con repetición y
     deadzone) eligiendo la zona más cercana en esa dirección; marco visible en el overlay.
   - **A** = tap en el centro de la zona (`touch_contact`, ~60 ms); **B** = atrás
     (`arm_exec_android_key(4)`).
   - Mientras el modo Foco está activo, `poll_gamepad` neutraliza el mando hacia el juego
     y al salir resetea `previous` para no dejar botones pillados. Se desactiva al perder
     foco, con overlay/IME de Lunaria abierto o al entrar en partida.
   - Auto-activar en pantallas con perfil y botón de escape configurable (Back/Select).
3. **Launcher** (`cmd/sideswipe`): preferencia `focus-navigation` (on/off), botón de
   escape y "solo en menús"; UI en inglés/español y variables `LUNARIA_FOCUS_*`.
4. **Editor de zonas** en el launcher (Fyne): cargar captura del juego, dibujar/ajustar
   rectángulos y guardarlos en `RLSSDesk-data/focus/`.
5. **Tests y docs**: tests C++ de navegación espacial/selección (`lunaria-source/test/`),
   tests Go de preferencias, README + DIAGNOSTICO.

### Límites honestos

- Con foco por zonas se navegan botones; sliders y arrastres seguirían necesitando ratón
  (o A mantenido + stick como extra).
- El 100 % automático exigiría la opción A (RE de UMG), otro nivel de trabajo.
- Para compilar/probar hace falta montar toolchain (Go + MSYS2/UCRT64 + SDL3).

### Decisiones pendientes al retomar

- Vía para las zonas: nativo primero + perfiles, solo perfiles, o auto-detección UMG.
- Activación: auto en menús + escape, solo toggle manual, o ambos.
- Alcance de perfiles: base + editor en el launcher, solo base, o solo JSON editable.
