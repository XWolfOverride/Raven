# Avatar de escritorio

`src/Raven.Avatar` (sin dependencias, AOT) y `src/Raven/AvatarHost.cs` (abrir/cerrar, ajustes, reacción al chat).

## Qué hay

- **Lector** (`GltfLoader`): `.vrm` / `.glb` (glTF binario). Mallas, pieles (huesos), formas morfológicas (también *sparse*),
  materiales con color base y textura **PNG** (`PngDecoder` propio; JPEG no se decodifica: ese material queda de color liso),
  humanoide y expresiones de **VRM 0.x y 1.0**. VRM 0.x mira hacia −Z: se gira medio giro en la raíz.
- **Animación** (`Animator`): respiración, balanceo de cabeza, parpadeo (`blink`) y boca (`aa`) mientras la IA escribe.
- **Dibujo** (`IAvatarRenderer`): BGRA con alfa premultiplicado, cuerpo entero encuadrado, sombreado suave.
  - `VulkanRenderer` (por defecto): llamadas directas a `vulkan-1.dll` (`Vk.cs`), imagen fuera de pantalla con MSAA 4× y
    mipmaps en las texturas, lectura a memoria de la CPU. La piel y las formas morfológicas se calculan en la CPU
    (`SceneGeometry`); la GPU rasteriza y sombrea (`Shaders/`). ~23 ms por fotograma con un VRM de 20 MB.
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

- Piel en la GPU (hoy en la CPU), mover el dibujo Vulkan a Raw3D (`IRawPresenter`) y presentación directa sin lectura en
  ventanas opacas; MToon (contorno, sombreado en bandas); *spring bones* (pelo y ropa); JPEG.
- Mirada y emociones desde el contenido de la respuesta; micrófono y labios sincronizados.
- Rendimiento: lo que queda por fotograma es la piel en CPU y la lectura de la imagen.
