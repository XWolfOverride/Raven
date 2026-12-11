# Avatar de escritorio

`src/Raven.Avatar` (sin dependencias, AOT) y `src/Raven/AvatarHost.cs` (abrir/cerrar, ajustes, reacción al chat).

## Qué hay

- **Lector** (`GltfLoader`): `.vrm` / `.glb` (glTF binario). Mallas, pieles (huesos), formas morfológicas (también *sparse*),
  materiales con color base y textura **PNG** (`PngDecoder`) o **JPEG** base (`JpegDecoder`, sin progresivo: ese material queda de
  color liso), humanoide y expresiones de **VRM 0.x y 1.0** (en 1.0 también las `custom`, por su nombre). VRM 0.x mira hacia −Z:
  se gira medio giro en la raíz. Para obtener un `.vrm` desde un FBX: [`FBX-A-VRM.md`](FBX-A-VRM.md).
- **Animación** (`Animator`): respiración, balanceo de cabeza, parpadeo (`blink`) y boca (`aa`) mientras la IA escribe.
- **Dibujo** (`IAvatarRenderer`): BGRA con alfa premultiplicado, cuerpo entero encuadrado, sombreado suave.
  - `VulkanRenderer` (por defecto): llamadas directas a `vulkan-1.dll` (`Vk.cs`), imagen fuera de pantalla con MSAA 4× y
    mipmaps en las texturas, lectura a memoria de la CPU. La **piel la aplica la GPU** (el shader de vértices
    mezcla 4 articulaciones por vértice con un buffer de matrices IBM×mundo); la CPU solo anima los huesos, sube esas
    matrices y reescribe las posiciones de las mallas con formas morfológicas activas (parpadeo, boca). `SceneGeometry`
    queda para el encuadre y el respaldo por CPU. ~2-3 ms por fotograma con un VRM de 20 MB (~1 % de CPU).
  - `Rasterizer` (respaldo): el mismo resultado por CPU (en paralelo, supermuestreo 2×), ~95 ms. Se usa si no hay Vulkan.
  - `RAVEN_RENDER=cpu|vulkan` fuerza uno. `AvatarRenderers.Create` cae a CPU y avisa si Vulkan falla.
  - Shaders: GLSL en `src/Raven.Avatar/Shaders/*.vert|frag`; los `.spv` compilados van en el repositorio (incrustados), de modo
    que quien compila Raven no necesita ningún compilador. Para regenerarlos: `Shaders\compilar.cmd <glslang.exe>`
    ([glslang de Khronos](https://github.com/KhronosGroup/glslang/releases), gratis).
- **Ventana** (`AvatarWindow`, solo Windows): ventana en capas con `UpdateLayeredWindow`, siempre encima, sin barra de tareas ni
  foco; lo transparente deja pasar los clics; se arrastra desde el cuerpo; doble clic = abrir el chat; clic derecho = menú.
  Es provisional hasta `GlueSurfaceWindow` (WolfGlue/DOC/VENTANAS-ACELERADAS.md).
- **Reserva** (`Placeholder`): un cuervo de formas simples por el mismo camino que un VRM, cuando no hay avatar configurado.

Probado con dos VRM reales (textura, pelo, ojos y parpadeo bien). Los brazos pasan de la T a una pose relajada. Los avatares propios van en `Models/` (ignorada por git).

Elegir avatar: ajustes de Raven → «Avatar» (ruta a un `.vrm`/`.glb`) o variable `RAVEN_VRM`. Botón del pájaro en la cabecera: mostrar/ocultar.

## Pendiente

- Mover el dibujo Vulkan a Raw3D (`IRawPresenter`) y presentación directa sin lectura en
  ventanas opacas; MToon (contorno, sombreado en bandas); *spring bones* (pelo y ropa); JPEG progresivo.
- Mirada y emociones desde el contenido de la respuesta; micrófono y labios sincronizados.
- Rendimiento: lo que queda por fotograma es la lectura de la imagen a la CPU (la quitaría la presentación directa).

## Bandeja y arranque

- Raven pone un icono en la bandeja del sistema (si el sistema la tiene) con: abrir el chat (clic izquierdo), mostrar el
  avatar, **traer el avatar a la pantalla**, pausar pensamientos y guiones (interruptor de emergencia) y salir.
- Con icono, cerrar la ventana de chat solo la oculta; **Salir** del menú termina Raven. Sin bandeja se cierra todo,
  como antes.
- Ajuste «Arrancar solo con el avatar»: la ventana de chat no se muestra al iniciar; se abre con doble clic en el
  avatar o desde la bandeja. El avatar se vuelve a abrir al arrancar si estaba abierto la última vez.
- El avatar se recoloca solo en la esquina visible si su ventana deja de tocar algún monitor (monitor quitado, cambio
  de resolución, posición perdida).
