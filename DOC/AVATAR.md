# Avatar de escritorio

`src/Raven.Avatar` (sin dependencias, AOT) y `src/Raven/AvatarHost.cs` (abrir/cerrar, ajustes, reacción al chat).

## Qué hay

- **Lector** (`GltfLoader`): `.vrm` / `.glb` (glTF binario). Mallas, pieles (huesos), formas morfológicas (también *sparse*),
  materiales con color base y textura **PNG** (`PngDecoder` propio; JPEG no se decodifica: ese material queda de color liso),
  humanoide y expresiones de **VRM 0.x y 1.0**. VRM 0.x mira hacia −Z: se gira medio giro en la raíz.
- **Animación** (`Animator`): respiración, balanceo de cabeza, parpadeo (`blink`) y boca (`aa`) mientras la IA escribe.
- **Dibujo** (`Rasterizer`): por CPU, BGRA con alfa premultiplicado, supermuestreo 2× (bordes suaves), cuerpo entero encuadrado,
  sombreado suave. Mismo contrato que tendrá el dibujo Vulkan: una imagen con alfa lista para la ventana en capas.
- **Ventana** (`AvatarWindow`, solo Windows): ventana en capas con `UpdateLayeredWindow`, siempre encima, sin barra de tareas ni
  foco; lo transparente deja pasar los clics; se arrastra desde el cuerpo; doble clic = abrir el chat; clic derecho = menú.
  Es provisional hasta `GlueSurfaceWindow` (WolfGlue/DOC/VENTANAS-ACELERADAS.md).
- **Reserva** (`Placeholder`): un cuervo de formas simples por el mismo camino que un VRM, cuando no hay avatar configurado.

Probado con dos VRM reales (textura, pelo, ojos y parpadeo bien). Los brazos pasan de la T a una pose relajada. Los avatares propios van en `Models/` (ignorada por git).

Elegir avatar: ajustes de Raven → «Avatar» (ruta a un `.vrm`/`.glb`) o variable `RAVEN_VRM`. Botón del pájaro en la cabecera: mostrar/ocultar.

## Pendiente

- Dibujo con Vulkan (Raw3D) en lugar de CPU; MToon (contorno, sombreado en bandas); *spring bones* (pelo y ropa); JPEG.
- Mirada y emociones desde el contenido de la respuesta; micrófono y labios sincronizados.
- Rendimiento: ~20-25 fotogramas/s con un VRM de 20 MB (por CPU, en paralelo); el dibujo Vulkan lo resolverá.
